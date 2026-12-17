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

using System.Reflection;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Piv.DataObjects;
using Yubico.YubiKit.Tests.Shared;

namespace Yubico.YubiKit.Piv.UnitTests.DataObjects;

/// <summary>
/// Golden-vector round-trip tests for typed PIV data objects (ISC-18..21), plus proof that typed
/// read/write operations produce the same bytes as the raw GetObjectAsync/PutObjectAsync helpers
/// (ISC-22, ISC-22.1).
/// </summary>
public class PivDataObjectsTests
{
    private static readonly byte[] FixedFascNumber =
    [
        0xd4, 0xe7, 0x39, 0xda, 0x73, 0x9c, 0xed, 0x39, 0xce, 0x73, 0x9d, 0x83, 0x68, 0x58, 0x21, 0x08,
        0x42, 0x10, 0x84, 0x21, 0xc8, 0x42, 0x10, 0xc3, 0xeb
    ];

    private static readonly byte[] Guid16 =
        [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F, 0x10];

    // === CHUID (ISC-18) ===

    private static byte[] ChuidGoldenVector() =>
    [
        0x30, 0x19, .. FixedFascNumber,
        0x34, 0x10, .. Guid16,
        0x35, 0x08, .. "20300101"u8.ToArray(),
        0x3E, 0x00,
        0xFE, 0x00
    ];

    [Fact]
    public void Chuid_TryDecode_GoldenVector_ProducesExpectedFields()
    {
        Assert.True(CardholderUniqueId.TryDecode(ChuidGoldenVector(), out var chuid));

        Assert.False(chuid.IsEmpty);
        Assert.Equal(FixedFascNumber, chuid.FascNumber.ToArray());
        Assert.Equal(Guid16, chuid.GuidValue.ToArray());
        Assert.Equal(new DateOnly(2030, 1, 1), chuid.ExpirationDate);
    }

    [Fact]
    public void Chuid_Encode_RoundTripsGoldenVectorExactly()
    {
        var golden = ChuidGoldenVector();
        Assert.True(CardholderUniqueId.TryDecode(golden, out var chuid));

        Assert.Equal(golden, chuid.Encode().ToArray());
    }

    [Fact]
    public void Chuid_TryDecode_Empty_ReturnsEmptyInstance()
    {
        Assert.True(CardholderUniqueId.TryDecode(ReadOnlyMemory<byte>.Empty, out var chuid));
        Assert.True(chuid.IsEmpty);
        Assert.Equal(ReadOnlyMemory<byte>.Empty.ToArray(), chuid.Encode().ToArray());
    }

    [Fact]
    public void Chuid_TryDecode_WrongFascNumber_Fails()
    {
        var bad = ChuidGoldenVector();
        bad[2] ^= 0xFF; // corrupt first FASC-N byte
        Assert.False(CardholderUniqueId.TryDecode(bad, out var chuid));
        Assert.True(chuid.IsEmpty);
    }

    [Fact]
    public void Chuid_Create_WrongGuidLength_Throws()
    {
        Assert.Throws<ArgumentException>(() => CardholderUniqueId.Create(new byte[15]));
    }

    // === CCC (ISC-19) ===

    private static readonly byte[] CardId14 =
        [0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0xA7, 0xA8, 0xA9, 0xAA, 0xAB, 0xAC, 0xAD, 0xAE];

    private static byte[] CccGoldenVector() =>
    [
        0xF0, 0x15, 0xA0, 0x00, 0x00, 0x01, 0x16, 0xFF, 0x02, .. CardId14,
        0xF1, 0x01, 0x21,
        0xF2, 0x01, 0x21,
        0xF3, 0x00,
        0xF4, 0x01, 0x00,
        0xF5, 0x01, 0x10,
        0xF6, 0x00,
        0xF7, 0x00,
        0xFA, 0x00,
        0xFB, 0x00,
        0xFC, 0x00,
        0xFD, 0x00,
        0xFE, 0x00
    ];

