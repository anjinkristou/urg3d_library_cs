using System.Net;
using System.Net.Sockets;

namespace Urg3d.Tests;

// A loopback TCP server that plays the sensor's side of one or more sequential connections.
internal sealed class FakeSensor : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);

    internal FakeSensor(Func<NetworkStream, CancellationToken, Task> serve, int timeoutSeconds = 10, int connections = 1)
    {
        listener.Start();
        Deadline = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        Server = Task.Run(async () =>
        {
            for (int i = 0; i < connections; i++)
            {
                using var peer = await listener.AcceptTcpClientAsync(Deadline.Token);
                await serve(peer.GetStream(), Deadline.Token);
            }
        });
    }

    internal CancellationTokenSource Deadline { get; }
    internal Task Server { get; }

    internal int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    internal Task ConnectAsync(Urg3dClient client, string host = "127.0.0.1") => client.ConnectAsync(host, Port, Deadline.Token);

    public void Dispose()
    {
        listener.Stop();
        Deadline.Dispose();
    }
}
