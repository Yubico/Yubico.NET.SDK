// Copyright 2025 Yubico AB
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

using NSubstitute;
using System.Formats.Cbor;
using System.Security.Cryptography;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Ctap2.LargeBlobs;
using Yubico.YubiKit.Ctap2.Pin;

namespace Yubico.YubiKit.Ctap2.UnitTests.LargeBlobs;

/// <summary>
/// Unit tests for <see cref="LargeBlobStorage"/>.
/// </summary>
public class LargeBlobStorageTests
{
    private readonly ICtap2Session _mockSession;
    private readonly TestPinUvAuthProtocol _testProtocol;
    private readonly byte[] _pinUvAuthToken;

    public LargeBlobStorageTests()
    {
        _mockSession = Substitute.For<ICtap2Session>();
        _testProtocol = new TestPinUvAuthProtocol();
        _pinUvAuthToken = new byte[32];
        RandomNumberGenerator.Fill(_pinUvAuthToken);
    }

    /// <summary>
    /// Mechanical request fake: Version 2 with 16-byte tags is not protocol-2 cryptography.
    /// </summary>
    private sealed class TestPinUvAuthProtocol : IPinUvAuthProtocol
    {
        public int Version => 2;
        public int AuthenticationTagLength => 16;
        public byte[]? LastAuthenticateMessage { get; private set; }

        public byte[] Authenticate(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message)
        {
            LastAuthenticateMessage = message.ToArray();
            return new byte[16];
        }

        public byte[] Encrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> plaintext)
            => new byte[plaintext.Length];

