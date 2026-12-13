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

using System.Formats.Asn1;
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Tests.Shared;

namespace Yubico.YubiKit.Core.UnitTests.Cryptography;

/// <summary>
/// Tests that each concrete key type's <c>CreateFromPkcs8</c> and <c>CreateFromSubjectPublicKeyInfo</c> factory
/// throws <see cref="CryptographicException"/> for a key of another algorithm, as the .NET import methods do.
/// </summary>
public class ConcreteKeyFactoryAlgorithmMismatchTests
{
    public static TheoryData<string, string> PrivateKeyMismatches => new()
    {
        { nameof(ECPrivateKey), "Rsa" },
        { nameof(ECPrivateKey), "Ed25519" },
        { nameof(RSAPrivateKey), "Ec" },
        { nameof(RSAPrivateKey), "Ed25519" },
        { nameof(Curve25519PrivateKey), "Ec" },
        { nameof(Curve25519PrivateKey), "Rsa" },
    };

    public static TheoryData<string, string> PublicKeyMismatches => new()
    {
        { nameof(ECPublicKey), "Rsa" },
        { nameof(ECPublicKey), "Ed25519" },
        { nameof(RSAPublicKey), "Ec" },
        { nameof(RSAPublicKey), "Ed25519" },
        { nameof(RSAPublicKey), "Dsa" },
        { nameof(Curve25519PublicKey), "Ec" },
        { nameof(Curve25519PublicKey), "Rsa" },
        { nameof(Curve25519PublicKey), "Dsa" },
    };

    [Theory]
    [MemberData(nameof(PrivateKeyMismatches))]
    public void CreateFromPkcs8_KeyOfAnotherAlgorithm_ThrowsCryptographicException(string factory, string algorithm)
    {
        byte[] pkcs8 = Pkcs8(algorithm);
        try
        {
            Action create = factory switch
            {
                nameof(ECPrivateKey) => () => ECPrivateKey.CreateFromPkcs8(pkcs8).Dispose(),
                nameof(RSAPrivateKey) => () => RSAPrivateKey.CreateFromPkcs8(pkcs8).Dispose(),
                _ => () => Curve25519PrivateKey.CreateFromPkcs8(pkcs8).Dispose(),
            };

            Assert.Throws<CryptographicException>(create);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pkcs8);
        }
    }

    [Theory]
    [MemberData(nameof(PublicKeyMismatches))]
    public void CreateFromSubjectPublicKeyInfo_KeyOfAnotherAlgorithm_ThrowsCryptographicException(
        string factory,
        string algorithm)
    {
        byte[] spki = Spki(algorithm);

        Func<object> create = factory switch
        {
            nameof(ECPublicKey) => () => ECPublicKey.CreateFromSubjectPublicKeyInfo(spki),
            nameof(RSAPublicKey) => () => RSAPublicKey.CreateFromSubjectPublicKeyInfo(spki),
            _ => () => Curve25519PublicKey.CreateFromSubjectPublicKeyInfo(spki),
        };

        Assert.Throws<CryptographicException>(create);
    }

    private static byte[] Pkcs8(string algorithm)
    {
        switch (algorithm)
        {
            case "Rsa":
                {
                    using var rsa = RSA.Create(2048);
                    return rsa.ExportPkcs8PrivateKey();
                }
            case "Ec":
                {
                    using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                    return ecdsa.ExportPkcs8PrivateKey();
                }
            default:
                {
                    using var key = Curve25519PrivateKey.CreateFromValue(new byte[32], KeyType.Ed25519);
                    return key.ExportPkcs8PrivateKey();
                }
        }
    }

    private static byte[] Spki(string algorithm)
    {
        switch (algorithm)
        {
            case "Rsa":
                {
                    using var rsa = RSA.Create(2048);
                    return rsa.ExportSubjectPublicKeyInfo();
                }
            case "Ec":
                {
                    using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                    return ecdsa.ExportSubjectPublicKeyInfo();
                }
            case "Ed25519":
                return Curve25519PublicKey.CreateFromValue(Curve25519TestVectors.Ed25519Test1PublicKey, KeyType.Ed25519)
                    .ExportSubjectPublicKeyInfo();
            default:
                {
                    // A DSA SubjectPublicKeyInfo shape: the SDK models no DSA keys.
                    var writer = new AsnWriter(AsnEncodingRules.DER);
                    writer.PushSequence();
                    writer.PushSequence();
                    writer.WriteObjectIdentifier("1.2.840.10040.4.1");
                    writer.PopSequence();
                    writer.WriteBitString([0x02, 0x01, 0x01]);
                    writer.PopSequence();
                    return writer.Encode();
                }
        }
    }
}