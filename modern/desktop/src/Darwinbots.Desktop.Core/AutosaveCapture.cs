namespace Darwinbots.Desktop.Core;

/// <summary>Bytes captured by the active engine, or accepted by its native restore path.</summary>
public sealed class AutosaveCapture
{
    internal AutosaveCapture(byte[] bytes, bool isNative)
    {
        Bytes = bytes;
        IsNative = isNative;
    }

    public ReadOnlyMemory<byte> Bytes { get; }
    public bool IsNative { get; }
}
