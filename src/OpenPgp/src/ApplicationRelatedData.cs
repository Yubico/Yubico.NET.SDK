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

using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.OpenPgp;

/// <summary>
///     Parsed Application Related Data (DO 0x6E) -- the top-level card state returned after SELECT.
/// </summary>
/// <remarks>
///     The 0x6E TLV contains:
///     <list type="bullet">
///         <item>0x4F -- Application Identifier (AID)</item>
///         <item>0x5F52 -- Historical Bytes</item>
///         <item>0x7F66 -- Extended Length Info (optional)</item>
///         <item>0x7F74 -- General Feature Management (optional)</item>
///         <item>0x73 -- Discretionary Data Objects (algorithm attrs, PIN status, etc.)</item>
///     </list>
///     Required capability and ordinary-slot algorithm fields must parse successfully; optional unmodeled
///     fields are omitted. Use session raw data access when a complete response is needed for inspection.
/// </remarks>
public sealed class ApplicationRelatedData
{
    /// <summary>
    ///     The parsed Application Identifier.
    /// </summary>
    public OpenPgpAid Aid { get; init; } = null!;

    /// <summary>
    ///     Historical bytes from ATR.
    /// </summary>
    public ReadOnlyMemory<byte> HistoricalBytes { get; init; }

    /// <summary>The complete encoded application-related data, including any unmodeled objects.</summary>
    public ReadOnlyMemory<byte> Raw { get; private init; }

    /// <summary>
    ///     Extended length information (maximum APDU sizes). Null if not supported.
    /// </summary>
    public ExtendedLengthInfo? ExtendedLengthInfo { get; init; }

    /// <summary>
    ///     General feature management flags. Null if not reported.
    /// </summary>
    public GeneralFeatureManagement? GeneralFeatures { get; init; }

    /// <summary>
    ///     Discretionary data objects containing algorithm attributes, PIN status, fingerprints, etc.
    /// </summary>
    public DiscretionaryDataObjects Discretionary { get; init; } = null!;

    /// <summary>
    ///     Parses Application Related Data from the raw TLV response of GET DATA(0x6E).
    /// </summary>
    /// <param name="encoded">The full TLV-encoded 0x6E response including the outer tag.</param>
    /// <remarks>
    ///     When a data object occurs more than once, the last occurrence is used. Unknown data objects are ignored.
    /// </remarks>
    /// <exception cref="BadResponseException">
    ///     The data is not exactly one 0x6E element, a TLV is malformed, a required data object is missing, or a
    ///     modeled field is malformed. For a malformed field, the inner exception describes it.
    /// </exception>
    public static ApplicationRelatedData Parse(ReadOnlySpan<byte> encoded)
    {
        try
        {
            return ParseElements(encoded);
        }
        catch (FormatException ex)
        {
            throw new BadResponseException("The OpenPGP application related data is malformed or lacks a required data object.", ex);
        }
    }

    private static ApplicationRelatedData ParseElements(ReadOnlySpan<byte> encoded)
    {
        var lastWins = new TlvReaderOptions { AllowDuplicateTags = true };

        var envelope = new TlvReader(encoded);
        var outerValue = envelope.ReadValue((int)DataObject.ApplicationRelatedData);
        envelope.ThrowIfNotEmpty();

        var outer = new TlvReader(outerValue, lastWins);

        ExtendedLengthInfo? extLenInfo = null;
        if (outer.TryGetValue((int)DataObject.ExtendedLengthInfo, out var extLenData))
        {
            extLenInfo = ExtendedLengthInfo.Parse(extLenData);
        }

        GeneralFeatureManagement? generalFeatures = null;
        if (outer.TryGetValue((int)DataObject.GeneralFeatureManagement, out var gfmData))
        {
            // GFM contains a nested TLV with tag 0x81, the first byte of which is the flags
            var gfm = new TlvReader(gfmData, lastWins);
            if (gfm.TryGetValue(0x81, out var gfmValue) && !gfmValue.IsEmpty)
            {
                generalFeatures = (GeneralFeatureManagement)gfmValue[0];
            }
        }

        // Older keys put the discretionary data objects straight into 0x6E instead of 0x73.
        var discretionaryBytes = outer.TryGetValue((int)DataObject.DiscretionaryDataObjects, out var discData)
            ? discData
            : outerValue;

        return new ApplicationRelatedData
        {
            Raw = encoded.ToArray(),
            Aid = ParseAid(outer.GetValue((int)DataObject.Aid)),
            HistoricalBytes = outer.TryGetValue((int)DataObject.HistoricalBytes, out var hb)
                ? hb.ToArray()
                : ReadOnlyMemory<byte>.Empty,
            ExtendedLengthInfo = extLenInfo,
            GeneralFeatures = generalFeatures,
            Discretionary = DiscretionaryDataObjects.Parse(discretionaryBytes),
        };
    }

    private static OpenPgpAid ParseAid(ReadOnlySpan<byte> encoded)
    {
        try
        {
            return OpenPgpAid.Parse(encoded);
        }
        catch (ArgumentException ex)
        {
            throw new BadResponseException("The OpenPGP application identifier is malformed.", ex);
        }
    }
}