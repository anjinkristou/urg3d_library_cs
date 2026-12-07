namespace Urg3d.Protocol;

internal sealed record VsspPacket(
    string Type, string Status, uint ReceivedTimeMs, byte[] Payload);
