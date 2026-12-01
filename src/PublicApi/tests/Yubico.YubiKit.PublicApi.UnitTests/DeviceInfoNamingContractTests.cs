using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Transports.SmartCard;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.Management;

namespace Yubico.YubiKit.PublicApi.UnitTests;

public class DeviceInfoNamingContractTests
{
    [Theory]
    [InlineData("4B6579", "Key")]
    [InlineData("D09AD0BBD18ED18720F09F9880", "Ключ 😀")]
    [InlineData("", null)]
    [InlineData("C328", null)]
    public void DeviceInfoName_CreatedFromTlvs_HoldsOnlyValidReportedText(string hex, string? expected)
    {
        using var firmware = new Tlv(0x05, [5, 7, 0]);
        using var name = new Tlv(0x1B, Convert.FromHexString(hex));

        var info = DeviceInfo.CreateFromTlvs([firmware, name], null);

        Assert.Equal(expected, info.Name);
        Assert.Null(DeviceInfo.CreateFromTlvs([firmware], null).Name);
    }

    [Fact]
    public void DeviceInfoName_InitializedMetadata_IsOptionalAndInitOnly()
    {
        var info = CreateMetadata(new FirmwareVersion(5, 7, 0));

        Assert.Null(info.Name);
        Assert.Equal("Custom Name", (info with { Name = "Custom Name" }).Name);
    }

    [Theory]
    [InlineData("5.7.0", "Custom Name")]
    [InlineData("3.5.0", "Custom Legacy Name")]
    [InlineData(null, "Custom Name")]
    [InlineData(null, " [Ключ] 😀 ")]
    [InlineData(null, "  ")]
    public void YubiKeyName_DeviceReportsName_ReturnsThatName(string? version, string name)
    {
        var info = version is null ? default : CreateMetadata(FirmwareVersion.FromString(version)
            ?? throw new ArgumentException("Fixture version is invalid.", nameof(version)));
        IYubiKey key = new MetadataOnlyKey { CachedDeviceInfo = info with { Name = name } };

        Assert.Equal(name, key.Name);
    }

    [Fact]
    public void YubiKeyName_CustomKeyMetadata_CalculatesNameFromCurrentMetadataWithoutIo()
    {
        var custom = new MetadataOnlyKey();
        IYubiKey key = custom;
        Assert.Null(key.Name);

        custom.CachedDeviceInfo = CreateMetadata(new FirmwareVersion(5, 7, 0));
        Assert.Equal("YubiKey 5C", key.Name);
        custom.CachedDeviceInfo = CreateMetadata(new FirmwareVersion(5, 7, 0)) with { Name = "" };
        Assert.Equal("YubiKey 5C", key.Name);
        custom.CachedDeviceInfo = CreateMetadata(new FirmwareVersion(5, 7, 0)) with { HasPinComplexity = true };
        Assert.Equal("YubiKey 5C - Enhanced PIN", key.Name);
        custom.CachedDeviceInfo = default(DeviceInfo);
        Assert.Null(key.Name);
        Assert.Equal(0, custom.ConnectCalls);
    }

