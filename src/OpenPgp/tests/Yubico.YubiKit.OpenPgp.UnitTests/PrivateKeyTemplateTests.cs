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

using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.OpenPgp.UnitTests;

public class PrivateKeyTemplateTests
{
    /// <summary>
    ///     Parses tag+length descriptor pairs from an OpenPGP 0x7F48 header block.
    ///     Each descriptor contains a tag and BER length; its value bytes live in the separate 0x5F48 block.
    /// </summary>
    private static List<(int Tag, int Length)> ParseHeaderDescriptors(ReadOnlySpan<byte> headers)
    {
        var result = new List<(int, int)>();
        var offset = 0;
        while (offset < headers.Length)
        {
            // Single-byte tag (0x91-0x99 range used by OpenPGP)
            var tag = headers[offset++];

            // BER-TLV length encoding
            int length;
            if (headers[offset] < 0x80)
            {
                length = headers[offset++];
            }
            else if (headers[offset] == 0x81)
            {
                offset++;
                length = headers[offset++];
            }
            else if (headers[offset] == 0x82)
            {
                offset++;
                length = (headers[offset] << 8) | headers[offset + 1];
                offset += 2;
            }
            else
            {
                throw new InvalidOperationException($"Unsupported length encoding: 0x{headers[offset]:X2}");
            }

            result.Add((tag, length));
        }

        return result;
    }

    [Fact]
    public void RsaKeyTemplate_Encode_ContainsExpectedStructure()
    {
        byte[] e = [0x01, 0x00, 0x01]; // 65537
        byte[] p = [0xAA, 0xBB];
        byte[] q = [0xCC, 0xDD];

        var template = new RsaKeyTemplate(e, p, q);
        var result = Encode(template, KeyRef.Sig);

        // Outer tag must be 0x4D
        using var outer = Tlv.Create(result);
        Assert.Equal(0x4D, outer.Tag);

        // Inner structure: CRT + TLV(0x7F48, headers) + TLV(0x5F48, values)
        var innerData = outer.Value.Span;
        var dict = TlvHelper.DecodeDictionary(innerData);

        // Must contain header TLV (0x7F48) and value TLV (0x5F48)
        Assert.True(dict.ContainsKey(0x7F48));
        Assert.True(dict.ContainsKey(0x5F48));

        // Values should be concatenated: e + p + q
        var values = dict[0x5F48].ToArray();
        Assert.Equal(e.Length + p.Length + q.Length, values.Length);
        Assert.Equal(e, values[..e.Length]);
        Assert.Equal(p, values[e.Length..(e.Length + p.Length)]);
        Assert.Equal(q, values[(e.Length + p.Length)..]);
    }

    [Fact]
    public void RsaCrtKeyTemplate_Encode_ContainsAllComponents()
    {
        byte[] e = [0x01, 0x00, 0x01];
        byte[] p = [0xAA];
        byte[] q = [0xBB];
        byte[] iqmp = [0xCC];
        byte[] dmp1 = [0xDD];
        byte[] dmq1 = [0xEE];
        byte[] n = [0xFF];

        var template = new RsaCrtKeyTemplate(e, p, q, iqmp, dmp1, dmq1, n);
        var result = Encode(template, KeyRef.Sig);

        using var outer = Tlv.Create(result);
        Assert.Equal(0x4D, outer.Tag);

        var dict = TlvHelper.DecodeDictionary(outer.Value.Span);

        // Values = e + p + q + iqmp + dmp1 + dmq1 + n
        var values = dict[0x5F48].ToArray();
        var expectedLen = e.Length + p.Length + q.Length + iqmp.Length + dmp1.Length + dmq1.Length + n.Length;
        Assert.Equal(expectedLen, values.Length);

        // Headers should contain tags 0x91, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97
        var headers = dict[0x7F48].Span;
        var headerDescriptors = ParseHeaderDescriptors(headers);
        var tags = headerDescriptors.Select(h => h.Tag).ToArray();
        Assert.Equal([0x91, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97], tags);
    }

