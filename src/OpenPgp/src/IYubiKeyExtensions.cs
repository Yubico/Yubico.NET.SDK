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

using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Protocols.SmartCard.Scp;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Core.Transports.SmartCard;

namespace Yubico.YubiKit.OpenPgp;

/// <summary>
///     Convenience extensions on <see cref="IYubiKey" /> for OpenPGP operations.
/// </summary>
public static class IYubiKeyExtensions
{
    extension(IYubiKey yubiKey)
    {
        /// <summary>
        ///     Creates and initializes an OpenPGP session, acquiring a SmartCard connection automatically.
        /// </summary>
        /// <param name="options">Optional cross-cutting session creation settings.</param>
        /// <param name="cancellationToken">Token used to cancel the operation.</param>
        /// <returns>An initialized <see cref="OpenPgpSession" />. The caller owns its lifetime.</returns>
        /// <remarks>
        ///     Uses only SmartCard transport; an unsupported preference or a failed open/initialization does not
        ///     select another transport. Dispose the returned session with <c>await using</c> to close its hidden
        ///     connection after protocol teardown. Failed creation also cleans up that connection.
        ///     The session borrows SCP parameters and their key/certificate resources for its lifetime,
        ///     including reset reauthentication; it does not dispose them or the caller's user-presence prompt.
        ///     Keep these resources alive through session disposal.
        /// </remarks>
        /// <exception cref="NotSupportedException">The YubiKey does not expose a SmartCard connection.</exception>
        /// <exception cref="Yubico.YubiKit.Core.BadResponseException">
        ///     The card's application-related data is malformed or lacks a required data object.
        /// </exception>
        public async Task<OpenPgpSession> CreateOpenPgpSessionAsync(
            SessionCreationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var preferredConnectionType = options?.PreferredConnectionType;
            var transport = yubiKey.ResolveSessionTransport(
                preferredConnectionType,
                "OpenPGP",
                ConnectionType.SmartCard);
            var sessionOptions = (options ?? new SessionCreationOptions())
                .WithPreferredConnectionType(transport);

            return await yubiKey.CreateSessionOverTransportAsync(
                    transport,
                    async (connection, ct) =>
                    {
                        var session = await OpenPgpSession.CreateWithDeviceInfoAsync(
                                (ISmartCardConnection)connection,
                                sessionOptions,
                                () => yubiKey.CachedDeviceInfo,
                                ct)
                            .ConfigureAwait(false);
                        session.OwnConnection();
                        return session;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>
        ///     Creates an OpenPGP session using an existing SmartCard connection.
        /// </summary>
        internal async Task<OpenPgpSession> CreateOpenPgpSessionAsync(
            ISmartCardConnection existingConnection,
            SessionCreationOptions? options = null,
            CancellationToken cancellationToken = default) =>
            await OpenPgpSession.CreateWithDeviceInfoAsync(
                    existingConnection,
                    options,
                    () => yubiKey.CachedDeviceInfo,
                    cancellationToken)
                .ConfigureAwait(false);
    }
}