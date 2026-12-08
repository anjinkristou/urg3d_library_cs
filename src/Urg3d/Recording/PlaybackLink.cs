using System.Diagnostics;
using System.Text;
using System.Threading.Channels;
using Urg3d.Protocol;
using Urg3d.Transport;

namespace Urg3d.Recording;

// Plays a recording in place of the sensor: commands are answered from the recording, and started acquisitions
// replay their recorded packets into the session's measurement queue, at the recorded pace or as fast as it is read.
internal sealed class PlaybackLink : ISensorLink
{
    private readonly RecordingIndex index;
    private readonly ReplayPace pace;
    private readonly bool loop;
    private readonly Channel<VsspPacket> output = Channel.CreateBounded<VsspPacket>(new BoundedChannelOptions(64) { SingleReader = true }); // replies
    private readonly Dictionary<(string, string), int> sent = new();
    private readonly Dictionary<(string, string), int> started = new();
    // Guarded by active: the acquisitions playing, a version bumped whenever they change, and the session's queue.
    private readonly List<Acquisition> active = new();
    private int activeVersion;
    private ChannelWriter<VsspPacket>? queue;
    private readonly SemaphoreSlim wake = new(0);
    private readonly CancellationTokenSource lifetime = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private Task? pump;
    private string state = RecordingIndex.InitialState;

    private sealed class Acquisition(Segment segment, long startUs)
    {
        internal Segment Segment { get; } = segment;
        internal string Type { get; } = "_" + segment.StartCommand[4..6]; // DAT:ri=1 plays _ri packets
        internal long StartUs { get; set; } = startUs;
        internal RecordingReader? Reader { get; set; }
        internal VsspPacket? Next { get; set; }
        internal long NextDueUs { get; set; }
        internal bool Exhausted { get; set; }
        internal bool Played { get; set; }
    }

    internal PlaybackLink(RecordingIndex index, ReplayPace pace, bool loop)
    {
        this.index = index;
        this.pace = pace;
        this.loop = loop;
    }

    public void Measuring(ChannelWriter<VsspPacket>? measurementQueue)
    {
        lock (active) queue = measurementQueue;
    }

    public async ValueTask SendAsync(byte[] command, CancellationToken ct)
    {
        string text = Encoding.ASCII.GetString(command).TrimEnd('\n');
        var packet = VsspPacketReader.Parse(Reply(text)
            ?? throw new Urg3dProtocolException($"The recording has no reply to '{text}' with the current sensor settings."));
        state = index.After(state, text, packet);
        if (RecordingIndex.StartEndedBy(text) is { } stopped)
            lock (active) { active.RemoveAll(a => a.Segment.StartCommand == stopped); activeVersion++; }
        await output.Writer.WriteAsync(packet, ct).ConfigureAwait(false);
        if (text == "RST") output.Writer.TryComplete(); // the sensor closes the connection after RST
        if (packet.Status == "000" && index.Segments(state, text) is { Count: > 0 } segments)
        {
            var segment = Next(started, (state, text), segments);
            lock (active) { active.Add(new(segment, NowUs)); activeVersion++; }
            pump ??= Task.Run(PumpAsync);
            wake.Release();
        }
    }

    private long NowUs => clock.Elapsed.Ticks / TimeSpan.TicksPerMicrosecond;

