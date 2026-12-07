using System.Buffers.Binary;
using System.Text;

namespace Urg3d.Tests;

internal static class Packets
{
    // Synthetic VER response for tests; not a device recording.
    internal const string Version = "vend:Hokuyo\nprod:YVT-35LX\nseri:TEST-ONLY\nfirm:fixture\nprot:VSSP 2.1\n";

    internal static byte[] Create(string type = "VER", string payload = Version, ushort headerLength = 24, string status = "000")
    {
        byte[] bytes = new byte[headerLength + Encoding.ASCII.GetByteCount(payload)];
        "VSSP"u8.CopyTo(bytes);
        Encoding.ASCII.GetBytes(type).CopyTo(bytes, 4);
        Encoding.ASCII.GetBytes(status).CopyTo(bytes, 8);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), headerLength);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(14), (ushort)bytes.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16), 0x12345678);
        Encoding.ASCII.GetBytes(payload).CopyTo(bytes, headerLength);
        return bytes;
    }
}
