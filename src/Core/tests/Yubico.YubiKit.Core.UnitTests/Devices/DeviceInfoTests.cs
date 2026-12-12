using System.Text;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Devices.Naming;

namespace Yubico.YubiKit.Core.UnitTests.Devices;

public class DeviceInfoTests
{
    [Fact]
    public void Equals_SameQualifierVersionButDifferentReportedFirmware_AreNotEqual()
    {
        var modernFields = DeviceInfoFixtures.EncodedFields([5, 7, 0], [5, 8, 0], 0,
            form: FormFactor.UsbABiometricKeychain, usb: 0x202, nfc: false);
        var correctedFields = DeviceInfoFixtures.EncodedFields([4, 2, 4], [5, 8, 0], 0,
            form: FormFactor.UsbABiometricKeychain, usb: 0x202, nfc: false);
        var modern = DeviceInfo.Decode(modernFields, null);
        var corrected = DeviceInfo.Decode(correctedFields, null);

        Assert.Equal(modern.FirmwareVersion, corrected.FirmwareVersion);
        Assert.Equal(modern.VersionQualifier, corrected.VersionQualifier);
        Assert.Equal(modern.UsbSupported, corrected.UsbSupported);
        Assert.NotEqual(modern, corrected);
        Assert.Equal("YubiKey Bio - FIDO Edition", DeviceNameFormatter.Format(modern));
        Assert.Equal("YubiKey Bio - Multi-protocol Edition", DeviceNameFormatter.Format(corrected));
        Assert.Equal(2, new HashSet<DeviceInfo> { modern, corrected }.Count);
    }

    [Fact]
    public void Equals_NfcSupport_ComparesWhetherNfcIsSupportedNotHowItWasDecoded()
    {
        var absentFields = DeviceInfoFixtures.EncodedFields([5, 7, 0], nfc: false);
        var zeroFields = DeviceInfoFixtures.EncodedFields([5, 7, 0]);
        var absent = DeviceInfo.Decode(absentFields, null);
        var presentZero = DeviceInfo.Decode(zeroFields, null);

        Assert.NotEqual(absent, presentZero);
        Assert.Equal("YubiKey 5C", DeviceNameFormatter.Format(absent));
        Assert.Equal("YubiKey 5C NFC", DeviceNameFormatter.Format(presentZero));

        var manualNonzero = absent with { NfcSupported = DeviceCapabilities.Otp };
        var parsedNonzero = presentZero with { NfcSupported = DeviceCapabilities.Otp };
        Assert.Equal(parsedNonzero, manualNonzero);
        Assert.Equal(parsedNonzero.GetHashCode(), manualNonzero.GetHashCode());
        Assert.Equal(DeviceNameFormatter.Format(parsedNonzero), DeviceNameFormatter.Format(manualNonzero));
    }

    [Fact]
    public void Equals_ParsedAndInitializedValuesWithSameFields_AreEqual()
    {
        var fields = DeviceInfoFixtures.EncodedFields([5, 7, 0], nfc: false);
        var parsed = DeviceInfo.Decode(fields, null);
        var manual = DeviceInfoFixtures.Create("5.7.0", FormFactor.UsbCKeychain) with { RawFormFactor = 3 };

        Assert.Equal(parsed, manual);
        Assert.Equal(parsed.GetHashCode(), manual.GetHashCode());
        Assert.Equal(DeviceNameFormatter.Format(parsed), DeviceNameFormatter.Format(manual));
    }

    [Theory]
    [InlineData("Key")]
    [InlineData("Ключ 😀")]
    [InlineData("  [Custom] e\u0301  ")]
    [InlineData("Key\0Name")]
    public void Decode_NameTag_PreservesUtf8Text(string name)
    {
        var data = RequiredFields((0x1B, Encoding.UTF8.GetBytes(name)));

        var info = DeviceInfo.Decode(data, null);

        Assert.Equal(name, info.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("C328")]
    [InlineData("C0AF")]
    [InlineData("EDA080")]
    [InlineData("F09F98")]
    [InlineData("80")]
    public void Decode_EmptyOrInvalidName_ReturnsNullWithoutLosingMetadata(string hex)
    {
        var data = RequiredFields((0x1B, Convert.FromHexString(hex)));

        var info = DeviceInfo.Decode(data, null);

        Assert.Null(info.Name);
        Assert.Equal(0x01020304, info.SerialNumber);
        Assert.Equal(new FirmwareVersion(5, 7, 2), info.FirmwareVersion);
    }

    [Fact]
    public void Decode_AbsentName_ReturnsNull()
    {
        var data = RequiredFields();

        Assert.Null(DeviceInfo.Decode(data, null).Name);
    }

    [Fact]
    public void Equals_Name_ComparesOrdinalTextAndHashesEqualReparses()
    {
        var firstData = RequiredFields((0x1B, "Key"u8.ToArray()));
        var secondData = RequiredFields((0x1B, "Key"u8.ToArray()));
        var first = DeviceInfo.Decode(firstData, null);
        var second = DeviceInfo.Decode(secondData, null);

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, first with { Name = "key" });
        Assert.NotEqual(first, first with { Name = null });
        Assert.NotEqual(first with { Name = "é" }, first with { Name = "e\u0301" });
    }

