using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using Urg3d.Models;
using Urg3d.Protocol;
using Urg3d.Recording;
using Urg3d.Transport;

namespace Urg3d;

/// <summary>Managed command and streaming client for YVT-35LX sensors using VSSP 2.1 (2.2 is also accepted).</summary>
public sealed class Urg3dClient : IAsyncDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly TimeSpan timeout;
    private SensorSession? session;
    private Calibration? calibration;
    private ChannelReader<VsspPacket>? stream;
    private string? rangeCommand;
    private bool auxiliary;
    private bool disposed;
    private int consumer;

    /// <summary>Creates a client with a timeout for each command and stream read.</summary>
    /// <param name="operationTimeout">A positive duration; null selects five seconds.</param>
    public Urg3dClient(TimeSpan? operationTimeout = null)
    {
        timeout = operationTimeout ?? TimeSpan.FromSeconds(5);
        if (timeout <= TimeSpan.Zero || timeout.TotalMilliseconds > uint.MaxValue - 1)
            throw new ArgumentOutOfRangeException(nameof(operationTimeout));
    }

    /// <summary>Opens TCP without changing sensor settings or acquisition state, or opens a recording to replay.</summary>
    /// <param name="host">Configured sensor IP address or hostname, optionally with <c>?record=</c> and a file or folder to
    /// record the session; or <c>file:</c> and a recording to replay, optionally with <c>?pace=fast</c> and <c>&amp;loop=true</c>.</param>
    /// <param name="port">Configured TCP port, default 10940; ignored for a recording.</param>
    /// <param name="cancellationToken">Cancels waiting or connecting.</param>
    public Task ConnectAsync(string host, int port = 10940, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        var address = SensorAddress.Parse(host);
        return Locked(async () =>
        {
            if (session is { IsClosed: false }) throw new InvalidOperationException("Already connected.");
            if (session is not null) await CloseCore();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(timeout);
            if (address.ReplayPath is { } recording)
            {
                // Indexing a long recording takes a while: keep it off the caller's (possibly UI) thread. The operation
                // timeout does not apply, since a large file on a slow disk can legitimately take longer.
                var index = await Task.Run(() => RecordingIndex.Load(recording, cancellationToken), cancellationToken).ConfigureAwait(false);
                session = new SensorSession(new PlaybackLink(index, address.Pace, address.Loop));
                return;
            }
            try
            {
                session = new SensorSession(await TcpLink.ConnectAsync(address.Host!, port, address.RecordPath, deadline.Token).ConfigureAwait(false));
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            { throw new TimeoutException("Sensor connection timed out."); }
        }, cancellationToken);
    }

    /// <summary>Queries immutable identification information using VER.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    public Task<SensorInfo> GetSensorInfoAsync(CancellationToken cancellationToken = default)
        => Locked(() => ReadInfo(cancellationToken), cancellationToken);

    /// <summary>Stops acquisition, verifies VSSP 2.1/2.2, and loads current angle calibration.</summary>
    /// <param name="cancellationToken">Cancels initialization.</param>
    /// <remarks>Settings are preserved. Other protocol families are rejected rather than guessed.</remarks>
    public Task InitializeAsync(CancellationToken cancellationToken = default) => Locked(async () =>
    {
        EnsureStopped();
        calibration = null;
        var info = await ReadInfo(cancellationToken);
        if (info.ProtocolVersion is not ("2.1" or "2.2") || !info.Product.StartsWith("YVT-35LX", StringComparison.Ordinal))
            throw new NotSupportedException($"Initialization requires a YVT-35LX using VSSP 2.1 or 2.2; received {info.Product} / {info.ProtocolVersion}.");
        foreach (string mode in new[] { "ro", "ri", "ax" }) await Command($"DAT:{mode}=0\n", cancellationToken);
        await LoadCalibration(cancellationToken);
    }, cancellationToken);

    /// <summary>Waits until range and auxiliary acquisition report ready.</summary>
    /// <param name="maximumWait">Overall startup deadline, default 90 seconds.</param>
    /// <param name="cancellationToken">Cancels waiting.</param>
    public async Task WaitUntilReadyAsync(TimeSpan? maximumWait = null, CancellationToken cancellationToken = default)
    {
        var duration = maximumWait ?? TimeSpan.FromSeconds(90);
        if (duration <= TimeSpan.Zero || duration.TotalMilliseconds > uint.MaxValue - 1) throw new ArgumentOutOfRangeException(nameof(maximumWait));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(duration);
        try
        {
            while (true)
            {
                var response = await SendCommandAsync("GET:stat", deadline.Token).ConfigureAwait(false);
                string text = Encoding.ASCII.GetString(response.Payload.Span);
                var lines = text.Split('\n');
                bool ready = true;
                foreach (var type in new[] { "_ro", "_ri", "_ax" })
                {
                    string? line = lines.FirstOrDefault(x => x.StartsWith(type + "=", StringComparison.Ordinal));
                    if (line is null || line.Length < 7) throw new Urg3dProtocolException("Missing acquisition status.");
                    string status = line.Substring(4, 3);
                    if (status == "099") ready = false;
                    else if (status != "000") throw new Urg3dSensorException(type, status, line);
                }
                if (ready) return;
                await Task.Delay(250, deadline.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { throw new TimeoutException("The sensor did not become ready before the startup deadline."); }
    }

    /// <summary>Reads current horizontal and vertical interlace counts.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    public Task<InterlaceSettings> GetInterlaceAsync(CancellationToken cancellationToken = default)
        => Locked(() => GetInterlaceCore(cancellationToken), cancellationToken);

    /// <summary>Changes interlace while stopped, then reloads calibration.</summary>
    /// <param name="horizontal">Motor count, 1 through 20.</param>
    /// <param name="vertical">REM count, 1 through 10.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <remarks>If the sensor refuses a value, calibration is reloaded for the settings then in effect and the refusal is thrown.
    /// A partial failure can leave sensor settings changed; query settings before retrying.</remarks>
    public Task SetInterlaceAsync(int horizontal, int vertical, CancellationToken cancellationToken = default)
    {
        if (horizontal is < 1 or > MaxHorizontalInterlace) throw new ArgumentOutOfRangeException(nameof(horizontal));
        if (vertical is < 1 or > MaxVerticalInterlace) throw new ArgumentOutOfRangeException(nameof(vertical));
        return Locked(async () =>
        {
            EnsureStopped();
            if (calibration is null) throw new InvalidOperationException("Initialize before changing interlace.");
            calibration = null;
            try
            {
                await Command(FormattableString.Invariant($"SET:_itl=0,{horizontal:00}\n"), cancellationToken);
                await Command(FormattableString.Invariant($"SET:_itv=0,{vertical:00}\n"), cancellationToken);
            }
            catch (Urg3dSensorException) when (session is { IsClosed: false })
            {
                await LoadCalibration(cancellationToken); // for the settings now in effect
                throw;
            }
            await LoadCalibration(cancellationToken);
        }, cancellationToken);
    }

    /// <summary>Starts range acquisition with optional auxiliary data.</summary>
    /// <param name="mode">Distance or distance/intensity mode.</param>
    /// <param name="includeAuxiliary">Also request auxiliary packets.</param>
    /// <param name="queueCapacity">Bounded packet queue; overflow fails the session rather than silently dropping data.</param>
    /// <param name="cancellationToken">Cancels starting.</param>
    public Task StartAsync(MeasurementMode mode = MeasurementMode.DistanceAndIntensity, bool includeAuxiliary = false,
        int queueCapacity = 512, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        return StartCore(mode == MeasurementMode.Distance ? "ro" : "ri", includeAuxiliary, queueCapacity, cancellationToken);
    }

    /// <summary>Starts auxiliary-only acquisition after initialization.</summary>
    /// <param name="queueCapacity">Maximum buffered packets.</param>
    /// <param name="cancellationToken">Cancels starting.</param>
    public Task StartAuxiliaryAsync(int queueCapacity = 512, CancellationToken cancellationToken = default)
        => StartCore(null, true, queueCapacity, cancellationToken);

    /// <summary>Reads owned range lines and auxiliary batches from the active acquisition.</summary>
    /// <param name="cancellationToken">Cancels reading and initiates best-effort acquisition stop.</param>
    /// <remarks>Exactly one consumer is allowed. Breaking or cancelling enumeration stops acquisition.</remarks>
    public async IAsyncEnumerable<SensorReading> ReadDataAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (Interlocked.CompareExchange(ref consumer, 1, 0) != 0) throw new InvalidOperationException("Only one measurement consumer is allowed.");
        SensorSession? owner = null;
        try
        {
            // A stream is only set while calibration is loaded.
            (owner, var input, var current) = await Locked(() => Task.FromResult((Active,
                stream ?? throw new InvalidOperationException("Start acquisition first."), calibration!)), cancellationToken);
            var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            try
            {
                while (true)
                {
                    if (input.TryRead(out var packet))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        yield return packet.Type switch
                        {
                            "_ax" => MeasurementDecoder.DecodeAuxiliary(packet),
                            "ERR" or "_er" => new SensorNotification(packet.Status, packet.Type, Encoding.ASCII.GetString(packet.Payload.Span)),
                            _ => MeasurementDecoder.DecodeLine(packet, current)
                        };
                        continue;
                    }
                    // The timeout runs only while waiting: time the caller spends on each item does not count.
                    if (!deadline.TryReset()) { deadline.Dispose(); deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken); }
                    deadline.CancelAfter(timeout);
                    bool available;
                    try { available = await input.WaitToReadAsync(deadline.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                    {
                        // Like a command timeout, this closes the session, so stopping does not wait on the silent link too.
                        var error = new TimeoutException("No measurement packet arrived before the stream timeout.");
                        owner.Fail(error);
                        throw error;
                    }
                    if (!available) break;
                }
            }
            finally { deadline.Dispose(); }
        }
        finally
        {
            try
            {
                if (owner is not null)
                    await Locked(async () => { if (session == owner) await StopCore(CancellationToken.None); }, CancellationToken.None, allowDisposed: true);
            }
            finally { Interlocked.Exchange(ref consumer, 0); }
        }
    }

    /// <summary>Reads range lines; auxiliary packets and recoverable sensor notifications are omitted.</summary>
    /// <remarks>YVT sensors routinely report 021/022 timeouts while streaming; use <see cref="ReadDataAsync"/> to observe them.</remarks>
    /// <param name="cancellationToken">Cancels enumeration.</param>
    public async IAsyncEnumerable<MeasurementLine> ReadLinesAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var data in ReadDataAsync(cancellationToken).ConfigureAwait(false))
        {
            if (data is MeasurementLine line) yield return line;
        }
    }

    /// <summary>Stops acquisition started by this client and completes the measurement queue.</summary>
    /// <param name="cancellationToken">Cancels stopping.</param>
    public Task StopAsync(CancellationToken cancellationToken = default) => Locked(() => StopCore(cancellationToken), cancellationToken);

    /// <summary>Reads assembled frames, reporting incomplete frames explicitly.</summary>
    /// <param name="cancellationToken">Cancels reading and stops acquisition.</param>
    /// <remarks>The trailing partial frame is returned on normal completion, not on cancellation.</remarks>
    public async IAsyncEnumerable<MeasurementFrame> ReadFramesAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // Use the interlace read at initialization; no command is sent during acquisition.
        var current = await Locked(() => Task.FromResult(calibration ?? throw new InvalidOperationException("Initialize first.")), cancellationToken);
        var assembler = new FrameAssembler(new(current.HorizontalInterlace, current.VerticalAngles.Length));
        await foreach (var line in ReadLinesAsync(cancellationToken).ConfigureAwait(false))
        {
            var completed = assembler.Add(line);
            if (completed is not null) yield return completed;
        }
        if (assembler.Flush() is { } last) yield return last;
    }

    /// <summary>Explicitly requests a sensor restart, then closes the connection.</summary>
    /// <param name="cancellationToken">Cancels the command.</param>
    /// <remarks>Does not reconnect automatically. The sensor can accept connections briefly before it resets; wait a few seconds, reconnect, then call <see cref="WaitUntilReadyAsync"/>.</remarks>
    public Task RestartAsync(CancellationToken cancellationToken = default) => Locked(async () =>
    {
        EnsureStopped();
        // The YVT-35LX-FK answers RST with an empty payload (no command echo), then closes TCP.
        try { await Command("RST\n", cancellationToken); }
        finally { await CloseCore(); }
    }, cancellationToken);

    /// <summary>Sends a raw ASCII command while stopped and returns its matching response.</summary>
    /// <param name="command">One command, with optional final LF; at most 64 bytes including LF.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <remarks>Commands other than GET/VER invalidate calibration. Raw acquisition commands are rejected; use Start/Stop.</remarks>
    public Task<CommandResponse> SendCommandAsync(string command, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        string value = command.TrimEnd('\n');
        if (value.Length < 3 || value.Length > 63 || value.AsSpan().ContainsAnyExceptInRange(' ', '~')) throw new ArgumentException("Expected one printable ASCII command of 3–63 characters.", nameof(command));
        if (value.StartsWith("DAT", StringComparison.Ordinal)) throw new ArgumentException("Use acquisition methods for DAT commands.", nameof(command));
        return Locked(async () =>
        {
            EnsureStopped();
            if (!value.StartsWith("GET:", StringComparison.Ordinal) && value != "VER") calibration = null;
            var response = await Command(value + "\n", cancellationToken);
            return new CommandResponse(response.Type, response.Status, response.Payload);
        }, cancellationToken);
    }

    /// <summary>Stops active acquisition where possible and closes TCP; the client can reconnect.</summary>
    /// <param name="cancellationToken">Cancels waiting for the client lock.</param>
    public Task DisconnectAsync(CancellationToken cancellationToken = default)
        => Locked(() => StopAndCloseCore(cancellationToken), cancellationToken, allowDisposed: true);

    /// <summary>Stops acquisition where possible and closes the connection permanently.</summary>
    public async ValueTask DisposeAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (disposed) return;
            disposed = true;
            await StopAndCloseCore(CancellationToken.None);
        }
        finally { gate.Release(); }
    }

    internal const int MaxHorizontalInterlace = 20, MaxVerticalInterlace = 10;

    private SensorSession Active => session switch
    {
        null => throw new InvalidOperationException("Connect to the sensor first."),
        { Failure: { } failure } => throw new InvalidOperationException("The sensor session has closed; reconnect before retrying.", failure),
        var s => s,
    };
    private void EnsureStopped()
    {
        if (stream is not null || Volatile.Read(ref consumer) != 0)
            throw new InvalidOperationException("Stop acquisition and dispose its enumerator before this operation.");
    }
    // Replies normally start with the command; VER replies with the vendor line and RST with an empty payload.
    private Task<VsspPacket> Command(string command, CancellationToken ct) => Active.CommandAsync(command, timeout, ct);

    // Calibration queries. Their replies depend on the sensor settings, so replay answers them only from the same settings.
    internal const string HorizontalInterlaceQuery = "GET:_itl", VerticalInterlaceQuery = "GET:_itv", HorizontalTableQuery = "GET:tblh";
    internal static string VerticalTableQuery(int row) => FormattableString.Invariant($"GET:tv{row:00}");
    internal static bool IsCalibrationQuery(string command) =>
        command is HorizontalInterlaceQuery or VerticalInterlaceQuery or HorizontalTableQuery ||
        (command.Length == 8 && command.StartsWith("GET:tv", StringComparison.Ordinal) && char.IsAsciiDigit(command[6]) && char.IsAsciiDigit(command[7]));
    private async Task<SensorInfo> ReadInfo(CancellationToken ct) => SensorInfo.Parse((await Command("VER\n", ct)).Payload.Span);
    private Task StartCore(string? range, bool includeAuxiliary, int queueCapacity, CancellationToken ct)
    {
        if (queueCapacity is < 1 or > 65536) throw new ArgumentOutOfRangeException(nameof(queueCapacity));
        return Locked(async () =>
        {
            EnsureStopped();
            if (calibration is null) throw new InvalidOperationException("Initialize before starting acquisition.");
            stream = Active.BeginMeasurements(queueCapacity);
            rangeCommand = range;
            auxiliary = includeAuxiliary;
            try
            {
                if (rangeCommand is not null) await Command($"DAT:{rangeCommand}=1\n", ct);
                if (auxiliary) await Command("DAT:ax=1\n", ct);
            }
            catch { await CloseCore(); throw; }
        }, ct);
    }
    private async Task<InterlaceSettings> GetInterlaceCore(CancellationToken ct)
    {
        async Task<int> Read(string query, int max)
        {
            string text = Encoding.ASCII.GetString((await Command(query + "\n", ct)).Payload.Span);
            var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length < 2 || !lines[1].StartsWith("0,", StringComparison.Ordinal) ||
                !int.TryParse(lines[1][2..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) || count < 1 || count > max)
                throw new Urg3dProtocolException("Invalid interlace response.");
            return count;
        }
        return new(await Read(HorizontalInterlaceQuery, MaxHorizontalInterlace), await Read(VerticalInterlaceQuery, MaxVerticalInterlace));
    }
    private async Task LoadCalibration(CancellationToken ct)
    {
        var settings = await GetInterlaceCore(ct);
        var horizontal = MeasurementDecoder.ParseTable((await Command(HorizontalTableQuery + "\n", ct)).Payload, false);
        var vertical = new double[settings.Vertical][];
        for (int i = 0; i < vertical.Length; i++)
            vertical[i] = MeasurementDecoder.ParseTable((await Command(VerticalTableQuery(i) + "\n", ct)).Payload, true);
        calibration = new(horizontal, vertical, settings.Horizontal);
    }
    private async Task StopCore(CancellationToken ct)
    {
        if (stream is null) return;
        // Complete the queue first: packets arriving before the sensor stops are dropped instead of overflowing it.
        session?.EndMeasurements();
        try
        {
            if (session is { IsClosed: false })
            {
                if (rangeCommand is not null) await Command($"DAT:{rangeCommand}=0\n", ct);
                if (auxiliary) await Command("DAT:ax=0\n", ct);
            }
        }
        finally { stream = null; rangeCommand = null; auxiliary = false; }
    }
    private async Task StopAndCloseCore(CancellationToken ct)
    {
        try { await StopCore(ct); } catch (IOException) { } catch (TimeoutException) { }
        finally { await CloseCore(); }
    }
    private async Task CloseCore()
    {
        var old = session;
        session = null; calibration = null; stream = null; rangeCommand = null; auxiliary = false;
        if (old is not null) await old.DisposeAsync().ConfigureAwait(false);
    }
    private Task Locked(Func<Task> action, CancellationToken ct, bool allowDisposed = false)
        => Locked(async () => { await action().ConfigureAwait(false); return true; }, ct, allowDisposed);
    private async Task<T> Locked<T>(Func<Task<T>> action, CancellationToken ct, bool allowDisposed = false)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try { if (!allowDisposed) ObjectDisposedException.ThrowIf(disposed, this); return await action().ConfigureAwait(false); }
        finally { gate.Release(); }
    }
}
