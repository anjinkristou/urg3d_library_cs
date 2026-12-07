using System.Text;
using System.Threading.Channels;
using Urg3d.Protocol;

namespace Urg3d.Transport;

// One receive loop per TCP session. The client serializes command issuance.
internal sealed class SensorSession : IAsyncDisposable
{
    private readonly TcpConnection connection;
    private readonly BufferedStream input; // header and body usually arrive in one socket read
    private readonly CancellationTokenSource lifetime = new();
    private readonly object sync = new();
    private readonly Task reader;
    private Pending? pending;
    private Channel<VsspPacket>? measurements;
    private Exception? failure;
    internal bool IsClosed => Failure is not null;
    internal Exception? Failure { get { lock (sync) return failure; } }
    private sealed record Pending(string Type, string Prefix, TaskCompletionSource<VsspPacket> Completion);

    internal SensorSession(TcpConnection connection)
    {
        this.connection = connection;
        input = new BufferedStream(connection.Stream, 65536);
        reader = ReceiveAsync();
    }

    internal ChannelReader<VsspPacket> BeginMeasurements(int capacity)
    {
        lock (sync)
        {
            ThrowIfClosed();
            if (measurements is not null) throw new InvalidOperationException("Acquisition is already active.");
            measurements = Channel.CreateBounded<VsspPacket>(new BoundedChannelOptions(capacity)
            { SingleWriter = true, SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
            return measurements.Reader;
        }
    }

    internal void EndMeasurements()
    {
        lock (sync) { measurements?.Writer.TryComplete(); measurements = null; }
    }

    internal async Task<VsspPacket> CommandAsync(string command, string prefix, TimeSpan timeout, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timeout);
        var request = new Pending(command[..3], prefix,
            new TaskCompletionSource<VsspPacket>(TaskCreationOptions.RunContinuationsAsynchronously));
        lock (sync) { ThrowIfClosed(); pending = request; }
        try
        {
            await connection.Stream.WriteAsync(Encoding.ASCII.GetBytes(command), deadline.Token).ConfigureAwait(false);
            return await request.Completion.Task.WaitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && !lifetime.IsCancellationRequested)
        {
            var error = new TimeoutException("Sensor command timed out; reconnect before retrying.");
            Fail(error);
            throw error;
        }
        catch (Exception ex) { Fail(ex); throw; }
        finally { lock (sync) { if (pending == request) pending = null; } }
    }

    private async Task ReceiveAsync()
    {
        try
        {
            while (true)
            {
                var packet = await VsspPacketReader.ReadAsync(input, lifetime.Token).ConfigureAwait(false);
                lock (sync)
                {
                    bool notification = packet.Type is "ERR" or "_er";
                    if (notification && (packet.Status == "000" || packet.Status[0] != '0'))
                        throw new Urg3dSensorException(packet.Type, packet.Status, Encoding.ASCII.GetString(packet.Payload));
                    // Routine 0xx notifications (such as 021/022 timeouts) can also arrive when not acquiring, even
                    // right after connecting; with no stream to deliver them to, they are dropped.
                    if (notification && measurements is null) continue;
                    if (packet.Type is "_ro" or "_ri" or "_ax" || notification)
                    {
                        if (measurements is not null && !measurements.Writer.TryWrite(packet))
                            throw new IOException("Measurement queue overflow. Consume data faster or increase the queue capacity; reconnect before retrying.");
                    }
                    else if (pending is { } request && packet.Type == request.Type &&
                        Encoding.ASCII.GetString(packet.Payload) is var text && text.StartsWith(request.Prefix, StringComparison.Ordinal))
                    {
                        if (packet.Status != "000") request.Completion.TrySetException(new Urg3dSensorException(packet.Type, packet.Status, text));
                        else request.Completion.TrySetResult(packet);
                    }
                }
            }
        }
        catch (Exception ex) { Fail(ex); }
    }

    private void ThrowIfClosed()
    {
        if (failure is not null) throw new IOException("The sensor session has closed; reconnect before retrying.", failure);
    }

    internal void Fail(Exception ex)
    {
        lock (sync)
        {
            if (failure is not null) return;
            failure = ex;
            pending?.Completion.TrySetException(ex);
            measurements?.Writer.TryComplete(ex);
        }
        lifetime.Cancel();
        connection.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        Fail(new ObjectDisposedException(nameof(SensorSession)));
        await reader.ConfigureAwait(false);
        lifetime.Dispose();
    }
}
