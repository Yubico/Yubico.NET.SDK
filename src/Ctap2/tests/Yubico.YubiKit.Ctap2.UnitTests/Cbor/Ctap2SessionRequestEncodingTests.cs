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

using System.Formats.Cbor;
using Yubico.YubiKit.Ctap2.Cbor;
using Yubico.YubiKit.Ctap2.Cose;
using Yubico.YubiKit.Ctap2.Credentials;

namespace Yubico.YubiKit.Ctap2.UnitTests.Cbor;

/// <summary>Mechanical request-encoding fixtures, not authorized CTAP ceremonies.</summary>
/// <remarks>
/// All-options fixtures deliberately combine uv with token auth, use short fake tags and synthetic
/// extension inputs. CTAP prohibits the uv key beside pinUvAuthParam. These assertions expose current
/// independent field encoding, not valid capability/permission selection or extension cryptography.
/// </remarks>
public sealed class Ctap2SessionRequestEncodingTests
{
    [Fact]
    public void BuildMakeCredentialRequest_WithRequiredFields_WritesCommandAndRequiredParameters()
    {
        var request = Ctap2SessionRequestEncoding.BuildMakeCredentialRequest(
            ClientDataHash(),
            new PublicKeyCredentialRpEntity("example.com", "Example"),
            new PublicKeyCredentialUserEntity(new byte[] { 0x01, 0x02, 0x03, 0x04 }, "alice", "Alice"),
            [new PublicKeyCredentialParameters(CoseAlgorithm.Es256)],
            options: null);

        Assert.Equal(CtapCommand.MakeCredential, request[0]);
        var reader = CborPayloadReader(request);

        Assert.Equal(4, reader.ReadStartMap());
        Assert.Equal(1, reader.ReadInt32());
        Assert.Equal(ClientDataHash().ToArray(), reader.ReadByteString());
        Assert.Equal(2, reader.ReadInt32());
        SkipMap(reader);
        Assert.Equal(3, reader.ReadInt32());
        SkipMap(reader);
        Assert.Equal(4, reader.ReadInt32());
        Assert.Equal(1, reader.ReadStartArray());
        SkipMap(reader);
        reader.ReadEndArray();
        reader.ReadEndMap();
    }

    [Fact]
    public void BuildMakeCredentialRequest_WithAllOptions_WritesOptionalParametersInOrder()
    {
        var options = new MakeCredentialOptions
        {
            ExcludeList = [new PublicKeyCredentialDescriptor(new byte[] { 0xAA, 0xBB })],
            Extensions = EncodeSingleExtension("credProtect", 2),
            ResidentKey = true,
            UserPresence = true, // false is rejected (CTAP §6.1); see Ctap2SessionTests
            UserVerification = true,
            PinUvAuthParam = new byte[] { 0x10, 0x11, 0x12, 0x13 },
            PinUvAuthProtocol = 1,
            EnterpriseAttestation = 2
        };

        var request = Ctap2SessionRequestEncoding.BuildMakeCredentialRequest(
            ClientDataHash(),
            new PublicKeyCredentialRpEntity("example.com"),
            new PublicKeyCredentialUserEntity(new byte[] { 0x01 }, "alice", "Alice"),
            [new PublicKeyCredentialParameters(CoseAlgorithm.Es256)],
            options);

        var reader = CborPayloadReader(request);
        Assert.Equal(10, reader.ReadStartMap());
        Assert.Equal(1, reader.ReadInt32());
        reader.ReadByteString();
        Assert.Equal(2, reader.ReadInt32());
        SkipMap(reader);
        Assert.Equal(3, reader.ReadInt32());
        SkipMap(reader);
        Assert.Equal(4, reader.ReadInt32());
        SkipArray(reader);
        Assert.Equal(5, reader.ReadInt32());
        SkipArray(reader);
        Assert.Equal(6, reader.ReadInt32());
        SkipMap(reader);
        Assert.Equal(7, reader.ReadInt32());
        AssertOptionMap(reader, ("rk", true), ("up", true), ("uv", true));
        Assert.Equal(8, reader.ReadInt32());
        Assert.Equal([0x10, 0x11, 0x12, 0x13], reader.ReadByteString());
        Assert.Equal(9, reader.ReadInt32());
        Assert.Equal(1, reader.ReadInt32());
        Assert.Equal(10, reader.ReadInt32());
        Assert.Equal(2, reader.ReadInt32());
        reader.ReadEndMap();
    }

    [Fact]
    public void BuildGetAssertionRequest_WithRequiredFields_WritesCommandAndRequiredParameters()
    {
        var request = Ctap2SessionRequestEncoding.BuildGetAssertionRequest(
            "example.com",
            ClientDataHash(),
            options: null);

        Assert.Equal(CtapCommand.GetAssertion, request[0]);
        var reader = CborPayloadReader(request);

        Assert.Equal(2, reader.ReadStartMap());
        Assert.Equal(1, reader.ReadInt32());
        Assert.Equal("example.com", reader.ReadTextString());
        Assert.Equal(2, reader.ReadInt32());
        Assert.Equal(ClientDataHash().ToArray(), reader.ReadByteString());
        reader.ReadEndMap();
    }

