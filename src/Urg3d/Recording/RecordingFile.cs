using System.Buffers.Binary;
using System.Diagnostics;
using Urg3d.Protocol;

namespace Urg3d.Recording;

internal enum RecordKind : byte { Command = 1, Packet = 2 }

// Offset is the file position of the record's kind byte.
internal readonly record struct RecordingRecord(RecordKind Kind, long ElapsedUs, long Offset, byte[] Data);

// File layout (little-endian): "URG3DREC", uint16 version 1, uint16 reserved, int64 UTC start in Unix ms;
// then records: uint8 kind, int64 microseconds since the start, int32 length, data.
internal static class RecordingFormat
{
    internal const int HeaderSize = 20, RecordHeaderSize = 13, Version = 1;
    internal static ReadOnlySpan<byte> Magic => "URG3DREC"u8;
}

internal sealed class RecordingWriter : IDisposable
{
    private readonly object sync = new();
    private readonly Stream output;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Timer flusher;
    private Exception? failure;
    private bool disposed;

    internal RecordingWriter(Stream output, string? filePath = null)
    {
        this.output = new BufferedStream(output, 65536);
        FilePath = filePath;
        Span<byte> header = stackalloc byte[RecordingFormat.HeaderSize];
        RecordingFormat.Magic.CopyTo(header);
        BinaryPrimitives.WriteUInt16LittleEndian(header[8..], RecordingFormat.Version);
        BinaryPrimitives.WriteUInt16LittleEndian(header[10..], 0);
        BinaryPrimitives.WriteInt64LittleEndian(header[12..], DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        this.output.Write(header);
        // A crash then loses at most about a second of recording.
        flusher = new Timer(_ => Flush(), null, 1000, 1000);
    }

    internal string? FilePath { get; }

    /// <summary>Creates a new file at path, or a timestamped file when path is a folder; never overwrites.</summary>
    internal static RecordingWriter Create(string path)
    {
        if (Directory.Exists(path)) path = Path.Combine(path, $"sensor-{DateTime.Now:yyyyMMdd-HHmmss-fff}.urg3d");
        string stem = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetFileNameWithoutExtension(path));
        string extension = Path.GetExtension(path);
        for (int n = 1; ; n++)
        {
            string candidate = n == 1 ? path : $"{stem}-{n}{extension}";
            try
            {
                return new RecordingWriter(new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.Read), candidate);
            }
            catch (IOException) when (File.Exists(candidate)) { }
        }
    }

    internal void WriteCommand(ReadOnlySpan<byte> command) => Write(RecordKind.Command, command);
    internal void WritePacket(ReadOnlySpan<byte> raw) => Write(RecordKind.Packet, raw);

    private void Write(RecordKind kind, ReadOnlySpan<byte> data)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (failure is not null) throw new IOException("Writing the recording failed.", failure);
            Span<byte> header = stackalloc byte[RecordingFormat.RecordHeaderSize];
            header[0] = (byte)kind;
            BinaryPrimitives.WriteInt64LittleEndian(header[1..], clock.Elapsed.Ticks / TimeSpan.TicksPerMicrosecond);
            BinaryPrimitives.WriteInt32LittleEndian(header[9..], data.Length);
            output.Write(header);
            output.Write(data);
        }
    }

    private void Flush()
    {
        lock (sync)
        {
            if (disposed || failure is not null) return;
            // A failure here is reported by the next write.
            try { output.Flush(); } catch (Exception ex) { failure = ex; }
        }
    }

    public void Dispose()
    {
        flusher.Dispose();
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
            try { output.Dispose(); } catch (IOException) { } // closing must not fail the caller's disconnect
        }
    }
}

internal sealed class RecordingReader : IDisposable
{
    private readonly Stream input;
    private readonly byte[] header = new byte[RecordingFormat.RecordHeaderSize];

    // ReadWrite sharing lets a recording be replayed while it is still being written.
    internal RecordingReader(string path) : this(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536)) { }

    internal RecordingReader(Stream input)
    {
        this.input = input;
        const int HeaderSize = RecordingFormat.HeaderSize;
        byte[] file = new byte[HeaderSize];
        try
        {
            if (input.ReadAtLeast(file, HeaderSize, throwOnEndOfStream: false) < HeaderSize || !file.AsSpan(0, 8).SequenceEqual(RecordingFormat.Magic))
                throw new Urg3dProtocolException("Not a URG3D recording.");
            int version = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(8));
            if (version != RecordingFormat.Version) throw new Urg3dProtocolException($"Unsupported recording format version {version}.");
        }
        catch { input.Dispose(); throw; }
    }

    /// <summary>Reads the next record; false at the end of the file, including after an incomplete final record or a zero-filled tail.</summary>
    internal bool TryRead(out RecordingRecord record)
    {
        record = default;
        long offset = input.Position;
        if (input.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length) return false;
        if (!header.AsSpan().ContainsAnyExcept((byte)0)) return false; // zeros left by a power loss mark the end
        var kind = (RecordKind)header[0];
        long elapsed = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(1));
        int length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(9));
        if (kind is not (RecordKind.Command or RecordKind.Packet) || length < 0 || length > VsspPacketReader.MaximumPacketSize)
            throw new Urg3dProtocolException($"Corrupt recording record at offset {offset}.");
        byte[] data = new byte[length];
        if (input.ReadAtLeast(data, length, throwOnEndOfStream: false) < length) return false;
        record = new(kind, elapsed, offset, data);
        return true;
    }

    internal void Seek(long offset) => input.Position = offset;

    public void Dispose() => input.Dispose();
}