    [Fact]
    public void Decode_RequiredFields_ParsesDeviceMetadata()
    {
        var data = RequiredFields();
        var info = DeviceInfo.Decode(data, defaultVersion: null);

        Assert.False(info.IsLocked);
        Assert.False(info.IsFips);
        Assert.False(info.IsSky);
        Assert.Equal(FormFactor.UsbAKeychain, info.FormFactor);
        Assert.Equal(0x01020304, info.SerialNumber);
        Assert.Equal(DeviceCapabilities.Otp | DeviceCapabilities.Piv, info.UsbEnabled);
        Assert.Equal(DeviceCapabilities.All, info.UsbSupported);
        Assert.Equal(DeviceCapabilities.Piv, info.NfcEnabled);
        Assert.Equal(DeviceCapabilities.Piv | DeviceCapabilities.Oath, info.NfcSupported);
        Assert.Equal(DeviceCapabilities.None, info.ResetBlocked);
        Assert.Equal(DeviceCapabilities.Fido2, info.FipsCapabilities);
        Assert.Equal(DeviceCapabilities.Piv, info.FipsApproved);
        Assert.Equal(30, info.AutoEjectTimeout);
        Assert.Equal((byte)0x0F, info.ChallengeResponseTimeout);
        Assert.Equal(DeviceFlags.RemoteWakeup, info.DeviceFlags);
        Assert.Equal(new FirmwareVersion(5, 7, 2), info.FirmwareVersion);
        Assert.Equal(VersionQualifierType.Final, info.VersionQualifier.Type);
        Assert.Equal("5.7.2", info.VersionName);
    }

    [Fact]
    public void Decode_AlphaVersionQualifier_UsesQualifiedVersionName()
    {
        var data = RequiredFields([
            (0x19,
            [
                0x01, 0x03, 0x06, 0x02, 0x01,
                0x02, 0x01, 0x00,
                0x03, 0x04, 0x00, 0x00, 0x00, 0x2A
            ])
        ]);

        var info = DeviceInfo.Decode(data, new FirmwareVersion(5, 7, 2));

        Assert.Equal(new FirmwareVersion(6, 2, 1), info.FirmwareVersion);
        Assert.Equal(new FirmwareVersion(6, 2, 1), info.VersionQualifier.FirmwareVersion);
        Assert.Equal(VersionQualifierType.Alpha, info.VersionQualifier.Type);
        Assert.Equal(42, info.VersionQualifier.Iteration);
        Assert.Equal("6.2.1.alpha.42", info.VersionName);
    }

    [Fact]
    public void Decode_InvalidVersionQualifierLength_ThrowsBadResponseException()
    {
        var data = RequiredFields([(0x19, [0x01, 0x03, 0x05])]);

        var ex = Assert.Throws<BadResponseException>(() =>
            DeviceInfo.Decode(data, new FirmwareVersion(5, 7, 2)));

        Assert.Contains("tag 0x19", ex.Message);
        Assert.Contains("length 3", ex.Message);
    }

    [Fact]
    public void Decode_VersionQualifierMissingType_ThrowsBadResponseException()
    {
        var data = RequiredFields([
            (0x19,
            [
                0x01, 0x03, 0x05, 0x07, 0x02,
                0x03, 0x04, 0x00, 0x00, 0x00, 0x01,
                0x04, 0x01, 0x00
            ])
        ]);

        var ex = Assert.Throws<BadResponseException>(() =>
            DeviceInfo.Decode(data, new FirmwareVersion(5, 7, 2)));

        Assert.Contains("tag 0x02", ex.Message);
    }

    [Fact]
    public void Decode_InvalidPartNumberUtf8_ReturnsNullPartNumber()
    {
        var data = RequiredFields([(0x13, [0xC3, 0x28])]);

        var info = DeviceInfo.Decode(data, defaultVersion: null);

        Assert.Null(info.PartNumber);
    }

