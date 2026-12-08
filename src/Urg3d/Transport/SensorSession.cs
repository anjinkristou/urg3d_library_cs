using System.Text;
using System.Threading.Channels;
using Urg3d.Protocol;

namespace Urg3d.Transport;

// One receive loop per TCP session. The client serializes command issuance.
internal sealed class SensorSession : IAsyncDisposable
{
    private readonly ISensorLink link;
    private readonly CancellationTokenSource lifetime = new();
    private readonly object sync = new();
    private readonly Task reader;
    private Pending? pending;
    private Channel<VsspPacket>? measurements;
    private Exception? failure;
    internal bool IsClosed => Failure is not null;
    internal Exception? Failure { get { lock (sync) return failure; } }
    private sealed record Pending(string Command, TaskCompletionSource<VsspPacket> Completion);

    internal SensorSession(ISensorLink link)
    {
        this.link = link;
        reader = ReceiveAsync();
    }

    internal ChannelReader<VsspPacket> BeginMeasurements(int capacity)
    {
        lock (sync)
        {
            ThrowIfClosed();
            if (measurements is not null) throw new InvalidOperationException("Acquisition is already active.");
            measurements = Channel.CreateBounded<VsspPacket>(new BoundedChannelOptions(capacity)
            { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
            link.Measuring(measurements.Writer);
            return measurements.Reader;
        }
    }

    internal void EndMeasurements()
    {
        // The link lets go of the queue before it completes, so a replayed packet it cannot add is known to be dropped, not lost.
        lock (sync) { link.Measuring(null); measurements?.Writer.TryComplete(); measurements = null; }
    }

    internal async Task<VsspPacket> CommandAsync(string command, TimeSpan timeout, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timeout);
        var request = new Pending(command.TrimEnd('\n'),
            new TaskCompletionSource<VsspPacket>(TaskCreationOptions.RunContinuationsAsynchronously));
        lock (sync) { ThrowIfClosed(); pending = request; }
        try
        {
            await link.SendAsync(Encoding.ASCII.GetBytes(command), deadline.Token).ConfigureAwait(false);
            return await request.Completion.Task.WaitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && !lifetime.IsCancellationRequested)
        {
            var error = new TimeoutException("Sensor command timed out; reconnect before retrying.");
            Fail(error);
            throw error;
        }
        catch (Urg3dSensorException) when (!IsClosed) { throw; } // the sensor refused this command; the link is still in step
        catch (Exception ex) { Fail(ex); throw; }
        finally { lock (sync) { if (pending == request) pending = null; } }
    }

    private async Task ReceiveAsync()
    {
        try
        {
            while (true)
            {
                var packet = await link.ReceiveAsync(lifetime.Token).ConfigureAwait(false);
                lock (sync)
                {
                    bool notification = packet.IsNotification;
                    if (packet.IsFatalNotification)
                        throw new Urg3dSensorException(packet.Type, packet.Status, Encoding.ASCII.GetString(packet.Payload.Span));
                    // Routine notifications can also arrive when not acquiring, even right after connecting; with no
                    // stream to deliver them to, they are dropped.
                    if (notification && measurements is null) continue;
                    if (packet.IsMeasurement || notification)
                    {
                        if (measurements is not null && !measurements.Writer.TryWrite(packet)) throw QueueOverflow();
                    }
                    else if (pending is { } request && packet.Answers(request.Command))
                    {
                        if (packet.Status != "000")
                            request.Completion.TrySetException(new Urg3dSensorException(packet.Type, packet.Status, Encoding.ASCII.GetString(packet.Payload.Span)));
                        else request.Completion.TrySetResult(packet);
                    }
                }
            }
        }
        catch (Exception ex) { Fail(ex); }
    }

    internal static IOException QueueOverflow() =>
        new("Measurement queue overflow. Consume data faster or increase the queue capacity; reconnect before retrying.");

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
        link.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        Fail(new ObjectDisposedException(nameof(SensorSession)));
        await reader.ConfigureAwait(false);
        lifetime.Dispose();
    }
}
