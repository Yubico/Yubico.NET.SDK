using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Core.UnitTests.Devices;

public class DeviceNameTests
{
    private const int M = (int)(DeviceCapabilities.Otp | DeviceCapabilities.Piv | DeviceCapabilities.Fido2);
    private const int F = (int)(DeviceCapabilities.U2f | DeviceCapabilities.Fido2);

    public static TheoryData<string, FormFactor, int?, int, bool, bool, bool, bool, string> NamingVectors
    {
        get
        {
            var cases = new TheoryData<string, FormFactor, int?, int, bool, bool, bool, bool, string>();
            void Add(string expected, string version = "5.7.0", FormFactor form = FormFactor.UsbAKeychain,
                int? serial = 123, int usb = M, bool nfc = false, bool sky = false, bool fips = false, bool pin = false) =>
                cases.Add(version, form, serial, usb, nfc, sky, fips, pin, expected);

            // make_info fixtures from the Rust yubikit crate's device tests.
            Add("YubiKey NEO", "3.5.0", FormFactor.Unknown, usb: 0x21, nfc: true);
            Add("YubiKey 4", "4.3.7", serial: 456, usb: 0x31);
            Add("YubiKey FIPS (4 Series)", "4.4.5", serial: 789, usb: 0x11, fips: true);
            Add("YubiKey 5 NFC", "5.2.4", serial: 100, nfc: true);
            Add("YubiKey 5C Nano", "5.4.3", FormFactor.UsbCNano, 200, 0x11);
            Add("YubiKey 5Ci", "5.2.4", FormFactor.UsbCLightning, 300, 0x11);
            Add("Security Key NFC", "5.2.8", serial: null, usb: F, nfc: true, sky: true);
            Add("YubiKey Bio - FIDO Edition", "5.5.6", FormFactor.UsbABiometricKeychain, 400, F);
            Add("YubiKey C Bio - Multi-protocol Edition", "5.6.0", FormFactor.UsbCBiometricKeychain, 500, 0x210);
            Add("YubiKey 5", "5.0.1", serial: 600, usb: 0x11); // Preview firmware gets the ordinary name.
            Add("Security Key A - Enterprise Edition", "5.4.3", serial: 700, usb: F, sky: true);
            Add("Security Key NFC", "5.1.2", serial: null, usb: F, nfc: true);
            Add("YubiKey 5A", "5.2.4", serial: 800, usb: 0x11);
            Add("YubiKey 5C - Enhanced PIN", form: FormFactor.UsbCKeychain, serial: 900, usb: 0x11, pin: true);
            Add("Security Key by Yubico", "5.0.2", serial: null, usb: F);
            Add("FIDO U2F Security Key", "0.0.0", FormFactor.Unknown, null, 2, sky: true);

            // Cases from yubikey-manager's Python test_device.py; expected names follow the Rust rules where they differ.
            (FormFactor Form, bool Nfc, string Ordinary, string Security)[] forms =
            [
                (FormFactor.UsbAKeychain, false, "YubiKey 5A", "Security Key A"),
                (FormFactor.UsbAKeychain, true, "YubiKey 5 NFC", "Security Key NFC"),
                (FormFactor.UsbANano, false, "YubiKey 5 Nano", "Security Key Nano"),
                (FormFactor.UsbCKeychain, false, "YubiKey 5C", "Security Key C"),
                (FormFactor.UsbCKeychain, true, "YubiKey 5C NFC", "Security Key C NFC"),
                (FormFactor.UsbCNano, false, "YubiKey 5C Nano", "Security Key C Nano"),
                (FormFactor.UsbCLightning, false, "YubiKey 5Ci", "Security Key Ci"),
                (FormFactor.Unknown, false, "YubiKey 5", "Security Key"),
                (FormFactor.Unknown, true, "YubiKey 5 NFC", "Security Key NFC")
            ];
            foreach (var (form, nfc, ordinary, security) in forms)
            {
                Add(ordinary, "5.3.0", form, usb: 0xFF, nfc: nfc);
                Add(ordinary + " FIPS", "5.3.0", form, usb: 0xFF, nfc: nfc, fips: true);
                Add(security, "5.3.0", form, null, 0xFF, nfc, sky: true);
                Add(security + " - Enterprise Edition", "5.3.0", form, 123456, 0xFF, nfc, sky: true);
            }
            Add("YubiKey Bio - Multi-protocol Edition", "5.3.0", FormFactor.UsbABiometricKeychain, usb: 0xFF);
            Add("YubiKey C Bio - Multi-protocol Edition", "5.3.0", FormFactor.UsbCBiometricKeychain, usb: 0xFF);
            Add("YubiKey 5A - Enhanced PIN", "5.3.0", pin: true);
            Add("YubiKey 5 NFC - Enhanced PIN", "5.3.0", nfc: true, pin: true);
            Add("YubiKey 5C NFC - Enhanced PIN", "5.3.0", FormFactor.UsbCKeychain, nfc: true, pin: true);

            // Preview firmware versions get the same names as release firmware; the SDK has no preview
            // designation. Other than Security Keys, 5.0.x firmware without reported text is "YubiKey 5".
            foreach (var patch in new[] { 0, 1, 2, 255 })
                Add("YubiKey 5", $"5.0.{patch}");
            Add("YubiKey 5", "5.0.2", FormFactor.UsbCKeychain, nfc: true, fips: true, pin: true);
            foreach (var version in new[] { "5.1.0", "5.2.0", "5.2.1", "5.2.2", "5.2.3", "5.5.0", "5.5.1", "5.5.2" })
                Add("YubiKey 5A", version);
            foreach (var patch in new[] { 0, 1, 2, 3 })
            {
                Add("YubiKey 5 NFC", $"5.2.{patch}", nfc: true);
                Add("YubiKey 5C", $"5.2.{patch}", FormFactor.UsbCKeychain, nfc: true);
            }
            foreach (var patch in new[] { 0, 1 })
            {
                Add("YubiKey Bio - FIDO Edition", $"5.5.{patch}", FormFactor.UsbABiometricKeychain, usb: F);
                Add("YubiKey C Bio - Multi-protocol Edition", $"5.5.{patch}", FormFactor.UsbCBiometricKeychain, usb: 0x210);
            }

            // Firmware older than 5.0, and the order of the Security Key and FIPS checks, as in Rust's get_name.
            Add("YubiKey (0.0.0)", "0.0.0", FormFactor.Unknown);
            Add("YubiKey (0.3.2)", "0.3.2");
            Add("YubiKey", "1.0.0", usb: 1);
            Add("YubiKey", "2.2.2", usb: 1);
            Add("YubiKey FIPS (4 Series)", "4.4.5");
            Add("YubiKey FIPS (4 Series)", "4.3.7", fips: true);
            Add("YubiKey Edge", "4.0.0", usb: 3);
            Add("YubiKey 4", "4.0.0", usb: 7);
            Add("YubiKey Edge", "4.0.0", usb: 0x00010003);
            Add("YubiKey FIPS (4 Series)", "4.3.7", usb: 3, fips: true);
            Add("YubiKey 4", "4.3.255");
            Add("YubiKey FIPS (4 Series)", "4.4.0");
            Add("YubiKey FIPS (4 Series)", "4.4.255");
            Add("YubiKey 4", "4.5.0");
            Add("Security Key by Yubico", "4.3.7", usb: F, sky: true);
            Add("FIDO U2F Security Key", "4.4.5", usb: 2, sky: true, fips: true);
            Add("FIDO U2F Security Key", "3.5.0", serial: null, usb: 2);
            Add("FIDO U2F Security Key", "5.0.0", serial: null, usb: 2, sky: true);
            Add("YubiKey 4", "4.2.4", usb: 3);
            Add("YubiKey 4", "4.2.4", serial: null, usb: 2);

            // Form and edition suffix order, zero and absent serials, and unknown capability bits, form factors and majors.
            Add("YubiKey 5A FIPS", fips: true, pin: true);
            Add("YubiKey Bio FIPS", form: FormFactor.UsbABiometricKeychain, usb: F, fips: true);
            Add("Security Key NFC", serial: null, usb: F, nfc: true, sky: true, pin: true);
            Add("YubiKey 5 NFC", "5.2.8", serial: null, usb: F, nfc: true);
            Add("Security Key A", "5.2.0", serial: null, sky: true);
            Add("YubiKey 5Ci", form: FormFactor.UsbCLightning, nfc: true);
            Add("YubiKey 5 Nano", form: FormFactor.UsbANano, nfc: true);
            Add("YubiKey 5C Nano", form: FormFactor.UsbCNano, nfc: true);
            Add("YubiKey 5C NFC", "5.2.4", FormFactor.UsbCKeychain, nfc: true);
            Add("YubiKey Bio", form: FormFactor.UsbABiometricKeychain, usb: 0, pin: true);
            Add("YubiKey Bio", form: FormFactor.UsbABiometricKeychain, usb: 1, pin: true);
            Add("YubiKey C Bio - FIDO Edition", form: FormFactor.UsbCBiometricKeychain, usb: F | 0x1004);
            Add("YubiKey C Bio - Multi-protocol Edition", form: FormFactor.UsbCBiometricKeychain, usb: 0x10);
            Add("Security Key A FIPS", sky: true, fips: true);
            Add("YubiKey NFC FIPS", form: FormFactor.UsbABiometricKeychain, nfc: true, fips: true);
            Add("Security Key Bio", form: FormFactor.UsbABiometricKeychain, usb: 0, sky: true, pin: true);
            Add("Security Key A", serial: 0, sky: true);
            Add("Security Key A - Enterprise Edition", serial: -1, sky: true);
            Add("Security Key A - Enterprise Edition", serial: int.MinValue, sky: true);
            Add("Security Key A", "5.2.7", serial: 0, usb: F);
            Add("YubiKey 5A", "5.2.7", serial: -1, usb: F);
            Add("YubiKey 5", form: (FormFactor)15);
            Add("YubiKey 5A", "6.0.0");
            Add("YubiKey 5C", "255.0.0", FormFactor.UsbCKeychain);
            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(NamingVectors))]
    public void Format_ProductVectors_ReturnExpectedNameWithoutChangingMetadata(
        string version, FormFactor form, int? serial, int usb, bool nfc, bool sky, bool fips, bool pin, string expected)
    {
        var info = Create(version, form) with
        {
            SerialNumber = serial,
            UsbSupported = (DeviceCapabilities)usb,
            NfcSupported = nfc ? DeviceCapabilities.Otp : DeviceCapabilities.None,
            IsSky = sky,
            IsFips = fips,
            HasPinComplexity = pin
        };
        var saved = info;

        Assert.Equal(expected, DeviceNameFormatter.Format(info));
        Assert.Equal(saved, info);
        Assert.Equal((DeviceCapabilities)usb, info.UsbSupported);
        Assert.Equal(fips, info.IsFips);
        Assert.Equal(sky, info.IsSky);
    }

