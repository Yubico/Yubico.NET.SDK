// Copyright Yubico AB
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
// http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

using Yubico.YubiKit.Ctap2.Extensions;

namespace Yubico.YubiKit.WebAuthn.Extensions.Outputs;

/// <summary>
/// Output from the credProtect extension during registration.
/// </summary>
/// <remarks>
/// Reports the authenticator's actual policy, which can differ from the request. When
/// <c>EnforceCredentialProtectionPolicy</c> is set, the client fails the registration with
/// <c>NotSupported</c> if the authenticator does not advertise credProtect. When the authenticator does
/// advertise it, the client creates the credential without comparing the returned policy with the
/// request, so check this output and discard the credential if the policy is lower than you need.
/// </remarks>
/// <param name="Policy">The credential protection policy that was set.</param>
public sealed record class CredProtectOutput(CredProtectPolicy Policy);