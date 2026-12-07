namespace Urg3d;

/// <summary>Indicates an invalid VSSP packet or an incomplete information response.</summary>
/// <param name="message">Description of the protocol failure.</param>
public sealed class Urg3dProtocolException(string message) : IOException(message);
