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

using System.Security.Cryptography;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Piv.Authentication;
using Yubico.YubiKit.Piv.Backends;

namespace Yubico.YubiKit.Piv.UnitTests.Authentication;

public class AuthenticationProtocolTests
{
    private static readonly byte[] WitnessRequest = [0x7C, 0x02, 0x80, 0x00];

    [Theory]
    [InlineData(KeyType.TripleDes, 24, 8)]
    [InlineData(KeyType.Aes128, 16, 16)]
    [InlineData(KeyType.Aes192, 24, 16)]
    [InlineData(KeyType.Aes256, 32, 16)]
    public async Task AuthenticateAsync_SendsWitnessRequestThenWitnessAndChallengeInDynamicAuthenticationTemplate(
        KeyType keyType, int keyLength, int blockLength)
    {
        using var device = new FakeDevice(keyType, keyLength, blockLength);

        await AuthenticationProtocol.AuthenticateAsync(device, keyType, device.Key, TestContext.Current.CancellationToken);

        Assert.Equal(2, device.CommandData.Count);
        Assert.Equal(WitnessRequest, device.CommandData[0]);

        byte[] second = device.CommandData[1];
        int innerLength = 2 * (2 + blockLength);
        Assert.Equal(2 + innerLength, second.Length);
        Assert.Equal(0x7C, second[0]);
        Assert.Equal(innerLength, second[1]);
        Assert.Equal(0x80, second[2]);
        Assert.Equal(blockLength, second[3]);
        Assert.Equal(device.Witness, second.AsSpan(4, blockLength).ToArray());
        Assert.Equal(0x81, second[4 + blockLength]);
        Assert.Equal(blockLength, second[5 + blockLength]);
        Assert.Equal(device.Challenge, second.AsSpan(6 + blockLength, blockLength).ToArray());

        Assert.All(device.Commands, command =>
        {
            Assert.Equal(0x87, command.Ins);
            Assert.Equal(KeyTypeEncoding.EncodeManagement(keyType), command.P1);
            Assert.Equal(0x9B, command.P2);
        });
    }

    [Fact]
    public async Task AuthenticateAsync_ClearsWitnessAndChallengeCommandAfterSending()
    {
        using var device = new FakeDevice(KeyType.Aes128, 16, 16);

        await AuthenticationProtocol.AuthenticateAsync(device, KeyType.Aes128, device.Key, TestContext.Current.CancellationToken);

        Assert.All(device.Commands[1].Data.ToArray(), b => Assert.Equal(0, b));
    }

    [Theory]
    [InlineData("7D0A8008", 8, "")]       // wrong outer tag
    [InlineData("7C0A8108", 8, "")]       // wrong inner tag
    [InlineData("7C098007", 7, "")]       // value one byte too short
    [InlineData("7C0B8009", 9, "")]       // value one byte too long
    [InlineData("7C0A8008", 7, "")]       // value truncated
    [InlineData("7C0A80", 0, "")]         // inner element truncated after its tag
    [InlineData("7C", 0, "")]             // outer length missing
    [InlineData("", 0, "")]               // no data
    [InlineData("7C808008", 8, "0000")]   // indefinite outer length
    [InlineData("7C0A8080", 8, "0000")]   // indefinite inner length
    [InlineData("7C0A8008", 8, "00")]     // trailing byte after the 7C element
    [InlineData("7C0A8008", 8, "7C00")]   // second element after the 7C element
    [InlineData("7C0B8008", 8, "00")]     // trailing byte inside 7C after the witness
    [InlineData("7C0E8008", 8, "81020000")] // second element inside 7C after the witness
    public async Task AuthenticateAsync_MalformedWitnessResponse_ThrowsBadResponseExceptionAndSendsNoFurtherCommand(
        string header, int valueLength, string trailer)
    {
        byte[] response = [.. Convert.FromHexString(header), .. new byte[valueLength], .. Convert.FromHexString(trailer)];
        using var device = new FakeDevice(KeyType.TripleDes, 24, 8) { WitnessResponseOverride = response };

        await Assert.ThrowsAsync<BadResponseException>(() => AuthenticationProtocol.AuthenticateAsync(
            device, KeyType.TripleDes, device.Key, TestContext.Current.CancellationToken));

        Assert.Single(device.Commands);
    }