    [Fact]
    public void Decode_VersionQualifierWithRepeatedChildTags_UsesLastOccurrence()
    {
        var data = RequiredFields([
            (0x19,
            [
                0x01, 0x03, 0x05, 0x07, 0x02, 0x02, 0x01, 0x02, 0x03, 0x01, 0x07,
                0x01, 0x03, 0x06, 0x00, 0x00, 0x02, 0x01, 0x01, 0x03, 0x01, 0x2A
            ])
        ]);

        var info = DeviceInfo.Decode(data, defaultVersion: null);

        Assert.Equal(new FirmwareVersion(6, 0, 0), info.VersionQualifier.FirmwareVersion);
        Assert.Equal(VersionQualifierType.Beta, info.VersionQualifier.Type);
        Assert.Equal(42, info.VersionQualifier.Iteration);
        Assert.Equal(new FirmwareVersion(6, 0, 0), info.FirmwareVersion);
    }

    [Fact]
    public void Decode_SourceOverwrittenAfterDecode_KeepsChallengeResponseTimeout()
    {
        byte[] data = [0x05, 0x03, 0x05, 0x07, 0x02, 0x07, 0x01, 0x0F];
        var info = DeviceInfo.Decode(data, defaultVersion: null);

        data.AsSpan().Clear();

        Assert.Equal((byte)0x0F, info.ChallengeResponseTimeout);
        Assert.Equal(new FirmwareVersion(5, 7, 2), info.FirmwareVersion);
    }

    [Fact]
    public void Equals_SnapshotsDecodedFromSeparateBuffers_CompareByContent()
    {
        var firstData = RequiredFields();
        var secondData = RequiredFields();
        var first = DeviceInfo.Decode(firstData, defaultVersion: null);
        var second = DeviceInfo.Decode(secondData, defaultVersion: null);

        Assert.Equal(first, second);
        Assert.True(first == second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());

        var differentTimeout = first with { ChallengeResponseTimeout = 0x10 };
        Assert.NotEqual(first, differentTimeout);
    }

    [Fact]
    public void Decode_TimeoutDistinguishesAbsenceFromReportedByteExtremes()
    {
        var firmware = new FirmwareVersion(5, 7, 2);

        var absent = DeviceInfo.Decode([], firmware);
        var reportedZero = DeviceInfo.Decode(DeviceInfoFixtures.Encode((0x07, [0x00])), firmware);
        var reportedMaximum = DeviceInfo.Decode(DeviceInfoFixtures.Encode((0x07, [0xFF])), firmware);

        Assert.Null(absent.ChallengeResponseTimeout);
        Assert.Equal((byte)0, reportedZero.ChallengeResponseTimeout);
        Assert.Equal(byte.MaxValue, reportedMaximum.ChallengeResponseTimeout);
        Assert.NotEqual(absent, reportedZero);
        Assert.Equal(reportedMaximum, absent with { ChallengeResponseTimeout = byte.MaxValue });
    }

    [Fact]
    public void Decode_OrdinaryMasks_PreserveTheFullUnsignedValue()
    {
        var data = DeviceInfoFixtures.Encode(
            (0x01, [0x00, 0x00, 0x10]),
            (0x03, [0x01, 0x00, 0x01]),
            (0x0D, [0x80, 0x00, 0x00, 0x20]),
            (0x0E, [0xFF, 0xFF, 0xFF, 0xFF]),
            (0x18, [0x00, 0x00, 0x00, 0x80, 0x00]));

        var info = DeviceInfo.Decode(data, new FirmwareVersion(5, 7, 2));

        Assert.Equal(DeviceCapabilities.Piv, info.UsbSupported);
        Assert.Equal(0x10001u, (uint)info.UsbEnabled);
        Assert.True(info.UsbEnabled.HasFlag(DeviceCapabilities.Otp));
        Assert.False(info.UsbEnabled.HasFlag(DeviceCapabilities.HsmAuth));
        Assert.Equal(0x80000020u, (uint)info.NfcSupported);
        Assert.True(info.NfcSupported.HasFlag(DeviceCapabilities.Oath));
        Assert.Equal("2147483680", info.NfcSupported.ToString());
        Assert.Equal(uint.MaxValue, (uint)info.NfcEnabled);
        Assert.Equal(0x8000u, (uint)info.ResetBlocked);
    }

    [Fact]
    public void Decode_OrdinaryMaskExceedsSdkRange_ReportsItsTag()
    {
        var data = DeviceInfoFixtures.Encode((0x18, [0x01, 0x00, 0x00, 0x00, 0x01]));

        var error = Assert.Throws<BadResponseException>(() => DeviceInfo.Decode(data, new FirmwareVersion(5, 7, 2)));

        Assert.Contains("tag 0x18", error.Message);
        Assert.Contains("32-bit", error.Message);
    }

