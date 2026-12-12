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
using System.Text;
using Yubico.YubiKit.Core;

namespace Yubico.YubiKit.OpenPgp.UnitTests;

public class KdfTests
{
    [Fact]
    public void KdfNone_Process_ReturnsUtf8Bytes()
    {
        var kdf = new KdfNone();

        var result = kdf.Process(Pw.User, "123456"u8);

        Assert.Equal("123456"u8.ToArray(), result);
    }

    [Fact]
    public void KdfNone_Algorithm_IsZero()
    {
        var kdf = new KdfNone();
        Assert.Equal(0, kdf.Algorithm);
    }

    [Fact]
    public void KdfNone_ToBytes_RoundTrips()
    {
        var kdf = new KdfNone();
        var bytes = kdf.ToBytes();
        var parsed = Kdf.Parse(bytes);

        Assert.IsType<KdfNone>(parsed);
    }

    [Fact]
    public void KdfIterSaltedS2k_Process_VerifyByteCountIteration()
    {
        // Test that iteration_count means total bytes fed to hash, not rounds.
        // Use a known salt and PIN, then verify the output matches manual computation.
        byte[] salt = [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08];
        var pinBytes = Encoding.UTF8.GetBytes("123456");
        var iterationCount = 100; // Small count for testing

        var kdf = new KdfIterSaltedS2k
        {
            HashAlgorithm = KdfHashAlgorithm.Sha256,
            IterationCount = iterationCount,
            SaltUser = salt,
        };

        var result = kdf.Process(Pw.User, pinBytes);

        // Manually compute expected value:
        // data = salt + "123456" (UTF-8) = 14 bytes
        // data_count = 100 / 14 = 7, trailing = 100 % 14 = 2
        // Feed data 7 times (98 bytes) + data[..2] (2 bytes) = 100 bytes total
        var data = new byte[salt.Length + pinBytes.Length]; // 14 bytes
        salt.CopyTo(data, 0);
        pinBytes.CopyTo(data, salt.Length);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (var i = 0; i < 7; i++) // data_count = 7
        {
            hash.AppendData(data);
        }

        hash.AppendData(data.AsSpan(0, 2)); // trailing = 2
        var expected = hash.GetHashAndReset();

        Assert.Equal(expected, result);
        Assert.Equal(32, result.Length); // SHA256 produces 32 bytes
    }

    [Fact]
    public void KdfIterSaltedS2k_Process_Sha512_ProducesCorrectLength()
    {
        byte[] salt = [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08];

        var kdf = new KdfIterSaltedS2k
        {
            HashAlgorithm = KdfHashAlgorithm.Sha512,
            IterationCount = 0x780000,
            SaltUser = salt,
        };

        var result = kdf.Process(Pw.User, "123456"u8);

        Assert.Equal(64, result.Length); // SHA512 produces 64 bytes
    }

    [Fact]
    public void KdfIterSaltedS2k_Process_UsesCorrectSaltPerPw()
    {
        byte[] saltUser = [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08];
        byte[] saltAdmin = [0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18];

        var kdf = new KdfIterSaltedS2k
        {
            HashAlgorithm = KdfHashAlgorithm.Sha256,
            IterationCount = 100,
            SaltUser = saltUser,
            SaltAdmin = saltAdmin,
        };

        var userResult = kdf.Process(Pw.User, "123456"u8);
        var adminResult = kdf.Process(Pw.Admin, "123456"u8);

        // Different salts must produce different outputs
        Assert.NotEqual(userResult, adminResult);
    }

    [Fact]
    public void KdfIterSaltedS2k_GetSalt_FallsBackToUserSalt()
    {
        byte[] saltUser = [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08];

        var kdf = new KdfIterSaltedS2k
        {
            HashAlgorithm = KdfHashAlgorithm.Sha256,
            IterationCount = 100,
            SaltUser = saltUser,
            SaltReset = null,
            SaltAdmin = null,
        };

        // When SaltReset and SaltAdmin are null, falls back to SaltUser
        Assert.Equal(saltUser, kdf.GetSalt(Pw.Reset).ToArray());
        Assert.Equal(saltUser, kdf.GetSalt(Pw.Admin).ToArray());
    }

