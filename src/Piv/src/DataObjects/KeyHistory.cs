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

using System.Text;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Piv.DataObjects;

/// <summary>
/// Typed representation of the Key History object (<see cref="DataObject.KeyHistory"/>).
/// </summary>
/// <remarks>
/// Callers maintain this record of retired key-management keys and their certificate locations.
/// This fixed provisioning model follows the count and F3 rules of SP 800-73-4 Part 1 §3.3.3.
/// Inspect broader valid layouts through IPivSession.GetObjectAsync. Encode returns a new nonsecret buffer.
/// </remarks>
public readonly record struct KeyHistory
{
    private const int MaximumUrlLength = 118;
    private const int OnCardTag = 0xC1;
    private const int OffCardTag = 0xC2;
    private const int UrlTag = 0xF3;
    private const int UnusedTag = 0xFE;

    private readonly bool _hasValue;

    private KeyHistory(byte onCardCertificates, byte offCardCertificates, Uri? offCardCertificateUrl)
    {
        OnCardCertificates = onCardCertificates;
        OffCardCertificates = offCardCertificates;
        OffCardCertificateUrl = offCardCertificateUrl;
        _hasValue = true;
    }

    /// <summary>Gets an empty <see cref="KeyHistory"/>, representing no Key History stored on the YubiKey.</summary>
    public static KeyHistory Empty { get; } = default;

    /// <summary>Gets whether this instance represents no Key History on the YubiKey.</summary>
    public bool IsEmpty => !_hasValue;

    /// <summary>Gets the recorded number of retired key-management keys with on-card certificates.</summary>
    public byte OnCardCertificates { get; }

    /// <summary>Gets the recorded number of retired key-management keys with off-card certificates.</summary>
    public byte OffCardCertificates { get; }

    /// <summary>Gets the URL where off-card certificates can be found, or <see langword="null"/> if none.</summary>
    public Uri? OffCardCertificateUrl { get; }

    /// <summary>
    /// Creates a new <see cref="KeyHistory"/> with the given field values.
    /// </summary>
    /// <param name="onCardCertificates">The number of keys with on-card certificates.</param>
    /// <param name="offCardCertificates">The number of keys with off-card certificates.</param>
    /// <param name="offCardCertificateUrl">The off-card certificate URL, or <see langword="null"/>.</param>
    /// <exception cref="ArgumentException">
    /// The counts exceed 20 in total, the required URL is missing, a URL is supplied for two zero
    /// counts, or the URL does not match the profile's HTTP DNS-name and ASCII hexadecimal hash format.
    /// </exception>
    public static KeyHistory Create(byte onCardCertificates, byte offCardCertificates, Uri? offCardCertificateUrl = null)
    {
        if (onCardCertificates + offCardCertificates > 20)
            throw new ArgumentException("Key History can describe at most 20 retired keys.", nameof(offCardCertificates));
        if (offCardCertificateUrl is null ? offCardCertificates > 0
            : onCardCertificates + offCardCertificates == 0 || !IsProfileUrl(offCardCertificateUrl))
            throw new ArgumentException("Key History requires the profile's HTTP DNS-name and SHA-256 URL for off-card certificates, and no URL when both counts are zero.",
                nameof(offCardCertificateUrl));

        return new KeyHistory(onCardCertificates, offCardCertificates, offCardCertificateUrl);
    }

    private static bool IsProfileUrl(Uri url)
    {
        if (!url.IsAbsoluteUri || url.Scheme != Uri.UriSchemeHttp || url.HostNameType != UriHostNameType.Dns)
            return false;

        string text = url.OriginalString;
        string prefix = $"http://{url.Host}/";
        return text.Length <= MaximumUrlLength && text.Length == prefix.Length + 64
            && text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && IsAsciiDnsName(text.AsSpan(7, url.Host.Length))
            && text.AsSpan(prefix.Length).IndexOfAnyExcept("0123456789abcdefABCDEF") == -1;
    }

    private static bool IsAsciiDnsName(ReadOnlySpan<char> host)
    {
        // A single terminal dot denotes the DNS root; leave it in the encoded URL.
        if (host.EndsWith("."))
            host = host[..^1];

        foreach (var range in host.Split('.'))
        {
            var label = host[range];
            if (label.Length is 0 or > 63 || label[0] == '-' || label[^1] == '-')
                return false;
            foreach (char character in label)
            {
                if (!char.IsAsciiLetterOrDigit(character) && character != '-')
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Encodes this instance as the inner content of the Key History object, matching the bytes
    /// returned by <see cref="IPivSession.GetObjectAsync"/> and expected by
    /// <see cref="IPivSession.PutObjectAsync"/> (i.e. without the outer <c>0x53</c> wrapper).
    /// </summary>
    public ReadOnlyMemory<byte> Encode()
    {
        if (IsEmpty)
        {
            return ReadOnlyMemory<byte>.Empty;
        }

        using var writer = new TlvWriter();
        Encode(writer);
        return writer.Encode();
    }

    /// <summary>Writes the inner content of the Key History object; writes nothing when this instance is empty.</summary>
    internal void Encode(TlvWriter writer)
    {
        if (IsEmpty)
        {
            return;
        }

        writer.Write(OnCardTag, [OnCardCertificates]);
        writer.Write(OffCardTag, [OffCardCertificates]);
        if (OffCardCertificateUrl is { } url)
        {
            writer.Write(UrlTag, Encoding.ASCII.GetBytes(url.OriginalString));
        }

        writer.Write(UnusedTag, []);
    }

    /// <summary>
    /// Attempts to decode the inner content of the Key History object (as returned by
    /// <see cref="IPivSession.GetObjectAsync"/>) into a <see cref="KeyHistory"/>.
    /// </summary>
    /// <param name="encodedData">The object data, without the outer <c>0x53</c> wrapper.</param>
    /// <param name="value">The decoded value on success, or <see cref="Empty"/> on failure.</param>
    /// <returns><see langword="true"/> if decoding succeeded; otherwise <see langword="false"/>.</returns>
    public static bool TryDecode(ReadOnlyMemory<byte> encodedData, out KeyHistory value)
    {
        try
        {
            value = Decode(encodedData.Span);
            return true;
        }
        catch (BadResponseException)
        {
            value = Empty;
            return false;
        }
    }

    /// <summary>
    /// Decodes the inner content of the Key History object. Empty data decodes to <see cref="Empty"/>.
    /// </summary>
    /// <exception cref="BadResponseException">
    /// The data is not C1, C2, an optional F3 and FE, in that order with nothing after them, or the values do not
    /// follow the provisioning profile that <see cref="Create"/> checks.
    /// </exception>
    internal static KeyHistory Decode(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return Empty;
        }

        byte onCard;
        byte offCard;
        string? urlText;
        try
        {
            var reader = new TlvReader(data);
            onCard = ReadCount(ref reader, OnCardTag);
            offCard = ReadCount(ref reader, OffCardTag);
            urlText = ReadUrlThenUnused(ref reader);
            reader.ThrowIfNotEmpty();
        }
        catch (FormatException ex)
        {
            throw new BadResponseException("The Key History object is not valid BER-TLV or has fields out of order.", ex);
        }

        try
        {
            return Create(onCard, offCard, urlText is null ? null : new Uri(urlText));
        }
        catch (Exception ex) when (ex is ArgumentException or UriFormatException)
        {
            throw new BadResponseException("The Key History object does not follow the provisioning profile.", ex);
        }
    }

    // Reads an optional F3 URL followed by an empty FE.
    private static string? ReadUrlThenUnused(ref TlvReader reader)
    {
        if (!reader.TryRead(out var element))
        {
            throw new BadResponseException($"The Key History object does not have tag 0x{UnusedTag:X2}.");
        }

        if (element.Tag != UrlTag)
        {
            return element.Tag == UnusedTag && element.Value.IsEmpty
                ? null
                : throw new BadResponseException($"The Key History object has tag 0x{element.Tag:X2} where an empty tag 0x{UnusedTag:X2} was expected.");
        }

        if (element.Value.Length is 0 or > MaximumUrlLength)
        {
            throw new BadResponseException($"The Key History object has a tag 0x{UrlTag:X2} value of unsupported length.");
        }

        string urlText = Encoding.UTF8.GetString(element.Value);
        if (!reader.ReadValue(UnusedTag).IsEmpty)
        {
            throw new BadResponseException($"The Key History object has a value for tag 0x{UnusedTag:X2}.");
        }

        return urlText;
    }

    private static byte ReadCount(ref TlvReader reader, int tag)
    {
        ReadOnlySpan<byte> value = reader.ReadValue(tag);
        return value.Length == 1
            ? value[0]
            : throw new BadResponseException($"The Key History object has a tag 0x{tag:X2} value that is not one byte.");
    }
}