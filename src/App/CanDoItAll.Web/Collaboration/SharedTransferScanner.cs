using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using CanDoItAll.Modules.Workbench;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedTransferScanner(IOptions<SharedTransferOptions> options, ILogger<SharedTransferScanner> logger) : ISharedTransferScanner {
    public async Task<TransferScanVerdict> ScanAsync(ReadOnlyMemory<byte> archive, CancellationToken token) {
        if (options.Value.LocalClamAvPort is not { } port) {
            return TransferScanVerdict.Unavailable;
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var deadline = timeout.Token;
        try {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, deadline);
            await using var stream = client.GetStream();
            await stream.WriteAsync("zINSTREAM\0"u8.ToArray(), deadline);
            var header = new byte[sizeof(int)];
            while (!archive.IsEmpty) {
                var count = Math.Min(64 * 1024, archive.Length);
                BinaryPrimitives.WriteInt32BigEndian(header, count);
                await stream.WriteAsync(header, deadline);
                await stream.WriteAsync(archive[..count], deadline);
                archive = archive[count..];
            }
            Array.Clear(header);
            await stream.WriteAsync(header, deadline);
            var response = new byte[512];
            var received = 0;
            while (received < response.Length) {
                var count = await stream.ReadAsync(response.AsMemory(received), deadline);
                if (count == 0) {
                    break;
                }
                received += count;
                var end = Array.IndexOf(response, (byte)0, 0, received);
                if (end >= 0) {
                    var verdict = Encoding.ASCII.GetString(response, 0, end);
                    return verdict == "stream: OK" ? TransferScanVerdict.Clean :
                        verdict.StartsWith("stream: ", StringComparison.Ordinal) && verdict.EndsWith(" FOUND", StringComparison.Ordinal)
                        ? TransferScanVerdict.Threat : TransferScanVerdict.Unavailable;
                }
            }
        } catch (Exception error) when (error is IOException or SocketException || error is OperationCanceledException && !token.IsCancellationRequested) {
            logger.LogWarning("The configured transfer scanner did not complete the scan on loopback port {Port}.", port);
        }
        return TransferScanVerdict.Unavailable;
    }
}
