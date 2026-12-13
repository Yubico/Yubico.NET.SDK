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

using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Protocols;
using Yubico.YubiKit.Piv.Authentication;
using Yubico.YubiKit.Piv.Backends;
using Yubico.YubiKit.Tests.Shared;

namespace Yubico.YubiKit.Piv.UnitTests.Authentication;

/// <summary>
/// Protocol/vector and security tests for PIV PIN-only mode (ISC-14, 14.1, 15, 15.1, 16, 16.1, 16.2).
/// </summary>
public class PinOnlyProtocolTests
{
    private static IBackend CreateBackend(params byte[][] responses)
    {
        var connection = new RecordingSmartCardConnection(responses);
        var protocol = ProtocolFactory.Create(connection);
        return new SmartCardBackend(protocol);
    }

    private static (IBackend Backend, RecordingSmartCardConnection Connection) CreateBackendWithConnection(params byte[][] responses)
    {
        var connection = new RecordingSmartCardConnection(responses);
        var protocol = ProtocolFactory.Create(connection);
        return (new SmartCardBackend(protocol), connection);
    }

    [Fact]
    public async Task GetPinOnlyModeAsync_NoAdminData_ReturnsNone()
    {
        var backend = CreateBackend([0x6A, 0x82]); // File not found -> GetObjectAsync returns empty.

        var mode = await PinOnlyProtocol.GetPinOnlyModeAsync(backend, TestContext.Current.CancellationToken);

        Assert.Equal(PinOnlyMode.None, mode);
    }

    [Fact]
    public async Task GetPinOnlyModeAsync_PinProtectedBitWithOpaqueField_ReturnsPinProtected()
    {
        byte[] adminData = [0x80, 0x06, 0x84, 0x01, 0xAA, 0x81, 0x01, 0x02];
        var backend = CreateBackend([0x53, (byte)adminData.Length, .. adminData, 0x90, 0x00]);

        var mode = await PinOnlyProtocol.GetPinOnlyModeAsync(backend, TestContext.Current.CancellationToken);

        Assert.Equal(PinOnlyMode.PinProtected, mode);
    }

    [Fact]
    public async Task GetPinOnlyModeAsync_SaltPresent_ReturnsPinDerived()
    {
        byte[] salt = new byte[16];
        byte[] adminData = [0x80, 0x15, 0x81, 0x01, 0x00, 0x82, 0x10, .. salt];
        var backend = CreateBackend([0x53, (byte)adminData.Length, .. adminData, 0x90, 0x00]);

        var mode = await PinOnlyProtocol.GetPinOnlyModeAsync(backend, TestContext.Current.CancellationToken);

        Assert.Equal(PinOnlyMode.PinDerived, mode);
    }

    [Fact]
    public async Task GetPinOnlyModeAsync_MalformedAdminData_ReturnsBothUnavailable()
    {
        // Data present but does not decode as ADMIN DATA (wrong outer tag 0x7F instead of 0x80).
        byte[] malformed = [0x7F, 0x02, 0xAA, 0xBB];
        var backend = CreateBackend([0x53, (byte)malformed.Length, .. malformed, 0x90, 0x00]);

        var mode = await PinOnlyProtocol.GetPinOnlyModeAsync(backend, TestContext.Current.CancellationToken);

        Assert.Equal(PinOnlyMode.PinProtectedUnavailable | PinOnlyMode.PinDerivedUnavailable, mode);
    }

    [Theory]
    [InlineData("8800", false)]
    [InlineData("8900", true)]
    [InlineData("883489180102030405060708111213141516171821222324252627288918010203040506070811121314151617182122232425262728", true)]
    public async Task ReadPrintedForRecovery_DoesNotUseEmptyOrMalformedCandidate(string hex, bool malformed)
    {
        var backend = CreateBackend([.. Convert.FromHexString(hex), 0x90, 0x00]);
        using var metadata = await PinOnlyMetadata.ReadForRecoveryAsync(backend, DataObject.PrintedInformation,
            TestContext.Current.CancellationToken);
        if (malformed)
            Assert.Null(metadata);
        else
            Assert.True(Assert.IsType<PinOnlyMetadata>(metadata).StoredKey.IsEmpty);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(32)]
    public async Task StorePinProtectedManagementKeyAsync_SendsNestedKeyAndClearsCommandData(int keyLength)
    {
        byte[] key = Enumerable.Range(1, keyLength).Select(i => (byte)i).ToArray();
        var backend = new ScriptedBackend();

        await PinOnlyProtocol.StorePinProtectedManagementKeyAsync(backend, key, TestContext.Current.CancellationToken);

        var command = Assert.Single(backend.Commands);
        Assert.Equal(0xDB, command.Ins);
        byte[] expected =
        [
            0x5C, 0x03, 0x5F, 0xC1, 0x09,
            0x53, (byte)(keyLength + 4), 0x88, (byte)(keyLength + 2), 0x89, (byte)keyLength, .. key
        ];
        Assert.Equal(expected, backend.SentData[0]);
        Assert.True(System.Runtime.InteropServices.MemoryMarshal.TryGetArray(command.Data, out var segment));
        Assert.All(segment.Array!, b => Assert.Equal(0, b));
    }

