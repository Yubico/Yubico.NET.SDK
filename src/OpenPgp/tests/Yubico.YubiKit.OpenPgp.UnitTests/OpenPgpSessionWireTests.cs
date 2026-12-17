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

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Protocols.SmartCard.Scp;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Core.Transports.SmartCard;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.OpenPgp.Backend;
using Yubico.YubiKit.Tests.Shared;

namespace Yubico.YubiKit.OpenPgp.UnitTests;

[CollectionDefinition("GlobalLogging", DisableParallelization = true)]
public sealed class GlobalLoggingCollection;

[Collection("GlobalLogging")]
public sealed class OpenPgpSessionWireTests
{
    [Theory]
    [InlineData(5, false)]
    [InlineData(6, true)]
    public async Task Reset_CachedNeo_ChecksAppletFloorBeforeReadingOrBlockingPins(byte patch, bool supported)
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = new RecordingSmartCardConnection(OkResponse(), [1, 0, patch, 0x90, 0],
            ApplicationRelatedDataResponse(), [0x6A, 0x88]);
        await using var session = await OpenPgpSession.CreateWithDeviceInfoAsync(connection, null,
            () => default(DeviceInfo) with { FirmwareVersion = new FirmwareVersion(3, 4, 0) }, token);
        if (supported)
        {
            var error = await Assert.ThrowsAsync<ApduException>(() => session.ResetAsync(token));
            Assert.Equal((short)0x6A88, error.StatusWord);
            Assert.Equal(0xC4, LastCommand(connection)[3]);
        }
        else
        {
            await Assert.ThrowsAsync<NotSupportedException>(() => session.ResetAsync(token));
            Assert.Equal(3, connection.TransmittedCommands.Count);
        }
        Assert.DoesNotContain(connection.TransmittedCommands, command => command[1] == 0x20);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Initialize_ApplicationDataAcceptsLongFormBerButRejectsTrailingData(bool trailing)
    {
        var token = TestContext.Current.CancellationToken;
        var canonical = ApplicationRelatedDataResponse();
        Assert.Equal(0x81, canonical[1]);
        // BER permits a redundant leading zero in the definite length.
        byte[] wire = [0x6E, 0x82, 0, .. canonical.AsSpan(2, canonical.Length - 4),
            .. (trailing ? new byte[] { 0 } : []), 0x90, 0x00];
        using var connection = new RecordingSmartCardConnection(OkResponse(), VersionResponse(), wire, wire);
        if (trailing)
        {
            await Assert.ThrowsAsync<BadResponseException>(() => OpenPgpSession.CreateAsync(connection, cancellationToken: token));
        }
        else
        {
            await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);
            Assert.Equal(wire[..^2], (await session.GetApplicationRelatedDataAsync(token)).Raw.ToArray());
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ApplicationData_MalformedField_ThrowsBadResponseOnCreateAndRefresh(bool isAidShort)
    {
        var token = TestContext.Current.CancellationToken;
        // A 6-byte AID, or extended capabilities one byte short of the required 10.
        byte[] malformed = isAidShort
            ? ApplicationRelatedDataResponse(aid: [0xD2, 0x76, 0x00, 0x01, 0x24, 0x01])
            : ApplicationRelatedDataResponse(extendedCapabilities: [0x75, 0x00, 0x00, 0xFF, 0x04, 0x80, 0x00, 0xFF, 0x00]);

        using var createConnection = new RecordingSmartCardConnection(OkResponse(), VersionResponse(), malformed);
        var createError = await Assert.ThrowsAsync<BadResponseException>(() =>
            OpenPgpSession.CreateAsync(createConnection, cancellationToken: token));
        Assert.IsType<ArgumentException>(createError.InnerException);

        using var refreshConnection = CreateInitializedConnection(malformed);
        await using var session = await OpenPgpSession.CreateAsync(refreshConnection, cancellationToken: token);
        var refreshError = await Assert.ThrowsAsync<BadResponseException>(() =>
            session.GetApplicationRelatedDataAsync(token));
        Assert.IsType<ArgumentException>(refreshError.InnerException);
    }

    [Fact]
    public async Task GetPinStatusAsync_ShortPinStatus_ThrowsBadResponse()
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = CreateInitializedConnection([0x00, 0x7F, 0x7F, 0x7F, 0x03, 0x00, 0x90, 0x00]);
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        var error = await Assert.ThrowsAsync<BadResponseException>(() => session.GetPinStatusAsync(token));

        Assert.IsType<ArgumentException>(error.InnerException);
    }

    [Fact]
    public async Task GetUifAsync_EmptyUif_ThrowsBadResponse()
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = CreateInitializedConnection(OkResponse());
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        var error = await Assert.ThrowsAsync<BadResponseException>(() => session.GetUifAsync(KeyRef.Sig, token));

