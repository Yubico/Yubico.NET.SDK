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

using System.Collections.Frozen;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;

namespace Yubico.YubiKit.Core.Cryptography;

/// <summary>
/// Checks that a public point lies on its short-Weierstrass curve: <c>0 ≤ x, y &lt; p</c> and
/// <c>y² ≡ x³ + ax + b (mod p)</c>.
/// </summary>
/// <remarks>
/// The check uses the published domain parameters (SEC 2 v2 for P-256, P-384, P-521 and secp256k1; RFC 5639 for
/// Brainpool) instead of the platform provider, which lacks secp256k1 and Brainpool on macOS. Only public values
/// pass through <see cref="BigInteger"/> here.
/// </remarks>
internal static class EcCurvePoint
{
    private static readonly FrozenDictionary<string, (BigInteger P, BigInteger A, BigInteger B)> Curves =
        new Dictionary<string, (BigInteger, BigInteger, BigInteger)>
        {
            [Oids.P256] = Nist(
                Parse("FFFFFFFF00000001000000000000000000000000FFFFFFFFFFFFFFFFFFFFFFFF"),
                "5AC635D8AA3A93E7B3EBBD55769886BC651D06B0CC53B0F63BCE3C3E27D2604B"),
            [Oids.P384] = Nist(
                Parse("FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFEFFFFFFFF0000000000000000FFFFFFFF"),
                "B3312FA7E23EE7E4988E056BE3F82D19181D9C6EFE8141120314088F5013875AC656398D8A2ED19D2A85C8EDD3EC2AEF"),
            [Oids.P521] = Nist(
                (BigInteger.One << 521) - 1,
                "0051953EB9618E1C9A1F929A21A0B68540EEA2DA725B99B315F3B8B489918EF109E156193951EC7E937B1652C0BD3BB1BF073573DF883D2C34F1EF451FD46B503F00"),
            [Oids.Secp256k1] = (
                Parse("FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFEFFFFFC2F"), BigInteger.Zero, new BigInteger(7)),
            [Oids.BrainpoolP256r1] = (
                Parse("A9FB57DBA1EEA9BC3E660A909D838D726E3BF623D52620282013481D1F6E5377"),
                Parse("7D5A0975FC2C3057EEF67530417AFFE7FB8055C126DC5C6CE94A4B44F330B5D9"),
                Parse("26DC5C6CE94A4B44F330B5D9BBD77CBF958416295CF7E1CE6BCCDC18FF8C07B6")),
            [Oids.BrainpoolP384r1] = (
                Parse("8CB91E82A3386D280F5D6F7E50E641DF152F7109ED5456B412B1DA197FB71123ACD3A729901D1A71874700133107EC53"),
                Parse("7BC382C63D8C150C3C72080ACE05AFA0C2BEA28E4FB22787139165EFBA91F90F8AA5814A503AD4EB04A8C7DD22CE2826"),
                Parse("04A8C7DD22CE28268B39B55416F0447C2FB77DE107DCD2A62E880EA53EEB62D57CB4390295DBC9943AB78696FA504C11")),
            [Oids.BrainpoolP512r1] = (
                Parse("AADD9DB8DBE9C48B3FD4E6AE33C9FC07CB308DB3B3C9D20ED6639CCA703308717D4D9B009BC66842AECDA12AE6A380E62881FF2F2D82C68528AA6056583A48F3"),
                Parse("7830A3318B603B89E2327145AC234CC594CBDD8D3DF91610A83441CAEA9863BC2DED5D5AA8253AA10A2EF1C98B9AC8B57F1117A72BF2C7B9E7C1AC4D77FC94CA"),
                Parse("3DF91610A83441CAEA9863BC2DED5D5AA8253AA10A2EF1C98B9AC8B57F1117A72BF2C7B9E7C1AC4D77FC94CADC083E67984050B75EBAE5DD2809BD638016F723")),
        }.ToFrozenDictionary();

    /// <exception cref="CryptographicException">The point is not on the curve, or a coordinate is not less than p.</exception>
    /// <exception cref="NotSupportedException">The curve is not a modeled short-Weierstrass curve.</exception>
    public static void ThrowIfNotOnCurve(string curveOid, ReadOnlySpan<byte> x, ReadOnlySpan<byte> y)
    {
        if (!Curves.TryGetValue(curveOid, out var curve))
            throw new NotSupportedException($"Unsupported ordinary EC named-curve OID '{curveOid}'.");

        var (p, a, b) = curve;
        var xValue = new BigInteger(x, isUnsigned: true, isBigEndian: true);
        var yValue = new BigInteger(y, isUnsigned: true, isBigEndian: true);
        if (xValue >= p || yValue >= p
            || BigInteger.ModPow(yValue, 2, p) != (BigInteger.ModPow(xValue, 3, p) + a * xValue + b) % p)
        {
            throw new CryptographicException("The EC public point is not on the key's curve.");
        }
    }

    // NIST prime curves use a = p - 3.
    private static (BigInteger P, BigInteger A, BigInteger B) Nist(BigInteger p, string b) => (p, p - 3, Parse(b));

    private static BigInteger Parse(string hex) => BigInteger.Parse("0" + hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}