    [Fact]
    public void EcKeyTemplate_WithoutPublicKey_ContainsOnlyPrivateKey()
    {
        byte[] privateKey = [0x01, 0x02, 0x03, 0x04];

        var template = new EcKeyTemplate(privateKey);
        var result = Encode(template, KeyRef.Sig);

        using var outer = Tlv.Create(result);
        var dict = TlvHelper.DecodeDictionary(outer.Value.Span);

        // Headers should only have tag 0x92
        var headers = dict[0x7F48].Span;
        var headerDescriptors = ParseHeaderDescriptors(headers);
        Assert.Single(headerDescriptors);
        Assert.Equal(0x92, headerDescriptors[0].Tag);

        // Value should be just the private key
        Assert.Equal(privateKey, dict[0x5F48].ToArray());
    }

    [Fact]
    public void EcKeyTemplate_WithPublicKey_ContainsBothKeys()
    {
        byte[] privateKey = [0x01, 0x02, 0x03, 0x04];
        byte[] publicKey = [0x04, 0x05, 0x06, 0x07, 0x08];

        var template = new EcKeyTemplate(privateKey, publicKey);
        var result = Encode(template, KeyRef.Sig);

        using var outer = Tlv.Create(result);
        var dict = TlvHelper.DecodeDictionary(outer.Value.Span);

        // Headers should have tags 0x92 and 0x99
        var headers = dict[0x7F48].Span;
        var headerDescriptors = ParseHeaderDescriptors(headers);
        Assert.Equal(2, headerDescriptors.Count);
        Assert.Equal(0x92, headerDescriptors[0].Tag);
        Assert.Equal(0x99, headerDescriptors[1].Tag);

        // Values = privateKey + publicKey
        var values = dict[0x5F48].ToArray();
        Assert.Equal(privateKey.Length + publicKey.Length, values.Length);
    }

    [Fact]
    public void RsaKeyTemplate_HeaderLengths_MatchValueLengths()
    {
        byte[] e = [0x01, 0x00, 0x01]; // 3 bytes
        byte[] p = new byte[128]; // 128 bytes
        byte[] q = new byte[128]; // 128 bytes

        var template = new RsaKeyTemplate(e, p, q);
        var result = Encode(template, KeyRef.Dec);

        using var outer = Tlv.Create(result);
        var dict = TlvHelper.DecodeDictionary(outer.Value.Span);

        // Parse headers to verify lengths match
        var headers = dict[0x7F48].Span;
        var headerDescriptors = ParseHeaderDescriptors(headers);

        Assert.Equal(3, headerDescriptors.Count);
        Assert.Equal(e.Length, headerDescriptors[0].Length);
        Assert.Equal(p.Length, headerDescriptors[1].Length);
        Assert.Equal(q.Length, headerDescriptors[2].Length);
    }

    private static readonly byte[] E65537 = [0x01, 0x00, 0x01];

    /// <summary>Returns <paramref name="length" /> bytes counting up from <paramref name="first" />, wrapping at 0xFF.</summary>
    private static byte[] Pattern(int length, byte first) =>
        Enumerable.Range(0, length).Select(i => (byte)(first + i)).ToArray();

    private static byte[] Encode(PrivateKeyTemplate template, KeyRef keyRef)
    {
        using var writer = new TlvWriter();
        template.Encode(writer, keyRef);
        return writer.Encode();
    }

    [Fact]
    public void Rsa2048Standard_Encode_MatchesGoldenBytes()
    {
        var p = Pattern(128, 0x10);
        var q = Pattern(128, 0x90);

        var result = Encode(new RsaKeyTemplate(E65537, p, q), KeyRef.Sig);

        // 4D (277) { B6 00, 7F48 (8) { 91 03 92 81 80 93 81 80 }, 5F48 (259) { e p q } }
        byte[] expected =
        [
            .. Convert.FromHexString("4D820115" + "B600" + "7F4808" + "9103" + "928180" + "938180" + "5F48820103"),
            .. E65537, .. p, .. q,
        ];
        Assert.Equal(expected, result);
    }