    [Fact]
    public void Ccc_TryDecode_GoldenVector_ProducesExpectedFields()
    {
        Assert.True(CardCapabilityContainer.TryDecode(CccGoldenVector(), out var ccc));

        Assert.False(ccc.IsEmpty);
        Assert.Equal(CardId14, ccc.CardIdentifier.ToArray());
        Assert.Equal([0xA0, 0x00, 0x00, 0x01, 0x16, 0xFF, 0x02], ccc.ApplicationIdentifier.ToArray());
        Assert.Equal(0x21, ccc.ContainerVersionNumber);
        Assert.Equal(0x21, ccc.GrammarVersionNumber);
        Assert.Equal(0x00, ccc.Pkcs15Version);
        Assert.Equal(0x10, ccc.DataModelNumber);
    }

    [Fact]
    public void Ccc_Encode_RoundTripsGoldenVectorExactly()
    {
        var golden = CccGoldenVector();
        Assert.True(CardCapabilityContainer.TryDecode(golden, out var ccc));

        Assert.Equal(golden, ccc.Encode().ToArray());
    }

    [Fact]
    public void Ccc_TryDecode_WrongApplicationIdentifier_Fails()
    {
        var bad = CccGoldenVector();
        bad[2] = 0xFF; // corrupt GSC-RID byte inside the fixed AID
        Assert.False(CardCapabilityContainer.TryDecode(bad, out var ccc));
        Assert.True(ccc.IsEmpty);
    }

    [Fact]
    public void Ccc_Create_WrongCardIdLength_Throws()
    {
        Assert.Throws<ArgumentException>(() => CardCapabilityContainer.Create(new byte[13]));
    }

    // === AdminData (ISC-20) ===

    private static readonly byte[] Salt16 =
        [0xB1, 0xB2, 0xB3, 0xB4, 0xB5, 0xB6, 0xB7, 0xB8, 0xB9, 0xBA, 0xBB, 0xBC, 0xBD, 0xBE, 0xBF, 0xC0];

    [Fact]
    public void AdminData_TryDecode_BitFieldOnly_GoldenVector_ProducesExpectedFields()
    {
        // 80 03 [81 01 03] -- PukBlocked (bit 0) and PinProtected (bit 1) both set, no salt/date.
        byte[] golden = [0x80, 0x03, 0x81, 0x01, 0x03];

        Assert.True(AdminData.TryDecode(golden, out var adminData));

        Assert.False(adminData.IsEmpty);
        Assert.True(adminData.IsPukBlocked);
        Assert.True(adminData.IsPinProtected);
        Assert.Null(adminData.Salt);
        Assert.Null(adminData.PinLastUpdated);
    }

    [Fact]
    public void AdminData_Encode_BitFieldOnly_RoundTripsGoldenVectorExactly()
    {
        byte[] golden = [0x80, 0x03, 0x81, 0x01, 0x03];
        Assert.True(AdminData.TryDecode(golden, out var adminData));

        Assert.Equal(golden, adminData.Encode().ToArray());
    }

    [Fact]
    public void AdminData_WithSalt_RoundTripsExactly()
    {
        var adminData = AdminData.Create(isPukBlocked: true, isPinProtected: false, salt: Salt16);

        var encoded = adminData.Encode().ToArray();

        // 80 15 [81 01 01] [82 10 <16-byte salt>]
        byte[] expected = [0x80, 0x15, 0x81, 0x01, 0x01, 0x82, 0x10, .. Salt16];
        Assert.Equal(expected, encoded);

        Assert.True(AdminData.TryDecode(encoded, out var decoded));
        Assert.True(decoded.IsPukBlocked);
        Assert.False(decoded.IsPinProtected);
        Assert.Equal(Salt16, decoded.Salt!.Value.ToArray());
    }

    [Theory]
    [InlineData(0x04030201, "8009810100830401020304")]
    [InlineData(0x030201, "80088101008303010203")]
    public void AdminData_WithPinLastUpdated_RoundTripsV1LittleEndianWireBytes(long seconds, string expected)
    {
        var updated = DateTimeOffset.FromUnixTimeSeconds(seconds);
        var adminData = AdminData.Create(isPukBlocked: false, isPinProtected: false, pinLastUpdated: updated);

        var encoded = adminData.Encode();
        Assert.Equal(expected, Convert.ToHexString(encoded.Span));
        Assert.True(AdminData.TryDecode(Convert.FromHexString(expected), out var decoded));

        Assert.Equal(updated, decoded.PinLastUpdated);
    }

