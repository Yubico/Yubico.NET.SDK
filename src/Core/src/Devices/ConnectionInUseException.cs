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

namespace Yubico.YubiKit.Core.Devices;

/// <summary>
///     Thrown when a requested connection or session conflicts with another operation or the monitor
///     cannot yet confirm the USB attachment.
/// </summary>
/// <remarks>
///     <para>
///         Connection and session acquisition can fail for the following reasons:
///     </para>
///     <list type="bullet">
///         <item>
///             Opening a second connection to any known interface of a grouped physical YubiKey. The first
///             connection claims every stable member interface ID, so the refusal occurs before native open.
///         </item>
///         <item>
///             Opening a USB connection while another connection or discovery read may use the same
///             physical key, even through a different interface. Retry after the other operation releases the key.
///         </item>
///         <item>
///             Opening a connection from a monitor while it checks whether the same USB device is still
///             attached. Retry after the monitor refreshes or rediscover the key.
///         </item>
///         <item>
///             Creating a second session on a connection that already hosts a live one.
///         </item>
///         <item>
///             Opening a built-in PC/SC connection with
///             <see cref="Transports.SmartCard.SmartCardSharing.Exclusive" /> when another smart-card client
///             holds the card. The native <c>SCARD_E_SHARING_VIOLATION</c> is wrapped in this exception, with a
///             <see cref="Native.Desktop.SCard.SCardException" /> as its <see cref="Exception.InnerException" />.
///             The competing client may be in this process or another process; no shared retry occurs.
///         </item>
///     </list>
///     <para>
///         Dispose your current session before creating another on the same connection. Dispose your
///         connection before opening another to the same physical key.
///     </para>
///     <para>
///         For native PC/SC contention, close the competing client before retrying. Applications that accept
///         shared card-wide state may explicitly select <see cref="Transports.SmartCard.SmartCardSharing.Shared" />
///         or <see cref="Transports.SmartCard.SmartCardSharing.ExclusiveWithSharedFallback" /> before factory
///         construction. Those policies do not bypass managed ownership guards; a failed shared open surfaces
///         as <see cref="Native.Desktop.SCard.SCardException" /> rather than this strict-exclusive mapping.
///     </para>
/// </remarks>
public sealed class ConnectionInUseException : InvalidOperationException
{
    /// <inheritdoc cref="ConnectionInUseException" />
    public ConnectionInUseException()
        : base("The connection is already in use by another holder in this process.")
    {
    }

    /// <inheritdoc cref="ConnectionInUseException" />
    public ConnectionInUseException(string message)
        : base(message)
    {
    }

    /// <inheritdoc cref="ConnectionInUseException" />
    public ConnectionInUseException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}