using System.Globalization;
using System.Text.Json;
using BambuPulse.Core;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Adapter;
using MQTTnet.Formatter;
using MQTTnet.Protocol;

namespace BambuPulse.Infrastructure.Lan;

public sealed class LanPrinterService(TimeProvider clock) : IPrinterTelemetryService, IDisposable
{
    private readonly object gate = new();
    private LanProfile? profile;
    private CancellationTokenSource? lifetime;
    private IMqttClient? client;
    private PrinterSnapshot? snapshot;
    private LanStatus status;
    private DateTimeOffset lastReport;
    private PendingCommand? pending;
    private int sequence = System.Security.Cryptography.RandomNumberGenerator.GetInt32(1000, 1000000000);

    public event Action<PrinterSnapshot, DateTimeOffset>? ReportReceived;

    public LanProfile? Profile { get { lock (gate) return profile; } }
    public LanStatus Status { get { lock (gate) return status; } }

    public IReadOnlyList<PrinterSnapshot> GetSnapshot()
    {
        lock (gate) return snapshot is { } data ? [data] : [];
    }

    public void Start(LanProfile configuration)
    {
        lock (gate)
        {
            Stop();
            profile = configuration;
            snapshot = P1sReports.Empty(configuration.Endpoint);
            status = LanStatus.Connecting;
            var source = lifetime = new CancellationTokenSource();
            _ = Task.Run(async () =>
            {
                try { await RunAsync(configuration, source.Token); }
                finally
                {
                    lock (gate)
                    {
                        if (lifetime == source) lifetime = null;
                        source.Dispose();
                    }
                }
            });
        }
    }

    public void Stop()
    {
        lock (gate)
        {
            lifetime?.Cancel();
            lifetime = null;
            snapshot = null;
            profile = null;
            client = null;
            status = LanStatus.Disconnected;
            pending?.Reply.TrySetResult(CommandResult.Unavailable);
            pending = null;
        }
    }

    public bool TryUpdateSettings(LanProfile configuration)
    {
        lock (gate)
        {
            if (profile is not { } current || current.Endpoint.Serial != configuration.Endpoint.Serial ||
                current.Endpoint.Address != configuration.Endpoint.Address || current.ProtectedCode != configuration.ProtectedCode ||
                current.MqttPin != configuration.MqttPin)
                return false;

            profile = configuration;
            if (snapshot is not null) snapshot = snapshot with { Name = configuration.Endpoint.Name };
            return true;
        }
    }

    public void UpdateCameraPin(string? pin)
    {
        lock (gate) if (profile is not null) profile = profile with { CameraPin = pin };
    }

    public bool CanSend(PrinterAction action, int speed = 0)
    {
        lock (gate) return CanSendLocked(action, speed);
    }

    private bool CanSendLocked(PrinterAction action, int speed) => pending is null &&
        profile?.Endpoint.AllowControls == true && client?.IsConnected == true && status == LanStatus.Online &&
        clock.GetUtcNow() - lastReport <= TimeSpan.FromSeconds(60) &&
        snapshot is { AuthorizationRequired: not true, State: not (PrintState.Offline or PrintState.Unknown) } current && LanCommands.IsAvailable(current, action, speed);