    [Fact]
    public void Rsa2048Crt_Encode_MatchesGoldenBytes()
    {
        var p = Pattern(128, 0x10);
        var q = Pattern(128, 0x20);
        var iqmp = Pattern(128, 0x30);
        var dmp1 = Pattern(128, 0x40);
        var dmq1 = Pattern(128, 0x50);
        var n = Pattern(256, 0x60);

        var result = Encode(new RsaCrtKeyTemplate(E65537, p, q, iqmp, dmp1, dmq1, n), KeyRef.Dec);

        // 4D (930) { B8 00, 7F48 (21) { 91..96 headers, 97 82 01 00 }, 5F48 (899) { e p q iqmp dmp1 dmq1 n } }
        byte[] expected =
        [
            .. Convert.FromHexString(
                "4D8203A2" + "B800" + "7F4815" + "9103" + "928180" + "938180" + "948180" + "958180" + "968180"
                + "97820100" + "5F48820383"),
            .. E65537, .. p, .. q, .. iqmp, .. dmp1, .. dmq1, .. n,
        ];
        Assert.Equal(expected, result);
    }

    [Fact]
    public void Rsa4096Standard_Encode_MatchesGoldenBytes()
    {
        var p = Pattern(256, 0x01);
        var q = Pattern(256, 0x81);

        var result = Encode(new RsaKeyTemplate(E65537, p, q), KeyRef.Aut);

        // 4D (535) { A4 00, 7F48 (10) { 91 03 92 82 01 00 93 82 01 00 }, 5F48 (515) { e p q } }
        byte[] expected =
        [
            .. Convert.FromHexString("4D820217" + "A400" + "7F480A" + "9103" + "92820100" + "93820100" + "5F48820203"),
            .. E65537, .. p, .. q,
        ];
        Assert.Equal(expected, result);
    }

    [Fact]
    public void EcP256WithPublicKey_Encode_MatchesGoldenBytes()
    {
        var scalar = Pattern(32, 0xA0);
        byte[] publicKey = [0x04, .. Pattern(64, 0xC0)];

        var result = Encode(new EcKeyTemplate(scalar, publicKey), KeyRef.Sig);

        // 4D (109) { B6 00, 7F48 (4) { 92 20 99 41 }, 5F48 (97) { d point } }
        byte[] expected =
        [
            .. Convert.FromHexString("4D6D" + "B600" + "7F4804" + "9220" + "9941" + "5F4861"),
            .. scalar, .. publicKey,
        ];
        Assert.Equal(expected, result);
    }

    [Fact]
    public void EcP384WithPublicKey_Encode_MatchesGoldenBytes()
    {
        var scalar = Pattern(48, 0x30);
        byte[] publicKey = [0x04, .. Pattern(96, 0x70)];

        var result = Encode(new EcKeyTemplate(scalar, publicKey), KeyRef.Dec);

        // 4D (158) { B8 00, 7F48 (4) { 92 30 99 61 }, 5F48 (145) { d point } }
        byte[] expected =
        [
            .. Convert.FromHexString("4D819E" + "B800" + "7F4804" + "9230" + "9961" + "5F488191"),
            .. scalar, .. publicKey,
        ];
        Assert.Equal(expected, result);
    }

    [Fact]
    public void Ed25519Seed_Encode_MatchesGoldenBytes()
    {
        var seed = Pattern(32, 0x01);

        var result = Encode(new EcKeyTemplate(seed), KeyRef.Sig);

        // 4D (42) { B6 00, 7F48 (2) { 92 20 }, 5F48 (32) { seed } }
        byte[] expected = [.. Convert.FromHexString("4D2A" + "B600" + "7F4802" + "9220" + "5F4820"), .. seed];
        Assert.Equal(expected, result);
    }

    [Fact]
    public void X25519ScalarForAttestationSlot_Encode_MatchesGoldenBytes()
    {
        var scalar = Pattern(32, 0xE0);

        var result = Encode(new EcKeyTemplate(scalar), KeyRef.Att);

        // 4D (45) { B6 03 84 01 81, 7F48 (2) { 92 20 }, 5F48 (32) { scalar } }
        byte[] expected = [.. Convert.FromHexString("4D2D" + "B603840181" + "7F4802" + "9220" + "5F4820"), .. scalar];
        Assert.Equal(expected, result);
    }
}