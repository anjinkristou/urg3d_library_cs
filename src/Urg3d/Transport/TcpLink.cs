using System.Net.Sockets;
using System.Threading.Channels;
using Urg3d.Protocol;
using Urg3d.Recording;

namespace Urg3d.Transport;

// The sensor over TCP, optionally recording everything sent and received.
internal sealed class TcpLink : ISensorLink
{
    private readonly TcpClient client;
    private readonly BufferedStream input; // header and body usually arrive in one socket read
    private readonly RecordingWriter? recorder;

    private TcpLink(TcpClient client, RecordingWriter? recorder)
    {
        this.client = client;
        this.recorder = recorder;
        input = new BufferedStream(client.GetStream(), 65536);
    }

    public void Measuring(ChannelWriter<VsspPacket>? measurementQueue) { }

    internal static Task<TcpLink> ConnectAsync(string host, int port, string? recordPath, CancellationToken ct) =>
        ConnectAsync(host, port, recordPath is null ? null : () => RecordingWriter.Create(recordPath), ct);

    /// <summary>Connects, then creates the recorder, so a failed connection leaves no file behind.</summary>
    internal static async Task<TcpLink> ConnectAsync(string host, int port, Func<RecordingWriter>? createRecorder, CancellationToken ct)
    {
        var client = new TcpClient { NoDelay = true };
        try
        {
            await client.ConnectAsync(host, port, ct).ConfigureAwait(false);
            return new TcpLink(client, createRecorder?.Invoke());
        }
        catch { client.Dispose(); throw; }
    }

    public async ValueTask SendAsync(byte[] command, CancellationToken ct)
    {
        recorder?.WriteCommand(command);
        await client.GetStream().WriteAsync(command, ct).ConfigureAwait(false);
    }

    public async ValueTask<VsspPacket> ReceiveAsync(CancellationToken ct)
    {
        byte[] raw = await VsspPacketReader.ReadRawAsync(input, ct).ConfigureAwait(false);
        recorder?.WritePacket(raw);
        return VsspPacketReader.Parse(raw);
    }

    public void Dispose()
    {
        client.Dispose();
        recorder?.Dispose();
    }
}
