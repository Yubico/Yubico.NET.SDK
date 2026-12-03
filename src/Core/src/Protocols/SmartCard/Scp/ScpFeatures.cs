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

using Yubico.YubiKit.Core.Devices;

namespace Yubico.YubiKit.Core.Protocols.SmartCard.Scp;

/// <summary>
///     Firmware floors for secure channel setup, shared by <see cref="ScpInitializer"/> and the Security Domain
///     session's public gates.
/// </summary>
internal static class ScpFeatures
{
    /// <summary>SCP03 firmware floor, 5.3.0.</summary>
    internal static Feature Scp03 { get; } = new("SCP03", 5, 3, 0);

    /// <summary>SCP11 firmware floor, 5.7.2.</summary>
    internal static Feature Scp11 { get; } = new("SCP11", 5, 7, 2);
}
