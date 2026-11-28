using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace BambuPulse.Infrastructure.Lan;

public sealed partial record PrinterEndpoint(string Name, string Address, string Serial, bool AllowControls)
{
    public static bool TryCreate(string name, string address, string serial, bool allowControls, out PrinterEndpoint endpoint)
    {
        endpoint = null!;
        if (!IPAddress.TryParse(address.Trim(), out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
            return false;

        var bytes = ip.GetAddressBytes();
        var local = bytes[0] == 10 || bytes[0] == 172 && bytes[1] is >= 16 and <= 31 ||
                    bytes[0] == 192 && bytes[1] == 168 || bytes[0] == 169 && bytes[1] == 254;
        serial = serial.Trim().ToUpperInvariant();
        if (!local || !SerialPattern().IsMatch(serial) || name.Trim().Length is < 1 or > 60) return false;

        endpoint = new(name.Trim(), ip.ToString(), serial, allowControls);
        return true;
    }

    public static bool ValidAccessCode(string code) => CodePattern().IsMatch(code);

    [GeneratedRegex(@"\A[A-Z0-9]{8,32}\z", RegexOptions.CultureInvariant)]
    private static partial Regex SerialPattern();

    [GeneratedRegex(@"\A[A-Za-z0-9]{8}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
}

public sealed record LanProfile(PrinterEndpoint Endpoint, string ProtectedCode, string MqttPin, string? CameraPin)
{
    public override string ToString() => nameof(LanProfile);
}

public sealed class PrinterIdentityException : AuthenticationException
{
    public PrinterIdentityException() : base("Printer certificate changed or was unavailable.") { }
}

public static class PrinterTls
{
    public const int MqttPort = 8883;
    public const int CameraPort = 6000;

    public static async Task<string> ReadFingerprintAsync(PrinterEndpoint endpoint, int port, CancellationToken cancellation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(endpoint.Address, port, deadline.Token);
        string? fingerprint = null;
        await using var tls = new SslStream(tcp.GetStream(), false, (_, certificate, _, _) =>
        {
            fingerprint = certificate?.GetCertHashString(HashAlgorithmName.SHA256);
            return fingerprint is not null;
        });
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = endpoint.Address }, deadline.Token);
        return fingerprint ?? throw new PrinterIdentityException();
    }

    internal static bool Matches(System.Security.Cryptography.X509Certificates.X509Certificate? certificate, string pin)
        => certificate is not null && string.Equals(certificate.GetCertHashString(HashAlgorithmName.SHA256), pin,
            StringComparison.OrdinalIgnoreCase);
}
