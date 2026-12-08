namespace Urg3d.Recording;

internal enum ReplayPace { Recorded, Fast }

// The address passed to ConnectAsync: a live host, optionally recorded, or a recording to replay.
internal sealed record SensorAddress(string? Host, string? RecordPath, string? ReplayPath, ReplayPace Pace, bool Loop)
{
    internal static SensorAddress Parse(string address)
    {
        int query = address.IndexOf('?');
        string target = query < 0 ? address : address[..query];
        bool replay = target.StartsWith("file:", StringComparison.OrdinalIgnoreCase);
        string? replayPath = null;
        if (replay)
        {
            replayPath = target.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ? new Uri(target).LocalPath : target[5..];
            if (replayPath.Length == 0) throw Invalid("'file' needs a recording path, such as file:D:/runs/site-a.urg3d.");
        }

        var options = new Dictionary<string, string>();
        if (query >= 0)
            foreach (string pair in address[(query + 1)..].Split('&'))
            {
                int equals = pair.IndexOf('=');
                string key = equals < 0 ? pair : pair[..equals];
                if (equals < 0 || equals == pair.Length - 1) throw Invalid($"'{key}' needs a value.");
                if (!options.TryAdd(key, Uri.UnescapeDataString(pair[(equals + 1)..]))) throw Invalid($"'{key}' is given more than once.");
            }

        string[] allowed = replay ? ["pace", "loop"] : ["record"];
        foreach (string key in options.Keys)
            if (!allowed.Contains(key))
                throw Invalid(key is "record" or "pace" or "loop"
                    ? $"'{key}' does not apply to {(replay ? "a recording" : "a live sensor")}."
                    : $"'{key}' is not a known option; use record=, or pace= and loop= with a file: address.");

        var pace = options.GetValueOrDefault("pace", "recorded") switch
        {
            "recorded" => ReplayPace.Recorded,
            "fast" => ReplayPace.Fast,
            _ => throw Invalid("'pace' must be recorded or fast."),
        };
        bool loop = options.GetValueOrDefault("loop", "false") switch
        {
            "false" => false,
            "true" => true,
            _ => throw Invalid("'loop' must be true or false."),
        };
        return replay ? new(null, null, replayPath, pace, loop) : new(target, options.GetValueOrDefault("record"), null, pace, loop);
    }

    private static ArgumentException Invalid(string message) => new(message, "host");
}
