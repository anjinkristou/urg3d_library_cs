using System.Buffers.Binary;
using System.Text;
using Urg3d.Recording;

namespace Urg3d.Tests;

public sealed class RecordingFileTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("urg3d-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    private static byte[] Written(params (RecordKind Kind, byte[] Data)[] records)
    {
        var output = new MemoryStream();
        using (var writer = new RecordingWriter(output))
            foreach (var (kind, data) in records)
            {
                if (kind == RecordKind.Command) writer.WriteCommand(data);
                else writer.WritePacket(data);
            }
        return output.ToArray();
    }

    internal static List<RecordingRecord> ReadAll(RecordingReader reader)
    {
        using (reader)
        {
            var records = new List<RecordingRecord>();
            while (reader.TryRead(out var record)) records.Add(record);
            return records;
        }
    }

    private static List<RecordingRecord> ReadAll(byte[] file) => ReadAll(new RecordingReader(new MemoryStream(file)));

    [Fact]
    public void RoundTripsRecordsInOrder()
    {
        byte[] packet = Packets.Create();
        var records = ReadAll(Written((RecordKind.Command, "VER\n"u8.ToArray()), (RecordKind.Packet, packet), (RecordKind.Command, "GET:stat\n"u8.ToArray())));
        Assert.Equal([RecordKind.Command, RecordKind.Packet, RecordKind.Command], records.Select(r => r.Kind));
        Assert.Equal("VER\n", Encoding.ASCII.GetString(records[0].Data));
        Assert.Equal(packet, records[1].Data);
        Assert.Equal("GET:stat\n", Encoding.ASCII.GetString(records[2].Data));
        Assert.True(records[0].ElapsedUs >= 0);
        Assert.True(records[1].ElapsedUs >= records[0].ElapsedUs && records[2].ElapsedUs >= records[1].ElapsedUs);
        Assert.Equal(20, records[0].Offset);
    }

    [Fact]
    public void HeaderLayout()
    {
        byte[] file = Written();
        Assert.Equal(RecordingFormat.HeaderSize, file.Length);
        Assert.Equal("URG3DREC", Encoding.ASCII.GetString(file, 0, 8));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(8)));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(10)));
        long start = BinaryPrimitives.ReadInt64LittleEndian(file.AsSpan(12));
        Assert.InRange(start, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 5000, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 5000);
    }

    [Fact]
    public void IgnoresTruncatedFinalRecord()
    {
        byte[] file = Written((RecordKind.Command, "VER\n"u8.ToArray()), (RecordKind.Packet, Packets.Create()));
        long second = ReadAll(file)[1].Offset;
        for (int length = file.Length - 1; length > second; length--)
            Assert.Single(ReadAll(file[..length]));
    }

    [Fact]
    public void StopsAtZeroFilledTail()
    {
        // After a power loss the file length can be updated before its data, leaving zeros at the end.
        byte[] file = [.. Written((RecordKind.Command, "VER\n"u8.ToArray()), (RecordKind.Packet, Packets.Create())), .. new byte[4096]];
        Assert.Equal(2, ReadAll(file).Count);
    }

    [Theory]
    [InlineData("NOTAREC\0\u0001\0\0\0\0\0\0\0\0\0\0\0", "Not a URG3D recording.")]
    [InlineData("URG3DREC\u0002\0\0\0\0\0\0\0\0\0\0\0", "version 2")]
    [InlineData("URG3D", "Not a URG3D recording.")]
    public void RejectsForeignFiles(string header, string message)
    {
        var error = Assert.Throws<Urg3dProtocolException>(() => new RecordingReader(new MemoryStream(Encoding.Latin1.GetBytes(header))));
        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void SeekRereadsFromOffset()
    {
        byte[] file = Written((RecordKind.Command, "VER\n"u8.ToArray()), (RecordKind.Packet, Packets.Create()), (RecordKind.Command, "DAT:ri=1\n"u8.ToArray()));
        var all = ReadAll(file);
        using var reader = new RecordingReader(new MemoryStream(file));
        reader.Seek(all[1].Offset);
        Assert.True(reader.TryRead(out var again));
        Assert.Equal(all[1].Data, again.Data);
        Assert.Equal(all[1].Offset, again.Offset);
    }

    [Fact]
    public void CreateNamesFilesInFolderWithoutOverwriting()
    {
        var paths = new List<string>();
        for (int i = 0; i < 3; i++)
            using (var writer = RecordingWriter.Create(folder)) paths.Add(writer.FilePath!);
        Assert.Equal(3, paths.Distinct().Count());
        Assert.All(paths, p => Assert.Matches(@"^sensor-\d{8}-\d{6}-\d{3}(-\d+)?\.urg3d$", Path.GetFileName(p)));
        Assert.All(paths, p => Assert.True(File.Exists(p)));

        string named = Path.Combine(folder, "a.urg3d");
        using (var first = RecordingWriter.Create(named)) Assert.Equal(named, first.FilePath);
        using (var second = RecordingWriter.Create(named)) Assert.Equal(Path.Combine(folder, "a-2.urg3d"), second.FilePath);
    }

    [Fact]
    public async Task FlushesWithinOneSecond()
    {
        using var writer = RecordingWriter.Create(Path.Combine(folder, "live.urg3d"));
        writer.WritePacket(Packets.Create());
        await Task.Delay(1500);
        using var reader = new RecordingReader(writer.FilePath!);
        Assert.True(reader.TryRead(out _));
        Assert.False(reader.TryRead(out _));
    }
}
