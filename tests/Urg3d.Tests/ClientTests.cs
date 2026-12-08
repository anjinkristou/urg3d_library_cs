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
        using var sensor = new FakeSensor(async (stream, ct) =>
        {
            byte[] command = new byte[4];
            await stream.ReadExactlyAsync(command, ct);
            Assert.Equal("VER\n", Encoding.ASCII.GetString(command));
            await stream.WriteAsync(Packets.Create("_ri", "unrelated"), ct);
            foreach (byte value in Packets.Create(payload: Packets.Version.Replace("prod:YVT-35LX\n", $"prod:{product}\n")))
                await stream.WriteAsync(new byte[] { value }, ct);
        });
        var deadline = sensor.Deadline;
        await using var client = new Urg3dClient();
        await sensor.ConnectAsync(client);
        var info = await client.GetSensorInfoAsync(deadline.Token);
        Assert.Equal("TEST-ONLY", info.SerialNumber);
        Assert.Equal(product, info.Product);
        Assert.Equal("VSSP 2.1", info.ProtocolVersion);
        await sensor.Server;
    }

    [Fact]
    public async Task IgnoresTimeoutNotificationsOutsideAcquisition()
    {
        using var sensor = new FakeSensor(async (stream, ct) =>
        {
            // A busy YVT-35LX-FK can send these right after a connection opens, before any command.
            foreach (var (status, text) in new[] { ("021", "Internal process overload timeout\n"), ("022", "Transmission timeout\n") })
            {
                await stream.WriteAsync(Packets.Create("_er", text, status: status), ct);
            }
            await stream.ReadExactlyAsync(new byte[4], ct);
            await stream.WriteAsync(Packets.Create(payload: Packets.Version), ct);
        });
        var deadline = sensor.Deadline;
        await using var client = new Urg3dClient();
        await sensor.ConnectAsync(client);
        await Task.Delay(200, deadline.Token); // let the notifications arrive before the command
        Assert.Equal("TEST-ONLY", (await client.GetSensorInfoAsync(deadline.Token)).SerialNumber);
        await sensor.Server;
    }

    [Theory]
    [InlineData("ERR")]
    [InlineData("_er")]
    public async Task ReportsSensorErrorsAndClosesConnection(string type)
    {
        using var sensor = new FakeSensor(async (stream, ct) =>
        {
            await stream.ReadExactlyAsync(new byte[4], ct);
            await stream.WriteAsync(Packets.Create(type, "failed"), ct);
        });
        var deadline = sensor.Deadline;
        await using var client = new Urg3dClient();
        await sensor.ConnectAsync(client);
        var error = await Assert.ThrowsAsync<Urg3dSensorException>(() => client.GetSensorInfoAsync(deadline.Token));
        Assert.Equal(type, error.PacketType);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetSensorInfoAsync(deadline.Token));
        await sensor.Server;
    }

    [Fact]
    public async Task RejectedCommandLeavesTheConnectionOpen()
    {
        using var sensor = new FakeSensor(async (stream, ct) =>
        {
            await stream.ReadExactlyAsync(new byte[8], ct); // GET:xyz
            await stream.WriteAsync(Packets.Create("GET", "GET:xyz\nUnknown parameter\n", status: "001"), ct);
            await stream.ReadExactlyAsync(new byte[4], ct);
            await stream.WriteAsync(Packets.Create(payload: Packets.Version), ct);
        });
        var deadline = sensor.Deadline;
        await using var client = new Urg3dClient();
        await sensor.ConnectAsync(client);
        var error = await Assert.ThrowsAsync<Urg3dSensorException>(() => client.SendCommandAsync("GET:xyz", deadline.Token));
        Assert.Equal("001", error.Status);
        Assert.Equal("TEST-ONLY", (await client.GetSensorInfoAsync(deadline.Token)).SerialNumber);
        await sensor.Server;
    }

    [Fact]
    public async Task RefusedInterlaceKeepsTheClientUsable()
    {
        using var sensor = FixtureSensor.Start();
        await using var client = new Urg3dClient();
        await sensor.ConnectAsync(client);
        await client.InitializeAsync(sensor.Deadline.Token);
        await Assert.ThrowsAsync<Urg3dSensorException>(() => client.SetInterlaceAsync(4, 1, sensor.Deadline.Token));
        Assert.Equal(new(1, 1), await client.GetInterlaceAsync(sensor.Deadline.Token));
        await client.SetInterlaceAsync(2, 2, sensor.Deadline.Token); // calibration was reloaded, so no new InitializeAsync
        await client.StartAsync(cancellationToken: sensor.Deadline.Token);
        await foreach (var frame in client.ReadFramesAsync(sensor.Deadline.Token))
        {
            Assert.Equal(2, frame.Lines.Max(l => l.VerticalInterlace));
            break;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TimeoutAndCancellationInvalidateSession(bool cancel)
    {
        using var requestCancellation = new CancellationTokenSource();
        using var sensor = new FakeSensor(async (stream, ct) =>
        {
            await stream.ReadExactlyAsync(new byte[4], ct);
            if (cancel) requestCancellation.Cancel();
            // Client must close the TCP session after timeout or cancellation.
            Assert.Equal(0, await stream.ReadAsync(new byte[1], ct));
        });
        var deadline = sensor.Deadline;
        await using var client = new Urg3dClient(TimeSpan.FromSeconds(1));
        await sensor.ConnectAsync(client);
        if (cancel)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetSensorInfoAsync(requestCancellation.Token));
        else
            await Assert.ThrowsAsync<TimeoutException>(() => client.GetSensorInfoAsync(deadline.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetSensorInfoAsync(deadline.Token));
        await sensor.Server;
    }

    [Fact]
    public async Task RestartAcceptsEmptyReplyThenCloses()
    {
        using var sensor = new FakeSensor(async (stream, ct) =>
        {
            byte[] command = new byte[4];
            await stream.ReadExactlyAsync(command, ct);
            Assert.Equal("RST\n", Encoding.ASCII.GetString(command));
            // Recorded YVT-35LX-FK behavior: header-only RST:000 reply, then the sensor closes TCP.
            await stream.WriteAsync(Packets.Create("RST", ""), ct);
        });
        var deadline = sensor.Deadline;
        await using var client = new Urg3dClient();
        await sensor.ConnectAsync(client);
        await client.RestartAsync(deadline.Token);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetSensorInfoAsync(deadline.Token));
        await sensor.Server;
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
