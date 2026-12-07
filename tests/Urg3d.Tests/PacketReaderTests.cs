using System.Buffers.Binary;
using System.Text;
using Urg3d.Models;
using Urg3d.Protocol;

namespace Urg3d.Tests;

public sealed class PacketReaderTests
{
    [Fact]
    public async Task HandlesOneByteReadsExtendedHeadersAndConsecutivePackets()
    {
        using var stream = new FragmentedStream([.. Packets.Create(headerLength: 28), .. Packets.Create()]);
        var first = await VsspPacketReader.ReadAsync(stream, default);
        var second = await VsspPacketReader.ReadAsync(stream, default);
        Assert.Equal(0x12345678u, first.ReceivedTimeMs);
        Assert.Equal("VER", second.Type);
        Assert.Equal("YVT-35LX", SensorInfo.Parse(first.Payload).Product);
        Assert.Equal(stream.Length, stream.Position);
    }

    [Theory]
    [InlineData(23, 24)]
    [InlineData(28, 24)]
    [InlineData(24, 16385)]
    public async Task RejectsInvalidLengths(ushort headerLength, ushort packetLength)
    {
        byte[] packet = Packets.Create();
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(12), headerLength);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(14), packetLength);
        using var stream = new MemoryStream(packet);
        await Assert.ThrowsAsync<Urg3dProtocolException>(async () => await VsspPacketReader.ReadAsync(stream, default));
    }

    [Fact]
    public async Task RejectsInvalidMarker()
    {
        byte[] packet = Packets.Create();
        packet[0] = 0;
        using var stream = new MemoryStream(packet);
        await Assert.ThrowsAsync<Urg3dProtocolException>(async () => await VsspPacketReader.ReadAsync(stream, default));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(30)]
    public async Task RejectsTruncatedPacket(int length)
    {
        using var stream = new MemoryStream(Packets.Create()[..length]);
        await Assert.ThrowsAsync<EndOfStreamException>(async () => await VsspPacketReader.ReadAsync(stream, default));
    }

    [Fact]
    public void RequiresCompleteSensorInformation()
        => Assert.Throws<Urg3dProtocolException>(() => SensorInfo.Parse(Encoding.ASCII.GetBytes("vend:Hokuyo\n")));

    private sealed class FragmentedStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => base.ReadAsync(buffer[..Math.Min(1, buffer.Length)], cancellationToken);
    }
}
