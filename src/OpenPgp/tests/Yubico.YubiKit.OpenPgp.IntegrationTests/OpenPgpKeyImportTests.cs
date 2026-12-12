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

using System.Security.Cryptography;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.OpenPgp.IntegrationTests.TestExtensions;
using Yubico.YubiKit.Tests.Shared;
using Yubico.YubiKit.Tests.Shared.Infrastructure;

namespace Yubico.YubiKit.OpenPgp.IntegrationTests;

/// <summary>
///     PutKeyAsync round trips: the card must hold the key the host generated, shown by verifying the
///     card's signature with the host's public key, or by comparing the card's public key with a known
///     test vector's.
/// </summary>
public class OpenPgpKeyImportTests
{
    private static readonly byte[] DefaultUserPin = "123456"u8.ToArray();
    private static readonly byte[] DefaultAdminPin = "12345678"u8.ToArray();

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard)]
    public async Task ImportRsaKey_2048_ThenSign_VerifiesWithTheHostPublicKey(YubiKeyTestState state)
    {
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyAdminAsync(DefaultAdminPin);
                using var rsa = RSA.Create(2048);
                using var key = RSAPrivateKey.CreateFromParameters(rsa.ExportParameters(includePrivateParameters: true));

                await session.PutKeyAsync(KeyRef.Sig, key);

                var keyInfo = await session.ListKeyInformationAsync();
                Assert.Equal(KeyStatus.Imported, keyInfo[KeyRef.Sig]);
                Assert.Equal(RsaImportFormat.Standard, Assert.IsType<RsaAttributes>(await session.GetAlgorithmAttributesAsync(KeyRef.Sig)).ImportFormat);

                var message = "Import RSA test"u8.ToArray();
                await session.VerifyPinAsync(DefaultUserPin);
                var signature = await session.SignAsync(message, HashAlgorithmName.SHA256);
                Assert.True(rsa.VerifyData(message, signature.Span, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
            });
    }

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.2.0")]
    public async Task ImportEcKey_P256_ThenSign_VerifiesWithTheHostPublicKey(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyAdminAsync(DefaultAdminPin);
                using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                using var key = ECPrivateKey.CreateFromParameters(ecdsa.ExportParameters(includePrivateParameters: true));

                await session.PutKeyAsync(KeyRef.Sig, key);

                var keyInfo = await session.ListKeyInformationAsync();
                Assert.Equal(KeyStatus.Imported, keyInfo[KeyRef.Sig]);
                Assert.Equal(KeyType.P256, Assert.IsType<EcAttributes>(await session.GetAlgorithmAttributesAsync(KeyRef.Sig)).KeyType);

                var message = "Import EC P256 test"u8.ToArray();
                await session.VerifyPinAsync(DefaultUserPin);
                var signature = await session.SignAsync(message, HashAlgorithmName.SHA256);
                Assert.True(ecdsa.VerifyData(message, signature.Span, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
            });

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.2.0")]
    public async Task ImportEcKey_P384_ThenSign_VerifiesWithTheHostPublicKey(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyAdminAsync(DefaultAdminPin);
                using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP384);
                using var key = ECPrivateKey.CreateFromParameters(ecdsa.ExportParameters(includePrivateParameters: true));

                await session.PutKeyAsync(KeyRef.Sig, key);

                Assert.Equal(KeyStatus.Imported, (await session.ListKeyInformationAsync())[KeyRef.Sig]);

                var message = "Import EC P384 test"u8.ToArray();
                await session.VerifyPinAsync(DefaultUserPin);
                var signature = await session.SignAsync(message, HashAlgorithmName.SHA384);
                Assert.True(ecdsa.VerifyData(message, signature.Span, HashAlgorithmName.SHA384, DSASignatureFormat.Rfc3279DerSequence));
            });

    /// <summary>Compares the card public key with RFC 8032's public key for the imported seed; no signing is exercised.</summary>
    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.2.0")]
    public async Task ImportEcKey_Ed25519_CardReportsTheTestVectorPublicKey(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyAdminAsync(DefaultAdminPin);
                using var key = Curve25519PrivateKey.CreateFromValue(Curve25519TestVectors.Ed25519Test1Seed, KeyType.Ed25519);

                await session.PutKeyAsync(KeyRef.Sig, key);

                Assert.Equal(KeyStatus.Imported, (await session.ListKeyInformationAsync())[KeyRef.Sig]);
                Assert.Equal(KeyType.Ed25519, Assert.IsType<EcAttributes>(await session.GetAlgorithmAttributesAsync(KeyRef.Sig)).KeyType);
                Assert.Equal(Curve25519TestVectors.Ed25519Test1PublicKey, await ReadEcPublicPointAsync(session, KeyRef.Sig));
            });

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.2.0")]
    public async Task Sign_Ed25519_MatchesRfc8032Signature(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                // RFC 8032 §7.1, test 2: one-byte message and deterministic signature for this seed.
                var seed = Curve25519TestVectors.Ed25519Test2Seed;
                var expected = Curve25519TestVectors.Ed25519Test2Signature;
                await session.VerifyAdminAsync(DefaultAdminPin);
                using var key = Curve25519PrivateKey.CreateFromValue(seed, KeyType.Ed25519);
                await session.PutKeyAsync(KeyRef.Sig, key);
                await session.VerifyPinAsync(DefaultUserPin);

                var signature = await session.SignAsync(Curve25519TestVectors.Ed25519Test2Message, HashAlgorithmName.SHA256);
                Assert.Equal(expected, signature.ToArray());
            });

    /// <summary>
    ///     Compares the card public key with the RFC 7748 vector after scalar-byte reversal for import.
    ///     This checks import/public-key correspondence; X25519 agreement requires a separate operation.
    /// </summary>
    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.2.0")]
    public async Task ImportEcKey_X25519_ToDec_CardReportsTheTestVectorPublicKey(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyAdminAsync(DefaultAdminPin);
                using var key = Curve25519PrivateKey.CreateFromValue(Curve25519TestVectors.X25519AlicePrivateKey, KeyType.X25519);

                await session.PutKeyAsync(KeyRef.Dec, key);

                Assert.Equal(KeyStatus.Imported, (await session.ListKeyInformationAsync())[KeyRef.Dec]);
                Assert.Equal(KeyType.X25519, Assert.IsType<EcAttributes>(await session.GetAlgorithmAttributesAsync(KeyRef.Dec)).KeyType);
                Assert.Equal(Curve25519TestVectors.X25519AlicePublicKey, await ReadEcPublicPointAsync(session, KeyRef.Dec));
            });

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.2.0")]
    public async Task X25519Decipher_MatchesRfc7748SharedSecret(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                // RFC 7748 §6.1: Alice's scalar, Bob's public key and their independently published secret.
                var bobPublic = Curve25519TestVectors.X25519BobPublicKey;
                var expected = Curve25519TestVectors.X25519SharedSecret;
                await session.VerifyAdminAsync(DefaultAdminPin);
                using var key = Curve25519PrivateKey.CreateFromValue(Curve25519TestVectors.X25519AlicePrivateKey, KeyType.X25519);
                await session.PutKeyAsync(KeyRef.Dec, key);

                await session.VerifyPinAsync(DefaultUserPin, useExtendedMode: true);
                var actual = await session.DecryptAsync(bobPublic);
                Assert.True(CryptographicOperations.FixedTimeEquals(expected, actual.Span));
            });

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.2.0")]
    public async Task ImportEcKey_P256_ToAuth_ThenAuthenticate_VerifiesWithTheHostPublicKey(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyAdminAsync(DefaultAdminPin);
                using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                using var key = ECPrivateKey.CreateFromParameters(ecdsa.ExportParameters(includePrivateParameters: true));

                await session.PutKeyAsync(KeyRef.Aut, key);

                Assert.Equal(KeyStatus.Imported, (await session.ListKeyInformationAsync())[KeyRef.Aut]);

                var data = "Auth import test"u8.ToArray();
                await session.VerifyPinAsync(DefaultUserPin, useExtendedMode: true);
                var signature = await session.AuthenticateAsync(data, HashAlgorithmName.SHA256);
                Assert.True(ecdsa.VerifyData(data, signature.Span, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
            });

    /// <summary>GENERATE ASYMMETRIC KEY PAIR (read) returns 7F49 { 86 = public point }.</summary>
    private static async Task<byte[]> ReadEcPublicPointAsync(IOpenPgpSession session, KeyRef keyRef)
    {
        var response = await session.GetPublicKeyAsync(keyRef);
        return ReadEcPublicPoint(response.Span);
    }

    private static byte[] ReadEcPublicPoint(ReadOnlySpan<byte> encoded)
    {
        var outer = new TlvReader(encoded);
        var inner = new TlvReader(outer.ReadValue(0x7F49), new TlvReaderOptions { AllowDuplicateTags = true });
        return inner.GetValue(0x86).ToArray();
    }
}