    [Fact]
    public void BuildGetAssertionRequest_WithAllOptions_WritesOptionalParametersInOrder()
    {
        var options = new GetAssertionOptions
        {
            AllowList = [new PublicKeyCredentialDescriptor(new byte[] { 0xAA, 0xBB })],
            Extensions = EncodeSingleExtension("hmac-secret", true),
            UserPresence = false,
            UserVerification = true,
            PinUvAuthParam = new byte[] { 0x20, 0x21, 0x22, 0x23 },
            PinUvAuthProtocol = 1
        };

        var request = Ctap2SessionRequestEncoding.BuildGetAssertionRequest(
            "example.com",
            ClientDataHash(),
            options);

        var reader = CborPayloadReader(request);
        Assert.Equal(7, reader.ReadStartMap());
        Assert.Equal(1, reader.ReadInt32());
        Assert.Equal("example.com", reader.ReadTextString());
        Assert.Equal(2, reader.ReadInt32());
        reader.ReadByteString();
        Assert.Equal(3, reader.ReadInt32());
        SkipArray(reader);
        Assert.Equal(4, reader.ReadInt32());
        SkipMap(reader);
        Assert.Equal(5, reader.ReadInt32());
        AssertOptionMap(reader, ("up", false), ("uv", true));
        Assert.Equal(6, reader.ReadInt32());
        Assert.Equal([0x20, 0x21, 0x22, 0x23], reader.ReadByteString());
        Assert.Equal(7, reader.ReadInt32());
        Assert.Equal(1, reader.ReadInt32());
        reader.ReadEndMap();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BuildMakeCredentialRequest_EncodesTokenAndBuiltInUvAsSeparateChoices(bool useToken)
    {
        var options = new MakeCredentialOptions().WithResidentKey(true);
        if (useToken)
            options.WithPinUvAuth(new byte[16], 1);
        else
            options.WithUserVerification(true);

        var reader = CborPayloadReader(Ctap2SessionRequestEncoding.BuildMakeCredentialRequest(
            ClientDataHash(), new PublicKeyCredentialRpEntity("example.com", "Example"),
            new PublicKeyCredentialUserEntity(new byte[] { 1 }, "user", "User"),
            [PublicKeyCredentialParameters.CreateES256()], options));

        int fields = reader.ReadStartMap() ?? throw new InvalidOperationException();
        var keys = new List<int>();
        for (int i = 0; i < fields; i++)
        {
            int key = reader.ReadInt32();
            keys.Add(key);
            if (key == 7)
            {
                if (useToken) AssertOptionMap(reader, ("rk", true));
                else AssertOptionMap(reader, ("rk", true), ("uv", true));
            }
            else
            {
                reader.SkipValue();
            }
        }
        reader.ReadEndMap();
        Assert.Contains(7, keys);
        Assert.Equal(useToken, keys.Contains(8));
        Assert.Equal(useToken, keys.Contains(9));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BuildGetAssertionRequest_EncodesTokenAndBuiltInUvAsSeparateChoices(bool useToken)
    {
        var options = new GetAssertionOptions();
        if (useToken)
            options.WithPinUvAuth(new byte[16], 2);
        else
            options.WithUserVerification(true);

        var reader = CborPayloadReader(Ctap2SessionRequestEncoding.BuildGetAssertionRequest(
            "example.com", ClientDataHash(), options));

        int fields = reader.ReadStartMap() ?? throw new InvalidOperationException();
        var keys = new List<int>();
        for (int i = 0; i < fields; i++)
        {
            int key = reader.ReadInt32();
            keys.Add(key);
            if (key == 5)
                AssertOptionMap(reader, ("uv", true));
            else
                reader.SkipValue();
        }
        reader.ReadEndMap();
        Assert.Equal(!useToken, keys.Contains(5));
        Assert.Equal(useToken, keys.Contains(6));
        Assert.Equal(useToken, keys.Contains(7));
    }

    private static ReadOnlyMemory<byte> ClientDataHash()
    {
        var hash = new byte[32];
        for (byte i = 0; i < hash.Length; i++)
        {
            hash[i] = i;
        }

        return hash;
    }

    private static ReadOnlyMemory<byte> EncodeSingleExtension(string key, object value)
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(1);
        writer.WriteTextString(key);
        switch (value)
        {
            case bool boolValue:
                writer.WriteBoolean(boolValue);
                break;
            case int intValue:
                writer.WriteInt32(intValue);
                break;
        }

        writer.WriteEndMap();
        return writer.Encode();
    }

    private static CborReader CborPayloadReader(byte[] request) =>
        new(request.AsSpan(1).ToArray(), CborConformanceMode.Ctap2Canonical);

    private static void AssertOptionMap(CborReader reader, params (string Key, bool Value)[] expected)
    {
        Assert.Equal(expected.Length, reader.ReadStartMap());
        foreach (var (key, value) in expected)
        {
            Assert.Equal(key, reader.ReadTextString());
            Assert.Equal(value, reader.ReadBoolean());
        }

        reader.ReadEndMap();
    }

    private static void SkipArray(CborReader reader)
    {
        var length = reader.ReadStartArray();
        for (var i = 0; i < length; i++)
        {
            reader.SkipValue();
        }

        reader.ReadEndArray();
    }

    private static void SkipMap(CborReader reader)
    {
        var length = reader.ReadStartMap();
        for (var i = 0; i < length; i++)
        {
            reader.SkipValue();
            reader.SkipValue();
        }

        reader.ReadEndMap();
    }
}