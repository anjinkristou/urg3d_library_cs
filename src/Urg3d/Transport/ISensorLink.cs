using System.Threading.Channels;
using Urg3d.Protocol;

namespace Urg3d.Transport;

// What a session talks to: the sensor over TCP, or a recording played back.
internal interface ISensorLink : IDisposable
{
    ValueTask SendAsync(byte[] command, CancellationToken ct);

    ValueTask<VsspPacket> ReceiveAsync(CancellationToken ct);

    /// <summary>The session's measurement queue while acquiring, or null; a recording plays its measurements straight into it.</summary>
    void Measuring(ChannelWriter<VsspPacket>? measurementQueue);
}
