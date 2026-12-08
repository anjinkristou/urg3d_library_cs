namespace Urg3d.Tests;

// Replays YVT-35LX-FK firmware 443 captures; see tests/Fixtures/README.md.
public sealed class HardwareReplayTests
{
    [Theory]
    [InlineData("1-1", 36)]
    [InlineData("2-2", 146)]
    public async Task ReplayedCaptureMatchesNativeReference(string settings, int expectedLines)
    {
        var commands = new List<string>();
        using var sensor = FixtureSensor.Start(commands: commands);
        var deadline = sensor.Deadline;

        await using (var client = new Urg3dClient())
        {
            await sensor.ConnectAsync(client);
            await client.WaitUntilReadyAsync(cancellationToken: deadline.Token);
            await client.InitializeAsync(deadline.Token);
            if (settings == "2-2") await client.SetInterlaceAsync(2, 2, deadline.Token);
            await client.StartAsync(cancellationToken: deadline.Token);
            Models.MeasurementFrame? frame = null;
            await foreach (var item in client.ReadFramesAsync(deadline.Token)) { frame = item; break; }

            Assert.NotNull(frame);
            Assert.True(frame.IsComplete);
            Assert.Equal(expectedLines, frame.Lines.Count);
            NativeReference.AssertMatches(frame, settings);
        }
        await sensor.Server;
        Assert.Equal(new[] { "GET:stat", "VER", "DAT:ro=0", "DAT:ri=0", "DAT:ax=0", "GET:_itl", "GET:_itv", "GET:tblh" }, commands.Take(8));
        Assert.Equal(new[] { "DAT:ri=1", "DAT:ri=0" }, commands.TakeLast(2));
        if (settings == "2-2") Assert.Contains("SET:_itl=0,02", commands);
    }
}