    [Fact]
    public void YubiKeyName_KeyWithoutMetadataMember_IsNull()
    {
        IYubiKey key = new NoMetadataKey();

        Assert.Null(key.CachedDeviceInfo);
        Assert.Null(key.Name);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(-1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public async Task GetDeviceInfoAsync_DefaultVersionDiffersFromReported_NamesForReportedFirmware(int qualifierType, bool usbC)
    {
        await using var connection = new ManagementConnection(qualifierType, usbC);
        await using var session = await ManagementSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);

        var info = await session.GetDeviceInfoAsync(TestContext.Current.CancellationToken);
        IYubiKey key = new MetadataOnlyKey { CachedDeviceInfo = info };

        Assert.Equal(usbC ? "YubiKey 5C NFC" : "YubiKey 5A", key.Name);
        Assert.Equal(new FirmwareVersion(5, 2, 2), info.FirmwareVersion);
        Assert.Equal(2, connection.InfoReadCount);
        Assert.Equal(1, connection.SelectCount);
    }

    private static DeviceInfo CreateMetadata(FirmwareVersion firmware) => new()
    {
        IsSky = false,
        IsFips = false,
        FormFactor = FormFactor.UsbCKeychain,
        IsLocked = false,
        UsbEnabled = DeviceCapabilities.None,
        UsbSupported = DeviceCapabilities.Otp | DeviceCapabilities.Piv,
        NfcEnabled = DeviceCapabilities.None,
        NfcSupported = DeviceCapabilities.None,
        ResetBlocked = DeviceCapabilities.None,
        FipsCapabilities = DeviceCapabilities.None,
        FipsApproved = DeviceCapabilities.None,
        HasPinComplexity = false,
        PartNumber = null,
        IsNfcRestricted = false,
        AutoEjectTimeout = 0,
        ChallengeResponseTimeout = ReadOnlyMemory<byte>.Empty,
        DeviceFlags = DeviceFlags.None,
        FirmwareVersion = firmware,
        VersionQualifier = new VersionQualifier(firmware, VersionQualifierType.Final, 0)
    };

    private sealed class MetadataOnlyKey : IYubiKey
    {
        public string DeviceId => "custom-metadata-only";
        public ConnectionType AvailableConnections => ConnectionType.SmartCard;
        public DeviceInfo? CachedDeviceInfo { get; set; }
        public int ConnectCalls { get; private set; }

        public Task<TConnection> ConnectAsync<TConnection>(CancellationToken cancellationToken = default)
            where TConnection : class, IConnection
        {
            ConnectCalls++;
            throw new NotSupportedException();
        }
    }

    private sealed class NoMetadataKey : IYubiKey
    {
        public string DeviceId => "custom-no-metadata";
        public ConnectionType AvailableConnections => ConnectionType.SmartCard;

        public Task<TConnection> ConnectAsync<TConnection>(CancellationToken cancellationToken = default)
            where TConnection : class, IConnection =>
            throw new NotSupportedException();
    }

    private sealed class ManagementConnection(int qualifierType, bool usbC) : ISmartCardConnection
    {
        public ConnectionType Type => ConnectionType.SmartCard;
        public Transport Transport => Transport.Usb;
        public int SelectCount { get; private set; }
        public int InfoReadCount { get; private set; }
        public bool SupportsExtendedApdu() => true;
        public IDisposable BeginTransaction(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ReadOnlyMemory<byte>> TransmitAndReceiveAsync(ReadOnlyMemory<byte> command, CancellationToken cancellationToken = default)
        {
            if (command.Span[1] == 0xA4)
            {
                SelectCount++;
                byte[] selected = [.. "5.2.2"u8, 0x90, 0x00];
                return Task.FromResult<ReadOnlyMemory<byte>>(selected);
            }
            Assert.Equal(0x1D, command.Span[1]);
            InfoReadCount++;
            var version = InfoReadCount == 1 ? new byte[] { 5, 2, 2 } : new byte[] { 5, 7, 0 };
            var fields = new List<Tlv> { new(0x05, version), new(0x04, [usbC ? (byte)3 : (byte)1]),
                new(0x01, [0x02, 0x11]), new(0x02, [0, 0, 0, 123]) };
            if (usbC)
                fields.Add(new Tlv(0x0D, [0]));
            if (qualifierType >= 0 && InfoReadCount > 1)
                fields.Add(new Tlv(0x19, [0x01, 3, 5, 2, 2, 0x02, 1, (byte)qualifierType, 0x03, 1, 0]));
            var encoded = TlvHelper.EncodeAndDisposeList([.. fields]);
            byte[] response = [(byte)encoded.Length, .. encoded.Span, 0x90, 0x00];
            return Task.FromResult<ReadOnlyMemory<byte>>(response);
        }

        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}