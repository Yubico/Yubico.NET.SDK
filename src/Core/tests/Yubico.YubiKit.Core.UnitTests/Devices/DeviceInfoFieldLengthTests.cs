using System.Text;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Core.UnitTests.Devices;

public class DeviceInfoFieldLengthTests
{
    [Theory]
    [InlineData(128)]
    [InlineData(300)]
    public void Decode_NameWithBerLongLength_PreservesEntireText(int length)
    {
        var name = new string('K', length);
        var data = Fixture((0x1B, Encoding.UTF8.GetBytes(name)));

        var info = DeviceInfo.Decode(data, null);

        Assert.Equal(name, info.Name);
    }

    [Fact]
    public void Decode_NameWithoutFirmware_StillRejectsMissingRequiredVersion()
    {
        var data = DeviceInfoFixtures.Encode((0x1B, "Key"u8.ToArray()));

        var ex = Assert.Throws<BadResponseException>(() => DeviceInfo.Decode(data, null));

        Assert.Contains("tag 0x05", ex.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("4B6579")]
    [InlineData("C328")]
    public void Decode_DuplicateName_RejectsEvenEmptyOrInvalidText(string hex)
    {
        var data = DeviceInfoFixtures.Encode((0x1B, "Key"u8.ToArray()), (0x1B, Convert.FromHexString(hex)));

        var ex = Assert.Throws<BadResponseException>(() => DeviceInfo.Decode(data, new FirmwareVersion(5, 7, 0)));

        Assert.Contains("0x1B", ex.Message);
        Assert.IsType<FormatException>(ex.InnerException);
    }

    [Fact]
    public void Decode_RepeatedUnknownFieldsDoNotHideDuplicateName()
    {
        var data = DeviceInfoFixtures.Encode(
            (0x7E, [1]), (0x1B, "Key"u8.ToArray()), (0x7E, [1]), (0x1B, "Other"u8.ToArray()));

        var exception = Assert.Throws<BadResponseException>(() =>
            DeviceInfo.Decode(data, new FirmwareVersion(6, 0, 0)));

        Assert.Contains("0x1B", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(0x01, FormFactor.UsbAKeychain, false, false)]
    [InlineData(0x81, FormFactor.UsbAKeychain, true, false)]
    [InlineData(0x41, FormFactor.UsbAKeychain, false, true)]
    [InlineData(0xEF, (FormFactor)15, true, true)]
    public void Decode_SeparatesBaseFormFactorAndProductFlags(int raw, FormFactor expected, bool fips, bool sky)
    {
        var data = DeviceInfoFixtures.Encode((0x04, [(byte)raw]));
        var info = DeviceInfo.Decode(data, new FirmwareVersion(5, 7, 0));

        Assert.Equal(expected, info.FormFactor);
        Assert.Equal((byte)raw, info.RawFormFactor);
        Assert.Equal(fips, info.IsFips);
        Assert.Equal(sky, info.IsSky);

        var differentFlags = info with { RawFormFactor = (byte)(raw ^ 0x10) };
        Assert.NotEqual(info, differentFlags);
    }

    public static TheoryData<int, int> InvalidFixedFieldLengths
    {
        get
        {
            var cases = new TheoryData<int, int>();
            (int Tag, int Length)[] fields =
            [
                (0x02, 4), (0x04, 1), (0x05, 3), (0x06, 2), (0x07, 1),
                (0x08, 1), (0x0A, 1), (0x16, 1), (0x17, 1), (0x20, 3), (0x21, 3)
            ];
            foreach (var (tag, length) in fields)
            {
                for (var actualLength = 0; actualLength < length; ++actualLength)
                    cases.Add(tag, actualLength);
                cases.Add(tag, length + 1);
            }
            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(InvalidFixedFieldLengths))]
    public void Decode_MalformedFixedField_ReportsTagAndLength(int tag, int length)
    {
        var data = Fixture((tag, new byte[length]));

        var ex = Assert.Throws<BadResponseException>(() => DeviceInfo.Decode(data, null));

        Assert.Contains($"tag 0x{tag:X2}", ex.Message);
        Assert.Contains($"length {length}", ex.Message);
    }

    [Theory]
    [InlineData(0x01)]
    [InlineData(0x03)]
    [InlineData(0x0D)]
    [InlineData(0x0E)]
    [InlineData(0x14)]
    [InlineData(0x15)]
    [InlineData(0x18)]
    public void Decode_EmptyCapabilityField_IsNotTreatedAsAbsent(int tag)
    {
        var data = Fixture((tag, []));

        var ex = Assert.Throws<BadResponseException>(() => DeviceInfo.Decode(data, null));

        Assert.Contains($"tag 0x{tag:X2}", ex.Message);
        Assert.Contains("length 0", ex.Message);
    }

    [Theory]
    [InlineData(0x01, 0)]
    [InlineData(0x01, 1)]
    [InlineData(0x01, 2)]
    [InlineData(0x01, 4)]
    [InlineData(0x02, 0)]
    [InlineData(0x02, 2)]
    [InlineData(0x03, 0)]
    public void Decode_MalformedQualifierChild_ReportsChildTagAndLength(int tag, int length)
    {
        var qualifier = EncodeQualifier(tag, new byte[length]);
        var data = Fixture((0x19, qualifier));

        var ex = Assert.Throws<BadResponseException>(() => DeviceInfo.Decode(data, null));

        Assert.Contains($"tag 0x{tag:X2}", ex.Message);
        Assert.Contains($"length {length}", ex.Message);
    }

    [Theory]
    [InlineData(0x01)]
    [InlineData(0x02)]
    [InlineData(0x03)]
    public void Decode_MissingQualifierChild_ReportsMissingTag(int tag)
    {
        var qualifier = EncodeQualifier(tag, [], omit: true);
        var data = Fixture((0x19, qualifier));

        var ex = Assert.Throws<BadResponseException>(() => DeviceInfo.Decode(data, null));

        Assert.Contains($"tag 0x{tag:X2}", ex.Message);
        Assert.Contains("Missing", ex.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void Decode_MalformedQualifierEncoding_ReportsContainerWithoutPayload(int length)
    {
        byte[] invalid = [0x01, 0x03, 0xDE];
        var data = Fixture((0x19, invalid[..length]));

        var ex = Assert.Throws<BadResponseException>(() => DeviceInfo.Decode(data, null));

        Assert.Contains("tag 0x19", ex.Message);
        Assert.Contains($"length {length}", ex.Message);
        Assert.DoesNotContain("DE", ex.Message);
    }

    [Fact]
    public void Decode_MalformedFirmwareWithFallback_IsStillRejected()
    {
        var data = Fixture((0x05, [5, 7]));

        var ex = Assert.Throws<BadResponseException>(() =>
            DeviceInfo.Decode(data, new FirmwareVersion(5, 7, 2)));

        Assert.Contains("tag 0x05", ex.Message);
        Assert.Contains("length 2", ex.Message);
    }

    [Fact]
    public void Decode_OptionalOmissions_UseMetadataDefaults()
    {
        byte[] data = [0x01, 0x01, 0x01, 0x05, 0x03, 5, 7, 2];

        var info = DeviceInfo.Decode(data, null);

        Assert.Equal(new FirmwareVersion(5, 7, 2), info.FirmwareVersion);
        Assert.Equal(VersionQualifierType.Final, info.VersionQualifier.Type);
        Assert.False(info.IsLocked);
        Assert.Equal(FormFactor.Unknown, info.FormFactor);
        Assert.Null(info.SerialNumber);
        Assert.Equal(DeviceCapabilities.Otp, info.UsbSupported);
        Assert.Equal(DeviceCapabilities.None, info.UsbEnabled);
        Assert.Equal(DeviceCapabilities.None, info.NfcSupported);
        Assert.Equal(DeviceCapabilities.None, info.NfcEnabled);
        Assert.Equal(DeviceCapabilities.None, info.ResetBlocked);
        Assert.Equal(DeviceCapabilities.None, info.FipsCapabilities);
        Assert.Equal(DeviceCapabilities.None, info.FipsApproved);
        Assert.False(info.IsNfcRestricted);
        Assert.False(info.HasPinComplexity);
        Assert.Null(info.PartNumber);
        Assert.Null(info.FpsVersion);
        Assert.Null(info.StmVersion);
        Assert.Equal(0, info.AutoEjectTimeout);
        Assert.Null(info.ChallengeResponseTimeout);
        Assert.Equal((DeviceFlags)0, info.DeviceFlags);
    }

    [Fact]
    public void Decode_OmittedFirmware_UsesSuppliedFallback()
    {
        byte[] data = [0x01, 0x01, 0x01];
        var fallback = new FirmwareVersion(4, 3, 7);

        var info = DeviceInfo.Decode(data, fallback);

        Assert.Equal(fallback, info.FirmwareVersion);
        Assert.Equal(fallback, info.VersionQualifier.FirmwareVersion);
    }

    [Fact]
    public void Decode_OmittedFirmwareWithoutFallback_ReportsMissingTag()
    {
        byte[] data = [0x01, 0x01, 0x01];

        var ex = Assert.Throws<BadResponseException>(() => DeviceInfo.Decode(data, null));

        Assert.Contains("Missing", ex.Message);
        Assert.Contains("tag 0x05", ex.Message);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(8)]
    public void Decode_ExtensibleQualifierAndUnknownFields_AcceptsIntegerEncoding(int iterationLength)
    {
        var iteration = new byte[iterationLength];
        iteration[^1] = 42;
        var qualifier = EncodeQualifier(0x03, iteration);
        var data = Fixture((0x19, qualifier));

        var info = DeviceInfo.Decode(data, null);

        Assert.Equal(new FirmwareVersion(6, 2, 1), info.FirmwareVersion);
        Assert.Equal(VersionQualifierType.Alpha, info.VersionQualifier.Type);
        Assert.Equal(42, info.VersionQualifier.Iteration);
        Assert.Equal([0xDE, 0xAD], new TlvReader(data).GetValue(0x70).ToArray());
    }

    [Fact]
    public void Decode_ZeroComponentVersions_StayAbsent()
    {
        var data = Fixture((0x20, [0, 0, 0]), (0x21, [0, 0, 0]));

        var info = DeviceInfo.Decode(data, null);

        Assert.Null(info.FpsVersion);
        Assert.Null(info.StmVersion);
    }

    [Fact]
    public void Decode_OptionalFields_DecodeMetadata()
    {
        var data = Fixture((0x16, [1]), (0x17, [1]), (0x13, "YK5C"u8.ToArray()), (0x20, [1, 2, 3]), (0x21, [4, 5, 6]));

        var info = DeviceInfo.Decode(data, null);

        Assert.True(info.HasPinComplexity);
        Assert.True(info.IsNfcRestricted);
        Assert.Equal("YK5C", info.PartNumber);
        Assert.Equal(new FirmwareVersion(1, 2, 3), info.FpsVersion);
        Assert.Equal(new FirmwareVersion(4, 5, 6), info.StmVersion);
    }

    [Fact]
    public void Decode_QualifierIteration_UsesFullUnsignedWidth()
    {
        var qualifier = EncodeQualifier(0x03, [0xFF, 0xFF, 0xFF, 0xFF]);
        var data = Fixture((0x19, qualifier));

        var info = DeviceInfo.Decode(data, null);

        Assert.Equal(uint.MaxValue, info.VersionQualifier.Iteration);
    }

    [Fact]
    public void Decode_UnrepresentableQualifierIteration_ReportsTagAndLength()
    {
        var qualifier = EncodeQualifier(0x03, [1, 0, 0, 0, 0]);
        var data = Fixture((0x19, qualifier));

        var ex = Assert.Throws<BadResponseException>(() => DeviceInfo.Decode(data, null));

        Assert.Contains("tag 0x03", ex.Message);
        Assert.Contains("length 5", ex.Message);
    }

    [Fact]
    public void Decode_UnknownFlagBits_AreNotRejected()
    {
        var data = Fixture((0x08, [0xFF]));

        var info = DeviceInfo.Decode(data, null);

        Assert.Equal((DeviceFlags)0xFF, info.DeviceFlags);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(8)]
    public void Decode_ExtensibleCapabilityLength_IsAccepted(int length)
    {
        var data = Fixture((0x01, new byte[length]));

        var info = DeviceInfo.Decode(data, null);

        Assert.Equal(DeviceCapabilities.None, info.UsbSupported);
    }

    // A valid device-information encoding in which each given field replaces the field with the same tag,
    // or is added at the end.
    private static byte[] Fixture(params ReadOnlySpan<(int Tag, byte[] Value)> fields)
    {
        List<(int Tag, byte[] Value)> all =
        [
            (0x0A, [0]), (0x04, [1]), (0x05, [5, 7, 2]),
            (0x06, [0, 30]), (0x07, [15]), (0x08, [0]),
            (0x01, [0x02, 0x3B]), (0x70, [0xDE, 0xAD])
        ];
        foreach (var field in fields)
        {
            all.RemoveAll(existing => existing.Tag == field.Tag);
            all.Add(field);
        }
        return DeviceInfoFixtures.Encode([.. all]);
    }

    private static byte[] EncodeQualifier(int tag, byte[] value, bool omit = false)
    {
        List<(int Tag, byte[] Value)> fields =
        [
            (0x01, [6, 2, 1]), (0x02, [0]), (0x03, [0, 0, 0, 42]),
            (0x70, [0xDE, 0xAD])
        ];
        fields.RemoveAll(field => field.Tag == tag);
        if (!omit)
            fields.Add((tag, value));
        return DeviceInfoFixtures.Encode([.. fields]);
    }
}
