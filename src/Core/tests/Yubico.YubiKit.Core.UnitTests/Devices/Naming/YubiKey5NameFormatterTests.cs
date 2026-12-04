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

namespace Yubico.YubiKit.Core.UnitTests.Devices.Naming;

public class YubiKey5NameFormatterTests
{
    private const int M = DeviceInfoFixtures.MultiProtocol;
    private const int F = DeviceInfoFixtures.FidoOnly;

    public static TheoryData<string, FormFactor, int?, int, bool, bool, bool, bool, string> CatalogVectors
    {
        get
        {
            var cases = new TheoryData<string, FormFactor, int?, int, bool, bool, bool, bool, string>();
            void Add(string expected, string version = "5.7.0", FormFactor form = FormFactor.UsbAKeychain,
                int? serial = 123, int usb = M, bool nfc = false, bool sky = false, bool fips = false, bool pin = false) =>
                cases.Add(version, form, serial, usb, nfc, sky, fips, pin, expected);

            // make_info fixtures from the Rust yubikit crate's device tests.
            Add("YubiKey 5 NFC", "5.2.4", serial: 100, nfc: true);
            Add("YubiKey 5C Nano", "5.4.3", FormFactor.UsbCNano, 200, 0x11);
            Add("YubiKey 5Ci", "5.2.4", FormFactor.UsbCLightning, 300, 0x11);
            Add("Security Key NFC", "5.2.8", serial: null, usb: F, nfc: true, sky: true);
            Add("YubiKey Bio - FIDO Edition", "5.5.6", FormFactor.UsbABiometricKeychain, 400, F);
            Add("YubiKey C Bio - Multi-protocol Edition", "5.6.0", FormFactor.UsbCBiometricKeychain, 500, 0x210);
            Add("Security Key A - Enterprise Edition", "5.4.3", serial: 700, usb: F, sky: true);
            Add("Security Key NFC", "5.1.2", serial: null, usb: F, nfc: true);
            Add("YubiKey 5A", "5.2.4", serial: 800, usb: 0x11);
            Add("YubiKey 5C - Enhanced PIN", form: FormFactor.UsbCKeychain, serial: 900, usb: 0x11, pin: true);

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

            // Preview firmware versions get the same names as release firmware; the SDK has no preview designation.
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

            // Form and edition suffix order, zero and absent serials, and unknown capability bits and form factors.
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
            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(CatalogVectors))]
    public void Format_WhenFirmwareIsFrom51To6_ReturnsCatalogNameWithoutChangingMetadata(
        string version, FormFactor form, int? serial, int usb, bool nfc, bool sky, bool fips, bool pin, string expected)
    {
        var info = DeviceInfoFixtures.CreateVector(version, form, serial, usb, nfc, sky, fips, pin);
        var saved = info;

        Assert.Equal(expected, YubiKey5NameFormatter.Format(info, info.FirmwareVersion));
        Assert.Equal(expected, DeviceNameFormatter.Format(info));
        Assert.Equal(saved, info);
        Assert.Equal((DeviceCapabilities)usb, info.UsbSupported);
        Assert.Equal(fips, info.IsFips);
        Assert.Equal(sky, info.IsSky);
    }

    [Theory]
    [InlineData(FormFactor.UsbAKeychain, "YubiKey 5 NFC")]
    [InlineData(FormFactor.UsbABiometricKeychain, "YubiKey NFC - FIDO Edition")]
    public void Format_WhenEnabledConfigurationOrFidoCcidBitChanges_KeepsProductName(FormFactor form, string expected)
    {
        var original = DeviceInfoFixtures.Create("5.8.0", form) with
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

        Assert.Equal(expected, YubiKey5NameFormatter.Format(original, original.FirmwareVersion));
        Assert.Equal(expected, YubiKey5NameFormatter.Format(configured, configured.FirmwareVersion));
    }

    [Theory]
    [InlineData(DeviceCapabilities.Otp, "YubiKey Bio")]
    [InlineData(DeviceCapabilities.Oath, "YubiKey Bio")]
    [InlineData(DeviceCapabilities.Piv, "YubiKey Bio - Multi-protocol Edition")]
    [InlineData(DeviceCapabilities.OpenPgp, "YubiKey Bio")]
    [InlineData(DeviceCapabilities.HsmAuth, "YubiKey Bio")]
    public void Format_WhenAnyNonFidoApplicationIsSupported_GivesNoFidoEditionOrEarlySecurityKeyName(
        DeviceCapabilities application, string expected)
    {
        var bio = DeviceInfoFixtures.Create("5.7.0", FormFactor.UsbABiometricKeychain) with
        {
            UsbSupported = (DeviceCapabilities)F | application
        };
        var early = DeviceInfoFixtures.Create("5.1.2") with { SerialNumber = null, UsbSupported = (DeviceCapabilities)F | application };

        Assert.Equal(expected, YubiKey5NameFormatter.Format(bio, bio.FirmwareVersion));
        Assert.Equal("YubiKey 5A", YubiKey5NameFormatter.Format(early, early.FirmwareVersion));
    }
}