        public byte[] Decrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> ciphertext)
            => new byte[ciphertext.Length];

        public (Dictionary<int, object?> KeyAgreement, byte[] SharedSecret) Encapsulate(
            IReadOnlyDictionary<int, object?> peerCoseKey)
            => (new Dictionary<int, object?>(), new byte[32]);

        public byte[] Kdf(ReadOnlySpan<byte> z) => new byte[32];

        public bool Verify(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature)
            => true;

        public void Dispose() { }
    }

    [Fact]
    public void Constructor_ReadOnly_ThrowsOnNullSession()
    {
        Assert.Throws<ArgumentNullException>(() => new LargeBlobStorage(null!));
    }

    [Fact]
    public void Constructor_ReadWrite_ThrowsOnNullProtocol()
    {
        Assert.Throws<ArgumentNullException>(
            () => new LargeBlobStorage(_mockSession, null!, _pinUvAuthToken));
    }

    [Fact]
    public async Task ReadLargeBlobArrayAsync_SendsCorrectCommand()
    {
        // Arrange
        byte[]? capturedRequest = null;

        // Create empty array response
        var emptyArray = LargeBlobArray.CreateEmpty().Serialize();
        var response = CreateReadResponse(emptyArray);

        _mockSession.SendCborRequestAsync(
                Arg.Do<ReadOnlyMemory<byte>>(x => capturedRequest = x.ToArray()),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(response));

        var storage = new LargeBlobStorage(_mockSession);

        // Act
        await storage.ReadLargeBlobArrayAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(capturedRequest);
        Assert.Equal(0x0C, capturedRequest![0]); // LargeBlobs command

        // Verify CBOR structure - skip command byte
        var reader = new CborReader(capturedRequest.AsSpan(1).ToArray());
        var mapCount = reader.ReadStartMap();
        Assert.Equal(2, mapCount);

        // Key 0x01 (get)
        Assert.Equal(1, reader.ReadInt32());
        var getLength = reader.ReadInt32();
        Assert.True(getLength > 0);

        // Key 0x03 (offset)
        Assert.Equal(3, reader.ReadInt32());
        Assert.Equal(0, reader.ReadInt32());
    }

    [Fact]
    public async Task ReadLargeBlobArrayAsync_ReturnsEmptyArrayWhenNoData()
    {
        // Arrange
        _mockSession.SendCborRequestAsync(
                Arg.Any<ReadOnlyMemory<byte>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(CreateReadResponse([])));

        var storage = new LargeBlobStorage(_mockSession);

        // Act
        var result = await storage.ReadLargeBlobArrayAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(result);
        Assert.Empty(result.Entries);
    }

    [Theory]
    [InlineData("")]
    [InlineData("A0")]
    [InlineData("A10101")]
    [InlineData("A10140F5")]
    public async Task ReadLargeBlobArrayAsync_RejectsMalformedFragment(string hex)
    {
        ReadOnlyMemory<byte> response = Convert.FromHexString(hex);
        _mockSession.SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .Returns(response);
        var storage = new LargeBlobStorage(_mockSession);

        var exception = await Assert.ThrowsAsync<BadResponseException>(() => storage.ReadLargeBlobArrayAsync(TestContext.Current.CancellationToken));

        Assert.IsType<CborContentException>(exception.InnerException);
    }

    [Fact]
    public async Task ReadLargeBlobArrayAsync_StopsAtAdvertisedArrayLimit()
    {
        var ct = TestContext.Current.CancellationToken;
        _mockSession.GetInfoAsync(ct).Returns(new AuthenticatorInfo { MaxMsgSize = 128, MaxSerializedLargeBlobArray = 128 });
        _mockSession.SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), ct)
            .Returns(CreateReadResponse(new byte[64]));
        var storage = new LargeBlobStorage(_mockSession);

        await Assert.ThrowsAsync<BadResponseException>(() => storage.ReadLargeBlobArrayAsync(ct));
        await _mockSession.Received(3).SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), ct);
    }

    [Theory]
    [InlineData(128, 16, 0)] // Even the empty serialized array exceeds the advertised capacity.
    [InlineData(65, null, 32730)] // 32768 serialized bytes at one byte per fragment need a 32769th read.
    public async Task WriteLargeBlobArrayAsync_RejectsUnreadableArraysBeforeSending(int maxMsgSize, int? advertised, int ciphertextLength)
    {
        var ct = TestContext.Current.CancellationToken;
        _mockSession.GetInfoAsync(ct).Returns(new AuthenticatorInfo { MaxMsgSize = maxMsgSize, MaxSerializedLargeBlobArray = advertised });
        _mockSession.SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), ct)
            .Returns<ReadOnlyMemory<byte>>(_ => throw new Xunit.Sdk.XunitException("An unreadable array must not send a write fragment."));
        var array = ciphertextLength == 0 ? LargeBlobArray.CreateEmpty() : new LargeBlobArray
        {
            Entries = [new LargeBlobEntry(new byte[ciphertextLength], new byte[12], 1)]
        };
        if (ciphertextLength > 0)
            Assert.Equal(32768, array.Serialize().Length);

        var storage = new LargeBlobStorage(_mockSession, _testProtocol, _pinUvAuthToken);
        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.WriteLargeBlobArrayAsync(array, ct));
        await _mockSession.DidNotReceive().SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), ct);
    }

    [Theory]
    [InlineData(64, null)] // maxMsgSize leaves no fragment payload.
    [InlineData(1024, -1)] // A negative maximum array size.
    public async Task WriteLargeBlobArrayAsync_WithUnusableGetInfoLimits_ThrowsBadResponseBeforeSending(int maxMsgSize, int? advertised)
    {
        var ct = TestContext.Current.CancellationToken;
        _mockSession.GetInfoAsync(ct).Returns(new AuthenticatorInfo { MaxMsgSize = maxMsgSize, MaxSerializedLargeBlobArray = advertised });
        var storage = new LargeBlobStorage(_mockSession, _testProtocol, _pinUvAuthToken);

        await Assert.ThrowsAsync<BadResponseException>(() => storage.WriteLargeBlobArrayAsync(LargeBlobArray.CreateEmpty(), ct));
        await _mockSession.DidNotReceive().SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), ct);
    }

    [Fact]
    public async Task WriteLargeBlobArrayAsync_WithInfoSnapshot_DoesNotReadGetInfo()
    {
        var ct = TestContext.Current.CancellationToken;
        _mockSession.SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), ct).Returns(ReadOnlyMemory<byte>.Empty);
        var storage = new LargeBlobStorage(_mockSession, new AuthenticatorInfo { MaxMsgSize = 1024 }, _testProtocol, _pinUvAuthToken);

        await storage.WriteLargeBlobArrayAsync(LargeBlobArray.CreateEmpty(), ct);

        await _mockSession.DidNotReceive().GetInfoAsync(Arg.Any<CancellationToken>());
        await _mockSession.Received(1).SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), ct);
    }

    [Fact]
    public async Task WriteLargeBlobArrayAsync_WithSmallSnapshotMaximum_RejectsBeforeSending()
    {
        var ct = TestContext.Current.CancellationToken;
        var snapshot = new AuthenticatorInfo { MaxMsgSize = 1024, MaxSerializedLargeBlobArray = 16 };
        var storage = new LargeBlobStorage(_mockSession, snapshot, _testProtocol, _pinUvAuthToken);

        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.WriteLargeBlobArrayAsync(LargeBlobArray.CreateEmpty(), ct));

        await _mockSession.DidNotReceive().GetInfoAsync(Arg.Any<CancellationToken>());
        await _mockSession.DidNotReceive().SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WriteThenRead_AtExactCapacity_UsesEmptyTerminatingRead()
    {
        var ct = TestContext.Current.CancellationToken;
        var array = new LargeBlobArray
        {
            Entries = [LargeBlobEntry.Encrypt(_pinUvAuthToken, [0xCA, 0xFE])]
        };
        byte[] expected = array.Serialize();
        int length = expected.Length;
        _mockSession.GetInfoAsync(ct).Returns(new AuthenticatorInfo { MaxMsgSize = 64 + length, MaxSerializedLargeBlobArray = length });
        var requestIndex = 0;
        byte[] stored = [];
        _mockSession.SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), ct).Returns(call =>
        {
            var request = call.Arg<ReadOnlyMemory<byte>>();
            Assert.Equal(0x0C, request.Span[0]);
            var reader = new CborReader(request[1..], CborConformanceMode.Ctap2Canonical);
            if (requestIndex++ == 0)
            {
                Assert.Equal(5, reader.ReadStartMap());
                Assert.Equal(2, reader.ReadInt32());
                stored = reader.ReadByteString();
                Assert.Equal(expected, stored);
                Assert.Equal(3, reader.ReadInt32());
                Assert.Equal(0, reader.ReadInt32());
                Assert.Equal(4, reader.ReadInt32());
                Assert.Equal(length, reader.ReadInt32());
                Assert.Equal(5, reader.ReadInt32());
                Assert.Equal(new byte[16], reader.ReadByteString());
                Assert.Equal(6, reader.ReadInt32());
                Assert.Equal(2, reader.ReadInt32());
                reader.ReadEndMap();
                Assert.Equal(0, reader.BytesRemaining);
                return ReadOnlyMemory<byte>.Empty;
            }

            Assert.Equal(2, reader.ReadStartMap());
            Assert.Equal(1, reader.ReadInt32());
            Assert.Equal(length, reader.ReadInt32());
            Assert.Equal(3, reader.ReadInt32());
            Assert.Equal(requestIndex == 2 ? 0 : length, reader.ReadInt32());
            reader.ReadEndMap();
            Assert.Equal(0, reader.BytesRemaining);
            Assert.InRange(requestIndex, 2, 3);
            return CreateReadResponse(requestIndex == 2 ? stored : []);
        });

        var storage = new LargeBlobStorage(_mockSession, _testProtocol, _pinUvAuthToken);
        await storage.WriteLargeBlobArrayAsync(array, ct);
        var read = await storage.ReadLargeBlobArrayAsync(ct);

        Assert.Equal(3, requestIndex);
        Assert.Equal(expected, read.Serialize());
    }

    [Theory]
    [InlineData("80", false, false)]
    [InlineData("80F5", false, true)]
    [InlineData("80F5", true, false)]
    public async Task ReadLargeBlobArrayAsync_DistinguishesMalformedCborFromCorruptHash(string bodyHex, bool corruptHash, bool malformed)
    {
        var ct = TestContext.Current.CancellationToken;
        byte[] body = Convert.FromHexString(bodyHex);
        byte[] hash = SHA256.HashData(body);
        if (corruptHash)
            hash[0] ^= 0xFF;
        _mockSession.SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), ct)
            .Returns(CreateReadResponse([.. body, .. hash.AsSpan(0, 16)]));
        var storage = new LargeBlobStorage(_mockSession);

        if (malformed)
            Assert.IsType<CborContentException>(
                (await Assert.ThrowsAsync<BadResponseException>(() => storage.ReadLargeBlobArrayAsync(ct))).InnerException);
        else
            Assert.Empty((await storage.ReadLargeBlobArrayAsync(ct)).Entries);
    }

    [Fact]
    public async Task WriteLargeBlobArrayAsync_RequiresPinAuth()
    {
        // Arrange - create read-only storage (no PIN/UV auth)
        var storage = new LargeBlobStorage(_mockSession);
        var array = LargeBlobArray.CreateEmpty();

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => storage.WriteLargeBlobArrayAsync(array, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task WriteLargeBlobArrayAsync_ThrowsOnNullArray()
    {
        // Arrange
        var storage = new LargeBlobStorage(_mockSession, _testProtocol, _pinUvAuthToken);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => storage.WriteLargeBlobArrayAsync(null!, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task WriteLargeBlobArrayAsync_SendsCorrectCommand()
    {
        // Arrange
        byte[]? capturedRequest = null;

        _mockSession.SendCborRequestAsync(
                Arg.Do<ReadOnlyMemory<byte>>(x => capturedRequest = x.ToArray()),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(ReadOnlyMemory<byte>.Empty));

        var storage = new LargeBlobStorage(_mockSession, _testProtocol, _pinUvAuthToken);
        var array = LargeBlobArray.CreateEmpty();

        // Act
        await storage.WriteLargeBlobArrayAsync(array, TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(capturedRequest);
        Assert.Equal(0x0C, capturedRequest![0]); // LargeBlobs command

        // Check first-fragment map count only; this assertion does not inspect all five fields.
        var reader = new CborReader(capturedRequest.AsSpan(1).ToArray());
        var mapCount = reader.ReadStartMap();
        Assert.Equal(5, mapCount); // First fragment includes length
    }

    [Fact]
    public async Task GetBlobAsync_ThrowsOnInvalidKeyLength()
    {
        // Arrange
        var storage = new LargeBlobStorage(_mockSession);
        var invalidKey = new byte[16]; // Should be 32

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(
            () => storage.GetBlobAsync(invalidKey, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetBlobAsync_ReturnsNullWhenNoMatchingBlob()
    {
        // Arrange
        var emptyArray = LargeBlobArray.CreateEmpty().Serialize();
        _mockSession.SendCborRequestAsync(
                Arg.Any<ReadOnlyMemory<byte>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(CreateReadResponse(emptyArray)));

        var storage = new LargeBlobStorage(_mockSession);
        var key = new byte[32];
        RandomNumberGenerator.Fill(key);

        // Act
        var result = await storage.GetBlobAsync(key, TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public async Task SetBlobAsync_ThrowsOnInvalidKeyLength()
    {
        // Arrange
        var storage = new LargeBlobStorage(_mockSession, _testProtocol, _pinUvAuthToken);
        var invalidKey = new byte[16]; // Should be 32
        var data = new byte[] { 0x01 };

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(
            () => storage.SetBlobAsync(invalidKey, data, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DeleteBlobAsync_ThrowsOnInvalidKeyLength()
    {
        // Arrange
        var storage = new LargeBlobStorage(_mockSession, _testProtocol, _pinUvAuthToken);
        var invalidKey = new byte[16]; // Should be 32

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(
            () => storage.DeleteBlobAsync(invalidKey, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DeleteBlobAsync_ReturnsFalseWhenNoMatchingBlob()
    {
        // Arrange
        var emptyArray = LargeBlobArray.CreateEmpty().Serialize();
        _mockSession.SendCborRequestAsync(
                Arg.Any<ReadOnlyMemory<byte>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(CreateReadResponse(emptyArray)));

        var storage = new LargeBlobStorage(_mockSession, _testProtocol, _pinUvAuthToken);
        var key = new byte[32];
        RandomNumberGenerator.Fill(key);

        // Act
        var result = await storage.DeleteBlobAsync(key, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public async Task WriteLargeBlobArrayAsync_IncludesCorrectProtocolVersion()
    {
        // Arrange
        byte[]? capturedRequest = null;

        _mockSession.SendCborRequestAsync(
                Arg.Do<ReadOnlyMemory<byte>>(x => capturedRequest = x.ToArray()),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(ReadOnlyMemory<byte>.Empty));

        var storage = new LargeBlobStorage(_mockSession, _testProtocol, _pinUvAuthToken);
        var array = LargeBlobArray.CreateEmpty();

        // Act
        await storage.WriteLargeBlobArrayAsync(array, TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(capturedRequest);

        // Find pinUvAuthProtocol in the CBOR - skip command byte
        var reader = new CborReader(capturedRequest.AsSpan(1).ToArray());
        reader.ReadStartMap();

        var foundProtocol = false;
        while (reader.PeekState() != CborReaderState.EndMap)
        {
            var key = reader.ReadInt32();
            if (key == 6) // pinUvAuthProtocol
            {
                var version = reader.ReadInt32();
                Assert.Equal(2, version);
                foundProtocol = true;
                break;
            }
            reader.SkipValue();
        }

        Assert.True(foundProtocol);
    }

    [Fact]
    public async Task WriteLargeBlobArrayAsync_IncludesPinUvAuthParam()
    {
        // Arrange
        byte[]? capturedRequest = null;

        _mockSession.SendCborRequestAsync(
                Arg.Do<ReadOnlyMemory<byte>>(x => capturedRequest = x.ToArray()),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(ReadOnlyMemory<byte>.Empty));

        var storage = new LargeBlobStorage(_mockSession, _testProtocol, _pinUvAuthToken);
        var array = LargeBlobArray.CreateEmpty();

        // Act
        await storage.WriteLargeBlobArrayAsync(array, TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(capturedRequest);

        // Find pinUvAuthParam in the CBOR - skip command byte
        var reader = new CborReader(capturedRequest.AsSpan(1).ToArray());
        reader.ReadStartMap();

        var foundAuthParam = false;
        while (reader.PeekState() != CborReaderState.EndMap)
        {
            var key = reader.ReadInt32();
            if (key == 5) // pinUvAuthParam
            {
                var param = reader.ReadByteString();
                Assert.Equal(16, param.Length); // Our test protocol returns 16-byte auth param
                foundAuthParam = true;
                break;
            }
            reader.SkipValue();
        }

        Assert.True(foundAuthParam);
    }

    /// <summary>
    /// Creates a CBOR response with config (0x01) containing the given data.
    /// </summary>
    private static ReadOnlyMemory<byte> CreateReadResponse(byte[] data)
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(1);
        writer.WriteInt32(1); // config key
        writer.WriteByteString(data);
        writer.WriteEndMap();
        return writer.Encode();
    }
}