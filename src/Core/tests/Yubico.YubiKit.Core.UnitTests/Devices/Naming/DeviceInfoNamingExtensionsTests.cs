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

public class DeviceInfoNamingExtensionsTests
{
    private const DeviceCapabilities F = (DeviceCapabilities)DeviceInfoFixtures.FidoOnly;

    [Theory]
    [InlineData("4.2.4", null, 0x0003, 0x003F)]
    [InlineData("5.7.0", "4.2.4", 0x0003, 0x003F)]
    [InlineData("4.2.3", null, 0x0003, 0x0003)]
    [InlineData("5.7.0", null, 0x00010003, 0x0003)]
    public void NamingUsbCapabilities_WhenReportedFirmwareIs424_CorrectsAndKeepsLow16Bits(
        string firmware, string? namingBase, int usb, int expected)
    {
        var info = DeviceInfoFixtures.Create(firmware) with
        {
            UsbSupported = (DeviceCapabilities)usb,
            NamingBaseFirmwareVersion = namingBase is null ? null : FirmwareVersion.FromString(namingBase)
        };

        Assert.Equal((DeviceCapabilities)expected, info.NamingUsbCapabilities);
        Assert.Equal((DeviceCapabilities)usb, info.UsbSupported);
    }

    [Fact]
    public void NamingUsbCapabilities_WhenQualifierNames424_DoesNotCorrect()
    {
        using var fields = DeviceInfoFixtures.ParsedFields([5, 7, 0], [4, 2, 4], 0, usb: 0x0003);
        var info = DeviceInfo.CreateFromTlvs(fields, null);

        Assert.Equal((DeviceCapabilities)0x0003, info.NamingUsbCapabilities);
    }

    [Theory]
    [InlineData("5.7.0", (int)F, true)]
    [InlineData("5.7.0", (int)DeviceCapabilities.U2f, true)]
    [InlineData("5.7.0", (int)(F | DeviceCapabilities.Piv), false)]
    [InlineData("5.7.0", (int)(F | DeviceCapabilities.Otp), false)]
    [InlineData("5.7.0", 0, false)]
    [InlineData("4.2.4", (int)F, false)]
    public void IsFidoOnlyOverUsb_UsesCorrectedCapabilities(string firmware, int usb, bool expected)
    {
        var info = DeviceInfoFixtures.Create(firmware) with { UsbSupported = (DeviceCapabilities)usb };

        Assert.Equal(expected, info.IsFidoOnlyOverUsb);
    }

    [Theory]
    [InlineData(FormFactor.UsbABiometricKeychain, true, false)]
    [InlineData(FormFactor.UsbCBiometricKeychain, true, false)]
    [InlineData(FormFactor.UsbANano, false, true)]
    [InlineData(FormFactor.UsbCNano, false, true)]
    [InlineData(FormFactor.UsbAKeychain, false, false)]
    [InlineData(FormFactor.UsbCKeychain, false, false)]
    [InlineData(FormFactor.UsbCLightning, false, false)]
    [InlineData(FormFactor.Unknown, false, false)]
    public void IsBioAndIsNano_FollowFormFactor(FormFactor form, bool bio, bool nano)
    {
        var info = DeviceInfoFixtures.Create("5.7.0", form);

        Assert.Equal(bio, info.IsBio);
        Assert.Equal(nano, info.IsNano);
    }

    [Theory]
    [InlineData("5.2.7", null, (int)F, false, true)]
    [InlineData("5.2.8", null, (int)F, false, false)]
    [InlineData("5.1.0", 0, (int)F, false, true)]
    [InlineData("5.2.7", 123, (int)F, false, false)]
    [InlineData("5.2.7", null, (int)(F | DeviceCapabilities.Piv), false, false)]
    [InlineData("0.0.1", null, (int)F, false, true)]
    [InlineData("4.3.7", null, (int)F, false, true)]
    [InlineData("6.0.0", null, (int)F, false, false)]
    [InlineData("5.7.0", 123, (int)DeviceInfoFixtures.MultiProtocol, true, true)]
    [InlineData("6.0.0", 123, (int)DeviceInfoFixtures.MultiProtocol, true, true)]
    public void IsSecurityKey_FollowsFlagOrSerialLessFidoOnlyBefore528(
        string namingVersion, int? serial, int usb, bool sky, bool expected)
    {
        var version = FirmwareVersion.FromString(namingVersion) ?? throw new ArgumentException("Fixture version is invalid.");
        var info = DeviceInfoFixtures.Create(namingVersion) with
        {
            SerialNumber = serial,
            UsbSupported = (DeviceCapabilities)usb,
            IsSky = sky
        };

        Assert.Equal(expected, info.IsSecurityKey(version));
    }
}