    [Fact]
    public async Task PinOnlyMetadata_Encode_KeepsOriginalFieldEncodingsAndAppendsNewFields()
    {
        // 84 81 01 AA uses a longer-than-needed length; it must be written back unchanged.
        byte[] admin = Convert.FromHexString("800B" + "848101AA" + "810102" + "83020102");
        var backend = new ScriptedBackend([0x53, (byte)admin.Length, .. admin, 0x90, 0x00]);
        byte[] salt = Enumerable.Range(0xB0, 16).Select(i => (byte)i).ToArray();

        using var metadata = await PinOnlyMetadata.ReadAsync(backend, DataObject.AdminData, TestContext.Current.CancellationToken);
        metadata.SetSalt(salt);
        metadata.SetFlags(0x03);
        byte[] encoded = metadata.Encode();

        Assert.Equal("801D" + "848101AA" + "810103" + "83020102" + "8210" + Convert.ToHexString(salt), Convert.ToHexString(encoded));
    }

    [Fact]
    public async Task PinOnlyMetadata_Encode_LongContent_UsesLongFormLength()
    {
        byte[] opaque = new byte[200];
        byte[] admin = [0x80, 0x81, 0xCE, 0x84, 0x81, 0xC8, .. opaque, 0x81, 0x01, 0x02];
        var backend = new ScriptedBackend([0x53, 0x81, (byte)admin.Length, .. admin, 0x90, 0x00]);

        using var metadata = await PinOnlyMetadata.ReadAsync(backend, DataObject.AdminData, TestContext.Current.CancellationToken);
        metadata.SetFlags(0x00);

        Assert.Equal([0x80, 0x81, 0xCE, 0x84, 0x81, 0xC8, .. opaque, 0x81, 0x01, 0x00], metadata.Encode());
    }

    [Fact]
    public async Task PinOnlyMetadata_Encode_EmptyObjectWithNewField_WritesWrapper()
    {
        var backend = new ScriptedBackend([0x6A, 0x82]);
        byte[] key = Enumerable.Range(1, 24).Select(i => (byte)i).ToArray();

        using var metadata = await PinOnlyMetadata.ReadAsync(backend, DataObject.PrintedInformation, TestContext.Current.CancellationToken);
        metadata.SetStoredKey(key);

        Assert.Equal([0x88, 0x1A, 0x89, 0x18, .. key], metadata.Encode());
    }

    [Theory]
    [InlineData("53068004810501 02")]  // field longer than the wrapper
    [InlineData("530480038101")]       // field value shorter than its length
    [InlineData("53068003810102AA")]   // byte after the wrapper inside 53
    [InlineData("530480020000")]       // tag 00
    [InlineData("5303800181")]         // field length missing
    [InlineData("530480028180")]       // indefinite length
    [InlineData("5303810100")]         // wrong wrapper tag
    public async Task PinOnlyMetadata_MalformedObject_ThrowsBadResponseExceptionOrIsSkippedForRecovery(string hex)
    {
        byte[] response = [.. Convert.FromHexString(hex.Replace(" ", "")), 0x90, 0x00];

        await Assert.ThrowsAsync<BadResponseException>(() => PinOnlyMetadata.ReadAsync(
            new ScriptedBackend((byte[])response.Clone()), DataObject.AdminData, TestContext.Current.CancellationToken));
        using var recovered = await PinOnlyMetadata.ReadForRecoveryAsync(
            new ScriptedBackend((byte[])response.Clone()), DataObject.AdminData, TestContext.Current.CancellationToken);
        Assert.Null(recovered);
    }

    [Theory]
    [InlineData("5306800381")]     // 53 value shorter than its length
    [InlineData("530380018100")]   // byte after the 53 element
    public async Task PinOnlyMetadata_MalformedGetDataFraming_ThrowsBadResponseExceptionEvenForRecovery(string hex)
    {
        byte[] response = [.. Convert.FromHexString(hex), 0x90, 0x00];

        await Assert.ThrowsAsync<BadResponseException>(() => PinOnlyMetadata.ReadAsync(
            new ScriptedBackend((byte[])response.Clone()), DataObject.AdminData, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<BadResponseException>(() => PinOnlyMetadata.ReadForRecoveryAsync(
            new ScriptedBackend((byte[])response.Clone()), DataObject.AdminData, TestContext.Current.CancellationToken));
    }
}