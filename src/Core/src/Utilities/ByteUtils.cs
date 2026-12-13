namespace Yubico.YubiKit.Core.Utilities;

public static class ByteUtils
{
    public static byte ValidateByte(int byteInt, string name)
    {
        if (byteInt is > 255 or < byte.MinValue)
            throw new ArgumentOutOfRangeException(name, "The value must be between 0 and 255.");

        return (byte)byteInt;
    }
}