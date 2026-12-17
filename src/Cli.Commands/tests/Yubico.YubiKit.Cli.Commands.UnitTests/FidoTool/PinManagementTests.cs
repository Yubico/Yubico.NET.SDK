// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0 (the "License").

using System.Formats.Cbor;
using System.Security.Cryptography;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Transports.SmartCard;
using Yubico.YubiKit.Ctap2.Examples.FidoTool.FidoExamples;

namespace Yubico.YubiKit.Cli.Commands.UnitTests.FidoTool;

public class PinManagementTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VerifyPinAsync_SendsGetPinTokenWithoutPermissionsOrRpId(bool hasPinUvAuthToken)
    {
        var card = new ClientPinCard(hasPinUvAuthToken);
        byte[] pin = "123456"u8.ToArray();

        var result = await PinManagement.VerifyPinAsync(new Reader(card), pin, TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal("The PIN is incorrect.", result.ErrorMessage);
        Assert.Equal(0x05, card.TokenSubCommand); // getPinToken
        // pinUvAuthProtocol, subCommand, keyAgreement, pinHashEnc; no permissions (0x09) or rpId (0x0A).
        Assert.Equal([1, 2, 3, 6], card.TokenRequestKeys);
    }

    private sealed class Reader(ClientPinCard card) : IYubiKey
    {
        public string DeviceId => "scripted-client-pin-reader";
        public ConnectionType AvailableConnections => ConnectionType.SmartCard;

        public Task<TConnection> ConnectAsync<TConnection>(CancellationToken cancellationToken = default)
            where TConnection : class, IConnection =>
            Task.FromResult(card as TConnection
                ?? throw new NotSupportedException("Only the scripted SmartCard reader is available."));
    }

    // Answers FIDO SELECT, GetInfo and ClientPIN getKeyAgreement, then rejects the token request as a wrong PIN.
    private sealed class ClientPinCard(bool hasPinUvAuthToken) : ISmartCardConnection
    {
        private readonly ECDiffieHellman _authenticatorKey = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        public int? TokenSubCommand { get; private set; }
        public List<int> TokenRequestKeys { get; } = [];
        public ConnectionType Type => ConnectionType.SmartCard;
        public Transport Transport => Transport.Usb;

        public Task<ReadOnlyMemory<byte>> TransmitAndReceiveAsync(ReadOnlyMemory<byte> command,
            CancellationToken cancellationToken = default)
        {
            ReadOnlySpan<byte> data = command.Span.Slice(5, command.Span[4]);
            ReadOnlyMemory<byte> response = (command.Span[1], data[0]) switch
            {
                (0xA4, _) => new byte[] { 0x90, 0x00 },
                (0x10, 0x04) => Ok(WriteInfo),
                (0x10, 0x06) => ClientPin(command[6..(5 + data.Length)]),
                _ => throw new InvalidOperationException("Unexpected command.")
            };
            return Task.FromResult(response);
        }

        private byte[] ClientPin(ReadOnlyMemory<byte> request)
        {
            var keys = new List<int>();
            int subCommand = 0;
            var reader = new CborReader(request, CborConformanceMode.Ctap2Canonical);
            int? count = reader.ReadStartMap();
            for (var i = 0; i < count; i++)
            {
                int key = reader.ReadInt32();
                keys.Add(key);
                if (key == 2)
                    subCommand = reader.ReadInt32();
                else
                    reader.SkipValue();
            }

            if (subCommand == 0x02)
                return Ok(WriteKeyAgreement);

            TokenSubCommand = subCommand;
            TokenRequestKeys.AddRange(keys);
            return [0x31, 0x90, 0x00]; // CTAP2_ERR_PIN_INVALID
        }

        private void WriteInfo(CborWriter writer)
        {
            writer.WriteStartMap(5);
            writer.WriteInt32(0x01);
            writer.WriteStartArray(2);
            writer.WriteTextString("FIDO_2_0");
            writer.WriteTextString("FIDO_2_1");
            writer.WriteEndArray();
            writer.WriteInt32(0x03);
            writer.WriteByteString(new byte[16]);
            writer.WriteInt32(0x04);
            writer.WriteStartMap(2);
            writer.WriteTextString("clientPin");
            writer.WriteBoolean(true);
            writer.WriteTextString("pinUvAuthToken");
            writer.WriteBoolean(hasPinUvAuthToken);
            writer.WriteEndMap();
            writer.WriteInt32(0x06);
            writer.WriteStartArray(1);
            writer.WriteInt32(2);
            writer.WriteEndArray();
            writer.WriteInt32(0x0E);
            writer.WriteUInt32(0x00050800);
            writer.WriteEndMap();
        }

        private void WriteKeyAgreement(CborWriter writer)
        {
            ECPoint q = _authenticatorKey.ExportParameters(false).Q;
            byte[] x = q.X ?? throw new InvalidOperationException("P-256 public key has no X coordinate.");
            byte[] y = q.Y ?? throw new InvalidOperationException("P-256 public key has no Y coordinate.");
            writer.WriteStartMap(1);
            writer.WriteInt32(0x01);
            writer.WriteStartMap(5);
            writer.WriteInt32(1);
            writer.WriteInt32(2); // EC2
            writer.WriteInt32(3);
            writer.WriteInt32(-25); // ECDH-ES+HKDF-256
            writer.WriteInt32(-1);
            writer.WriteInt32(1); // P-256
            writer.WriteInt32(-2);
            writer.WriteByteString(x);
            writer.WriteInt32(-3);
            writer.WriteByteString(y);
            writer.WriteEndMap();
            writer.WriteEndMap();
        }

        private static byte[] Ok(Action<CborWriter> write)
        {
            var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
            write(writer);
            return [0x00, .. writer.Encode(), 0x90, 0x00];
        }

        public bool SupportsExtendedApdu() => false;
        public IDisposable BeginTransaction(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("This fixture does not use transactions.");
        public void Dispose() => _authenticatorKey.Dispose();
        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
