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

using Yubico.YubiKit.Cli.Shared.Device;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;

namespace Yubico.YubiKit.Cli.Shared.UnitTests.Device;

public class ConnectionTypeFormatterTests
{
    [Fact]
    public void DeviceSelection_ConstructedWithoutName_ShowsPlaceholderWithoutReadingDeviceOrInfoName()
    {
        var device = new FakeYubiKey();
        var selection = new DeviceSelection(device, null, FormFactor.UsbCKeychain, "5.7.0", ConnectionType.SmartCard)
        {
            Info = DeviceInfo.CreateFromTlvs([], new FirmwareVersion(5, 7, 0)) with { Name = "Metadata name" }
        };

        Assert.Null(selection.DeviceName);
        Assert.Equal("YubiKey · SmartCard", selection.DisplayName);
        Assert.Equal(0, device.NameReads);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(123)]
    public void DeviceSelection_WithName_KeepsUnescapedNameWhenFormFactorOrInfoChanges(int? serial)
    {
        var device = new FakeYubiKey();
        const string name = "Security Key [blue]Ключ 😀[/]";
        var selection = new DeviceSelection(device, serial, FormFactor.UsbCKeychain, "5.7.0", ConnectionType.SmartCard | ConnectionType.HidFido)
        {
            DeviceName = name
        };
        var changed = selection with
        {
            FormFactor = FormFactor.UsbABiometricKeychain,
            Info = DeviceInfo.CreateFromTlvs([], new FirmwareVersion(5, 8, 0)) with { Name = "Different observation" }
        };

        Assert.Same(name, changed.DeviceName);
        Assert.Equal(serial.HasValue ? $"{name} · S/N {serial} · SmartCard, FIDO HID" : $"{name} · SmartCard, FIDO HID", changed.DisplayName);
        Assert.Equal(selection.DisplayName, changed.DisplayName);
        Assert.Equal(0, device.NameReads);
    }

    [Fact]
    public void Format_CombinedConnections_ReturnsJoinedTransportNames()
    {
        var value = ConnectionType.SmartCard | ConnectionType.HidFido | ConnectionType.HidOtp;

        Assert.Equal("SmartCard, FIDO HID, OTP HID", ConnectionTypeFormatter.Format(value));
    }

    [Theory]
    [InlineData("YubiKey 5 NFC - Enhanced PIN", 125, "YubiKey 5 NFC - Enhanced PIN · S/N 125 · SmartCard, FIDO HID, OTP HID")]
    [InlineData("YubiKey 5 NFC - Enhanced PIN", null, "YubiKey 5 NFC - Enhanced PIN · SmartCard, FIDO HID, OTP HID")]
    [InlineData(null, 125, "YubiKey · S/N 125 · SmartCard, FIDO HID, OTP HID")]
    [InlineData(null, null, "YubiKey · SmartCard, FIDO HID, OTP HID")]
    [InlineData("YubiKey 6 (USB-C, NFC)", 41088025, "YubiKey 6 (USB-C, NFC) · S/N 41088025 · SmartCard, FIDO HID, OTP HID")]
    public void DeviceSelection_DisplayName_JoinsPresentPartsWithMiddleDot(string? name, int? serial, string expected)
    {
        var selection = new DeviceSelection(new FakeYubiKey(), serial, FormFactor.UsbAKeychain, "5.8.0",
            ConnectionType.SmartCard | ConnectionType.HidFido | ConnectionType.HidOtp) { DeviceName = name };

        Assert.Equal(expected, selection.DisplayName);
    }

    [Fact]
    public void DeviceSelection_DisplayName_CombinedConnections_DoesNotSayUnknown()
    {
        var selection = new DeviceSelection(
            new FakeYubiKey(),
            123456,
            FormFactor.UsbAKeychain,
            "5.7.2",
            ConnectionType.SmartCard | ConnectionType.HidFido);

        Assert.Contains("SmartCard", selection.DisplayName);
        Assert.Contains("FIDO HID", selection.DisplayName);
        Assert.DoesNotContain("Unknown", selection.DisplayName);
    }

    private sealed class FakeYubiKey : IYubiKey
    {
        public string DeviceId => "fake";
        public ConnectionType AvailableConnections => ConnectionType.SmartCard | ConnectionType.HidFido;
        public int NameReads { get; private set; }
        public string? Name { get { NameReads++; return "Must not be inferred"; } }

        public Task<TConnection> ConnectAsync<TConnection>(CancellationToken cancellationToken = default)
            where TConnection : class, IConnection =>
            throw new NotSupportedException();
    }
}
