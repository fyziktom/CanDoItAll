using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using CanDoItAll.Modules.Workbench;

namespace CanDoItAll.Tests.Playwright;

internal sealed class TransferScannerFixture : IDisposable {
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    internal TransferScannerFixture() => listener.Start();
    internal int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    internal Task VerifyScanAsync(string expectedDigest, bool clean, CancellationToken token) =>
        ScanAsync(expectedDigest, clean, token);

    internal Task<string> ScanGeneratedFileAsync(CancellationToken token) => ScanAsync(null, true, token);

    private async Task<string> ScanAsync(string? expectedDigest, bool clean, CancellationToken token) {
        using var client = await listener.AcceptTcpClientAsync(token);
        using var stream = client.GetStream();
        var command = new byte[10];
        await stream.ReadExactlyAsync(command, token);
        Assert.Equal("zINSTREAM\0", Encoding.ASCII.GetString(command));
        var endpoint = Environment.GetEnvironmentVariable("CANDOITALL_TESTS_CLAMD_PORT");
        using var daemon = endpoint is null ? null : new TcpClient();
        if (daemon is not null) {
            var port = int.Parse(endpoint!, System.Globalization.CultureInfo.InvariantCulture);
            Assert.InRange(port, 1, 65535);
            await daemon.ConnectAsync(IPAddress.Loopback, port, token);
        }
        using var upstream = daemon?.GetStream();
        if (upstream is not null) {
            await upstream.WriteAsync(command, token);
        }
        using var content = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var header = new byte[4];
        int total = 0;
        while (true) {
            await stream.ReadExactlyAsync(header, token);
            if (upstream is not null) {
                await upstream.WriteAsync(header, token);
            }
            var length = BinaryPrimitives.ReadInt32BigEndian(header);
            if (length == 0) {
                break;
            }
            Assert.InRange(length, 1, SharedSubmissionArchive.MaximumBytes - total);
            var block = new byte[length];
            await stream.ReadExactlyAsync(block, token);
            if (upstream is not null) {
                await upstream.WriteAsync(block, token);
            }
            content.AppendData(block);
            total += length;
        }
        Assert.True(total > 0);
        var digest = Convert.ToHexString(content.GetHashAndReset());
        if (expectedDigest is not null) {
            Assert.Equal(expectedDigest, digest);
        }
        if (upstream is null) {
            await stream.WriteAsync(Encoding.ASCII.GetBytes(clean ? "stream: OK\0" : "stream: SyntheticMarker FOUND\0"), token);
            return digest;
        }
        var reply = new byte[1024];
        var offset = 0;
        while (offset < reply.Length) {
            await upstream.ReadExactlyAsync(reply.AsMemory(offset, 1), token);
            if (reply[offset++] == 0) {
                var verdict = Encoding.ASCII.GetString(reply, 0, offset - 1);
                if (clean) {
                    Assert.Equal("stream: OK", verdict);
                } else {
                    Assert.Contains("CanDoItAllFixture", verdict, StringComparison.Ordinal);
                    Assert.EndsWith(" FOUND", verdict, StringComparison.Ordinal);
                }
                await stream.WriteAsync(reply.AsMemory(0, offset), token);
                return digest;
            }
        }
        throw new InvalidDataException("Unexpected ClamAV response.");
    }

    public void Dispose() => listener.Stop();
}
