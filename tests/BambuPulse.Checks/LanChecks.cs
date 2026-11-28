using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BambuPulse.Core;
using BambuPulse.Infrastructure.Lan;
using BambuPulse.Infrastructure.Storage;
using MQTTnet;
using MQTTnet.Protocol;
using MQTTnet.Server;

internal static class LanChecks
{
    private const string Serial = "01P000000000001";
    private const string Code = "abcd1234";
    private const string Status = """
        {"print":{"command":"push_status","gcode_state":"RUNNING","subtask_id":"job-1","subtask_name":"Test print",
          "mc_percent":42,"mc_remaining_time":19,"nozzle_temper":218,"nozzle_target_temper":220,
          "bed_temper":60,"bed_target_temper":60,"spd_lvl":"2","fun":"10000",
          "lights_report":[{"node":"chamber_light","mode":"off"}],
          "ams":{"ams_exist_bits":"3","tray_exist_bits":"11","tray_now":"4","ams":[
            {"id":"0","tray":[{"id":"0","tray_type":"PLA","tray_color":"AAAAAAFF","remain":60},
               {"id":"1","tray_type":""}]},
            {"id":"1","tray":[{"id":"0","tray_type":"PETG","tray_color":"336699FF","remain":"81"}]}
          ]}}}
        """;

    internal static void CheckStores(string profilePath)
    {
        Require(PrinterEndpoint.TryCreate("P1S", "192.168.50.40", Serial, true, out var endpoint), "Local printer form");
        Require(!PrinterEndpoint.TryCreate("P1S", "8.8.8.8", Serial, true, out _) &&
            !PrinterEndpoint.TryCreate("P1S", "192.168.1.2", "#", true, out _), "LAN-only endpoint and topic validation");
        var profiles = new LanProfileStore(profilePath);
        var profile = new LanProfile(endpoint, LanProfileStore.Protect(Code), new string('F', 64), null);
        profiles.Save(profile);
        Require(profiles.Load() == profile && LanProfileStore.ReadCode(profiles.Load()!) == Code, "DPAPI profile round trip");
        Require(!File.ReadAllText(Path.Combine(profilePath, "lan-profile.json")).Contains(Code), "No plaintext LAN credential");
        profiles.Forget();
        Require(profiles.Load() is null, "Forget saved profile");

        Require(P1sReports.Empty(endpoint).Model == "P1S" &&
            P1sReports.Empty(endpoint with { Serial = "01S000000000001" }).Model == "P1P" &&
            P1sReports.Empty(endpoint with { Serial = "ZZZ000000000001" }).Model.Length == 0,
            "LAN labels follow the serial prefix and unknown prefixes are not guessed");
        var reports = new P1sReports(endpoint);
        var now = DateTimeOffset.UtcNow;
        var initial = Parse(reports, Status, now)!;
        Require(initial.JobId == "job-1" && initial.Progress == 42 && initial.Speed == 2 &&
            initial.Slots is [_, { Present: false }, { Active: true, Unit: 1, Remaining: 81 }], "P1S status and multiple AMS units");
        var partial = Parse(reports, """{"print":{"mc_percent":43,"nozzle_temper":219}}""", now.AddSeconds(20))!;
        Require(partial.Progress == 43 && partial.Job == initial.Job && partial.Nozzle == new Temperature(219, 220) &&
            partial.Slots.SequenceEqual(initial.Slots) && partial.Trend.Count == 2, "Merge partial reports");
        Require(Parse(reports, """{"print":{"command":"pause","result":"success"}}""", now) is null, "Command reply is not telemetry");
        var signed = Parse(reports, """{"print":{"fun":"20000000"}}""", now)!;
        Require(signed.AuthorizationRequired == true, "Signed-command requirement");
        var different = Parse(reports, """{"print":{"gcode_state":"RUNNING","subtask_id":"job-2","subtask_name":"Second"}}""", now)!;
        Require(different.Progress is null && different.JobId == "job-2", "Job changes discard previous progress");

        var database = new LocalDatabase(profilePath);
        var inventory = new InventoryStore(database);
        var history = new HistoryStore(database);
        var spool = new Spool(Guid.NewGuid().ToString("N"), "Studio PLA", "Brand", "PLA", "#AABBCC", 1.75,
            1000, 900, null, null, "", "Shelf", "AMS 1", "");
        inventory.Save(spool);
        inventory.RecordUsage(spool.Id, 100, "test");
        inventory.Save(spool with { Remaining = 825 });
        Require(inventory.List().Single().Remaining == 825 && inventory.Usage(spool.Id).Select(x => x.Grams)
            .SequenceEqual(new double[] { -25, 100 }), "Atomic stock adjustments and journal");
        Require(inventory.Import([spool, spool with { Id = Guid.NewGuid().ToString("N") }]) == 1 &&
            inventory.List().Count == 2, "Do not overwrite existing spool on import");
        try
        {
            inventory.RecordUsage(spool.Id, 1000, "");
            throw new InvalidOperationException("Overspend should be rejected");
        }
        catch (ArgumentException) { }
        Require(inventory.List().Single(x => x.Id == spool.Id).Remaining == 825, "Rejected usage leaves stock consistent");
        inventory.Delete(spool.Id);
        Require(inventory.Usage(spool.Id).Count == 0, "Journal follows explicit spool deletion");

        history.Observe(initial, now);
        history.Observe(partial, now.AddSeconds(20));
        var reopened = new HistoryStore(new LocalDatabase(profilePath));
        reopened.Observe(partial, now.AddSeconds(40));
        reopened.Observe(partial with { State = PrintState.Finished }, now.AddSeconds(60));
        reopened.Observe(partial with { State = PrintState.Finished }, now.AddSeconds(70));
        var entry = reopened.List().Single();
        Require(entry.Outcome == JobOutcome.Completed && entry.Material == "PETG" &&
            entry.LastSeen - entry.FirstSeen == TimeSpan.FromMinutes(1), "History resumes and reconciles one device job");
        reopened.Observe(different, now.AddSeconds(80));
        reopened.Observe(different with { State = PrintState.Idle, Job = null, JobId = null }, now.AddSeconds(90));
        Require(reopened.List().Count == 2 && reopened.List().Any(x => x.Outcome == JobOutcome.Unknown),
            "Idle reports cannot invent a finish or failure");
        reopened.Delete(entry.Id);
        Require(reopened.List().Count == 1, "Closed history can be deleted");
        Console.WriteLine("PASS: P1S report merge, command capabilities, DPAPI, inventory and SQLite history.");
    }