    public static TheoryData<string, string> RawPayloads => new()
    {
        // The eight raw device-info payloads from yubikey-manager's Python test_device.py.
        { "YubiKey 5C NFC - Enhanced PIN", "0102033f0302033f0204020b885b04010305030507040602000007010f0801000d02033f0e02033f0a01000f010020030000002103000000100101110400000000120100130c3738434c5546583530303050140200001502000016010117010018020000" },
        { "YubiKey 5C NFC FIPS", "0102033d0302033d020401ea505104018305030507040602000007010f0801000d02033d0e02033d0a01000f010020030000002103000000100101110400000000120100130c3738434c55465835303030501402001f1502001f16010117010018020000" },
        { "YubiKey 5 Nano", "0102033f0302033e020401c234c404010205030507010602000007010f0801000a01000f010020030000002103000000100101110400000000120100130c3738434c55465835303030501402000015020008160100170100" },
        { "YubiKey Bio - FIDO Edition", "0102020203020202020401afba5c04010605030507020602000007010f0801000a01000f010020030005012103030001100101110400000000120100130c3738434c5546583530303050140200001502000016010017010018020000" },
        { "YubiKey C Bio - Multi-protocol Edition", "0102061203020612020401afcfff04010705030507020602000007010f0801000a01000f010020030005012103030001100101110400000000120100130c3738434c5546583530303050140200001502000016010017010018020200" },
        { "Security Key C NFC - Enterprise Edition", "01020202030202020204017b306c04014305030504030602000007010f0801000d0202060e0202060a01000f0100" },
        { "YubiKey 5Ci", "0102023f0302023f020400a0392204010505030502030602000007010f0801000a01000f010c" },
        { "YubiKey C Bio - FIDO Edition", "01021206030212060204023251e904010705030000010602000007010f0801000a01000f010020030100002103030001100101110400000000120100130c3738434c5546583530303050140200001502000016010017010018020000190e0103050800020101030400000003" }
    };

