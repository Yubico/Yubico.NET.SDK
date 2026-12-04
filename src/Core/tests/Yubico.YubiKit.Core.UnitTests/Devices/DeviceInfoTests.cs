using System.Text;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Devices.Naming;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Core.UnitTests.Devices;

public class DeviceInfoTests
{
    [Fact]
    public void Equals_SameQualifierVersionButDifferentReportedFirmware_AreNotEqual()
    {
        using var modernFields = DeviceInfoFixtures.ParsedFields([5, 7, 0], [5, 8, 0], 0,
            form: FormFactor.UsbABiometricKeychain, usb: 0x202, nfc: false);
        using var correctedFields = DeviceInfoFixtures.ParsedFields([4, 2, 4], [5, 8, 0], 0,
            form: FormFactor.UsbABiometricKeychain, usb: 0x202, nfc: false);
        var modern = DeviceInfo.CreateFromTlvs(modernFields, null);
        var corrected = DeviceInfo.CreateFromTlvs(correctedFields, null);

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
        using var absentFields = DeviceInfoFixtures.ParsedFields([5, 7, 0], nfc: false);
        using var zeroFields = DeviceInfoFixtures.ParsedFields([5, 7, 0]);
        var absent = DeviceInfo.CreateFromTlvs(absentFields, null);
        var presentZero = DeviceInfo.CreateFromTlvs(zeroFields, null);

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
        using var fields = DeviceInfoFixtures.ParsedFields([5, 7, 0], nfc: false);
        var parsed = DeviceInfo.CreateFromTlvs(fields, null);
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
    public void CreateFromTlvs_NameTag_PreservesUtf8Text(string name)
    {
        using var tlvs = CreateRequiredDeviceInfoTlvs(new Tlv(0x1B, Encoding.UTF8.GetBytes(name)));

        var info = DeviceInfo.CreateFromTlvs(tlvs, null);

        Assert.Equal(name, info.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("C328")]
    [InlineData("C0AF")]
    [InlineData("EDA080")]
    [InlineData("F09F98")]
    [InlineData("80")]
    public void CreateFromTlvs_EmptyOrInvalidName_ReturnsNullWithoutLosingMetadata(string hex)
    {
        using var tlvs = CreateRequiredDeviceInfoTlvs(new Tlv(0x1B, Convert.FromHexString(hex)));

        var info = DeviceInfo.CreateFromTlvs(tlvs, null);

        Assert.Null(info.Name);
        Assert.Equal(0x01020304, info.SerialNumber);
        Assert.Equal(new FirmwareVersion(5, 7, 2), info.FirmwareVersion);
    }

    [Fact]
    public void CreateFromTlvs_AbsentName_ReturnsNull()
    {
        using var tlvs = CreateRequiredDeviceInfoTlvs();

        Assert.Null(DeviceInfo.CreateFromTlvs(tlvs, null).Name);
    }

    [Fact]
    public void Equals_Name_ComparesOrdinalTextAndHashesEqualReparses()
    {
        using var firstTlvs = CreateRequiredDeviceInfoTlvs(new Tlv(0x1B, "Key"u8));
        using var secondTlvs = CreateRequiredDeviceInfoTlvs(new Tlv(0x1B, "Key"u8));
        var first = DeviceInfo.CreateFromTlvs(firstTlvs, null);
        var second = DeviceInfo.CreateFromTlvs(secondTlvs, null);

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, first with { Name = "key" });
        Assert.NotEqual(first, first with { Name = null });
        Assert.NotEqual(first with { Name = "é" }, first with { Name = "e\u0301" });
    }

    [Fact]
    public void CreateFromTlvs_RequiredTlvs_ParsesDeviceMetadata()
    {
        using var tlvs = CreateRequiredDeviceInfoTlvs();
        var info = DeviceInfo.CreateFromTlvs(tlvs, defaultVersion: null);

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
    public void CreateFromTlvs_AlphaVersionQualifier_UsesQualifiedVersionName()
    {
        using var tlvs = CreateRequiredDeviceInfoTlvs([
            new Tlv(0x19,
            [
                0x01, 0x03, 0x06, 0x02, 0x01,
                0x02, 0x01, 0x00,
                0x03, 0x04, 0x00, 0x00, 0x00, 0x2A
            ])
        ]);

        var info = DeviceInfo.CreateFromTlvs(tlvs, new FirmwareVersion(5, 7, 2));

        Assert.Equal(new FirmwareVersion(6, 2, 1), info.FirmwareVersion);
        Assert.Equal(new FirmwareVersion(6, 2, 1), info.VersionQualifier.FirmwareVersion);
        Assert.Equal(VersionQualifierType.Alpha, info.VersionQualifier.Type);
        Assert.Equal(42, info.VersionQualifier.Iteration);
        Assert.Equal("6.2.1.alpha.42", info.VersionName);
    }

    [Fact]
    public void CreateFromTlvs_InvalidVersionQualifierLength_ThrowsBadResponseException()
    {
        using var tlvs = CreateRequiredDeviceInfoTlvs([new Tlv(0x19, [0x01, 0x03, 0x05])]);

        var ex = Assert.Throws<BadResponseException>(() =>
            DeviceInfo.CreateFromTlvs(tlvs, new FirmwareVersion(5, 7, 2)));

        Assert.Contains("tag 0x19", ex.Message);
        Assert.Contains("length 3", ex.Message);
    }

    [Fact]
    public void CreateFromTlvs_VersionQualifierMissingType_ThrowsBadResponseException()
    {
        using var tlvs = CreateRequiredDeviceInfoTlvs([
            new Tlv(0x19,
            [
                0x01, 0x03, 0x05, 0x07, 0x02,
                0x03, 0x04, 0x00, 0x00, 0x00, 0x01,
                0x04, 0x01, 0x00
            ])
        ]);

        var ex = Assert.Throws<BadResponseException>(() =>
            DeviceInfo.CreateFromTlvs(tlvs, new FirmwareVersion(5, 7, 2)));

        Assert.Contains("tag 0x02", ex.Message);
    }

    [Fact]
    public void CreateFromTlvs_InvalidPartNumberUtf8_ReturnsNullPartNumber()
    {
        using var tlvs = CreateRequiredDeviceInfoTlvs([new Tlv(0x13, [0xC3, 0x28])]);

        var info = DeviceInfo.CreateFromTlvs(tlvs, defaultVersion: null);

        Assert.Null(info.PartNumber);
    }

    [Fact]
    public void Equals_SnapshotsDecodedFromSeparateBuffers_CompareByContent()
    {
        using var firstTlvs = CreateRequiredDeviceInfoTlvs();
        using var secondTlvs = CreateRequiredDeviceInfoTlvs();
        var first = DeviceInfo.CreateFromTlvs(firstTlvs, defaultVersion: null);
        var second = DeviceInfo.CreateFromTlvs(secondTlvs, defaultVersion: null);

        Assert.Equal(first, second);
        Assert.True(first == second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());

        var differentTimeout = first with { ChallengeResponseTimeout = 0x10 };
        Assert.NotEqual(first, differentTimeout);
    }

    [Fact]
    public void CreateFromTlvs_TimeoutSnapshotSurvivesInputDisposal()
    {
        using var field = new Tlv(0x07, [0x0F]);
        using var independentField = new Tlv(0x07, [0x0F]);
        var firmware = new FirmwareVersion(5, 7, 2);
        var snapshot = DeviceInfo.CreateFromTlvs([field], firmware);
        var independent = DeviceInfo.CreateFromTlvs([independentField], firmware);
        var originalHash = snapshot.GetHashCode();
        var cached = new HashSet<DeviceInfo> { snapshot };

        Assert.Equal(new byte[] { 0x07, 0x01, 0x0F }, field.AsSpan().ToArray());
        field.Dispose();

        Assert.Equal((byte)15, snapshot.ChallengeResponseTimeout);
        Assert.Equal(independent, snapshot);
        Assert.Equal(originalHash, snapshot.GetHashCode());
        Assert.True(cached.TryGetValue(independent, out var retained));
        Assert.Equal(independent, retained);
    }

    [Fact]
    public void CreateFromTlvs_TimeoutDistinguishesAbsenceFromReportedByteExtremes()
    {
        var firmware = new FirmwareVersion(5, 7, 2);
        using var zero = new Tlv(0x07, [0x00]);
        using var maximum = new Tlv(0x07, [0xFF]);

        var absent = DeviceInfo.CreateFromTlvs([], firmware);
        var reportedZero = DeviceInfo.CreateFromTlvs([zero], firmware);
        var reportedMaximum = DeviceInfo.CreateFromTlvs([maximum], firmware);

        Assert.Null(absent.ChallengeResponseTimeout);
        Assert.Equal((byte)0, reportedZero.ChallengeResponseTimeout);
        Assert.Equal(byte.MaxValue, reportedMaximum.ChallengeResponseTimeout);
        Assert.NotEqual(absent, reportedZero);
        Assert.Equal(reportedMaximum, absent with { ChallengeResponseTimeout = byte.MaxValue });
    }

    [Fact]
    public void CreateFromTlvs_OrdinaryMasks_PreserveTheFullUnsignedValue()
    {
        using var usbSupported = new Tlv(0x01, [0x00, 0x00, 0x10]);
        using var usbEnabled = new Tlv(0x03, [0x01, 0x00, 0x01]);
        using var nfcSupported = new Tlv(0x0D, [0x80, 0x00, 0x00, 0x20]);
        using var nfcEnabled = new Tlv(0x0E, [0xFF, 0xFF, 0xFF, 0xFF]);
        using var resetBlocked = new Tlv(0x18, [0x00, 0x00, 0x00, 0x80, 0x00]);

        var info = DeviceInfo.CreateFromTlvs(
            [usbSupported, usbEnabled, nfcSupported, nfcEnabled, resetBlocked], new FirmwareVersion(5, 7, 2));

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
    public void CreateFromTlvs_OrdinaryMaskExceedsSdkRange_ReportsItsTag()
    {
        using var resetBlocked = new Tlv(0x18, [0x01, 0x00, 0x00, 0x00, 0x01]);

        var error = Assert.Throws<BadResponseException>(() =>
            DeviceInfo.CreateFromTlvs([resetBlocked], new FirmwareVersion(5, 7, 2)));

        Assert.Contains("tag 0x18", error.Message);
        Assert.Contains("32-bit", error.Message);
    }

    [Fact]
    public void CreateFromTlvs_RepeatedUnknownTagsDoNotChangeKnownMetadata()
    {
        using var known = new Tlv(0x07, [0x0F]);
        using var firstUnknown = new Tlv(0x7E, [0xAA]);
        using var secondUnknown = new Tlv(0x7E, [0xBB]);
        var firmware = new FirmwareVersion(5, 7, 2);
        var expected = DeviceInfo.CreateFromTlvs([known], firmware);

        var result = DeviceInfo.CreateFromTlvs([firstUnknown, known, secondUnknown], firmware);

        Assert.Equal(expected, result);
        Assert.Equal((byte)0xAA, firstUnknown.Value.Span[0]);
        Assert.Equal((byte)0xBB, secondUnknown.Value.Span[0]);
    }

    [Theory]
    [InlineData(0x0F, 0x0F, false)]
    [InlineData(0x0F, 0x10, false)]
    [InlineData(0x0F, 0x10, true)]
    public void CreateFromTlvs_RepeatedKnownTagIsRejectedRegardlessOfValues(int first, int second, bool malformedFirst)
    {
        ReadOnlySpan<byte> firstValue = malformedFirst ? [0, (byte)first] : [(byte)first];
        using var firstTimeout = new Tlv(0x07, firstValue);
        using var secondTimeout = new Tlv(0x07, [(byte)second]);
        var firmware = new FirmwareVersion(5, 7, 2);

        var error = Assert.Throws<ArgumentException>(() => DeviceInfo.CreateFromTlvs([firstTimeout, secondTimeout], firmware));
        Assert.Contains("tag 0x07", error.Message);
        Assert.Equal("tlvs", error.ParamName);
        if (malformedFirst)
            Assert.Throws<ArgumentException>(() => DeviceInfo.CreateFromTlvs([secondTimeout, firstTimeout], firmware));
    }

    [Fact]
    public void CreateFromTlvs_DecodesFipsBitsSeparatelyFromApplicationBits()
    {
        using var capable = new Tlv(0x14, [0x20, 0x1F]);
        using var approved = new Tlv(0x15, [0x80]);
        var info = DeviceInfo.CreateFromTlvs([capable, approved], new FirmwareVersion(5, 7, 0));

        Assert.Equal(DeviceCapabilities.Fido2 | DeviceCapabilities.Piv | DeviceCapabilities.OpenPgp |
            DeviceCapabilities.Oath | DeviceCapabilities.HsmAuth, info.FipsCapabilities);
        Assert.Equal(DeviceCapabilities.None, info.FipsApproved);
        Assert.False(info.IsFips);
    }

    [Theory]
    [InlineData(0x14)]
    [InlineData(0x15)]
    public void CreateFromTlvs_RejectsOversizedFipsField(int tag)
    {
        using var field = new Tlv(tag, [0, 0, 1]);
        _ = Assert.Throws<BadResponseException>(() => DeviceInfo.CreateFromTlvs([field], new FirmwareVersion(5, 7, 0)));
    }

    private static DisposableTlvList CreateRequiredDeviceInfoTlvs(params Tlv[] additionalTlvs) => new(
    [
        new(0x0A, [0x00]),
        new(0x04, [(byte)FormFactor.UsbAKeychain]),
        new(0x18, [0x00]),
        new(0x03, [0x00, 0x11]),
        new(0x01, [0x03, 0x3B]),
        new(0x0E, [0x10]),
        new(0x0D, [0x30]),
        new(0x14, [0x01]),
        new(0x15, [0x00, 0x02]),
        new(0x06, [0x00, 0x1E]),
        new(0x07, [0x0F]),
        new(0x08, [(byte)DeviceFlags.RemoteWakeup]),
        new(0x05, [0x05, 0x07, 0x02]),
        new(0x02, [0x01, 0x02, 0x03, 0x04]),
        .. additionalTlvs
    ]);
}