        Assert.IsType<ArgumentException>(error.InnerException);
        Assert.Equal([0x00, 0xCA, 0x00, 0xD6], LastCommand(connection)[..4]);
    }

    [Fact]
    public async Task GetSupportedAlgorithmsAsync_MalformedModeledAttributes_ThrowsBadResponse()
    {
        var token = TestContext.Current.CancellationToken;
        // C1 holds RSA attributes with four bytes after the algorithm identifier instead of five.
        using var connection = CreateInitializedConnection(Convert.FromHexString("FA07C1050108000011" + "9000"));
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        var error = await Assert.ThrowsAsync<BadResponseException>(() => session.GetSupportedAlgorithmsAsync(token));

        Assert.IsType<ArgumentException>(error.InnerException);
    }

    [Fact]
    public async Task SetResetCode_EmptyAndKdfDisabled_SendsZeroLengthResetCodeWrite()
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = CreateInitializedConnection([0x81, 0x01, 0x00, 0x90, 0x00], OkResponse());
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        await session.SetResetCodeAsync(ReadOnlyMemory<byte>.Empty, token);

        Assert.Equal([0x00, 0xDA, 0x00, 0xD3, 0x00], LastCommand(connection));
    }

    [Fact]
    public async Task SetResetCode_EmptyAndKdfActive_WritesResetSaltDigest()
    {
        var token = TestContext.Current.CancellationToken;
        // SHA-256 S2K, 32 input octets, with distinct User, Reset and Admin salts.
        byte[] f9 = Convert.FromHexString("81010382010883040000002084080102030405060708" +
            "85081112131415161718860821222324252627289000");
        using var connection = CreateInitializedConnection(f9, OkResponse());
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);
        int before = connection.TransmittedCommands.Count;

        await session.SetResetCodeAsync(ReadOnlyMemory<byte>.Empty, token);

        var commands = connection.TransmittedCommands.Skip(before).ToArray();
        Assert.Equal(2, commands.Length);
        Assert.Equal([0x00, 0xCA, 0x00, 0xF9, 0x00], commands[0]);
        // Known answer: hashlib.sha256(bytes.fromhex("1112131415161718") * 4).
        Assert.Equal("00DA00D3205A46361778970AD85966A8839A6D0B0B97AB54C74C3177B51BFE88930DB793CC00",
            Convert.ToHexString(commands[1]));
    }

    [Fact]
    public async Task GetSignatureCounter_ReadsCounterInsideSecuritySupportTemplate()
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = CreateInitializedConnection(Convert.FromHexString("7A059303000103" + "9000"));
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        int counter = await session.GetSignatureCounterAsync(token);

        Assert.Equal(259, counter);
        Assert.Equal([0x00, 0xCA, 0x00, 0x7A, 0x00], LastCommand(connection));
    }

    [Theory]
    [InlineData("9303000103")] // The counter without its 7A template.
    [InlineData("7A05930300010300")] // Trailing data after the template.
    public async Task GetSignatureCounter_MalformedTemplate_ThrowsBadResponse(string response)
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = CreateInitializedConnection(Convert.FromHexString(response + "9000"));
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        await Assert.ThrowsAsync<BadResponseException>(() => session.GetSignatureCounterAsync(token));
    }

    [Theory]
    [InlineData("0100069000", false)]
    [InlineData("0100079000", true)]
    [InlineData("6985", true)] // Advisory version failure: Q6 admits the local gate.
    public async Task CachedNeo_UsesAppletVersionForRetryCommand(string version, bool allowed)
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = new RecordingSmartCardConnection(
            [OkResponse(), Convert.FromHexString(version), ApplicationRelatedDataResponse(), OkResponse()]);
        await using var session = await OpenPgpSession.CreateWithDeviceInfoAsync(connection, null,
            () => default(DeviceInfo) with { FirmwareVersion = new FirmwareVersion(3, 4, 0) }, token);
        Assert.Equal(new FirmwareVersion(3, 4, 0), session.FirmwareVersion);
        Assert.Equal(0xF1, connection.TransmittedCommands[1][1]);
        if (allowed)
        {
            await session.SetPinAttemptsAsync(3, 4, 5, token);
            Assert.Equal(0xF2, LastCommand(connection)[1]);
            Assert.Equal(new byte[] { 3, 4, 5 }, CommandData(LastCommand(connection)).ToArray());
        }
        else
        {
            await Assert.ThrowsAsync<NotSupportedException>(() => session.SetPinAttemptsAsync(3, 4, 5, token));
            Assert.Equal(3, connection.TransmittedCommands.Count);
        }
    }

    [Theory]
    [InlineData("82020800", "830400000100", "84080102030405060708", false)]
    [InlineData("820108", "83050000010000", "84080102030405060708", false)]
    [InlineData("820108", "830400000100", "8400", false)]
    [InlineData("820108", "830400000100", "84080102030405060708870100", false)]
    [InlineData("8201FF", "830400000100", "84080102030405060708", true)]
    public async Task MalformedF9_NeverSendsVerify(string hash, string count, string saltsAndHashes, bool unsupported)
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = CreateInitializedConnection(Convert.FromHexString("810103" + hash + count + saltsAndHashes + "9000"));
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);
        Task Verify() => session.VerifyPinAsync("123456"u8.ToArray(), cancellationToken: token);
        if (unsupported)
        {
            await Assert.ThrowsAsync<NotSupportedException>(Verify);
        }
        else
        {
            var error = await Assert.ThrowsAsync<BadResponseException>(Verify);
            Assert.IsType<FormatException>(error.InnerException);
        }
        Assert.Equal(4, connection.TransmittedCommands.Count);
        Assert.Equal(0xF9, LastCommand(connection)[3]);
    }

    [Theory]
    [InlineData("810103820108")] // Iterated-salted S2K without its iteration count.
    [InlineData("810103810103")] // Repeated algorithm field.
    [InlineData("8101038205")] // Field length beyond the data.
    public async Task GetKdfAsync_MalformedF9_ThrowsBadResponseWhileStandaloneParseThrowsFormat(string encoded)
    {
        var token = TestContext.Current.CancellationToken;
        byte[] f9 = Convert.FromHexString(encoded);
        using var connection = CreateInitializedConnection([.. f9, 0x90, 0x00]);
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        var error = await Assert.ThrowsAsync<BadResponseException>(() => session.GetKdfAsync(token));

        Assert.IsType<FormatException>(error.InnerException);
        Assert.Throws<FormatException>(() => Kdf.Parse(f9));
    }

    [Fact]
    public async Task GetKdfAsync_UnsupportedF9Algorithm_ThrowsNotSupported()
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = CreateInitializedConnection([0x81, 0x01, 0xFF, 0x90, 0x00]);
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        await Assert.ThrowsAsync<NotSupportedException>(() => session.GetKdfAsync(token));
    }

    [Theory]
    [InlineData("FB08C106010800001100", false)]
    [InlineData("FA08C10601080000110000", false)]
    [InlineData("FA09C106010800001100", false)]
    [InlineData("FA0BC106010800001100", false)]
    [InlineData("FA0AC106010800001100", true)]
    [InlineData("FA8109C18106010800001100", true)]
    public async Task AlgorithmInformation_ConsumesOriginalBerEnvelope(string encoded, bool accepted)
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = CreateInitializedConnection(Convert.FromHexString(encoded + "9000"));
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);
        if (accepted)
        {
            var entry = Assert.Single(await session.GetSupportedAlgorithmsAsync(token));
            Assert.Equal(KeyRef.Sig, entry.KeyRef);
            Assert.Equal(2048, Assert.IsType<RsaAttributes>(entry.Attributes).NLen);
        }
        else
        {
            await Assert.ThrowsAsync<BadResponseException>(() => session.GetSupportedAlgorithmsAsync(token));
        }
    }

    [Fact]
    public async Task AlgorithmInformation_TwoBytesShort_KeepsRepeatedSlotEntries()
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = CreateInitializedConnection(
            Convert.FromHexString("FA12" + "C106010800001100" + "C106010C00001100" + "9000"));
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        var entries = await session.GetSupportedAlgorithmsAsync(token);

        Assert.Equal(2, entries.Count);
        Assert.All(entries, entry => Assert.Equal(KeyRef.Sig, entry.KeyRef));
        Assert.Equal([2048, 3072], entries.Select(entry => Assert.IsType<RsaAttributes>(entry.Attributes).NLen));
    }

    [Theory]
    [InlineData("FA08C10601080000110000")] // byte after the FA element
    [InlineData("FA09C106010800001100")]   // one byte short; padding leaves a byte after the element
    [InlineData("FA0BC106010800001100")]   // three bytes short
    public async Task AlgorithmInformation_MalformedEnvelope_ThrowsBadResponseWithTlvError(string encoded)
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = CreateInitializedConnection(Convert.FromHexString(encoded + "9000"));
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        var exception = await Assert.ThrowsAsync<BadResponseException>(() => session.GetSupportedAlgorithmsAsync(token));
        Assert.IsType<FormatException>(exception.InnerException);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reset_WithScp03_ReauthenticatesUsingOriginalKeysOrEndsSession(bool rejectRehandshake)
    {
        var token = TestContext.Current.CancellationToken;
        using var card = new ResetScp03Card(rejectRehandshake);
        using var keys = card.CreateKeyParameters();
        await using var session = await OpenPgpSession.CreateAsync(card, new SessionCreationOptions
        {
            FirmwareVersionOverride = new FirmwareVersion(5, 8, 0),
            ScpKeyParameters = keys,
        }, token);

        if (rejectRehandshake)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => session.ResetAsync(token));
            Assert.Contains("session ended", error.Message);
            await Assert.ThrowsAsync<ObjectDisposedException>(() => session.GetPinStatusAsync(token));
            Assert.Equal(11, card.Exchanges);
        }
        else
        {
            await session.ResetAsync(token);
            Assert.Equal(3, (await session.GetPinStatusAsync(token)).AttemptsUser);
            Assert.Equal(14, card.Exchanges);
        }
    }

    // Card-side fixture scoped to this flow. Derives challenge-bound keys independently of ScpState
    // and checks C-MACs (including EXTERNAL AUTHENTICATE), then produces encrypted R-MACed replies.
    private sealed class ResetScp03Card(bool rejectRehandshake) : ISmartCardConnection
    {
        private readonly byte[] _enc = Convert.FromHexString("112233445566778899AABBCCDDEEFF00");
        private readonly byte[] _mac = Convert.FromHexString("0FFEEDDCCBBAA9988776655443322110");
        private byte[] _chain = new byte[16];
        private byte[] _senc = [], _smac = [], _srmac = [], _hostCryptogram = [];
        private int _counter;

        public int Exchanges { get; private set; }
        public Transport Transport => Transport.Usb;
        public ConnectionType Type => ConnectionType.SmartCard;
        public bool SupportsExtendedApdu() => false;
        public Scp03KeyParameters CreateKeyParameters() => new(new KeyReference(0, 0x21), new StaticKeys(_enc, _mac, _enc));

        public Task<ReadOnlyMemory<byte>> TransmitAndReceiveAsync(ReadOnlyMemory<byte> command, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var wire = command.Span;
            var step = Exchanges++;
            byte[] response = (step, wire[1]) switch
            {
                (0 or 9, 0xA4) when wire[0] == 0 => OkResponse(),
                (1, 0x50) => Initialize(wire, 0x10),
                (10, 0x50) => rejectRehandshake ? [0x69, 0x85] : Initialize(wire, 0x20),
                (2 or 11, 0x82) => Authenticate(wire),
                (3 or 12, 0xCA) when wire[3] == 0x6E => Protect(wire, ApplicationRelatedDataResponse()[..^2]),
                (4, 0xCA) when wire[3] == 0xC4 => Protect(wire, [0, 127, 127, 127, 1, 0, 1]),
                (5 or 6, 0x20) => Protect(wire, [], 0x69, 0x83),
                (7, 0xE6) => Protect(wire, []),
                (8, 0x44) => Protect(wire, []),
                (13, 0xCA) when wire[3] == 0xC4 => Protect(wire, [0, 127, 127, 127, 3, 0, 3]),
                _ => throw new InvalidOperationException($"Unexpected reset step {step}, INS {wire[1]:X2}."),
            };
            return Task.FromResult<ReadOnlyMemory<byte>>(response);
        }

        private byte[] Initialize(ReadOnlySpan<byte> wire, byte challengeStart)
        {
            Assert.Equal(0x21, wire[2]);
            Assert.Equal(8, wire[4]);
            byte[] challenge = [challengeStart, 1, 2, 3, 4, 5, 6, 7];
            byte[] context = [.. wire.Slice(5, 8), .. challenge];
            _senc = Derive(_enc, 4, 16, context);
            _smac = Derive(_mac, 6, 16, context);
            _srmac = Derive(_mac, 7, 16, context);
            _hostCryptogram = Derive(_smac, 1, 8, context);
            var cardCryptogram = Derive(_smac, 0, 8, context);
            _counter = 1;
            Array.Clear(_chain);
            return [.. new byte[10], 0x21, 0x02, 0x00, .. challenge, .. cardCryptogram, 0x90, 0x00];
        }

        private byte[] Authenticate(ReadOnlySpan<byte> wire)
        {
            Assert.Equal(0x84, wire[0]);
            Assert.Equal(0x33, wire[2]);
            Assert.True(CryptographicOperations.FixedTimeEquals(_hostCryptogram, wire.Slice(5, 8)));
            VerifyCommandMac(wire);
            return OkResponse();
        }

        private byte[] Protect(ReadOnlySpan<byte> wire, ReadOnlySpan<byte> plaintext, byte sw1 = 0x90, byte sw2 = 0x00)
        {
            Assert.Equal(0x04, wire[0]);
            VerifyCommandMac(wire);
            int counter = _counter++;
            byte[] encrypted = [];
            if (!plaintext.IsEmpty)
            {
                using var aes = Aes.Create();
                aes.Key = _senc;
                Span<byte> ivInput = stackalloc byte[16];
                ivInput.Clear();
                ivInput[0] = 0x80;
                BinaryPrimitives.WriteInt32BigEndian(ivInput[12..], counter);
                var iv = aes.EncryptEcb(ivInput, PaddingMode.None);
                byte[] padded = new byte[(plaintext.Length / 16 + 1) * 16];
                plaintext.CopyTo(padded);
                padded[plaintext.Length] = 0x80;
                encrypted = aes.EncryptCbc(padded, iv, PaddingMode.None);
            }
            var rmac = Mac(_srmac, [.. _chain, .. encrypted, sw1, sw2]);
            return [.. encrypted, .. rmac.AsSpan(0, 8), sw1, sw2];
        }

        private void VerifyCommandMac(ReadOnlySpan<byte> wire)
        {
            int macOffset = 5 + wire[4] - 8;
            _chain = Mac(_smac, [.. _chain, .. wire[..macOffset]]);
            Assert.True(CryptographicOperations.FixedTimeEquals(_chain.AsSpan(0, 8), wire.Slice(macOffset, 8)));
        }

        private static byte[] Derive(byte[] key, byte type, int length, ReadOnlySpan<byte> context)
        {
            Span<byte> input = stackalloc byte[32];
            input.Clear();
            input[11] = type;
            input[14] = (byte)(length * 8);
            input[15] = 1;
            context.CopyTo(input[16..]);
            return Mac(key, input)[..length];
        }

        private static byte[] Mac(byte[] key, ReadOnlySpan<byte> input)
        {
            // Same RFC 4493 construction as the Security Domain handshake fake; no SDK SCP helpers.
            using var aes = Aes.Create();
            aes.Key = key;
            var subkey = aes.EncryptEcb(new byte[16], PaddingMode.None);
            DoubleCmacSubkey(subkey);
            var lastLength = (input.Length - 1) % 16 + 1;
            byte[] blocks = new byte[input.Length - lastLength + 16];
            input.CopyTo(blocks);
            if (lastLength != 16)
            {
                blocks[input.Length] = 0x80;
                DoubleCmacSubkey(subkey);
            }
            for (int i = 0; i < 16; i++)
                blocks[blocks.Length - 16 + i] ^= subkey[i];

            return aes.EncryptCbc(blocks, new byte[16], PaddingMode.None)[^16..];
        }

        private static void DoubleCmacSubkey(Span<byte> block)
        {
            var highBit = (block[0] & 0x80) != 0;
            for (int i = 0; i < 15; i++)
                block[i] = (byte)((block[i] << 1) | (block[i + 1] >> 7));
            block[15] = (byte)((block[15] << 1) ^ (highBit ? 0x87 : 0));
        }

        public IDisposable BeginTransaction(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Theory]
    [InlineData("ééé", 6, true)]
    [InlineData("éééé", 7, false)]
    [InlineData("12345", 127, false)]
    public async Task VerifyPin_UsesEncodedByteLimits(string text, byte maximum, bool accepted)
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = new RecordingSmartCardConnection([
            OkResponse(), VersionResponse(), ApplicationRelatedDataResponse(userLimit: maximum),
            [0x81, 0x01, 0x00, 0x90, 0x00], OkResponse()]);
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);
        var bytes = System.Text.Encoding.UTF8.GetBytes(text);

        if (accepted)
        {
            await session.VerifyPinAsync(bytes, cancellationToken: token);
            Assert.Equal(0x20, LastCommand(connection)[1]);
            Assert.Equal(bytes, CommandData(LastCommand(connection)).ToArray());
        }
        else
        {
            await Assert.ThrowsAsync<ArgumentException>(() => session.VerifyPinAsync(bytes, cancellationToken: token));
            Assert.Equal(4, connection.TransmittedCommands.Count);
            Assert.DoesNotContain(connection.TransmittedCommands, command => command[1] == 0x20);
        }
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes(text), bytes);
    }

    [Fact]
    public async Task VerifyPin_PinBlockFormat_DoesNotSendUtf8ToCard()
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = new RecordingSmartCardConnection([
            OkResponse(), VersionResponse(), ApplicationRelatedDataResponse(userLimit: 0x88),
            [0x81, 0x01, 0x00, 0x90, 0x00]]);
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        await Assert.ThrowsAsync<NotSupportedException>(() => session.VerifyPinAsync("123456"u8.ToArray(), cancellationToken: token));
        Assert.All(connection.TransmittedCommands, command => Assert.NotEqual(0x20, command[1]));
    }

    [Fact]
    public async Task SignaturePolicy_UnknownResponseIsPreservedButNotAcceptedAsRequest()
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = CreateInitializedConnection([0xA7, 0x86, 0x0C, 0x88, 3, 0, 3, 0x90, 0x00]);
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);
        var status = await session.GetPinStatusAsync(token);

        Assert.Equal(0xA7, (int)status.SignaturePinPolicy);
        Assert.Equal(6, status.MaxLenUser);
        Assert.Equal(12, status.MaxLenReset);
        Assert.Equal(8, status.MaxLenAdmin);
        Assert.True(status.UserUsesPinBlock2);
        Assert.True(status.AdminUsesPinBlock2);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.SetSignaturePinPolicyAsync(
            status.SignaturePinPolicy, token));
        Assert.Equal(4, connection.TransmittedCommands.Count);
    }

    [Fact]
    public async Task UnknownRequiredCurve_AllowsSessionReadbackButCannotBeResentAsAttributes()
    {
        var token = TestContext.Current.CancellationToken;
        byte[] unknown = [0x12, 0x2B, 0x06, 0x04, 0x01, 0x7F];
        var appData = ApplicationRelatedDataResponse(decipherAttributes: AlgorithmAttributes.Parse(unknown));
        using var connection = new RecordingSmartCardConnection([OkResponse(), VersionResponse(), appData, appData]);
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);
        var parsed = await session.GetApplicationRelatedDataAsync(token);

        Assert.Equal(appData[..^2], parsed.Raw.ToArray());
        Assert.Equal(unknown, parsed.Discretionary.AlgorithmAttributesDec.ToBytes());
        await Assert.ThrowsAsync<NotSupportedException>(() => session.SetAlgorithmAttributesAsync(
            KeyRef.Dec, parsed.Discretionary.AlgorithmAttributesDec, token));
        Assert.Equal(4, connection.TransmittedCommands.Count);
    }

    [Theory]
    [InlineData(0u, "00000000")]
    [InlineData(0x7FFF_FFFFu, "7FFFFFFF")]
    [InlineData(0x8000_0000u, "80000000")]
    [InlineData(0xFFFF_FFFFu, "FFFFFFFF")]
    public async Task GenerationTime_WriteAndReadback_UsesUnsignedBigEndianSeconds(uint seconds, string hex)
    {
        var token = TestContext.Current.CancellationToken;
        byte[] value = Convert.FromHexString(hex);
        byte[] appData = ApplicationRelatedDataResponse();
        // DO CD is the last TLV in this fixture; SIG is first of three four-byte values.
        value.CopyTo(appData.AsSpan(appData.Length - 14, 4));
        using var connection = CreateInitializedConnection(OkResponse(), appData);
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        await session.SetGenerationTimeAsync(KeyRef.Sig, seconds, token);
        var command = LastCommand(connection);
        Assert.Equal(new byte[] { 0x00, 0xDA, 0x00, 0xCE }, command[..4]);
        Assert.Equal(value, CommandData(command).ToArray());
        Assert.Equal(seconds, (await session.GetGenerationTimesAsync(token))[KeyRef.Sig]);
    }

    [Fact]
    public async Task CreateAsync_AppletProbeFailure_DoesNotDisposeTheBorrowedConnection()
    {
        var connection = new RecordingSmartCardConnection();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OpenPgpSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken));

        // The factory borrows this connection; session teardown leaves its disposal with the caller.
        Assert.Equal(0, connection.DisposeCount);
    }

    [Fact]
    public async Task CreateAsync_TransmitsSelectVersionAndApplicationRelatedData()
    {
        var connection = CreateInitializedConnection();

        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(connection.TransmittedCommands.Count >= 3);
        Assert.Contains(connection.TransmittedCommands, command =>
            command.Length >= 5 &&
            command[1] == 0xA4 && // SELECT
            command[2] == 0x04 &&
            command[3] == 0x00 &&
            CommandData(command).SequenceEqual(ApplicationIds.OpenPgp.Span));
        Assert.Contains(connection.TransmittedCommands, command =>
            command.Length >= 4 &&
            command[1] == 0xF1); // GET VERSION
        Assert.Contains(connection.TransmittedCommands, command =>
            command.Length >= 4 &&
            command[1] == 0xCA && // GET DATA
            command[2] == 0x00 &&
            command[3] == 0x6E); // Application Related Data DO
    }

    [Fact]
    public async Task GetDataAsync_TransmitsGetDataForRequestedObject()
    {
        var connection = CreateInitializedConnection(PwStatusResponse());
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        var data = await session.GetDataAsync(
            DataObject.PwStatusBytes,
            TestContext.Current.CancellationToken);

        Assert.Equal([0x00, 0x7F, 0x7F, 0x7F, 0x03, 0x00, 0x03], data.ToArray());
        var command = LastCommand(connection);
        Assert.Equal(0x00, command[0]);
        Assert.Equal(0xCA, command[1]); // GET DATA
        Assert.Equal(0x00, command[2]);
        Assert.Equal(0xC4, command[3]); // PW Status Bytes DO
    }

    [Fact]
    public async Task GetSupportedAlgorithmsAsync_PreservesRepeatedSlotsAndOrder()
    {
        var connection = CreateInitializedConnection([
            0xFA, 0x10,
            0xC1, 0x06, 0x01, 0x08, 0x00, 0x00, 0x11, 0x00,
            0xC1, 0x06, 0x01, 0x0C, 0x00, 0x00, 0x11, 0x00,
            0x90, 0x00
        ]);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        var algorithms = await session.GetSupportedAlgorithmsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, algorithms.Count);
        Assert.All(algorithms, algorithm => Assert.Equal(KeyRef.Sig, algorithm.KeyRef));
        Assert.Equal(2048, Assert.IsType<RsaAttributes>(algorithms[0].Attributes).NLen);
        Assert.Equal(3072, Assert.IsType<RsaAttributes>(algorithms[1].Attributes).NLen);
        var mutableView = Assert.IsAssignableFrom<IList<SupportedAlgorithm>>(algorithms);
        Assert.True(mutableView.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => mutableView.Add(algorithms[0]));
    }

    [Theory]
    [InlineData(KeyRef.Sig)]
    [InlineData(KeyRef.Dec)]
    [InlineData(KeyRef.Aut)]
    [InlineData(KeyRef.Att)]
    public async Task GetCertificateAsync_EmptySuccessfulRead_ReturnsNull(KeyRef keyRef)
    {
        var connection = CreateCertificateReadConnection(keyRef, OkResponse());
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        using var certificate = await session.GetCertificateAsync(keyRef, TestContext.Current.CancellationToken);

        Assert.Null(certificate);
        AssertCertificateReadCommands(connection, keyRef);
    }

    [Theory]
    [InlineData(KeyRef.Sig)]
    [InlineData(KeyRef.Dec)]
    [InlineData(KeyRef.Aut)]
    public async Task GetCertificateAsync_CardholderDataNotFound_ReturnsNull(KeyRef keyRef)
    {
        // OpenPGP card v3.4.1 section 7.9: referenced data, reference data or DO not found.
        var connection = CreateCertificateReadConnection(keyRef, [0x6A, 0x88]);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        using var certificate = await session.GetCertificateAsync(keyRef, TestContext.Current.CancellationToken);

        Assert.Null(certificate);
        AssertCertificateReadCommands(connection, keyRef);
    }

    [Theory]
    [InlineData(KeyRef.Sig)]
    [InlineData(KeyRef.Dec)]
    [InlineData(KeyRef.Aut)]
    [InlineData(KeyRef.Att)]
    public async Task GetCertificateAsync_ValidDer_ReadsCertificate(KeyRef keyRef)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=OpenPGP certificate read", key, HashAlgorithmName.SHA256);
        using var expected = request.CreateSelfSigned(
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
        byte[] certificateData = expected.RawData;
        var connection = CreateCertificateReadConnection(keyRef, [.. certificateData, 0x90, 0x00]);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        using var actual = await session.GetCertificateAsync(keyRef, TestContext.Current.CancellationToken);

        Assert.NotNull(actual);
        Assert.Equal(certificateData, actual.RawData);
        Assert.False(actual.HasPrivateKey);
        AssertCertificateReadCommands(connection, keyRef);
    }

    [Theory]
    [InlineData(KeyRef.Sig, 0x6982)]
    [InlineData(KeyRef.Dec, 0x6985)]
    [InlineData(KeyRef.Aut, 0x6581)]
    [InlineData(KeyRef.Sig, 0x6A82)]
    [InlineData(KeyRef.Sig, 0x6F00)]
    [InlineData(KeyRef.Att, 0x6982)]
    [InlineData(KeyRef.Att, 0x6A88)]
    public async Task GetCertificateAsync_ReadFailure_PropagatesExactStatus(KeyRef keyRef, int status)
    {
        var connection = CreateCertificateReadConnection(keyRef, [(byte)(status >> 8), (byte)status]);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<ApduException>(() =>
            session.GetCertificateAsync(keyRef, TestContext.Current.CancellationToken));

        Assert.Equal((short)status, exception.StatusWord);
        Assert.Equal((byte)Ins.GetData, exception.Ins);
        AssertCertificateReadCommands(connection, keyRef);
    }

    [Theory]
    [InlineData(0x6A88)]
    [InlineData(0x6982)]
    public async Task GetCertificateAsync_SelectionFailure_PropagatesWithoutReading(int status)
    {
        var connection = CreateInitializedConnection([(byte)(status >> 8), (byte)status]);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<ApduException>(() =>
            session.GetCertificateAsync(KeyRef.Sig, TestContext.Current.CancellationToken));

        Assert.Equal((short)status, exception.StatusWord);
        var command = Assert.Single(connection.TransmittedCommands.Skip(3));
        Assert.Equal((byte)Ins.SelectData, command[1]);
    }

    [Theory]
    [InlineData(KeyRef.Sig)]
    [InlineData(KeyRef.Att)]
    public async Task GetCertificateAsync_MalformedCertificate_ThrowsBadResponseWithDecodingError(KeyRef keyRef)
    {
        var connection = CreateCertificateReadConnection(keyRef, [0x30, 0x01, 0x00, 0x90, 0x00]);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        var error = await Assert.ThrowsAsync<BadResponseException>(() =>
            session.GetCertificateAsync(keyRef, TestContext.Current.CancellationToken));

        Assert.IsAssignableFrom<CryptographicException>(error.InnerException);

        AssertCertificateReadCommands(connection, keyRef);
    }

    [Theory]
    [InlineData(KeyRef.Sig)]
    [InlineData(KeyRef.Aut)]
    public async Task GetCertificateAsync_FirmwareBeforeSelectDataFix_PrefixesSelectDataWithLength(KeyRef keyRef)
    {
        var connection = new RecordingSmartCardConnection(
            [OkResponse(), [0x05, 0x04, 0x03, 0x90, 0x00], ApplicationRelatedDataResponse(), OkResponse(), OkResponse()]);
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        using var certificate = await session.GetCertificateAsync(keyRef, token);

        byte[] select = connection.TransmittedCommands[3];
        Assert.Equal([0x00, 0xA5, (byte)(3 - (byte)keyRef), 0x04], select[..4]);
        Assert.Equal([0x06, 0x60, 0x04, 0x5C, 0x02, 0x7F, 0x21], CommandData(select).ToArray());
    }

    [Fact]
    public async Task SetKdfAsync_IterSaltedS2k_WritesF9WithEveryField()
    {
        byte[] userHash = Enumerable.Range(0xA0, 32).Select(static value => (byte)value).ToArray();
        byte[] adminHash = Enumerable.Range(0xC0, 32).Select(static value => (byte)value).ToArray();
        using var kdf = new KdfIterSaltedS2k
        {
            HashAlgorithm = KdfHashAlgorithm.Sha256,
            IterationCount = 0x780000,
            SaltUser = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 },
            SaltReset = new byte[] { 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18 },
            SaltAdmin = new byte[] { 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28 },
            InitialHashUser = userHash,
            InitialHashAdmin = adminHash,
        };
        var connection = CreateInitializedConnection(OkResponse());
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        await session.SetKdfAsync(kdf, token);

        byte[] command = LastCommand(connection);
        Assert.Equal([0x00, 0xDA, 0x00, 0xF9], command[..4]);
        Assert.Equal(
            "810103" + "820108" + "830400780000" + "84080102030405060708" + "85081112131415161718" +
            "86082122232425262728" + "8720" + Convert.ToHexString(userHash) + "8820" + Convert.ToHexString(adminHash),
            Convert.ToHexString(CommandData(command)));
    }

    [Fact]
    public async Task SetSignaturePinPolicyAsync_TransmitsPutDataForPwStatusBytes()
    {
        var connection = CreateInitializedConnection(OkResponse());
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        await session.SetSignaturePinPolicyAsync(
            PinPolicy.Once,
            TestContext.Current.CancellationToken);

        var command = LastCommand(connection);
        Assert.Equal(0x00, command[0]);
        Assert.Equal(0xDA, command[1]); // PUT DATA
        Assert.Equal(0x00, command[2]);
        Assert.Equal(0xC4, command[3]); // PW Status Bytes DO
        Assert.Equal([(byte)PinPolicy.Once], CommandData(command).ToArray());
    }

    [Theory]
    [InlineData(0x01, 0x09)] // 4.1.9, just below the conservative policy
    [InlineData(0x03, 0x05)] // corrected 4.3.5
    public async Task GenerateKeyAsync_OutsideRocaPolicy_WritesAttributesBeforeGeneration(byte minor, byte patch)
    {
        var connection = new RecordingSmartCardConnection(
            [OkResponse(), [0x04, minor, patch, 0x90, 0x00], ApplicationRelatedDataResponse(),
                OkResponse(), RsaPublicKeyResponse(), ApplicationRelatedDataResponse()]);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        await session.GenerateKeyAsync(
            KeyRef.Sig,
            RsaAttributes.Create(RsaSize.Rsa2048),
            TestContext.Current.CancellationToken);

        byte[][] operationCommands = connection.TransmittedCommands.Skip(3).ToArray();
        Assert.Equal(3, operationCommands.Length);
        Assert.Equal(0xDA, operationCommands[0][1]);
        Assert.Equal(0xC1, operationCommands[0][3]);
        Assert.Equal(0x47, operationCommands[1][1]);
        Assert.Equal(0x80, operationCommands[1][2]);
        Assert.Equal(0xCA, operationCommands[2][1]);
        Assert.Equal(0x6E, operationCommands[2][3]);
    }

    [Theory]
    [InlineData(0x02, 0x00)]
    [InlineData(0x02, 0x06)]
    [InlineData(0x03, 0x04)]
    public async Task GenerateKeyAsync_InsideRocaPolicy_SendsNoOperationApdu(byte minor, byte patch)
    {
        var connection = new RecordingSmartCardConnection(
            [OkResponse(), [0x04, minor, patch, 0x90, 0x00], ApplicationRelatedDataResponse()]);
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);
        int before = connection.TransmittedCommands.Count;

        var error = await Assert.ThrowsAsync<NotSupportedException>(() =>
            session.GenerateKeyAsync(KeyRef.Sig, RsaAttributes.Create(RsaSize.Rsa2048), token));

        Assert.Contains("ROCA", error.Message, StringComparison.Ordinal);
        Assert.Equal(before, connection.TransmittedCommands.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(VersionQualifierType.Beta)]
    public async Task NeoFixedAttributes_GeneratesWithoutAttributeWriteAndRefusesDeletion(VersionQualifierType? qualifier)
    {
        byte[] appData = ApplicationRelatedDataResponse(attributesChangeable: false);
        var connection = new RecordingSmartCardConnection(OkResponse(), [0x03, 0x04, 0x00, 0x90, 0x00], appData,
            RsaPublicKeyResponse(), appData);
        var token = TestContext.Current.CancellationToken;
        var physical = new FirmwareVersion(3, 4, 0);
        DeviceInfo? cached = qualifier is { } type ? default(DeviceInfo) with
        {
            FirmwareVersion = physical,
            VersionQualifier = new VersionQualifier(physical, type, 0),
        } : null;
        await using var session = await OpenPgpSession.CreateWithDeviceInfoAsync(connection, null, () => cached, token);
        await Assert.ThrowsAsync<NotSupportedException>(() => session.DeleteKeyAsync(KeyRef.Sig, token));
        await Assert.ThrowsAsync<NotSupportedException>(() => session.GenerateKeyAsync(KeyRef.Sig, RsaAttributes.Create(RsaSize.Rsa4096), token));
        Assert.Equal(3, connection.TransmittedCommands.Count);

        await session.GenerateKeyAsync(KeyRef.Sig, RsaAttributes.Create(RsaSize.Rsa2048), token);

        Assert.Equal([0x47, 0xCA], connection.TransmittedCommands.Skip(3).Select(c => c[1]).ToArray());
    }

    [Fact]
    public async Task AttestationKey_ReadAndGenerate_SendNestedCrt()
    {
        var connection = CreateInitializedConnection(
            ApplicationRelatedDataResponse(attestationAttributes: RsaAttributes.Create(RsaSize.Rsa2048)),
            RsaPublicKeyResponse(), OkResponse(), RsaPublicKeyResponse(), ApplicationRelatedDataResponse());
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        await session.GetPublicKeyAsync(KeyRef.Att, token);
        await session.GenerateKeyAsync(KeyRef.Att, RsaAttributes.Create(RsaSize.Rsa2048), token);

        byte[][] commands = connection.TransmittedCommands.Where(command => command[1] == 0x47).ToArray();
        Assert.Collection(commands,
            command =>
            {
                Assert.Equal(0x81, command[2]);
                Assert.Equal([0xB6, 0x03, 0x84, 0x01, 0x81], CommandData(command).ToArray());
            },
            command =>
            {
                Assert.Equal(0x80, command[2]);
                Assert.Equal([0xB6, 0x03, 0x84, 0x01, 0x81], CommandData(command).ToArray());
            });
    }

    // The P-256 generator point and the RFC 8032 and RFC 7748 public keys. SlotMetadataTests in the PIV unit tests
    // decodes the same fields from PIV slot metadata and expects the same SubjectPublicKeyInfo.
    private static string P256Point => Convert.ToHexString(EcCurveTestVectors.P256Generator);
    private const string P256SpkiPrefix = "3059301306072A8648CE3D020106082A8648CE3D030107034200";
    private const string Ed25519SpkiPrefix = "302A300506032B6570032100";
    private const string X25519SpkiPrefix = "302A300506032B656E032100";

    public static TheoryData<KeyType, string, string> FixedPublicKeys => new()
    {
        { KeyType.P256, "8641" + P256Point, P256SpkiPrefix + P256Point },
        {
            KeyType.Ed25519, "8620" + Convert.ToHexString(Curve25519TestVectors.Ed25519Test1PublicKey),
            Ed25519SpkiPrefix + Convert.ToHexString(Curve25519TestVectors.Ed25519Test1PublicKey)
        },
        {
            KeyType.X25519, "8620" + Convert.ToHexString(Curve25519TestVectors.X25519AlicePublicKey),
            X25519SpkiPrefix + Convert.ToHexString(Curve25519TestVectors.X25519AlicePublicKey)
        },
    };

    [Theory]
    [MemberData(nameof(FixedPublicKeys))]
    public async Task GetPublicKeyAsync_DecodesTheTemplateWithTheSlotAttributes(
        KeyType keyType, string fieldsHex, string expectedSpkiHex)
    {
        byte[] appData = ApplicationRelatedDataResponse(decipherAttributes: EcAttributes.Create(KeyRef.Dec, keyType));
        var connection = new RecordingSmartCardConnection(
            OkResponse(), VersionResponse(), appData, appData, PublicKeyResponse(Convert.FromHexString(fieldsHex)));
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        IPublicKey publicKey = await session.GetPublicKeyAsync(KeyRef.Dec, token);

        Assert.Equal(keyType, publicKey.KeyType);
        Assert.Equal(expectedSpkiHex, Convert.ToHexString(publicKey.ExportSubjectPublicKeyInfo()));
        Assert.Equal([0x00, 0x47, 0x81, 0x00], LastCommand(connection)[..4]);
    }

    [Fact]
    public async Task GetPublicKeyAsync_RsaSlot_ReturnsRsaPublicKey()
    {
        using var rsa = RSA.Create(2048);
        var parameters = rsa.ExportParameters(false);
        var connection = CreateInitializedConnection(ApplicationRelatedDataResponse(),
            PublicKeyResponse([0x81, 0x82, 0x01, 0x00, .. parameters.Modulus!, 0x82, 0x03, .. parameters.Exponent!]));
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        var publicKey = Assert.IsType<RSAPublicKey>(await session.GetPublicKeyAsync(KeyRef.Sig, token));

        Assert.Equal(rsa.ExportSubjectPublicKeyInfo(), publicKey.ExportSubjectPublicKeyInfo());
    }

    // The generator points of the curves OpenPGP supports and PIV does not. The P-521 point is the only one that needs
    // long-form lengths: 86 81 85 inside 7F49 81 88.
    [Theory]
    [InlineData(KeyType.P521)]
    [InlineData(KeyType.Secp256k1)]
    [InlineData(KeyType.BrainpoolP256r1)]
    [InlineData(KeyType.BrainpoolP384r1)]
    [InlineData(KeyType.BrainpoolP512r1)]
    public async Task GetPublicKeyAsync_OpenPgpOnlyCurve_ReturnsECPublicKeyOnThatCurve(KeyType keyType)
    {
        byte[] point = EcCurveTestVectors.Generator(keyType);
        byte[] appData = ApplicationRelatedDataResponse(decipherAttributes: EcAttributes.Create(KeyRef.Dec, keyType));
        using var writer = new TlvWriter();
        writer.Write(0x86, point);
        var connection = new RecordingSmartCardConnection(
            OkResponse(), VersionResponse(), appData, appData, PublicKeyResponse(writer.Encode()));
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        var publicKey = Assert.IsType<ECPublicKey>(await session.GetPublicKeyAsync(KeyRef.Dec, token));

        Assert.Equal(keyType, publicKey.KeyType);
        Assert.Equal(point, publicKey.PublicPoint.ToArray());
    }

    [Fact]
    public async Task GetPublicKeyAsync_PointDoesNotMatchTheSlotCurve_ThrowsBadResponseException()
    {
        byte[] appData = ApplicationRelatedDataResponse(decipherAttributes: EcAttributes.Create(KeyRef.Dec, KeyType.P384));
        var connection = new RecordingSmartCardConnection(
            OkResponse(), VersionResponse(), appData, appData, PublicKeyResponse(Convert.FromHexString("8641" + P256Point)));
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        var exception = await Assert.ThrowsAsync<BadResponseException>(() => session.GetPublicKeyAsync(KeyRef.Dec, token));
        Assert.IsType<CryptographicException>(exception.InnerException);
    }

    [Fact]
    public async Task GetPublicKeyAsync_UnmodeledSlotAlgorithm_ThrowsNotSupportedWithoutReadingTheKey()
    {
        byte[] appData = ApplicationRelatedDataResponse(
            decipherAttributes: AlgorithmAttributes.Parse([0x12, 0x2B, 0x06, 0x04, 0x01, 0x7F]));
        var connection = new RecordingSmartCardConnection(OkResponse(), VersionResponse(), appData, appData);
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        var exception = await Assert.ThrowsAsync<NotSupportedException>(() => session.GetPublicKeyAsync(KeyRef.Dec, token));

        Assert.Contains(nameof(IOpenPgpSession.GetRawPublicKeyAsync), exception.Message);
        Assert.DoesNotContain(connection.TransmittedCommands, command => command[1] == 0x47);
    }

    [Theory]
    [InlineData(KeyRef.Sig, "0047810002B60000")] // RSA 2048 slot
    [InlineData(KeyRef.Dec, "0047810002B80000")] // slot whose curve the SDK does not model
    public async Task GetRawPublicKeyAsync_ReturnsTheCardTemplateUnchanged(KeyRef keyRef, string expectedCommandHex)
    {
        byte[] appData = ApplicationRelatedDataResponse(
            decipherAttributes: AlgorithmAttributes.Parse([0x12, 0x2B, 0x06, 0x04, 0x01, 0x7F]));
        // The method neither reads the slot's attributes nor decodes the template, so these fields stay opaque.
        byte[] template = Convert.FromHexString("7F490D" + "86080102030405060708" + "8701FF");
        var connection = new RecordingSmartCardConnection(
            OkResponse(), VersionResponse(), appData, [.. template, 0x90, 0x00]);
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        ReadOnlyMemory<byte> raw = await session.GetRawPublicKeyAsync(keyRef, token);

        Assert.Equal(expectedCommandHex, Convert.ToHexString(Assert.Single(connection.TransmittedCommands.Skip(3))));
        Assert.Equal(template, raw.ToArray());
    }

    [Fact]
    public async Task GenerateKeyAsync_ReturnsThePublicKeyForTheRequestedAttributes()
    {
        // The cached signature attributes are RSA 2048; the result must follow the requested P-256 attributes.
        var connection = CreateInitializedConnection(
            OkResponse(), PublicKeyResponse(Convert.FromHexString("8641" + P256Point)), ApplicationRelatedDataResponse());
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        IPublicKey publicKey = await session.GenerateKeyAsync(KeyRef.Sig, EcAttributes.Create(KeyRef.Sig, KeyType.P256), token);

        Assert.Equal(P256SpkiPrefix + P256Point, Convert.ToHexString(publicKey.ExportSubjectPublicKeyInfo()));
    }

    [Fact]
    public async Task GenerateKeyAsync_MalformedResponse_RefreshesApplicationDataBeforeThrowing()
    {
        var connection = CreateInitializedConnection(OkResponse(), OkResponse(), ApplicationRelatedDataResponse());
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        await Assert.ThrowsAsync<BadResponseException>(() =>
            session.GenerateKeyAsync(KeyRef.Sig, RsaAttributes.Create(RsaSize.Rsa2048), token));

        Assert.Equal([0x00, 0xCA, 0x00, 0x6E], LastCommand(connection)[..4]);
    }

    [Theory]
    [InlineData(Uif.On, UserPresenceBasis.PolicyRequires)]
    [InlineData(Uif.Fixed, UserPresenceBasis.PolicyRequires)]
    [InlineData(Uif.Cached, UserPresenceBasis.PolicyMayRequire)]
    [InlineData(Uif.CachedFixed, UserPresenceBasis.PolicyMayRequire)]
    [InlineData(Uif.Off, null)]
    public async Task SignAsync_MapsSignatureUifToNotification(
        Uif uif,
        UserPresenceBasis? expectedBasis)
    {
        var connection = CreateInitializedConnectionWithUifs(
            sig: uif,
            dec: null,
            aut: null,
            att: null,
            CryptoResponse());
        var prompt = new RecordingUserPresencePrompt(connection);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            new SessionCreationOptions { UserPresencePrompt = prompt },
            TestContext.Current.CancellationToken);
        int commandsBeforeOperation = connection.TransmittedCommands.Count;

        _ = await session.SignAsync(
            "message"u8.ToArray(),
            HashAlgorithmName.SHA256,
            TestContext.Current.CancellationToken);

        Assert.Equal(0, connection.TransmittedCommands.Count(command =>
            command[1] == 0xCA && command[2] == 0x00 && command[3] == (byte)DataObject.UifSig));

        if (expectedBasis is null)
        {
            Assert.Empty(prompt.Requested);
            Assert.Empty(prompt.Resolved);
            return;
        }

        var requested = Assert.Single(prompt.Requested);
        Assert.Equal("OpenPGP", requested.Context.Application);
        Assert.Equal(UserPresenceOperations.OpenPgp.Sign, requested.Context.Operation);
        Assert.Equal("Sig", requested.Context.Scope);
        Assert.Equal(expectedBasis, requested.Context.Basis);
        Assert.Equal(commandsBeforeOperation, requested.CommandCount);

        var resolved = Assert.Single(prompt.Resolved);
        Assert.Same(requested.Context, resolved.Context);
        Assert.Equal(UserPresenceOutcome.Completed, resolved.Outcome);
        Assert.Equal(CancellationToken.None, resolved.CancellationToken);
        Assert.Equal(commandsBeforeOperation + 1, resolved.CommandCount);
    }

    [Fact]
    public async Task CryptoOperations_UseTheirRelevantKeyRefScopes()
    {
        var connection = CreateInitializedConnectionWithUifs(
            Uif.On,
            Uif.On,
            Uif.On,
            att: null,
            CryptoResponse(),
            CryptoResponse(),
            CryptoResponse());
        var prompt = new RecordingUserPresencePrompt(connection);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            new SessionCreationOptions { UserPresencePrompt = prompt },
            TestContext.Current.CancellationToken);

        _ = await session.SignAsync(
            "sign"u8.ToArray(),
            HashAlgorithmName.SHA256,
            TestContext.Current.CancellationToken);
        byte[] ciphertext = [0x01, 0x02];
        ReadOnlyMemory<byte> decrypted = await session.DecryptAsync(
            ciphertext,
            TestContext.Current.CancellationToken);
        _ = await session.AuthenticateAsync(
            "authenticate"u8.ToArray(),
            HashAlgorithmName.SHA256,
            TestContext.Current.CancellationToken);

        Assert.Equal(["Sig", "Dec", "Aut"], prompt.Requested.Select(entry => entry.Context.Scope));
        Assert.Equal(
            [UserPresenceOperations.OpenPgp.Sign, UserPresenceOperations.OpenPgp.Decrypt, UserPresenceOperations.OpenPgp.Authenticate],
            prompt.Requested.Select(entry => entry.Context.Operation));
        Assert.Equal(new byte[] { 0x01, 0x02, 0x03 }, decrypted.ToArray());
        Assert.All(prompt.Requested, entry =>
        {
            Assert.Equal("OpenPGP", entry.Context.Application);
            Assert.Equal(UserPresenceBasis.PolicyRequires, entry.Context.Basis);
        });
        Assert.All(prompt.Resolved, entry => Assert.Equal(UserPresenceOutcome.Completed, entry.Outcome));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SignAsync_WhenUifReadFails_NotifiesMayRequireAndStillSigns(bool loggerThrows)
    {
        var connection = CreateInitializedConnection([0x6A, 0x88], CryptoResponse());
        var prompt = new RecordingUserPresencePrompt(connection);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            new SessionCreationOptions { UserPresencePrompt = prompt },
            TestContext.Current.CancellationToken);

        if (loggerThrows)
        {
            // Replace this session's diagnostic logger only; don't change the process-global factory.
            var loggerField = typeof(OpenPgpSession).GetField("_logger", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("Missing session logger.");
            loggerField.SetValue(session, new ThrowingUifLogger());
        }

        var signature = await session.SignAsync(
            "message"u8.ToArray(),
            HashAlgorithmName.SHA256,
            TestContext.Current.CancellationToken);

        Assert.Equal([0x01, 0x02, 0x03], signature.ToArray());
        Assert.Equal(UserPresenceBasis.PolicyMayRequire, Assert.Single(prompt.Requested).Context.Basis);
        Assert.Equal(UserPresenceOutcome.Completed, Assert.Single(prompt.Resolved).Outcome);
        Assert.Contains(connection.TransmittedCommands, command =>
            command[1] == (byte)Ins.Pso && command[2] == 0x9E && command[3] == 0x9A);
    }

    [Fact]
    public async Task SignAsync_WhenUifIsEmpty_NotifiesMayRequireAndStillSigns()
    {
        var connection = CreateInitializedConnection(OkResponse(), CryptoResponse());
        var prompt = new RecordingUserPresencePrompt(connection);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            new SessionCreationOptions { UserPresencePrompt = prompt },
            TestContext.Current.CancellationToken);

        var signature = await session.SignAsync(
            "message"u8.ToArray(),
            HashAlgorithmName.SHA256,
            TestContext.Current.CancellationToken);

        Assert.Equal([0x01, 0x02, 0x03], signature.ToArray());
        Assert.Equal(UserPresenceBasis.PolicyMayRequire, Assert.Single(prompt.Requested).Context.Basis);
        Assert.Equal(UserPresenceOutcome.Completed, Assert.Single(prompt.Resolved).Outcome);
        Assert.Contains(connection.TransmittedCommands, command =>
            command[1] == 0xCA && command[2] == 0x00 && command[3] == (byte)DataObject.UifSig);
        Assert.Contains(connection.TransmittedCommands, command =>
            command[1] == (byte)Ins.Pso && command[2] == 0x9E && command[3] == 0x9A);
    }

    [Fact]
    public async Task SignAsync_WhenRequestCallbackFails_DoesNotTransmitCryptoApduOrResolve()
    {
        var expected = new InvalidOperationException("prompt failed");
        var connection = CreateInitializedConnectionWithUifs(
            Uif.On,
            dec: null,
            aut: null,
            att: null,
            CryptoResponse());
        var prompt = new RecordingUserPresencePrompt(connection, expected);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            new SessionCreationOptions { UserPresencePrompt = prompt },
            TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => session.SignAsync(
            "message"u8.ToArray(),
            HashAlgorithmName.SHA256,
            TestContext.Current.CancellationToken));

        Assert.Same(expected, exception);
        Assert.DoesNotContain(connection.TransmittedCommands, command =>
            command[1] == (byte)Ins.Pso && command[2] == 0x9E && command[3] == 0x9A);
        Assert.Empty(prompt.Resolved);
    }

    [Fact]
    public async Task SignAsync_WhenCancelledAfterRequest_ResolvesAsCancelledWithoutTransmittingCryptoApdu()
    {
        using var cancellationSource = new CancellationTokenSource();
        var connection = CreateInitializedConnectionWithUifs(
            Uif.On,
            dec: null,
            aut: null,
            att: null,
            CryptoResponse());
        var prompt = new RecordingUserPresencePrompt(
            connection,
            cancelAfterRequest: cancellationSource);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            new SessionCreationOptions { UserPresencePrompt = prompt },
            TestContext.Current.CancellationToken);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.SignAsync(
            "message"u8.ToArray(),
            HashAlgorithmName.SHA256,
            cancellationSource.Token));

        Assert.Equal(UserPresenceOutcome.Cancelled, Assert.Single(prompt.Resolved).Outcome);
        Assert.Equal(CancellationToken.None, prompt.Resolved[0].CancellationToken);
        Assert.DoesNotContain(connection.TransmittedCommands, command =>
            command[1] == (byte)Ins.Pso && command[2] == 0x9E && command[3] == 0x9A);
    }

    [Fact]
    public async Task AttestKeyAsync_UsesAttestationUifAndResolvesFailure()
    {
        var connection = CreateInitializedConnectionWithUifs(
            sig: null,
            dec: null,
            aut: null,
            att: Uif.On,
            [0x6A, 0x80]);
        var prompt = new RecordingUserPresencePrompt(connection);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            new SessionCreationOptions { UserPresencePrompt = prompt },
            TestContext.Current.CancellationToken);

        _ = await Assert.ThrowsAsync<ApduException>(() =>
            session.AttestKeyAsync(KeyRef.Sig, TestContext.Current.CancellationToken));

        var requested = Assert.Single(prompt.Requested);
        Assert.Equal("Att", requested.Context.Scope);
        Assert.Equal(UserPresenceOperations.OpenPgp.AttestKey, requested.Context.Operation);
        Assert.Equal(UserPresenceBasis.PolicyRequires, requested.Context.Basis);
        Assert.Equal(UserPresenceOutcome.Failed, Assert.Single(prompt.Resolved).Outcome);
        Assert.DoesNotContain(connection.TransmittedCommands, command =>
            command[1] == 0xCA && command[3] == (byte)DataObject.UifAtt);
        Assert.Contains(connection.TransmittedCommands, command => command[1] == (byte)Ins.GetAttestation);
    }

    [Fact]
    public async Task SetUifAsync_UpdatesPolicyUsedBySubsequentOperation()
    {
        var connection = CreateInitializedConnectionWithUifs(
            Uif.Off,
            dec: null,
            aut: null,
            att: null,
            OkResponse(),
            CryptoResponse());
        var prompt = new RecordingUserPresencePrompt(connection);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            new SessionCreationOptions { UserPresencePrompt = prompt },
            TestContext.Current.CancellationToken);

        await session.SetUifAsync(KeyRef.Sig, Uif.On, TestContext.Current.CancellationToken);
        _ = await session.SignAsync(
            "message"u8.ToArray(),
            HashAlgorithmName.SHA256,
            TestContext.Current.CancellationToken);

        Assert.Equal(UserPresenceBasis.PolicyRequires, Assert.Single(prompt.Requested).Context.Basis);
        Assert.DoesNotContain(connection.TransmittedCommands.Skip(3), command =>
            command[1] == 0xCA && command[3] == (byte)DataObject.UifSig);
    }

    [Theory]
    [InlineData(KeyMutation.Generate)]
    [InlineData(KeyMutation.Import)]
    [InlineData(KeyMutation.Delete)]
    public async Task KeyMutationRefresh_ClearsSetUifPolicyOverride(KeyMutation mutation)
    {
        byte[][] trailingResponses = mutation switch
        {
            KeyMutation.Generate =>
            [
                OkResponse(),
                OkResponse(),
                RsaPublicKeyResponse(),
                ApplicationRelatedDataResponse(Uif.Off),
                CryptoResponse()
            ],
            KeyMutation.Import =>
            [
                OkResponse(), // algorithm attributes
                OkResponse(), // import, chained in two short APDUs
                OkResponse(),
                OkResponse(),
                ApplicationRelatedDataResponse(Uif.Off),
                CryptoResponse()
            ],
            KeyMutation.Delete =>
            [
                OkResponse(),
                OkResponse(),
                OkResponse(),
                ApplicationRelatedDataResponse(Uif.Off),
                CryptoResponse()
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(mutation))
        };
        var connection = CreateInitializedConnectionWithUifs(
            Uif.Off,
            dec: null,
            aut: null,
            att: null,
            trailingResponses);
        var prompt = new RecordingUserPresencePrompt(connection);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            new SessionCreationOptions { UserPresencePrompt = prompt },
            TestContext.Current.CancellationToken);

        await session.SetUifAsync(KeyRef.Sig, Uif.On, TestContext.Current.CancellationToken);
        using var rsa = RSA.Create(2048);
        using var importKey = RSAPrivateKey.CreateFromRSA(rsa);
        await (mutation switch
        {
            KeyMutation.Generate => session.GenerateKeyAsync(
                KeyRef.Sig,
                RsaAttributes.Create(RsaSize.Rsa2048),
                TestContext.Current.CancellationToken),
            KeyMutation.Import => session.PutKeyAsync(
                KeyRef.Sig,
                importKey,
                TestContext.Current.CancellationToken),
            KeyMutation.Delete => session.DeleteKeyAsync(KeyRef.Sig, TestContext.Current.CancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation))
        });
        _ = await session.SignAsync(
            "message"u8.ToArray(),
            HashAlgorithmName.SHA256,
            TestContext.Current.CancellationToken);

        Assert.Empty(prompt.Requested);
        Assert.Empty(prompt.Resolved);
    }

    [Theory]
    [InlineData(SignatureOperation.Sign)]
    [InlineData(SignatureOperation.Authenticate)]
    public async Task SignatureOperation_WhenResolutionFailsAfterSuccess_PropagatesResolutionException(
        SignatureOperation operation)
    {
        var expected = new InvalidOperationException("resolution failed");
        var connection = CreateInitializedConnectionWithUifs(
            Uif.On,
            dec: null,
            aut: Uif.On,
            att: null,
            CryptoResponse());
        var prompt = new RecordingUserPresencePrompt(connection, resolutionException: expected);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            new SessionCreationOptions { UserPresencePrompt = prompt },
            TestContext.Current.CancellationToken);

        InvalidOperationException actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            RunSignatureOperationAsync(session, operation, TestContext.Current.CancellationToken));

        Assert.Same(expected, actual);
        Assert.Equal(UserPresenceOutcome.Completed, Assert.Single(prompt.Resolved).Outcome);
    }

    [Theory]
    [InlineData(SignatureEncoding.RsaRaw)]
    [InlineData(SignatureEncoding.EdDsaRaw)]
    [InlineData(SignatureEncoding.EcdsaDer)]
    public async Task FormatResolveAndTransferSignatureAsync_OnSuccess_PreservesTransferredBuffer(
        SignatureEncoding encoding)
    {
        byte[] ownedRawResponse = [0x01, 0x02, 0x03, 0x04, 0x90, 0x00];
        byte[] originalRawResponse = ownedRawResponse.ToArray();

        ReadOnlyMemory<byte> signature = await OpenPgpSession.FormatResolveAndTransferSignatureAsync(
            CreateSignatureAttributes(KeyRef.Sig, encoding),
            ownedRawResponse,
            () => ValueTask.CompletedTask);

        byte[] expected = encoding is SignatureEncoding.EcdsaDer
            ? [0x30, 0x08, 0x02, 0x02, 0x01, 0x02, 0x02, 0x02, 0x03, 0x04]
            : [0x01, 0x02, 0x03, 0x04];
        Assert.Equal(expected, signature.ToArray());
        Assert.True(MemoryMarshal.TryGetArray(signature, out ArraySegment<byte> segment));
        byte[] backingArray = Assert.IsType<byte[]>(segment.Array);
        if (encoding is SignatureEncoding.EcdsaDer)
        {
            Assert.NotSame(ownedRawResponse, backingArray);
            Assert.All(ownedRawResponse, value => Assert.Equal(0, value));
        }
        else
        {
            Assert.Same(ownedRawResponse, backingArray);
            Assert.Equal(originalRawResponse, ownedRawResponse);
        }
    }

    [Theory]
    [InlineData(SignatureEncoding.RsaRaw)]
    [InlineData(SignatureEncoding.EdDsaRaw)]
    [InlineData(SignatureEncoding.EcdsaDer)]
    public async Task FormatResolveAndTransferSignatureAsync_WhenResolutionFails_ZeroesOwnedRawResponse(
        SignatureEncoding encoding)
    {
        byte[] ownedRawResponse = [0x01, 0x02, 0x03, 0x04, 0x90, 0x00];
        var expected = new InvalidOperationException("resolution failed");

        InvalidOperationException actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OpenPgpSession.FormatResolveAndTransferSignatureAsync(
                CreateSignatureAttributes(KeyRef.Sig, encoding),
                ownedRawResponse,
                () => ValueTask.FromException(expected)));

        Assert.Same(expected, actual);
        Assert.All(ownedRawResponse, value => Assert.Equal(0, value));
    }

    [Theory]
    // r and s have the high bit set, so each INTEGER needs a 0x00 pad.
    [InlineData(KeyType.P256, "80" + "[11x31]" + "FF" + "[22x31]",
        "3046" + "022100" + "80" + "[11x31]" + "022100" + "FF" + "[22x31]")]
    // Leading zero bytes are removed; s keeps one 0x00 because its next byte has the high bit set.
    [InlineData(KeyType.P256, "00007F" + "[33x29]" + "0080" + "[44x30]",
        "3042" + "021E" + "7F" + "[33x29]" + "0220" + "0080" + "[44x30]")]
    // An all-zero r is the single-byte INTEGER 0.
    [InlineData(KeyType.P256, "[00x32]" + "[00x31]" + "05", "3006" + "020100" + "020105")]
    [InlineData(KeyType.P384, "C0" + "[55x47]" + "[01x48]",
        "3065" + "023100" + "C0" + "[55x47]" + "0230" + "[01x48]")]
    // 136 content bytes need the long-form 0x81 sequence length.
    [InlineData(KeyType.P521, "01" + "[FFx65]" + "01" + "[AAx65]",
        "308188" + "0242" + "01" + "[FFx65]" + "0242" + "01" + "[AAx65]")]
    public async Task FormatResolveAndTransferSignatureAsync_Ecdsa_WritesDerSequence(
        KeyType keyType, string rawSignature, string expectedDer)
    {
        byte[] ownedRawResponse = [.. Convert.FromHexString(ExpandHex(rawSignature)), 0x90, 0x00];

        ReadOnlyMemory<byte> signature = await OpenPgpSession.FormatResolveAndTransferSignatureAsync(
            EcAttributes.Create(KeyRef.Sig, keyType),
            ownedRawResponse,
            () => ValueTask.CompletedTask);

        Assert.Equal(ExpandHex(expectedDer), Convert.ToHexString(signature.Span));
    }

    [Theory]
    [InlineData(new byte[] { 0x90, 0x00 })]
    [InlineData(new byte[] { 0x01, 0x90, 0x00 })]
    public async Task FormatResolveAndTransferSignatureAsync_WhenFormattingFails_ZeroesOwnedRawResponseWithoutResolving(
        byte[] ownedRawResponse)
    {
        var resolved = false;

        _ = await Assert.ThrowsAsync<BadResponseException>(() =>
            OpenPgpSession.FormatResolveAndTransferSignatureAsync(
                EcAttributes.Create(KeyRef.Sig, KeyType.P256),
                ownedRawResponse,
                () =>
                {
                    resolved = true;
                    return ValueTask.CompletedTask;
                }));

        Assert.False(resolved);
        Assert.All(ownedRawResponse, value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task DecryptAsync_X25519_WrapsRfc7748PeerPointInCipherDo()
    {
        // RFC 7748 §6.1 Bob public key and shared secret. The fake supplies the response;
        // the assertion qualifies SDK framing and response transfer, not device agreement.
        byte[] point = Curve25519TestVectors.X25519BobPublicKey;
        byte[] secret = Curve25519TestVectors.X25519SharedSecret;
        var connection = new RecordingSmartCardConnection(
            [OkResponse(), VersionResponse(), ApplicationRelatedDataResponse(dec: Uif.Off,
                decipherAttributes: EcAttributes.Create(KeyRef.Dec, KeyType.X25519)), [.. secret, 0x90, 0x00]]);
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        var result = await session.DecryptAsync(point, token);

        byte[] command = Assert.Single(connection.TransmittedCommands.Skip(3));
        Assert.Equal([0x00, 0x2A, 0x80, 0x86], command[..4]);
        Assert.Equal([0xA6, 0x25, 0x7F, 0x49, 0x22, 0x86, 0x20, .. point], CommandData(command).ToArray());
        Assert.Equal(secret, result.ToArray());
    }

    [Theory]
    // 65-byte uncompressed point: short-form lengths throughout.
    [InlineData(KeyType.P256, 65, "A646" + "7F4943" + "8641")]
    // 133-byte point: every length needs the long form.
    [InlineData(KeyType.P521, 133, "A6818C" + "7F498188" + "868185")]
    public async Task DecryptAsync_Ecdh_WrapsPeerPointInCipherDo(KeyType keyType, int pointLength, string expectedHeaders)
    {
        byte[] point = [0x04, .. Enumerable.Range(1, pointLength - 1).Select(static value => (byte)value)];
        var connection = new RecordingSmartCardConnection(
            [OkResponse(), VersionResponse(), ApplicationRelatedDataResponse(dec: Uif.Off,
                decipherAttributes: EcAttributes.Create(KeyRef.Dec, keyType)), [0x01, 0x02, 0x90, 0x00]]);
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        _ = await session.DecryptAsync(point, token);

        byte[] command = Assert.Single(connection.TransmittedCommands.Skip(3));
        Assert.Equal([0x00, 0x2A, 0x80, 0x86], command[..4]);
        Assert.Equal(expectedHeaders + Convert.ToHexString(point), Convert.ToHexString(CommandData(command)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResolveAndCopyDecipherResponseAsync_ClearsOwnedBytesAndNeverClearsInput(bool resolutionFails)
    {
        byte[] source = [0x34, 0x56, 0x90, 0x00];
        var response = new ApduResponse(source);
        var raw = response.RawData;
        var command = new ApduCommand(0, 0x2A, 0x80, 0x86);
        var expected = new InvalidOperationException("resolution failed");
        if (resolutionFails)
        {
            var actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                OpenPgpSession.ResolveAndCopyDecipherResponseAsync(response, command,
                    () => ValueTask.FromException(expected)));
            Assert.Same(expected, actual);
        }
        else
        {
            Memory<byte> plaintext = await OpenPgpSession.ResolveAndCopyDecipherResponseAsync(response, command,
                () => ValueTask.CompletedTask);
            Assert.Equal(new byte[] { 0x34, 0x56 }, plaintext.ToArray());
            CryptographicOperations.ZeroMemory(plaintext.Span);
        }

        Assert.All(raw.ToArray(), value => Assert.Equal(0, value));
        Assert.Equal([0x34, 0x56, 0x90, 0x00], source);
    }

    [Fact]
    public async Task ResolveAndCopyDecipherResponseAsync_WhenCardRejects_ClearsOwnedBytesAndPreservesStatus()
    {
        var response = new ApduResponse(new byte[] { 0x34, 0x56, 0x69, 0x82 });
        var retainedBytes = response.RawData;
        var command = new ApduCommand(0, 0x2A, 0x80, 0x86);

        var error = await Assert.ThrowsAsync<ApduException>(() =>
            OpenPgpSession.ResolveAndCopyDecipherResponseAsync(response, command,
                () => throw new InvalidOperationException("A rejected command cannot resolve as Completed.")));

        Assert.Equal((short)0x6982, error.StatusWord);
        Assert.All(retainedBytes.ToArray(), value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task DecryptAsync_WhenResolutionFailsAfterSuccess_PropagatesResolutionException()
    {
        var expected = new InvalidOperationException("resolution failed");
        var connection = CreateInitializedConnectionWithUifs(
            sig: null,
            dec: Uif.On,
            aut: null,
            att: null,
            CryptoResponse());
        var prompt = new RecordingUserPresencePrompt(connection, resolutionException: expected);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            new SessionCreationOptions { UserPresencePrompt = prompt },
            TestContext.Current.CancellationToken);

        InvalidOperationException actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            session.DecryptAsync(new byte[] { 0x01, 0x02 }, TestContext.Current.CancellationToken));

        Assert.Same(expected, actual);
        Assert.Equal(UserPresenceOutcome.Completed, Assert.Single(prompt.Resolved).Outcome);
    }

    [Fact]
    public async Task DecryptAsync_WhenCardResolutionAndLoggingFail_PreservesExactApduErrorAndClearsBuffers()
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = CreateInitializedConnectionWithUifs(sig: null, dec: Uif.On, aut: null, att: null);
        var callbackFailure = new InvalidOperationException("Resolution callback failed.");
        var loggerFailure = new InvalidOperationException("Resolution logger failed.");
        var prompt = new RecordingUserPresencePrompt(connection, resolutionException: callbackFailure);
        await using var session = await OpenPgpSession.CreateAsync(connection,
            new SessionCreationOptions { UserPresencePrompt = prompt }, token);
        var backend = new DecipherRejectionBackend();
        var field = typeof(OpenPgpSession).GetField("_backend", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Missing session backend.");
        field.SetValue(session, backend);

        // Observe the instance at the throw site before notification cleanup can replace it.
        ApduException? original = null;
        void Capture(object? sender, FirstChanceExceptionEventArgs args)
        {
            if (args.Exception is ApduException { StatusWord: 0x6982, Ins: 0x2A, P1: 0x80, P2: 0x86 } decipher)
                Interlocked.CompareExchange(ref original, decipher, null);
        }

        using var factory = new FailingResolutionLoggerFactory(loggerFailure);
        using var logging = YubiKitLogging.UseTemporary(factory);
        byte[] ciphertext = [0x12, 0x34];
        AppDomain.CurrentDomain.FirstChanceException += Capture;
        ApduException actual;
        try
        {
            actual = await Assert.ThrowsAsync<ApduException>(() => session.DecryptAsync(ciphertext, token));
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= Capture;
        }

        Assert.NotNull(original);
        Assert.Same(original, actual); // The captured exception matched the SW and DECIPHER header above.
        Assert.Equal<byte?>(0x00, actual.Cla);
        Assert.Same(callbackFailure, actual.Data["UserPresenceResolutionException"]);
        Assert.Same(loggerFailure, actual.Data["UserPresenceLoggingException"]);
        Assert.Equal(UserPresenceOutcome.Failed, Assert.Single(prompt.Resolved).Outcome);
        Assert.All(backend.Response.RawData.ToArray(), value => Assert.Equal(0, value));
        Assert.Equal(new byte[3], backend.CommandData.ToArray());
        Assert.Equal(new byte[] { 0x12, 0x34 }, ciphertext);
    }

    [Fact]
    public async Task SignAsync_WhenOperationAndResolutionFail_PreservesOperationException()
    {
        var connection = CreateInitializedConnectionWithUifs(
            Uif.On,
            dec: null,
            aut: null,
            att: null,
            [0x6A, 0x80]);
        var prompt = new RecordingUserPresencePrompt(
            connection,
            resolutionException: new InvalidOperationException("resolution failed"));
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            new SessionCreationOptions { UserPresencePrompt = prompt },
            TestContext.Current.CancellationToken);

        ApduException actual = await Assert.ThrowsAsync<ApduException>(() => session.SignAsync(
            "message"u8.ToArray(),
            HashAlgorithmName.SHA256,
            TestContext.Current.CancellationToken));

        Assert.Equal(unchecked((short)0x6A80), actual.StatusWord);
        Assert.Single(prompt.Resolved);
    }

    [Fact]
    public async Task VerifyPinAsync_TransmitsVerifyWithUserPinPayload()
    {
        var connection = CreateInitializedConnection(
            [0x81, 0x01, 0x00, 0x90, 0x00], // F9 explicitly disables KDF.
            OkResponse());
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        await session.VerifyPinAsync(
            "123456"u8.ToArray(),
            cancellationToken: TestContext.Current.CancellationToken);

        var command = LastCommand(connection);
        Assert.Equal(0x00, command[0]);
        Assert.Equal(0x20, command[1]); // VERIFY
        Assert.Equal(0x00, command[2]);
        Assert.Equal(0x81, command[3]); // User PIN for signing
        Assert.Equal("123456"u8.ToArray(), CommandData(command).ToArray());
    }

    [Fact]
    public async Task VerifyPinAsync_ExtendedWithDistinctKdfSalts_SendsUserHashToReference82()
    {
        using var kdf = new KdfIterSaltedS2k
        {
            HashAlgorithm = KdfHashAlgorithm.Sha256,
            IterationCount = 32,
            SaltUser = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 },
            SaltReset = new byte[] { 8, 7, 6, 5, 4, 3, 2, 1 },
        };
        var connection = CreateInitializedConnection([.. kdf.ToBytes(), 0x90, 0x00], OkResponse());
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        await session.VerifyPinAsync("123456"u8.ToArray(), useExtendedMode: true, cancellationToken: token);

        byte[] command = LastCommand(connection);
        Assert.Equal([0x00, 0x20, 0x00, 0x82], command[..4]);
        Assert.Equal(kdf.Process(Pw.User, "123456"u8), CommandData(command).ToArray());
    }

    [Fact]
    public async Task VerifyPinAsync_WhenF9ReadIsRejected_DoesNotSendVerify()
    {
        var connection = CreateInitializedConnection([0x69, 0x82]);
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        var error = await Assert.ThrowsAsync<ApduException>(() => session.VerifyPinAsync("123456"u8.ToArray(), cancellationToken: token));

        Assert.Equal((short)0x6982, error.StatusWord);
        Assert.Equal([0, (byte)Ins.GetData, 0, (byte)DataObject.Kdf], Assert.Single(connection.TransmittedCommands.Skip(3))[..4]);
    }

    [Fact]
    public async Task GetKdfAsync_ReadsAgainAndDoesNotOwnReturnedObject()
    {
        using var configuredKdf = new KdfIterSaltedS2k
        {
            HashAlgorithm = KdfHashAlgorithm.Sha256,
            IterationCount = 32,
            SaltUser = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 },
        };
        var connection = CreateInitializedConnection(
            [.. configuredKdf.ToBytes(), 0x90, 0x00],
            [0x81, 0x01, 0x00, 0x90, 0x00]);
        var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        using var first = Assert.IsType<KdfIterSaltedS2k>(await session.GetKdfAsync(TestContext.Current.CancellationToken));
        using var second = Assert.IsType<KdfNone>(await session.GetKdfAsync(TestContext.Current.CancellationToken));
        ReadOnlyMemory<byte> salt = first.SaltUser;
        Assert.Contains(salt.ToArray(), value => value != 0);

        await session.DisposeAsync();

        Assert.Equal(configuredKdf.SaltUser.ToArray(), salt.ToArray());
    }

    [Fact]
    public async Task SetKdfAsync_WhenWriteFails_ClearsPayloadAndDoesNotDisposeInput()
    {
        byte[] encoded = [0x81, 0x01, 0x00];
        var connection = CreateInitializedConnection([0x69, 0x85]);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);
        var kdf = new TrackingKdf(encoded);
        var error = await Assert.ThrowsAsync<ApduException>(() => session.SetKdfAsync(kdf, TestContext.Current.CancellationToken));
        Assert.Equal((short)0x6985, error.StatusWord);
        Assert.Equal([0x81, 0x01, 0x00], CommandData(LastCommand(connection)).ToArray());
        Assert.All(encoded, value => Assert.Equal(0, value));
        await session.DisposeAsync();
        Assert.False(kdf.Disposed);
    }

    [Fact]
    public async Task SetKeyFingerprintAsync_AfterDisposal_InvalidLengthThrowsObjectDisposedBeforeValidation()
    {
        var connection = CreateInitializedConnection();
        var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);
        await session.DisposeAsync();
        int transmissionsBeforeCall = connection.TransmittedCommands.Count;

        var exception = await Assert.ThrowsAsync<ObjectDisposedException>(
            () => session.SetKeyFingerprintAsync(
                KeyRef.Sig,
                ReadOnlyMemory<byte>.Empty,
                TestContext.Current.CancellationToken));

        Assert.Equal(typeof(OpenPgpSession).FullName, exception.ObjectName);
        Assert.Equal(transmissionsBeforeCall, connection.TransmittedCommands.Count);
    }

    // SHA-256("abc") from FIPS 180-2 appendix B.1.
    private const string Sha256AbcHex = "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD";

    [Theory]
    [InlineData(SignatureOperation.Sign, "002A9E9A")]
    [InlineData(SignatureOperation.Authenticate, "00880000")]
    public async Task DigestOperation_RsaSha256_SendsDigestInfoApdu(SignatureOperation operation, string header)
    {
        var token = TestContext.Current.CancellationToken;
        byte[] digest = Convert.FromHexString(Sha256AbcHex);
        var (session, connection) = await CreateDigestSessionAsync(RsaAttributes.Create(RsaSize.Rsa2048), token);
        await using var ownedSession = session;

        _ = await RunDigestOperationAsync(session, operation, digest, HashAlgorithmName.SHA256, token);

        Assert.Equal(
            header + "33" + "3031300D060960864801650304020105000420" + Sha256AbcHex + "00",
            Convert.ToHexString(LastCommand(connection)));
    }

    [Theory]
    [InlineData(SignatureOperation.Sign, "002A9E9A")]
    [InlineData(SignatureOperation.Authenticate, "00880000")]
    public async Task DigestOperation_EcdsaSha256_SendsDigestUnchanged(SignatureOperation operation, string header)
    {
        var token = TestContext.Current.CancellationToken;
        byte[] digest = Convert.FromHexString(Sha256AbcHex);
        var (session, connection) = await CreateDigestSessionAsync(
            EcAttributes.Create(operation is SignatureOperation.Sign ? KeyRef.Sig : KeyRef.Aut, KeyType.P256), token);
        await using var ownedSession = session;

        _ = await RunDigestOperationAsync(session, operation, digest, HashAlgorithmName.SHA256, token);

        Assert.Equal(header + "20" + Sha256AbcHex + "00", Convert.ToHexString(LastCommand(connection)));
    }

    [Theory]
    [InlineData(SignatureOperation.Sign, "SHA1", "3021300906052B0E03021A05000414")]
    [InlineData(SignatureOperation.Sign, "SHA256", "3031300D060960864801650304020105000420")]
    [InlineData(SignatureOperation.Sign, "SHA384", "3041300D060960864801650304020205000430")]
    [InlineData(SignatureOperation.Sign, "SHA512", "3051300D060960864801650304020305000440")]
    [InlineData(SignatureOperation.Authenticate, "SHA1", "3021300906052B0E03021A05000414")]
    [InlineData(SignatureOperation.Authenticate, "SHA256", "3031300D060960864801650304020105000420")]
    [InlineData(SignatureOperation.Authenticate, "SHA384", "3041300D060960864801650304020205000430")]
    [InlineData(SignatureOperation.Authenticate, "SHA512", "3051300D060960864801650304020305000440")]
    public async Task DigestOperation_Rsa_PrefixesDigestInfoForEachHash(
        SignatureOperation operation, string hashName, string prefix)
    {
        var token = TestContext.Current.CancellationToken;
        var hashAlgorithm = new HashAlgorithmName(hashName);
        byte[] digest = HashAbc(hashAlgorithm);
        var (session, connection) = await CreateDigestSessionAsync(RsaAttributes.Create(RsaSize.Rsa2048), token);
        await using var ownedSession = session;

        _ = await RunDigestOperationAsync(session, operation, digest, hashAlgorithm, token);

        Assert.Equal(prefix + Convert.ToHexString(digest), Convert.ToHexString(CommandData(LastCommand(connection))));
    }

    [Theory]
    [InlineData(SignatureOperation.Sign)]
    [InlineData(SignatureOperation.Authenticate)]
    public async Task DigestOperation_P256WithSha512_SendsAllDigestBytes(SignatureOperation operation)
    {
        var token = TestContext.Current.CancellationToken;
        byte[] digest = SHA512.HashData("abc"u8);
        var (session, connection) = await CreateDigestSessionAsync(
            EcAttributes.Create(operation is SignatureOperation.Sign ? KeyRef.Sig : KeyRef.Aut, KeyType.P256), token);
        await using var ownedSession = session;

        _ = await RunDigestOperationAsync(session, operation, digest, HashAlgorithmName.SHA512, token);

        Assert.Equal(digest, CommandData(LastCommand(connection)).ToArray());
    }

    [Theory]
    [InlineData(SignatureOperation.Sign, false)]
    [InlineData(SignatureOperation.Sign, true)]
    [InlineData(SignatureOperation.Authenticate, false)]
    [InlineData(SignatureOperation.Authenticate, true)]
    public async Task DigestOperation_MatchesMessageOperationBytes(SignatureOperation operation, bool ecdsa)
    {
        var token = TestContext.Current.CancellationToken;
        KeyRef keyRef = operation is SignatureOperation.Sign ? KeyRef.Sig : KeyRef.Aut;
        AlgorithmAttributes attributes = ecdsa
            ? EcAttributes.Create(keyRef, KeyType.P256)
            : RsaAttributes.Create(RsaSize.Rsa2048);
        var (session, connection) = await CreateDigestSessionAsync(attributes, token, responses: 2);
        await using var ownedSession = session;
        byte[] message = "abc"u8.ToArray();

        ReadOnlyMemory<byte> fromMessage = operation is SignatureOperation.Sign
            ? await session.SignAsync(message, HashAlgorithmName.SHA384, token)
            : await session.AuthenticateAsync(message, HashAlgorithmName.SHA384, token);
        byte[] messageCommand = LastCommand(connection);
        ReadOnlyMemory<byte> fromDigest = await RunDigestOperationAsync(
            session, operation, SHA384.HashData(message), HashAlgorithmName.SHA384, token);

        Assert.Equal(messageCommand, LastCommand(connection));
        Assert.Equal(fromMessage.ToArray(), fromDigest.ToArray());
    }

    [Theory]
    [InlineData(SignatureOperation.Sign)]
    [InlineData(SignatureOperation.Authenticate)]
    public async Task DigestOperation_DoesNotModifyCallerDigest(SignatureOperation operation)
    {
        var token = TestContext.Current.CancellationToken;
        byte[] digest = Convert.FromHexString(Sha256AbcHex);
        var (session, _) = await CreateDigestSessionAsync(RsaAttributes.Create(RsaSize.Rsa2048), token);
        await using var ownedSession = session;

        _ = await RunDigestOperationAsync(session, operation, digest, HashAlgorithmName.SHA256, token);

        Assert.Equal(Sha256AbcHex, Convert.ToHexString(digest));
    }

    public static TheoryData<SignatureOperation, string> UnsupportedDigestKeys() => new()
    {
        { SignatureOperation.Sign, "Ed25519" },
        { SignatureOperation.Sign, "Ecdh" },
        { SignatureOperation.Sign, "Unmodeled" },
        { SignatureOperation.Authenticate, "Ed25519" },
        { SignatureOperation.Authenticate, "Ecdh" },
        { SignatureOperation.Authenticate, "Unmodeled" },
    };

    [Theory]
    [MemberData(nameof(UnsupportedDigestKeys))]
    public async Task DigestOperation_UnsupportedKey_ThrowsBeforePromptOrApdu(SignatureOperation operation, string key)
    {
        var token = TestContext.Current.CancellationToken;
        KeyRef keyRef = operation is SignatureOperation.Sign ? KeyRef.Sig : KeyRef.Aut;
        AlgorithmAttributes attributes = key switch
        {
            "Ed25519" => EcAttributes.Create(keyRef, KeyType.Ed25519),
            "Ecdh" => EcAttributes.Create(KeyRef.Dec, KeyType.P256),
            _ => AlgorithmAttributes.Parse([0x42, 0x01, 0x02]),
        };

        await AssertDigestRejectedBeforePromptOrApduAsync<NotSupportedException>(
            attributes, operation, Convert.FromHexString(Sha256AbcHex), HashAlgorithmName.SHA256, token);
    }

    [Theory]
    [InlineData(SignatureOperation.Sign, "MD5")]
    [InlineData(SignatureOperation.Sign, "SHA3-256")]
    [InlineData(SignatureOperation.Sign, null)]
    [InlineData(SignatureOperation.Authenticate, "MD5")]
    [InlineData(SignatureOperation.Authenticate, "SHA3-256")]
    [InlineData(SignatureOperation.Authenticate, null)]
    public async Task DigestOperation_UnsupportedHash_ThrowsBeforePromptOrApdu(
        SignatureOperation operation, string? hashName)
    {
        var token = TestContext.Current.CancellationToken;
        HashAlgorithmName hashAlgorithm = hashName is null ? default : new HashAlgorithmName(hashName);

        await AssertDigestRejectedBeforePromptOrApduAsync<NotSupportedException>(
            RsaAttributes.Create(RsaSize.Rsa2048), operation, new byte[32], hashAlgorithm, token);
    }

    [Theory]
    [InlineData(SignatureOperation.Sign, false, 31)]
    [InlineData(SignatureOperation.Sign, true, 33)]
    [InlineData(SignatureOperation.Authenticate, false, 0)]
    [InlineData(SignatureOperation.Authenticate, true, 64)]
    public async Task DigestOperation_WrongDigestLength_ThrowsArgumentExceptionBeforePromptOrApdu(
        SignatureOperation operation, bool ecdsa, int length)
    {
        var token = TestContext.Current.CancellationToken;
        AlgorithmAttributes attributes = ecdsa
            ? EcAttributes.Create(operation is SignatureOperation.Sign ? KeyRef.Sig : KeyRef.Aut, KeyType.P256)
            : RsaAttributes.Create(RsaSize.Rsa2048);

        var exception = await AssertDigestRejectedBeforePromptOrApduAsync<ArgumentException>(
            attributes, operation, new byte[length], HashAlgorithmName.SHA256, token);

        Assert.Equal("digest", exception.ParamName);
    }

    private static async Task<TException> AssertDigestRejectedBeforePromptOrApduAsync<TException>(
        AlgorithmAttributes attributes,
        SignatureOperation operation,
        byte[] digest,
        HashAlgorithmName hashAlgorithm,
        CancellationToken cancellationToken)
        where TException : Exception
    {
        var connection = new RecordingSmartCardConnection(
            OkResponse(),
            VersionResponse(),
            ApplicationRelatedDataResponse(
                sig: Uif.On, aut: Uif.On, signatureAttributes: attributes, authenticationAttributes: attributes),
            CryptoResponse());
        var prompt = new RecordingUserPresencePrompt(connection);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            new SessionCreationOptions { UserPresencePrompt = prompt },
            cancellationToken);
        int commandsBefore = connection.TransmittedCommands.Count;

        var exception = await Assert.ThrowsAsync<TException>(
            () => RunDigestOperationAsync(session, operation, digest, hashAlgorithm, cancellationToken));

        Assert.Equal(commandsBefore, connection.TransmittedCommands.Count);
        Assert.Empty(prompt.Requested);
        return exception;
    }

    private static async Task<(OpenPgpSession Session, RecordingSmartCardConnection Connection)> CreateDigestSessionAsync(
        AlgorithmAttributes attributes,
        CancellationToken cancellationToken,
        int responses = 1)
    {
        var connection = new RecordingSmartCardConnection([
            OkResponse(),
            VersionResponse(),
            ApplicationRelatedDataResponse(
                sig: Uif.Off, aut: Uif.Off, signatureAttributes: attributes, authenticationAttributes: attributes),
            .. Enumerable.Range(0, responses).Select(_ => CryptoResponse())
        ]);
        var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: cancellationToken);
        return (session, connection);
    }

    private static Task<ReadOnlyMemory<byte>> RunDigestOperationAsync(
        OpenPgpSession session,
        SignatureOperation operation,
        ReadOnlyMemory<byte> digest,
        HashAlgorithmName hashAlgorithm,
        CancellationToken cancellationToken) =>
        operation switch
        {
            SignatureOperation.Sign => session.SignDigestAsync(digest, hashAlgorithm, cancellationToken),
            SignatureOperation.Authenticate => session.AuthenticateDigestAsync(digest, hashAlgorithm, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };

    private static byte[] HashAbc(HashAlgorithmName hashAlgorithm) =>
        hashAlgorithm.Name switch
        {
            "SHA1" => SHA1.HashData("abc"u8),
            "SHA256" => SHA256.HashData("abc"u8),
            "SHA384" => SHA384.HashData("abc"u8),
            "SHA512" => SHA512.HashData("abc"u8),
            _ => throw new ArgumentOutOfRangeException(nameof(hashAlgorithm))
        };

    private static RecordingSmartCardConnection CreateInitializedConnection(params byte[][] trailingResponses) =>
        new([OkResponse(), VersionResponse(), ApplicationRelatedDataResponse(), .. trailingResponses]);

    [Fact]
    public async Task SetKdfAsync_WithoutKdfCapability_ThrowsNotSupportedBeforeWrite()
    {
        var connection = new RecordingSmartCardConnection(
            OkResponse(), VersionResponse(), ApplicationRelatedDataResponse(kdfSupported: false));
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);
        var kdf = new TrackingKdf([0x81, 0x01, 0x00]);

        await Assert.ThrowsAsync<NotSupportedException>(() => session.SetKdfAsync(kdf, token));

        Assert.Equal(3, connection.TransmittedCommands.Count);
    }

    [Fact]
    public async Task AttestationCertificateOperations_BelowAttestationFirmware_ThrowNotSupportedBeforeSending()
    {
        var connection = new RecordingSmartCardConnection(
            OkResponse(), [0x05, 0x01, 0x00, 0x90, 0x00], ApplicationRelatedDataResponse());
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);
        using var certificate = CreateSelfSignedCertificate();

        await Assert.ThrowsAsync<NotSupportedException>(() => session.GetCertificateAsync(KeyRef.Att, token));
        await Assert.ThrowsAsync<NotSupportedException>(() => session.PutCertificateAsync(KeyRef.Att, certificate, token));
        await Assert.ThrowsAsync<NotSupportedException>(() => session.DeleteCertificateAsync(KeyRef.Att, token));

        Assert.Equal(3, connection.TransmittedCommands.Count);
    }

    private static X509Certificate2 CreateSelfSignedCertificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=OpenPGP attestation gate", key, HashAlgorithmName.SHA256);
        return request.CreateSelfSigned(
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public async Task LegacyFirmware_UsesBuiltInAlgorithmsAndRejectsUnsupportedUifBeforeWrite()
    {
        var connection = new RecordingSmartCardConnection(OkResponse(), [0x04, 0x04, 0x00, 0x90, 0x00], ApplicationRelatedDataResponse());
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);
        var algorithms = await session.GetSupportedAlgorithmsAsync(token);
        Assert.Equal([KeyRef.Sig, KeyRef.Dec, KeyRef.Aut], algorithms.Select(algorithm => algorithm.KeyRef).ToArray());
        Assert.All(algorithms, algorithm => Assert.Equal(2048, Assert.IsType<RsaAttributes>(algorithm.Attributes).NLen));
        await Assert.ThrowsAsync<NotSupportedException>(() => session.SetUifAsync(KeyRef.Sig, Uif.Cached, token));
        await Assert.ThrowsAsync<NotSupportedException>(() => session.SetUifAsync(KeyRef.Att, Uif.On, token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.GetChallengeAsync(256, token));
        Assert.Equal(3, connection.TransmittedCommands.Count);
    }

    [Fact]
    public async Task Initialize_WithExplicitOverride_DoesNotConsultCacheOrSendGetVersion()
    {
        var connection = new RecordingSmartCardConnection(OkResponse(), ApplicationRelatedDataResponse());
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateWithDeviceInfoAsync(connection,
            new SessionCreationOptions { FirmwareVersionOverride = new FirmwareVersion(4, 3, 5) },
            () => throw new InvalidOperationException("The override bypasses cached metadata."), token);

        Assert.False(session.IsSupported(OpenPgpSession.Features.Ec));
        Assert.Equal([0xA4, 0xCA], connection.TransmittedCommands.Select(command => command[1]).ToArray());
    }

    [Fact]
    public async Task Initialize_WithUnsuccessfulVersionRead_UsesOptimisticFeaturesButStillReadsAppData()
    {
        var connection = new RecordingSmartCardConnection(OkResponse(), [0x69, 0x85], ApplicationRelatedDataResponse());
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        Assert.True(session.IsSupported(OpenPgpSession.Features.Unverify));
        Assert.Equal([0xA4, 0xF1, 0xCA], connection.TransmittedCommands.Select(command => command[1]).ToArray());
    }

    [Theory]
    [InlineData(VersionQualifierType.Final, false, false)]
    [InlineData(null, false, false)]
    [InlineData(VersionQualifierType.Beta, false, true)]
    [InlineData((VersionQualifierType)3, false, true)]
    [InlineData(VersionQualifierType.Beta, true, false)]
    public async Task Initialize_ScpEligibilityKeepsNumericForcedShortFraming(
        VersionQualifierType? qualifier, bool useOverride, bool expectHandshake)
    {
        var token = TestContext.Current.CancellationToken;
        var numeric = new FirmwareVersion(5, 2, 0);
        var info = default(DeviceInfo) with { FirmwareVersion = numeric };
        if (qualifier is { } type)
            info = info with { VersionQualifier = new VersionQualifier(numeric, type, 0) };
        using var recording = new RecordingSmartCardConnection(OkResponse(), [0x69, 0x82]);
        using var connection = new ExtendedProbeConnection(recording);
        using var keys = Scp03KeyParameters.Default;
        var options = new SessionCreationOptions
        {
            FirmwareVersionOverride = useOverride ? numeric : null,
            ProtocolConfiguration = new ProtocolConfiguration { ForceShortApdus = true },
            ScpKeyParameters = keys,
        };

        Task Create() => OpenPgpSession.CreateWithDeviceInfoAsync(connection, options,
            () => useOverride ? throw new InvalidOperationException("Override must bypass cached metadata.") : info, token);
        if (expectHandshake)
        {
            var error = await Assert.ThrowsAsync<ApduException>(Create);
            Assert.Equal((short)0x6982, error.StatusWord);
            Assert.Equal([0xA4, 0x50], recording.TransmittedCommands.Select(command => command[1]).ToArray());
            var initialize = recording.TransmittedCommands[^1];
            Assert.Equal(8, initialize[4]); // Short Lc despite an extended-capable reader.
            Assert.Equal(14, initialize.Length);
        }
        else
        {
            await Assert.ThrowsAsync<NotSupportedException>(Create);
            Assert.Equal(0xA4, Assert.Single(recording.TransmittedCommands)[1]);
        }
    }

    [Theory]
    [InlineData("6985")]
    [InlineData("0000009000")]
    public async Task Initialize_UnknownAppletVersion_AttemptsScpAndPropagatesHandshakeRejection(string version)
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = new RecordingSmartCardConnection(OkResponse(), Convert.FromHexString(version), [0x69, 0x82]);
        using var keys = Scp03KeyParameters.Default;
        var error = await Assert.ThrowsAsync<ApduException>(() => OpenPgpSession.CreateAsync(connection,
            new SessionCreationOptions { ScpKeyParameters = keys }, token));

        Assert.Equal((short)0x6982, error.StatusWord);
        Assert.Equal([0xA4, 0xF1, 0x50], connection.TransmittedCommands.Select(command => command[1]).ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Initialize_PreviewOverrideAdmitsScpWhileAppletVersionControlsFraming(bool usePreviewOverride)
    {
        var token = TestContext.Current.CancellationToken;
        using var recording = new RecordingSmartCardConnection(OkResponse(), [0x05, 0x02, 0, 0x90, 0], [0x69, 0x82]);
        using var connection = new ExtendedProbeConnection(recording);
        using var keys = Scp03KeyParameters.Default;
        var options = new SessionCreationOptions
        {
            FirmwareVersionOverride = usePreviewOverride ? FirmwareVersion.Default : null,
            ProtocolConfiguration = new ProtocolConfiguration { ForceShortApdus = true },
            ScpKeyParameters = keys,
        };

        Task Create() => OpenPgpSession.CreateAsync(connection, options, token);
        if (usePreviewOverride)
        {
            var error = await Assert.ThrowsAsync<ApduException>(Create);
            Assert.Equal((short)0x6982, error.StatusWord);
            Assert.Equal([0xA4, 0xF1, 0x50], recording.TransmittedCommands.Select(command => command[1]).ToArray());
            Assert.Equal(8, recording.TransmittedCommands[^1][4]);
            Assert.Equal(14, recording.TransmittedCommands[^1].Length);
        }
        else
        {
            await Assert.ThrowsAsync<NotSupportedException>(Create);
            Assert.Equal([0xA4, 0xF1], recording.TransmittedCommands.Select(command => command[1]).ToArray());
        }
    }

    private sealed class ExtendedProbeConnection(RecordingSmartCardConnection inner) : ISmartCardConnection
    {
        public Transport Transport => inner.Transport;
        public ConnectionType Type => inner.Type;
        public bool SupportsExtendedApdu() => true;
        public Task<ReadOnlyMemory<byte>> TransmitAndReceiveAsync(ReadOnlyMemory<byte> command, CancellationToken cancellationToken = default) =>
            inner.TransmitAndReceiveAsync(command, cancellationToken);
        public IDisposable BeginTransaction(CancellationToken cancellationToken = default) => inner.BeginTransaction(cancellationToken);
        public void Dispose() => inner.Dispose();
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    [Theory]
    [InlineData(0x20, 1)] // unrelated VERIFY error
    [InlineData(0xE6, 3)] // TERMINATE refusal
    [InlineData(0x44, 4)] // ACTIVATE refusal
    public async Task ResetAsync_WhenCommandIsRejected_StopsAtThatCommand(byte instruction, int precedingSuccesses)
    {
        byte[][] responses = [PwStatusResponse(), [0x69, 0x83], [0x69, 0x83], OkResponse(), OkResponse()];
        var connection = CreateInitializedConnection([.. responses.Take(precedingSuccesses), [0x6A, 0x80]]);
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        var error = await Assert.ThrowsAsync<ApduException>(() => session.ResetAsync(token));

        Assert.Equal((short)0x6A80, error.StatusWord);
        Assert.Equal(4 + precedingSuccesses, connection.TransmittedCommands.Count);
        Assert.Equal(instruction, LastCommand(connection)[1]);
    }

    [Theory]
    [InlineData(0x81)]
    [InlineData(0x83)]
    public async Task ResetAsync_CardAcceptsBlockingPin_ThrowsInvalidOperationBeforeTerminate(byte p2)
    {
        byte[][] blockingResponses = p2 == 0x81 ? [OkResponse()] : [[0x69, 0x83], OkResponse()];
        var connection = CreateInitializedConnection([PwStatusResponse(), .. blockingResponses]);
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        await Assert.ThrowsAsync<InvalidOperationException>(() => session.ResetAsync(token));

        Assert.Equal([0x00, 0x20, 0x00, p2], LastCommand(connection)[..4]);
        Assert.DoesNotContain(connection.TransmittedCommands, command => command[1] is 0xE6 or 0x44);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResetAsync_ConfirmedReset_ReselectsAndRequiresSuccessfulRefresh(bool refreshFails)
    {
        var connection = CreateInitializedConnection(PwStatusResponse(), [0x69, 0x83], [0x69, 0x83],
            OkResponse(), OkResponse(), OkResponse(), VersionResponse(),
            refreshFails ? [0x6A, 0x80] : ApplicationRelatedDataResponse(), PwStatusResponse());
        var token = TestContext.Current.CancellationToken;
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        if (refreshFails)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => session.ResetAsync(token));
            Assert.Equal((short)0x6A80, Assert.IsType<ApduException>(error.InnerException).StatusWord);
            Assert.False(session.IsInitialized);
            await Assert.ThrowsAsync<ObjectDisposedException>(() => session.GetPinStatusAsync(token));
        }
        else
        {
            await session.ResetAsync(token);
            Assert.True(session.IsInitialized);
            Assert.False(session.IsAuthenticated);
            Assert.Equal(3, (await session.GetPinStatusAsync(token)).AttemptsUser);
        }

        Assert.Equal([0xCA, 0x20, 0x20, 0xE6, 0x44, 0xA4, 0xF1, 0xCA],
            connection.TransmittedCommands.Skip(3).Take(8).Select(command => command[1]).ToArray());
    }

    /// <summary>Expands "[ABx3]" into "ABABAB"; other characters are copied unchanged.</summary>
    private static string ExpandHex(string pattern) =>
        System.Text.RegularExpressions.Regex.Replace(pattern, "\\[([0-9A-F]{2})x([0-9]+)\\]",
            match => string.Concat(Enumerable.Repeat(match.Groups[1].Value, int.Parse(match.Groups[2].Value,
                System.Globalization.CultureInfo.InvariantCulture))));

    private static RecordingSmartCardConnection CreateCertificateReadConnection(KeyRef keyRef, byte[] response) =>
        keyRef is KeyRef.Att
            ? CreateInitializedConnection(response)
            : CreateInitializedConnection(OkResponse(), response);

    private static void AssertCertificateReadCommands(RecordingSmartCardConnection connection, KeyRef keyRef)
    {
        byte[][] commands = connection.TransmittedCommands.Skip(3).ToArray();
        Assert.Equal(keyRef is KeyRef.Att ? 1 : 2, commands.Length);
        if (keyRef is not KeyRef.Att)
        {
            Assert.Equal([0x00, 0xA5, (byte)(3 - (byte)keyRef), 0x04], commands[0][..4]);
            Assert.Equal([0x60, 0x04, 0x5C, 0x02, 0x7F, 0x21], CommandData(commands[0]).ToArray());
        }

        byte[] expectedReadHeader = keyRef is KeyRef.Att
            ? [0x00, 0xCA, 0x00, 0xFC]
            : [0x00, 0xCA, 0x7F, 0x21];
        Assert.Equal(expectedReadHeader, commands[^1][..4]);
    }

    private static RecordingSmartCardConnection CreateInitializedConnectionWithUifs(
        Uif? sig,
        Uif? dec,
        Uif? aut,
        Uif? att,
        params byte[][] trailingResponses) =>
        new([
            OkResponse(),
            VersionResponse(),
            ApplicationRelatedDataResponse(sig, dec, aut, att),
            .. trailingResponses
        ]);

    private static Task<ReadOnlyMemory<byte>> RunSignatureOperationAsync(
        OpenPgpSession session,
        SignatureOperation operation,
        CancellationToken cancellationToken) =>
        operation switch
        {
            SignatureOperation.Sign => session.SignAsync(
                "message"u8.ToArray(),
                HashAlgorithmName.SHA256,
                cancellationToken),
            SignatureOperation.Authenticate => session.AuthenticateAsync(
                "message"u8.ToArray(),
                HashAlgorithmName.SHA256,
                cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };

    private static AlgorithmAttributes CreateSignatureAttributes(KeyRef keyRef, SignatureEncoding encoding) =>
        encoding switch
        {
            SignatureEncoding.RsaRaw => RsaAttributes.Create(RsaSize.Rsa2048),
            SignatureEncoding.EdDsaRaw => EcAttributes.Create(keyRef, KeyType.Ed25519),
            SignatureEncoding.EcdsaDer => EcAttributes.Create(keyRef, KeyType.P256),
            _ => throw new ArgumentOutOfRangeException(nameof(encoding))
        };

    private static byte[] LastCommand(RecordingSmartCardConnection connection) =>
        connection.TransmittedCommands[^1];

    private static ReadOnlySpan<byte> CommandData(byte[] command) =>
        // Short APDU format: CLA INS P1 P2 Lc Data; the recorder reports SupportsExtendedApdu=false.
        command.AsSpan(5, command[4]);

    public enum KeyMutation
    {
        Generate,
        Import,
        Delete
    }

    public enum SignatureOperation
    {
        Sign,
        Authenticate
    }

    public enum SignatureEncoding
    {
        RsaRaw,
        EdDsaRaw,
        EcdsaDer
    }

    private sealed class TrackingKdf(byte[] encoding) : Kdf
    {
        public bool Disposed { get; private set; }
        public override int Algorithm => 0;

        public override byte[] Process(Pw pw, ReadOnlySpan<byte> pin) =>
            pin.ToArray();

        public override byte[] ToBytes() => encoding;

        public override void Dispose() => Disposed = true;
    }

    private sealed class DecipherRejectionBackend : IOpenPgpBackend
    {
        public ApduResponse Response { get; } = new(new byte[] { 0x56, 0x78, 0x69, 0x82 });
        public ReadOnlyMemory<byte> CommandData { get; private set; }
        public Task SelectForInitializationAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FirmwareVersion?> ReadVersionAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ApduResponse> SendAsync(ApduCommand command, bool throwOnError = true,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.False(throwOnError);
            Assert.True(CryptographicOperations.FixedTimeEquals([0x00, 0x12, 0x34], command.Data.Span));
            CommandData = command.Data;
            return Task.FromResult(Response);
        }
    }

    private sealed class FailingResolutionLoggerFactory(Exception failure) : ILoggerFactory, ILogger
    {
        public ILogger CreateLogger(string categoryName) =>
            categoryName.EndsWith(".UserPresenceNotification", StringComparison.Ordinal)
                ? this : NullLogger.Instance;
        public void AddProvider(ILoggerProvider provider) { }
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => throw failure;
    }

    private sealed class ThrowingUifLogger : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (exception is ApduException)
                throw new InvalidOperationException("UIF diagnostics failed.");
        }
    }

    private sealed class RecordingUserPresencePrompt(
        RecordingSmartCardConnection connection,
        Exception? requestException = null,
        CancellationTokenSource? cancelAfterRequest = null,
        Exception? resolutionException = null) : IUserPresencePrompt
    {
        public List<(UserPresenceContext Context, int CommandCount)> Requested { get; } = [];

        public List<(
            UserPresenceContext Context,
            UserPresenceOutcome Outcome,
            CancellationToken CancellationToken,
            int CommandCount)> Resolved
        { get; } = [];

        public ValueTask OnUserPresenceRequestedAsync(
            UserPresenceContext context,
            CancellationToken cancellationToken)
        {
            Requested.Add((context, connection.TransmittedCommands.Count));
            cancelAfterRequest?.Cancel();
            return requestException is null
                ? ValueTask.CompletedTask
                : ValueTask.FromException(requestException);
        }

        public ValueTask OnUserPresenceResolvedAsync(
            UserPresenceContext context,
            UserPresenceOutcome outcome,
            CancellationToken cancellationToken)
        {
            Resolved.Add((context, outcome, cancellationToken, connection.TransmittedCommands.Count));
            return resolutionException is null
                ? ValueTask.CompletedTask
                : ValueTask.FromException(resolutionException);
        }
    }

    // SW 9000: successful APDU response with no data.
    private static byte[] OkResponse() => [0x90, 0x00];

    // OpenPGP version response: BCD 5.8.0 followed by SW 9000.
    private static byte[] VersionResponse() => [0x05, 0x08, 0x00, 0x90, 0x00];

    private static byte[] PwStatusResponse() => [0x00, 0x7F, 0x7F, 0x7F, 0x03, 0x00, 0x03, 0x90, 0x00];

    private static byte[] UifResponse(Uif uif) => [(byte)uif, (byte)GeneralFeatureManagement.Button, 0x90, 0x00];

    private static byte[] CryptoResponse() => [0x01, 0x02, 0x03, 0x90, 0x00];

    // A 7F49 public-key template holding the given fields, followed by SW 9000.
    private static byte[] PublicKeyResponse(ReadOnlySpan<byte> fields)
    {
        using var writer = new TlvWriter();
        writer.Write(0x7F49, fields);
        return [.. writer.Encode(), 0x90, 0x00];
    }

    // An RSA 2048 public-key template: a placeholder modulus of 256 0xC5 bytes and exponent 65537.
    private static byte[] RsaPublicKeyResponse() =>
        PublicKeyResponse([0x81, 0x82, 0x01, 0x00, .. Enumerable.Repeat((byte)0xC5, 256), 0x82, 0x03, 0x01, 0x00, 0x01]);

    private static byte[] ApplicationRelatedDataResponse(
        Uif? sig = null,
        Uif? dec = null,
        Uif? aut = null,
        Uif? att = null,
        AlgorithmAttributes? decipherAttributes = null,
        bool attributesChangeable = true,
        byte userLimit = 0x7F,
        bool kdfSupported = true,
        AlgorithmAttributes? attestationAttributes = null,
        byte[]? aid = null,
        byte[]? extendedCapabilities = null,
        AlgorithmAttributes? signatureAttributes = null,
        AlgorithmAttributes? authenticationAttributes = null) =>
        [.. BuildApplicationRelatedData(sig, dec, aut, att, decipherAttributes, attributesChangeable, userLimit, kdfSupported,
            attestationAttributes, aid, extendedCapabilities, signatureAttributes, authenticationAttributes), 0x90, 0x00];

    private static byte[] BuildApplicationRelatedData(Uif? sig, Uif? dec, Uif? aut, Uif? att,
        AlgorithmAttributes? decipherAttributes, bool attributesChangeable, byte userLimit, bool kdfSupported,
        AlgorithmAttributes? attestationAttributes, byte[]? aid, byte[]? extendedCapabilities,
        AlgorithmAttributes? signatureAttributes = null, AlgorithmAttributes? authenticationAttributes = null)
    {
        // AID: D276000124010304000612345678 (OpenPGP v3.4, Yubico, serial 12345678).
        aid ??= [0xD2, 0x76, 0x00, 0x01, 0x24, 0x01, 0x03, 0x04, 0x00, 0x06, 0x12, 0x34, 0x56, 0x78];
        byte[] historicalBytes = [0x00, 0x73, 0x00, 0x01, 0x80, 0x05, 0x90, 0x00];
        byte[] rsa2048Attributes = [0x01, 0x08, 0x00, 0x00, 0x11, 0x00];
        byte capabilityFlags = attributesChangeable ? (byte)0x75 : (byte)0x71;
        if (!kdfSupported)
            capabilityFlags &= unchecked((byte)~(byte)ExtendedCapabilityFlags.Kdf);
        extendedCapabilities ??= [capabilityFlags, 0x00, 0x00, 0xFF, 0x04, 0x80, 0x00, 0xFF, 0x00, 0x00];
        byte[] pwStatus = [0x00, userLimit, 0x7F, 0x7F, 0x03, 0x00, 0x03];
        var fingerprints = new byte[60];
        var caFingerprints = new byte[60];
        var generationTimes = new byte[12];

        using var writer = new TlvWriter();
        using (writer.PushNested(0x6E))
        {
            writer.Write(0x4F, aid);
            writer.Write(0x5F52, historicalBytes);
            using (writer.PushNested(0x73))
            {
                writer.Write(0xC0, extendedCapabilities);
                writer.Write(0xC1, signatureAttributes?.ToBytes() ?? rsa2048Attributes);
                writer.Write(0xC2, decipherAttributes?.ToBytes() ?? rsa2048Attributes);
                writer.Write(0xC3, authenticationAttributes?.ToBytes() ?? rsa2048Attributes);
                if (attestationAttributes is not null)
                    writer.Write(0xDA, attestationAttributes.ToBytes());
                writer.Write(0xC4, pwStatus);
                writer.Write(0xC5, fingerprints);
                writer.Write(0xC6, caFingerprints);
                writer.Write(0xCD, generationTimes);
                WriteUif(writer, DataObject.UifSig, sig);
                WriteUif(writer, DataObject.UifDec, dec);
                WriteUif(writer, DataObject.UifAut, aut);
                WriteUif(writer, DataObject.UifAtt, att);
            }
        }

        return writer.Encode();
    }

    private static void WriteUif(TlvWriter writer, DataObject dataObject, Uif? uif)
    {
        if (uif is { } value)
            writer.Write((int)dataObject, value.ToBytes());
    }
}