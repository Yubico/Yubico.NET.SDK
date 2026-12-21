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

using System.Globalization;
using System.Runtime.Versioning;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Native;
using Yubico.YubiKit.Core.Native.MacOS.IOKitFramework;
using CFNativeMethods = Yubico.YubiKit.Core.Native.MacOS.CoreFoundation.NativeMethods;
using IOKitNativeMethods = Yubico.YubiKit.Core.Native.MacOS.IOKitFramework.NativeMethods;

namespace Yubico.YubiKit.Core.Transports.Hid.MacOS;

/// <summary>
///     macOS implementation of a Human Interface Device (HID).
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed class MacOSHidInterface : IHidInterface, IUsbAttachment
{
    private readonly long _entryId;
    internal long EntryId => _entryId;
    public string? UsbParent { get; init; }
    bool IUsbAttachment.CanValidateParent => false;
    ushort? IUsbAttachment.UsbLocation => null;

    public string ReaderName => _entryId.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Raw HID descriptor information as reported by the operating system.
    /// </summary>
    public HidDescriptorInfo DescriptorInfo { get; }

    /// <summary>
    /// The classified YubiKey HID interface type.
    /// </summary>
    public HidInterfaceType InterfaceType { get; }

    internal MacOSHidInterface(long entryId, HidDescriptorInfo descriptorInfo)
    {
        _entryId = entryId;
        DescriptorInfo = descriptorInfo;
        InterfaceType = HidInterfaceClassifier.Classify(descriptorInfo);
    }

    /// <summary>
    ///     Returns a list of all Yubico HID devices on the system.
    /// </summary>
    /// <returns>
    ///     An enumerable list of all the supported Yubico HID devices present on the system.
    /// </returns>
    public static IReadOnlyList<IHidInterface> GetList() => MacOSHidEnumeration.GetList(
        static () => IOKitNativeMethods.IOHIDManagerCreate(0, 0),
        static manager => IOKitNativeMethods.IOHIDManagerSetDeviceMatching(manager, 0),
        IOKitNativeMethods.IOHIDManagerCopyDevices,
        CFNativeMethods.CFRelease,
        ReadDeviceSet);

    private static IReadOnlyList<IHidInterface> ReadDeviceSet(nint deviceSet)
    {
        long deviceSetCount = CFNativeMethods.CFSetGetCount(deviceSet);

        var devices = new IntPtr[deviceSetCount];
        CFNativeMethods.CFSetGetValues(deviceSet, devices);

        var result = new List<IHidInterface>((int)deviceSetCount);
        foreach (var device in devices)
        {
            var vendor = IOKitHelpers.GetNullableIntPropertyValue(device, IOKitHidConstants.DevicePropertyVendorId);
            if (vendor != HidConstants.YubicoVendorId)
                continue;
            int service = IOKitNativeMethods.IOHIDDeviceGetService(device);
            long entryId = ReadEntryId(service);
            var descriptorInfo = new HidDescriptorInfo
            {
                VendorId = HidConstants.YubicoVendorId,
                ProductId = (short)(IOKitHelpers.GetNullableIntPropertyValue(device, IOKitHidConstants.DevicePropertyProductId) ?? 0),
                Usage = (ushort)(IOKitHelpers.GetNullableIntPropertyValue(device, IOKitHidConstants.DevicePropertyPrimaryUsage) ?? 0),
                UsagePage = (ushort)(IOKitHelpers.GetNullableIntPropertyValue(device, IOKitHidConstants.DevicePropertyPrimaryUsagePage) ?? 0),
                DevicePath = entryId.ToString(CultureInfo.InvariantCulture)
            };

            if (HidInterfaceClassifier.IsSupported(descriptorInfo))
            {
                result.Add(new MacOSHidInterface(entryId, descriptorInfo)
                {
                    UsbParent = FindUsbParent(unchecked((uint)service))
                });
            }
        }

        return result;
    }

    /// <summary>
    ///     Establishes a connection capable of transmitting feature reports to a keyboard device.
    /// </summary>
    /// <returns>
    ///     An active connection object.
    /// </returns>
    public IHidConnection ConnectToFeatureReports() =>
        new MacOSHidFeatureReportConnection(_entryId);

    /// <summary>
    ///     Establishes a connection capable of transmitting IO reports to a FIDO device.
    /// </summary>
    /// <returns>
    ///     An active connection object.
    /// </returns>
    public IHidConnection ConnectToIOReports() =>
        new MacOSHidIOReportConnection(_entryId);

    // The HID service is borrowed. Each successful parent lookup returns one owned reference.
    private static string? FindUsbParent(uint service, int remaining = 16)
    {
        if (remaining == 0 || service == 0 ||
            IOKitNativeMethods.IORegistryEntryGetParentEntry(service, "IOService", out uint parent) != kern_return_t.KERN_SUCCESS)
            return null;
        try
        {
            if (IOKitNativeMethods.IOObjectConformsTo(parent, "IOUSBHostDevice") == 0)
                return FindUsbParent(parent, remaining - 1);
            return IOKitNativeMethods.IORegistryEntryGetRegistryEntryID(unchecked((int)parent), out long id) == kern_return_t.KERN_SUCCESS && id != 0
                ? $"usb:{id:X16}" : null;
        }
        finally
        {
            _ = IOKitNativeMethods.IOObjectRelease(parent);
        }
    }

    internal static long GetEntryId(IntPtr device) => ReadEntryId(IOKitNativeMethods.IOHIDDeviceGetService(device));

    private static long ReadEntryId(int service)
    {
        kern_return_t result = IOKitNativeMethods.IORegistryEntryGetRegistryEntryID(service, out long entryId);

        if (result != kern_return_t.KERN_SUCCESS)
        {
            throw new PlatformApiException(
                nameof(IOKitNativeMethods.IORegistryEntryGetRegistryEntryID),
                (int)result,
                "Failed to get registry entry ID for HID device.");
        }

        return entryId;
    }
}