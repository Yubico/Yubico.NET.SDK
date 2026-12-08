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

public class YubiKey6AndLaterNameFormatterTests
{
    private const int M = DeviceInfoFixtures.MultiProtocol;
    private const int F = DeviceInfoFixtures.FidoOnly;

    public static TheoryData<string, FormFactor, int?, int, bool, bool, bool, bool, string> StandardNameVectors
    {
        get
        {
            var cases = new TheoryData<string, FormFactor, int?, int, bool, bool, bool, bool, string>();
            void Add(string expected, string version = "6.0.0", FormFactor form = FormFactor.UsbAKeychain,
                int? serial = 123, int usb = M, bool nfc = false, bool sky = false, bool fips = false, bool pin = false) =>
                cases.Add(version, form, serial, usb, nfc, sky, fips, pin, expected);

            Add("YubiKey 6 (USB-C, NFC)", form: FormFactor.UsbCKeychain, nfc: true);
            Add("Security Key 6 (USB-C, NFC)", form: FormFactor.UsbCKeychain, serial: null, usb: F, nfc: true, sky: true);
            Add("YubiKey 6 (USB-C, Bio, FIPS)", form: FormFactor.UsbCBiometricKeychain, fips: true);
            Add("YubiKey 7 (USB-A)", "7.0.0");
            Add("YubiKey 6", form: FormFactor.Unknown);
            Add("YubiKey 6 (USB-A)");
            Add("YubiKey 255 (USB-C)", "255.0.0", FormFactor.UsbCKeychain);

            // Every connector, Nano and Bio, and NFC on every form factor.
            Add("YubiKey 6 (USB-A, Nano, NFC)", form: FormFactor.UsbANano, nfc: true);
            Add("YubiKey 6 (USB-C, Nano, NFC)", form: FormFactor.UsbCNano, nfc: true);
            Add("YubiKey 6 (USB-C and Lightning, NFC)", form: FormFactor.UsbCLightning, nfc: true);
            Add("YubiKey 6 (USB-A, Bio)", form: FormFactor.UsbABiometricKeychain);
            Add("YubiKey 6 (NFC, FIPS)", form: (FormFactor)15, nfc: true, fips: true);

            // Edition names are never added.
            Add("YubiKey 6 (USB-C)", form: FormFactor.UsbCKeychain, pin: true);
            Add("Security Key 6 (USB-C)", form: FormFactor.UsbCKeychain, serial: 123456, usb: F, sky: true);
            Add("YubiKey 6 (USB-C, Bio)", form: FormFactor.UsbCBiometricKeychain, usb: F);
            Add("YubiKey 6 (USB-A, Bio)", form: FormFactor.UsbABiometricKeychain, usb: M);
            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(StandardNameVectors))]
    public void Format_WhenNoNameIsReported_ReturnsStandardNameWithoutChangingMetadata(
        string version, FormFactor form, int? serial, int usb, bool nfc, bool sky, bool fips, bool pin, string expected)
    {
        var info = DeviceInfoFixtures.CreateVector(version, form, serial, usb, nfc, sky, fips, pin);
        var saved = info;

        Assert.Equal(expected, YubiKey6AndLaterNameFormatter.Format(info, info.FirmwareVersion));
        Assert.Equal(expected, DeviceNameFormatter.Format(info));
        Assert.Equal(saved, info);
    }

    [Fact]
    public void Format_WhenNfcSupportedTagIsPresentButZero_IncludesNfc()
    {
        var info = DeviceInfoFixtures.Create("6.0.0", FormFactor.UsbCKeychain) with { HasNfcSupportedTag = true };

        Assert.Equal("YubiKey 6 (USB-C, NFC)", YubiKey6AndLaterNameFormatter.Format(info, info.FirmwareVersion));
    }

    [Theory]
    [InlineData("Beta YubiKey PQC C NFC")]
    [InlineData(" [Ключ] e\u0301 😀 ")]
    [InlineData("  ")]
    public void Format_WhenNameIsReported_ReturnsItUnchanged(string name)
    {
        var info = DeviceInfoFixtures.Create("6.0.0", FormFactor.UsbCKeychain) with
        {
            Name = name,
            IsSky = true,
            IsFips = true,
            HasPinComplexity = true
        };

        Assert.Equal(name, YubiKey6AndLaterNameFormatter.Format(info, info.FirmwareVersion));
    }

    [Fact]
    public void Format_WhenReportedNameIsEmpty_ReturnsStandardName()
    {
        var info = DeviceInfoFixtures.Create("6.0.0", FormFactor.UsbCKeychain) with { Name = "" };

        Assert.Equal("YubiKey 6 (USB-C)", YubiKey6AndLaterNameFormatter.Format(info, info.FirmwareVersion));
    }
}