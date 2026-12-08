using System.Buffers.Binary;
using Urg3d.Protocol;

namespace Urg3d.Tests;

public sealed class MeasurementTests
{
    internal static Calibration FlatCalibration() => new(new double[74], new[] { new double[74] });

    internal static VsspPacket RangePacket(bool intensity = true)
    {
        // 74 spots, two echoes at spot 0, all other spots empty.
        const int indexLength = 156;
        byte[] b = new byte[24 + indexLength + (intensity ? 8 : 4)];
        Put16(b, 0, 24); b[21] = 1;
        Put16(b, 24, indexLength); Put16(b, 26, 74);
        for (int i = 1; i <= 74; i++) Put16(b, 28 + i * 2, 2);
        Put16(b, 180, 1000);
        Put16(b, intensity ? 184 : 182, 2000);
        if (intensity) { Put16(b, 182, 123); Put16(b, 186, 456); }
        return new(intensity ? "_ri" : "_ro", "000", 0, b);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConvertsMetresAndRetainsMultipleEchoes(bool intensity)
    {
        var line = MeasurementDecoder.DecodeLine(RangePacket(intensity), FlatCalibration());
        Assert.Equal(74, line.SpotCount);
        Assert.Equal(2, line.Points.Count);
        Assert.Equal(1, line.Points[0].X);
        Assert.Equal(2, line.Points[1].X);
        Assert.Equal(0, line.Points[0].Y);
        Assert.Equal(0, line.Points[0].Z);
        Assert.Equal(1, line.Points[1].EchoIndex);
        Assert.Equal(intensity ? (ushort?)123 : null, line.Points[0].Intensity);
    }

    [Fact]
    public void AppliesVerticalAndHorizontalAngles()
    {
        var packet = RangePacket();
        Put16(packet.Payload, 10, 16384);
        Put16(packet.Payload, 12, 16384);
        var table = FlatCalibration();
        table.VerticalAngles[0][0] = Math.PI / 6;
        var point = MeasurementDecoder.DecodeLine(packet, table).Points[0];
        Assert.Equal(0.5, point.Z, 10);
        Assert.Equal(Math.Cos(Math.PI / 6) * Math.Sin(16384.0 / 65535 * 2 * Math.PI), point.Y, 10);
    }

    [Theory]
    [InlineData(0, 19)]
    [InlineData(24, 2)]
    [InlineData(28, 1)]
    [InlineData(30, 5)]
    public void RejectsMalformedRanges(int offset, ushort value)
    {
        var packet = RangePacket(); Put16(packet.Payload, offset, value);
        Assert.Throws<Urg3dProtocolException>(() => MeasurementDecoder.DecodeLine(packet, FlatCalibration()));
    }

    [Fact]
    public void AuxiliaryChannelsUseBitOrderAndTimestampWrap()
    {
        byte[] b = new byte[28]; Put16(b, 0, 12);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(2), uint.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(6), (1u << 31) | (1u << 28));
        b[10] = 2; b[11] = 2;
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(12), 32767);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(16), -32767);
        var result = MeasurementDecoder.DecodeAuxiliary(new("_ax", "000", 0, b));
        Assert.Equal(500, result.Samples[0].GetGyroDegreesPerSecond(0));
        Assert.Equal(-4, result.Samples[0].GetAccelerationG(0));
        Assert.Null(result.Samples[0].TemperatureCelsius);
        Assert.Equal(1u, result.Samples[1].TimestampMs);
    }

    [Fact]
    public void RejectsTruncatedAuxiliaryData()
    {
        byte[] b = new byte[12]; Put16(b, 0, 12); b[9] = 128; b[10] = 1;
        Assert.Throws<Urg3dProtocolException>(() => MeasurementDecoder.DecodeAuxiliary(new("_ax", "000", 0, b)));
    }

    internal static void Put16(byte[] b, int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(offset), value);
    internal static void Put16(ReadOnlyMemory<byte> b, int offset, ushort value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(System.Runtime.InteropServices.MemoryMarshal.AsMemory(b).Span[offset..], value);
}
