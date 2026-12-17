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

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Native;
using Yubico.YubiKit.Core.Native.Linux.Udev;
using UdevNativeMethods = Yubico.YubiKit.Core.Native.Linux.Udev.NativeMethods;

namespace Yubico.YubiKit.Core.Transports.Hid.Linux;

/// <summary>
///     Linux implementation of a Human Interface Device (HID) using hidraw.
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed class LinuxHidInterface : IHidInterface, IUsbAttachment
{
    private readonly string _devNode;

    public string ReaderName => _devNode;

    internal string? UsbParentPath { get; init; }
    internal string? InstancePath { get; init; }
    internal string? PhysicalPath { get; init; }
    internal ILinuxHidReportApi CreateReportApi() => InstancePath is null ? LinuxHidReportApi.Instance :
        new LinuxHidReportApi(new LinuxHidNativeApi()) { ExpectedDevice = this };
    internal ushort? UsbLocation { get; init; }
    string? IUsbAttachment.UsbParent => UsbParentPath;
    string? IUsbAttachment.HidInstance => InstancePath;
    ushort? IUsbAttachment.UsbLocation => UsbLocation;
    bool IUsbAttachment.CanValidateParent => PhysicalPath is { Length: > 0 };

    internal void CheckAttachment()
    {
        if (UsbParentPath is null)
            return;
        var node = Path.GetFileName(_devNode);
        var target = Directory.ResolveLinkTarget(Path.Combine("/sys/class/hidraw", node), true);
        if (target is null || target.FullName != InstancePath ||
            !target.FullName.StartsWith(UsbParentPath + "/", StringComparison.Ordinal) ||
            GetDevicePropertyAsShort(UsbParentPath, "idVendor") != HidConstants.YubicoVendorId ||
            (UsbLocation.HasValue && ReadUsbLocation(UsbParentPath) != UsbLocation) ||
            GetDevicePropertyAsShort(UsbParentPath, "idProduct") != DescriptorInfo.ProductId)
            throw new IOException("The selected USB interface changed. Rediscover the YubiKey.");
    }

    /// <summary>
    /// Raw HID descriptor information as reported by the operating system.
    /// </summary>
    public HidDescriptorInfo DescriptorInfo { get; }

    /// <summary>
    /// The classified YubiKey HID interface type.
    /// </summary>
    public HidInterfaceType InterfaceType { get; }

    internal LinuxHidInterface(HidDescriptorInfo descriptorInfo)
    {
        DescriptorInfo = descriptorInfo;
        InterfaceType = HidInterfaceClassifier.Classify(descriptorInfo);
        _devNode = descriptorInfo.DevicePath;
    }

    /// <summary>
    ///     Returns a list of all Yubico HID devices on the system using udev enumeration.
    /// </summary>
    /// <returns>
    ///     An enumerable list of all the supported Yubico HID devices present on the system.
    /// </returns>
    public static IReadOnlyList<IHidInterface> GetList()
    {
        using var udev = UdevNativeMethods.udev_new();
        if (udev.IsInvalid)
        {
            throw new PlatformApiException(
                nameof(UdevNativeMethods.udev_new),
                Marshal.GetLastPInvokeError(),
                "Failed to create udev context.");
        }

        using var enumerate = UdevNativeMethods.udev_enumerate_new(udev);
        if (enumerate.IsInvalid)
        {
            throw new PlatformApiException(
                nameof(UdevNativeMethods.udev_enumerate_new),
                Marshal.GetLastPInvokeError(),
                "Failed to create udev enumerate context.");
        }

        int result = UdevNativeMethods.udev_enumerate_add_match_subsystem(enumerate, UdevNativeMethods.UdevSubsystemName);
        if (result < 0)
        {
            throw new PlatformApiException(
                nameof(UdevNativeMethods.udev_enumerate_add_match_subsystem),
                result,
                "Failed to add subsystem match filter.");
        }

        result = UdevNativeMethods.udev_enumerate_scan_devices(enumerate);
        if (result < 0)
        {
            throw new PlatformApiException(
                nameof(UdevNativeMethods.udev_enumerate_scan_devices),
                result,
                "Failed to scan for devices.");
        }

        var devices = new List<IHidInterface>();
        var currentEntry = UdevNativeMethods.udev_enumerate_get_list_entry(enumerate);

        while (currentEntry != IntPtr.Zero)
        {
            var namePtr = UdevNativeMethods.udev_list_entry_get_name(currentEntry);
            var syspath = Marshal.PtrToStringAnsi(namePtr);

            if (syspath is not null)
            {
                using var device = UdevNativeMethods.udev_device_new_from_syspath(udev, syspath);
                if (!device.IsInvalid && ReadInterface(device, syspath) is { } hid)
                    devices.Add(hid);
            }

            currentEntry = UdevNativeMethods.udev_list_entry_get_next(currentEntry);
        }

        return devices;
    }

    /// <summary>
    ///     Establishes a connection capable of transmitting feature reports to a keyboard device.
    /// </summary>
    /// <returns>
    ///     A caller-owned connection. Open and report calls wait synchronously; dispose it after use.
    /// </returns>
    /// <remarks>This direct open acquires no grouped-key registry claim.</remarks>
    public IHidConnection ConnectToFeatureReports() =>
        new LinuxHidFeatureReportConnection(ReaderName);

    /// <summary>
    ///     Establishes a connection capable of transmitting IO reports to a FIDO device.
    /// </summary>
    /// <returns>
    ///     A caller-owned connection. Open and report calls wait synchronously; dispose it after use.
    /// </returns>
    /// <remarks>This direct open acquires no grouped-key registry claim.</remarks>
    public IHidConnection ConnectToIOReports() =>
        new LinuxHidIOReportConnection(ReaderName);

    private static LinuxHidInterface? ReadInterface(LinuxUdevDeviceSafeHandle device, string syspath)
    {
        var devNodePtr = UdevNativeMethods.udev_device_get_devnode(device);
        var devNode = Marshal.PtrToStringAnsi(devNodePtr);
        if (string.IsNullOrEmpty(devNode))
            return null;

        var parentDevice = UdevNativeMethods.udev_device_get_parent(device);
        return parentDevice != IntPtr.Zero && FindUsbParent(parentDevice) is { } parent
            ? ReadInterface(devNode, syspath, parent) : null;
    }

    internal static LinuxHidInterface? ReadInterface(string devNode, string syspath, string parent)
    {
        try
        {
            return ReadAttachedInterface(devNode, syspath, parent);
        }
        catch (IOException) when (InstanceDisappeared(syspath))
        {
            return null;
        }
    }

    // A missing attribute alone does not establish removal. Check the enumerated instance itself.
    private static bool InstanceDisappeared(string syspath)
    {
        try
        {
            _ = File.GetAttributes(syspath);
            return false;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return true;
        }
    }

    private static LinuxHidInterface? ReadAttachedInterface(string devNode, string syspath, string parent)
    {
        var vendorId = GetDevicePropertyAsShort(parent, "idVendor");
        if (vendorId != HidConstants.YubicoVendorId)
            return null;
        var (usagePage, usage) = ReadUsage(Path.Combine(syspath, "device", "report_descriptor"));

        var descriptor = new HidDescriptorInfo
        {
            UsagePage = usagePage,
            Usage = usage,
            DevicePath = devNode,
            VendorId = vendorId,
            ProductId = GetDevicePropertyAsShort(parent, "idProduct")
        };
        if (!HidInterfaceClassifier.IsSupported(descriptor))
            return null;
        var hid = new LinuxHidInterface(descriptor)
        {
            InstancePath = syspath,
            PhysicalPath = ReadPhysicalPath(syspath),
            UsbParentPath = parent,
            UsbLocation = ReadUsbLocation(parent)
        };
        hid.CheckAttachment();
        return hid;
    }

    private static string? FindUsbParent(IntPtr device)
    {
        var current = device;
        while (current != IntPtr.Zero)
        {
            var syspathPtr = UdevNativeMethods.udev_device_get_syspath(current);
            var syspath = Marshal.PtrToStringAnsi(syspathPtr);

            // USB devices have paths containing "/usb" and vendor/product attributes
            if (syspath?.Contains("/usb", StringComparison.Ordinal) == true)
            {
                // Check if this device has the vendor ID attribute
                if (GetDevicePropertyAsShort(syspath, "idVendor") != 0)
                {
                    return syspath;
                }
            }

            current = UdevNativeMethods.udev_device_get_parent(current);
        }

        return null;
    }

    private static ushort? ReadUsbLocation(string? parent)
    {
        if (parent is null)
            return null;
        try
        {
            if (byte.TryParse(File.ReadAllText(Path.Combine(parent, "busnum")), out var bus) && bus > 0 &&
                byte.TryParse(File.ReadAllText(Path.Combine(parent, "devnum")), out var address) && address is > 0 and <= 127)
                return (ushort)((bus << 8) | address);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Removal or an inaccessible attribute leaves serial discovery available.
        }
        return null;
    }

    private static short GetDevicePropertyAsShort(string syspath, string property)
    {
        var attributePath = Path.Combine(syspath, property);
        if (!File.Exists(attributePath))
        {
            return 0;
        }

        try
        {
            var value = File.ReadAllText(attributePath).Trim();
            if (short.TryParse(value, System.Globalization.NumberStyles.HexNumber, null, out var result))
            {
                return result;
            }
        }
        catch
        {
            // Ignore read errors
        }

        return 0;
    }

    private static string? ReadPhysicalPath(string syspath)
    {
        const string prefix = "HID_PHYS=";
        return File.ReadLines(Path.Combine(syspath, "device", "uevent"))
            .FirstOrDefault(line => line.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..];
    }

    // sysfs reports a maximum size rather than the actual length. Read to EOF without opening hidraw.
    internal static (ushort UsagePage, ushort Usage) ReadUsage(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> descriptor = stackalloc byte[4097];
        var count = stream.ReadAtLeast(descriptor, descriptor.Length, throwOnEndOfStream: false);
        if (count is 0 or > 4096)
            throw new InvalidDataException("Invalid Linux HID report descriptor length.");
        return ParseHidDescriptorBytes(descriptor[..count]);
    }

    internal static (ushort UsagePage, ushort Usage) ParseHidDescriptorBytes(ReadOnlySpan<byte> descriptor)
    {
        // Extract the first Usage Page and first Usage independently. The caller classifies this pair;
        // this scan does not validate collection nesting or the complete descriptor.

        ushort usagePage = 0;
        ushort usage = 0;
        bool wasUsagePageFound = false;
        bool wasUsageFound = false;

        int position = 0;
        while (HidReportDescriptorReader.TryReadItem(descriptor, ref position, out HidReportItem item))
        {
            // Global items
            if (item.Type == HidReportDescriptorReader.TypeGlobal)
            {
                if (item.Tag == 0 && !wasUsagePageFound) // Usage Page
                {
                    usagePage = (ushort)item.Value;
                    wasUsagePageFound = true;
                }
            }
            // Local items
            else if (item.Type == HidReportDescriptorReader.TypeLocal)
            {
                if (item.Tag == 0 && !wasUsageFound) // Usage
                {
                    usage = (ushort)item.Value;
                    wasUsageFound = true;
                }
            }

            // Stop after the first pair; HidInterfaceClassifier decides whether it is supported.
            if (wasUsagePageFound && wasUsageFound)
            {
                break;
            }
        }

        return (usagePage, usage);
    }
}