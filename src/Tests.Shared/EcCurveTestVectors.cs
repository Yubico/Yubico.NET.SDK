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

using Yubico.YubiKit.Core.Cryptography;

namespace Yubico.YubiKit.Tests.Shared;

/// <summary>
/// Published generator points and field primes for the short-Weierstrass curves. Generator points are uncompressed
/// (04 || X || Y). Each access returns a new array, so callers may change it.
/// </summary>
public static class EcCurveTestVectors
{
    // SEC 2 v2.0 §2.4.2 (secp256r1): P-256 generator G.
    public static byte[] P256Generator => Convert.FromHexString(
        "04" +
        "6B17D1F2E12C4247F8BCE6E563A440F277037D812DEB33A0F4A13945D898C296" +
        "4FE342E2FE1A7F9B8EE7EB4A7C0F9E162BCE33576B315ECECBB6406837BF51F5");

    // SEC 2 v2.0 §2.5.1 (secp384r1): P-384 generator G.
    public static byte[] P384Generator => Convert.FromHexString(
        "04" +
        "AA87CA22BE8B05378EB1C71EF320AD746E1D3B628BA79B9859F741E082542A385502F25DBF55296C3A545E3872760AB7" +
        "3617DE4A96262C6F5D9E98BF9292DC29F8F41DBD289A147CE9DA3113B5F0B8C00A60B1CE1D7E819D7A431D7C90EA0E5F");

    // SEC 2 v2.0 §2.6.1 (secp521r1): P-521 generator G.
    public static byte[] P521Generator => Convert.FromHexString(
        "04" +
        "00C6858E06B70404E9CD9E3ECB662395B4429C648139053FB521F828AF606B4D3D" +
        "BAA14B5E77EFE75928FE1DC127A2FFA8DE3348B3C1856A429BF97E7E31C2E5BD66" +
        "011839296A789A3BC0045C8A5FB42C7D1BD998F54449579B446817AFBD17273E66" +
        "2C97EE72995EF42640C550B9013FAD0761353C7086A272C24088BE94769FD16650");

    // SEC 2 v2.0 §2.6.1 (secp521r1): P-521 field prime p = 2^521 - 1.
    public static byte[] P521Prime => Convert.FromHexString(
        "01FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF" +
        "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF");

    // SEC 2 v2.0 §2.4.1: secp256k1 generator G.
    public static byte[] Secp256k1Generator => Convert.FromHexString(
        "04" +
        "79BE667EF9DCBBAC55A06295CE870B07029BFCDB2DCE28D959F2815B16F81798" +
        "483ADA7726A3C4655DA4FBFC0E1108A8FD17B448A68554199C47D08FFB10D4B8");

    // RFC 5639 §3.4: brainpoolP256r1 generator G.
    public static byte[] BrainpoolP256r1Generator => Convert.FromHexString(
        "04" +
        "8BD2AEB9CB7E57CB2C4B482FFC81B7AFB9DE27E1E3BD23C23A4453BD9ACE3262" +
        "547EF835C3DAC4FD97F8461A14611DC9C27745132DED8E545C1D54C72F046997");

    // RFC 5639 §3.4: brainpoolP256r1 field prime p.
    public static byte[] BrainpoolP256r1Prime =>
        Convert.FromHexString("A9FB57DBA1EEA9BC3E660A909D838D726E3BF623D52620282013481D1F6E5377");

    // RFC 5639 §3.6: brainpoolP384r1 generator G.
    public static byte[] BrainpoolP384r1Generator => Convert.FromHexString(
        "04" +
        "1D1C64F068CF45FFA2A63A81B7C13F6B8847A3E77EF14FE3DB7FCAFE0CBD10E8E826E03436D646AAEF87B2E247D4AF1E" +
        "8ABE1D7520F9C2A45CB1EB8E95CFD55262B70B29FEEC5864E19C054FF99129280E4646217791811142820341263C5315");

    // RFC 5639 §3.7: brainpoolP512r1 generator G.
    public static byte[] BrainpoolP512r1Generator => Convert.FromHexString(
        "04" +
        "81AEE4BDD82ED9645A21322E9C4C6A9385ED9F70B5D916C1B43B62EEF4D0098EFF3B1F78E2D0D48D50D1687B93B97D5F" +
        "7C6D5047406A5E688B352209BCB9F822" +
        "7DDE385D566332ECC0EABFA9CF7822FDF209F70024A57B1AA000C55B881F8111B2DCDE494A5F485E5BCA4BD88A2763AE" +
        "D1CA2B2FA8F0540678CD1E0F3AD80892");

    // The generator for a KeyType, for tests that run once per curve.
    public static byte[] Generator(KeyType keyType) => keyType switch
    {
        KeyType.P256 => P256Generator,
        KeyType.P384 => P384Generator,
        KeyType.P521 => P521Generator,
        KeyType.Secp256k1 => Secp256k1Generator,
        KeyType.BrainpoolP256r1 => BrainpoolP256r1Generator,
        KeyType.BrainpoolP384r1 => BrainpoolP384r1Generator,
        KeyType.BrainpoolP512r1 => BrainpoolP512r1Generator,
        _ => throw new ArgumentOutOfRangeException(nameof(keyType)),
    };
}