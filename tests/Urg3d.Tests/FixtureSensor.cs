using System.Text;
using System.Text.Json;
using Urg3d.Protocol;

namespace Urg3d.Tests;

// A fake YVT-35LX-FK serving the firmware 443 captures in tests/Fixtures (interlace 1x1 and 2x2).
internal static class FixtureSensor
{
    internal static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    private static Dictionary<string, byte[]> Calibration(string settings) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Fixture($"yvt35lx-fk-443-calibration-{settings}.json")))!
            .ToDictionary(x => x.Key, x => Convert.FromHexString(x.Value));

    /// <summary>Serves VER, GET:stat (not ready for the first notReadyPolls polls), the calibration of the current interlace,
    /// SET:_itl/_itv echoes that switch between the 1x1 and 2x2 captures (other values are refused), and on DAT:ri=1 one 022 notification followed by
    /// the range capture. RST gets an empty reply, then the connection closes, as on the sensor.</summary>
    /// <param name="lineDelayMs">When positive, the range packets are sent one at a time with this delay between them.</param>
    internal static FakeSensor Start(int notReadyPolls = 0, int connections = 1, List<string>? commands = null, int timeoutSeconds = 15, int lineDelayMs = 0)
    {
        var tables = new Dictionary<string, Dictionary<string, byte[]>> { ["1-1"] = Calibration("1-1"), ["2-2"] = Calibration("2-2") };
        string horizontal = "01", vertical = "01";
        int polls = 0;
        return new FakeSensor(async (stream, ct) =>
        {
            var command = new StringBuilder();
            byte[] one = new byte[1];
            try
            {
                while (await stream.ReadAsync(one, ct) == 1)
                {
                    if (one[0] != '\n') { command.Append((char)one[0]); continue; }
                    string text = command.ToString();
                    command.Clear();
                    if (commands is not null) lock (commands) commands.Add(text);
                    string settings = $"{int.Parse(horizontal)}-{int.Parse(vertical)}";
                    bool refused = text.StartsWith("SET:_it", StringComparison.Ordinal) && text[11..] is not ("01" or "02");
                    byte[] reply = text switch
                    {
                        _ when refused => Packets.Create("SET", text + "\n", status: "001"),
                        "VER" => Packets.Create(payload: "vend:Hokuyo Automatic Co.,Ltd.\nprod:YVT-35LX-FK\nseri:TEST-ONLY\nfirm:443\nprot:2.1\n"),
                        "GET:stat" => Packets.Create("GET", $"GET:stat\n_ri={(polls++ < notReadyPolls ? "099;Not ready" : "000;Works well")}\n_ro=000;Works well\n_ax=000;Works well\n\n"),
                        "RST" => Packets.Create("RST", ""),
                        _ when tables.GetValueOrDefault(settings)?.GetValueOrDefault(text) is { } table => table,
                        _ => Packets.Create(text[..3], text + "\n"),
                    };
                    if (!refused && text.StartsWith("SET:_itl=0,", StringComparison.Ordinal)) horizontal = text[11..];
                    if (!refused && text.StartsWith("SET:_itv=0,", StringComparison.Ordinal)) vertical = text[11..];
                    await stream.WriteAsync(reply, ct);
                    if (text == "RST") return;
                    if (text != "DAT:ri=1") continue;
                    // A recoverable notification, as the sensor sends routinely, must not end the stream.
                    await stream.WriteAsync(Packets.Create("_er", "Transmission timeout\n", status: "022"), ct);
                    byte[] range = File.ReadAllBytes(Fixture($"yvt35lx-fk-443-range-{settings}.bin"));
                    if (lineDelayMs <= 0) { await stream.WriteAsync(range, ct); continue; }
                    using var packets = new MemoryStream(range);
                    while (packets.Position < packets.Length)
                    {
                        await stream.WriteAsync(await VsspPacketReader.ReadRawAsync(packets, ct), ct);
                        await Task.Delay(lineDelayMs, ct);
                    }
                }
            }
            catch (IOException) { } // The client may reset the connection when it closes.
        }, timeoutSeconds, connections);
    }
}
