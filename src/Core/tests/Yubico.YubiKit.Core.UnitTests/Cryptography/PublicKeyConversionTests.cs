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
using Yubico.YubiKit.Core.Cryptography;

namespace Yubico.YubiKit.Core.UnitTests.Cryptography;

public class PublicKeyConversionTests
{
    [Theory]
    [InlineData(KeyType.P384)]
    [InlineData(KeyType.Secp256k1)]
    [InlineData(KeyType.BrainpoolP256r1)]
    [InlineData(KeyType.BrainpoolP384r1)]
    [InlineData(KeyType.BrainpoolP512r1)]
    public void ECPublicKey_ToECDsa_ReturnsProviderWithTheSameParameters(KeyType keyType)
    {
        string curveOid = keyType.GetKeyInfo().Asn1?.NamedCurveOid
            ?? throw new InvalidOperationException("The key type has no named curve.");
        using var source = CreateHostKey(curveOid);
        var key = ECPublicKey.CreateFromParameters(source.ExportParameters(false));

        using ECDsa converted = key.ToECDsa();

        var parameters = converted.ExportParameters(false);
        Assert.Equal(keyType, key.KeyType);
        Assert.Equal(curveOid, parameters.Curve.Oid.Value);
        Assert.Equal(key.Parameters.Q.X, parameters.Q.X);
        Assert.Equal(key.Parameters.Q.Y, parameters.Q.Y);
        Assert.Throws<CryptographicException>(() => converted.ExportParameters(true));
    }

    [Fact]
    public void RSAPublicKey_ToRSA_ReturnsProviderWithTheSameParameters()
    {
        using var source = RSA.Create(2048);
        var key = RSAPublicKey.CreateFromParameters(source.ExportParameters(false));

        using RSA converted = key.ToRSA();

        var parameters = converted.ExportParameters(false);
        Assert.Equal(key.Parameters.Modulus, parameters.Modulus);
        Assert.Equal(key.Parameters.Exponent, parameters.Exponent);
        Assert.Throws<CryptographicException>(() => converted.ExportParameters(true));
    }

    private static ECDsa CreateHostKey(string curveOid)
    {
        try
        {
            return ECDsa.Create(ECCurve.CreateFromValue(curveOid));
        }
        catch (PlatformNotSupportedException)
        {
            Assert.Skip($"Host provider does not implement curve {curveOid}.");
            throw;
        }
        catch (CryptographicException)
        {
            Assert.Skip($"Host provider cannot generate curve {curveOid}.");
            throw;
        }
    }
}