    [Fact]
    public void AdminData_TryDecode_Empty_ReturnsEmptyInstance()
    {
        Assert.True(AdminData.TryDecode(ReadOnlyMemory<byte>.Empty, out var adminData));
        Assert.True(adminData.IsEmpty);
    }

    [Fact]
    public void AdminData_TryDecode_WrongOuterTag_Fails()
    {
        byte[] bad = [0x81, 0x03, 0x81, 0x01, 0x03];
        Assert.False(AdminData.TryDecode(bad, out var adminData));
        Assert.True(adminData.IsEmpty);
    }

    [Theory]
    [InlineData("80")]          // length missing
    [InlineData("8004810103")]  // value shorter than its length
    [InlineData("80028180")]    // indefinite length inside the 80 element
    public void TypedObjects_TryDecode_MalformedTlv_ReturnsFalse(string hex)
    {
        byte[] malformed = Convert.FromHexString(hex);

        Assert.False(AdminData.TryDecode(malformed, out var adminData));
        Assert.True(adminData.IsEmpty);
        Assert.False(CardCapabilityContainer.TryDecode(malformed, out var ccc));
        Assert.True(ccc.IsEmpty);
        Assert.False(CardholderUniqueId.TryDecode(malformed, out var chuid));
        Assert.True(chuid.IsEmpty);
        Assert.False(KeyHistory.TryDecode(malformed, out var keyHistory));
        Assert.True(keyHistory.IsEmpty);
    }

    [Fact]
    public void AdminData_Decode_MalformedTlv_ThrowsBadResponseWithTlvError()
    {
        var exception = Assert.Throws<BadResponseException>(() => AdminData.Decode([0x80, 0x03, 0x81, 0x01]));

        Assert.IsType<FormatException>(exception.InnerException);
    }

    [Fact]
    public void AdminData_Create_WrongSaltLength_Throws()
    {
        Assert.Throws<ArgumentException>(() => AdminData.Create(false, false, new byte[10]));
    }

    [Fact]
    public void AdminData_TryDecode_DuplicateBitFieldTag_Fails()
    {
        // 80 06 [81 01 03] [81 01 00] -- BitFieldTag appears twice. v1 rejects duplicate elements
        // (see AdminData.ReadBitField's elementsRead XOR check); a lookup by tag that allows repeats
        // would silently keep only the last occurrence, which is a strictness regression.
        byte[] duplicateBitField = [0x80, 0x06, 0x81, 0x01, 0x03, 0x81, 0x01, 0x00];

        Assert.False(AdminData.TryDecode(duplicateBitField, out var adminData));
        Assert.True(adminData.IsEmpty);
    }

    [Fact]
    public void AdminData_TryDecode_DuplicateSaltTag_Fails()
    {
        byte[] duplicateSalt =
        [
            0x80, 0x24, // 2 x (82 10 <16-byte salt>) = 36 (0x24) bytes
            0x82, 0x10, .. Salt16,
            0x82, 0x10, .. Salt16
        ];

        Assert.False(AdminData.TryDecode(duplicateSalt, out var adminData));
        Assert.True(adminData.IsEmpty);
    }

    [Fact]
    public void AdminData_TryDecode_UnrecognizedTopLevelTag_Fails()
    {
        // 80 05 [81 01 03] [84 00] -- tag 0x84 is not one of the three ADMIN DATA elements (bit
        // field/salt/date). v1's TryDecode has a `_ => false` default case for unknown tags.
        byte[] unrecognizedTag = [0x80, 0x05, 0x81, 0x01, 0x03, 0x84, 0x00];

        Assert.False(AdminData.TryDecode(unrecognizedTag, out var adminData));
        Assert.True(adminData.IsEmpty);
    }

    // === KeyHistory (ISC-21) ===

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void KeyHistory_TryDecode_NoUrl_GoldenVector_ProducesExpectedFields(byte onCard)
    {
        byte[] golden = [0xC1, 0x01, onCard, 0xC2, 0x01, 0x00, 0xFE, 0x00];

        Assert.True(KeyHistory.TryDecode(golden, out var keyHistory));

        Assert.False(keyHistory.IsEmpty);
        Assert.Equal(onCard, keyHistory.OnCardCertificates);
        Assert.Equal(0, keyHistory.OffCardCertificates);
        Assert.Null(keyHistory.OffCardCertificateUrl);
    }

