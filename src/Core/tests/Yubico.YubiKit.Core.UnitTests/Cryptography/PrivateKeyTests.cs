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

/// <summary>
/// Tests for disposing keys through <see cref="IPrivateKey"/>.
/// </summary>
public class PrivateKeyTests
{
    [Fact]
    public void Dispose_ThroughIPrivateKeyUsingStatement_ClearsPrivateValue()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pkcs8 = ecdsa.ExportPkcs8PrivateKey();
        byte[] keyOwnedD;

        try
        {
            using (IPrivateKey key = ECPrivateKey.CreateFromPkcs8(pkcs8))
            {
                keyOwnedD = Assert.IsType<byte[]>(Assert.IsType<ECPrivateKey>(key).Parameters.D);
                Assert.Contains(keyOwnedD, value => value != 0);
            }

            Assert.All(keyOwnedD, value => Assert.Equal(0, value));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pkcs8);
        }
    }
}