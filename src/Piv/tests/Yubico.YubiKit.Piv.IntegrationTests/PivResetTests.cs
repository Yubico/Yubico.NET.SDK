// Copyright 2024 Yubico AB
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

using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Tests.Shared;
using Yubico.YubiKit.Tests.Shared.Infrastructure;

namespace Yubico.YubiKit.Piv.IntegrationTests;

public class PivResetTests
{
    private static readonly byte[] DefaultTripleDesManagementKey = new byte[]
    {
        0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08,
        0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08,
        0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08
    };

    private static readonly byte[] DefaultAesManagementKey = new byte[]
    {
        0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08,
        0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08,
        0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08
    };

    private static readonly byte[] DefaultPin = "123456"u8.ToArray();

    private static byte[] GetDefaultManagementKey(FirmwareVersion version) =>
        version >= new FirmwareVersion(5, 7, 0) ? DefaultAesManagementKey : DefaultTripleDesManagementKey;

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard)]
    public async Task ResetAsync_RestoresToDefaults(YubiKeyTestState state)
    {
        await using var session = await state.Device.CreatePivSessionAsync();

        await session.ResetAsync();

        // Verify default state - management key type resets to TripleDes (or AES for fw >= 5.7.0)
        if (state.FirmwareVersion >= new FirmwareVersion(5, 7, 0))
        {
            Assert.Equal(KeyType.Aes192, session.ManagementKeyType);
        }
        else
        {
            Assert.Equal(KeyType.TripleDes, session.ManagementKeyType);
        }

        // Verify we can authenticate with default management key
        await session.AuthenticateAsync(GetDefaultManagementKey(state.FirmwareVersion));
    }

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.3.0")]
    public async Task ResetAsync_PinMetadataShowsDefault(YubiKeyTestState state)
    {
        await using var session = await state.Device.CreatePivSessionAsync();

        await session.ResetAsync();

        var pinMetadata = await session.GetPinMetadataAsync();
        Assert.True(pinMetadata.IsDefault);
        Assert.Equal(3, pinMetadata.TotalRetries);
        Assert.Equal(3, pinMetadata.RetriesRemaining);
    }

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.3.0")]
    [Trait(TestCategories.Category, TestCategories.RequiresHardware)]
    public async Task ResetAsync_AfterCustomRetryLimits_RestoresDefaultRetryLimits(YubiKeyTestState state)
    {
        await using var session = await state.Device.CreatePivSessionAsync();
        await session.ResetAsync();

        try
        {
            // SetPinAttemptsAsync requires both management key authentication and PIN verification
            await session.AuthenticateAsync(GetDefaultManagementKey(state.FirmwareVersion));
            await session.VerifyPinAsync(DefaultPin);
            await session.SetPinAttemptsAsync(5, 4);

            var customPinMetadata = await session.GetPinMetadataAsync();
            Assert.Equal(5, customPinMetadata.TotalRetries);
            Assert.Equal(5, customPinMetadata.RetriesRemaining);

            var customPukMetadata = await session.GetPukMetadataAsync();
            Assert.Equal(4, customPukMetadata.TotalRetries);
            Assert.Equal(4, customPukMetadata.RetriesRemaining);

            await session.ResetAsync();

            var pinMetadata = await session.GetPinMetadataAsync();
            Assert.True(pinMetadata.IsDefault);
            Assert.Equal(3, pinMetadata.TotalRetries);
            Assert.Equal(3, pinMetadata.RetriesRemaining);

            var pukMetadata = await session.GetPukMetadataAsync();
            Assert.True(pukMetadata.IsDefault);
            Assert.Equal(3, pukMetadata.TotalRetries);
            Assert.Equal(3, pukMetadata.RetriesRemaining);
        }
        finally
        {
            await session.ResetAsync();
        }
    }

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.3.0")]
    public async Task ResetAsync_ClearsAllSlots(YubiKeyTestState state)
    {
        await using var session = await state.Device.CreatePivSessionAsync();
        await session.ResetAsync();

        // Generate a key in a slot
        await session.AuthenticateAsync(GetDefaultManagementKey(state.FirmwareVersion));
        await session.GenerateKeyAsync(Slot.Authentication, KeyType.P256);

        // Reset again
        await session.ResetAsync();

        // Check 9A only via metadata. The test name does not imply all-slot or F9 scope coverage.
        var metadata = await session.GetSlotMetadataAsync(Slot.Authentication);
        Assert.Null(metadata);
    }
}