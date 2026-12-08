using System.Buffers.Binary;
using System.Text;
using Urg3d.Models;

namespace Urg3d.Tests;

public sealed class PointCloudWriterTests
{
    private static async Task<MeasurementFrame> DemoFrame()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var client = new Urg3dClient();
        await client.ConnectAsync($"file:{FixtureSensor.Fixture("demo.urg3d")}?pace=fast&loop=true", cancellationToken: deadline.Token);
        await client.InitializeAsync(deadline.Token);
        await client.SetInterlaceAsync(2, 2, deadline.Token);
        await client.StartAsync(cancellationToken: deadline.Token);
        await foreach (var frame in client.ReadFramesAsync(deadline.Token))
            if (frame.IsComplete) return frame;
        throw new InvalidOperationException("No complete frame.");
    }

    // Splits a file into its ASCII header (up to and including the line that ends it) and the binary data.
    private static (string Header, byte[] Data) Split(byte[] file, string lastHeaderLine)
    {
        string text = Encoding.ASCII.GetString(file);
        int end = text.IndexOf(lastHeaderLine + "\n", StringComparison.Ordinal) + lastHeaderLine.Length + 1;
        return (text[..end], file[end..]);
    }

    [Theory]
    [InlineData("ply", 24, "element vertex ", "end_header")]
    [InlineData("pcd", 25, "POINTS ", "DATA binary")]
    public async Task WritesEveryPointWithAHeaderThatDescribesTheData(string format, int recordSize, string countLine, string lastHeaderLine)
    {
        var frame = await DemoFrame();
        var points = frame.Lines.SelectMany(l => l.Points).ToList();
        using var stream = new MemoryStream();
        int written = format == "ply" ? PointCloudWriter.WritePly(stream, frame, "test") : PointCloudWriter.WritePcd(stream, frame, "test");

        var (header, data) = Split(stream.ToArray(), lastHeaderLine);
        Assert.Equal(10874, points.Count);
        Assert.Equal(points.Count, written);
        Assert.Contains($"{countLine}{points.Count}\n", header);
        Assert.DoesNotContain("\r", header);
        Assert.Equal(points.Count * recordSize, data.Length);
        var last = points[^1];
        var record = data.AsSpan(data.Length - recordSize);
        Assert.Equal((float)last.X, BinaryPrimitives.ReadSingleLittleEndian(record));
        Assert.Equal((float)last.Z, BinaryPrimitives.ReadSingleLittleEndian(record[8..]));
        Assert.Equal((float)last.Intensity!, BinaryPrimitives.ReadSingleLittleEndian(record[12..]));
        Assert.Equal(last.EchoIndex, record[16]);
        Assert.Equal((float)last.RangeM, BinaryPrimitives.ReadSingleLittleEndian(record[17..]));
    }

    [Fact]
    public void NeverOverwritesAFile()
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.ply");
        File.WriteAllText(path, "keep");
        try
        {
            Assert.Throws<IOException>(() => PointCloudWriter.Write(path, new MeasurementFrame(0, true, []), "test"));
            Assert.Equal("keep", File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }
}