    [Fact]
    public void Decode_RepeatedUnknownTagsDoNotChangeKnownMetadata()
    {
        var firmware = new FirmwareVersion(5, 7, 2);
        var expected = DeviceInfo.Decode(DeviceInfoFixtures.Encode((0x07, [0x0F])), firmware);

        var result = DeviceInfo.Decode(
            DeviceInfoFixtures.Encode((0x7E, [0xAA]), (0x07, [0x0F]), (0x7E, [0xBB])), firmware);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(0x0F, 0x0F, false)]
    [InlineData(0x0F, 0x10, false)]
    [InlineData(0x0F, 0x10, true)]
    public void Decode_RepeatedKnownTagIsRejectedRegardlessOfValues(int first, int second, bool malformedFirst)
    {
        byte[] firstValue = malformedFirst ? [0, (byte)first] : [(byte)first];
        var firmware = new FirmwareVersion(5, 7, 2);

        var error = Assert.Throws<BadResponseException>(() =>
            DeviceInfo.Decode(DeviceInfoFixtures.Encode((0x07, firstValue), (0x07, [(byte)second])), firmware));
        Assert.Contains("tag 0x07 more than once", error.Message);
        if (malformedFirst)
            Assert.Throws<BadResponseException>(() =>
                DeviceInfo.Decode(DeviceInfoFixtures.Encode((0x07, [(byte)second]), (0x07, firstValue)), firmware));
    }

    [Theory]
    [InlineData(0x01)]
    [InlineData(0x02)]
    [InlineData(0x03)]
    [InlineData(0x04)]
    [InlineData(0x05)]
    [InlineData(0x06)]
    [InlineData(0x07)]
    [InlineData(0x08)]
    [InlineData(0x0A)]
    [InlineData(0x0D)]
    [InlineData(0x0E)]
    [InlineData(0x13)]
    [InlineData(0x14)]
    [InlineData(0x15)]
    [InlineData(0x16)]
    [InlineData(0x17)]
    [InlineData(0x18)]
    [InlineData(0x19)]
    [InlineData(0x1B)]
    [InlineData(0x20)]
    [InlineData(0x21)]
    public void Decode_EveryKnownTagRepeated_IsRejected(int tag)
    {
        var data = DeviceInfoFixtures.Encode((tag, [0x01]), (tag, [0x01]));

        var error = Assert.Throws<BadResponseException>(() => DeviceInfo.Decode(data, new FirmwareVersion(5, 7, 2)));
        Assert.Contains($"tag 0x{tag:X2} more than once", error.Message);
    }

    [Fact]
    public void Decode_DecodesFipsBitsSeparatelyFromApplicationBits()
    {
        var data = DeviceInfoFixtures.Encode((0x14, [0x20, 0x1F]), (0x15, [0x80]));
        var info = DeviceInfo.Decode(data, new FirmwareVersion(5, 7, 0));

        Assert.Equal(DeviceCapabilities.Fido2 | DeviceCapabilities.Piv | DeviceCapabilities.OpenPgp |
            DeviceCapabilities.Oath | DeviceCapabilities.HsmAuth, info.FipsCapabilities);
        Assert.Equal(DeviceCapabilities.None, info.FipsApproved);
        Assert.False(info.IsFips);
    }

    [Theory]
    [InlineData(0x14)]
    [InlineData(0x15)]
    public void Decode_RejectsOversizedFipsField(int tag)
    {
        var data = DeviceInfoFixtures.Encode((tag, [0, 0, 1]));
        _ = Assert.Throws<BadResponseException>(() => DeviceInfo.Decode(data, new FirmwareVersion(5, 7, 0)));
    }

    private static byte[] RequiredFields(params ReadOnlySpan<(int Tag, byte[] Value)> additionalFields) =>
        DeviceInfoFixtures.Encode(
        [
            (0x0A, [0x00]),
            (0x04, [(byte)FormFactor.UsbAKeychain]),
            (0x18, [0x00]),
            (0x03, [0x00, 0x11]),
            (0x01, [0x03, 0x3B]),
            (0x0E, [0x10]),
            (0x0D, [0x30]),
            (0x14, [0x01]),
            (0x15, [0x00, 0x02]),
            (0x06, [0x00, 0x1E]),
            (0x07, [0x0F]),
            (0x08, [(byte)DeviceFlags.RemoteWakeup]),
            (0x05, [0x05, 0x07, 0x02]),
            (0x02, [0x01, 0x02, 0x03, 0x04]),
            .. additionalFields
        ]);
}