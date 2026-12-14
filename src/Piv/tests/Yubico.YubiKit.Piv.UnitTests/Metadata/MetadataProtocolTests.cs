// Copyright 2026 Yubico AB
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Protocols;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Piv.Authentication;
using Yubico.YubiKit.Piv.Backends;
using Yubico.YubiKit.Piv.Metadata;
using Yubico.YubiKit.Tests.Shared;

namespace Yubico.YubiKit.Piv.UnitTests.Metadata;

public class MetadataProtocolTests
{
    [Fact]
    public async Task BlockPukAsync_UnexpectedStatus_ThrowsApduException()
    {
        var (backend, connection) = CreateBackend([0x6A, 0x80]);

        var exception = await Assert.ThrowsAsync<ApduException>(() => AuthenticationProtocol.BlockPukAsync(
            backend,

            TestContext.Current.CancellationToken));

        Assert.True(exception.StatusWord == 0x6A80);
        Assert.Single(connection.TransmittedCommands);
    }

    [Fact]
    public async Task BlockPukAsync_SuccessStatus_ThrowsInvalidOperationExceptionAndStops()
    {
        var (backend, connection) = CreateBackend([0x63, 0xC2], [0x90, 0x00], [0x63, 0xC0]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => AuthenticationProtocol.BlockPukAsync(
            backend, TestContext.Current.CancellationToken));

        Assert.Equal(2, connection.TransmittedCommands.Count);
    }