    [Fact]
    public void KdfIterSaltedS2k_ToBytes_RoundTrips()
    {
        byte[] saltUser = [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08];
        byte[] saltReset = [0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18];
        byte[] saltAdmin = [0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28];

        var kdf = new KdfIterSaltedS2k
        {
            HashAlgorithm = KdfHashAlgorithm.Sha256,
            IterationCount = 0x780000,
            SaltUser = saltUser,
            SaltReset = saltReset,
            SaltAdmin = saltAdmin,
        };

        var bytes = kdf.ToBytes();
        var parsed = Kdf.Parse(bytes);

        var s2k = Assert.IsType<KdfIterSaltedS2k>(parsed);
        Assert.Equal(KdfHashAlgorithm.Sha256, s2k.HashAlgorithm);
        Assert.Equal(0x780000, s2k.IterationCount);
        Assert.Equal(saltUser, s2k.SaltUser.ToArray());
        Assert.Equal(saltReset, s2k.SaltReset?.ToArray());
        Assert.Equal(saltAdmin, s2k.SaltAdmin?.ToArray());
    }

    [Fact]
    public void KdfIterSaltedS2k_ToBytes_WithInitialHashes_RoundTrips()
    {
        byte[] saltUser = [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08];
        byte[] hashUser = new byte[32];
        byte[] hashAdmin = new byte[32];
        RandomNumberGenerator.Fill(hashUser);
        RandomNumberGenerator.Fill(hashAdmin);

        var kdf = new KdfIterSaltedS2k
        {
            HashAlgorithm = KdfHashAlgorithm.Sha256,
            IterationCount = 0x780000,
            SaltUser = saltUser,
            InitialHashUser = hashUser,
            InitialHashAdmin = hashAdmin,
        };

        var bytes = kdf.ToBytes();
        var parsed = Kdf.Parse(bytes);

        var s2k = Assert.IsType<KdfIterSaltedS2k>(parsed);
        Assert.Equal(hashUser, s2k.InitialHashUser?.ToArray());
        Assert.Equal(hashAdmin, s2k.InitialHashAdmin?.ToArray());
    }

    [Fact]
    public void Kdf_Parse_UnknownAlgorithm_DoesNotFallBackToSendingRawPin()
    {
        // Unknown algorithm ID
        Assert.Throws<NotSupportedException>(() => Kdf.Parse([0x81, 0x01, 0xFF]));
    }

    private const string UserSaltField = "84080102030405060708";
    private const string ResetSaltField = "85081112131415161718";
    private const string AdminSaltField = "86082122232425262728";
    private const string UserHashField = "8720A0A1A2A3A4A5A6A7A8A9AAABACADAEAFB0B1B2B3B4B5B6B7B8B9BABBBCBDBEBF";
    private const string AdminHashField = "8820C0C1C2C3C4C5C6C7C8C9CACBCCCDCECFD0D1D2D3D4D5D6D7D8D9DADBDCDDDEDF";

    [Fact]
    public void KdfNone_ToBytes_WritesAlgorithmZero()
    {
        using var kdf = new KdfNone();

        Assert.Equal("810100", Convert.ToHexString(kdf.ToBytes()));
    }

    [Fact]
    public void KdfIterSaltedS2k_ToBytes_AllFields_WritesExactBytes()
    {
        using var kdf = new KdfIterSaltedS2k
        {
            HashAlgorithm = KdfHashAlgorithm.Sha256,
            IterationCount = 0x780000,
            SaltUser = Convert.FromHexString("0102030405060708"),
            SaltReset = Convert.FromHexString("1112131415161718"),
            SaltAdmin = Convert.FromHexString("2122232425262728"),
            InitialHashUser = Convert.FromHexString(UserHashField[4..]),
            InitialHashAdmin = Convert.FromHexString(AdminHashField[4..]),
        };

        Assert.Equal(
            "810103" + "820108" + "830400780000" + UserSaltField + ResetSaltField + AdminSaltField + UserHashField +
            AdminHashField,
            Convert.ToHexString(kdf.ToBytes()));
    }

    [Fact]
    public void KdfIterSaltedS2k_ToBytes_UserSaltOnly_OmitsOptionalFields()
    {
        using var kdf = new KdfIterSaltedS2k
        {
            HashAlgorithm = KdfHashAlgorithm.Sha512,
            IterationCount = 0xFFFFFFFF,
            SaltUser = Convert.FromHexString("0102030405060708"),
        };

        Assert.Equal("810103" + "82010A" + "8304FFFFFFFF" + UserSaltField, Convert.ToHexString(kdf.ToBytes()));
    }

