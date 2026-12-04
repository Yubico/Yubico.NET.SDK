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

public class LegacyNameFormatterTests
{
    private const int M = DeviceInfoFixtures.MultiProtocol;
    private const int F = DeviceInfoFixtures.FidoOnly;

    public static TheoryData<string, FormFactor, int?, int, bool, bool, bool, bool, string> LegacyVectors
    {
        get
        {
            var cases = new TheoryData<string, FormFactor, int?, int, bool, bool, bool, bool, string>();
            void Add(string expected, string version, FormFactor form = FormFactor.UsbAKeychain,
                int? serial = 123, int usb = M, bool nfc = false, bool sky = false, bool fips = false, bool pin = false) =>
                cases.Add(version, form, serial, usb, nfc, sky, fips, pin, expected);

            // make_info fixtures from the Rust yubikit crate's device tests.
            Add("YubiKey NEO", "3.5.0", FormFactor.Unknown, usb: 0x21, nfc: true);
            Add("YubiKey 4", "4.3.7", serial: 456, usb: 0x31);
            Add("YubiKey FIPS (4 Series)", "4.4.5", serial: 789, usb: 0x11, fips: true);
            Add("YubiKey 5", "5.0.1", serial: 600, usb: 0x11); // Preview firmware gets the ordinary name.
            Add("Security Key by Yubico", "5.0.2", serial: null, usb: F);
            Add("FIDO U2F Security Key", "0.0.0", FormFactor.Unknown, null, 2, sky: true);

            // Preview firmware versions get the same names as release firmware; the SDK has no preview
            // designation. Other than Security Keys, 5.0.x firmware without reported text is "YubiKey 5".
            foreach (var patch in new[] { 0, 1, 2, 255 })
                Add("YubiKey 5", $"5.0.{patch}");
            Add("YubiKey 5", "5.0.2", FormFactor.UsbCKeychain, nfc: true, fips: true, pin: true);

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
            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(LegacyVectors))]
    public void Format_WhenFirmwareIsBelow51_ReturnsHistoricalNameWithoutChangingMetadata(
        string version, FormFactor form, int? serial, int usb, bool nfc, bool sky, bool fips, bool pin, string expected)
    {
        var info = DeviceInfoFixtures.CreateVector(version, form, serial, usb, nfc, sky, fips, pin);
        var saved = info;

        Assert.Equal(expected, LegacyNameFormatter.Format(info, info.FirmwareVersion));
        Assert.Equal(expected, DeviceNameFormatter.Format(info));
        Assert.Equal(saved, info);
        Assert.Equal((DeviceCapabilities)usb, info.UsbSupported);
        Assert.Equal(fips, info.IsFips);
        Assert.Equal(sky, info.IsSky);
    }
}