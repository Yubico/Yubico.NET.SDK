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

using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.OpenPgp.IntegrationTests.TestExtensions;
using Yubico.YubiKit.Tests.Shared;
using Yubico.YubiKit.Tests.Shared.Infrastructure;

namespace Yubico.YubiKit.OpenPgp.IntegrationTests;

public class OpenPgpSessionTests
{
    private static readonly byte[] DefaultUserPin = Encoding.UTF8.GetBytes("123456");
    private static readonly byte[] DefaultAdminPin = Encoding.UTF8.GetBytes("12345678");

    // Reset coverage here checks three retry counters; full erasure/default/ATT preservation
    // needs independent key, certificate, credential, KDF and policy readback.
    // ── Reset & Clean State ──────────────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard)]
    public async Task Reset_RestoresDefaultState(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                var pinStatus = await session.GetPinStatusAsync();
                Assert.Equal(3, pinStatus.AttemptsUser);
                Assert.Equal(0, pinStatus.AttemptsReset);
                Assert.Equal(3, pinStatus.AttemptsAdmin);
            });

    // ── Application Related Data ─────────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard)]
    public async Task GetApplicationRelatedData_ReturnsValidData(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                var appData = await session.GetApplicationRelatedDataAsync();
                Assert.NotNull(appData);
                Assert.NotNull(appData.Aid);
                Assert.NotNull(appData.Discretionary);
                Assert.NotNull(appData.Discretionary.AlgorithmAttributesSig);
                Assert.NotNull(appData.Discretionary.AlgorithmAttributesDec);
                Assert.NotNull(appData.Discretionary.AlgorithmAttributesAut);
            });

    // ── PIN Operations ───────────────────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard)]
    public async Task VerifyPin_DefaultPin_Succeeds(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyPinAsync(DefaultUserPin);
            });

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard)]
    public async Task VerifyAdmin_DefaultPin_Succeeds(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyAdminAsync(DefaultAdminPin);
            });

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard)]
    public async Task VerifyPin_WrongPin_ThrowsWithRemainingAttempts(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                var exception = await Assert.ThrowsAsync<OpenPgpInvalidPinException>(
                    () => session.VerifyPinAsync(Encoding.UTF8.GetBytes("999999")));
                Assert.Equal(2, exception.RetriesRemaining);
                short?[] allowedStatusWords =
                    [unchecked((short)0x63C2), SWConstants.SecurityStatusNotSatisfied];
                Assert.Contains(exception.SW, allowedStatusWords);
            });

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard)]
    public async Task ChangePin_AndRestore_Succeeds(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                var newPin = Encoding.UTF8.GetBytes("654321");

                // Change PIN
                await session.ChangePinAsync(DefaultUserPin, newPin);

                // Verify with new PIN
                await session.VerifyPinAsync(newPin);

                // Restore original PIN
                await session.ChangePinAsync(newPin, DefaultUserPin);

                // Verify restored PIN
                await session.VerifyPinAsync(DefaultUserPin);
            });

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard)]
    public async Task ChangeAdmin_AndRestore_Succeeds(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                var newAdminPin = Encoding.UTF8.GetBytes("87654321");

                await session.ChangeAdminAsync(DefaultAdminPin, newAdminPin);
                await session.VerifyAdminAsync(newAdminPin);
                await session.ChangeAdminAsync(newAdminPin, DefaultAdminPin);
                await session.VerifyAdminAsync(DefaultAdminPin);
            });

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard)]
    public async Task GetPinStatus_DefaultState_ReturnsExpected(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                var status = await session.GetPinStatusAsync();
                Assert.Equal(3, status.AttemptsUser);
                Assert.Equal(0, status.AttemptsReset);
                Assert.Equal(3, status.AttemptsAdmin);
            });

    // ── Algorithm Attributes ─────────────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard)]
    public async Task GetAlgorithmAttributes_DefaultState_ReturnsRsa2048(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                var sigAttrs = await session.GetAlgorithmAttributesAsync(KeyRef.Sig);
                Assert.IsType<RsaAttributes>(sigAttrs);
                Assert.Equal(2048, ((RsaAttributes)sigAttrs).NLen);

                var decAttrs = await session.GetAlgorithmAttributesAsync(KeyRef.Dec);
                Assert.IsType<RsaAttributes>(decAttrs);
                Assert.Equal(2048, ((RsaAttributes)decAttrs).NLen);

                var autAttrs = await session.GetAlgorithmAttributesAsync(KeyRef.Aut);
                Assert.IsType<RsaAttributes>(autAttrs);
                Assert.Equal(2048, ((RsaAttributes)autAttrs).NLen);
            });

    // ── Key Generation: EC ───────────────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.2.0")]
    public async Task GenerateEcKey_P256_Succeeds(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyAdminAsync(DefaultAdminPin);
                await session.GenerateKeyAsync(KeyRef.Sig, EcAttributes.Create(KeyRef.Sig, KeyType.P256));

                var attrs = await session.GetAlgorithmAttributesAsync(KeyRef.Sig);
                Assert.IsType<EcAttributes>(attrs);
                Assert.Equal(KeyType.P256, ((EcAttributes)attrs).KeyType);
            });

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.2.0")]
    public async Task GenerateEcKey_P256_PublicKeyReadable(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyAdminAsync(DefaultAdminPin);
                await session.GenerateKeyAsync(KeyRef.Sig, EcAttributes.Create(KeyRef.Sig, KeyType.P256));

                var pubKey = await session.GetPublicKeyAsync(KeyRef.Sig);
                Assert.True(pubKey.Length > 0);
            });

    // ── Key Generation: RSA ──────────────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard)]
    public async Task GenerateRsaKey_2048_Succeeds(YubiKeyTestState state)
    {
        Skip.If(state.FirmwareVersion >= new FirmwareVersion(4, 2, 0) &&
            state.FirmwareVersion < new FirmwareVersion(4, 3, 5),
            "On-card RSA generation is disabled by the OpenPGP ROCA policy.");

        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyAdminAsync(DefaultAdminPin);
                await session.GenerateKeyAsync(KeyRef.Sig, RsaAttributes.Create(RsaSize.Rsa2048));

                var attrs = await session.GetAlgorithmAttributesAsync(KeyRef.Sig);
                Assert.IsType<RsaAttributes>(attrs);
                Assert.Equal(2048, ((RsaAttributes)attrs).NLen);

                var pubKey = await session.GetPublicKeyAsync(KeyRef.Sig);
                Assert.True(pubKey.Length > 0);
            });
    }

    // ── Signature response shape: EC ─────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.2.0")]
    public async Task Sign_EcP256_ProducesValidSignature(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyAdminAsync(DefaultAdminPin);
                await session.GenerateKeyAsync(KeyRef.Sig, EcAttributes.Create(KeyRef.Sig, KeyType.P256));

                var message = "Hello OpenPGP"u8.ToArray();

                // Verify PIN for signing — default useExtendedMode=false sends P2=0x81 (signature mode)
                await session.VerifyPinAsync(DefaultUserPin);

                var signature = await session.SignAsync(message, HashAlgorithmName.SHA256);
                using var publicKey = await ReadP256SigningKeyAsync(session);
                Assert.True(publicKey.VerifyData(message, signature.Span, HashAlgorithmName.SHA256,
                    DSASignatureFormat.Rfc3279DerSequence));
            });

    // ── Signature response shape: RSA ────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard)]
    public async Task Sign_Rsa2048_ProducesSignature(YubiKeyTestState state)
    {
        Skip.If(state.FirmwareVersion >= new FirmwareVersion(4, 2, 0) &&
            state.FirmwareVersion < new FirmwareVersion(4, 3, 5),
            "On-card RSA generation is disabled by the OpenPGP ROCA policy.");

        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyAdminAsync(DefaultAdminPin);
                await session.GenerateKeyAsync(KeyRef.Sig, RsaAttributes.Create(RsaSize.Rsa2048));

                var message = "Hello RSA OpenPGP"u8.ToArray();

                // Verify PIN for signing — default useExtendedMode=false sends P2=0x81 (signature mode)
                await session.VerifyPinAsync(DefaultUserPin);

                var signature = await session.SignAsync(message, HashAlgorithmName.SHA256);
                var fields = await ReadSigningKeyFieldsAsync(session);
                using var publicKey = RSA.Create(new RSAParameters
                {
                    Modulus = fields[0x81].ToArray(),
                    Exponent = fields[0x82].ToArray(),
                });
                Assert.True(publicKey.VerifyData(message, signature.Span, HashAlgorithmName.SHA256,
                    RSASignaturePadding.Pkcs1));
            });
    }

    // ── Authenticate ─────────────────────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.2.0")]
    public async Task Authenticate_EcP256_ProducesSignature(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyAdminAsync(DefaultAdminPin);
                await session.GenerateKeyAsync(KeyRef.Aut, EcAttributes.Create(KeyRef.Aut, KeyType.P256));

                var data = "Auth challenge"u8.ToArray();

                // Authenticate needs extended=true → P2=0x82 (non-signature operations)
                await session.VerifyPinAsync(DefaultUserPin, useExtendedMode: true);

                var result = await session.AuthenticateAsync(data, HashAlgorithmName.SHA256);
                Assert.True(result.Length > 0);
            });

    // ── Certificate CRUD ─────────────────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.2.0")]
    public async Task Certificate_PutGetDelete_Succeeds(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyAdminAsync(DefaultAdminPin);
                await session.GenerateKeyAsync(KeyRef.Sig, EcAttributes.Create(KeyRef.Sig, KeyType.P256));

                // Create a self-signed certificate for testing
                using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                var certReq = new CertificateRequest(
                    "CN=OpenPGP Test",
                    ecdsa,
                    HashAlgorithmName.SHA256);
                using var cert = certReq.CreateSelfSigned(
                    DateTimeOffset.UtcNow,
                    DateTimeOffset.UtcNow.AddYears(1));

                // Put certificate
                await session.PutCertificateAsync(KeyRef.Sig, cert);

                // Get certificate
                var retrieved = await session.GetCertificateAsync(KeyRef.Sig);
                Assert.NotNull(retrieved);
                Assert.Equal(cert.RawData, retrieved!.RawData);

                // Delete certificate
                await session.DeleteCertificateAsync(KeyRef.Sig);

                var afterDelete = await session.GetCertificateAsync(KeyRef.Sig);
                Assert.Null(afterDelete);
            });

    // ── Key Attestation ──────────────────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.2.0")]
    public async Task AttestKey_BindsCertificateToGeneratedSigningKey(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyAdminAsync(DefaultAdminPin);
                await session.GenerateKeyAsync(KeyRef.Sig, EcAttributes.Create(KeyRef.Sig, KeyType.P256));

                // Attest uses default PIN verification (extended=false, P2=0x81)
                // per ykman canonical: verify_pin(pin) before attest_key(key)
                await session.VerifyPinAsync(DefaultUserPin);
                using var attestCert = await session.AttestKeyAsync(KeyRef.Sig);
                using var generatedKey = await ReadP256SigningKeyAsync(session);
                using var certifiedKey = attestCert.GetECDsaPublicKey();
                Assert.NotNull(certifiedKey);
                Assert.Equal(generatedKey.ExportSubjectPublicKeyInfo(), certifiedKey.ExportSubjectPublicKeyInfo());

                // This verifies the signature under the card's reported ATT key, not manufacturer trust.
                using var issuer = await session.GetCertificateAsync(KeyRef.Att);
                Assert.NotNull(issuer);
                Assert.True(VerifyAttestationIssuerSignature(attestCert, issuer));
            });

    /// <summary>
    ///     Checks rejection under Admin-only authorization, then ordinary User authorization and
    ///     replacement of stored certificate bytes. This case leaves chain trust and key binding unverified.
    /// </summary>
    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.2.0")]
    [Trait("Audit", "YESDK-1634")]
    public async Task AttestKey_RequiresUserPin_AndReplacesCardholderCertificate(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyAdminAsync(DefaultAdminPin);
                await session.GenerateKeyAsync(KeyRef.Sig, EcAttributes.Create(KeyRef.Sig, KeyType.P256));

                using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                using var stored = new CertificateRequest("CN=Audit 26j", ecdsa, HashAlgorithmName.SHA256)
                    .CreateSelfSigned(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddYears(1));
                await session.PutCertificateAsync(KeyRef.Sig, stored);

                // Admin PIN is verified, User PIN is not: the device must refuse.
                var withoutUserPin = await Record.ExceptionAsync(() => session.AttestKeyAsync(KeyRef.Sig));
                Assert.IsType<ApduException>(withoutUserPin);
                using var stillStored = await session.GetCertificateAsync(KeyRef.Sig);
                Assert.NotNull(stillStored);
                Assert.Equal(stored.RawData, stillStored.RawData);

                await session.VerifyPinAsync(DefaultUserPin);
                using var attestation = await session.AttestKeyAsync(KeyRef.Sig);

                using var nowStored = await session.GetCertificateAsync(KeyRef.Sig);
                Assert.NotNull(nowStored);
                Assert.Equal(attestation.RawData, nowStored.RawData);
                Assert.NotEqual(stored.RawData, nowStored.RawData);
            });

    private static async Task<ECDsa> ReadP256SigningKeyAsync(IOpenPgpSession session)
    {
        var fields = await ReadSigningKeyFieldsAsync(session);
        var point = fields[0x86].Span;
        Assert.Equal(65, point.Length);
        Assert.Equal(0x04, point[0]);
        return ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = point[1..33].ToArray(), Y = point[33..].ToArray() },
        });
    }

    private static bool VerifyAttestationIssuerSignature(X509Certificate2 certificate, X509Certificate2 issuer)
    {
        var reader = new AsnReader(certificate.RawData, AsnEncodingRules.DER);
        var certificateSequence = reader.ReadSequence();
        var tbs = certificateSequence.ReadEncodedValue();
        var algorithm = certificateSequence.ReadSequence().ReadObjectIdentifier();
        var signature = certificateSequence.ReadBitString(out int unusedBits);
        Assert.Equal(0, unusedBits);
        certificateSequence.ThrowIfNotEmpty();
        reader.ThrowIfNotEmpty();

        using var ecdsa = issuer.GetECDsaPublicKey();
        using var rsa = issuer.GetRSAPublicKey();
        return algorithm switch
        {
            "1.2.840.10045.4.3.2" when ecdsa is not null => ecdsa.VerifyData(tbs.Span, signature,
                HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence),
            "1.2.840.113549.1.1.11" when rsa is not null => rsa.VerifyData(tbs.Span, signature,
                HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1),
            _ => throw new NotSupportedException($"Unqualified OpenPGP attestation signature algorithm {algorithm}."),
        };
    }

    private static async Task<IDictionary<int, ReadOnlyMemory<byte>>> ReadSigningKeyFieldsAsync(IOpenPgpSession session)
    {
        var bytes = await session.GetPublicKeyAsync(KeyRef.Sig);
        return ReadPublicKeyFields(bytes.Span);
    }

    /// <summary>Returns a copy of each field of a 7F49 public key template, by tag; a repeated tag keeps the last.</summary>
    private static Dictionary<int, ReadOnlyMemory<byte>> ReadPublicKeyFields(ReadOnlySpan<byte> encoded)
    {
        var outer = new TlvReader(encoded);
        var inner = new TlvReader(outer.ReadValue(0x7F49));
        var fields = new Dictionary<int, ReadOnlyMemory<byte>>();
        while (inner.TryRead(out var element))
        {
            fields[element.Tag] = element.Value.ToArray();
        }

        return fields;
    }

    // ── UIF (Touch Policy) ───────────────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "4.2.0")]
    public async Task GetUif_DefaultState_ReturnsOff(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                var uif = await session.GetUifAsync(KeyRef.Sig);
                Assert.Equal(Uif.Off, uif);
            });

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "4.2.0")]
    public async Task SetUif_On_ThenReadBack(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyAdminAsync(DefaultAdminPin);
                await session.SetUifAsync(KeyRef.Sig, Uif.On);

                var uif = await session.GetUifAsync(KeyRef.Sig);
                Assert.Equal(Uif.On, uif);
            });

    // ── Key Information ──────────────────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.2.0")]
    public async Task GetKeyInformation_AfterGenerate_ShowsGenerated(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyAdminAsync(DefaultAdminPin);
                await session.GenerateKeyAsync(KeyRef.Sig, EcAttributes.Create(KeyRef.Sig, KeyType.P256));

                var keyInfo = await session.ListKeyInformationAsync();
                Assert.True(keyInfo.ContainsKey(KeyRef.Sig));
                Assert.Equal(KeyStatus.Generated, keyInfo[KeyRef.Sig]);
            });

    // ── Fingerprints & Generation Times ──────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard)]
    public async Task GetFingerprints_AfterReset_ReturnsFourEntries(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                var fingerprints = await session.GetKeyFingerprintsAsync();
                Assert.NotNull(fingerprints);

                // This case expects a four-slot profile; historical three-slot cards need separate applicability.
                // Fingerprint lengths establish field shape rather than key presence.
                Assert.Contains(KeyRef.Sig, fingerprints.Keys);
                Assert.Contains(KeyRef.Dec, fingerprints.Keys);
                Assert.Contains(KeyRef.Aut, fingerprints.Keys);
                Assert.Contains(KeyRef.Att, fingerprints.Keys);

                foreach (var (_, fp) in fingerprints)
                {
                    Assert.Equal(20, fp.Length);
                }
            });

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard)]
    public async Task GetGenerationTimes_AfterReset_ReturnsFourEntries(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                var times = await session.GetGenerationTimesAsync();
                Assert.NotNull(times);

                // This case expects four reported slots; it leaves historical three-slot applicability open.
                Assert.Contains(KeyRef.Sig, times.Keys);
                Assert.Contains(KeyRef.Dec, times.Keys);
                Assert.Contains(KeyRef.Aut, times.Keys);
                Assert.Contains(KeyRef.Att, times.Keys);
            });

    // ── Signature Counter ────────────────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard)]
    public async Task GetSignatureCounter_DefaultState_ReturnsZero(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                var counter = await session.GetSignatureCounterAsync();
                Assert.Equal(0, counter);
            });

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.2.0")]
    public async Task GetSignatureCounter_AfterOneSignature_ReturnsOne(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyAdminAsync(DefaultAdminPin);
                await session.GenerateKeyAsync(KeyRef.Sig, EcAttributes.Create(KeyRef.Sig, KeyType.Ed25519));
                await session.VerifyPinAsync(DefaultUserPin);
                await session.SignAsync("signature counter"u8.ToArray(), HashAlgorithmName.SHA256);

                var counter = await session.GetSignatureCounterAsync();
                Assert.Equal(1, counter);
            });

    // ── Supported Algorithms ─────────────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.2.0")]
    public async Task GetSupportedAlgorithms_ReturnsSupportedAlgorithms(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                var algorithms = await session.GetSupportedAlgorithmsAsync();
                Assert.NotEmpty(algorithms);

                // Should contain entries for at least SIG, DEC, AUT
                var keyRefs = algorithms.Select(x => x.KeyRef).Distinct().ToList();
                Assert.Contains(KeyRef.Sig, keyRefs);
                Assert.Contains(KeyRef.Dec, keyRefs);
                Assert.Contains(KeyRef.Aut, keyRefs);
            });

    // ── Delete Key ───────────────────────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.2.0")]
    public async Task DeleteKey_AfterGenerate_Succeeds(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                await session.VerifyAdminAsync(DefaultAdminPin);
                await session.GenerateKeyAsync(KeyRef.Sig, EcAttributes.Create(KeyRef.Sig, KeyType.P256));

                // Key should exist
                var keyInfo = await session.ListKeyInformationAsync();
                Assert.Equal(KeyStatus.Generated, keyInfo[KeyRef.Sig]);

                // Delete key
                await session.DeleteKeyAsync(KeyRef.Sig);

                // Key should be gone
                keyInfo = await session.ListKeyInformationAsync();
                Assert.Equal(KeyStatus.None, keyInfo[KeyRef.Sig]);
            });

    // ── KDF Configuration ────────────────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard)]
    public async Task GetKdf_DefaultState_ReturnsKdfNone(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                var kdf = await session.GetKdfAsync();
                Assert.IsType<KdfNone>(kdf);
            });

    // ── Get Challenge ────────────────────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard)]
    public async Task GetChallenge_ReturnsRandomBytes(YubiKeyTestState state) =>
        await state.WithOpenPgpSessionAsync(
            resetBeforeUse: true,
            action: async session =>
            {
                var challenge1 = await session.GetChallengeAsync(16);
                var challenge2 = await session.GetChallengeAsync(16);

                Assert.Equal(16, challenge1.Length);
                Assert.Equal(16, challenge2.Length);
                // Unequal samples establish this pair differs; they provide no statistical RNG qualification.
                Assert.False(challenge1.Span.SequenceEqual(challenge2.Span));
            });
}