    [Fact]
    public async Task BlockPinAsync_SuccessStatus_ThrowsInvalidOperationExceptionAndStops()
    {
        var (backend, connection) = CreateBackend([0x63, 0xC2], [0x90, 0x00], [0x63, 0xC0]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => AuthenticationProtocol.BlockPinAsync(
            backend, 3, TestContext.Current.CancellationToken));

        Assert.Equal(2, connection.TransmittedCommands.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("000001")]
    [InlineData("0000000102")]
    public async Task GetSerialNumberAsync_WrongLength_ThrowsBadResponseException(string hex)
    {
        var backend = new ScriptedBackend([.. Hex(hex), 0x90, 0x00]);

        await Assert.ThrowsAsync<BadResponseException>(() =>
            MetadataProtocol.GetSerialNumberAsync(backend, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetPinMetadataAsync_EmptyResponse_ThrowsBadResponseException()
    {
        var backend = new ScriptedBackend([0x90, 0x00]);

        await Assert.ThrowsAsync<BadResponseException>(() =>
            MetadataProtocol.GetPinMetadataAsync(backend, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task BlockPukAsync_RetryStatusesUntilZero_CompletesAfterExactSequence()
    {
        var (backend, connection) = CreateBackend(
            [0x63, 0xC2],
            [0x63, 0xC1],
            [0x63, 0xC0]);

        await AuthenticationProtocol.BlockPukAsync(
            backend,

            TestContext.Current.CancellationToken);

        Assert.Equal(3, connection.TransmittedCommands.Count);
        Assert.All(connection.TransmittedCommands, command =>
        {
            Assert.Equal(0x2C, command[1]);
            Assert.Equal(0x80, command[3]);
        });
    }

    [Fact]
    public async Task BlockPukAsync_AlreadyBlocked_CompletesAfterOneCommand()
    {
        var (backend, connection) = CreateBackend([0x69, 0x83]);

        await AuthenticationProtocol.BlockPukAsync(
            backend,

            TestContext.Current.CancellationToken);

        Assert.Single(connection.TransmittedCommands);
    }

    [Theory]
    [InlineData("0501010602030 2", true, 3, 2)]
    [InlineData("06020502050100", false, 5, 2)]
    [InlineData("9F3301420501010602030 2", true, 3, 2)] // unknown two-byte tag is skipped
    [InlineData("050101060203020602050 1", true, 5, 1)] // repeated tag: the last one wins
    public async Task GetPinMetadataAsync_ReadsTaggedFields(string hex, bool isDefault, int total, int remaining)
    {
        var backend = new ScriptedBackend([.. Hex(hex), 0x90, 0x00]);

        var metadata = await MetadataProtocol.GetPinMetadataAsync(backend, TestContext.Current.CancellationToken);

        Assert.Equal(new PinMetadata(isDefault, total, remaining), metadata);
        var command = Assert.Single(backend.Commands);
        Assert.Equal(0xF7, command.Ins);
        Assert.Equal(0x80, command.P2);
    }

    [Theory]
    [InlineData("050101")]               // retries missing
    [InlineData("05010106010 3")]        // retries one byte
    [InlineData("050101060203")]         // retries value shorter than its length
    [InlineData("0501010602030 2 06")]   // length missing after a trailing tag
    [InlineData("0580010000")]           // indefinite length
    public async Task GetPukMetadataAsync_MalformedResponse_ThrowsBadResponseException(string hex)
    {
        var backend = new ScriptedBackend([.. Hex(hex), 0x90, 0x00]);

        await Assert.ThrowsAsync<BadResponseException>(() =>
            MetadataProtocol.GetPukMetadataAsync(backend, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("01010C02020002050100", KeyType.Aes256, false, TouchPolicy.Always)]
    [InlineData("0202000105010 1", KeyType.TripleDes, true, TouchPolicy.Never)]
    [InlineData("01010A0202000305010001010 8", KeyType.Aes128, false, TouchPolicy.Cached)] // repeated algorithm: last wins
    public async Task GetManagementKeyMetadataAsync_ReadsTaggedFields(
        string hex, KeyType keyType, bool isDefault, TouchPolicy touchPolicy)
    {
        byte[] raw = Hex(hex);
        var backend = new ScriptedBackend([.. raw, 0x90, 0x00]);

        var metadata = await MetadataProtocol.GetManagementKeyMetadataAsync(backend, TestContext.Current.CancellationToken);

        Assert.Equal(keyType, metadata.KeyType);
        Assert.Equal(isDefault, metadata.IsDefault);
        Assert.Equal(touchPolicy, metadata.TouchPolicy);
        Assert.Equal(raw, metadata.RawData.ToArray());
    }

    [Theory]
    [InlineData("01010C020200020501")]   // value shorter than its length
    [InlineData("01010C0202000205020001")] // default flag two bytes
    [InlineData("01010C")]               // policy and default flag missing
    public async Task GetManagementKeyMetadataAsync_MalformedResponse_ThrowsBadResponseException(string hex)
    {
        var backend = new ScriptedBackend([.. Hex(hex), 0x90, 0x00]);

        await Assert.ThrowsAsync<BadResponseException>(() =>
            MetadataProtocol.GetManagementKeyMetadataAsync(backend, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetSlotMetadataAsync_ReadsTaggedFieldsAndCopiesPublicKey()
    {
        byte[] publicKey = [0x86, 0x41, 0x04, .. Enumerable.Range(1, 64).Select(i => (byte)i)];
        byte[] raw = [0x01, 0x01, 0x11, 0x02, 0x02, 0x02, 0x03, 0x03, 0x01, 0x01, 0x04, 0x43, .. publicKey];
        byte[] response = [.. raw, 0x90, 0x00];
        var backend = new ScriptedBackend(response);

        var metadata = await MetadataProtocol.GetSlotMetadataAsync(backend, Slot.Signature, TestContext.Current.CancellationToken);

        Assert.NotNull(metadata);
        Assert.Equal(KeyType.P256, metadata.Value.KeyType);
        Assert.Equal(PinPolicy.Once, metadata.Value.PinPolicy);
        Assert.Equal(TouchPolicy.Cached, metadata.Value.TouchPolicy);
        Assert.True(metadata.Value.IsGenerated);
        Assert.Equal(publicKey, metadata.Value.RawPublicKey.ToArray());
        Assert.Equal(raw, metadata.Value.RawData.ToArray());

        Array.Clear(response);
        Assert.Equal(publicKey, metadata.Value.RawPublicKey.ToArray());
    }

    [Fact]
    public async Task GetSlotMetadataAsync_LongPublicKey_ReadsTwoByteLength()
    {
        byte[] publicKey = [0x81, 0x82, 0x01, 0x00, .. new byte[256], 0x82, 0x03, 0x01, 0x00, 0x01];
        byte[] raw = [0x01, 0x01, 0x07, 0x02, 0x02, 0x01, 0x01, 0x03, 0x01, 0x02, 0x04, 0x82, 0x01, 0x09, .. publicKey];
        var backend = new ScriptedBackend([.. raw, 0x90, 0x00]);

        var metadata = await MetadataProtocol.GetSlotMetadataAsync(backend, Slot.Authentication, TestContext.Current.CancellationToken);

        Assert.NotNull(metadata);
        Assert.Equal(KeyType.Rsa2048, metadata.Value.KeyType);
        Assert.False(metadata.Value.IsGenerated);
        Assert.Equal(publicKey, metadata.Value.RawPublicKey.ToArray());
    }

    [Theory]
    [InlineData("010111020202030301010443")] // public key shorter than its length
    [InlineData("01011102020203030101 04")]  // length missing
    public async Task GetSlotMetadataAsync_MalformedResponse_ThrowsBadResponseException(string hex)
    {
        var backend = new ScriptedBackend([.. Hex(hex), 0x90, 0x00]);

        var exception = await Assert.ThrowsAsync<BadResponseException>(() =>
            MetadataProtocol.GetSlotMetadataAsync(backend, Slot.Authentication, TestContext.Current.CancellationToken));
        Assert.IsType<FormatException>(exception.InnerException);
    }

    private static byte[] Hex(string hex) => Convert.FromHexString(hex.Replace(" ", ""));

    private static (IBackend Backend, RecordingSmartCardConnection Connection) CreateBackend(params byte[][] responses)
    {
        var connection = new RecordingSmartCardConnection(responses);
        var protocol = ProtocolFactory.Create(connection);
        return (new SmartCardBackend(protocol), connection);
    }
}