using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Urg3d.Tests;

public sealed class ClientTests
{
    [Theory]
    [InlineData("YVT-35LX-F0")]
    [InlineData("YVT-35LX-FK")]
    [InlineData("YVT-35LX")]
    public async Task QueriesVersionAcrossUnrelatedAndFragmentedPackets(string product)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var server = Task.Run(async () =>
        {
            using var peer = await listener.AcceptTcpClientAsync(deadline.Token);
            var stream = peer.GetStream();
            byte[] command = new byte[4];
            await stream.ReadExactlyAsync(command, deadline.Token);
            Assert.Equal("VER\n", Encoding.ASCII.GetString(command));
            await stream.WriteAsync(Packets.Create("_ri", "unrelated"), deadline.Token);
            foreach (byte value in Packets.Create(payload: Packets.Version.Replace("prod:YVT-35LX\n", $"prod:{product}\n")))
                await stream.WriteAsync(new byte[] { value }, deadline.Token);
        });
        await using var client = new Urg3dClient();
        await client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, deadline.Token);
        var info = await client.GetSensorInfoAsync(deadline.Token);
        Assert.Equal("TEST-ONLY", info.SerialNumber);
        Assert.Equal(product, info.Product);
        Assert.Equal("VSSP 2.1", info.ProtocolVersion);
        await server;
    }

    [Fact]
    public async Task IgnoresTimeoutNotificationsOutsideAcquisition()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var server = Task.Run(async () =>
        {
            using var peer = await listener.AcceptTcpClientAsync(deadline.Token);
            var stream = peer.GetStream();
            // A busy YVT-35LX-FK can send these right after a connection opens, before any command.
            foreach (var (status, text) in new[] { ("021", "Internal process overload timeout\n"), ("022", "Transmission timeout\n") })
            {
                byte[] notice = Packets.Create("_er", text);
                Encoding.ASCII.GetBytes(status).CopyTo(notice.AsSpan(8));
                await stream.WriteAsync(notice, deadline.Token);
            }
            await stream.ReadExactlyAsync(new byte[4], deadline.Token);
            await stream.WriteAsync(Packets.Create(payload: Packets.Version), deadline.Token);
        });
        await using var client = new Urg3dClient();
        await client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, deadline.Token);
        await Task.Delay(200, deadline.Token); // let the notifications arrive before the command
        Assert.Equal("TEST-ONLY", (await client.GetSensorInfoAsync(deadline.Token)).SerialNumber);
        await server;
    }

    [Theory]
    [InlineData("ERR")]
    [InlineData("_er")]
    public async Task ReportsSensorErrorsAndClosesConnection(string type)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var server = Task.Run(async () =>
        {
            using var peer = await listener.AcceptTcpClientAsync(deadline.Token);
            await peer.GetStream().ReadExactlyAsync(new byte[4], deadline.Token);
            await peer.GetStream().WriteAsync(Packets.Create(type, "failed"), deadline.Token);
        });
        await using var client = new Urg3dClient();
        await client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, deadline.Token);
        var error = await Assert.ThrowsAsync<Urg3dSensorException>(() => client.GetSensorInfoAsync(deadline.Token));
        Assert.Equal(type, error.PacketType);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetSensorInfoAsync(deadline.Token));
        await server;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TimeoutAndCancellationInvalidateSession(bool cancel)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var requestCancellation = new CancellationTokenSource();
        var server = Task.Run(async () =>
        {
            using var peer = await listener.AcceptTcpClientAsync(deadline.Token);
            await peer.GetStream().ReadExactlyAsync(new byte[4], deadline.Token);
            if (cancel) requestCancellation.Cancel();
            // Client must close the TCP session after timeout or cancellation.
            Assert.Equal(0, await peer.GetStream().ReadAsync(new byte[1], deadline.Token));
        });
        await using var client = new Urg3dClient(TimeSpan.FromSeconds(1));
        await client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, deadline.Token);
        if (cancel)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetSensorInfoAsync(requestCancellation.Token));
        else
            await Assert.ThrowsAsync<TimeoutException>(() => client.GetSensorInfoAsync(deadline.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetSensorInfoAsync(deadline.Token));
        await server;
    }

    [Fact]
    public async Task RestartAcceptsEmptyReplyThenCloses()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var server = Task.Run(async () =>
        {
            using var peer = await listener.AcceptTcpClientAsync(deadline.Token);
            byte[] command = new byte[4];
            await peer.GetStream().ReadExactlyAsync(command, deadline.Token);
            Assert.Equal("RST\n", Encoding.ASCII.GetString(command));
            // Recorded YVT-35LX-FK behavior: header-only RST:000 reply, then the sensor closes TCP.
            await peer.GetStream().WriteAsync(Packets.Create("RST", ""), deadline.Token);
        });
        await using var client = new Urg3dClient();
        await client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, deadline.Token);
        await client.RestartAsync(deadline.Token);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetSensorInfoAsync(deadline.Token));
        await server;
    }

    [Fact]
    public async Task DisposedClientCannotReconnect()
    {
        var client = new Urg3dClient();
        await client.DisposeAsync();
        await client.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.ConnectAsync("localhost"));
    }
}
