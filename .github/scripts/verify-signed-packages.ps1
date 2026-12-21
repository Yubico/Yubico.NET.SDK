# Copyright 2026 Yubico AB
#
# Licensed under the Apache License, Version 2.0 (the "License");
# you may not use this file except in compliance with the License.
# You may obtain a copy of the License at
#
#     http://www.apache.org/licenses/LICENSE-2.0
#
# Unless required by applicable law or agreed to in writing, software
# distributed under the License is distributed on an "AS IS" BASIS,
# WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
# See the License for the specific language governing permissions and
# limitations under the License.

<#
.SYNOPSIS
Verifies packages signed by Scribe before they are published. Windows only.

.DESCRIPTION
For every .nupkg and .snupkg under -SignedPath:
  * the NuGet author signature is valid, timestamped and made by the expected certificate;
  * the signed package names match the unsigned build exactly;
  * each package keeps its files and only the listed Windows binaries and package signature may change;
  * every Windows binary in a .nupkg has a valid, timestamped Authenticode signature by the expected certificate.
#>
param(
    [Parameter(Mandatory)] [string] $SignedPath,
    [Parameter(Mandatory)] [string] $UnsignedPath,
    [Parameter(Mandatory)] [string] $CertificateFingerprint,
    [Parameter(Mandatory)] [int] $ExpectedCount,
    [Parameter(Mandatory)] [string[]] $ExpectedBinaries,
    [string] $StandalonePath
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.Security.Cryptography.Pkcs

$timestampTokenOid = '1.2.840.113549.1.9.16.2.14'

$fingerprint = $CertificateFingerprint.Replace(':', '').ToUpperInvariant()
if ($fingerprint -notmatch '^[0-9A-F]{64}$') {
    throw 'CertificateFingerprint must be a SHA-256 fingerprint (64 hexadecimal characters).'
}

function Get-PackageInventory([string] $path) {
    $archive = [IO.Compression.ZipFile]::OpenRead($path)
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    try {
        foreach ($entry in $archive.Entries) {
            $name = $entry.FullName
            if (-not $seen.Add($name)) { throw "Duplicate entry in ${path}: $name" }
            if ($name -ceq '.signature.p7s') { continue }
            if ($path.EndsWith('.nupkg') -and $name -cin $ExpectedBinaries) {
                "Authenticode $name"
                continue
            }
            $stream = $entry.Open()
            try {
                $hash = [Security.Cryptography.SHA256]::HashData($stream)
                "$([Convert]::ToHexString($hash)) $name"
            } finally { $stream.Dispose() }
        }
    } finally { $archive.Dispose() }
}

# dotnet nuget verify accepts an untimestamped signature with a warning, so check the primary signature itself.
function Assert-TimestampedSignature([string] $package) {
    $archive = [IO.Compression.ZipFile]::OpenRead($package)
    try {
        $entry = $archive.GetEntry('.signature.p7s')
        if ($null -eq $entry) { throw "Package is not signed: $package" }
        $buffer = [IO.MemoryStream]::new()
        $stream = $entry.Open()
        try { $stream.CopyTo($buffer) } finally { $stream.Dispose() }
    } finally {
        $archive.Dispose()
    }
    $cms = [Security.Cryptography.Pkcs.SignedCms]::new()
    $cms.Decode($buffer.ToArray())
    $signer = $cms.SignerInfos[0]
    if ($signer.Certificate.GetCertHashString([Security.Cryptography.HashAlgorithmName]::SHA256) -ne $fingerprint) {
        throw "Unexpected NuGet signer for ${package}: $($signer.Certificate.Subject)"
    }
    if (-not ($signer.UnsignedAttributes | Where-Object { $_.Oid.Value -eq $timestampTokenOid })) {
        throw "NuGet signature is not timestamped: $package"
    }
}

$signed = @(Get-ChildItem -LiteralPath $SignedPath -Recurse -File | Where-Object { $_.Extension -in '.nupkg', '.snupkg' })
$unsigned = @(Get-ChildItem -LiteralPath $UnsignedPath -Recurse -File | Where-Object { $_.Extension -in '.nupkg', '.snupkg' })
if ($signed.Count -ne $ExpectedCount -or $unsigned.Count -ne $ExpectedCount -or
    @($unsigned.Name | Sort-Object -Unique).Count -ne $ExpectedCount -or
    (Compare-Object $unsigned.Name $signed.Name -CaseSensitive)) {
    throw "Expected $ExpectedCount distinct signed packages matching the unsigned build."
}

$remaining = [Collections.Generic.HashSet[string]]::new($ExpectedBinaries)
foreach ($package in $signed) {
    Write-Host "=== $($package.Name)"

    & dotnet nuget verify $package.FullName --all --certificate-fingerprint $fingerprint --verbosity normal
    if ($LASTEXITCODE -ne 0) { throw "NuGet signature verification failed: $($package.Name)" }
    Assert-TimestampedSignature $package.FullName

    $original = $unsigned | Where-Object { $_.Name -ceq $package.Name }
    $before = @(Get-PackageInventory $original.FullName)
    $after = @(Get-PackageInventory $package.FullName)
    $changes = Compare-Object $before $after -CaseSensitive
    if ($changes) { throw "Package contents changed during signing: $($package.Name)`n$($changes | Out-String)" }

    if ($package.Extension -ne '.nupkg') { continue }

    $contents = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName())
    [IO.Compression.ZipFile]::ExtractToDirectory($package.FullName, $contents)
    $binaries = @(Get-ChildItem -LiteralPath $contents -Recurse -File -Include '*.dll', '*.exe')
    if ($binaries.Count -eq 0) { throw "No Windows binaries found in $($package.Name)" }
    foreach ($binary in $binaries) {
        $relative = [IO.Path]::GetRelativePath($contents, $binary.FullName).Replace('\', '/')
        if (-not $remaining.Remove($relative)) { throw "Unexpected Windows binary: $relative" }
        $signature = Get-AuthenticodeSignature -LiteralPath $binary.FullName
        if ($signature.Status -ne 'Valid') { throw "Authenticode signature is $($signature.Status): $relative" }
        if ($signature.SignerCertificate.GetCertHashString([Security.Cryptography.HashAlgorithmName]::SHA256) -ne $fingerprint) {
            throw "Unexpected Authenticode signer for $relative`: $($signature.SignerCertificate.Subject)"
        }
        if ($null -eq $signature.TimeStamperCertificate) { throw "Authenticode signature is not timestamped: $relative" }
        Write-Host "Authenticode OK: $relative"
        if ($StandalonePath) {
            $target = $relative.Split('/')[1]
            $folder = if ($relative.StartsWith('lib/')) { "$($binary.BaseName)/src/bin/Release/$target" } else { $target }
            $destination = Join-Path $StandalonePath $folder
            New-Item -ItemType Directory -Force $destination | Out-Null
            Copy-Item -LiteralPath $binary.FullName -Destination $destination
        }
    }
    Remove-Item -LiteralPath $contents -Recurse -Force
}

if ($remaining.Count) { throw "Missing Windows binaries: $($remaining -join ', ')" }
Write-Host "Verified $($signed.Count) signed packages."
