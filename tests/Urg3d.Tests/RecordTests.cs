using System.Text;
using Urg3d.Protocol;
using Urg3d.Recording;
using Urg3d.Transport;

namespace Urg3d.Tests;

public sealed class RecordTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("urg3d-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    internal static List<RecordingRecord> ReadAll(string path) => RecordingFileTests.ReadAll(new RecordingReader(path));

    private static IEnumerable<string> Commands(IEnumerable<RecordingRecord> records) =>
        records.Where(r => r.Kind == RecordKind.Command).Select(r => Encoding.ASCII.GetString(r.Data));

    [Fact]
    public async Task RecordsEveryCommandAndPacket()
    {
        string file = Path.Combine(folder, "session.urg3d");
        using var sensor = FixtureSensor.Start(notReadyPolls: 2);
        await using (var client = new Urg3dClient())
        {
            await sensor.ConnectAsync(client, $"127.0.0.1?record={file}");
            await client.WaitUntilReadyAsync(cancellationToken: sensor.Deadline.Token);
            await client.InitializeAsync(sensor.Deadline.Token);
            await client.StartAsync(cancellationToken: sensor.Deadline.Token);
            await foreach (var frame in client.ReadFramesAsync(sensor.Deadline.Token)) break;
        }
        await sensor.Server;

        var records = ReadAll(file);
        var commands = Commands(records).ToList();
        Assert.Equal(["GET:stat\n", "GET:stat\n", "GET:stat\n", "VER\n", "DAT:ro=0\n", "DAT:ri=0\n", "DAT:ax=0\n", "GET:_itl\n"], commands.Take(8));
        Assert.True(commands.IndexOf("DAT:ri=1\n") < commands.LastIndexOf("DAT:ri=0\n"));
        var packets = records.Where(r => r.Kind == RecordKind.Packet).Select(r => VsspPacketReader.Parse(r.Data)).ToList();
        Assert.True(packets.Count(p => p.Type == "_ri") >= 37);
        // Each command is recorded before its reply.
        for (int i = 0; i < records.Count; i++)
            if (records[i].Kind == RecordKind.Command && !Encoding.ASCII.GetString(records[i].Data).StartsWith("DAT:ri=0"))
                Assert.Equal(RecordKind.Packet, records[i + 1].Kind);
        Assert.Equal("GET", VsspPacketReader.Parse(records[1].Data).Type);
    }

    [Fact]
    public async Task ReconnectWritesSecondFile()
    {
        string file = Path.Combine(folder, "a.urg3d");
        using var sensor = FixtureSensor.Start(connections: 2);
        await using (var client = new Urg3dClient())
        {
            await sensor.ConnectAsync(client, $"127.0.0.1?record={file}");
            await client.GetSensorInfoAsync(sensor.Deadline.Token);
            await client.DisconnectAsync(sensor.Deadline.Token);
            await sensor.ConnectAsync(client, $"127.0.0.1?record={file}");
            await client.GetSensorInfoAsync(sensor.Deadline.Token);
        }
        await sensor.Server;
        foreach (string path in new[] { file, Path.Combine(folder, "a-2.urg3d") })
        {
            var records = ReadAll(path);
            Assert.Equal(["VER\n"], Commands(records));
            Assert.Equal("VER", VsspPacketReader.Parse(records[1].Data).Type);
        }
    }

    [Fact]
    public async Task RecordingCanBeReadWhileOpen()
    {
        string file = Path.Combine(folder, "open.urg3d");
        using var sensor = FixtureSensor.Start();
        await using var client = new Urg3dClient();
        await sensor.ConnectAsync(client, $"127.0.0.1?record={file}");
        await client.GetSensorInfoAsync(sensor.Deadline.Token);
        await Task.Delay(1500);
        Assert.True(ReadAll(file).Count >= 2);
    }

    private sealed class FailingStream(int allowedWrites) : MemoryStream
    {
        private int writes;
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (++writes > allowedWrites) throw new IOException("disk full");
            base.Write(buffer);
        }
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Flush() => throw new IOException("disk full");
    }

    [Fact]
    public async Task RecordingWriteFailureClosesSession()
    {
        using var sensor = FixtureSensor.Start();
        var link = await TcpLink.ConnectAsync("127.0.0.1", sensor.Port, () => new RecordingWriter(new FailingStream(0)), sensor.Deadline.Token);
        await using var session = new SensorSession(link);
        // Writes are buffered: the first command succeeds, the periodic flush fails, and the next write reports it.
        await session.CommandAsync("VER\n", TimeSpan.FromSeconds(5), sensor.Deadline.Token);
        await Task.Delay(1500);
        var error = await Assert.ThrowsAsync<IOException>(() => session.CommandAsync("VER\n", TimeSpan.FromSeconds(5), sensor.Deadline.Token));
        Assert.Contains("disk full", error.Message + error.InnerException?.Message);
        Assert.True(session.IsClosed);
    }
}
