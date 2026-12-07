using System.Net.Sockets;

namespace Urg3d.Transport;

internal sealed class TcpConnection : IDisposable
{
    private readonly TcpClient client = new() { NoDelay = true };
    internal NetworkStream Stream => client.GetStream();
    internal ValueTask ConnectAsync(string host, int port, CancellationToken cancellationToken)
        => client.ConnectAsync(host, port, cancellationToken);
    public void Dispose() => client.Dispose();
}
