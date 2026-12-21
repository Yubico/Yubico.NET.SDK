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

using Microsoft.Extensions.Logging;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Protocols.Fido.Hid;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Protocols.SmartCard.Scp;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Core.Transports.Hid;
using Yubico.YubiKit.Core.Transports.SmartCard;

namespace Yubico.YubiKit.Core.Devices;

/// <summary>
///     Connection-selection helpers for <see cref="IYubiKey" />.
/// </summary>
public static class YubiKeyConnectionExtensions
{
    private static readonly ILogger Logger = YubiKitLogging.LoggerFactory.CreateLogger(typeof(YubiKeyConnectionExtensions));

    // Existing alpha overload family: preserve the simple and SCP-specific raw-session entry points.
#pragma warning disable RS0026
    /// <summary>Opens exactly the SmartCard transport and creates a raw APDU session that owns it.</summary>
    /// <remarks>No application is selected. The returned session must be disposed.</remarks>
    public static Task<RawSmartCardSession> CreateRawSmartCardSessionAsync(
        this IYubiKey yubiKey,
        CancellationToken cancellationToken = default) =>
        yubiKey.CreateSessionOverTransportAsync(
            ConnectionType.SmartCard,
            async (connection, token) =>
            {
                RawSmartCardSession session = await RawSmartCardSession.CreateAsync(
                        (ISmartCardConnection)connection,
                        token)
                    .ConfigureAwait(false);
                session.OwnConnection();
                return session;
            },
            cancellationToken);

    /// <summary>
    ///     Opens exactly the SmartCard transport, configures APDU framing, establishes SCP, and returns a raw
    ///     session that owns the connection.
    /// </summary>
    /// <remarks>
    ///     Configuration is applied before SCP establishment. The caller retains ownership of
    ///     <paramref name="scpKeyParameters" />.
    /// </remarks>
    public static Task<RawSmartCardSession> CreateRawSmartCardSessionAsync(
        this IYubiKey yubiKey,
        ScpKeyParameters scpKeyParameters,
        FirmwareVersion firmwareVersion,
        ProtocolConfiguration? configuration = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scpKeyParameters);
        ArgumentNullException.ThrowIfNull(firmwareVersion);
        return yubiKey.CreateSessionOverTransportAsync(
            ConnectionType.SmartCard,
            async (connection, token) =>
            {
                RawSmartCardSession session = await RawSmartCardSession.CreateAsync(
                        (ISmartCardConnection)connection,
                        scpKeyParameters,
                        firmwareVersion,
                        configuration,
                        token)
                    .ConfigureAwait(false);
                session.OwnConnection();
                return session;
            },
            cancellationToken);
    }
