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
using System.Security.Cryptography.X509Certificates;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Protocols.SmartCard.Scp;
using Yubico.YubiKit.Core.UnitTests.Cryptography;
using Yubico.YubiKit.Core.UnitTests.Protocols.SmartCard.Apdu.Fakes;

namespace Yubico.YubiKit.Core.UnitTests.Protocols.SmartCard.Scp;

/// <summary>
///     Pins the bytes of the SCP11 authenticate command and the session that a fixed authenticate response
///     produces. A fixed OCE key replaces the generated ephemeral key so the command is reproducible.
/// </summary>
/// <remarks>
///     The fixture reuses the deterministic inputs of <see cref="Scp11X963KdfTests"/>: one key pair serves as the
///     OCE ephemeral key, the OCE static key and the SD static key, and the receipt matches those inputs.
/// </remarks>
[Collection(CryptographyProvidersCollection.Name)]
public class ScpStateScp11Tests
{
    private const string OcePrivateKeyHex = "549D2A8A03E62DC829ADE4D6850DB9568475147C59EF238F122A08CF557CDB91";

    private const string OcePublicPointHex =
        "04680103F07EBE8E9F8C56A39BA96CC7A0F236D94F68410A05C62A1675C14712079A93453F9A52F76EB87E75C5A0D600AD88C843B260820A6DF978205B2B388BAC";

    private const string SdEphemeralPointCoordinatesHex =
        "182899E51687194868973A16A397EE4BED7DC76800B5614747828DF04446BB4E01AE0614B481317115EEC5A5D09F1E18119BE57B716D87D739288D15BF051167";

    private const string SdEphemeralKeyTlvHex = "5F494104" + SdEphemeralPointCoordinatesHex;

    private const string ReceiptTlvHex = "8610171632BF1F7B2CCC8A7BA3254F987AAA";

    [Fact]
    public async Task Scp11InitAsync_Scp11b_SendsKeyAgreementTemplateAndDerivesFixedSession()
    {
        var raw = new FakeApduProcessor { Formatter = new ApduFormatterShort() };
        byte[]? sentData = null;
        raw.EnqueueResponse(() =>
        {
            sentData = raw.TransmittedCommands[^1].Data.ToArray();
            return Ok(Convert.FromHexString(SdEphemeralKeyTlvHex + ReceiptTlvHex));
        });
        using var keyParams = CreateScp11bParameters();

        using var state = await RunWithFixedEphemeralKey(() => ScpState.Scp11InitAsync(raw, keyParams,
            TestContext.Current.CancellationToken));

        ApduCommand command = Assert.Single(raw.TransmittedCommands);
        Assert.Equal(0x80, command.Cla);
        Assert.Equal(0x88, command.Ins);
        Assert.Equal(0x01, command.P1);
        Assert.Equal(ScpKid.SCP11b, command.P2);
        Assert.Equal(
            Convert.FromHexString("A60D9002110095013C8001888101105F4941" + OcePublicPointHex),
            sentData);
        Assert.All(command.Data.ToArray(), value => Assert.Equal(0, value));

        // The derived S-ENC, S-MAC and DEK, and the receipt as initial MAC chaining value, fix these outputs.
        Span<byte> mac = stackalloc byte[8];
        state.Mac([0x84, 0xCA, 0x00, 0x66], mac);
        Assert.Equal("524075B8D9E71335", Convert.ToHexString(mac));
        Assert.Equal("335EB5DE21235A6A95F7CF43FE60FB0D", Convert.ToHexString(state.Encrypt([0x01, 0x02])));
        Assert.Equal("362EB70DFBA9BD030457A5D931AE2136",
            Convert.ToHexString(state.GetDataEncryptor()(new byte[16])));
    }

    [Theory]
    [InlineData(ScpKid.SCP11a, 0x01)]
    [InlineData(ScpKid.SCP11c, 0x03)]
    public async Task Scp11InitAsync_Scp11aOrC_SendsCertificatesThenKeyAgreementTemplate(byte kid, byte scpType)
    {
        var raw = new FakeApduProcessor { Formatter = new ApduFormatterShort() };
        raw.EnqueueResponse(0x90, 0x00);
        byte[]? sentData = null;
        raw.EnqueueResponse(() =>
        {
            sentData = raw.TransmittedCommands[^1].Data.ToArray();
            // A receipt of zeros cannot match, so setup stops after the key agreement.
            return Ok(Convert.FromHexString(SdEphemeralKeyTlvHex + "8610" + new string('0', 32)));
        });
        using var certificate = CreateCertificate();
        using var keyParams = new Scp11KeyParameters(
            new KeyReference(kid, 0x01),
            CreateSdPublicKey(),
            ECPrivateKey.CreateFromValue(Convert.FromHexString(OcePrivateKeyHex), KeyType.P256),
            new KeyReference(0x10, 0x02),
            [certificate]);

        var error = await Assert.ThrowsAsync<BadResponseException>(() => RunWithFixedEphemeralKey(() =>
            ScpState.Scp11InitAsync(raw, keyParams, TestContext.Current.CancellationToken)));

        Assert.Equal("Receipt does not match", error.Message);
        Assert.Equal(2, raw.TransmittedCommands.Count);
        ApduCommand command = raw.TransmittedCommands[1];
        Assert.Equal(0x82, command.Ins);
        Assert.Equal(0x01, command.P1);
        Assert.Equal(kid, command.P2);
        Assert.Equal(
            Convert.FromHexString($"A60D900211{scpType:X2}95013C8001888101105F4941" + OcePublicPointHex),
            sentData);
    }