    internal static async Task CheckLoopbackAsync()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=BambuPulse loopback fixture", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(3));
        using var cert = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.UserKeySet);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var endpoint = new PrinterEndpoint("Test P1S", "127.0.0.1", Serial, true);
        var pin = cert.GetCertHashString(HashAlgorithmName.SHA256);
        var profile = new LanProfile(endpoint, LanProfileStore.Protect(Code), pin, pin);
        var factory = new MqttFactory();
        var settings = new MqttServerOptionsBuilder().WithoutDefaultEndpoint().WithEncryptedEndpoint()
            .WithEncryptedEndpointBoundIPAddress(IPAddress.Loopback).WithEncryptedEndpointBoundIPV6Address(IPAddress.IPv6Loopback).WithEncryptedEndpointPort(PrinterTls.MqttPort)
            .WithEncryptionSslProtocol(System.Security.Authentication.SslProtocols.Tls12)
            .WithEncryptionCertificate(cert).Build();
        var clock = new ShiftedClock();
        using var service = new LanPrinterService(clock);
        using var broker = factory.CreateMqttServer(settings);
        var acceptedSessions = 0;
        var suppressReports = 0;
        broker.ValidatingConnectionAsync += context =>
        {
            context.ReasonCode = context.UserName == "bblp" && context.Password == Code
                ? MqttConnectReasonCode.Success : MqttConnectReasonCode.BadUserNameOrPassword;
            if (context.ReasonCode == MqttConnectReasonCode.Success) Interlocked.Increment(ref acceptedSessions);
            return Task.CompletedTask;
        };
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        broker.InterceptingPublishAsync += async message =>
        {
            if (message.ApplicationMessage.Topic != $"device/{Serial}/request") return;
            using var command = JsonDocument.Parse(message.ApplicationMessage.PayloadSegment.AsMemory());
            if (command.RootElement.TryGetProperty("pushing", out _))
            {
                if (Volatile.Read(ref suppressReports) == 0) await Report(Status);
                requested.TrySetResult();
            }
            else if (command.RootElement.TryGetProperty("print", out var print) &&
                print.GetProperty("command").GetString() == "pause")
            {
                var sequence = print.GetProperty("sequence_id").GetString();
                await Report(JsonSerializer.Serialize(new { print = new { command = "pause", sequence_id = sequence, result = "success" } }));
                await Report("""{"print":{"gcode_state":"PAUSE"}}""");
            }
            else if (command.RootElement.TryGetProperty("system", out _))
            {
                await Report("""{"print":{"lights_report":[{"node":"chamber_light","mode":"on"}]}}""");
            }
        };

        Task Report(string payload) => broker.InjectApplicationMessage(new InjectedMqttApplicationMessage(
            new MqttApplicationMessageBuilder().WithTopic($"device/{Serial}/report").WithPayload(payload).Build())
            { SenderClientId = "fixture" });

        await broker.StartAsync();
        Console.WriteLine("Loopback broker listening.");
        Require(await PrinterTls.ReadFingerprintAsync(endpoint, PrinterTls.MqttPort, deadline.Token) == pin, "Read loopback MQTT identity");
        service.Start(profile with { MqttPin = new string('E', 64) });
        await WaitForStatus(service, LanStatus.IdentityChanged, deadline.Token);
        Console.WriteLine("Loopback wrong pin rejected.");
        service.Start(profile with { ProtectedCode = LanProfileStore.Protect("wrong123") });
        await WaitForStatus(service, LanStatus.AccessDenied, deadline.Token);
        Console.WriteLine("Loopback wrong code rejected.");
        service.Start(profile);
        await requested.Task.WaitAsync(deadline.Token);
        await WaitUntil(() => service.Status == LanStatus.Online, deadline.Token);
        var current = service.GetSnapshot().Single();
        Require(current.State == PrintState.Printing && service.CanSend(PrinterAction.Pause), "MQTT authentication, subscription and initial report");
        Require(await service.SendAsync(current, PrinterAction.Pause) == CommandResult.Acknowledged, "Correlated MQTT response");
        await WaitUntil(() => service.CanSend(PrinterAction.Resume), deadline.Token);
        Require(await service.SendAsync(service.GetSnapshot().Single(), PrinterAction.LightOn) == CommandResult.Observed, "MQTT observed command outcome");
        Volatile.Write(ref suppressReports, 1);
        clock.Advance(TimeSpan.FromMinutes(8));
        await WaitForStatus(service, LanStatus.Stale, deadline.Token);
        await Task.Delay(TimeSpan.FromSeconds(4), deadline.Token);
        Require(service.Status == LanStatus.Stale && Volatile.Read(ref acceptedSessions) == 1 &&
            service.GetSnapshot().Single().State == PrintState.Paused && !service.CanSend(PrinterAction.Resume),
            "A silent but live broker keeps its session and last reading without enabling controls");
        await Report("""{"print":{"nozzle_temper":220}}""");
        await WaitForStatus(service, LanStatus.Online, deadline.Token);
        Require(Volatile.Read(ref acceptedSessions) == 1 && service.GetSnapshot().Single().JobId == "job-1",
            "Fresh reports resume without reconnecting");
        Volatile.Write(ref suppressReports, 0);
        await broker.StopAsync();
        await WaitUntil(() => service.Status == LanStatus.Reconnecting, deadline.Token);
        Require(service.GetSnapshot().Single().State == PrintState.Offline && !service.CanSend(PrinterAction.Resume), "Disconnect clears readings and gates commands");
        await broker.StartAsync();
        Console.WriteLine("Loopback broker listening.");
        await WaitUntil(() => service.Status == LanStatus.Online, deadline.Token);
        Require(service.GetSnapshot().Single().State == PrintState.Printing, "Reconnect and resubscribe");
        service.Stop();
        await broker.StopAsync();

        var listener = new TcpListener(IPAddress.Loopback, PrinterTls.CameraPort);
        listener.Start();
        try
        {
            var sample = CreateJpeg();
            var camera = Task.Run(async () =>
            {
                using var connection = await listener.AcceptTcpClientAsync(deadline.Token);
                await using var tls = new SslStream(connection.GetStream());
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = cert }, deadline.Token);
                var auth = new byte[80];
                await tls.ReadExactlyAsync(auth, deadline.Token);
                Require(BinaryPrimitives.ReadUInt32LittleEndian(auth) == 0x40 &&
                    Encoding.ASCII.GetString(auth.AsSpan(16, 4)) == "bblp" &&
                    Encoding.ASCII.GetString(auth.AsSpan(48, 8)) == Code, "P1S camera login packet");
                byte[] header = new byte[16];

                BinaryPrimitives.WriteInt32LittleEndian(header, sample.Length);
                await tls.WriteAsync(header, deadline.Token);
                await tls.WriteAsync(sample, deadline.Token);
            }, deadline.Token);

            using var stream = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
            var received = false;
            await P1sCamera.StreamAsync(profile, (jpeg, _) =>
            {
                received = jpeg.SequenceEqual(sample);
                stream.Cancel();
                return Task.CompletedTask;
            }, stream.Token);
            await camera;
            Require(received, "P1S camera JPEG stream over pinned TLS");
        }
        finally { listener.Stop(); }
        Console.WriteLine("PASS: loopback pinned TLS, wrong certificate and code, MQTT command acknowledgement, reconnect and camera stream.");
    }

    private sealed class ShiftedClock : TimeProvider
    {
        private long offset;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow.AddTicks(Interlocked.Read(ref offset));
        internal void Advance(TimeSpan span) => Interlocked.Add(ref offset, span.Ticks);
    }

    private static byte[] CreateJpeg()
    {
        var pixels = new byte[2 * 2 * 3];
        var image = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgr24, null, pixels, 6);
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }

    private static async Task WaitForStatus(LanPrinterService service, LanStatus expected, CancellationToken ct)
    {
        try { await WaitUntil(() => service.Status == expected, ct).WaitAsync(TimeSpan.FromSeconds(10), ct); }
        catch (TimeoutException) { throw new InvalidOperationException($"Expected {expected}, got {service.Status}."); }
    }

    private static async Task WaitUntil(Func<bool> ready, CancellationToken ct)
    {
        while (!ready()) await Task.Delay(25, ct);
    }

    private static PrinterSnapshot? Parse(P1sReports reports, string json, DateTimeOffset time)
    {
        using var document = JsonDocument.Parse(json);
        return reports.Merge(document.RootElement, time);
    }

    private static void Require(bool ok, string check)
    {
        if (!ok) throw new InvalidOperationException(check);
    }
}