    [Fact]
    public void KeyHistory_Encode_NoUrl_RoundTripsGoldenVectorExactly()
    {
        byte[] golden = [0xC1, 0x01, 0x02, 0xC2, 0x01, 0x00, 0xFE, 0x00];
        Assert.True(KeyHistory.TryDecode(golden, out var keyHistory));

        Assert.Equal(golden, keyHistory.Encode().ToArray());
    }

    [Fact]
    public void KeyHistory_WithUrl_RoundTripsExactly()
    {
        var url = new Uri("http://example.com/" + new string('a', 64));
        var keyHistory = KeyHistory.Create(1, 2, url);

        var encoded = keyHistory.Encode();
        Assert.True(KeyHistory.TryDecode(encoded, out var decoded));

        Assert.Equal(1, decoded.OnCardCertificates);
        Assert.Equal(2, decoded.OffCardCertificates);
        Assert.Equal(url, decoded.OffCardCertificateUrl);
    }

    [Fact]
    public void KeyHistory_TryDecode_Empty_ReturnsEmptyInstance()
    {
        Assert.True(KeyHistory.TryDecode(ReadOnlyMemory<byte>.Empty, out var keyHistory));
        Assert.True(keyHistory.IsEmpty);
    }

    [Fact]
    public void KeyHistory_Create_UrlTooLong_Throws()
    {
        string longUrl = "http://" + new string('a', 55) + ".example/" + new string('a', 64);
        Assert.Throws<ArgumentException>(() => KeyHistory.Create(0, 1, new Uri(longUrl)));
    }

    [Theory]
    [InlineData("C10100C20101FE00")] // Off-card certificates require F3.
    [InlineData("C10110C20105FE00")] // Total exceeds twenty.
    [InlineData("C10100C20100F300FE00")] // Both counts zero; F3 must be absent.
    [InlineData("C10100C20101F30178FE00")] // Invalid URL.
    public void KeyHistory_TryDecode_RejectsInvalidProvisioningProfile(string raw)
    {
        Assert.False(KeyHistory.TryDecode(Convert.FromHexString(raw), out var value));
        Assert.True(value.IsEmpty);
    }

    [Theory]
    [InlineData("cert-host.example", true)]
    [InlineData("cert_host.example", false)]
    [InlineData("cert-.example", false)]
    [InlineData("-cert.example", false)]
    [InlineData("cert..example", false)]
    [InlineData("cert.example.", true)]
    [InlineData("cert.example..", false)]
    public void KeyHistory_ReadsOnlyAsciiDnsLabelsInProfileUrl(string host, bool accepted)
    {
        byte[] url = System.Text.Encoding.ASCII.GetBytes($"http://{host}/{new string('a', 64)}");
        byte[] raw = [0xC1, 0x01, 0, 0xC2, 0x01, 1, 0xF3, (byte)url.Length, .. url, 0xFE, 0];
        Assert.Equal(accepted, KeyHistory.TryDecode(raw, out var value));
        if (accepted)
            Assert.Equal(raw, value.Encode().ToArray());
    }

    // === Malformed and unexpected encodings ===

    [Fact]
    public void Chuid_TryDecode_TruncatedOrExtended_Fails()
    {
        byte[] golden = ChuidGoldenVector();

        Assert.False(CardholderUniqueId.TryDecode(golden[..^1], out var truncated));
        Assert.True(truncated.IsEmpty);
        Assert.False(CardholderUniqueId.TryDecode((byte[])[.. golden, 0xFE, 0x00], out _));
        Assert.False(CardholderUniqueId.TryDecode((byte[])[.. golden, 0x00], out _));
    }

    [Fact]
    public void Ccc_TryDecode_TruncatedOrExtended_Fails()
    {
        byte[] golden = CccGoldenVector();

        Assert.False(CardCapabilityContainer.TryDecode(golden[..^1], out var truncated));
        Assert.True(truncated.IsEmpty);
        Assert.False(CardCapabilityContainer.TryDecode((byte[])[.. golden, 0xFE, 0x00], out _));
    }