#pragma warning restore RS0026

    /// <summary>Opens exactly the FIDO HID transport and creates a raw CTAP HID session that owns it.</summary>
    /// <remarks>No fallback transport is attempted. The returned session must be disposed.</remarks>
    public static Task<RawCtapHidSession> CreateRawCtapHidSessionAsync(
        this IYubiKey yubiKey,
        CancellationToken cancellationToken = default) =>
        yubiKey.CreateSessionOverTransportAsync(
            ConnectionType.HidFido,
            async (connection, token) =>
            {
                RawCtapHidSession session = await RawCtapHidSession.CreateAsync(
                        (IFidoHidConnection)connection,
                        token)
                    .ConfigureAwait(false);
                session.OwnConnection();
                return session;
            },
            cancellationToken);

    /// <summary>Opens exactly the OTP HID transport and creates a raw OTP HID session that owns it.</summary>
    /// <remarks>No fallback transport is attempted. The returned session must be disposed.</remarks>
    public static Task<RawOtpHidSession> CreateRawOtpHidSessionAsync(
        this IYubiKey yubiKey,
        CancellationToken cancellationToken = default) =>
        yubiKey.CreateSessionOverTransportAsync(
            ConnectionType.HidOtp,
            async (connection, token) =>
            {
                RawOtpHidSession session = await RawOtpHidSession.CreateAsync(
                        (IOtpHidConnection)connection,
                        token)
                    .ConfigureAwait(false);
                session.OwnConnection();
                return session;
            },
            cancellationToken);

    /// <summary>
    ///     Returns the first connection in <paramref name="preferenceOrder" /> that this device supports, or
    ///     <see cref="ConnectionType.Unknown" /> when it supports none of them.
    /// </summary>
    /// <remarks>
    ///     This is a policy-free mechanism: the caller supplies the preference order. Application/module
    ///     extension methods use it to pick a concrete transport on a physical (possibly multi-connection)
    ///     device instead of the ambiguity-throwing parameterless <see cref="IYubiKey.ConnectAsync(System.Threading.CancellationToken)" />.
    /// </remarks>
    public static ConnectionType ResolvePreferredConnection(
        this IYubiKey yubiKey,
        params ConnectionType[] preferenceOrder)
    {
        ArgumentNullException.ThrowIfNull(yubiKey);
        ArgumentNullException.ThrowIfNull(preferenceOrder);

        foreach (var candidate in preferenceOrder)
        {
            // Only concrete, openable connections are valid results; ignore Hid/All/Unknown candidates so
            // the resolver never returns a non-openable group flag.
            if (candidate is ConnectionType.SmartCard or ConnectionType.HidFido or ConnectionType.HidOtp
                && yubiKey.SupportsConnection(candidate))
                return candidate;
        }

        return ConnectionType.Unknown;
    }

    /// <summary>
    ///     Resolves the concrete transport a multi-transport application session should open, applying the
    ///     app-specific smart default and an optional explicit caller override.
    /// </summary>
    /// <param name="yubiKey">The physical device.</param>
    /// <param name="preferredConnection">
    ///     The explicit caller override, or <see langword="null" /> to use the application's documented default
    ///     order. When non-null it must be exactly one concrete transport
    ///     (<see cref="ConnectionType.SmartCard" />, <see cref="ConnectionType.HidFido" />, or
    ///     <see cref="ConnectionType.HidOtp" />) that is valid for this session (present in
    ///     <paramref name="defaultOrder" />) and supported by the device.
    /// </param>
    /// <param name="sessionName">The application/session name, used only for diagnostic messages.</param>
    /// <param name="defaultOrder">
    ///     The application's ordered defaults. It also defines the transports valid for an explicit override.
    /// </param>
    /// <returns>
    ///     The explicit override, or the first supported concrete transport in <paramref name="defaultOrder" />.
    /// </returns>
    /// <exception cref="ArgumentException">
    ///     <paramref name="preferredConnection" /> is not exactly one concrete transport (e.g. a group flag,
    ///     a combined value, or <see cref="ConnectionType.Unknown" />), or it is a concrete transport that is
    ///     not valid for this session.
    /// </exception>
    /// <exception cref="NotSupportedException">
    ///     An override that is valid for the session is not exposed by the device, or — for the default path —
    ///     the device exposes none of the session's candidate transports.
    /// </exception>
    public static ConnectionType ResolveSessionTransport(
        this IYubiKey yubiKey,
        ConnectionType? preferredConnection,
        string sessionName,
        params ConnectionType[] defaultOrder)
    {
        ArgumentNullException.ThrowIfNull(yubiKey);
        ArgumentNullException.ThrowIfNull(defaultOrder);

        if (preferredConnection is { } requested)
        {
            // 1) Must be exactly one concrete transport (not Unknown/Hid/All or a combined flag).
            if (requested is not (ConnectionType.SmartCard or ConnectionType.HidFido or ConnectionType.HidOtp))
                throw new ArgumentException(
                    $"The requested connection '{requested}' is not a single concrete transport. Specify exactly " +
                    $"one of {ConnectionType.SmartCard}, {ConnectionType.HidFido}, or {ConnectionType.HidOtp}.",
                    nameof(preferredConnection));

            // 2) Must be a transport this session can actually use (programming error, even if device-supported).
            if (Array.IndexOf(defaultOrder, requested) < 0)
                throw new ArgumentException(
                    $"A {sessionName} session cannot use the {requested} transport. Valid transports for this " +
                    $"session are: {string.Join(", ", defaultOrder)}.",
                    nameof(preferredConnection));

            // 3) Must be exposed by this device (a capability question, not a programming error).
            if (!yubiKey.SupportsConnection(requested))
                throw new NotSupportedException(
                    $"This YubiKey does not expose the requested {requested} connection for a {sessionName} " +
                    $"session (available: {yubiKey.AvailableConnections}).");

            return requested;
        }

        var resolved = yubiKey.ResolvePreferredConnection(defaultOrder);
        if (resolved != ConnectionType.Unknown)
            return resolved;

        throw new NotSupportedException(
            $"This YubiKey exposes no connection usable for a {sessionName} session " +
            $"(available: {yubiKey.AvailableConnections}).");
    }

    /// <summary>
    ///     Opens exactly one selected transport and creates a session-shaped result over it.
    /// </summary>
    /// <remarks>
    ///     No fallback is attempted. Connection and session-creation failures propagate unchanged. If opening
    ///     succeeds but <paramref name="createAsync" /> fails, the connection is disposed before the failure is
    ///     rethrown. If disposal also fails, that cleanup failure is logged and the original creation failure
    ///     still propagates unchanged.
    ///     On success, the helper returns the result unchanged and leaves the connection open. The delegate
    ///     must return a result that owns the connection, or exposes it so the caller can dispose it. Returning
    ///     only a session that borrows the connection loses the hidden connection's disposal scope.
    /// </remarks>
    /// <param name="yubiKey">The physical device.</param>
    /// <param name="transport">The single concrete transport selected for the session.</param>
    /// <param name="createAsync">Creates a result that assumes or exposes ownership of the opened connection.</param>
    /// <param name="cancellationToken">A token to cancel connection opening or session creation.</param>
    /// <returns>The result created over the opened connection.</returns>
    /// <exception cref="ArgumentException"><paramref name="transport" /> is not one concrete transport.</exception>
    /// <exception cref="ConnectionInUseException">The physical YubiKey already has a live connection.</exception>
    /// <example>
    /// <code>
    /// using System.Threading;
    /// using System.Threading.Tasks;
    /// using Yubico.YubiKit.Core.Abstractions;
    /// using Yubico.YubiKit.Core.Devices;
    /// using Yubico.YubiKit.Core.Sessions;
    /// using Yubico.YubiKit.Core.Transports.SmartCard;
    ///
    /// static async Task SelectPivAsync(IYubiKey device, CancellationToken cancellationToken)
    /// {
    ///     // Returning the connection itself exposes its ownership to the enclosing scope.
    ///     await using IConnection connection = await device.CreateSessionOverTransportAsync(
    ///         ConnectionType.SmartCard,
    ///         (opened, token) => Task.FromResult(opened),
    ///         cancellationToken);
    ///     await using RawSmartCardSession session = await RawSmartCardSession.CreateAsync(
    ///         (ISmartCardConnection)connection, cancellationToken);
    ///     await session.SelectAsync(ApplicationIds.Piv, cancellationToken);
    /// }
    /// </code>
    /// </example>
    public static Task<TResult> CreateSessionOverTransportAsync<TResult>(
        this IYubiKey yubiKey,
        ConnectionType transport,
        Func<IConnection, CancellationToken, Task<TResult>> createAsync,
        CancellationToken cancellationToken = default) =>
        CreateSessionOverTransportAsync(yubiKey, transport, createAsync, Logger, cancellationToken);

    internal static Task<TResult> CreateSessionOverTransportAsync<TResult>(
        this IYubiKey yubiKey,
        ConnectionType transport,
        Func<IConnection, CancellationToken, Task<TResult>> createAsync,
        ILogger logger,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(yubiKey);
        ArgumentNullException.ThrowIfNull(createAsync);
        ArgumentNullException.ThrowIfNull(logger);
        return yubiKey.CreateVerifiedSessionAsync(transport, (connection, _, ct) => createAsync(connection, ct),
            cancellationToken, logger);
    }

    internal static async Task<TResult> CreateVerifiedSessionAsync<TResult>(
        this IYubiKey yubiKey, ConnectionType transport,
        Func<IConnection, DeviceInfo?, CancellationToken, Task<TResult>> createAsync,
        CancellationToken cancellationToken, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(yubiKey);
        ArgumentNullException.ThrowIfNull(createAsync);
        if (transport is not (ConnectionType.SmartCard or ConnectionType.HidFido or ConnectionType.HidOtp))
            throw new ArgumentException(
                $"Connection '{transport}' is not a single concrete transport.", nameof(transport));
        cancellationToken.ThrowIfCancellationRequested();

        (IConnection connection, DeviceInfo? verified) = yubiKey is YubiKeyDevice device
            ? await device.OpenVerifiedAsync(transport, cancellationToken).ConfigureAwait(false)
            : (await yubiKey.OpenSessionConnectionAsync(transport, cancellationToken).ConfigureAwait(false), null);
        try
        {
            return await createAsync(connection, verified, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            try
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception cleanupException)
            {
                try
                {
                    (logger ?? Logger).LogWarning(
                        cleanupException,
                        "Failed to dispose {Transport} connection after session creation failed",
                        transport);
                }
                catch
                {
                    // Session creation is already failing. Logging must not replace that original exception.
                }
            }
            throw;
        }
    }

    private static async Task<IConnection> OpenSessionConnectionAsync(
        this IYubiKey yubiKey,
        ConnectionType transport,
        CancellationToken cancellationToken) => transport switch
        {
            ConnectionType.SmartCard => await yubiKey.ConnectAsync<ISmartCardConnection>(cancellationToken)
                .ConfigureAwait(false),
            ConnectionType.HidFido => await yubiKey.ConnectAsync<IFidoHidConnection>(cancellationToken)
                .ConfigureAwait(false),
            ConnectionType.HidOtp => await yubiKey.ConnectAsync<IOtpHidConnection>(cancellationToken)
                .ConfigureAwait(false),
            _ => throw new InvalidOperationException("Concrete transport validation did not select a connection type.")
        };

}