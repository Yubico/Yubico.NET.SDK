using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Core.UnitTests.Devices;

public class DeviceInfoCapabilityWidthTests
{
    public static TheoryData<int, byte[], int> ApplicationMasks
    {
        get
        {
            var cases = new TheoryData<int, byte[], int>();
            (string Hex, int Expected)[] masks =
            [
                ("00", 0), ("10", 0x10), ("FF", 0xFF),
                ("0000", 0), ("0310", 0x0310), ("8010", 0x8010), ("FFFF", 0xFFFF),
                ("000010", 0x10), ("010010", 0x010010), ("123410", 0x123410),
                ("80000010", unchecked((int)0x80000010)), ("FFFFFFFF", -1),
                ("0000000000008010", 0x8010), ("0100000010", 0x10)
            ];
            int[] tags = [0x01, 0x03, 0x0D, 0x0E, 0x18];
            foreach (int tag in tags)
                foreach (var (hex, expected) in masks)
                    cases.Add(tag, Convert.FromHexString(hex), expected);
            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(ApplicationMasks))]
    public void CreateFromTlvs_ApplicationMask_UsesLow32BitsOfBigEndianValue(int tag, byte[] value, int expected)
    {
        using var field = new Tlv(tag, value);

        var info = DeviceInfo.CreateFromTlvs([field], new FirmwareVersion(5, 7, 0));

        var actual = tag switch
        {
            0x01 => info.UsbSupported,
            0x03 => info.UsbEnabled,
            0x0D => info.NfcSupported,
            0x0E => info.NfcEnabled,
            0x18 => info.ResetBlocked,
            _ => throw new ArgumentOutOfRangeException(nameof(tag))
        };
        Assert.Equal((DeviceCapabilities)expected, actual);
    }

    [Theory]
    [InlineData(0x14, "10")]
    [InlineData(0x14, "0010")]
    [InlineData(0x15, "10")]
    [InlineData(0x15, "0010")]
    public void CreateFromTlvs_FipsMask_KeepsSeparateMapping(int tag, string hex)
    {
        using var field = new Tlv(tag, Convert.FromHexString(hex));

        var info = DeviceInfo.CreateFromTlvs([field], new FirmwareVersion(5, 7, 0));

        Assert.Equal(DeviceCapabilities.HsmAuth, tag == 0x14 ? info.FipsCapabilities : info.FipsApproved);
    }
}