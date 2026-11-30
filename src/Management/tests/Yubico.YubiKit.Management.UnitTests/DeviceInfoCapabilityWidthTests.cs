using System.Security.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Management.UnitTests;

public class DeviceInfoCapabilityWidthTests
{
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(8)]
    public void GetBytes_ZeroExtendedReportedMasks_RoundTripAsTwoByteValues(int length)
    {
        var value = new byte[length];
        value[^2] = 0x80;
        value[^1] = 0x10;
        using var usb = new Tlv(0x03, value);
        using var nfc = new Tlv(0x0E, value);
        var info = DeviceInfo.CreateFromTlvs([usb, nfc], new FirmwareVersion(5, 7, 0));
        var config = new DeviceConfig { UsbEnabled = info.UsbEnabled, NfcEnabled = info.NfcEnabled };

        var encoded = config.GetBytes();
        try
        {
            byte[] expected = [8, 0x03, 2, 0x80, 0x10, 0x0E, 2, 0x80, 0x10];
            Assert.Equal(expected, encoded.Span);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encoded.Span);
        }
    }

    [Theory]
    [InlineData(0x03, "010010", 0x010010)]
    [InlineData(0x0E, "010010", 0x010010)]
    [InlineData(0x03, "80000010", unchecked((int)0x80000010))]
    [InlineData(0x0E, "80000010", unchecked((int)0x80000010))]
    public void GetBytes_ReportedBitsAboveRequestWidth_AreNotSilentlyTruncated(int tag, string hex, int expected)
    {
        using var field = new Tlv(tag, Convert.FromHexString(hex));
        var info = DeviceInfo.CreateFromTlvs([field], new FirmwareVersion(5, 7, 0));
        var reported = tag == 0x03 ? info.UsbEnabled : info.NfcEnabled;
        Assert.Equal((DeviceCapabilities)expected, reported);
        var config = tag == 0x03
            ? new DeviceConfig { UsbEnabled = reported }
            : new DeviceConfig { NfcEnabled = reported };

        Assert.Throws<ArgumentOutOfRangeException>(() => config.GetBytes());
    }
}