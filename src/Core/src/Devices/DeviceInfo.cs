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
///     <see cref="ChallengeResponseTimeout"/> keeps the memory it was given; copying this struct shares that memory.
///     Decoded values hold their own copy of the timeout byte.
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
    /// <summary>The product name the device reports, or null when it reports none.</summary>
    /// <remarks>
    ///     Not every key reports a name. To get a name to display for any key, use
    ///     <see cref="Yubico.YubiKit.Core.Abstractions.IYubiKey.Name"/>.
    /// </remarks>
    public string? Name { get; init; }
    /// <summary>Whether the NFC-restriction field equals 1; false when absent.</summary>
    public required bool IsNfcRestricted { get; init; }
    /// <summary>The CCID inactivity timeout in seconds, decoded from two big-endian bytes; zero when absent.</summary>
    /// <remarks>The timeout is meaningful with <see cref="DeviceFlags.TouchEject"/> enabled.</remarks>
    public required ushort AutoEjectTimeout { get; init; }
    /// <summary>The OTP challenge-response timeout as one byte containing seconds, or empty memory when absent.</summary>
    /// <remarks>
    ///     Decoding copies the byte from the response. Memory set by the caller is shared, not copied; keep it
    ///     unchanged while using this value. The hardware default of 15 seconds
    ///     is distinct from the decoder's empty-memory default for an omitted field.
    /// </remarks>
    public required ReadOnlyMemory<byte> ChallengeResponseTimeout { get; init; }
    /// <summary>The reported device-wide configuration flags, or <see cref="DeviceFlags.None"/> when absent.</summary>
    public required DeviceFlags DeviceFlags { get; init; }
    /// <summary>The firmware version the SDK uses to check which features the key supports.</summary>
    /// <remarks>
    ///     On keys whose release qualifier is not final, such as alpha and beta keys, this is the version from the
    ///     qualifier, because their regular version field can hold a placeholder. On other keys it is the version the
    ///     key reports, unless a caller supplied a different version when decoding the device information, in which
    ///     case that version is used.
    /// </remarks>
    public required FirmwareVersion FirmwareVersion { get; init; }
    /// <summary>The decoded release qualifier, or a final qualifier with iteration zero for the effective default version.</summary>
    public required VersionQualifier VersionQualifier { get; init; }
    /// <summary>The reported FPS component version, or null when absent or 0.0.0.</summary>
    public FirmwareVersion? FpsVersion { get; init; }
    /// <summary>The reported STM component version, or null when absent or 0.0.0.</summary>
    public FirmwareVersion? StmVersion { get; init; }

    // Inputs that only naming uses. NamingBaseFirmwareVersion is the reported tag 0x05 version (the default
    // version only when that tag is absent). A present NFC-supported tag counts as NFC support, even when zero.
    internal FirmwareVersion? NamingBaseFirmwareVersion { get; init; }
    internal bool HasNfcSupportedTag { get; init; }
    internal bool HasNfcSupportedTransport => HasNfcSupportedTag || NfcSupported != DeviceCapabilities.None;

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
    ///     Values that compare equal give the same calculated product name in
    ///     <see cref="Yubico.YubiKit.Core.Abstractions.IYubiKey.Name"/>.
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
        string.Equals(Name, other.Name, StringComparison.Ordinal) &&
        IsNfcRestricted == other.IsNfcRestricted &&
        AutoEjectTimeout == other.AutoEjectTimeout &&
        ChallengeResponseTimeout.Span.SequenceEqual(other.ChallengeResponseTimeout.Span) &&
        DeviceFlags == other.DeviceFlags &&
        Equals(FirmwareVersion, other.FirmwareVersion) &&
        Equals(NamingBaseFirmwareVersion ?? FirmwareVersion, other.NamingBaseFirmwareVersion ?? other.FirmwareVersion) &&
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
        hash.Add(Name, StringComparer.Ordinal);
        hash.Add(IsNfcRestricted);
        hash.Add(AutoEjectTimeout);
        hash.AddBytes(ChallengeResponseTimeout.Span);
        hash.Add(DeviceFlags);
        hash.Add(FirmwareVersion);
        hash.Add(NamingBaseFirmwareVersion ?? FirmwareVersion);
        hash.Add(VersionQualifier);
        hash.Add(FpsVersion);
        hash.Add(StmVersion);
        return hash.ToHashCode();
    }

    /// <summary>Decodes device-information TLVs, ignoring unknown tags.</summary>
    /// <remarks>
    ///     Encodes the collection and decodes it with <see cref="Decode"/>, whose rules apply.
    /// </remarks>
    /// <param name="tlvs">Decoded device-information fields. Unknown tags are ignored; duplicate tags are rejected.</param>
    /// <param name="defaultVersion">Version used in preference to tag 0x05, or null to use that tag.</param>
    /// <returns>The decoded metadata.</returns>
    /// <exception cref="ArgumentException">The collection contains duplicate tags.</exception>
    /// <exception cref="BadResponseException">A known field is malformed or no firmware version is available.</exception>
    internal static DeviceInfo CreateFromTlvs(IReadOnlyCollection<Tlv> tlvs, FirmwareVersion? defaultVersion)
    {
        var tags = new HashSet<int>();
        using var writer = new TlvWriter();
        foreach (var tlv in tlvs)
        {
            if (!tags.Add(tlv.Tag))
                throw new ArgumentException($"Duplicate device info tag 0x{tlv.Tag:X2}.", nameof(tlvs));
            writer.Write(tlv.Tag, tlv.Value.Span);
        }

        return Decode(writer.WrittenSpan, defaultVersion);
    }

    /// <summary>Decodes the device-information fields of every page, ignoring unknown tags.</summary>
    /// <remarks>
    ///     Absent optional fields use false, zero, null, or empty-memory defaults. A supplied firmware version takes precedence
    ///     over tag 0x05, but a present firmware field must still have a valid encoding.
    ///     A qualifier whose type differs from <see cref="VersionQualifierType.Final"/> supplies the effective
    ///     firmware version, including an unnamed qualifier type.
    ///     The result copies every value it keeps; <paramref name="data"/> can be cleared or reused after this method returns.
    /// </remarks>
    /// <param name="data">
    ///     The fields of all pages, concatenated, without each page's length byte and without the more-data tag 0x10.
    /// </param>
    /// <param name="defaultVersion">Version used in preference to tag 0x05, or null to use that tag.</param>
    /// <returns>The decoded metadata.</returns>
    /// <exception cref="BadResponseException">
    ///     The data is malformed, a known field occurs more than once or is malformed, or no firmware version is available.
    /// </exception>
    internal static DeviceInfo Decode(ReadOnlySpan<byte> data, FirmwareVersion? defaultVersion)
    {
        var reader = new TlvReader(data);

        int? serialNumber = TryReadFixedField(reader, TAG_SERIAL_NUMBER, 4, out var snBytes)
            ? BinaryPrimitives.ReadInt32BigEndian(snBytes)
            : null;

        var isLocked = ReadByte(reader, TAG_CONFIG_LOCKED) == 1;
        int formFactorTagData = ReadByte(reader, TAG_FORMFACTOR);
        var isFips = (formFactorTagData & 0x80) != 0;
        var isSky = (formFactorTagData & 0x40) != 0;
        var formFactor = (FormFactor)(formFactorTagData & 0x0F);

        var resetBlocked = ReadCapabilities(reader, TAG_RESET_BLOCKED);
        var usbEnabled = ReadCapabilities(reader, TAG_USB_ENABLED);
        var usbSupported = ReadCapabilities(reader, TAG_USB_SUPPORTED);
        var nfcEnabled = ReadCapabilities(reader, TAG_NFC_ENABLED);
        var nfcSupported = ReadCapabilities(reader, TAG_NFC_SUPPORTED);
        var fipsCapabilities = ReadFipsCapabilities(reader, TAG_FIPS_CAPABLE);
        var fipsApprovedCapabilities = ReadFipsCapabilities(reader, TAG_FIPS_APPROVED);

        var isNfcRestricted = ReadByte(reader, TAG_NFC_RESTRICTED) == 1;
        var hasPinComplexity = ReadByte(reader, TAG_PIN_COMPLEXITY) == 1;

        var partNumber = reader.TryGetValue(TAG_PART_NUMBER, out var partNumberBytes)
            ? GetUtf8String(partNumberBytes)
            : null;

        var name = reader.TryGetValue(TAG_NAME, out var nameBytes)
            ? GetUtf8String(nameBytes)
            : null;

        var autoEjectTimeout = TryReadFixedField(reader, TAG_AUTO_EJECT_TIMEOUT, 2, out var autoEjectBytes)
            ? BinaryPrimitives.ReadUInt16BigEndian(autoEjectBytes)
            : (ushort)0;
        ReadOnlyMemory<byte> challengeResponseTimeout =
            TryReadFixedField(reader, TAG_CHALLENGE_RESPONSE_TIMEOUT, 1, out var timeoutBytes)
                ? timeoutBytes.ToArray()
                : default;
        var deviceFlags = (DeviceFlags)ReadByte(reader, TAG_DEVICE_FLAGS);

        var fpsVersion = ReadComponentVersion(reader, TAG_FPS_VERSION);
        var stmVersion = ReadComponentVersion(reader, TAG_STM_VERSION);

        var reportedVersion = ReadFirmwareVersion(reader, TAG_FIRMWARE_VERSION);
        var namingBaseFirmwareVersion = reportedVersion ?? defaultVersion;
        defaultVersion ??= reportedVersion ?? throw new BadResponseException($"Missing device info tag 0x{TAG_FIRMWARE_VERSION:X2}.");
        var (firmwareVersion, versionQualifier) = DetermineFirmwareVersion(reader, defaultVersion);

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
            Name = name,
            IsNfcRestricted = isNfcRestricted,
            AutoEjectTimeout = autoEjectTimeout,
            ChallengeResponseTimeout = challengeResponseTimeout,
            DeviceFlags = deviceFlags,
            FirmwareVersion = firmwareVersion,
            NamingBaseFirmwareVersion = namingBaseFirmwareVersion,
            HasNfcSupportedTag = reader.TryGetValue(TAG_NFC_SUPPORTED, out _),
            VersionQualifier = versionQualifier,
            FpsVersion = fpsVersion,
            StmVersion = stmVersion
        };
    }

    // Fixed widths follow the YubiKey configuration reference (serial/version/timeout/scalars).
    // Absence is not a malformed value: older firmware and non-NFC devices omit optional metadata.
    private static bool TryReadFixedField(in TlvReader reader, int tag, int expectedLength, out ReadOnlySpan<byte> value)
    {
        if (!reader.TryGetValue(tag, out value))
            return false;
        if (value.Length != expectedLength)
            throw new BadResponseException($"Invalid device info tag 0x{tag:X2} length {value.Length}; expected {expectedLength}.");
        return true;
    }

    private static byte ReadByte(in TlvReader reader, int tag) =>
        TryReadFixedField(reader, tag, 1, out var value) ? value[0] : (byte)0;

    private static FirmwareVersion? ReadFirmwareVersion(in TlvReader reader, int tag) =>
        TryReadFixedField(reader, tag, 3, out var value) ? FirmwareVersion.FromBytes(value) : null;

    private static FirmwareVersion? ReadComponentVersion(in TlvReader reader, int tag)
    {
        var version = ReadFirmwareVersion(reader, tag);
        return version is { Major: 0, Minor: 0, Patch: 0 } ? null : version;
    }

    private static DeviceCapabilities ReadCapabilities(in TlvReader reader, int tag)
    {
        if (!reader.TryGetValue(tag, out var value))
            return DeviceCapabilities.None;
        // Accept nonempty fields here; CapabilityMapper.FromApp determines which bytes are interpreted.
        if (value.IsEmpty)
            throw new BadResponseException($"Invalid device info tag 0x{tag:X2} length 0; expected a capability value.");
        return CapabilityMapper.FromApp(value);
    }

    private static DeviceCapabilities ReadFipsCapabilities(in TlvReader reader, int tag)
    {
        if (!reader.TryGetValue(tag, out var value))
            return DeviceCapabilities.None;
        if (value.Length is not (1 or 2))
            throw new BadResponseException($"Invalid device info tag 0x{tag:X2} length {value.Length}; expected 1 or 2 bytes.");
        return CapabilityMapper.FromFips(value);
    }

    private static (FirmwareVersion, VersionQualifier) DetermineFirmwareVersion(
        in TlvReader reader,
        FirmwareVersion defaultFirmwareVersion)
    {
        if (!reader.TryGetValue(TAG_VERSION_QUALIFIER, out var versionQualifierBytes))
            return (defaultFirmwareVersion,
                new VersionQualifier(defaultFirmwareVersion, VersionQualifierType.Final, 0));

        const byte tagVersion = 0x01;
        const byte tagType = 0x02;
        const byte tagIteration = 0x03;

        // The container is extensible. Validate its children, not the original 14-byte total.
        // Repeated children are accepted; the last one wins.
        var qualifier = new TlvReader(versionQualifierBytes, new TlvReaderOptions { AllowDuplicateTags = true });
        try
        {
            while (qualifier.TryRead(out _))
            {
            }
        }
        catch (BadResponseException ex)
        {
            throw new BadResponseException($"Invalid device info tag 0x{TAG_VERSION_QUALIFIER:X2} length {versionQualifierBytes.Length}; malformed qualifier TLVs.", ex);
        }

        if (versionQualifierBytes.IsEmpty)
            throw new BadResponseException($"Invalid device info tag 0x{TAG_VERSION_QUALIFIER:X2} length 0; expected qualifier TLVs.");
        if (!qualifier.TryGetValue(tagVersion, out _))
            throw new BadResponseException($"Missing version qualifier tag 0x{tagVersion:X2}.");
        if (!qualifier.TryGetValue(tagType, out _))
            throw new BadResponseException($"Missing version qualifier tag 0x{tagType:X2}.");
        if (!qualifier.TryGetValue(tagIteration, out var iterationBytes))
            throw new BadResponseException($"Missing version qualifier tag 0x{tagIteration:X2}.");

        var qualifierVersion = ReadFirmwareVersion(qualifier, tagVersion)
            ?? throw new BadResponseException($"Missing version qualifier tag 0x{tagVersion:X2}.");
        var versionType = (VersionQualifierType)ReadByte(qualifier, tagType);
        long iteration = ReadQualifierIteration(iterationBytes, tagIteration);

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

    public static DeviceCapabilities FromFips(ReadOnlySpan<byte> value)
    {
        if (value.IsEmpty)
            return DeviceCapabilities.None;

        int fips = value.Length == 1 ? value[0] : BinaryPrimitives.ReadUInt16BigEndian(value);
        DeviceCapabilities capabilities = 0;

        foreach (var (bit, cap) in FipsMapping)
            if ((fips & bit) != 0)
                capabilities |= cap;

        return capabilities;
    }

    public static DeviceCapabilities FromApp(ReadOnlySpan<byte> appData)
    {
        if (appData.IsEmpty) return DeviceCapabilities.None;

        return appData.Length == 1
            ? (DeviceCapabilities)appData[0]
            : (DeviceCapabilities)BinaryPrimitives.ReadUInt16BigEndian(appData);
    }
}