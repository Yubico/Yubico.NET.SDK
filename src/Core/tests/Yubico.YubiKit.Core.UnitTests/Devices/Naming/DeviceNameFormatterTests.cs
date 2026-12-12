// Copyright 2026 Yubico AB
//
// Licensed under the Apache License, Version 2.0 (the "License").
// You may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Devices.Naming;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Core.UnitTests.Devices.Naming;

public class DeviceNameFormatterTests
{
    private const int F = DeviceInfoFixtures.FidoOnly;

    [Theory]
    [InlineData("00001206")]
    [InlineData("1206")]
    public void Format_WhenBioUsbCapabilitiesHaveLeadingZeros_PreservesFidoEdition(string usbMask)
    {
        using var usb = new Tlv(0x01, Convert.FromHexString(usbMask));
        using var serial = new Tlv(0x02, [0, 0, 0, 123]);
        using var form = new Tlv(0x04, [(byte)FormFactor.UsbCBiometricKeychain]);
        using var version = new Tlv(0x05, [5, 7, 0]);

        var info = DeviceInfo.CreateFromTlvs([usb, serial, form, version], null);

        Assert.Equal("YubiKey C Bio - FIDO Edition", DeviceNameFormatter.Format(info));
    }

    public static TheoryData<byte[], byte[]?, int, string, string> RoutingCases => new()
    {
        // Tag 0x05, qualifier version, qualifier type (0 alpha, 1 beta, 2 final), era, naming version.
        { [0, 0, 1], null, 2, "Legacy", "0.0.1" },
        { [3, 4, 1], null, 2, "Legacy", "3.4.1" },
        { [4, 2, 4], null, 2, "Legacy", "4.2.4" },
        { [4, 4, 5], null, 2, "Legacy", "4.4.5" },
        { [5, 0, 2], null, 2, "Legacy", "5.0.2" },
        { [5, 1, 0], null, 2, "YubiKey5", "5.1.0" },
        { [5, 7, 4], null, 2, "YubiKey5", "5.7.4" },
        { [5, 8, 0], [5, 8, 0], 0, "YubiKey5", "5.8.0" },
        { [0, 0, 1], [6, 0, 0], 1, "YubiKey6AndLater", "6.0.0" },
        { [7, 0, 0], null, 2, "YubiKey6AndLater", "7.0.0" },
        { [255, 0, 0], null, 2, "YubiKey6AndLater", "255.0.0" }
    };

    [Theory]
    [MemberData(nameof(RoutingCases))]
    public void Format_WhenNamingVersionIsInAnEra_UsesOnlyThatEraFormatter(
        byte[] reported, byte[]? qualifier, int type, string era, string namingVersion)
    {
        using var fields = DeviceInfoFixtures.ParsedFields(reported, qualifier, type);
        var info = DeviceInfo.CreateFromTlvs(fields, null);
        var version = FirmwareVersion.FromString(namingVersion) ?? throw new ArgumentException("Fixture version is invalid.");
        var names = new Dictionary<string, string>
        {
            ["Legacy"] = LegacyNameFormatter.Format(info, version),
            ["YubiKey5"] = YubiKey5NameFormatter.Format(info, version),
            ["YubiKey6AndLater"] = YubiKey6AndLaterNameFormatter.Format(info, version)
        };

        var name = DeviceNameFormatter.Format(info);

        Assert.Equal(names[era], name);
        Assert.Single(names, entry => entry.Value == name);
    }

    [Fact]
    public void Format_WhenFirmwareVersionIsKnown_NeverReturnsNullOrEmpty()
    {
        byte[] majors = [0, 1, 2, 3, 4, 5, 6, 7, 255];
        byte[] minors = [0, 1, 2, 4, 255];
        FormFactor[] forms = [.. Enum.GetValues<FormFactor>(), (FormFactor)15];
        foreach (var major in majors)
            foreach (var minor in minors)
                foreach (var form in forms)
                    foreach (var sky in new[] { false, true })
                    {
                        var info = DeviceInfoFixtures.Create($"{major}.{minor}.0", form) with
                        {
                            IsSky = sky,
                            SerialNumber = null,
                            UsbSupported = DeviceCapabilities.None
                        };

                        Assert.False(string.IsNullOrEmpty(DeviceNameFormatter.Format(info)), $"{major}.{minor}.0 {form} sky={sky}");
                    }
    }