    // Each response carries the correctly encrypted challenge, so only the encoding is wrong.
    [Theory]
    [InlineData("wrong inner tag")]
    [InlineData("trailing byte after 7C")]
    [InlineData("trailing byte inside 7C")]
    [InlineData("indefinite outer length")]
    [InlineData("truncated value")]
    public async Task AuthenticateAsync_MalformedChallengeResponse_ThrowsBadResponseException(string malformation)
    {
        Func<byte[], byte[]> encode = malformation switch
        {
            "wrong inner tag" => e => [0x7C, 0x0A, 0x81, 0x08, .. e],
            "trailing byte after 7C" => e => [0x7C, 0x0A, 0x82, 0x08, .. e, 0x00],
            "trailing byte inside 7C" => e => [0x7C, 0x0B, 0x82, 0x08, .. e, 0x00],
            "indefinite outer length" => e => [0x7C, 0x80, 0x82, 0x08, .. e, 0x00, 0x00],
            "truncated value" => e => [0x7C, 0x0A, 0x82, 0x08, .. e.AsSpan(0, 7)],
            _ => throw new ArgumentOutOfRangeException(nameof(malformation))
        };
        using var device = new FakeDevice(KeyType.TripleDes, 24, 8) { EncodeChallengeResponse = encode };

        await Assert.ThrowsAsync<BadResponseException>(() => AuthenticationProtocol.AuthenticateAsync(
            device, KeyType.TripleDes, device.Key, TestContext.Current.CancellationToken));

        Assert.Equal(2, device.Commands.Count);
    }

    [Fact]
    public async Task AuthenticateAsync_ChallengeResponseDoesNotMatchKey_ThrowsBadResponseException()
    {
        using var device = new FakeDevice(KeyType.TripleDes, 24, 8)
        {
            EncodeChallengeResponse = e => [0x7C, 0x0A, 0x82, 0x08, .. e.Select(b => (byte)~b)]
        };

        await Assert.ThrowsAsync<BadResponseException>(() => AuthenticationProtocol.AuthenticateAsync(
            device, KeyType.TripleDes, device.Key, TestContext.Current.CancellationToken));

        Assert.Equal(2, device.Commands.Count);
    }

    private sealed class FakeDevice(KeyType keyType, int keyLength, int blockLength) : IBackend, IDisposable
    {
        public byte[] Key { get; } = Enumerable.Range(1, keyLength).Select(i => (byte)i).ToArray();
        public byte[] Witness { get; } = Enumerable.Range(0xA0, blockLength).Select(i => (byte)i).ToArray();
        public byte[] Challenge { get; private set; } = [];
        public byte[]? WitnessResponseOverride { get; init; }
        public Func<byte[], byte[]>? EncodeChallengeResponse { get; init; }
        public List<ApduCommand> Commands { get; } = [];
        public List<byte[]> CommandData { get; } = [];

        public Task<Initialization> ReadInitialStateAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApduResponse> SendAsync(ApduCommand command, bool throwOnError = true, CancellationToken cancellationToken = default)
        {
            Commands.Add(command);
            byte[] data = command.Data.ToArray();
            CommandData.Add(data);

            if (Commands.Count == 1)
            {
                return Task.FromResult(Ok(WitnessResponseOverride ?? DynamicAuthentication(0x80, Encrypt(Witness))));
            }

            // Expected layout: 7C L 80 n <witness> 81 n <challenge>; pull the challenge out to answer it.
            Challenge = data.Length >= 6 + (2 * blockLength)
                ? data.AsSpan(6 + blockLength, blockLength).ToArray()
                : new byte[blockLength];
            byte[] encrypted = Encrypt(Challenge);
            return Task.FromResult(Ok(EncodeChallengeResponse?.Invoke(encrypted) ?? DynamicAuthentication(0x82, encrypted)));
        }

        private static byte[] DynamicAuthentication(byte tag, byte[] value) =>
            [0x7C, (byte)(value.Length + 2), tag, (byte)value.Length, .. value];

        private static ApduResponse Ok(byte[] data) => new(data, unchecked((short)0x9000));

        private byte[] Encrypt(byte[] block)
        {
            using SymmetricAlgorithm cipher = keyType == KeyType.TripleDes ? TripleDES.Create() : Aes.Create();
            cipher.Key = Key;
            return cipher.EncryptEcb(block, PaddingMode.None);
        }

        public void Dispose()
        {
            CryptographicOperations.ZeroMemory(Key);
            foreach (byte[] bytes in CommandData)
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
    }
}