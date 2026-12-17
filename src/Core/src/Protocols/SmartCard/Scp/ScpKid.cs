// Copyright (C) 2024 Yubico.
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

namespace Yubico.YubiKit.Core.Protocols.SmartCard.Scp;

/// <summary>
///     Constants for SCP (Secure Channel Protocol) Key Identifier values.
/// </summary>
public static class ScpKid
{
    /// <summary>
    ///     Key ID for an SCP03 key set and for its ENC key.
    /// </summary>
    public const byte SCP03 = 0x1;

    /// <summary>
    ///     Key ID for the MAC key in an SCP03 key set.
    /// </summary>
    /// <remarks>Use <see cref="SCP03" /> to refer to the whole key set.</remarks>
    public const byte SCP03Mac = 0x02;

    /// <summary>
    ///     Key ID for the DEK key in an SCP03 key set.
    /// </summary>
    /// <remarks>Use <see cref="SCP03" /> to refer to the whole key set.</remarks>
    public const byte SCP03Dek = 0x03;

    /// <summary>
    ///     Key ID for the CA-KLOC public key, which the Security Domain uses to verify an off-card entity's
    ///     certificate chain.
    /// </summary>
    public const byte CaKloc = 0x10;

    /// <summary>
    ///     Key ID for SCP11a protocol (mutual authentication with certificate chain).
    /// </summary>
    public const byte SCP11a = 0x11;

    /// <summary>
    ///     Key ID for SCP11b protocol (authentication without off-card entity verification).
    /// </summary>
    public const byte SCP11b = 0x13;

    /// <summary>
    ///     Key ID for SCP11c, the certificate-based offline-scripting variant using the SD static key
    ///     in both agreements. Replay and authorization restrictions depend on the applicable device profile.
    /// </summary>
    public const byte SCP11c = 0x15;
}