    [Theory]
    [MemberData(nameof(RawPayloads))]
    public void Format_RecordedDeviceInfoPayload_ReturnsExpectedName(string expected, string hex)
    {
        using var tlvs = TlvHelper.DecodeList(Convert.FromHexString(hex).AsSpan());
        var info = DeviceInfo.CreateFromTlvs(tlvs, new FirmwareVersion(5, 3, 0));

        Assert.Equal(expected, DeviceNameFormatter.Format(info));
    }

    [Theory]
    [InlineData("", "YubiKey 5C FIPS")]
    [InlineData("C328", "YubiKey 5C FIPS")]
    [InlineData("D09AD0BBD18ED18720F09F9880", "Ключ 😀")]
    public void Format_ParsedNameTag_UsedWhenValidOtherwiseCalculated(string hex, string expected)
    {
        using var tlvs = new DisposableTlvList([new Tlv(0x05, [5, 7, 0]), new Tlv(0x04, [0x83]),
            new Tlv(0x1B, Convert.FromHexString(hex))]);

        Assert.Equal(expected, DeviceNameFormatter.Format(DeviceInfo.CreateFromTlvs(tlvs, null)));
    }

    [Theory]
    [InlineData("3.5.0", "Custom Legacy Name")]
    [InlineData("5.0.1", "YubiKey Preview")]
    [InlineData("6.0.0", "A Custom Name")]
    [InlineData("5.7.0", " [Ключ] e\u0301 😀 ")]
    public void Format_DeviceInfoName_UsedForEveryFirmwareVersion(string version, string name)
    {
        var info = Create(version) with { Name = name };

        Assert.Equal(name, DeviceNameFormatter.Format(info));
    }

