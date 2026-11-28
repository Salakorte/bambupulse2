using System.Buffers.Binary;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;

namespace BambuPulse.Infrastructure.Lan;

public enum CameraFailure
{
    PortUnavailable,
    SecureConnection,
    FirstFrameTimeout,
    FirstFrameClosed,
    StreamInterrupted,
    InvalidFrame
}

public sealed class CameraStreamException(CameraFailure failure, Exception? inner = null) : IOException(failure.ToString(), inner)
{
    public CameraFailure Failure { get; } = failure;
}

public static class P1sCamera
{
    public static async Task StreamAsync(LanProfile profile, Func<byte[], CancellationToken, Task> onFrame,
        CancellationToken cancellation)
    {
        if (profile.CameraPin is not { } pin) throw new PrinterIdentityException();

        using var tcp = new TcpClient();
        using var abort = cancellation.Register(static connection => ((TcpClient)connection!).Dispose(), tcp);
        await AtStageAsync(ct => tcp.ConnectAsync(profile.Endpoint.Address, PrinterTls.CameraPort, ct).AsTask(),
            CameraFailure.PortUnavailable, TimeSpan.FromSeconds(4), cancellation);

        var rejectedCertificate = false;
        await using var tls = new SslStream(tcp.GetStream(), false, (_, certificate, _, _) =>
        {
            rejectedCertificate = !PrinterTls.Matches(certificate, pin);
            return !rejectedCertificate;
        });
        try
        {
            await AtStageAsync(ct => tls.AuthenticateAsClientAsync(
                new SslClientAuthenticationOptions { TargetHost = profile.Endpoint.Address }, ct),
                CameraFailure.SecureConnection, TimeSpan.FromSeconds(5), cancellation);
        }
        catch (CameraStreamException) when (rejectedCertificate)
        {
            throw new PrinterIdentityException();
        }

        var auth = new byte[80];
        BinaryPrimitives.WriteUInt32LittleEndian(auth, 0x40);
        BinaryPrimitives.WriteUInt32LittleEndian(auth.AsSpan(4), 0x3000);
        Encoding.ASCII.GetBytes("bblp", auth.AsSpan(16, 32));
        Encoding.ASCII.GetBytes(LanProfileStore.ReadCode(profile), auth.AsSpan(48, 32));
        try
        {
            await AtStageAsync(ct => tls.WriteAsync(auth, ct).AsTask(),
                CameraFailure.FirstFrameClosed, TimeSpan.FromSeconds(4), cancellation);
        }
        finally { CryptographicOperations.ZeroMemory(auth); }

        var header = new byte[16];
        var first = true;
        while (!cancellation.IsCancellationRequested)
        {
            var frame = await ReadFrameAsync(tls, header, first, cancellation);
            await onFrame(frame, cancellation);
            first = false;
        }
    }

    private static async Task<byte[]> ReadFrameAsync(SslStream tls, byte[] header, bool first, CancellationToken cancellation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(first ? 9 : 20));
        try
        {
            await tls.ReadExactlyAsync(header, deadline.Token);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(header) & 0x00ff_ffff;
            if (size is < 4 or > 8 * 1024 * 1024)
                throw new CameraStreamException(CameraFailure.InvalidFrame);

            var frame = new byte[(int)size];
            await tls.ReadExactlyAsync(frame, deadline.Token);
            if (frame[0] != 0xff || frame[1] != 0xd8)
                throw new CameraStreamException(CameraFailure.InvalidFrame);
            return frame;
        }
        catch (OperationCanceledException error) when (!cancellation.IsCancellationRequested)
        {
            throw new CameraStreamException(first ? CameraFailure.FirstFrameTimeout : CameraFailure.StreamInterrupted, error);
        }
        catch (IOException error) when (error is not CameraStreamException && !cancellation.IsCancellationRequested)
        {
            throw new CameraStreamException(first ? CameraFailure.FirstFrameClosed : CameraFailure.StreamInterrupted, error);
        }
    }

    private static async Task AtStageAsync(Func<CancellationToken, Task> action, CameraFailure failure,
        TimeSpan timeout, CancellationToken cancellation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(timeout);
        try { await action(deadline.Token); }
        catch (Exception error) when (!cancellation.IsCancellationRequested &&
            error is SocketException or IOException or AuthenticationException or OperationCanceledException)
        {
            throw new CameraStreamException(failure, error);
        }
    }
}
