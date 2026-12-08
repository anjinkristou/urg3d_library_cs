using System.Diagnostics;
using System.Text;
using Urg3d.Models;
using Urg3d.Protocol;
using Urg3d.Recording;

namespace Urg3d.Tests;

public sealed class ReplayTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("urg3d-").FullName;
    private readonly CancellationTokenSource deadline = new(TimeSpan.FromSeconds(30));

    public void Dispose()
    {
        deadline.Dispose();
        Directory.Delete(folder, true);
    }

    /// <summary>The exception itself or the first of its inner exceptions of type T: a session that failed before the call reports it as the cause.</summary>
    private static T Cause<T>(Exception? error) where T : Exception
    {
        while (error is not null and not T) error = error.InnerException;
        return Assert.IsType<T>(error);
    }

    /// <summary>Runs a session against the fixture sensor while recording it, and returns the recording's path.</summary>
    private async Task<string> Record(Func<Urg3dClient, CancellationToken, Task> session, int notReadyPolls = 0, int lineDelayMs = 0)
    {
        string path = Path.Combine(folder, $"{Guid.NewGuid():N}.urg3d");
        using var sensor = FixtureSensor.Start(notReadyPolls: notReadyPolls, lineDelayMs: lineDelayMs);
        await using (var client = new Urg3dClient())
        {
            await sensor.ConnectAsync(client, $"127.0.0.1?record={path}");
            await session(client, sensor.Deadline.Token);
        }
        await sensor.Server;
        return path;
    }

    private static async Task<Urg3dClient> Replay(string path, string options = "")
    {
        var client = new Urg3dClient();
        await client.ConnectAsync($"file:{path}{options}");
        return client;
    }

    [Fact]
    public async Task ReplaysIdentificationAndReadiness()
    {
        string path = await Record(async (c, ct) => { await c.WaitUntilReadyAsync(cancellationToken: ct); await c.GetSensorInfoAsync(ct); }, notReadyPolls: 2);
        await using var client = await Replay(path);
        Assert.Equal("TEST-ONLY", (await client.GetSensorInfoAsync(deadline.Token)).SerialNumber);
        var statuses = new List<string>();
        for (int i = 0; i < 4; i++)
            statuses.Add(Encoding.ASCII.GetString((await client.SendCommandAsync("GET:stat", deadline.Token)).Payload.Span).Split('\n')[1][..7]);
        Assert.Equal(["_ri=099", "_ri=099", "_ri=000", "_ri=000"], statuses);
    }

    [Fact]
    public async Task MissingReplyNamesTheCommand()
    {
        string path = await Record((c, ct) => c.GetSensorInfoAsync(ct));
        await using var client = await Replay(path);
        var error = await Assert.ThrowsAsync<Urg3dProtocolException>(() => client.SendCommandAsync("GET:_itl", deadline.Token));
        Assert.Contains("'GET:_itl'", error.Message);
        var closed = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetSensorInfoAsync(deadline.Token));
        Assert.Same(error, closed.InnerException);
    }

    [Fact]
    public async Task ReplayFollowsSettings()
    {
        string path = await Record(async (c, ct) => { await c.InitializeAsync(ct); await c.SetInterlaceAsync(2, 2, ct); });
        await using (var client = await Replay(path))
        {
            await client.InitializeAsync(deadline.Token);
            Assert.Equal(new(1, 1), await client.GetInterlaceAsync(deadline.Token));
            await client.SetInterlaceAsync(2, 2, deadline.Token);
            Assert.Equal(new(2, 2), await client.GetInterlaceAsync(deadline.Token));
        }
        await using (var client = await Replay(path))
        {
            await client.InitializeAsync(deadline.Token);
            var error = await Assert.ThrowsAsync<Urg3dProtocolException>(() => client.SetInterlaceAsync(4, 2, deadline.Token));
            Assert.Contains("'SET:_itl=0,04'", error.Message);
        }
    }

    [Fact]
    public async Task ReplayAddressDoesNotTouchTheNetwork()
    {
        string path = await Record((c, ct) => c.GetSensorInfoAsync(ct));
        await using var client = new Urg3dClient();
        await client.ConnectAsync($"file:{path}", port: 1);
        Assert.Equal("TEST-ONLY", (await client.GetSensorInfoAsync(deadline.Token)).SerialNumber);
    }

    [Fact]
    public async Task RejectsMissingAndForeignFiles()
    {
        await using var client = new Urg3dClient();
        await Assert.ThrowsAsync<FileNotFoundException>(() => client.ConnectAsync($"file:{Path.Combine(folder, "missing.urg3d")}"));
        string text = Path.Combine(folder, "notes.txt");
        File.WriteAllText(text, "not a recording, just some notes");
        await Assert.ThrowsAsync<Urg3dProtocolException>(() => client.ConnectAsync($"file:{text}"));
    }

    [Fact]
    public async Task RestartClosesReplayConnection()
    {
        string path = await Record((c, ct) => c.RestartAsync(ct));
        await using var client = await Replay(path);
        await client.RestartAsync(deadline.Token);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetSensorInfoAsync(deadline.Token));
        await client.ConnectAsync($"file:{path}");
        await client.RestartAsync(deadline.Token);
    }

    private static int LinesIn(string settings) => settings == "1-1" ? 37 : 147;

    /// <summary>Records initialization, an optional 2x2 setting, and one acquisition of every captured line.</summary>
    private async Task<(string Path, List<MeasurementLine> Lines)> RecordAcquisition(string settings = "1-1", int lineDelayMs = 0)
    {
        var lines = new List<MeasurementLine>();
        string path = await Record(async (c, ct) =>
        {
            await c.InitializeAsync(ct);
            if (settings == "2-2") await c.SetInterlaceAsync(2, 2, ct);
            await ReadAcquisition(c, LinesIn(settings), lines, ct);
        }, lineDelayMs: lineDelayMs);
        return (path, lines);
    }

    private static async Task ReadAcquisition(Urg3dClient client, int count, List<MeasurementLine> lines, CancellationToken ct, int queueCapacity = 512)
    {
        await client.StartAsync(queueCapacity: queueCapacity, cancellationToken: ct);
        await foreach (var line in client.ReadLinesAsync(ct))
        {
            lines.Add(line);
            if (lines.Count == count) break;
        }
    }

    private static void AssertSameLine(MeasurementLine expected, MeasurementLine actual)
    {
        Assert.Equal((expected.HeadTimestampMs, expected.FrameNumber, expected.HorizontalField, expected.VerticalField, expected.LineNumber),
            (actual.HeadTimestampMs, actual.FrameNumber, actual.HorizontalField, actual.VerticalField, actual.LineNumber));
        Assert.Equal(expected.Points, actual.Points);
    }

    [Theory]
    [InlineData("1-1")]
    [InlineData("2-2")]
    public async Task ReplayMatchesLiveAndNativeReference(string settings)
    {
        var (path, live) = await RecordAcquisition(settings);
        await using var client = await Replay(path, "?pace=fast");
        await client.InitializeAsync(deadline.Token);
        if (settings == "2-2") await client.SetInterlaceAsync(2, 2, deadline.Token);
        await client.StartAsync(cancellationToken: deadline.Token);
        var frames = new List<MeasurementFrame>();
        await foreach (var frame in client.ReadFramesAsync(deadline.Token)) frames.Add(frame);
        Assert.True(frames[0].IsComplete);
        NativeReference.AssertMatches(frames[0], settings);
        var replayed = frames.SelectMany(f => f.Lines).ToList();
        Assert.Equal(live.Count, replayed.Count);
        for (int i = 0; i < live.Count; i++) AssertSameLine(live[i], replayed[i]);
    }

    [Fact]
    public async Task EndOfRecordingCompletesStream()
    {
        var (path, _) = await RecordAcquisition();
        await using var client = await Replay(path, "?pace=fast");
        await client.InitializeAsync(deadline.Token);
        await client.StartAsync(cancellationToken: deadline.Token);
        var frames = new List<MeasurementFrame>();
        await foreach (var frame in client.ReadFramesAsync(deadline.Token)) frames.Add(frame);
        Assert.Equal(2, frames.Count);
        Assert.False(frames[^1].IsComplete); // the capture ends one line into the next frame
        Assert.Equal("TEST-ONLY", (await client.GetSensorInfoAsync(deadline.Token)).SerialNumber);
    }

    [Fact]
    public async Task FastReplayNeverOverflows()
    {
        var (path, _) = await RecordAcquisition();
        await using var client = await Replay(path, "?pace=fast");
        await client.InitializeAsync(deadline.Token);
        await client.StartAsync(queueCapacity: 1, cancellationToken: deadline.Token);
        await Task.Delay(500);
        int count = 0;
        await foreach (var line in client.ReadLinesAsync(deadline.Token)) count++;
        Assert.Equal(37, count);
    }

    [Fact]
    public async Task FastReplayStopsWhileQueueIsFull()
    {
        var (path, _) = await RecordAcquisition();
        await using var client = await Replay(path, "?pace=fast&loop=true");
        await client.InitializeAsync(deadline.Token);
        await client.StartAsync(queueCapacity: 1, cancellationToken: deadline.Token);
        await Task.Delay(200);
        var watch = Stopwatch.StartNew();
        await foreach (var line in client.ReadLinesAsync(deadline.Token)) break; // stops acquisition
        Assert.InRange(watch.ElapsedMilliseconds, 0, 2000);
        Assert.Equal("TEST-ONLY", (await client.GetSensorInfoAsync(deadline.Token)).SerialNumber);
    }

    [Fact]
    public async Task LoopRepeatsTheRecording()
    {
        var (path, _) = await RecordAcquisition();
        await using var client = await Replay(path, "?pace=fast&loop=true");
        await client.InitializeAsync(deadline.Token);
        var lines = new List<MeasurementLine>();
        await ReadAcquisition(client, 3 * 37, lines, deadline.Token);
        for (int k = 0; k < 2 * 37; k++) AssertSameLine(lines[k], lines[k + 37]);
    }

    [Fact]
    public async Task RecordedPaceKeepsTiming()
    {
        var (path, live) = await RecordAcquisition(lineDelayMs: 20);
        async Task<long> Elapsed(string options)
        {
            await using var client = await Replay(path, options);
            await client.InitializeAsync(deadline.Token);
            var watch = Stopwatch.StartNew();
            await ReadAcquisition(client, 37, [], deadline.Token);
            return watch.ElapsedMilliseconds;
        }
        var lines = RecordTests.ReadAll(path).Where(r => r.Kind == RecordKind.Packet && VsspPacketReader.TypeOf(r.Data) == "_ri").ToList();
        long span = (lines[^1].ElapsedUs - lines[0].ElapsedUs) / 1000; // about 740 ms: 37 packets sent 20 ms apart
        long recorded = await Elapsed(""), fast = await Elapsed("?pace=fast");
        Assert.InRange(recorded, span * 6 / 10, span * 14 / 10 + 100);
        Assert.InRange(fast, 0, recorded / 4);
    }

    [Fact]
    public async Task TruncatedRecordingReplaysToLastCompleteRecord()
    {
        var (path, _) = await RecordAcquisition();
        var lastLine = RecordTests.ReadAll(path).Last(r => r.Kind == RecordKind.Packet && VsspPacketReader.TypeOf(r.Data) == "_ri");
        string cut = Path.Combine(folder, "cut.urg3d");
        File.WriteAllBytes(cut, File.ReadAllBytes(path)[..(int)(lastLine.Offset + 10)]);
        await using var client = await Replay(cut, "?pace=fast");
        await client.InitializeAsync(deadline.Token);
        await client.StartAsync(cancellationToken: deadline.Token);
        int count = 0;
        await foreach (var line in client.ReadLinesAsync(deadline.Token)) count++;
        Assert.Equal(36, count);
    }

    [Fact]
    public async Task TwoClientsReplayTheSameFile()
    {
        var (path, _) = await RecordAcquisition();
        async Task<int> Count()
        {
            await using var client = await Replay(path, "?pace=fast");
            await client.InitializeAsync(deadline.Token);
            await client.StartAsync(cancellationToken: deadline.Token);
            int count = 0;
            await foreach (var line in client.ReadLinesAsync(deadline.Token)) count++;
            return count;
        }
        int[] counts = await Task.WhenAll(Count(), Count());
        Assert.Equal([37, 37], counts);
    }

    [Fact]
    public async Task ReplayStartsTheSegmentRecordedWithTheSameSettings()
    {
        string path = await Record(async (c, ct) =>
        {
            await c.InitializeAsync(ct);
            await ReadAcquisition(c, 37, [], ct);
            await c.SetInterlaceAsync(2, 2, ct);
            await ReadAcquisition(c, 147, [], ct);
        });
        foreach (bool set in new[] { false, true })
        {
            await using var client = await Replay(path, "?pace=fast");
            await client.InitializeAsync(deadline.Token);
            if (set) await client.SetInterlaceAsync(2, 2, deadline.Token);
            var lines = new List<MeasurementLine>();
            await ReadAcquisition(client, set ? 147 : 37, lines, deadline.Token);
            Assert.All(lines, line => Assert.Equal(set ? 2 : 1, line.VerticalInterlace));
        }
    }

    [Fact]
    public async Task DisposeDuringRecordedReplayReleasesFile()
    {
        var (path, _) = await RecordAcquisition(lineDelayMs: 20);
        var client = await Replay(path);
        await client.InitializeAsync(deadline.Token);
        await client.StartAsync(cancellationToken: deadline.Token);
        var lines = client.ReadLinesAsync(deadline.Token).GetAsyncEnumerator();
        Assert.True(await lines.MoveNextAsync());
        var watch = Stopwatch.StartNew();
        await client.DisposeAsync();
        await lines.DisposeAsync();
        Assert.InRange(watch.ElapsedMilliseconds, 0, 1000);
        File.Delete(path);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task ReplacedRecordingReportsTheRealError()
    {
        var (path, _) = await RecordAcquisition();
        await using var client = await Replay(path, "?pace=fast");
        await client.InitializeAsync(deadline.Token);
        File.WriteAllText(path, "replaced by something that is not a recording");
        await client.StartAsync(cancellationToken: deadline.Token);
        // Depending on timing the error ends the stream, or has already closed the session when reading begins.
        var watch = Stopwatch.StartNew();
        var error = await Assert.ThrowsAnyAsync<Exception>(async () => { await foreach (var line in client.ReadLinesAsync(deadline.Token)) { } });
        Assert.InRange(watch.ElapsedMilliseconds, 0, 2000);
        Assert.Equal("Not a URG3D recording.", Cause<Urg3dProtocolException>(error).Message);
    }

    [Fact]
    public async Task InProgressRecordingReplaysOnlyWhatWasIndexed()
    {
        string path = await Record(async (c, ct) =>
        {
            await c.InitializeAsync(ct);
            await ReadAcquisition(c, 37, [], ct);
            await c.SetInterlaceAsync(2, 2, ct);
            await ReadAcquisition(c, 147, [], ct);
        });
        var commands = RecordTests.ReadAll(path).Where(r => r.Kind == RecordKind.Command).Select(r => (Text: Encoding.ASCII.GetString(r.Data), r.Offset)).ToList();
        int start = commands.FindIndex(c => c.Text == "DAT:ri=1\n");
        long cut = commands.Skip(start).First(c => c.Text == "DAT:ri=0\n").Offset;
        byte[] bytes = File.ReadAllBytes(path);
        string growing = Path.Combine(folder, "growing.urg3d");
        File.WriteAllBytes(growing, bytes[..(int)cut]);

        await using var client = await Replay(growing, "?pace=fast");
        using (var file = new FileStream(growing, FileMode.Append)) file.Write(bytes, (int)cut, bytes.Length - (int)cut); // the recorder carries on
        await client.InitializeAsync(deadline.Token);
        await client.StartAsync(cancellationToken: deadline.Token);
        var lines = new List<MeasurementLine>();
        await foreach (var line in client.ReadLinesAsync(deadline.Token)) lines.Add(line);
        Assert.Equal(37, lines.Count);
        Assert.All(lines, line => Assert.Equal(1, line.VerticalInterlace));
    }

    [Fact]
    public async Task FastReplayAnswersCommandsDuringAcquisition()
    {
        var (path, _) = await RecordAcquisition();
        await using var client = await Replay(path, "?pace=fast");
        await client.InitializeAsync(deadline.Token);
        await client.StartAsync(queueCapacity: 1, cancellationToken: deadline.Token);
        int count = 0;
        await foreach (var line in client.ReadLinesAsync(deadline.Token))
        {
            if (count++ == 0)
            {
                await Task.Delay(200); // let the queue fill
                var watch = Stopwatch.StartNew();
                Assert.Equal("TEST-ONLY", (await client.GetSensorInfoAsync(deadline.Token)).SerialNumber);
                Assert.InRange(watch.ElapsedMilliseconds, 0, 2000);
            }
        }
        Assert.Equal(37, count);
    }

    [Fact]
    public async Task ReplayLoadsOffTheCallersThreadAndCanBeCancelled()
    {
        string path = Path.Combine(folder, "large.urg3d");
        using (var writer = RecordingWriter.Create(path))
        {
            byte[] packet = Packets.Create("_ri", "");
            for (int i = 0; i < 300_000; i++) writer.WritePacket(packet);
        }
        await using var client = new Urg3dClient();
        using var cancellation = new CancellationTokenSource();
        var connecting = client.ConnectAsync($"file:{path}", cancellationToken: cancellation.Token);
        Assert.False(connecting.IsCompleted); // a UI thread calling ConnectAsync is not blocked while the file is indexed
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connecting);
    }

    [Fact]
    public async Task FastLoopKeepsFlowing()
    {
        // Hundreds of thousands of hand-offs between the player and the session: a lost wake-up stalls the stream.
        var (path, _) = await RecordAcquisition();
        await using var client = await Replay(path, "?pace=fast&loop=true");
        await client.InitializeAsync(deadline.Token);
        // Counted, not kept: 300,000 decoded lines would hold about 20 million points and pause for garbage collection.
        int count = 0;
        await client.StartAsync(cancellationToken: deadline.Token);
        await foreach (var line in client.ReadLinesAsync(deadline.Token))
            if (++count == 300_000) break;
        Assert.Equal(300_000, count);
    }

    [Fact]
    public async Task SettingBackToTheStartValueReplaysTheStartData()
    {
        // As in the viewer: data at the sensor's own 1x1, then 2x2, then 1x1 restored on disconnect.
        string path = await Record(async (c, ct) =>
        {
            await c.InitializeAsync(ct);
            await ReadAcquisition(c, 37, [], ct);
            await c.SetInterlaceAsync(2, 2, ct);
            await ReadAcquisition(c, 147, [], ct);
            await c.SetInterlaceAsync(1, 1, ct);
        });
        await using var client = await Replay(path, "?pace=fast");
        await client.InitializeAsync(deadline.Token);
        await client.SetInterlaceAsync(2, 2, deadline.Token);
        await ReadAcquisition(client, 147, [], deadline.Token);
        await client.SetInterlaceAsync(1, 1, deadline.Token);
        var lines = new List<MeasurementLine>();
        await ReadAcquisition(client, 37, lines, deadline.Token);
        Assert.All(lines, line => Assert.Equal(1, line.VerticalInterlace));
    }

    [Fact]
    public async Task SlowConsumerIsNotTimedOutWhileDataIsWaiting()
    {
        // The stream timeout is for a silent sensor; time the caller spends on each line must not count.
        var (path, recorded) = await RecordAcquisition();
        await using var client = new Urg3dClient(TimeSpan.FromMilliseconds(300));
        await client.ConnectAsync($"file:{path}?pace=fast", cancellationToken: deadline.Token);
        await client.InitializeAsync(deadline.Token);
        await client.StartAsync(cancellationToken: deadline.Token);
        int count = 0;
        await foreach (var line in client.ReadLinesAsync(deadline.Token)) { count++; await Task.Delay(30); }
        Assert.Equal(recorded.Count, count);
        Assert.True(recorded.Count * 30 > 3 * 300); // the reading outlasts the timeout several times over
    }

    [Fact]
    public async Task RecordedPaceOverflowsLikeTheSensor()
    {
        // All 37 lines were recorded within a few milliseconds; a consumer that waits overflows a one-packet queue, as live.
        var (path, _) = await RecordAcquisition();
        await using var client = await Replay(path);
        await client.InitializeAsync(deadline.Token);
        await client.StartAsync(queueCapacity: 1, cancellationToken: deadline.Token);
        await Task.Delay(500);
        // The session failed before reading began, so reading reports the closed session with the overflow as its cause.
        var error = await Assert.ThrowsAnyAsync<Exception>(async () => { await foreach (var line in client.ReadLinesAsync(deadline.Token)) { } });
        Assert.Contains("Measurement queue overflow", error.ToString());
    }

    [Fact]
    public async Task RecordedSensorErrorFailsTheSession()
    {
        // Turn the recorded routine 022 notification into an error, which closes a live session.
        var (path, _) = await RecordAcquisition();
        var notification = RecordTests.ReadAll(path).Single(r => r.Kind == RecordKind.Packet && VsspPacketReader.TypeOf(r.Data) == "_er");
        using (var file = File.OpenWrite(path)) { file.Position = notification.Offset + RecordingFormat.RecordHeaderSize + 8; file.Write("101"u8); }
        await using var client = await Replay(path, "?pace=fast");
        await client.InitializeAsync(deadline.Token);
        await client.StartAsync(cancellationToken: deadline.Token);
        // Depending on timing the error ends the stream, or has already closed the session when reading begins.
        var error = await Assert.ThrowsAnyAsync<Exception>(async () => { await foreach (var item in client.ReadDataAsync(deadline.Token)) { } });
        Assert.Equal("101", Cause<Urg3dSensorException>(error).Status);
    }

    [Fact]
    public async Task NotificationKeepsItsRecordedPlace()
    {
        var (path, _) = await RecordAcquisition();
        await using var client = await Replay(path, "?pace=fast");
        await client.InitializeAsync(deadline.Token);
        await client.StartAsync(queueCapacity: 1, cancellationToken: deadline.Token);
        var items = new List<SensorReading>();
        await foreach (var item in client.ReadDataAsync(deadline.Token)) items.Add(item);
        Assert.Equal("022", Assert.IsType<SensorNotification>(items[0]).Status); // sent before the range data, as recorded
        Assert.Equal(37, items.Skip(1).OfType<MeasurementLine>().Count());
    }

    [Fact]
    public async Task StartsAgainAfterTheEndAndAfterAStopWithAFullQueue()
    {
        var (path, recorded) = await RecordAcquisition();
        await using var client = await Replay(path, "?pace=fast");
        await client.InitializeAsync(deadline.Token);
        var lines = new List<MeasurementLine>();
        await ReadAcquisition(client, int.MaxValue, lines, deadline.Token); // runs to the end of the recording
        await client.StartAsync(queueCapacity: 1, cancellationToken: deadline.Token);
        await Task.Delay(200); // the player is now blocked on the full queue
        await foreach (var line in client.ReadLinesAsync(deadline.Token)) break;
        var again = new List<MeasurementLine>();
        await ReadAcquisition(client, recorded.Count, again, deadline.Token);
        Assert.Equal(recorded.Count, again.Count);
        for (int k = 0; k < again.Count; k++) AssertSameLine(recorded[k], again[k]);
    }

    [Fact]
    public async Task DemoRecordingPlaysEachRecordedInterlaceAtRecordedPace()
    {
        // The demo in samples/recordings is what new users try first: every sample's command sequence must replay from it.
        await using var client = new Urg3dClient();
        await client.ConnectAsync($"file:{FixtureSensor.Fixture("demo.urg3d")}?loop=true", cancellationToken: deadline.Token);
        Assert.Equal("TEST-ONLY", (await client.GetSensorInfoAsync(deadline.Token)).SerialNumber);
        await client.WaitUntilReadyAsync(cancellationToken: deadline.Token);
        await client.InitializeAsync(deadline.Token);
        foreach (var (h, v, lines) in new[] { (1, 1, 36), (2, 2, 146), (1, 1, 36) })
        {
            await client.SetInterlaceAsync(h, v, deadline.Token);
            foreach (bool auxiliary in new[] { true, false })
            {
                await client.StartAsync(includeAuxiliary: auxiliary, cancellationToken: deadline.Token);
                var complete = new List<MeasurementFrame>();
                await foreach (var frame in client.ReadFramesAsync(deadline.Token))
                {
                    if (frame.IsComplete) complete.Add(frame);
                    if (complete.Count == 2) break; // the second comes from the next loop pass
                }
                Assert.All(complete, f => Assert.Equal(lines, f.Lines.Count));
                await client.StopAsync(deadline.Token);
            }
        }
    }
}
