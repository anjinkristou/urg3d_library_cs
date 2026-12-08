using System.Text;
using Urg3d.Protocol;

namespace Urg3d.Recording;

/// <summary>One recorded acquisition: the records from its start command to its stop command (or the end of the file).</summary>
/// <param name="StartCommand">For example DAT:ri=1.</param>
/// <param name="FirstOffset">Offset of the start command record.</param>
/// <param name="EndOffset">Offset of the stop command record, or the end of the indexed records when the file ends first.</param>
/// <param name="StartElapsedUs">Recorded time of the start command.</param>
/// <param name="CarriesNotifications">Whether sensor notifications in this span belong to this acquisition.</param>
internal sealed record Segment(string StartCommand, long FirstOffset, long EndOffset, long StartElapsedUs, bool CarriesNotifications);

// What a recording can answer: the replies to each command under each sensor settings state, and the recorded acquisitions.
// A state is the last successful value of every SET command, so replay never mixes calibration from different settings.
// A value equal to the sensor's starting value (read back by GET before anything set it) counts as unchanged.
internal sealed class RecordingIndex
{
    internal const string InitialState = "";
    private readonly Dictionary<(string State, string Command), List<byte[]>> replies = new();
    private readonly Dictionary<string, byte[]> latest = new();
    private readonly Dictionary<(string State, string Command), List<Segment>> segments = new();
    private readonly Dictionary<string, string> startValues = new(); // e.g. SET:_itl -> SET:_itl=0,01

    private RecordingIndex(string path) => FilePath = path;

    internal string FilePath { get; }

    internal static RecordingIndex Load(string path, CancellationToken ct = default)
    {
        var index = new RecordingIndex(path);
        using var reader = new RecordingReader(path);
        string state = InitialState;
        (string Command, string State)? pending = null;
        var open = new Dictionary<string, (string State, RecordingRecord Start, bool Notifications)>();
        long end = RecordingFormat.HeaderSize; // a file still being recorded is replayed only up to here
        for (long count = 0; reader.TryRead(out var record); count++)
        {
            if (count % 4096 == 0) ct.ThrowIfCancellationRequested();
            end = record.Offset + RecordingFormat.RecordHeaderSize + record.Data.Length;
            if (record.Kind == RecordKind.Command)
            {
                string command = Encoding.ASCII.GetString(record.Data).TrimEnd('\n');
                pending = (command, state);
                if (IsStart(command))
                    open[command] = (state, record, !command.StartsWith("DAT:ax", StringComparison.Ordinal) || !open.Keys.Any(k => !k.StartsWith("DAT:ax", StringComparison.Ordinal)));
                else if (StartEndedBy(command) is { } start && open.Remove(start, out var started))
                    index.AddSegment(start, started, record.Offset);
                continue;
            }
            // Measurements are most of the file and never replies: skip them without parsing.
            string type = VsspPacketReader.TypeOf(record.Data);
            if (VsspPacket.IsMeasurementType(type) || VsspPacket.IsNotificationType(type) || pending is not { } request) continue;
            var packet = VsspPacketReader.Parse(record.Data);
            if (!packet.Answers(request.Command)) continue;
            pending = null;
            index.Add(request.State, request.Command, record.Data);
            if (request.Command.StartsWith("GET:", StringComparison.Ordinal) && packet.Status == "000") index.LearnStartValue(state, request.Command, packet.Payload.Span);
            state = index.After(state, request.Command, packet);
        }
        foreach (var (command, started) in open) index.AddSegment(command, started, end);
        return index;
    }

    private void Add(string state, string command, byte[] reply)
    {
        if (!replies.TryGetValue((state, command), out var list)) replies[(state, command)] = list = new();
        list.Add(reply);
        latest[command] = reply;
    }

    private void AddSegment(string command, (string State, RecordingRecord Start, bool Notifications) started, long end)
    {
        if (!segments.TryGetValue((started.State, command), out var list)) segments[(started.State, command)] = list = new();
        list.Add(new(command, started.Start.Offset, end, started.Start.ElapsedUs, started.Notifications));
    }

    private static bool IsStart(string command) => command is "DAT:ri=1" or "DAT:ro=1" or "DAT:ax=1";

    /// <summary>The start command a stop ends, such as DAT:ri=1 for DAT:ri=0; null for any other command.</summary>
    internal static string? StartEndedBy(string command) =>
        command.EndsWith("=0", StringComparison.Ordinal) && command[..^1] + "1" is var start && IsStart(start) ? start : null;

    private static string Key(string setCommand) => setCommand.Split('=')[0];

    /// <summary>The settings state after command got reply: only a successful SET changes it.</summary>
    internal string After(string state, string command, VsspPacket reply) =>
        command.StartsWith("SET:", StringComparison.Ordinal) && reply.Status == "000" ? NextState(state, command) : state;

    // The last value of each setting that differs from its start value, in a fixed order.
    private string NextState(string state, string setCommand)
    {
        var settings = state.Length == 0 ? new List<string>() : state.Split('\n').ToList();
        settings.RemoveAll(s => Key(s) == Key(setCommand));
        if (startValues.GetValueOrDefault(Key(setCommand)) != setCommand) settings.Add(setCommand);
        return string.Join('\n', settings.OrderBy(Key, StringComparer.Ordinal));
    }

    // A GET:name reply ("GET:name", then the value) in a state where name was never set gives the sensor's starting value.
    private void LearnStartValue(string state, string command, ReadOnlySpan<byte> payload)
    {
        string key = "SET:" + command[4..];
        if (startValues.ContainsKey(key) || state.Split('\n').Any(s => Key(s) == key)) return;
        var lines = Encoding.ASCII.GetString(payload).Split('\n');
        if (lines.Length >= 2 && lines[1].Length > 0) startValues[key] = $"{key}={lines[1]}";
    }

    /// <summary>Commands whose replies depend on the settings, so they are never answered from another state.</summary>
    internal static bool IsStrict(string command) => IsStart(command) || Urg3dClient.IsCalibrationQuery(command);

    internal IReadOnlyList<byte[]>? Replies(string state, string command) => replies.GetValueOrDefault((state, command));
    internal byte[]? LatestReply(string command) => latest.GetValueOrDefault(command);
    internal IReadOnlyList<Segment>? Segments(string state, string startCommand) => segments.GetValueOrDefault((state, startCommand));
}
