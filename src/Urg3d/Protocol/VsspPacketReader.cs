using System.Buffers.Binary;
using System.Text;

namespace Urg3d.Protocol;

// Wire offsets follow upstream URG3D_VSSP_HEADER_T; never marshal native structs.
internal static class VsspPacketReader
{
    internal const int HeaderSize = 24;
    internal const int MaximumPacketSize = 16384;

    internal static async ValueTask<VsspPacket> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        byte[] header = new byte[HeaderSize];
        await stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        if (!header.AsSpan(0, 4).SequenceEqual("VSSP"u8))
            throw new Urg3dProtocolException("Invalid VSSP packet marker.");

        int headerLength = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(12));
        int packetLength = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(14));
        if (headerLength < HeaderSize || packetLength < headerLength || packetLength > MaximumPacketSize)
            throw new Urg3dProtocolException("Invalid VSSP packet length.");

        byte[] body = new byte[packetLength - HeaderSize];
        await stream.ReadExactlyAsync(body, cancellationToken).ConfigureAwait(false);
        return new VsspPacket(
            Encoding.ASCII.GetString(header, 4, 3), Encoding.ASCII.GetString(header, 8, 3),
            BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(16)),
            BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(20)),
            body.AsSpan(headerLength - HeaderSize).ToArray());
    }
}
