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

namespace Yubico.YubiKit.Management.UnitTests;

/// <summary>
///     Pins the SET DEVICE CONFIG data that <see cref="DeviceConfig" /> encodes. The representative ykman order
///     is pinned in <c>ManagementAuditReproTests.YESDK1634_GetBytes_EmitsTlvsInYkmanOrder</c>.
/// </summary>
public sealed class DeviceConfigEncodingTests
{
    [Fact]
    public void GetBytes_EmptyConfiguration_WritesOnlyAZeroLength()
    {
        var bytes = new DeviceConfig().GetBytes().ToArray();

        Assert.Equal(new byte[] { 0x00 }, bytes);
    }

    [Fact]
    public void GetBytes_RebootOnly_WritesAnEmptyRebootElement()
    {
        var bytes = new DeviceConfig().GetBytes(new SetDeviceConfigOptions { Reboot = true }).ToArray();

        Assert.Equal(new byte[] { 0x02, 0x0C, 0x00 }, bytes);
    }

    [Fact]
    public void GetBytes_BothLockCodes_WritesUnlockFirstAndNewLockAfterDeviceFlags()
    {
        var config = new DeviceConfig
        {
            DeviceFlags = DeviceFlags.TouchEject,
            IsNfcRestricted = false,
        };
        byte[] currentCode = Enumerable.Repeat((byte)0x11, 16).ToArray();
        byte[] newCode = Enumerable.Repeat((byte)0x22, 16).ToArray();

        var bytes = config.GetBytes(new SetDeviceConfigOptions
        {
            CurrentLockCode = currentCode,
            NewLockCode = newCode,
        }).ToArray();

        byte[] expectedBody =
        [
            0x0B, 0x10, .. currentCode, // unlock
            0x08, 0x01, 0x80, // flags: touch eject
            0x0A, 0x10, .. newCode, // new lock code
            0x17, 0x01, 0x00, // NFC restriction explicitly off
        ];
        Assert.Equal([(byte)expectedBody.Length, .. expectedBody], bytes);
    }

    [Fact]
    public void GetBytes_EncodedElementsLongerThan255Bytes_ThrowsInvalidOperationException()
    {
        // SetDeviceConfigAsync rejects lock codes that are not 16 bytes; GetBytes itself only limits the total.
        var options = new SetDeviceConfigOptions { NewLockCode = new byte[254] };

        Assert.Throws<InvalidOperationException>(() => new DeviceConfig().GetBytes(options));
    }

    [Fact]
    public void GetBytes_EncodedElementsOf255Bytes_FillsTheOneByteLength()
    {
        // 0x0A 0x81 0xFC + 252 value bytes = 255 bytes.
        var options = new SetDeviceConfigOptions { NewLockCode = new byte[252] };

        var bytes = new DeviceConfig().GetBytes(options).ToArray();

        Assert.Equal(256, bytes.Length);
        Assert.Equal(new byte[] { 0xFF, 0x0A, 0x81, 0xFC }, bytes[..4]);
    }
}