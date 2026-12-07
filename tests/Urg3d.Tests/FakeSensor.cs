using System.Net;
using System.Net.Sockets;

namespace Urg3d.Tests;

// A loopback TCP server that plays the sensor's side of one connection.
internal sealed class FakeSensor : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);

    internal FakeSensor(Func<NetworkStream, CancellationToken, Task> serve, int timeoutSeconds = 10)
    {
        listener.Start();
        Deadline = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        Server = Task.Run(async () =>
        {
            using var peer = await listener.AcceptTcpClientAsync(Deadline.Token);
            await serve(peer.GetStream(), Deadline.Token);
        });
    }

    internal CancellationTokenSource Deadline { get; }
    internal Task Server { get; }

    internal Task ConnectAsync(Urg3dClient client) => client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, Deadline.Token);

    public void Dispose()
    {
        listener.Stop();
        Deadline.Dispose();
    }
}
