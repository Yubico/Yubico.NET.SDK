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
using System.Security.Cryptography;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.Oath.Backend;
using Yubico.YubiKit.Tests.Shared;

namespace Yubico.YubiKit.Oath.UnitTests;

public sealed class OathResponseTests
{
    private static readonly byte[] Salt = [1, 2, 3, 4];
    private static byte[] Select() => [0x79, 3, 5, 7, 0, 0x71, 4, .. Salt, 0x90, 0];
    private static ApduResponse Response(byte[] raw)
    {
        try { return new ApduResponse(raw); }
        finally { CryptographicOperations.ZeroMemory(raw); }
    }

    [Theory]
    [InlineData(0x6984)]
    [InlineData(0x6A80)]
    public async Task ValidateAsync_DeviceRejection_PreservesStatusWithoutClaimingIncorrectPassword(int status)
    {
        var connection = new RecordingSmartCardConnection(
            [.. Select()[..^2], 0x74, 8, 1, 2, 3, 4, 5, 6, 7, 8, 0x90, 0],
            [(byte)(status >> 8), (byte)status]);
        await using var session = await OathSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        byte[] key = new byte[16];
        try
        {
            var failure = await Assert.ThrowsAsync<OathException>(() => session.ValidateAsync(key, TestContext.Current.CancellationToken));
            Assert.Equal(unchecked((short)status), failure.StatusWord);
            Assert.Equal(unchecked((short)status), Assert.IsAssignableFrom<ApduException>(failure.InnerException).StatusWord);
            Assert.DoesNotContain("password is incorrect", failure.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            foreach (byte[] command in connection.TransmittedCommands)
                CryptographicOperations.ZeroMemory(command);
        }
    }

    [Theory]
    [InlineData(20)]
    [InlineData(32)]
    [InlineData(64)]
    [InlineData(48)] // Structure must not be limited to the currently modeled algorithms.
    public async Task CalculateAsync_FullResponse_ReturnsOnlyOwnedHmac(int length)
    {
        byte[] hmac = new byte[length];
        Array.Fill(hmac, (byte)0xA5);
        var backend = new ResponseBackend(_ => Response([0x75, (byte)(length + 1), 6, .. hmac, 0x90, 0]));
        await using var session = await CreateAsync(backend);
        var credential = CredentialFor(session);
        byte[] challenge = [1, 2, 3];
        IOathSession consumer = session;
        Memory<byte> result = await consumer.CalculateAsync(credential, challenge, TestContext.Current.CancellationToken);
        Memory<byte> second = default;
        try
        {
            Assert.True(CryptographicOperations.FixedTimeEquals(hmac, result.Span));
            second = await consumer.CalculateAsync(credential, challenge, TestContext.Current.CancellationToken);
            CryptographicOperations.ZeroMemory(result.Span);
            Assert.True(CryptographicOperations.FixedTimeEquals(hmac, second.Span));
            Assert.Equal(new byte[] { 1, 2, 3 }, challenge);
            AssertCleared(backend.LastResponse);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(result.Span);
            CryptographicOperations.ZeroMemory(second.Span);
            CryptographicOperations.ZeroMemory(hmac);
        }
    }

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 6 })]
    public async Task CalculateAsync_MissingHeaderOrHmac_ResolvesFailed(byte[] value)
    {
        var backend = new ResponseBackend(_ => Response([0x75, (byte)value.Length, .. value, 0x90, 0]));
        var prompt = new PresencePrompt();
        await using var session = await CreateAsync(backend, prompt: prompt);

        await Assert.ThrowsAsync<BadResponseException>(() => session.CalculateAsync(
            CredentialFor(session, touch: true), new byte[8], TestContext.Current.CancellationToken));

        Assert.Equal(UserPresenceOutcome.Failed, Assert.Single(prompt.Outcomes));
        AssertCleared(backend.LastResponse);
    }

    [Theory]
    [InlineData("success")]
    [InlineData("missing")]
    [InlineData("malformed")]
    [InlineData("mismatch")]
    public async Task ValidateAsync_AllResponsePaths_ClearOriginalWithoutClearingCallerKey(string mode)
    {
        byte[] key = new byte[16];
        Array.Fill(key, (byte)0xA5);
        byte[] firstClientChallenge = [];
        byte[] deviceChallenge = [1, 2, 3, 4, 5, 6, 7, 8];
        byte[] hostProof = HMACSHA1.HashData(key, deviceChallenge);
        var backend = new ResponseBackend(command =>
        {
            // Deliberately script a LIST rejection to exercise status mapping, not device lock behavior.
            if (command.Ins == 0xA1)
                throw ApduException.FromStatusWord(0x6982);

            var reader = new TlvReader(command.Data.Span);
            Assert.True(CryptographicOperations.FixedTimeEquals(hostProof, reader.GetValue(0x75)));
            var clientChallenge = reader.GetValue(0x74);
            if (mode == "mismatch")
                firstClientChallenge = clientChallenge.ToArray();
            else if (firstClientChallenge.Length > 0)
                Assert.False(clientChallenge.SequenceEqual(firstClientChallenge));
            byte[] hmac = HMACSHA1.HashData(key, clientChallenge);
            try
            {
                return Response(mode switch
                {
                    "missing" => [0x78, 1, 1, 0x90, 0],
                    "malformed" => [0x75, 20, 1, 0x90, 0],
                    "mismatch" => [0x75, 20, .. new byte[20], 0x90, 0],
                    _ => [0x75, 20, .. hmac, 0x90, 0]
                });
            }
            finally { CryptographicOperations.ZeroMemory(hmac); }
        });
        await using var session = await CreateAsync(backend, locked: true);
        try
        {
            if (mode == "success")
            {
                await session.ValidateAsync(key, TestContext.Current.CancellationToken);
                Assert.False(session.IsLocked);
            }
            else if (mode == "mismatch")
            {
                await Assert.ThrowsAsync<BadResponseException>(() => session.ValidateAsync(key, TestContext.Current.CancellationToken));
                Assert.True(session.IsLocked);
                AssertCleared(backend.LastResponse);
                int sendsBeforeList = backend.SendCount;
                var listRejection = await Assert.ThrowsAsync<OathException>(() => session.ListCredentialsAsync(TestContext.Current.CancellationToken));
                Assert.Equal(sendsBeforeList + 1, backend.SendCount);
                Assert.Equal(OathFailureReason.Locked, listRejection.Reason);
                Assert.Equal((short)0x6982, listRejection.StatusWord);

                mode = "retry";
                await session.ValidateAsync(key, TestContext.Current.CancellationToken);
                Assert.False(session.IsLocked);
            }
            else
            {
                await Assert.ThrowsAnyAsync<Exception>(() => session.ValidateAsync(key, TestContext.Current.CancellationToken));
                Assert.True(session.IsLocked);
            }
            Assert.All(key, value => Assert.Equal(0xA5, value));
            AssertCleared(backend.LastResponse);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(hostProof);
            CryptographicOperations.ZeroMemory(firstClientChallenge);
        }
    }

    [Theory]
    [InlineData(0x22, OathType.Totp, OathHashAlgorithm.Sha256)]
    [InlineData(0x11, OathType.Hotp, OathHashAlgorithm.Sha1)]
    [InlineData(0x23, OathType.Totp, OathHashAlgorithm.Sha512)]
    [InlineData(0x4F, (OathType)0x40, (OathHashAlgorithm)0x0F)] // Unknown values are preserved, not rejected.
    public async Task ListCredentialsAsync_TypeAlgorithmByte_FillsTypeAndHashAlgorithm(
        byte typeByte, OathType expectedType, OathHashAlgorithm expectedAlgorithm)
    {
        var backend = new ResponseBackend(_ => Response([0x72, 2, typeByte, 0x61, 0x90, 0]));
        await using var session = await CreateAsync(backend);

        var credential = Assert.Single(await session.ListCredentialsAsync(TestContext.Current.CancellationToken));

        Assert.Equal(expectedType, credential.OathType);
        Assert.Equal(expectedAlgorithm, credential.HashAlgorithm);
        Assert.Null(credential.Digits);
    }

    [Fact]
    public async Task CalculateAllAsync_TruncatedResponse_FillsDigitsWithoutHashAlgorithm()
    {
        var backend = new ResponseBackend(_ => Response([0x71, 1, 0x61, 0x76, 5, 8, 0, 0, 0, 0x2A, 0x90, 0]));
        await using var session = await CreateAsync(backend);

        var result = Assert.Single(await session.CalculateAllAsync(30, TestContext.Current.CancellationToken));

        Assert.Equal(8, result.Key.Digits);
        Assert.Null(result.Key.HashAlgorithm);
    }

    [Theory]
    [InlineData(0x77, new byte[] { 6 }, 6)]
    [InlineData(0x7C, new byte[] { 8 }, 8)]
    [InlineData(0x77, new byte[] { }, null)]
    [InlineData(0x7C, new byte[] { 5 }, null)]
    [InlineData(0x7C, new byte[] { 9 }, null)]
    [InlineData(0x77, new byte[] { 6, 0 }, null)]
    public async Task CalculateAllAsync_NoCodeMarker_FillsDigitsOnlyFromSingleValidByte(
        byte tag, byte[] value, int? expectedDigits)
    {
        var backend = new ResponseBackend(_ => Response([0x71, 1, 0x61, tag, (byte)value.Length, .. value, 0x90, 0]));
        await using var session = await CreateAsync(backend);

        var result = Assert.Single(await session.CalculateAllAsync(30, TestContext.Current.CancellationToken));

        Assert.Equal(expectedDigits, result.Key.Digits);
        Assert.Null(result.Key.HashAlgorithm);
    }

    [Fact]
    public async Task RenameCredentialAsync_PreservesHashAlgorithmAndDigits()
    {
        var backend = new ResponseBackend(command => command.Ins == OathConstants.InsList
            ? Response([0x72, 4, 0x22, .. "old"u8, 0x90, 0])
            : Response([0x90, 0]));
        await using var session = await CreateAsync(backend);
        var listed = Assert.Single(await session.ListCredentialsAsync(TestContext.Current.CancellationToken));
        var credential = new Credential(session.DeviceId, listed.Id, null, "old", OathType.Totp, 30, null)
        {
            HashAlgorithm = listed.HashAlgorithm,
            Digits = 7
        };

        var renamed = await session.RenameCredentialAsync(credential, null, "new", TestContext.Current.CancellationToken);

        Assert.Equal(OathHashAlgorithm.Sha256, renamed.HashAlgorithm);
        Assert.Equal(7, renamed.Digits);
    }

    [Theory]
    [InlineData(new byte[] { 0x72, 0 })]
    [InlineData(new byte[] { 0x72, 1, 0x21 })]
    public async Task ListCredentialsAsync_MissingRequiredEntryData_ThrowsBadResponse(byte[] data)
    {
        var backend = new ResponseBackend(_ => Response([.. data, 0x90, 0]));
        await using var session = await CreateAsync(backend);
        await Assert.ThrowsAsync<BadResponseException>(() => session.ListCredentialsAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(new byte[] { 0x71, 1, 0x61 })]
    [InlineData(new byte[] { 0x76, 5, 6, 0, 0, 0, 1 })]
    [InlineData(new byte[] { 0x71, 0, 0x77, 0 })]
    [InlineData(new byte[] { 0x71, 1, 0x61, 0x71, 1, 0x62 })]
    [InlineData(new byte[] { 0x71, 1, 0x61, 0x72, 2, 0x21, 0x62 })]
    public async Task CalculateAllAsync_IncompleteEntry_ThrowsAndClearsOriginal(byte[] data)
    {
        var backend = new ResponseBackend(_ => Response([.. data, 0x90, 0]));
        await using var session = await CreateAsync(backend);
        await Assert.ThrowsAsync<BadResponseException>(() => session.CalculateAllAsync(30, TestContext.Current.CancellationToken));
        AssertCleared(backend.LastResponse);
    }

    [Fact]
    public async Task CalculateAllAsync_TlvRunsPastTheEnd_ThrowsBadResponseWithTlvErrorAndClearsOriginal()
    {
        var backend = new ResponseBackend(_ => Response([0x71, 5, 0x61, 0x90, 0]));
        await using var session = await CreateAsync(backend);

        var exception = await Assert.ThrowsAsync<BadResponseException>(() =>
            session.CalculateAllAsync(30, TestContext.Current.CancellationToken));

        Assert.IsType<FormatException>(exception.InnerException);
        AssertCleared(backend.LastResponse);
    }

    [Theory]
    [InlineData(new byte[] { 0x75, 0 })]
    [InlineData(new byte[] { 0x75, 1, 6 })]
    [InlineData(new byte[] { 0x73, 1, 1 })]
    [InlineData(new byte[] { 0x74, 1, 1 })]
    [InlineData(new byte[] { 0x78, 1, 1 })]
    [InlineData(new byte[] { 0x79, 3, 5, 7, 0 })]
    [InlineData(new byte[] { 0x7A, 4, 0, 0, 0, 0 })]
    [InlineData(new byte[] { 0x7B, 1, 1 })]
    public async Task CalculateAllAsync_KnownNonTruncatedResult_RejectsAndClearsOriginal(byte[] value)
    {
        var backend = new ResponseBackend(_ => Response([0x71, 1, 0x61, .. value, 0x90, 0]));
        await using var session = await CreateAsync(backend);
        await Assert.ThrowsAsync<BadResponseException>(() => session.CalculateAllAsync(30, TestContext.Current.CancellationToken));
        AssertCleared(backend.LastResponse);
    }

    [Theory]
    [InlineData(new byte[] { 0x79, 3, 5, 7, 0 })]
    [InlineData(new byte[] { 0x7B, 1, 1 })]
    public async Task CalculateAllAsync_MisplacedKnownMetadata_RejectsAndClearsOriginal(byte[] value)
    {
        var backend = new ResponseBackend(_ => Response([.. value, 0x90, 0]));
        await using var session = await CreateAsync(backend);
        await Assert.ThrowsAsync<BadResponseException>(() => session.CalculateAllAsync(30, TestContext.Current.CancellationToken));
        AssertCleared(backend.LastResponse);
    }

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 6, 0, 0, 1 })]
    [InlineData(new byte[] { 9, 0, 0, 0, 1 })]
    public async Task CalculateAllAsync_InvalidPeriodCannotHideMalformedWireValue(byte[] value)
    {
        var backend = new ResponseBackend(_ => Response([0x71, 3, .. "0/a"u8,
            0x76, (byte)value.Length, .. value, 0x90, 0]));
        await using var session = await CreateAsync(backend);
        await Assert.ThrowsAsync<BadResponseException>(() => session.CalculateAllAsync(30, TestContext.Current.CancellationToken));
        Assert.Equal(1, backend.SendCount);
        AssertCleared(backend.LastResponse);
    }

    [Fact]
    public async Task CalculateAllAsync_InvalidPeriodWithValidWireValue_IsStillOmitted()
    {
        var backend = new ResponseBackend(_ => Response([0x71, 3, .. "0/a"u8,
            0x76, 5, 6, 0, 0, 0, 1, 0x90, 0]));
        await using var session = await CreateAsync(backend);
        Assert.Empty(await session.CalculateAllAsync(30, TestContext.Current.CancellationToken));
        Assert.Equal(1, backend.SendCount);
        AssertCleared(backend.LastResponse);
    }

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 6 })] // Official CALCULATE ALL example: 77 01 06.
    public async Task CalculateAllAsync_HotpMarkerWithOptionalDigitValue_RemainsAHotpEntry(byte[] value)
    {
        var backend = new ResponseBackend(_ => Response([0x71, 1, 0x61,
            0x77, (byte)value.Length, .. value, 0x90, 0]));
        await using var session = await CreateAsync(backend);
        var result = Assert.Single(await session.CalculateAllAsync(30, TestContext.Current.CancellationToken));
        Assert.Equal(OathType.Hotp, result.Key.OathType);
        Assert.False(result.Key.IsTouchRequired);
        Assert.Null(result.Value);
        AssertCleared(backend.LastResponse);
    }

    [Theory]
    [InlineData("success")]
    [InlineData("malformed")]
    [InlineData("followup-failure")]
    [InlineData("followup-cancelled")]
    [InlineData("followup-success")]
    public async Task CalculateAllAsync_ParsingAndFollowupPaths_ClearOriginal(string mode)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        byte[] id = mode.StartsWith("followup", StringComparison.Ordinal) ? "60/a"u8.ToArray() : "a"u8.ToArray();
        var aggregate = Response([0x71, (byte)id.Length, .. id,
            0x76, 5, mode == "malformed" ? (byte)9 : (byte)6, 0, 0, 0, 1, 0x90, 0]);
        var backend = new ResponseBackend(command =>
        {
            if (command.Ins != OathConstants.InsCalculateAll)
                return mode == "followup-success"
                    ? Response([0x76, 5, 6, 0, 0, 0, 2, 0x90, 0])
                    : throw new InvalidOperationException("followup failed");
            if (mode == "followup-cancelled")
                cancellation.Cancel();
            return aggregate;
        });
        await using var session = await CreateAsync(backend);
        if (mode == "success")
        {
            var result = await session.CalculateAllAsync(30, cancellation.Token);
            Assert.Equal("000001", Assert.Single(result).Value?.Value);
        }
        else if (mode == "followup-success")
        {
            var result = await session.CalculateAllAsync(30, cancellation.Token);
            Assert.Equal("000002", Assert.Single(result).Value?.Value);
            Assert.Equal(2, backend.SendCount);
            AssertCleared(backend.LastResponse);
        }
        else if (mode == "followup-cancelled")
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.CalculateAllAsync(30, cancellation.Token));
            Assert.Equal(1, backend.SendCount);
        }
        else if (mode == "malformed")
            await Assert.ThrowsAsync<BadResponseException>(() => session.CalculateAllAsync(30, cancellation.Token));
        else
            await Assert.ThrowsAsync<InvalidOperationException>(() => session.CalculateAllAsync(30, cancellation.Token));
        AssertCleared(aggregate);
    }

    [Fact]
    public async Task CalculateAllAsync_InvalidCustomPeriodValue_DoesNotRecalculate()
    {
        var backend = new ResponseBackend(_ => Response([0x71, 4, .. "60/a"u8, 0x76, 0, 0x90, 0]));
        await using var session = await CreateAsync(backend);
        await Assert.ThrowsAsync<BadResponseException>(() => session.CalculateAllAsync(30, TestContext.Current.CancellationToken));
        Assert.Equal(1, backend.SendCount);
        AssertCleared(backend.LastResponse);
    }

    [Fact]
    public async Task CalculateAllAsync_UnknownExtensionBetweenEntries_DoesNotHideKnownResults()
    {
        var backend = new ResponseBackend(_ => Response([
            0x7D, 1, 0xAA,
            0x71, 1, 0x61, 0x76, 5, 6, 0, 0, 0, 1,
            0x7D, 0,
            0x71, 1, 0x62, 0x77, 0, 0x90, 0]));
        await using var session = await CreateAsync(backend);
        var results = await session.CalculateAllAsync(30, TestContext.Current.CancellationToken);
        Assert.Equal(2, results.Count);
        Assert.Equal("000001", results.Single(item => item.Key.Name == "a").Value?.Value);
        Assert.Null(results.Single(item => item.Key.Name == "b").Value);
        AssertCleared(backend.LastResponse);
    }

    [Theory]
    [InlineData(new byte[] { 0x71, 1, 0x62, 0x76, 5, 6, 0 })] // Value runs past the end of the data.
    [InlineData(new byte[] { 0x76, 5, 6, 0, 0, 0, 1 })] // Response with no credential ID before it.
    [InlineData(new byte[] { 0x71, 1, 0x62, 0x75, 1, 6 })] // Credential ID followed by a full response.
    [InlineData(new byte[] { 0x71, 1, 0x62 })] // Credential ID with no response after it.
    [InlineData(new byte[] { 0x71, 1, 0x62, 0x76, 3, 6, 0, 0 })] // Truncated response of the wrong length.
    public async Task CalculateAllAsync_MalformedLaterEntry_ThrowsBeforeAnyFollowUpCommand(byte[] laterEntry)
    {
        // The first entry has a 60-second period, so on its own it needs a follow-up CALCULATE.
        var backend = new ResponseBackend(_ => Response([0x71, 4, .. "60/a"u8, 0x76, 5, 6, 0, 0, 0, 1,
            .. laterEntry, 0x90, 0]));
        await using var session = await CreateAsync(backend);

        await Assert.ThrowsAsync<BadResponseException>(() => session.CalculateAllAsync(30, TestContext.Current.CancellationToken));

        Assert.Equal(1, backend.SendCount);
        AssertCleared(backend.LastResponse);
    }

    [Fact]
    public async Task CalculateAllAsync_LaterCustomWindowOverflow_ThrowsBeforeAnyFollowUpCommand()
    {
        // The timestamp fits the 30- and 60-second windows, but not the 32-second window of the second entry.
        var aggregate = Response([0x71, 4, .. "60/a"u8, 0x76, 5, 6, 0, 0, 0, 1,
            0x71, 4, .. "32/b"u8, 0x76, 5, 6, 0, 0, 0, 1, 0x90, 0]);
        var backend = new ResponseBackend(command => command.Ins == OathConstants.InsCalculateAll
            ? aggregate
            : Response([0x76, 5, 6, 0, 0, 0, 2, 0x90, 0]));
        await using var session = await CreateAsync(backend);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.CalculateAllAsync(
            9223372036854775799L, TestContext.Current.CancellationToken));

        Assert.Equal(1, backend.SendCount);
        AssertCleared(aggregate);
    }

    [Fact]
    public async Task CalculateAllAsync_MixedEntries_ReturnsEachResultAndRecalculatesCustomPeriodsInOrder()
    {
        var aggregate = Response([
            0x71, 1, 0x61, 0x76, 5, 6, 0, 0, 0, 1,
            0x71, 1, 0x62, 0x77, 0,
            0x71, 1, 0x63, 0x7C, 0,
            0x71, 4, .. "60/d"u8, 0x76, 5, 6, 0, 0, 0, 9,
            0x71, 1, 0x65, 0x7D, 1, 0xAA,
            0x71, 4, .. "15/f"u8, 0x76, 5, 8, 0, 0, 0, 9,
            0x90, 0]);
        var backend = new ResponseBackend(command => command.Ins switch
        {
            OathConstants.InsCalculateAll => aggregate,
            _ when command.Data.Span[2] == (byte)'6' => Response([0x76, 5, 6, 0, 0, 0, 2, 0x90, 0]),
            _ => Response([0x76, 5, 7, 0, 0, 0, 3, 0x90, 0])
        });
        await using var session = await CreateAsync(backend);

        var results = await session.CalculateAllAsync(900, TestContext.Current.CancellationToken);

        Assert.Equal(6, results.Count);
        AssertEntry("a", OathType.Totp, 30, isTouchRequired: false, new Code("000001", 900, 930));
        AssertEntry("b", OathType.Hotp, 0, isTouchRequired: false, null);
        AssertEntry("c", OathType.Totp, 30, isTouchRequired: true, null);
        AssertEntry("d", OathType.Totp, 60, isTouchRequired: false, new Code("000002", 900, 960));
        AssertEntry("e", OathType.Totp, 30, isTouchRequired: false, null);
        AssertEntry("f", OathType.Totp, 15, isTouchRequired: false, new Code("0000003", 900, 915));

        Assert.Collection(backend.Commands,
            command => Assert.Equal(new byte[] { 0x00, 0xA4, 0x00, 0x01, 0x74, 8, 0, 0, 0, 0, 0, 0, 0, 30 }, command),
            command => Assert.Equal((byte[])[0x00, 0xA2, 0x00, 0x01, 0x71, 4, .. "60/d"u8,
                0x74, 8, 0, 0, 0, 0, 0, 0, 0, 15], command),
            command => Assert.Equal((byte[])[0x00, 0xA2, 0x00, 0x01, 0x71, 4, .. "15/f"u8,
                0x74, 8, 0, 0, 0, 0, 0, 0, 0, 60], command));
        AssertCleared(aggregate);

        void AssertEntry(string name, OathType oathType, int period, bool isTouchRequired, Code? code)
        {
            var entry = results.Single(item => item.Key.Name == name);
            Assert.Equal(oathType, entry.Key.OathType);
            Assert.Equal(period, entry.Key.Period);
            Assert.Equal(isTouchRequired, entry.Key.IsTouchRequired);
            Assert.Equal(code, entry.Value);
        }
    }

    [Fact]
    public async Task CalculateAllAsync_SendsChallengeForDefaultPeriodTimeStep()
    {
        var backend = new ResponseBackend(_ => Response([0x90, 0]));
        await using var session = await CreateAsync(backend);

        await session.CalculateAllAsync(30L * 0x01020304, TestContext.Current.CancellationToken);

        byte[] command = Assert.Single(backend.Commands);
        Assert.Equal(new byte[] { 0x00, 0xA4, 0x00, 0x01, 0x74, 8, 0, 0, 0, 0, 1, 2, 3, 4 }, command);
    }

    [Fact]
    public async Task DeleteCredentialAsync_SendsCredentialIdAsNameElement()
    {
        var backend = new ResponseBackend(_ => Response([0x90, 0]));
        await using var session = await CreateAsync(backend);
        var credential = new Credential(session.DeviceId, "issuer:name"u8.ToArray(), "issuer", "name", OathType.Totp, 30, null);

        await session.DeleteCredentialAsync(credential, TestContext.Current.CancellationToken);

        byte[] command = Assert.Single(backend.Commands);
        Assert.Equal((byte[])[0x00, 0x02, 0x00, 0x00, 0x71, 11, .. "issuer:name"u8], command);
    }

    [Fact]
    public async Task UnsetKeyAsync_SendsEmptyKeyElement()
    {
        var backend = new ResponseBackend(_ => Response([0x90, 0]));
        await using var session = await CreateAsync(backend);

        await session.UnsetKeyAsync(TestContext.Current.CancellationToken);

        byte[] command = Assert.Single(backend.Commands);
        Assert.Equal(new byte[] { 0x00, 0x03, 0x00, 0x00, 0x73, 0x00 }, command);
    }

    public static TheoryData<OathType, OathHashAlgorithm, int, bool, int, int, byte[]> PutCases()
    {
        byte[] secret20 = Enumerable.Repeat((byte)0xA5, 20).ToArray();
        byte[] secret128 = Enumerable.Repeat((byte)0xA5, 128).ToArray();
        return new()
        {
            // TOTP, SHA-1, a one-byte secret padded with zeros to 14 bytes.
            { OathType.Totp, OathHashAlgorithm.Sha1, 6, false, 0, 1,
                [0x71, 1, 0x6E, 0x73, 16, 0x21, 6, 0xA5, .. new byte[13]] },
            // TOTP, SHA-256, eight digits, touch required; the counter is ignored for TOTP.
            { OathType.Totp, OathHashAlgorithm.Sha256, 8, true, 5, 20,
                [0x71, 1, 0x6E, 0x73, 22, 0x22, 8, .. secret20, 0x78, 0x02] },
            // HOTP, SHA-512, seven digits, nonzero counter.
            { OathType.Hotp, OathHashAlgorithm.Sha512, 7, false, 0x01020304, 20,
                [0x71, 1, 0x6E, 0x73, 22, 0x13, 7, .. secret20, 0x7A, 4, 1, 2, 3, 4] },
            // HOTP, SHA-1, touch required and a counter: the property comes before the counter.
            { OathType.Hotp, OathHashAlgorithm.Sha1, 6, true, 1, 20,
                [0x71, 1, 0x6E, 0x73, 22, 0x11, 6, .. secret20, 0x78, 0x02, 0x7A, 4, 0, 0, 0, 1] },
            // HOTP with a zero counter sends no counter element.
            { OathType.Hotp, OathHashAlgorithm.Sha256, 6, false, 0, 20,
                [0x71, 1, 0x6E, 0x73, 22, 0x12, 6, .. secret20] },
            // A 128-byte SHA-512 secret is kept as is, so the key element needs a two-byte length.
            { OathType.Totp, OathHashAlgorithm.Sha512, 6, false, 0, 128,
                [0x71, 1, 0x6E, 0x73, 0x81, 130, 0x23, 6, .. secret128] },
        };
    }

    [Theory]
    [MemberData(nameof(PutCases))]
    public async Task PutCredentialAsync_SendsNameKeyAndOptionalPropertyAndCounter(
        OathType type, OathHashAlgorithm algorithm, int digits, bool touch, int counter, int secretLength, byte[] expectedData)
    {
        var backend = new ResponseBackend(_ => Response([0x90, 0]));
        await using var session = await CreateAsync(backend);
        byte[] secret = Enumerable.Repeat((byte)0xA5, secretLength).ToArray();
        using var data = new CredentialData
        {
            Name = "n",
            OathType = type,
            HashAlgorithm = algorithm,
            Digits = digits,
            RequireTouch = touch,
            Counter = counter,
            Secret = secret
        };

        await session.PutCredentialAsync(data, TestContext.Current.CancellationToken);

        byte[] command = Assert.Single(backend.Commands);
        Assert.Equal((byte[])[0x00, 0x01, 0x00, 0x00, .. expectedData], command);
        Assert.Equal(secret, data.Secret.ToArray());
    }

    [Fact]
    public async Task RenameCredentialAsync_SendsOldAndNewIdsAsNameElements()
    {
        var backend = new ResponseBackend(_ => Response([0x90, 0]));
        await using var session = await CreateAsync(backend);
        var credential = new Credential(session.DeviceId, "old"u8.ToArray(), null, "old", OathType.Totp, 60, null);

        var renamed = await session.RenameCredentialAsync(credential, "i", "new", TestContext.Current.CancellationToken);

        byte[] command = Assert.Single(backend.Commands);
        Assert.Equal((byte[])[0x00, 0x05, 0x00, 0x00, 0x71, 3, .. "old"u8, 0x71, 8, .. "60/i:new"u8], command);
        Assert.Equal("60/i:new"u8.ToArray(), renamed.Id.ToArray());
    }

    [Fact]
    public async Task CalculateAsync_SendsNameAndChallenge()
    {
        var backend = new ResponseBackend(_ => Response([0x75, 21, 6, .. new byte[20], 0x90, 0]));
        await using var session = await CreateAsync(backend);

        Memory<byte> result = await session.CalculateAsync(CredentialFor(session), new byte[] { 1, 2, 3 },
            TestContext.Current.CancellationToken);

        byte[] command = Assert.Single(backend.Commands);
        Assert.Equal(new byte[] { 0x00, 0xA2, 0x00, 0x00, 0x71, 1, 0x61, 0x74, 3, 1, 2, 3 }, command);
        Assert.Equal(20, result.Length);
    }

    [Theory]
    [InlineData(OathType.Totp, new byte[] { 0x74, 8, 0, 0, 0, 0, 0, 0, 0, 30 })]
    [InlineData(OathType.Hotp, new byte[] { 0x74, 0 })]
    public async Task CalculateCodeAsync_SendsNameAndTimeStepOrEmptyChallenge(OathType type, byte[] expectedChallenge)
    {
        var backend = new ResponseBackend(_ => Response([0x76, 5, 6, 0, 0, 0, 1, 0x90, 0]));
        await using var session = await CreateAsync(backend);
        var credential = new Credential(session.DeviceId, "a"u8.ToArray(), null, "a", type, type == OathType.Totp ? 30 : 0, false);

        await session.CalculateCodeAsync(credential, 900, TestContext.Current.CancellationToken);

        byte[] command = Assert.Single(backend.Commands);
        Assert.Equal((byte[])[0x00, 0xA2, 0x00, 0x01, 0x71, 1, 0x61, .. expectedChallenge], command);
    }

    [Fact]
    public async Task ValidateAsync_SendsResponseThenClientChallenge()
    {
        byte[] key = Enumerable.Repeat((byte)0xA5, 16).ToArray();
        byte[] hostProof = HMACSHA1.HashData(key, (byte[])[1, 2, 3, 4, 5, 6, 7, 8]);
        var backend = new ResponseBackend(command =>
            Response([0x75, 20, .. HMACSHA1.HashData(key, command.Data.Span[^8..]), 0x90, 0]));
        await using var session = await CreateAsync(backend, locked: true);

        await session.ValidateAsync(key, TestContext.Current.CancellationToken);

        byte[] command = Assert.Single(backend.Commands);
        byte[] clientChallenge = command[^8..];
        Assert.Equal((byte[])[0x00, 0xA3, 0x00, 0x00, 0x75, 20, .. hostProof, 0x74, 8, .. clientChallenge], command);
        Assert.False(session.IsLocked);
    }

    [Fact]
    public async Task SetKeyAsync_SendsKeyClientChallengeAndResponse()
    {
        byte[] key = Enumerable.Repeat((byte)0xA5, 16).ToArray();
        var backend = new ResponseBackend(_ => Response([0x90, 0]));
        await using var session = await CreateAsync(backend);

        await session.SetKeyAsync(key, TestContext.Current.CancellationToken);

        byte[] command = Assert.Single(backend.Commands);
        byte[] clientChallenge = command[25..33];
        byte[] expectedResponse = HMACSHA1.HashData(key, clientChallenge);
        Assert.Equal((byte[])[0x00, 0x03, 0x00, 0x00, 0x73, 17, 0x21, .. key, 0x74, 8, .. clientChallenge,
            0x75, 20, .. expectedResponse], command);
        Assert.True(session.IsPasswordProtected);
    }

    [Fact]
    public async Task ListCredentialsAsync_EntriesAndUnknownElements_ReturnsEachCredential()
    {
        var backend = new ResponseBackend(_ => Response([
            0x72, 4, 0x21, .. "i:a"u8,
            0x7D, 1, 0xAA,
            0x72, 5, 0x22, .. "60/b"u8,
            0x72, 2, 0x13, 0x63,
            0x90, 0]));
        await using var session = await CreateAsync(backend);

        var credentials = await session.ListCredentialsAsync(TestContext.Current.CancellationToken);

        Assert.Collection(credentials,
            credential => Assert.Equal(("i", "a", OathType.Totp, 30), (credential.Issuer, credential.Name, credential.OathType, credential.Period)),
            credential => Assert.Equal((null, "b", OathType.Totp, 60), (credential.Issuer, credential.Name, credential.OathType, credential.Period)),
            credential => Assert.Equal((null, "c", OathType.Hotp, 0), (credential.Issuer, credential.Name, credential.OathType, credential.Period)));
        Assert.All(credentials, credential => Assert.Null(credential.IsTouchRequired));
    }

    [Fact]
    public async Task ListCredentialsAsync_ValueRunsPastEnd_Throws()
    {
        var backend = new ResponseBackend(_ => Response([0x72, 2, 0x21, 0x61, 0x72, 5, 0x21, 0x90, 0]));
        await using var session = await CreateAsync(backend);

        await Assert.ThrowsAsync<BadResponseException>(() => session.ListCredentialsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CalculateAsync_ResponseAfterOtherElements_ReturnsFirstResponse()
    {
        var backend = new ResponseBackend(_ => Response([0x7D, 1, 0xAA, 0x75, 3, 6, 1, 2, 0x75, 3, 6, 3, 4, 0x90, 0]));
        await using var session = await CreateAsync(backend);

        Memory<byte> result = await session.CalculateAsync(CredentialFor(session), new byte[8], TestContext.Current.CancellationToken);

        Assert.Equal(new byte[] { 1, 2 }, result.ToArray());
        AssertCleared(backend.LastResponse);
    }

    [Fact]
    public async Task CalculateAsync_ValueRunsPastEndAfterResponse_ThrowsAndResolvesFailed()
    {
        var backend = new ResponseBackend(_ => Response([0x75, 3, 6, 1, 2, 0x7D, 5, 1, 0x90, 0]));
        var prompt = new PresencePrompt();
        await using var session = await CreateAsync(backend, prompt: prompt);

        await Assert.ThrowsAsync<BadResponseException>(() => session.CalculateAsync(
            CredentialFor(session, touch: true), new byte[8], TestContext.Current.CancellationToken));

        Assert.Equal(UserPresenceOutcome.Failed, Assert.Single(prompt.Outcomes));
        AssertCleared(backend.LastResponse);
    }

    [Fact]
    public async Task CalculateCodeAsync_TruncatedAfterOtherElements_ReturnsFirstTruncated()
    {
        var backend = new ResponseBackend(_ => Response([0x7D, 1, 0xAA, 0x76, 5, 6, 0, 0, 0, 1,
            0x76, 5, 6, 0, 0, 0, 2, 0x90, 0]));
        await using var session = await CreateAsync(backend);

        var code = await session.CalculateCodeAsync(CredentialFor(session), 900, TestContext.Current.CancellationToken);

        Assert.Equal(new Code("000001", 900, 930), code);
        AssertCleared(backend.LastResponse);
    }

    [Theory]
    [InlineData(new byte[] { 0x76, 5, 6, 0, 0, 0, 1, 0x7D, 5, 1 })] // Value runs past the end after the result.
    [InlineData(new byte[] { 0x7D, 1, 0xAA })] // No truncated result.
    [InlineData(new byte[] { 0x76, 4, 6, 0, 0, 1 })] // Truncated result of the wrong length.
    public async Task CalculateCodeAsync_MalformedOrMissingTruncated_ThrowsAndResolvesFailed(byte[] data)
    {
        var backend = new ResponseBackend(_ => Response([.. data, 0x90, 0]));
        var prompt = new PresencePrompt();
        await using var session = await CreateAsync(backend, prompt: prompt);

        await Assert.ThrowsAsync<BadResponseException>(() => session.CalculateCodeAsync(
            CredentialFor(session, touch: true), 900, TestContext.Current.CancellationToken));

        Assert.Equal(UserPresenceOutcome.Failed, Assert.Single(prompt.Outcomes));
        AssertCleared(backend.LastResponse);
    }

    [Fact]
    public async Task ValidateAsync_ResponseAfterOtherElements_UsesFirstResponse()
    {
        byte[] key = Enumerable.Repeat((byte)0xA5, 16).ToArray();
        var backend = new ResponseBackend(command => Response([0x7D, 1, 0xAA,
            0x75, 20, .. HMACSHA1.HashData(key, command.Data.Span[^8..]),
            0x75, 20, .. new byte[20], 0x90, 0]));
        await using var session = await CreateAsync(backend, locked: true);

        await session.ValidateAsync(key, TestContext.Current.CancellationToken);

        Assert.False(session.IsLocked);
        AssertCleared(backend.LastResponse);
    }

    [Fact]
    public async Task ValidateAsync_ValueRunsPastEndAfterResponse_ThrowsAndStaysLocked()
    {
        byte[] key = Enumerable.Repeat((byte)0xA5, 16).ToArray();
        var backend = new ResponseBackend(command => Response([
            0x75, 20, .. HMACSHA1.HashData(key, command.Data.Span[^8..]), 0x7D, 5, 1, 0x90, 0]));
        await using var session = await CreateAsync(backend, locked: true);

        await Assert.ThrowsAsync<BadResponseException>(() => session.ValidateAsync(key, TestContext.Current.CancellationToken));

        Assert.True(session.IsLocked);
        AssertCleared(backend.LastResponse);
    }

    [Theory]
    [InlineData(new byte[] { 0x79, 3, 5, 7, 0, 0x71, 4, 1, 2 })] // Value runs past the end.
    [InlineData(new byte[] { 0x79, 2, 5, 7, 0x79, 3, 5, 7, 0, 0x71, 1, 1 })] // Every version is checked, not only the last.
    [InlineData(new byte[] { 0x79, 3, 5, 7, 0, 0x71, 0, 0x71, 1, 1 })] // Every device ID is checked, not only the last.
    public async Task CreateAsync_MalformedSelect_ThrowsBadResponse(byte[] data)
    {
        var connection = new RecordingSmartCardConnection([.. data, 0x90, 0]);

        await Assert.ThrowsAsync<BadResponseException>(() => OathSession.CreateAsync(connection,
            cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CreateAsync_SelectTlvRunsPastTheEnd_ThrowsBadResponseWithTlvError()
    {
        var connection = new RecordingSmartCardConnection([0x79, 3, 5, 7, 0, 0x71, 4, 1, 2, 0x90, 0]);

        var exception = await Assert.ThrowsAsync<BadResponseException>(() => OathSession.CreateAsync(connection,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.IsType<FormatException>(exception.InnerException);
    }

    [Fact]
    public async Task ListAndAggregate_EmptySuccessfulResponses_RepresentNoCredentials()
    {
        var backend = new ResponseBackend(_ => Response([0x90, 0]));
        await using var session = await CreateAsync(backend);
        Assert.Empty(await session.ListCredentialsAsync(TestContext.Current.CancellationToken));
        Assert.Empty(await session.CalculateAllAsync(30, TestContext.Current.CancellationToken));
        AssertCleared(backend.LastResponse);
    }

    [Fact]
    public async Task ListCredentialsAsync_ExtensionsAndFutureType_PreserveRawIdentity()
    {
        var backend = new ResponseBackend(_ => Response([0x7D, 1, 1, 0x72, 2, 0x4F, 0x61, 0x90, 0]));
        await using var session = await CreateAsync(backend);
        var credential = Assert.Single(await session.ListCredentialsAsync(TestContext.Current.CancellationToken));
        Assert.Equal((OathType)0x40, credential.OathType);
        Assert.Equal("a"u8.ToArray(), credential.Id.ToArray());
    }

    [Fact]
    public async Task CreateAsync_SelectExtensionsAndVariableIdAndChallenge_AcceptsRequiredMetadata()
    {
        byte[] raw = [0x7D, 1, 1, 0x79, 3, 5, 7, 0, 0x71, 1, 1, 0x74, 1, 1, 0x90, 0];
        await using var session = await OathSession.CreateAsync(new RecordingSmartCardConnection(raw),
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(session.IsLocked);
        Assert.Equal(new byte[] { 1 }, session.Salt.ToArray());
    }

    [Fact]
    public async Task DuplicateResponseFields_RetainExistingLastValueBehavior()
    {
        byte[] raw = [.. Select()[..^2], 0x71, 1, 0xBB, 0x90, 0];
        var connection = new RecordingSmartCardConnection(raw,
            [0x72, 2, 0x21, 0x61, 0x72, 2, 0x21, 0x61, 0x90, 0],
            [0x71, 1, 0x61, 0x76, 5, 6, 0, 0, 0, 1,
             0x71, 1, 0x61, 0x76, 5, 6, 0, 0, 0, 2, 0x90, 0]);
        await using var session = await OathSession.CreateAsync(connection,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(new byte[] { 0xBB }, session.Salt.ToArray());
        Assert.Equal(2, (await session.ListCredentialsAsync(TestContext.Current.CancellationToken)).Count);
        var result = Assert.Single(await session.CalculateAllAsync(30, TestContext.Current.CancellationToken));
        Assert.Equal("000002", result.Value?.Value);
    }

    [Fact]
    public async Task CalculateAllAsync_UnknownResultTag_RetainsExistingNullResultAndIdentity()
    {
        var backend = new ResponseBackend(_ => Response([0x71, 1, 0x61, 0x7D, 1, 0xAA, 0x90, 0]));
        await using var session = await CreateAsync(backend);
        var result = Assert.Single(await session.CalculateAllAsync(30, TestContext.Current.CancellationToken));
        Assert.Equal("a"u8.ToArray(), result.Key.Id.ToArray());
        Assert.Null(result.Value);
        AssertCleared(backend.LastResponse);
    }

    [Theory]
    [InlineData(new byte[] { 0x78, 0 })]
    [InlineData(new byte[] { 0x75, 20, 1 })]
    public async Task CalculateAsync_MissingOrMalformedTlv_ClearsOriginalAndResolvesFailed(byte[] data)
    {
        var backend = new ResponseBackend(_ => Response([.. data, 0x90, 0]));
        var prompt = new PresencePrompt();
        await using var session = await CreateAsync(backend, prompt: prompt);
        await Assert.ThrowsAnyAsync<Exception>(() => session.CalculateAsync(
            CredentialFor(session, touch: true), new byte[8], TestContext.Current.CancellationToken));
        Assert.Equal(UserPresenceOutcome.Failed, Assert.Single(prompt.Outcomes));
        AssertCleared(backend.LastResponse);
    }

    [Fact]
    public async Task CalculateAsync_ResolutionFailure_ClearsOriginalWithoutPublishingOutput()
    {
        var backend = new ResponseBackend(_ => Response([0x75, 21, 6, .. new byte[20], 0x90, 0]));
        var expected = new InvalidOperationException("resolution failed");
        var prompt = new PresencePrompt(expected);
        await using var session = await CreateAsync(backend, prompt: prompt);
        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() => session.CalculateAsync(
            CredentialFor(session, touch: true), new byte[8], TestContext.Current.CancellationToken));
        Assert.Same(expected, actual);
        AssertCleared(backend.LastResponse);
    }

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 0x71, 1, 1 })]
    [InlineData(new byte[] { 0x79, 3, 5, 7, 0 })]
    [InlineData(new byte[] { 0x79, 2, 5, 7, 0x71, 1, 1 })]
    [InlineData(new byte[] { 0x79, 3, 5, 7, 0, 0x71, 0 })]
    [InlineData(new byte[] { 0x79, 3, 5, 7, 0, 0x71, 1, 1, 0x74, 0 })]
    public async Task CreateAsync_MissingRequiredSelectMetadata_FailsWithoutClaimingConnection(byte[] data)
    {
        var connection = new RecordingSmartCardConnection([.. data, 0x90, 0], Select());
        await Assert.ThrowsAsync<BadResponseException>(() => OathSession.CreateAsync(connection,
            cancellationToken: TestContext.Current.CancellationToken));
        await using var retry = await OathSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(retry.IsInitialized);
        Assert.Equal(Salt, retry.Salt.ToArray());
    }

    private static Credential CredentialFor(OathSession session, bool touch = false) =>
        new(session.DeviceId, "a"u8.ToArray(), null, "a", OathType.Totp, 30, touch);

    private static async Task<OathSession> CreateAsync(ResponseBackend backend, bool locked = false, PresencePrompt? prompt = null)
    {
        byte[] select = locked ? [.. Select()[..^2], 0x74, 8, 1, 2, 3, 4, 5, 6, 7, 8, 0x90, 0] : Select();
        var session = await OathSession.CreateAsync(new RecordingSmartCardConnection(select),
            new SessionCreationOptions { UserPresencePrompt = prompt }, TestContext.Current.CancellationToken);
        // Observe the response actually owned by the session through its existing backend seam.
        // Transport fakes cannot do this: ApduResponse deliberately copies transport storage.
        var field = typeof(OathSession).GetField("_backend", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("OATH backend seam was not found.");
        field.SetValue(session, backend);
        return session;
    }

    private static void AssertCleared(ApduResponse? response)
    {
        Assert.NotNull(response);
        Assert.All(response.RawData.ToArray(), value => Assert.Equal(0, value));
    }

    private sealed class ResponseBackend(Func<ApduCommand, ApduResponse> respond) : IOathBackend
    {
        public ApduResponse? LastResponse { get; private set; }
        public int SendCount { get; private set; }

        /// <summary>Header and data of each command, copied when it is sent.</summary>
        public List<byte[]> Commands { get; } = [];
        public Task<OathInitialization> ReadInitialStateAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<ApduResponse> SendAsync(ApduCommand command, bool throwOnError = true, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SendCount++;
            Commands.Add([command.Cla, command.Ins, command.P1, command.P2, .. command.Data.Span]);
            LastResponse = respond(command);
            return Task.FromResult(LastResponse);
        }
    }

    private sealed class PresencePrompt(Exception? resolutionFailure = null) : IUserPresencePrompt
    {
        public List<UserPresenceOutcome> Outcomes { get; } = [];
        public ValueTask OnUserPresenceRequestedAsync(UserPresenceContext context, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask OnUserPresenceResolvedAsync(UserPresenceContext context, UserPresenceOutcome outcome, CancellationToken cancellationToken)
        {
            Outcomes.Add(outcome);
            return resolutionFailure is null ? ValueTask.CompletedTask : ValueTask.FromException(resolutionFailure);
        }
    }
}