    [Fact]
    public void KdfIterSaltedS2k_ToBytes_Sha512Hashes_WritesSixtyFourByteValues()
    {
        byte[] hash = Enumerable.Range(0x40, 64).Select(static value => (byte)value).ToArray();
        using var kdf = new KdfIterSaltedS2k
        {
            HashAlgorithm = KdfHashAlgorithm.Sha512,
            IterationCount = 0x780000,
            SaltUser = Convert.FromHexString("0102030405060708"),
            InitialHashUser = hash,
        };

        Assert.Equal(
            "810103" + "82010A" + "830400780000" + UserSaltField + "8740" + Convert.ToHexString(hash),
            Convert.ToHexString(kdf.ToBytes()));
    }

    [Fact]
    public void Kdf_Parse_AllFields_ReadsEveryField()
    {
        byte[] encoded = Convert.FromHexString(
            "810103" + "820108" + "830400780000" + UserSaltField + ResetSaltField + AdminSaltField + UserHashField +
            AdminHashField);

        using var parsed = Kdf.Parse(encoded);

        var s2k = Assert.IsType<KdfIterSaltedS2k>(parsed);
        Assert.Equal(KdfHashAlgorithm.Sha256, s2k.HashAlgorithm);
        Assert.Equal(0x780000, s2k.IterationCount);
        Assert.Equal("0102030405060708", Convert.ToHexString(s2k.SaltUser.Span));
        Assert.Equal("1112131415161718", Convert.ToHexString(s2k.SaltReset!.Value.Span));
        Assert.Equal("2122232425262728", Convert.ToHexString(s2k.SaltAdmin!.Value.Span));
        Assert.Equal(UserHashField[4..], Convert.ToHexString(s2k.InitialHashUser!.Value.Span));
        Assert.Equal(AdminHashField[4..], Convert.ToHexString(s2k.InitialHashAdmin!.Value.Span));
    }

    [Fact]
    public void Kdf_Parse_FieldsInAnyOrder_AreAccepted()
    {
        byte[] encoded = Convert.FromHexString(UserSaltField + "830400000100" + "820108" + "810103");

        using var parsed = Kdf.Parse(encoded);

        var s2k = Assert.IsType<KdfIterSaltedS2k>(parsed);
        Assert.Equal(0x100, s2k.IterationCount);
        Assert.Null(s2k.SaltReset);
    }

    [Fact]
    public void Kdf_Parse_ModelCopiesValues_InputCanBeCleared()
    {
        byte[] encoded = Convert.FromHexString("810103" + "820108" + "830400000100" + UserSaltField);

        using var parsed = Kdf.Parse(encoded);
        encoded.AsSpan().Clear();

        Assert.Equal("0102030405060708", Convert.ToHexString(Assert.IsType<KdfIterSaltedS2k>(parsed).SaltUser.Span));
    }

    [Theory]
    [InlineData("810100810100")]
    [InlineData("810103820108830400000100" + UserSaltField + "820108")]
    [InlineData("8101008900" + "8900")]
    public void Kdf_Parse_RepeatedField_ThrowsFormatException(string hex)
    {
        Assert.Throws<FormatException>(() => Kdf.Parse(Convert.FromHexString(hex)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("8100")]
    [InlineData("820108")]
    public void Kdf_Parse_MissingAlgorithm_ThrowsFormatException(string hex)
    {
        Assert.Throws<FormatException>(() => Kdf.Parse(Convert.FromHexString(hex)));
    }

    [Theory]
    [InlineData("8102")]
    [InlineData("81010382")]
    [InlineData("810103820108830400000100840901020304050607")]
    [InlineData("8180")]
    public void Kdf_Parse_MalformedTlv_ThrowsFormatException(string hex)
    {
        var exception = Assert.Throws<FormatException>(() => Kdf.Parse(Convert.FromHexString(hex)));

        Assert.IsType<BadResponseException>(exception.InnerException);
    }

    [Fact]
    public void KdfIterSaltedS2k_Process_ExactMultipleOfDataLength()
    {
        // When iterationCount is exact multiple of data length, trailing = 0
        byte[] salt = [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08];
        var pinBytes = Encoding.UTF8.GetBytes("123456"); // data = salt(8) + pin(6) = 14 bytes
        var iterationCount = 14 * 5; // Exact multiple: 70

        var kdf = new KdfIterSaltedS2k
        {
            HashAlgorithm = KdfHashAlgorithm.Sha256,
            IterationCount = iterationCount,
            SaltUser = salt,
        };

        var result = kdf.Process(Pw.User, pinBytes);

        // Verify manually
        var data = new byte[14];
        salt.CopyTo(data, 0);
        pinBytes.CopyTo(data, 8);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (var i = 0; i < 5; i++)
        {
            hash.AppendData(data);
        }

        Assert.Equal(hash.GetHashAndReset(), result);
    }
}