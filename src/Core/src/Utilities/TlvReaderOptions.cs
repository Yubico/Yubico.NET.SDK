// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

namespace Yubico.YubiKit.Core.Utilities;

/// <summary>Options for a <see cref="TlvReader"/>.</summary>
public readonly struct TlvReaderOptions
{
    /// <summary>
    ///     Gets a value that indicates whether <see cref="TlvReader.GetValue(int)"/> and
    ///     <see cref="TlvReader.TryGetValue(int, out ReadOnlySpan{byte})"/> accept a tag that occurs more than once.
    /// </summary>
    /// <value>
    ///     <see langword="false"/> (the default) to throw <see cref="BadResponseException"/> when the requested tag
    ///     occurs more than once; <see langword="true"/> to return the value of its last occurrence.
    /// </value>
    /// <remarks>
    ///     This option affects lookups by tag only. <see cref="TlvReader.TryRead(out TlvElement)"/> and
    ///     <see cref="TlvReader.ReadValue(int)"/> always return repeated tags.
    /// </remarks>
    public bool AllowDuplicateTags { get; init; }
}