    public async Task<CommandResult> SendAsync(PrinterSnapshot expected, PrinterAction action, int speed = 0)
    {
        PendingCommand request;
        IMqttClient mqtt;
        string serial;
        string payload;
        lock (gate)
        {
            if (!CanSendLocked(action, speed) || snapshot is not { } current ||
                current.Id != expected.Id || current.JobId != expected.JobId || current.Job != expected.Job)
                return CommandResult.Unavailable;

            mqtt = client!;
            serial = current.Id;
            var id = Interlocked.Increment(ref sequence).ToString(CultureInfo.InvariantCulture);
            var encoded = LanCommands.Encode(action, speed, id);
            request = new(id, encoded.Section, encoded.Name, current, action, speed);
            pending = request;
            payload = encoded.Payload;
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(14));
            var result = await PublishAsync(mqtt, serial, payload, timeout.Token);
            if (!result.IsSuccess) return CommandResult.Rejected;
            return await request.Reply.Task.WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException) { return CommandResult.TimedOut; }
        catch (Exception e) when (e is MQTTnet.Exceptions.MqttCommunicationException or InvalidOperationException)
        {
            return CommandResult.Unavailable;
        }
        finally
        {
            lock (gate) if (pending == request) pending = null;
        }
    }

    private async Task RunAsync(LanProfile configuration, CancellationToken token)
    {
        var endpoint = configuration.Endpoint;
        var backoff = 2;
        while (!token.IsCancellationRequested)
        {
            var mismatch = false;
            var didReport = false;
            using var mqtt = new MqttFactory().CreateMqttClient();
            var reports = new P1sReports(endpoint);
            mqtt.ApplicationMessageReceivedAsync += message =>
            {
                if (message.ApplicationMessage.Topic == ReportTopic(endpoint.Serial) &&
                    message.ApplicationMessage.PayloadSegment.Count is > 0 and <= 256 * 1024)
                    Receive(message.ApplicationMessage.PayloadSegment, reports, token, () => didReport = true);
                return Task.CompletedTask;
            };
            try
            {
                var options = new MqttClientOptionsBuilder()
                    .WithTcpServer(endpoint.Address, PrinterTls.MqttPort)
                    .WithClientId("bp-" + Guid.NewGuid().ToString("N")[..20])
                    .WithProtocolVersion(MqttProtocolVersion.V311)
                    .WithCredentials("bblp", LanProfileStore.ReadCode(configuration))
                    .WithCleanSession()
                    .WithKeepAlivePeriod(TimeSpan.FromSeconds(20))
                    .WithTimeout(TimeSpan.FromSeconds(9))
                    .WithTlsOptions(tls =>
                    {
                        tls.UseTls();
                        tls.WithCertificateValidationHandler(context =>
                        {
                            var matches = PrinterTls.Matches(context.Certificate, configuration.MqttPin);
                            mismatch = !matches;
                            return matches;
                        });
                    }).Build();
                using var startup = CancellationTokenSource.CreateLinkedTokenSource(token);
                startup.CancelAfter(TimeSpan.FromSeconds(12));
                var connected = await mqtt.ConnectAsync(options, startup.Token);
                if (connected.ResultCode != MqttClientConnectResultCode.Success)
                {
                    SetStatus(connected.ResultCode is MqttClientConnectResultCode.NotAuthorized
                        or MqttClientConnectResultCode.BadUserNameOrPassword ? LanStatus.AccessDenied : LanStatus.Error, token);
                    return;
                }

                lock (gate)
                {
                    if (token.IsCancellationRequested) return;
                    client = mqtt;
                    snapshot = P1sReports.Empty((profile ?? configuration).Endpoint);
                    status = LanStatus.WaitingForData;
                    lastReport = clock.GetUtcNow();
                }

                var subscription = new MqttClientSubscribeOptionsBuilder()
                    .WithTopicFilter(ReportTopic(endpoint.Serial), MqttQualityOfServiceLevel.AtLeastOnce).Build();
                var subscribed = await mqtt.SubscribeAsync(subscription, startup.Token);
                if (subscribed.Items.Any(item => (int)item.ResultCode >= 128))
                {
                    SetStatus(LanStatus.AccessDenied, token);
                    return;
                }

                const string request = """{"pushing":{"sequence_id":"0","command":"pushall"}}""";
                await RequestReportAsync(mqtt, endpoint.Serial, request, token);
                var requestedAt = clock.GetUtcNow();
                var lastProbe = requestedAt;
                while (mqtt.IsConnected)
                {
                    await Task.Delay(TimeSpan.FromSeconds(3), token);
                    if (!mqtt.IsConnected) break;
                    var now = clock.GetUtcNow();
                    TimeSpan silence;
                    lock (gate)
                    {
                        if (token.IsCancellationRequested) return;
                        silence = now - lastReport;
                        if (didReport && silence > TimeSpan.FromSeconds(90)) status = LanStatus.Stale;
                    }

                    // An idle printer can stop publishing reports while MQTT still responds.
                    if (silence > TimeSpan.FromMinutes(7) && now - lastProbe >= TimeSpan.FromMinutes(1))
                    {
                        using var probe = CancellationTokenSource.CreateLinkedTokenSource(token);
                        probe.CancelAfter(TimeSpan.FromSeconds(9));
                        await mqtt.PingAsync(probe.Token);
                        lastProbe = now;
                    }

                    if (silence > TimeSpan.FromMinutes(2) && now - requestedAt >= TimeSpan.FromMinutes(5))
                    {
                        await RequestReportAsync(mqtt, endpoint.Serial, request, token);
                        requestedAt = now;
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception) when (mismatch)
            {
                SetStatus(LanStatus.IdentityChanged, token);
                return;
            }
            catch (MqttConnectingFailedException e) when (e.ResultCode is MqttClientConnectResultCode.NotAuthorized
                or MqttClientConnectResultCode.BadUserNameOrPassword)
            {
                SetStatus(LanStatus.AccessDenied, token);
                return;
            }
            catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or FormatException or InvalidDataException)
            {
                SetStatus(LanStatus.AccessDenied, token);
                return;
            }
            catch (Exception e) when (e is MQTTnet.Exceptions.MqttCommunicationException or
                System.Net.Sockets.SocketException or System.IO.IOException or TimeoutException or OperationCanceledException)
            {
                System.Diagnostics.Trace.TraceWarning("BambuPulse LAN session ended ({0}).", e.GetType().Name);
            }
            finally
            {
                lock (gate)
                {
                    if (client == mqtt)
                    {
                        client = null;
                        pending?.Reply.TrySetResult(CommandResult.Unavailable);
                        pending = null;
                    }
                }
            }

            if (token.IsCancellationRequested) return;
            SetStatus(LanStatus.Reconnecting, token);
            if (didReport) backoff = 2;
            try { await Task.Delay(TimeSpan.FromSeconds(backoff), token); }
            catch (OperationCanceledException) { return; }
            backoff = Math.Min(60, backoff * 2);
        }
    }

    private void Receive(ArraySegment<byte> payload, P1sReports reports, CancellationToken token, Action reportSeen)
    {
        try
        {
            using var document = JsonDocument.Parse(new ReadOnlyMemory<byte>(payload.Array!, payload.Offset, payload.Count));
            var now = clock.GetUtcNow();
            PrinterSnapshot? next;
            lock (gate)
            {
                if (token.IsCancellationRequested || status is not (LanStatus.WaitingForData or LanStatus.Online or LanStatus.Stale)) return;
                var root = document.RootElement;
                var waiting = pending;
                if (waiting is not null) ReadReply(root, waiting);

                next = reports.Merge(root, now);
                if (next is null) return;
                reportSeen();
                if (profile is { } settings && next.Name != settings.Endpoint.Name)
                    next = next with { Name = settings.Endpoint.Name };
                snapshot = next;
                lastReport = now;
                status = LanStatus.Online;
                if (waiting is not null && LanCommands.Observed(next, waiting.Previous, waiting.Action, waiting.Speed))
                    waiting.Reply.TrySetResult(CommandResult.Observed);
            }

            ReportReceived?.Invoke(next, now);
        }
        catch (JsonException) { }
    }

    private static void ReadReply(JsonElement root, PendingCommand waiting)
    {
        var reply = P1sReports.Get(root, waiting.Section);
        if (P1sReports.Text(reply, "sequence_id") != waiting.Sequence ||
            P1sReports.Text(reply, "command") != waiting.Name) return;
        var result = P1sReports.Text(reply, "result")?.ToLowerInvariant();
        var error = P1sReports.Text(reply, "err_code");
        if (result is "fail" or "failed" or "failure" or "error" || error is not null and not "0")
            waiting.Reply.TrySetResult(CommandResult.Rejected);
        else if (result is "success" or "ok" or "0")
            waiting.Reply.TrySetResult(CommandResult.Acknowledged);
    }

    private void SetStatus(LanStatus state, CancellationToken token)
    {
        lock (gate)
        {
            if (token.IsCancellationRequested) return;
            status = state;
            if (profile is not null) snapshot = P1sReports.Empty(profile.Endpoint);
        }
    }

    private static async Task RequestReportAsync(IMqttClient mqtt, string serial, string request, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try { await PublishAsync(mqtt, serial, request, timeout.Token); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        catch (MQTTnet.Exceptions.MqttCommunicationException) when (mqtt.IsConnected) { }
    }

    private static string ReportTopic(string serial) => $"device/{serial}/report";

    private static Task<MqttClientPublishResult> PublishAsync(IMqttClient mqtt, string serial, string payload, CancellationToken ct) =>
        mqtt.PublishAsync(new MqttApplicationMessageBuilder().WithTopic($"device/{serial}/request")
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).WithPayload(payload).Build(), ct);

    public void Dispose() => Stop();

    private sealed record PendingCommand(string Sequence, string Section, string Name, PrinterSnapshot Previous,
        PrinterAction Action, int Speed)
    {
        internal TaskCompletionSource<CommandResult> Reply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