    private async Task PumpAsync()
    {
        var token = lifetime.Token;
        var playing = new List<Acquisition>();
        int seen = -1;
        try
        {
            while (true)
            {
                if (Volatile.Read(ref activeVersion) != seen)
                    lock (active)
                    {
                        foreach (var gone in playing.Where(a => !active.Contains(a))) gone.Reader?.Dispose();
                        playing.RemoveAll(a => !active.Contains(a));
                        playing.AddRange(active.Where(a => !playing.Contains(a)));
                        seen = activeVersion;
                    }
                if (playing.Count == 0) { await wake.WaitAsync(token).ConfigureAwait(false); continue; }
                Acquisition? next = null;
                foreach (var a in playing)
                {
                    if (a.Next is null && !a.Exhausted) Advance(a);
                    if (a.Next is not null && (next is null || a.NextDueUs < next.NextDueUs)) next = a;
                }
                if (next is null)
                {
                    if (loop && playing.Any(a => a.Played))
                    {
                        foreach (var a in playing) { a.Reader!.Seek(a.Segment.FirstOffset); a.StartUs = NowUs; a.Exhausted = false; a.Played = false; }
                        continue;
                    }
                    lock (active)
                    {
                        if (activeVersion != seen) continue; // a stop or start came in: re-sync first
                        active.RemoveAll(playing.Contains);
                        activeVersion++;
                        queue?.TryComplete(); // end of the recorded data: the stream completes as after a stop
                    }
                    continue;
                }
                long wait = next.NextDueUs - NowUs;
                if (pace == ReplayPace.Recorded && wait > 0)
                {
                    // Wake at least every 50 ms, so a stop takes effect during long recorded gaps.
                    await Task.Delay(TimeSpan.FromMicroseconds(Math.Min(wait, 50_000)), token).ConfigureAwait(false);
                    continue;
                }
                // Taking the queue under the lock means a packet never reaches the queue of a later acquisition.
                ChannelWriter<VsspPacket>? target;
                lock (active)
                {
                    if (activeVersion != seen) continue; // a stop or start came in: re-sync first
                    target = queue;
                }
                var packet = next.Next!;
                next.Next = null;
                next.Played = true;
                // What the session's receive loop does with a live packet: an error ends the session, the rest is queued.
                if (packet.IsFatalNotification) throw new Urg3dSensorException(packet.Type, packet.Status, Encoding.ASCII.GetString(packet.Payload.Span));
                if (target is null) continue; // not acquiring: dropped
                if (pace == ReplayPace.Fast)
                {
                    try { await target.WriteAsync(packet, token).ConfigureAwait(false); } // waits for room: fast replay never overflows
                    catch (ChannelClosedException) { } // stopped while waiting: dropped
                }
                else if (!target.TryWrite(packet))
                {
                    lock (active) if (queue != target) continue; // the queue was completed by a stop, not full
                    throw SensorSession.QueueOverflow();
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { output.Writer.TryComplete(ex); } // the session fails with the real cause, not a stream timeout
        finally { foreach (var a in playing) a.Reader?.Dispose(); }
    }

    // Reads ahead to the acquisition's next packet: its own data type, and notifications when it carries them.
    private void Advance(Acquisition a)
    {
        if (a.Reader is null) { a.Reader = new RecordingReader(index.FilePath); a.Reader.Seek(a.Segment.FirstOffset); }
        while (a.Reader.TryRead(out var record) && record.Offset < a.Segment.EndOffset)
        {
            if (record.Kind != RecordKind.Packet) continue;
            string type = VsspPacketReader.TypeOf(record.Data); // the other acquisition's packets are skipped unparsed
            if (type == a.Type || (a.Segment.CarriesNotifications && VsspPacket.IsNotificationType(type)))
            {
                a.Next = VsspPacketReader.Parse(record.Data);
                a.NextDueUs = a.StartUs + record.ElapsedUs - a.Segment.StartElapsedUs;
                return;
            }
        }
        a.Exhausted = true;
    }

    private byte[]? Reply(string command) =>
        index.Replies(state, command) is { } recorded ? Next(sent, (state, command), recorded)
        : RecordingIndex.IsStrict(command) ? null : index.LatestReply(command);

    // A repeated command or start walks its recorded replies or acquisitions in order, then repeats the last.
    private static T Next<T>(Dictionary<(string, string), int> uses, (string, string) key, IReadOnlyList<T> recorded)
    {
        int count = uses.GetValueOrDefault(key);
        uses[key] = count + 1;
        return recorded[Math.Min(count, recorded.Count - 1)];
    }

    public async ValueTask<VsspPacket> ReceiveAsync(CancellationToken ct)
    {
        while (await output.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
            if (output.Reader.TryRead(out var packet)) return packet;
        throw new IOException("The recording connection closed after RST.");
    }

    public void Dispose()
    {
        lifetime.Cancel();
        output.Writer.TryComplete();
    }
}
