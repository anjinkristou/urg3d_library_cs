using System.Buffers.Binary;
using System.Text;

namespace Urg3d.Protocol;

// Wire offsets follow upstream URG3D_VSSP_HEADER_T; never marshal native structs.
internal static class VsspPacketReader
{
    internal const int HeaderSize = 24;
    internal const int MaximumPacketSize = 16384;

    /// <summary>Reads one whole packet, header included, after checking its marker and lengths.</summary>
    internal static async ValueTask<byte[]> ReadRawAsync(Stream stream, CancellationToken cancellationToken)
    {
        byte[] header = new byte[HeaderSize];
        await stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        int packetLength = CheckHeader(header);
        byte[] raw = new byte[packetLength];
        header.CopyTo(raw, 0);
        await stream.ReadExactlyAsync(raw.AsMemory(HeaderSize), cancellationToken).ConfigureAwait(false);
        return raw;
    }

    internal static VsspPacket Parse(byte[] raw)
    {
        if (raw.Length < HeaderSize || CheckHeader(raw) != raw.Length) throw new Urg3dProtocolException("Invalid VSSP packet length.");
        int headerLength = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(12));
        return new VsspPacket(
            Encoding.ASCII.GetString(raw, 4, 3), Encoding.ASCII.GetString(raw, 8, 3),
            BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(16)), raw.AsMemory(headerLength));
    }

    /// <summary>The packet type alone, to skip packets without parsing them; Parse still checks the ones kept.</summary>
    internal static string TypeOf(byte[] raw) => raw.Length >= HeaderSize ? Encoding.ASCII.GetString(raw, 4, 3) : "";

    private static int CheckHeader(ReadOnlySpan<byte> header)
    {
        if (!header[..4].SequenceEqual("VSSP"u8))
            throw new Urg3dProtocolException("Invalid VSSP packet marker.");
        int headerLength = BinaryPrimitives.ReadUInt16LittleEndian(header[12..]);
        int packetLength = BinaryPrimitives.ReadUInt16LittleEndian(header[14..]);
        if (headerLength < HeaderSize || packetLength < headerLength || packetLength > MaximumPacketSize)
            throw new Urg3dProtocolException("Invalid VSSP packet length.");
        return packetLength;
    }
}