    // Device-information pages from a key running beta firmware (serial 41088025). Each page starts with its length.
    private static readonly string[] YubiKey6BetaPages =
    [
        "340102133f0302133f02040272f419040103050300000107010f0801000d02033f0e02033f0a010020030000002103000000100103",
        "37110400000000130d534c433338494d413830304138140200001502000016010017010018020000190e0103060000020101030400000000",
        "0b2309010300020d0202000a",
        "181b164265746120597562694b6579205051432043204e4643"
    ];

    [Theory]
    [InlineData(true, "Beta YubiKey PQC C NFC")]
    [InlineData(false, "YubiKey 6 (USB-C, NFC)")]
    public void Format_WhenYubiKey6BetaPagesAreDecoded_UsesReportedNameOrStandardName(bool keepNameTag, string expected)
    {
        var bytes = YubiKey6BetaPages.SelectMany(page => Convert.FromHexString(page).Skip(1)).ToArray();
        using var decoded = TlvHelper.DecodeList(bytes);
        using var tlvs = new DisposableTlvList([.. decoded.Where(tlv => keepNameTag || tlv.Tag != 0x1B)
            .Select(tlv => new Tlv(tlv.Tag, tlv.Value.Span))]);

        var info = DeviceInfo.CreateFromTlvs(tlvs, null);

        Assert.Equal(expected, DeviceNameFormatter.Format(info));
        Assert.Equal(41088025, info.SerialNumber);
        Assert.Equal(new FirmwareVersion(0, 0, 1), info.NamingBaseFirmwareVersion);
        Assert.Equal(new VersionQualifier(new FirmwareVersion(6, 0, 0), VersionQualifierType.Beta, 0), info.VersionQualifier);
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
    public void Format_WhenRecordedDeviceInfoPayloadIsDecoded_ReturnsExpectedName(string expected, string hex)
    {
        using var tlvs = TlvHelper.DecodeList(Convert.FromHexString(hex).AsSpan());
        var info = DeviceInfo.CreateFromTlvs(tlvs, new FirmwareVersion(5, 3, 0));

        Assert.Equal(expected, DeviceNameFormatter.Format(info));
    }

    // Only firmware 6 and later reports a name; empty and invalid text falls back to the standard name.
    [Theory]
    [InlineData("", "YubiKey 6 (USB-C, FIPS)")]
    [InlineData("C328", "YubiKey 6 (USB-C, FIPS)")]
    [InlineData("D09AD0BBD18ED18720F09F9880", "Ключ 😀")]
    public void Format_WhenNameTagIsParsed_UsesValidTextOtherwiseStandardName(string hex, string expected)
    {
        using var tlvs = new DisposableTlvList([new Tlv(0x05, [6, 0, 0]), new Tlv(0x04, [0x83]),
            new Tlv(0x1B, Convert.FromHexString(hex))]);

        Assert.Equal(expected, DeviceNameFormatter.Format(DeviceInfo.CreateFromTlvs(tlvs, null)));
    }

    [Theory]
    [InlineData("6.0.0", "A Custom Name")]
    public void Format_WhenFirmware6OrLaterReportsName_ReturnsIt(string version, string name)
    {
        var info = DeviceInfoFixtures.Create(version) with { Name = name };

        Assert.Equal(name, DeviceNameFormatter.Format(info));
    }

    [Theory]
    [InlineData(0, "YubiKey 5C")]
    [InlineData(1, "YubiKey 5C")]
    [InlineData(2, "YubiKey 5C NFC")]
    [InlineData(3, "YubiKey 5C NFC")]
    [InlineData(255, "YubiKey 5C NFC")]
    public void Format_WhenQualifierTypeVaries_OnlyAlphaAndBetaChangeNamingVersion(int type, string expected)
    {
        using var fields = DeviceInfoFixtures.ParsedFields([5, 7, 0], [5, 2, 2], type);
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
    public void Format_WhenDefaultVersionIsSupplied_NamesForReportedFirmwareAndKeepsFirmwareVersion(bool finalQualifier, bool usbC)
    {
        using var fields = DeviceInfoFixtures.ParsedFields([5, 7, 0], finalQualifier ? new byte[] { 5, 2, 2 } : null, 2, usbC, nfc: usbC);
        var info = DeviceInfo.CreateFromTlvs(fields, new FirmwareVersion(5, 2, 2));

        Assert.Equal(usbC ? "YubiKey 5C NFC" : "YubiKey 5A", DeviceNameFormatter.Format(info));
        Assert.Equal(new FirmwareVersion(5, 2, 2), info.FirmwareVersion);
        Assert.False(new Feature("NFC correction boundary", 5, 2, 4).IsSupportedByFirmware(info.FirmwareVersion));
        Assert.Equal(DeviceNameFormatter.Format(info), DeviceNameFormatter.Format(info with { FirmwareVersion = new FirmwareVersion(4, 0, 0) }));
    }

    [Fact]
    public void Format_WhenNoFirmwareIsReportedAndQualifierIsUnknown_NamesForDefaultVersion()
    {
        using var fields = DeviceInfoFixtures.ParsedFields(null, [5, 2, 2], 3);
        var info = DeviceInfo.CreateFromTlvs(fields, new FirmwareVersion(5, 7, 0));

        Assert.Equal("YubiKey 5C NFC", DeviceNameFormatter.Format(info));
        Assert.Equal(new FirmwareVersion(5, 2, 2), info.FirmwareVersion);
    }

    [Theory]
    [InlineData(1, "YubiKey C Bio - FIDO Edition")]
    [InlineData(2, "YubiKey (0.0.1)")]
    public void Format_WhenFirmwareMajorIsZero_UsesQualifierVersionOnlyForAlphaOrBeta(int type, string expected)
    {
        using var fields = DeviceInfoFixtures.ParsedFields([0, 0, 1], [5, 8, 0], type, form: FormFactor.UsbCBiometricKeychain, usb: F, nfc: false);
        var info = DeviceInfo.CreateFromTlvs(fields, null);

        Assert.Equal(expected, DeviceNameFormatter.Format(info));
    }

    [Theory]
    [InlineData("5.7.0", "4.2.4", 3, FormFactor.UsbAKeychain, "YubiKey Edge")]
    [InlineData("4.2.4", "5.8.0", F, FormFactor.UsbABiometricKeychain, "YubiKey Bio - Multi-protocol Edition")]
    public void Format_WhenReportedFirmwareIs424_CorrectsUsbCapabilitiesRegardlessOfQualifier(
        string ordinary, string qualified, int usb, FormFactor form, string expected)
    {
        using var fields = DeviceInfoFixtures.ParsedFields(VersionBytes(ordinary), VersionBytes(qualified), 0, form: form, usb: usb, nfc: false);
        var info = DeviceInfo.CreateFromTlvs(fields, null);

        Assert.Equal(expected, DeviceNameFormatter.Format(info));
        Assert.Equal((DeviceCapabilities)usb, info.UsbSupported);
        Assert.False(info.IsFips);
        Assert.False(info.IsSky);
    }

    [Fact]
    public void Format_WhenFirmwareVersionIsMissing_ReturnsNullWhileZeroAndLegacyVersionsAreNamed()
    {
        Assert.Null(DeviceNameFormatter.Format(default));
        var info = DeviceInfoFixtures.Create("0.0.0");
        Assert.Equal("YubiKey (0.0.0)", DeviceNameFormatter.Format(info));
        Assert.True(new Feature("Minimum supported firmware", 5, 0, 0).IsSupportedByFirmware(info.FirmwareVersion));
        var legacy = DeviceInfoFixtures.Create("4.4.5");
        Assert.Equal("YubiKey FIPS (4 Series)", DeviceNameFormatter.Format(legacy));
        Assert.False(new Feature("Minimum supported firmware", 5, 0, 0).IsSupportedByFirmware(legacy.FirmwareVersion));
    }

    [Fact]
    public void Format_WhenOnlyFirmwareIsReported_ReturnsYubiKey5()
    {
        using var version = new Tlv(0x05, [5, 7, 0]);

        var info = DeviceInfo.CreateFromTlvs([version], null);

        Assert.Equal("YubiKey 5", DeviceNameFormatter.Format(info));
        Assert.Null(info.SerialNumber);
        Assert.Equal(DeviceCapabilities.None, info.UsbSupported);
    }

    private static byte[] VersionBytes(string version)
    {
        var firmware = FirmwareVersion.FromString(version) ?? throw new ArgumentException("Fixture version is invalid.", nameof(version));
        return [firmware.Major, firmware.Minor, firmware.Patch];
    }
}
