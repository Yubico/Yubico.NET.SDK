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

using System.Security.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Transports.Hid;

namespace Yubico.YubiKit.Core.Protocols.Otp.Hid;

/// <summary>
/// Wraps a synchronous HID feature report connection for OTP/Keyboard communication.
/// Provides async interface for 8-byte OTP feature reports.
/// </summary>
internal class OtpHidConnection(IHidConnection connection) : IOtpHidConnection
{
    private bool _isDisposed;

    public int FeatureReportSize => OtpConstants.FeatureReportSize;
    public ConnectionType Type => ConnectionType.HidOtp;

    public Task SendAsync(ReadOnlyMemory<byte> report, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        if (report.Length != FeatureReportSize)
            throw new ArgumentException(
                $"OTP feature report must be exactly {FeatureReportSize} bytes, got {report.Length}",
                nameof(report));

        byte[] reportCopy = report.ToArray();
        try
        {
            connection.SetReport(reportCopy);
            return Task.CompletedTask;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(reportCopy);
        }
    }

    public Task<byte[]> ReceiveAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        var report = connection.GetReport();
        if (report.Length != FeatureReportSize)
            throw new InvalidOperationException(
                $"Expected {FeatureReportSize}-byte report, got {report.Length} bytes");

        // The report provider may reuse its array; transfer an independent copy to the caller.
        return Task.FromResult(report.AsSpan().ToArray());
    }

    public void Dispose()
    {
        if (_isDisposed) return;

        connection.Dispose();
        _isDisposed = true;
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
