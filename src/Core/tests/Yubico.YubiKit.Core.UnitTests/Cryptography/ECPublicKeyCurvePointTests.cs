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
using Yubico.YubiKit.Tests.Shared;

namespace Yubico.YubiKit.Core.UnitTests.Cryptography;

/// <summary>
/// Tests that <see cref="ECPublicKey"/> accepts only points on the key's curve, for every short-Weierstrass curve
/// the SDK models.
/// </summary>
/// <remarks>
/// The generator points and primes are the published values from SEC 2 v2 (P-256, P-384, P-521, secp256k1) and
/// RFC 5639 (Brainpool), taken from <see cref="EcCurveTestVectors"/> rather than read from the SDK or the platform
/// provider.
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
        var generator = EcCurveTestVectors.Generator(keyType);

        var key = ECPublicKey.CreateFromValue(generator, keyType);

        Assert.Equal(keyType, key.KeyType);
        Assert.Equal(generator, key.PublicPoint.ToArray());
    }

    [Theory]
    [MemberData(nameof(Curves))]
    public void CreateFromValue_ZeroPoint_ThrowsCryptographicException(KeyType keyType)
    {
        int coordinateLength = (EcCurveTestVectors.Generator(keyType).Length - 1) / 2;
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
        var generator = ECPublicKey.CreateFromValue(EcCurveTestVectors.Generator(keyType), keyType).Parameters;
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
        var generator = EcCurveTestVectors.Generator(keyType);
        int coordinateLength = (generator.Length - 1) / 2;
        return (ToInteger(generator.AsSpan(1, coordinateLength)), ToInteger(generator.AsSpan(1 + coordinateLength)));
    }

    private static byte[] Encode(KeyType keyType, BigInteger x, BigInteger y)
    {
        int coordinateLength = (EcCurveTestVectors.Generator(keyType).Length - 1) / 2;
        var point = new byte[1 + 2 * coordinateLength];
        point[0] = 0x04;
        Assert.True(x.TryWriteBytes(point.AsSpan(1, coordinateLength)[^x.GetByteCount(isUnsigned: true)..], out _,
            isUnsigned: true, isBigEndian: true));
        Assert.True(y.TryWriteBytes(point.AsSpan(1 + coordinateLength)[^y.GetByteCount(isUnsigned: true)..], out _,
            isUnsigned: true, isBigEndian: true));
        return point;
    }

    private static BigInteger ToInteger(ReadOnlySpan<byte> value) => new(value, isUnsigned: true, isBigEndian: true);

    private static BigInteger Prime(KeyType keyType) => ToInteger(keyType switch
    {
        KeyType.P521 => EcCurveTestVectors.P521Prime,
        KeyType.BrainpoolP256r1 => EcCurveTestVectors.BrainpoolP256r1Prime,
        _ => throw new ArgumentOutOfRangeException(nameof(keyType)),
    });
}