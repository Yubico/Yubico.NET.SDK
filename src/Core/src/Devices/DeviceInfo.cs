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

using System.Buffers.Binary;
using System.Text;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Core.Devices;

/// <summary>Device metadata observed by discovery or read through a device-information protocol.</summary>
/// <remarks>
///     Supported applications describe device capability; enabled applications describe configuration on each
///     transport. These values describe an observation, not current presence or operation success. Decoding
///     supplies defaults for absent optional fields, so false, zero, and empty values can also mean unreported.
///     <see cref="ChallengeResponseTimeout"/> retains its source memory; copying this struct shares that memory.
/// </remarks>
public readonly record struct DeviceInfo
{
    private const int TAG_USB_SUPPORTED = 0x01;
    private const int TAG_SERIAL_NUMBER = 0x02;
    private const int TAG_USB_ENABLED = 0x03;
    private const int TAG_FORMFACTOR = 0x04;
    private const int TAG_FIRMWARE_VERSION = 0x05;
    private const int TAG_AUTO_EJECT_TIMEOUT = 0x06;
    private const int TAG_CHALLENGE_RESPONSE_TIMEOUT = 0x07;
    private const int TAG_DEVICE_FLAGS = 0x08;
    private const int TAG_NFC_SUPPORTED = 0x0d;
    private const int TAG_NFC_ENABLED = 0x0e;
    private const int TAG_CONFIG_LOCKED = 0x0a;
    private const int TAG_PART_NUMBER = 0x13;
    private const int TAG_FIPS_CAPABLE = 0x14;
    private const int TAG_FIPS_APPROVED = 0x15;
    private const int TAG_PIN_COMPLEXITY = 0x16;
    private const int TAG_NFC_RESTRICTED = 0x17;
    private const int TAG_RESET_BLOCKED = 0x18;
    private const int TAG_VERSION_QUALIFIER = 0x19;
    private const int TAG_NAME = 0x1B;
    private const int TAG_FPS_VERSION = 0x20;
    private const int TAG_STM_VERSION = 0x21;

    /// <summary>Whether the reported form-factor byte has the Security Key product flag (0x40).</summary>
    public required bool IsSky { get; init; }
    /// <summary>Whether the reported form-factor byte has the FIPS product flag (0x80).</summary>
    /// <remarks>This manufacturing flag is separate from application approval or operation-specific FIPS requirements.</remarks>
    public required bool IsFips { get; init; }
    /// <summary>The low nibble of the form-factor byte, preserving unnamed base values.</summary>
    public required FormFactor FormFactor { get; init; }
    /// <summary>The complete form-factor byte, including known and unknown product flags.</summary>
    public byte RawFormFactor { get; init; }
    /// <summary>The serial decoded from four big-endian bytes, or null when the response omits it.</summary>
    public int? SerialNumber { get; init; }
    /// <summary>Whether the configuration-lock field equals 1; false when absent.</summary>
    public required bool IsLocked { get; init; }
    /// <summary>The applications reported enabled over USB; <see cref="DeviceCapabilities.None"/> when absent.</summary>
    public required DeviceCapabilities UsbEnabled { get; init; }
    /// <summary>The applications reported supported over USB; <see cref="DeviceCapabilities.None"/> when absent.</summary>
    public required DeviceCapabilities UsbSupported { get; init; }
    /// <summary>The applications reported enabled over NFC; <see cref="DeviceCapabilities.None"/> when absent.</summary>
    public required DeviceCapabilities NfcEnabled { get; init; }
    /// <summary>The applications reported supported over NFC; <see cref="DeviceCapabilities.None"/> when absent.</summary>
    public required DeviceCapabilities NfcSupported { get; init; }
    /// <summary>The decoded reset-blocked application field; <see cref="DeviceCapabilities.None"/> when absent.</summary>
    public required DeviceCapabilities ResetBlocked { get; init; }
    /// <summary>The decoded FIPS-capable application field; <see cref="DeviceCapabilities.None"/> when absent.</summary>
    /// <remarks>Interpretation depends on the response encoding; this value alone establishes no profile conformance.</remarks>
    public required DeviceCapabilities FipsCapabilities { get; init; }
    /// <summary>The decoded FIPS-approved application field; <see cref="DeviceCapabilities.None"/> when absent.</summary>
    /// <remarks>Apply the application's device, configuration, and operation requirements separately.</remarks>
    public required DeviceCapabilities FipsApproved { get; init; }
    /// <summary>Whether the PIN-complexity field equals 1; false when absent.</summary>
    public required bool HasPinComplexity { get; init; }
    /// <summary>The UTF-8 part number, or null when absent, empty, or invalid UTF-8.</summary>
    public required string? PartNumber { get; init; }
    /// <summary>Gets or initializes the device-reported product name, or null when unavailable.</summary>
    /// <remarks>
    ///     <see cref="CreateFromTlvs"/> decodes tag 0x1B as strict UTF-8. An absent, empty, or invalid
    ///     UTF-8 value produces null without rejecting otherwise valid device information. Valid text
    ///     is preserved without trimming, normalization, or localization. <see cref="DeviceName"/> prefers
    ///     nonempty reported text for every firmware version, including on manually initialized metadata.
    ///     This property alone does not establish a device name. Escape reported text for its output medium.
    ///     The physical label is exposed separately by <see cref="Yubico.YubiKit.Core.Abstractions.IYubiKey.DeviceName"/>.
    /// </remarks>
    public string? ReportedName { get; init; }
    /// <summary>Whether the NFC-restriction field equals 1; false when absent.</summary>
    public required bool IsNfcRestricted { get; init; }
    /// <summary>The CCID inactivity timeout in seconds, decoded from two big-endian bytes; zero when absent.</summary>
    /// <remarks>The timeout is meaningful with <see cref="DeviceFlags.TouchEject"/> enabled.</remarks>
    public required ushort AutoEjectTimeout { get; init; }
    /// <summary>The OTP challenge-response timeout as one byte containing seconds, or empty memory when absent.</summary>
    /// <remarks>
    ///     Decoding retains a view of the input TLV's value. Keep that TLV storage alive and unchanged while
    ///     using this value. Caller-supplied memory is likewise shared. The hardware default of 15 seconds
    ///     is distinct from the decoder's empty-memory default for an omitted field.
    /// </remarks>
    public required ReadOnlyMemory<byte> ChallengeResponseTimeout { get; init; }
    /// <summary>The reported device-wide configuration flags, or <see cref="DeviceFlags.None"/> when absent.</summary>
    public required DeviceFlags DeviceFlags { get; init; }
    /// <summary>The effective firmware version used for compatibility checks.</summary>
    /// <remarks>
    ///     A non-final qualifier supplies this version; otherwise the supplied default or reported firmware is used.
    ///     <see cref="DeviceName"/> resolves its naming version separately, preferring reported firmware and
    ///     treating only Alpha/Beta qualifiers as overrides. Naming does not change compatibility checks.
    /// </remarks>
    public required FirmwareVersion FirmwareVersion { get; init; }
    /// <summary>The decoded release qualifier, or a final qualifier with iteration zero for the effective default version.</summary>
    public required VersionQualifier VersionQualifier { get; init; }
    /// <summary>The reported FPS component version, or null when absent or 0.0.0.</summary>
    public FirmwareVersion? FpsVersion { get; init; }
    /// <summary>The reported STM component version, or null when absent or 0.0.0.</summary>
    public FirmwareVersion? StmVersion { get; init; }

    // Wire firmware wins over a supplied fallback for naming, independently of compatibility resolution.
    internal FirmwareVersion? NamingBaseFirmwareVersion { get; init; }
    internal bool HasNfcSupportedTag { get; init; }
    internal bool HasNfcSupportedTransport => HasNfcSupportedTag || NfcSupported != DeviceCapabilities.None;

    /// <summary>
    ///     Gets the product name calculated for this metadata observation, or null when neither a nonempty
    ///     reported name nor a naming firmware version is available. This calculation performs no I/O
    ///     and does not establish a device name.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Nonempty <see cref="ReportedName"/> takes precedence for every firmware version. Otherwise naming
    ///         uses Rust's generation, supported-application and supported-transport rules, including legacy
    ///         firmware names, but without a preview designation. Enabled state and NFC restrictions do not
    ///         determine the product name. Missing optional fields can produce a basic name. The result
    ///         is never an empty string. Naming legacy metadata does not make that firmware supported.
    ///     </para>
    ///     <para>
    ///         Publicly initialized metadata uses the same calculation; there is no parser-only source
    ///         eligibility gate. Parsed observations retain their wire firmware and NFC-tag presence.
    ///         Naming prefers reported firmware over a supplied fallback, and only Alpha/Beta qualifiers
    ///         replace that version. Other raw qualifier identifiers have Final naming behavior. This
    ///         can differ from <see cref="FirmwareVersion"/>'s unchanged compatibility policy. For manually
    ///         initialized values without wire provenance, FirmwareVersion supplies the ordinary naming version.
    ///         Known Rust parser/fixup corrections are applied locally for naming without changing the
    ///         observation's reported flags, capability masks, or the SDK's feature-support policy.
    ///     </para>
    ///     <para>
    ///         This result describes this observation, not an already-established device label. It can
    ///         differ from the device's stable name after refresh. A with-copy retains parsed wire
    ///         provenance; changing its compatibility FirmwareVersion does not replace that provenance.
    ///         Treat the result as display text, not identity or a security guarantee, and escape it.
    ///     </para>
    /// </remarks>
    public string? DeviceName => DeviceNameFormatter.Format(this);

    /// <summary>The firmware's three-part version for a final release, otherwise the qualifier's formatted version.</summary>
    public string VersionName => VersionQualifier.Type == VersionQualifierType.Final
        ? FirmwareVersion.ToString()
        : VersionQualifier.ToString();

    /// <summary>Compares every field by value, including the bytes of <see cref="ChallengeResponseTimeout"/>.</summary>
    /// <remarks>
    ///     The compiler-generated record equality compares <see cref="ReadOnlyMemory{T}"/> by storage identity, so equal
    ///     timeout bytes from separate response buffers would compare unequal. Discovery relies on this comparison
    ///     to publish <see cref="DeviceUpdated"/> only when metadata actually changed.
    ///     Equality and hashing read the current timeout bytes; keep their backing storage unchanged while
    ///     comparing values or using a value as a hash-collection key.
    ///     Naming equality uses effective supported-NFC presence and ordinary/resolved naming firmware by value,
    ///     rather than raw provenance storage, a derived name, or a physical object's established label.
    /// </remarks>
    public bool Equals(DeviceInfo other) =>
        IsSky == other.IsSky &&
        IsFips == other.IsFips &&
        FormFactor == other.FormFactor &&
        RawFormFactor == other.RawFormFactor &&
        SerialNumber == other.SerialNumber &&
        IsLocked == other.IsLocked &&
        UsbEnabled == other.UsbEnabled &&
        UsbSupported == other.UsbSupported &&
        NfcEnabled == other.NfcEnabled &&
        NfcSupported == other.NfcSupported &&
        HasNfcSupportedTransport == other.HasNfcSupportedTransport &&
        ResetBlocked == other.ResetBlocked &&
        FipsCapabilities == other.FipsCapabilities &&
        FipsApproved == other.FipsApproved &&
        HasPinComplexity == other.HasPinComplexity &&
        PartNumber == other.PartNumber &&
        string.Equals(ReportedName, other.ReportedName, StringComparison.Ordinal) &&
        IsNfcRestricted == other.IsNfcRestricted &&
        AutoEjectTimeout == other.AutoEjectTimeout &&
        ChallengeResponseTimeout.Span.SequenceEqual(other.ChallengeResponseTimeout.Span) &&
        DeviceFlags == other.DeviceFlags &&
        Equals(FirmwareVersion, other.FirmwareVersion) &&
        Equals(NamingBaseFirmwareVersion ?? FirmwareVersion, other.NamingBaseFirmwareVersion ?? other.FirmwareVersion) &&
        Equals(DeviceNameFormatter.GetNamingFirmwareVersion(this), DeviceNameFormatter.GetNamingFirmwareVersion(other)) &&
        Equals(VersionQualifier, other.VersionQualifier) &&
        Equals(FpsVersion, other.FpsVersion) &&
        Equals(StmVersion, other.StmVersion);

    /// <summary>Hashes every field, including the current contents of <see cref="ChallengeResponseTimeout"/>.</summary>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(IsSky);
        hash.Add(IsFips);
        hash.Add(FormFactor);
        hash.Add(RawFormFactor);
        hash.Add(SerialNumber);
        hash.Add(IsLocked);
        hash.Add(UsbEnabled);
        hash.Add(UsbSupported);
        hash.Add(NfcEnabled);
        hash.Add(NfcSupported);
        hash.Add(HasNfcSupportedTransport);
        hash.Add(ResetBlocked);
        hash.Add(FipsCapabilities);
        hash.Add(FipsApproved);
        hash.Add(HasPinComplexity);
        hash.Add(PartNumber);
        hash.Add(ReportedName, StringComparer.Ordinal);
        hash.Add(IsNfcRestricted);
        hash.Add(AutoEjectTimeout);
        hash.AddBytes(ChallengeResponseTimeout.Span);
        hash.Add(DeviceFlags);
        hash.Add(FirmwareVersion);
        hash.Add(NamingBaseFirmwareVersion ?? FirmwareVersion);
        hash.Add(DeviceNameFormatter.GetNamingFirmwareVersion(this));
        hash.Add(VersionQualifier);
        hash.Add(FpsVersion);
        hash.Add(StmVersion);
        return hash.ToHashCode();
    }

    /// <summary>Decodes device-information TLVs, ignoring unknown tags.</summary>
    /// <remarks>
    ///     Absent optional fields use false, zero, null, or empty-memory defaults. A supplied firmware version takes precedence
    ///     over tag 0x05, but a present firmware field must still have a valid encoding.
    ///     A qualifier whose type differs from <see cref="VersionQualifierType.Final"/> supplies the effective
    ///     firmware version, including an unnamed qualifier type. Naming separately retains reported firmware
    ///     (or the fallback only when absent), and whether supported NFC was reported, even with a zero mask.
    ///     For example, reported 5.7.0 with fallback 5.2.2 has compatibility firmware 5.2.2 but names as 5.7.0.
    ///     The returned timeout memory borrows its input TLV storage; keep that storage alive and unchanged while using the result.
    /// </remarks>
    /// <param name="tlvs">Decoded device-information fields. Unknown tags are ignored; duplicate tags are rejected.</param>
    /// <param name="defaultVersion">Version used in preference to tag 0x05, or null to use that tag.</param>
    /// <returns>The decoded metadata, including a borrowed timeout value when present.</returns>
    /// <exception cref="ArgumentException">The collection contains duplicate tags.</exception>
    /// <exception cref="BadResponseException">A known field is malformed or no firmware version is available.</exception>
    public static DeviceInfo CreateFromTlvs(IReadOnlyCollection<Tlv> tlvs, FirmwareVersion? defaultVersion)
    {
        var tlvDict = tlvs.ToDictionary(tlv => tlv.Tag, tlv => tlv.Value);

        var snBytes = ReadFixedField(tlvDict, TAG_SERIAL_NUMBER, 4);
        int? serialNumber = snBytes.IsEmpty ? null : BinaryPrimitives.ReadInt32BigEndian(snBytes.Span);

        var isLocked = ReadByte(tlvDict, TAG_CONFIG_LOCKED) == 1;
        int formFactorTagData = ReadByte(tlvDict, TAG_FORMFACTOR);
        var isFips = (formFactorTagData & 0x80) != 0;
        var isSky = (formFactorTagData & 0x40) != 0;
        var formFactor = (FormFactor)(formFactorTagData & 0x0F);

        var resetBlocked = ReadCapabilities(tlvDict, TAG_RESET_BLOCKED);
        var usbEnabled = ReadCapabilities(tlvDict, TAG_USB_ENABLED);
        var usbSupported = ReadCapabilities(tlvDict, TAG_USB_SUPPORTED);
        var nfcEnabled = ReadCapabilities(tlvDict, TAG_NFC_ENABLED);
        var nfcSupported = ReadCapabilities(tlvDict, TAG_NFC_SUPPORTED);
        var fipsCapabilities = ReadFipsCapabilities(tlvDict, TAG_FIPS_CAPABLE);
        var fipsApprovedCapabilities = ReadFipsCapabilities(tlvDict, TAG_FIPS_APPROVED);

        var isNfcRestricted = ReadByte(tlvDict, TAG_NFC_RESTRICTED) == 1;
        var hasPinComplexity = ReadByte(tlvDict, TAG_PIN_COMPLEXITY) == 1;

        string? partNumber = null;
        if (tlvDict.TryGetSpan(TAG_PART_NUMBER, out var partNumberBytes))
            partNumber = GetUtf8String(partNumberBytes);

        string? reportedName = null;
        if (tlvDict.TryGetSpan(TAG_NAME, out var reportedNameBytes))
            reportedName = GetUtf8String(reportedNameBytes);

        var autoEjectBytes = ReadFixedField(tlvDict, TAG_AUTO_EJECT_TIMEOUT, 2);
        var autoEjectTimeout = autoEjectBytes.IsEmpty ? (ushort)0 : BinaryPrimitives.ReadUInt16BigEndian(autoEjectBytes.Span);
        var challengeResponseTimeout = ReadFixedField(tlvDict, TAG_CHALLENGE_RESPONSE_TIMEOUT, 1);
        var deviceFlags = (DeviceFlags)ReadByte(tlvDict, TAG_DEVICE_FLAGS);

        var fpsVersion = ReadComponentVersion(tlvDict, TAG_FPS_VERSION);
        var stmVersion = ReadComponentVersion(tlvDict, TAG_STM_VERSION);

        var reportedVersion = ReadFirmwareVersion(tlvDict, TAG_FIRMWARE_VERSION);
        var namingBaseFirmwareVersion = reportedVersion ?? defaultVersion;
        defaultVersion ??= reportedVersion ?? throw new BadResponseException($"Missing device info tag 0x{TAG_FIRMWARE_VERSION:X2}.");
        var (firmwareVersion, versionQualifier) = DetermineFirmwareVersion(tlvDict, defaultVersion);

        return new DeviceInfo
        {
            IsLocked = isLocked,
            SerialNumber = serialNumber,
            FormFactor = formFactor,
            RawFormFactor = (byte)formFactorTagData,
            IsFips = isFips,
            IsSky = isSky,
            ResetBlocked = resetBlocked,
            UsbEnabled = usbEnabled,
            UsbSupported = usbSupported,
            NfcEnabled = nfcEnabled,
            NfcSupported = nfcSupported,
            FipsCapabilities = fipsCapabilities,
            FipsApproved = fipsApprovedCapabilities,
            HasPinComplexity = hasPinComplexity,
            PartNumber = partNumber,
            ReportedName = reportedName,
            IsNfcRestricted = isNfcRestricted,
            AutoEjectTimeout = autoEjectTimeout,
            ChallengeResponseTimeout = challengeResponseTimeout,
            DeviceFlags = deviceFlags,
            FirmwareVersion = firmwareVersion,
            NamingBaseFirmwareVersion = namingBaseFirmwareVersion,
            HasNfcSupportedTag = tlvDict.ContainsKey(TAG_NFC_SUPPORTED),
            VersionQualifier = versionQualifier,
            FpsVersion = fpsVersion,
            StmVersion = stmVersion
        };
    }

    // Fixed widths follow the YubiKey configuration reference (serial/version/timeout/scalars).
    // Absence is not a malformed value: older firmware and non-NFC devices omit optional metadata.
    private static ReadOnlyMemory<byte> ReadFixedField(
        IDictionary<int, ReadOnlyMemory<byte>> data, int tag, int expectedLength)
    {
        if (!data.TryGetValue(tag, out var value))
            return default;
        if (value.Length != expectedLength)
            throw new BadResponseException($"Invalid device info tag 0x{tag:X2} length {value.Length}; expected {expectedLength}.");
        return value;
    }

    private static byte ReadByte(IDictionary<int, ReadOnlyMemory<byte>> data, int tag)
    {
        var value = ReadFixedField(data, tag, 1);
        return value.IsEmpty ? (byte)0 : value.Span[0];
    }

    private static FirmwareVersion? ReadFirmwareVersion(IDictionary<int, ReadOnlyMemory<byte>> data, int tag)
    {
        var value = ReadFixedField(data, tag, 3);
        return value.IsEmpty ? null : FirmwareVersion.FromBytes(value.Span);
    }

    private static FirmwareVersion? ReadComponentVersion(IDictionary<int, ReadOnlyMemory<byte>> data, int tag)
    {
        var version = ReadFirmwareVersion(data, tag);
        return version is { Major: 0, Minor: 0, Patch: 0 } ? null : version;
    }

    private static DeviceCapabilities ReadCapabilities(IDictionary<int, ReadOnlyMemory<byte>> data, int tag)
    {
        if (!data.TryGetValue(tag, out var value))
            return DeviceCapabilities.None;
        // Accept nonempty fields here; CapabilityMapper.FromApp determines which bytes are interpreted.
        if (value.IsEmpty)
            throw new BadResponseException($"Invalid device info tag 0x{tag:X2} length 0; expected a capability value.");
        return CapabilityMapper.FromApp(value);
    }

    private static DeviceCapabilities ReadFipsCapabilities(IDictionary<int, ReadOnlyMemory<byte>> data, int tag)
    {
        if (!data.TryGetValue(tag, out var value))
            return DeviceCapabilities.None;
        if (value.Length is not (1 or 2))
            throw new BadResponseException($"Invalid device info tag 0x{tag:X2} length {value.Length}; expected 1 or 2 bytes.");
        return CapabilityMapper.FromFips(value);
    }

    private static (FirmwareVersion, VersionQualifier) DetermineFirmwareVersion(
        Dictionary<int, ReadOnlyMemory<byte>> dict,
        FirmwareVersion defaultFirmwareVersion)
    {
        if (!dict.TryGetValue(TAG_VERSION_QUALIFIER, out var versionQualifierBytes))
            return (defaultFirmwareVersion,
                new VersionQualifier(defaultFirmwareVersion, VersionQualifierType.Final, 0));

        const byte tagVersion = 0x01;
        const byte tagType = 0x02;
        const byte tagIteration = 0x03;

        IDictionary<int, ReadOnlyMemory<byte>> data;
        try
        {
            // The container is extensible. Validate its children, not the original 14-byte total.
            data = TlvHelper.DecodeDictionary(versionQualifierBytes.Span);
        }
        catch (ArgumentException)
        {
            throw new BadResponseException($"Invalid device info tag 0x{TAG_VERSION_QUALIFIER:X2} length {versionQualifierBytes.Length}; malformed qualifier TLVs.");
        }

        if (versionQualifierBytes.IsEmpty)
            throw new BadResponseException($"Invalid device info tag 0x{TAG_VERSION_QUALIFIER:X2} length 0; expected qualifier TLVs.");
        if (!data.ContainsKey(tagVersion))
            throw new BadResponseException($"Missing version qualifier tag 0x{tagVersion:X2}.");
        if (!data.ContainsKey(tagType))
            throw new BadResponseException($"Missing version qualifier tag 0x{tagType:X2}.");
        if (!data.TryGetValue(tagIteration, out var iterationBytes))
            throw new BadResponseException($"Missing version qualifier tag 0x{tagIteration:X2}.");

        var qualifierVersion = ReadFirmwareVersion(data, tagVersion)
            ?? throw new BadResponseException($"Missing version qualifier tag 0x{tagVersion:X2}.");
        var versionType = (VersionQualifierType)ReadByte(data, tagType);
        long iteration = ReadQualifierIteration(iterationBytes.Span, tagIteration);

        var versionQualifier = new VersionQualifier(
            qualifierVersion,
            versionType,
            iteration);

        var isFinalVersion = versionQualifier.Type == VersionQualifierType.Final;
        var finalVersion = isFinalVersion
            ? defaultFirmwareVersion
            : versionQualifier.FirmwareVersion;

        return (finalVersion, versionQualifier);
    }

    private static uint ReadQualifierIteration(ReadOnlySpan<byte> value, int tag)
    {
        if (value.IsEmpty)
            throw new BadResponseException($"Invalid version qualifier tag 0x{tag:X2} length 0; expected an iteration value.");

        // Accept leading-zero extensions while retaining VersionQualifier's unsigned 32-bit numeric range.
        uint iteration = 0;
        foreach (var b in value)
        {
            if (iteration > (uint.MaxValue >> 8))
                throw new BadResponseException($"Invalid version qualifier tag 0x{tag:X2} length {value.Length}; iteration exceeds the supported numeric range.");
            iteration = (iteration << 8) | b;
        }
        return iteration;
    }

    private static string? GetUtf8String(ReadOnlySpan<byte> valueSpan)
    {
        if (valueSpan.Length == 0) return null;
        try
        {
            // .NET defaults to decode without error detection, this is to detect an error in the decoding when
            // invalid bytes are found and allows us to return null, similar to the other YubiKey SDKs.
            var encoding = new UTF8Encoding(false, true);
            return encoding.GetString(valueSpan);
        }
        catch (DecoderFallbackException)
        {
            // Treat invalid optional text as absent, as the other SDKs do.
            return null;
        }
    }
}

internal static class CapabilityMapper
{
    private static readonly (int Bit, DeviceCapabilities Cap)[] FipsMapping =
    [
        (0x01, DeviceCapabilities.Fido2),
        (0x02, DeviceCapabilities.Piv),
        (0x04, DeviceCapabilities.OpenPgp),
        (0x08, DeviceCapabilities.Oath),
        (0x10, DeviceCapabilities.HsmAuth)
    ];

    public static DeviceCapabilities FromFips(ReadOnlyMemory<byte> value)
    {
        if (value.IsEmpty)
            return DeviceCapabilities.None;

        int fips = value.Length == 1 ? value.Span[0] : BinaryPrimitives.ReadUInt16BigEndian(value.Span);
        DeviceCapabilities capabilities = 0;

        foreach (var (bit, cap) in FipsMapping)
            if ((fips & bit) != 0)
                capabilities |= cap;

        return capabilities;
    }

    public static DeviceCapabilities FromApp(ReadOnlyMemory<byte> appData)
    {
        if (appData.IsEmpty) return DeviceCapabilities.None;

        return appData.Length == 1
            ? (DeviceCapabilities)appData.Span[0]
            : (DeviceCapabilities)BinaryPrimitives.ReadUInt16BigEndian(appData.Span);
    }
}