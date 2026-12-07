using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Urg3d.Tests;

// Replays YVT-35LX-FK firmware 443 captures; see tests/Fixtures/README.md.
public sealed class HardwareReplayTests
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    [Theory]
    [InlineData("1-1", 36)]
    [InlineData("2-2", 146)]
    public async Task ReplayedCaptureMatchesNativeReference(string settings, int expectedLines)
    {
        var responses = JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(Fixture($"yvt35lx-fk-443-calibration-{settings}.json")))!
            .ToDictionary(x => x.Key, x => Convert.FromHexString(x.Value));
        responses["VER"] = Packets.Create(payload: "vend:Hokuyo Automatic Co.,Ltd.\nprod:YVT-35LX-FK\nseri:TEST-ONLY\nfirm:443\nprot:2.1\n");
        responses["GET:stat"] = Packets.Create("GET", "GET:stat\n_ri=000;Works well\n_ro=000;Works well\n_ax=000;Works well\n\n");
        byte[] range = File.ReadAllBytes(Fixture($"yvt35lx-fk-443-range-{settings}.bin"));
        var commands = new List<string>();

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var server = Task.Run(async () =>
        {
            using var peer = await listener.AcceptTcpClientAsync(deadline.Token);
            var stream = peer.GetStream();
            var command = new StringBuilder();
            byte[] one = new byte[1];
            try
            {
                while (await stream.ReadAsync(one, deadline.Token) == 1)
                {
                    if (one[0] != '\n') { command.Append((char)one[0]); continue; }
                    string text = command.ToString();
                    command.Clear();
                    lock (commands) commands.Add(text);
                    await stream.WriteAsync(responses.TryGetValue(text, out var reply) ? reply : Packets.Create(text[..3], text + "\n"), deadline.Token);
                    if (text != "DAT:ri=1") continue;
                    // A recoverable notification, as the sensor sends routinely, must not end the stream.
                    byte[] notice = Packets.Create("_er", "Transmission timeout\n");
                    "022"u8.CopyTo(notice.AsSpan(8));
                    await stream.WriteAsync(notice, deadline.Token);
                    await stream.WriteAsync(range, deadline.Token);
                }
            }
            catch (IOException) { } // The client may reset the connection when it closes.
        });

        await using (var client = new Urg3dClient())
        {
            await client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, deadline.Token);
            await client.WaitUntilReadyAsync(cancellationToken: deadline.Token);
            await client.InitializeAsync(deadline.Token);
            await client.StartAsync(cancellationToken: deadline.Token);
            Models.MeasurementFrame? frame = null;
            await foreach (var item in client.ReadFramesAsync(deadline.Token)) { frame = item; break; }

            Assert.NotNull(frame);
            Assert.True(frame.IsComplete);
            Assert.Equal(expectedLines, frame.Lines.Count);
            var expected = File.ReadAllLines(Fixture($"yvt35lx-fk-443-native-{settings}.csv"));
            var actual = frame.Lines.Take(2).SelectMany((line, index) => line.Points.Select(p => (index, p))).ToArray();
            Assert.Equal(expected.Length, actual.Length);
            for (int i = 0; i < expected.Length; i++)
            {
                double[] row = expected[i].Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                var (index, p) = actual[i];
                Assert.Equal(new[] { row[0], row[1], row[2], row[9] }, new double[] { index, p.SpotIndex, p.EchoIndex, p.Intensity!.Value });
                double[] values = { p.X, p.Y, p.Z, p.RangeM, p.HorizontalRad, p.VerticalRad };
                for (int k = 0; k < values.Length; k++) Assert.Equal(row[3 + k], values[k], 1e-12);
            }
        }
        await server;
        Assert.Equal(new[] { "GET:stat", "VER", "DAT:ro=0", "DAT:ri=0", "DAT:ax=0", "GET:_itl", "GET:_itv", "GET:tblh" }, commands.Take(8));
        Assert.Equal(new[] { "DAT:ri=1", "DAT:ri=0" }, commands.TakeLast(2));
    }
}
