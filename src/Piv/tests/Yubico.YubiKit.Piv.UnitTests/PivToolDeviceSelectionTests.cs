using System.Reflection;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Piv.Examples.PivTool.Cli.Commands;
using PivSelection = Yubico.YubiKit.Piv.Examples.PivTool.Cli.Prompts.DeviceSelection;
using PivSelector = Yubico.YubiKit.Piv.Examples.PivTool.Cli.Prompts.DeviceSelector;
using SharedSelector = Yubico.YubiKit.Cli.Shared.Device.DeviceSelector;

namespace Yubico.YubiKit.Piv.UnitTests;

[CollectionDefinition("PivTool device naming", DisableParallelization = true)]
public sealed class PivToolDeviceNamingCollection;

[Collection("PivTool device naming")]
public class PivToolDeviceSelectionTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(222)]
    public void Selection_ConstructedWithoutName_ShowsPlaceholderUntilNameIsSet(int? serial)
    {
        var device = new CountingKey();
        var selection = new PivSelection(device, serial, FormFactor.UsbCKeychain, "5.7.0");

        Assert.Null(selection.DeviceName);
        Assert.Equal(serial.HasValue ? "YubiKey - S/N: 222" : "YubiKey", selection.DisplayName);
        var captured = selection with { DeviceName = "Captured [blue]Ключ 😀[/]" };
        var changed = captured with { FormFactor = FormFactor.UsbABiometricKeychain, FirmwareVersion = "5.8.0" };
        Assert.Equal(captured.DisplayName, changed.DisplayName);
        Assert.Equal(serial.HasValue ? "Captured [blue]Ключ 😀[/] - S/N: 222" : "Captured [blue]Ключ 😀[/]", changed.DisplayName);
        Assert.DoesNotContain("SmartCard", changed.DisplayName, StringComparison.Ordinal);
        Assert.Equal(0, device.NameReads);
    }

    [Theory]
    [InlineData(null, "Device Name:      YubiKey")]
    [InlineData("YubiKey 5 NFC - Enhanced PIN", "Device Name:      YubiKey 5 NFC - Enhanced PIN")]
    [InlineData("Key\nSerial Number: 1\u001b[2J", "Device Name:      Key\uFFFDSerial Number: 1\uFFFD[2J")]
    public void DeviceInfoCommand_DeviceNameLine_UsesPlaceholderAndKeepsNameOnOneLine(string? name, string expected)
    {
        Assert.Equal(expected, CliRunner.FormatDeviceNameLine(name));
    }

    [Fact]
    public void Selection_NameWithControlCharacters_ShowsItOnOneLine()
    {
        var selection = new PivSelection(new CountingKey(), 222, FormFactor.UsbCKeychain, "5.7.0") { DeviceName = "Key\r\nName" };

        Assert.Equal("Key\uFFFD\uFFFDName - S/N: 222", selection.DisplayName);
        Assert.Equal("Key\r\nName", selection.DeviceName);
    }

    [Fact]
    public async Task SelectDeviceAsync_CopiesSharedSelectionName_WithoutReadingDeviceAgain()
    {
        var device = new CountingKey();
        // Replace the shared selector's discovery and read delegates through reflection, restoring them in
        // finally, so the real PIV adapter runs without a production test hook. The selector is static, so
        // this collection runs without parallelization.
        var selectorField = typeof(PivSelector).GetField("Selector", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(selectorField);
        var selector = Assert.IsType<SharedSelector>(selectorField.GetValue(null));
        var findField = typeof(SharedSelector).GetField("_findAll", BindingFlags.NonPublic | BindingFlags.Instance);
        var readField = typeof(SharedSelector).GetField("_readInfo", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(findField);
        Assert.NotNull(readField);
        var previousFind = findField.GetValue(selector);
        var previousRead = readField.GetValue(selector);
        int discoveries = 0;
        int liveReads = 0;
        Func<CancellationToken, Task<IReadOnlyList<IYubiKey>>> find = token =>
        {
            token.ThrowIfCancellationRequested();
            discoveries++;
            return Task.FromResult<IReadOnlyList<IYubiKey>>([device]);
        };
        Func<IYubiKey, CancellationToken, Task<DeviceInfo?>> read = (_, _) =>
        {
            liveReads++;
            throw new InvalidOperationException("No live read is allowed in this naming test.");
        };
        try
        {
            findField.SetValue(selector, find);
            readField.SetValue(selector, read);

            var selection = await PivSelector.SelectDeviceAsync(TestContext.Current.CancellationToken);

            Assert.NotNull(selection);
            Assert.Same(device, selection.Device);
            Assert.Equal("Captured [blue]Ключ 😀[/]", selection.DeviceName);
            Assert.Equal("Captured [blue]Ключ 😀[/] - S/N: 222", selection.DisplayName);
            Assert.Equal(selection.DisplayName, selection.DisplayName);
            Assert.Equal(1, device.NameReads);
            Assert.Equal(1, discoveries);
            Assert.Equal(0, liveReads);
        }
        finally
        {
            findField.SetValue(selector, previousFind);
            readField.SetValue(selector, previousRead);
        }
    }

    private sealed class CountingKey : IYubiKey
    {
        public string DeviceId => "piv-naming-fake";
        public ConnectionType AvailableConnections => ConnectionType.SmartCard;
        public int? SerialNumber => 222;
        public DeviceInfo? CachedDeviceInfo { get; } = DeviceInfo.CreateFromTlvs([], new FirmwareVersion(5, 7, 0))
            with
        { Name = "Different observation", FormFactor = FormFactor.UsbCKeychain };
        public int NameReads { get; private set; }
        public string? Name
        {
            get
            {
                NameReads++;
                return NameReads == 1 ? "Captured [blue]Ключ 😀[/]" : "Incorrect second getter";
            }
        }
        public Task<TConnection> ConnectAsync<TConnection>(CancellationToken cancellationToken = default) where TConnection : class, IConnection =>
            throw new InvalidOperationException("No hardware is allowed in this naming test.");
    }
}