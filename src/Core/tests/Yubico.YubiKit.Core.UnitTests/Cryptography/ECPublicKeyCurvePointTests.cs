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

using System.Numerics;
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Cryptography;

namespace Yubico.YubiKit.Core.UnitTests.Cryptography;

/// <summary>
/// Tests that <see cref="ECPublicKey"/> accepts only points on the key's curve, for every short-Weierstrass curve
/// the SDK models.
/// </summary>
/// <remarks>
/// The generator points and primes are the published values from SEC 2 v2 (P-256, P-384, P-521, secp256k1) and
/// RFC 5639 (Brainpool), restated here rather than read from the SDK or the platform provider.
/// </remarks>
public class ECPublicKeyCurvePointTests
{
    public static TheoryData<KeyType> Curves =>
    [
        KeyType.P256, KeyType.P384, KeyType.P521, KeyType.Secp256k1,
        KeyType.BrainpoolP256r1, KeyType.BrainpoolP384r1, KeyType.BrainpoolP512r1,
    ];

    [Theory]
    [MemberData(nameof(Curves))]
    public void CreateFromValue_GeneratorPoint_ReturnsKey(KeyType keyType)
    {
        var generator = Convert.FromHexString(Generator(keyType));

        var key = ECPublicKey.CreateFromValue(generator, keyType);

        Assert.Equal(keyType, key.KeyType);
        Assert.Equal(generator, key.PublicPoint.ToArray());
    }

    [Theory]
    [MemberData(nameof(Curves))]
    public void CreateFromValue_ZeroPoint_ThrowsCryptographicException(KeyType keyType)
    {
        int coordinateLength = (Generator(keyType).Length / 2 - 1) / 2;
        byte[] zeroPoint = [0x04, .. new byte[2 * coordinateLength]];

        Assert.Throws<CryptographicException>(() => ECPublicKey.CreateFromValue(zeroPoint, keyType));
    }

    [Theory]
    [MemberData(nameof(Curves))]
    public void CreateFromValue_GeneratorWithYPlusOne_ThrowsCryptographicException(KeyType keyType)
    {
        var (x, y) = Coordinates(keyType);

        byte[] point = Encode(keyType, x, y + 1);

        Assert.Throws<CryptographicException>(() => ECPublicKey.CreateFromValue(point, keyType));
    }

    [Theory]
    [MemberData(nameof(Curves))]
    public void CreateFromParameters_ZeroPoint_ThrowsCryptographicException(KeyType keyType)
    {
        var generator = ECPublicKey.CreateFromValue(Convert.FromHexString(Generator(keyType)), keyType).Parameters;
        var parameters = new ECParameters
        {
            Curve = generator.Curve,
            Q = new ECPoint { X = new byte[generator.Q.X!.Length], Y = new byte[generator.Q.Y!.Length] },
        };

        Assert.Throws<CryptographicException>(() => ECPublicKey.CreateFromParameters(parameters));
    }

    // Adding p leaves the coordinate unchanged modulo p, so only the range check rejects these points. The rows
    // are the curves where the sum still fits in the coordinate width.
    [Theory]
    [InlineData(KeyType.P521, true)]
    [InlineData(KeyType.P521, false)]
    [InlineData(KeyType.BrainpoolP256r1, false)]
    public void CreateFromValue_CoordinateNotLessThanPrime_ThrowsCryptographicException(KeyType keyType, bool isX)
    {
        var (x, y) = Coordinates(keyType);
        var p = Prime(keyType);

        byte[] point = isX ? Encode(keyType, x + p, y) : Encode(keyType, x, y + p);

        Assert.Throws<CryptographicException>(() => ECPublicKey.CreateFromValue(point, keyType));
    }

    // A missing entry throws NotSupportedException; an entry rejects (0, 0), which no modeled curve contains.
    [Fact]
    public void EcCurvePoint_HasAnEntryForEveryShortWeierstrassCurve()
    {
        var curves = CryptographicDefinitions.Curves.All.Where(curve => curve.Form == CurveForm.ShortWeierstrass);

        Assert.All(curves, curve =>
        {
            Assert.NotNull(curve.NamedCurveOid);
            Assert.Throws<CryptographicException>(() => EcCurvePoint.ThrowIfNotOnCurve(curve.NamedCurveOid, [0], [0]));
        });
    }