    [Theory]
    [InlineData(0, "YubiKey 5C")]
    [InlineData(1, "YubiKey 5C")]
    [InlineData(2, "YubiKey 5C NFC")]
    [InlineData(3, "YubiKey 5C NFC")]
    [InlineData(255, "YubiKey 5C NFC")]
    public void Format_QualifierType_OnlyAlphaAndBetaChangeNamingVersion(int type, string expected)
    {
        using var fields = ParsedFields([5, 7, 0], [5, 2, 2], type);
        var info = DeviceInfo.CreateFromTlvs(fields, null);

        Assert.Equal(expected, DeviceNameFormatter.Format(info));
        Assert.Equal((VersionQualifierType)type, info.VersionQualifier.Type);
        Assert.Equal(type == 2 ? new FirmwareVersion(5, 7, 0) : new FirmwareVersion(5, 2, 2), info.FirmwareVersion);
        Assert.Equal(type == 2 ? "5.7.0" : $"5.2.2.{((VersionQualifierType)type).ToString().ToLowerInvariant()}.3", info.VersionName);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Format_DefaultVersionSupplied_NamesForReportedFirmwareAndKeepsFirmwareVersion(bool finalQualifier, bool usbC)
    {
        using var fields = ParsedFields([5, 7, 0], finalQualifier ? new byte[] { 5, 2, 2 } : null, 2, usbC, nfc: usbC);
        var info = DeviceInfo.CreateFromTlvs(fields, new FirmwareVersion(5, 2, 2));

        Assert.Equal(usbC ? "YubiKey 5C NFC" : "YubiKey 5A", DeviceNameFormatter.Format(info));
        Assert.Equal(new FirmwareVersion(5, 2, 2), info.FirmwareVersion);
        Assert.False(new Feature("NFC correction boundary", 5, 2, 4).IsSupportedByFirmware(info.FirmwareVersion));
        Assert.Equal(DeviceNameFormatter.Format(info), DeviceNameFormatter.Format(info with { FirmwareVersion = new FirmwareVersion(4, 0, 0) }));
    }

    [Fact]
    public void Format_NoReportedFirmwareAndUnknownQualifier_NamesForDefaultVersion()
    {
        using var fields = ParsedFields(null, [5, 2, 2], 3);
        var info = DeviceInfo.CreateFromTlvs(fields, new FirmwareVersion(5, 7, 0));

        Assert.Equal("YubiKey 5C NFC", DeviceNameFormatter.Format(info));
        Assert.Equal(new FirmwareVersion(5, 2, 2), info.FirmwareVersion);
    }

    [Theory]
    [InlineData(1, "YubiKey C Bio - FIDO Edition")]
    [InlineData(2, "YubiKey (0.0.1)")]
    public void Format_ZeroMajorFirmware_UsesQualifierVersionOnlyForAlphaOrBeta(int type, string expected)
    {
        using var fields = ParsedFields([0, 0, 1], [5, 8, 0], type, form: FormFactor.UsbCBiometricKeychain, usb: F, nfc: false);
        var info = DeviceInfo.CreateFromTlvs(fields, null);

        Assert.Equal(expected, DeviceNameFormatter.Format(info));
    }

    [Theory]
    [InlineData("5.7.0", "4.2.4", 3, FormFactor.UsbAKeychain, "YubiKey Edge")]
    [InlineData("4.2.4", "5.8.0", F, FormFactor.UsbABiometricKeychain, "YubiKey Bio - Multi-protocol Edition")]
    public void Format_Firmware424UsbCorrection_DependsOnReportedVersionNotQualifier(string ordinary, string qualified, int usb, FormFactor form, string expected)
    {
        using var fields = ParsedFields(VersionBytes(ordinary), VersionBytes(qualified), 0, form: form, usb: usb, nfc: false);
        var info = DeviceInfo.CreateFromTlvs(fields, null);

        Assert.Equal(expected, DeviceNameFormatter.Format(info));
        Assert.Equal((DeviceCapabilities)usb, info.UsbSupported);
        Assert.False(info.IsFips);
        Assert.False(info.IsSky);
    }

    [Fact]
    public void Format_DefaultValue_IsNullWhileZeroAndLegacyVersionsAreNamed()
    {
        Assert.Null(DeviceNameFormatter.Format(default));
        var info = Create("0.0.0");
        Assert.Equal("YubiKey (0.0.0)", DeviceNameFormatter.Format(info));
        Assert.True(new Feature("Minimum supported firmware", 5, 0, 0).IsSupportedByFirmware(info.FirmwareVersion));
        var legacy = Create("4.4.5");
        Assert.Equal("YubiKey FIPS (4 Series)", DeviceNameFormatter.Format(legacy));
        Assert.False(new Feature("Minimum supported firmware", 5, 0, 0).IsSupportedByFirmware(legacy.FirmwareVersion));
    }

    [Theory]
    [InlineData(FormFactor.UsbAKeychain, "YubiKey 5 NFC")]
    [InlineData(FormFactor.UsbABiometricKeychain, "YubiKey NFC - FIDO Edition")]
    public void Format_EnabledConfigurationAndFidoCcidBit_DoNotDetermineProduct(FormFactor form, string expected)
    {
        var original = Create("5.8.0", form) with
        {
            UsbSupported = (DeviceCapabilities)F,
            NfcSupported = DeviceCapabilities.Fido2,
            UsbEnabled = (DeviceCapabilities)F,
            NfcEnabled = DeviceCapabilities.Fido2
        };
        var configured = original with
        {
            UsbSupported = (DeviceCapabilities)(F | 0x1000),
            UsbEnabled = DeviceCapabilities.None,
            NfcEnabled = DeviceCapabilities.None,
            IsNfcRestricted = true
        };

        Assert.Equal(expected, DeviceNameFormatter.Format(original));
        Assert.Equal(expected, DeviceNameFormatter.Format(configured));
    }

    [Theory]
    [InlineData(DeviceCapabilities.Otp, "YubiKey Bio")]
    [InlineData(DeviceCapabilities.Oath, "YubiKey Bio")]
    [InlineData(DeviceCapabilities.Piv, "YubiKey Bio - Multi-protocol Edition")]
    [InlineData(DeviceCapabilities.OpenPgp, "YubiKey Bio")]
    [InlineData(DeviceCapabilities.HsmAuth, "YubiKey Bio")]
    public void Format_EachNonFidoApplication_PreventsFidoEditionAndEarlySecurityKeyName(DeviceCapabilities application, string expected)
    {
        var bio = Create("5.7.0", FormFactor.UsbABiometricKeychain) with { UsbSupported = (DeviceCapabilities)F | application };
        var early = Create("5.1.2") with { SerialNumber = null, UsbSupported = (DeviceCapabilities)F | application };

        Assert.Equal(expected, DeviceNameFormatter.Format(bio));
        Assert.Equal("YubiKey 5A", DeviceNameFormatter.Format(early));
    }

    [Fact]
    public void Format_OnlyFirmwareReported_ReturnsYubiKey5()
    {
        using var version = new Tlv(0x05, [5, 7, 0]);

        var info = DeviceInfo.CreateFromTlvs([version], null);

        Assert.Equal("YubiKey 5", DeviceNameFormatter.Format(info));
        Assert.Null(info.SerialNumber);
        Assert.Equal(DeviceCapabilities.None, info.UsbSupported);
    }

    internal static DeviceInfo Create(string version, FormFactor form = FormFactor.UsbAKeychain)
    {
        var firmware = FirmwareVersion.FromString(version) ?? throw new ArgumentException("Fixture version is invalid.", nameof(version));
        return default(DeviceInfo) with
        {
            FirmwareVersion = firmware,
            VersionQualifier = new VersionQualifier(firmware, VersionQualifierType.Final, 0),
            FormFactor = form,
            SerialNumber = 123,
            UsbSupported = (DeviceCapabilities)M
        };
    }

    internal static DisposableTlvList ParsedFields(byte[]? version, byte[]? qualifier = null, int type = 2,
        bool usbC = true, FormFactor? form = null, int usb = M, bool nfc = true)
    {
        var fields = new List<Tlv> { new(0x04, [(byte)(form ?? (usbC ? FormFactor.UsbCKeychain : FormFactor.UsbAKeychain))]),
            new(0x02, [0, 0, 0, 123]), new(0x01, [(byte)(usb >> 8), (byte)usb]) };
        if (version is not null)
            fields.Add(new Tlv(0x05, version));
        if (nfc)
            fields.Add(new Tlv(0x0D, [0]));
        if (qualifier is not null)
            fields.Add(new Tlv(0x19, [0x01, 3, .. qualifier, 0x02, 1, (byte)type, 0x03, 1, 3]));
        return new DisposableTlvList(fields);
    }

    private static byte[] VersionBytes(string version)
    {
        var firmware = FirmwareVersion.FromString(version) ?? throw new ArgumentException("Fixture version is invalid.", nameof(version));
        return [firmware.Major, firmware.Minor, firmware.Patch];
    }
}