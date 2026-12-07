namespace Urg3d.Models;

/// <summary>Range data requested from a YVT sensor.</summary>
public enum MeasurementMode
{
    /// <summary>Distance only (ro).</summary>
    Distance,
    /// <summary>Distance and intensity (ri).</summary>
    DistanceAndIntensity
}

/// <summary>Current horizontal and vertical interlace counts.</summary>
/// <param name="Horizontal">Motor interlace, 1 through 20.</param>
/// <param name="Vertical">REM interlace, 1 through 10.</param>
public sealed record InterlaceSettings(int Horizontal, int Vertical);

/// <summary>A decoded reading with unmodified sensor status.</summary>
/// <param name="Status">Three-character VSSP status.</param>
public abstract record SensorReading(string Status);

/// <summary>A recoverable sensor notification received during acquisition.</summary>
/// <param name="Status">The sensor's 0xx notification code.</param>
/// <param name="PacketType">ERR or _er.</param>
/// <param name="Message">Unmodified notification text.</param>
public sealed record SensorNotification(string Status, string PacketType, string Message) : SensorReading(Status);

/// <summary>One echo, with range in metres and angles in radians.</summary>
/// <param name="SpotIndex">Absolute spot index in the line.</param>
/// <param name="EchoIndex">Zero-based echo index within the spot.</param>
/// <param name="RangeM">Range in metres.</param>
/// <param name="Intensity">Raw intensity; null for distance-only acquisition.</param>
/// <param name="HorizontalRad">Horizontal angle in radians.</param>
/// <param name="VerticalRad">Vertical angle in radians.</param>
/// <param name="X">X coordinate in metres, following upstream axes.</param>
/// <param name="Y">Y coordinate in metres, following upstream axes.</param>
/// <param name="Z">Z coordinate in metres, following upstream axes.</param>
public sealed record MeasurementPoint(int SpotIndex, int EchoIndex, double RangeM, ushort? Intensity,
    double HorizontalRad, double VerticalRad, double X, double Y, double Z);

/// <summary>A complete measurement line; points include every returned echo.</summary>
/// <param name="Status">Unmodified VSSP status.</param>
/// <param name="HeadTimestampMs">Line start sensor timestamp, subject to wrap and PPS resets.</param>
/// <param name="TailTimestampMs">Line end sensor timestamp.</param>
/// <param name="FrameNumber">Sensor frame counter.</param>
/// <param name="HorizontalField">Motor field index.</param>
/// <param name="VerticalField">REM field index.</param>
/// <param name="VerticalInterlace">REM interlace count in this measurement.</param>
/// <param name="LineNumber">Line number within the field.</param>
/// <param name="SpotCount">Number of spots including those with no echo.</param>
/// <param name="Points">Owned, read-only echo collection.</param>
public sealed record MeasurementLine(string Status, uint HeadTimestampMs, uint TailTimestampMs,
    byte FrameNumber, byte HorizontalField, byte VerticalField, byte VerticalInterlace,
    ushort LineNumber, int SpotCount, IReadOnlyList<MeasurementPoint> Points) : SensorReading(Status);

/// <summary>An auxiliary sample retaining every transmitted channel.</summary>
/// <param name="TimestampMs">Sensor timestamp, subject to wrap and PPS resets.</param>
/// <param name="Channels">Raw signed values keyed by VSSP bit number (31=gyro X, 28=accel X).</param>
public sealed record AuxiliarySample(uint TimestampMs, IReadOnlyDictionary<int, int> Channels)
{
    /// <summary>Gets angular velocity in degrees per second for axis 0=X, 1=Y or 2=Z.</summary>
    public double? GetGyroDegreesPerSecond(int axis) => Value(31, axis, 500.0 / 32767);
    /// <summary>Gets acceleration in g for axis 0=X, 1=Y or 2=Z.</summary>
    public double? GetAccelerationG(int axis) => Value(28, axis, 4.0 / 32767);
    /// <summary>Gets MPU-6500 temperature in Celsius when channel 22 is present.</summary>
    public double? TemperatureCelsius => Channels.TryGetValue(22, out var v) ? v * 0.0029951776 + 21 : null;
    private double? Value(int firstBit, int axis, double scale)
    {
        if (axis is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(axis));
        return Channels.TryGetValue(firstBit - axis, out var v) ? v * scale : null;
    }
}

/// <summary>A batch of auxiliary readings.</summary>
/// <param name="Status">Unmodified sensor status.</param>
/// <param name="ChannelMask">Raw channel presence bitmask.</param>
/// <param name="Samples">Owned, read-only sample collection.</param>
public sealed record AuxiliaryBatch(string Status, uint ChannelMask, IReadOnlyList<AuxiliarySample> Samples)
    : SensorReading(Status);

/// <summary>A command response with owned payload memory.</summary>
/// <param name="Type">VSSP packet type.</param>
/// <param name="Status">Unmodified status code.</param>
/// <param name="Payload">Response bytes, including the command echo where present.</param>
public sealed record CommandResponse(string Type, string Status, ReadOnlyMemory<byte> Payload);