    private static (BigInteger X, BigInteger Y) Coordinates(KeyType keyType)
    {
        var generator = Convert.FromHexString(Generator(keyType));
        int coordinateLength = (generator.Length - 1) / 2;
        return (ToInteger(generator.AsSpan(1, coordinateLength)), ToInteger(generator.AsSpan(1 + coordinateLength)));
    }

    private static byte[] Encode(KeyType keyType, BigInteger x, BigInteger y)
    {
        int coordinateLength = (Generator(keyType).Length / 2 - 1) / 2;
        var point = new byte[1 + 2 * coordinateLength];
        point[0] = 0x04;
        Assert.True(x.TryWriteBytes(point.AsSpan(1, coordinateLength)[^x.GetByteCount(isUnsigned: true)..], out _,
            isUnsigned: true, isBigEndian: true));
        Assert.True(y.TryWriteBytes(point.AsSpan(1 + coordinateLength)[^y.GetByteCount(isUnsigned: true)..], out _,
            isUnsigned: true, isBigEndian: true));
        return point;
    }

    private static BigInteger ToInteger(ReadOnlySpan<byte> value) => new(value, isUnsigned: true, isBigEndian: true);

    private static BigInteger Prime(KeyType keyType) => ToInteger(Convert.FromHexString(keyType switch
    {
        KeyType.P521 =>
            "01FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF" +
            "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF",
        KeyType.BrainpoolP256r1 => "A9FB57DBA1EEA9BC3E660A909D838D726E3BF623D52620282013481D1F6E5377",
        _ => throw new ArgumentOutOfRangeException(nameof(keyType)),
    }));

    private static string Generator(KeyType keyType) => keyType switch
    {
        KeyType.P256 =>
            "04" +
            "6B17D1F2E12C4247F8BCE6E563A440F277037D812DEB33A0F4A13945D898C296" +
            "4FE342E2FE1A7F9B8EE7EB4A7C0F9E162BCE33576B315ECECBB6406837BF51F5",
        KeyType.P384 =>
            "04" +
            "AA87CA22BE8B05378EB1C71EF320AD746E1D3B628BA79B9859F741E082542A385502F25DBF55296C3A545E3872760AB7" +
            "3617DE4A96262C6F5D9E98BF9292DC29F8F41DBD289A147CE9DA3113B5F0B8C00A60B1CE1D7E819D7A431D7C90EA0E5F",
        KeyType.P521 =>
            "04" +
            "00C6858E06B70404E9CD9E3ECB662395B4429C648139053FB521F828AF606B4D3D" +
            "BAA14B5E77EFE75928FE1DC127A2FFA8DE3348B3C1856A429BF97E7E31C2E5BD66" +
            "011839296A789A3BC0045C8A5FB42C7D1BD998F54449579B446817AFBD17273E66" +
            "2C97EE72995EF42640C550B9013FAD0761353C7086A272C24088BE94769FD16650",
        KeyType.Secp256k1 =>
            "04" +
            "79BE667EF9DCBBAC55A06295CE870B07029BFCDB2DCE28D959F2815B16F81798" +
            "483ADA7726A3C4655DA4FBFC0E1108A8FD17B448A68554199C47D08FFB10D4B8",
        KeyType.BrainpoolP256r1 =>
            "04" +
            "8BD2AEB9CB7E57CB2C4B482FFC81B7AFB9DE27E1E3BD23C23A4453BD9ACE3262" +
            "547EF835C3DAC4FD97F8461A14611DC9C27745132DED8E545C1D54C72F046997",
        KeyType.BrainpoolP384r1 =>
            "04" +
            "1D1C64F068CF45FFA2A63A81B7C13F6B8847A3E77EF14FE3DB7FCAFE0CBD10E8E826E03436D646AAEF87B2E247D4AF1E" +
            "8ABE1D7520F9C2A45CB1EB8E95CFD55262B70B29FEEC5864E19C054FF99129280E4646217791811142820341263C5315",
        KeyType.BrainpoolP512r1 =>
            "04" +
            "81AEE4BDD82ED9645A21322E9C4C6A9385ED9F70B5D916C1B43B62EEF4D0098EFF3B1F78E2D0D48D50D1687B93B97D5F" +
            "7C6D5047406A5E688B352209BCB9F822" +
            "7DDE385D566332ECC0EABFA9CF7822FDF209F70024A57B1AA000C55B881F8111B2DCDE494A5F485E5BCA4BD88A2763AE" +
            "D1CA2B2FA8F0540678CD1E0F3AD80892",
        _ => throw new ArgumentOutOfRangeException(nameof(keyType)),
    };
}