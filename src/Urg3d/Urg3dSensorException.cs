namespace Urg3d;

/// <summary>Reports an ERR or _er response from the sensor.</summary>
/// <param name="packetType">The three-character response type.</param>
/// <param name="status">The status reported in the packet header.</param>
/// <param name="message">The response payload as text.</param>
public sealed class Urg3dSensorException(string packetType, string status, string message)
    : IOException($"Sensor returned {packetType} ({status}): {message}")
{
    /// <summary>Gets the error packet type.</summary>
    public string PacketType { get; } = packetType;
    /// <summary>Gets the unmodified three-character sensor status.</summary>
    public string Status { get; } = status;
}