    [Fact]
    public void Ccc_TryDecode_FieldsOutOfOrder_Fails()
    {
        byte[] golden = CccGoldenVector();
        // Swap F1 01 21 and F2 01 21 by renaming the tags.
        byte[] swapped = (byte[])golden.Clone();
        int f1 = Array.IndexOf(swapped, (byte)0xF1);
        swapped[f1] = 0xF2;
        swapped[f1 + 3] = 0xF1;

        Assert.False(CardCapabilityContainer.TryDecode(swapped, out _));
    }

    [Theory]
    [InlineData("8003810103", true)]
    [InlineData("8000", true)]
    [InlineData("80038101038400", true)]   // bytes after the 80 element are not read
    [InlineData("80038101", false)]        // 80 longer than the data
    [InlineData("80", false)]              // length missing
    [InlineData("80038102030000", false)]  // bit field longer than the wrapper
    [InlineData("8006810103810100", false)] // repeated bit field
    [InlineData("800D8101008308FFFFFFFFFFFFFF7F", false)] // date outside DateTimeOffset
    public void AdminData_TryDecode_ReportsMalformedWrapper(string hex, bool expected)
    {
        Assert.Equal(expected, AdminData.TryDecode(Convert.FromHexString(hex), out var adminData));
        Assert.Equal(!expected, adminData.IsEmpty);
    }

    [Theory]
    [InlineData("C10100C20100FE00", true)]
    [InlineData("C10100C20100FE", false)]          // length missing
    [InlineData("C10100C20100FE00FE00", false)]    // element after FE
    [InlineData("C10100C20100", false)]            // FE missing
    [InlineData("C20100C10100FE00", false)]        // fields out of order
    [InlineData("C1020000C20100FE00", false)]      // on-card count two bytes
    public void KeyHistory_TryDecode_ReportsMalformedObject(string hex, bool expected)
    {
        Assert.Equal(expected, KeyHistory.TryDecode(Convert.FromHexString(hex), out var keyHistory));
        Assert.Equal(!expected, keyHistory.IsEmpty);
    }

    [Fact]
    public async Task GetKeyHistoryAsync_MalformedObject_ThrowsBadResponseException()
    {
        byte[] malformed = [0xC1, 0x01, 0x02, 0xC2, 0x01];
        var connection = CreateInitializedConnection([0x53, (byte)malformed.Length, .. malformed, 0x90, 0x00]);
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);