    [Fact]
    public async Task Scp11InitAsync_ResponseWithExtraWellFormedTlv_IgnoresIt()
    {
        var raw = new FakeApduProcessor { Formatter = new ApduFormatterShort() };
        raw.EnqueueResponse(0x90, 0x00, Convert.FromHexString(SdEphemeralKeyTlvHex + ReceiptTlvHex + "990100"));
        using var keyParams = CreateScp11bParameters();

        using var state = await RunWithFixedEphemeralKey(() => ScpState.Scp11InitAsync(raw, keyParams,
            TestContext.Current.CancellationToken));

        Assert.NotNull(state);
    }

    [Theory]
    [InlineData(SdEphemeralKeyTlvHex + ReceiptTlvHex + "990500")] // Truncated TLV after the receipt
    [InlineData(SdEphemeralKeyTlvHex + "86")] // Receipt without a length
    [InlineData("5F494104182899")] // Truncated SD key
    public async Task Scp11InitAsync_MalformedResponse_ThrowsBadResponseException(string responseHex)
    {
        var raw = new FakeApduProcessor { Formatter = new ApduFormatterShort() };
        raw.EnqueueResponse(0x90, 0x00, Convert.FromHexString(responseHex));
        using var keyParams = CreateScp11bParameters();

        await Assert.ThrowsAsync<BadResponseException>(() => RunWithFixedEphemeralKey(() =>
            ScpState.Scp11InitAsync(raw, keyParams, TestContext.Current.CancellationToken)));
    }

    [Theory]
    [InlineData("5F49020401" + ReceiptTlvHex)] // Two-byte point
    [InlineData("5F4900" + ReceiptTlvHex)] // Empty point
    [InlineData("5F4941" + "03" + SdEphemeralPointCoordinatesHex + ReceiptTlvHex)] // Not uncompressed
    [InlineData("5F4942" + "04" + SdEphemeralPointCoordinatesHex + "00" + ReceiptTlvHex)] // One byte too long
    public async Task Scp11InitAsync_SdKeyWithWrongPointShape_ThrowsBadResponseException(string responseHex)
    {
        var raw = new FakeApduProcessor { Formatter = new ApduFormatterShort() };
        raw.EnqueueResponse(0x90, 0x00, Convert.FromHexString(responseHex));
        using var keyParams = CreateScp11bParameters();

        var error = await Assert.ThrowsAsync<BadResponseException>(() => RunWithFixedEphemeralKey(() =>
            ScpState.Scp11InitAsync(raw, keyParams, TestContext.Current.CancellationToken)));

        Assert.Contains("uncompressed P-256 point", error.Message, StringComparison.Ordinal);
        Assert.Null(error.InnerException);
    }

    [Fact]
    public async Task Scp11InitAsync_SdKeyNotOnCurve_ThrowsBadResponseExceptionWithCryptographicInner()
    {
        var raw = new FakeApduProcessor { Formatter = new ApduFormatterShort() };
        raw.EnqueueResponse(0x90, 0x00, Convert.FromHexString("5F494104" + new string('0', 128) + ReceiptTlvHex));
        using var keyParams = CreateScp11bParameters();

        var error = await Assert.ThrowsAsync<BadResponseException>(() => RunWithFixedEphemeralKey(() =>
            ScpState.Scp11InitAsync(raw, keyParams, TestContext.Current.CancellationToken)));

        Assert.Contains("not a point on P-256", error.Message, StringComparison.Ordinal);
        Assert.IsType<CryptographicException>(error.InnerException);
    }

    private static async Task<ScpState> RunWithFixedEphemeralKey(Func<Task<ScpState>> setup)
    {
        Func<IEcdhPrimitives> original = CryptographyProviders.EcdhPrimitivesCreator;
        try
        {
            CryptographyProviders.EcdhPrimitivesCreator = () => new FixedKeyPairEcdhPrimitives();
            return await setup();
        }
        finally
        {
            CryptographyProviders.EcdhPrimitivesCreator = original;
        }
    }

    private static Scp11KeyParameters CreateScp11bParameters() =>
        new(new KeyReference(ScpKid.SCP11b, 0x01), CreateSdPublicKey());

    private static ECPublicKey CreateSdPublicKey() =>
        ECPublicKey.CreateFromValue(Convert.FromHexString(OcePublicPointHex), KeyType.P256);

    private static ApduResponse Ok(byte[] data)
    {
        byte[] response = [.. data, 0x90, 0x00];
        return new ApduResponse(response);
    }

    private static X509Certificate2 CreateCertificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=OCE", key, HashAlgorithmName.SHA256);
        return request.CreateSelfSigned(
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
    }

    /// <summary>Returns the fixed OCE key pair as the generated ephemeral key and computes real agreements.</summary>
    private sealed class FixedKeyPairEcdhPrimitives : IEcdhPrimitives
    {
        public ECParameters GenerateKeyPair(ECCurve curve)
        {
            byte[] point = Convert.FromHexString(OcePublicPointHex);
            return new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                D = Convert.FromHexString(OcePrivateKeyHex),
                Q = new ECPoint { X = point[1..33], Y = point[33..] }
            };
        }

        public byte[] ComputeSharedSecret(ECParameters localPrivateKey, ECParameters remotePublicKey) =>
            EcdhPrimitives.Create().ComputeSharedSecret(localPrivateKey, remotePublicKey);
    }
}