        var error = await Assert.ThrowsAsync<Yubico.YubiKit.Core.BadResponseException>(() =>
            session.GetKeyHistoryAsync(TestContext.Current.CancellationToken));
        Assert.Contains("Key History", error.Message, StringComparison.Ordinal);
        Assert.IsType<FormatException>(error.InnerException);
    }

    [Fact]
    public async Task SetCardCapabilityContainerAsync_SendsEncodedObject()
    {
        var golden = CccGoldenVector();
        Assert.True(CardCapabilityContainer.TryDecode(golden, out var ccc));
        var connection = CreateInitializedConnection([0x90, 0x00]);
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        MarkAuthenticated(session);

        await session.SetCardCapabilityContainerAsync(ccc, TestContext.Current.CancellationToken);

        byte[] command = connection.TransmittedCommands[^1];
        byte[] expectedData = [0x5C, 0x03, 0x5F, 0xC1, 0x07, 0x53, (byte)golden.Length, .. golden];
        Assert.Equal(Convert.ToHexString(expectedData), Convert.ToHexString(command.AsSpan(5, expectedData.Length)));
    }

    [Fact]
    public async Task SetAdminDataAsync_Empty_DeletesObject()
    {
        var connection = CreateInitializedConnection([0x90, 0x00]);
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        MarkAuthenticated(session);

        await session.SetAdminDataAsync(AdminData.Empty, TestContext.Current.CancellationToken);

        byte[] command = connection.TransmittedCommands[^1];
        Assert.Equal("5C035FFF005300", Convert.ToHexString(command.AsSpan(5, 7)));
    }

    // === ISC-22 / ISC-22.1: typed read/write match raw GetObjectAsync/PutObjectAsync ===

    [Fact]
    public async Task GetCardholderUniqueIdAsync_MatchesRawGetObjectAsync()
    {
        var golden = ChuidGoldenVector();
        var connection = CreateInitializedConnection([0x53, (byte)golden.Length, .. golden, 0x90, 0x00]);
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);

        var typed = await session.GetCardholderUniqueIdAsync(TestContext.Current.CancellationToken);

        Assert.Equal(golden, typed.Encode().ToArray());
    }

    [Fact]
    public async Task GetObjectAsync_AfterDisposal_ThrowsObjectDisposedExceptionWithoutTransmitting()
    {
        var connection = CreateInitializedConnection();
        var session = await PivSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);
        await session.DisposeAsync();
        int transmissionsBeforeOperation = connection.TransmittedCommands.Count;

        var exception = await Assert.ThrowsAsync<ObjectDisposedException>(
            () => session.GetObjectAsync(DataObject.Chuid, TestContext.Current.CancellationToken));

        Assert.Equal(typeof(PivSession).FullName, exception.ObjectName);
        Assert.Equal(transmissionsBeforeOperation, connection.TransmittedCommands.Count);
    }

    [Fact]
    public async Task SetCardholderUniqueIdAsync_TransmitsSameDataAsRawPutObjectAsync()
    {
        var golden = ChuidGoldenVector();
        Assert.True(CardholderUniqueId.TryDecode(golden, out var chuid));

        var typedConnection = CreateInitializedConnection([0x90, 0x00]);
        await using var typedSession = await PivSession.CreateAsync(typedConnection, cancellationToken: TestContext.Current.CancellationToken);
        MarkAuthenticated(typedSession);
        await typedSession.SetCardholderUniqueIdAsync(chuid, TestContext.Current.CancellationToken);

        var rawConnection = CreateInitializedConnection([0x90, 0x00]);
        await using var rawSession = await PivSession.CreateAsync(rawConnection, cancellationToken: TestContext.Current.CancellationToken);
        MarkAuthenticated(rawSession);
        await rawSession.PutObjectAsync(DataObject.Chuid, golden, TestContext.Current.CancellationToken);

        Assert.Equal(rawConnection.TransmittedCommands[^1], typedConnection.TransmittedCommands[^1]);
    }

    [Fact]
    public async Task GetAdminDataAsync_MatchesRawGetObjectAsync()
    {
        byte[] golden = [0x80, 0x03, 0x81, 0x01, 0x03];
        var connection = CreateInitializedConnection([0x53, (byte)golden.Length, .. golden, 0x90, 0x00]);
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);

        var typed = await session.GetAdminDataAsync(TestContext.Current.CancellationToken);

        Assert.Equal(golden, typed.Encode().ToArray());
    }

    [Fact]
    public async Task GetKeyHistoryAsync_MatchesRawGetObjectAsync()
    {
        byte[] golden = [0xC1, 0x01, 0x02, 0xC2, 0x01, 0x00, 0xFE, 0x00];
        var connection = CreateInitializedConnection([0x53, (byte)golden.Length, .. golden, 0x90, 0x00]);
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);

        var typed = await session.GetKeyHistoryAsync(TestContext.Current.CancellationToken);

        Assert.Equal(golden, typed.Encode().ToArray());
    }

    [Fact]
    public async Task GetCardCapabilityContainerAsync_MatchesRawGetObjectAsync()
    {
        var golden = CccGoldenVector();
        var connection = CreateInitializedConnection([0x53, (byte)golden.Length, .. golden, 0x90, 0x00]);
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);

        var typed = await session.GetCardCapabilityContainerAsync(TestContext.Current.CancellationToken);

        Assert.Equal(golden, typed.Encode().ToArray());
    }

    // === Shared session-initialization scaffolding (mirrors PivSessionTests) ===

    private static RecordingSmartCardConnection CreateInitializedConnection(params byte[][] trailingResponses) =>
        new([OkResponse(), VersionResponse(), ManagementKeyMetadataResponse(), .. trailingResponses]);

    private static void MarkAuthenticated(PivSession session) =>
        typeof(PivSession)
            .GetField("_isAuthenticated", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(session, true);

    private static byte[] OkResponse() => [0x90, 0x00];

    private static byte[] VersionResponse() => [0x00, 0x00, 0x01, 0x90, 0x00];

    private static byte[] ManagementKeyMetadataResponse() =>
    [
        0x01, 0x01, 0x03,
        0x02, 0x02, 0x00, (byte)TouchPolicy.Default,
        0x05, 0x01, 0x01,
        0x90, 0x00
    ];
}