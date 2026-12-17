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
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;

namespace Yubico.YubiKit.Core.Protocols.SmartCard.Scp;

/// <summary>
///     Initializes SCP (Secure Channel Protocol) sessions for SmartCard connections.
///     Supports SCP03 and SCP11 (variants a/b/c).
/// </summary>
internal static class ScpInitializer
{
    // SCP03 Constants
    private const byte CLA_SECURE_MESSAGING = 0x84; // CLA with SM bit set
    private const byte INS_EXTERNAL_AUTHENTICATE = 0x82; // EXTERNAL AUTHENTICATE instruction

    private const byte
        SECURITY_LEVEL_CMAC_CDEC_RMAC_RENC = 0x33; // Security level: C-MAC + C-DECRYPTION + R-MAC + R-ENCRYPTION

    /// <summary>
    ///     Initializes an SCP session and returns an SCP-wrapped processor with data encryptor.
    /// </summary>
    /// <param name="initializationProcessor">The APDU processor used during SCP setup before secure messaging is established.</param>
    /// <param name="commandProcessor">The raw APDU command processor wrapped by SCP after setup completes.</param>
    /// <param name="insSendRemaining">The instruction byte for response-chaining follow-up commands.</param>
    /// <param name="keyParams">SCP key parameters (SCP03 or SCP11)</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <param name="onRecoveryRequired">Notifies the owning protocol when a secure exchange requires recovery.</param>
    /// <param name="scpEligibilityFirmwareVersion">
    ///     Overrides the firmware used only for SCP feature floors. Null uses the processor's firmware;
    ///     major zero permits an optimistic attempt without affecting framing.
    /// </param>
    /// <returns>Tuple of (SCP-wrapped processor, data encryptor)</returns>
    /// <exception cref="ArgumentException">Thrown when keyParams type is unsupported</exception>
    /// <exception cref="NotSupportedException">Thrown when device doesn't support SCP</exception>
    /// <exception cref="ApduException">Thrown when SCP initialization fails</exception>
    public static async Task<(IApduProcessor scpProcessor, DataEncryptor dataEncryptor)> InitializeScpAsync(
        IApduProcessor initializationProcessor,
        IApduProcessor commandProcessor,
        byte insSendRemaining,
        ScpKeyParameters keyParams,
        CancellationToken cancellationToken = default,
        Action<Exception>? onRecoveryRequired = null,
        FirmwareVersion? scpEligibilityFirmwareVersion = null)
    {
        if (initializationProcessor is not ChainedResponseReceiver { FirmwareVersion: not null } mainProcessor)
            throw new ArgumentException("Initialization processor must be a ChainedResponseReceiver",
                nameof(initializationProcessor)); // TODO. Could also put FirmwareVersion on the IApduProcessor interface

        try
        {
            var eligibilityFirmware = scpEligibilityFirmwareVersion ?? mainProcessor.FirmwareVersion;
            return keyParams switch
            {
                Scp03KeyParameters scp03Parameters =>
                    ScpFeatures.Scp03.IsSupportedByFirmware(eligibilityFirmware)
                    ? await InitScp03Async(
                            mainProcessor,
                            commandProcessor,
                            insSendRemaining,
                            scp03Parameters,
                            cancellationToken,
                            onRecoveryRequired)
                        .ConfigureAwait(false)
                    : throw new NotSupportedException("SCP03 only supported on YubiKey 5.3.0 and later"),
                Scp11KeyParameters scp11Parameters =>
                    ScpFeatures.Scp11.IsSupportedByFirmware(eligibilityFirmware)
                    ? await InitScp11Async(
                            mainProcessor,
                            commandProcessor,
                            insSendRemaining,
                            scp11Parameters,
                            cancellationToken,
                            onRecoveryRequired)
                        .ConfigureAwait(false)
                    : throw new NotSupportedException("SCP11 only supported on YubiKey 5.7.2 and later"),
                _ => throw new ArgumentException("Unsupported SCP key parameters type")
            };
        }
        catch (ApduException ex) when (ex.StatusWord == SWConstants.ClaNotSupported)
        {
            throw new NotSupportedException("SCP is not supported by this YubiKey", ex);
        }
    }

    internal static IApduProcessor CreateSecureProcessor(
        IApduProcessor commandProcessor,
        ScpState state,
        FirmwareVersion? firmwareVersion,
        byte insSendRemaining,
        Action<Exception>? onRecoveryRequired = null)
    {
        var scpProcessor = new ScpProcessor(commandProcessor, state, onRecoveryRequired);
        return new ChainedResponseReceiver(firmwareVersion, scpProcessor, insSendRemaining,
            onRecoveryRequired, reportProtectedFailures: false);
    }

    /// <summary>
    ///     Initializes an SCP03 session.
    /// </summary>
    private static async Task<(IApduProcessor, DataEncryptor)> InitScp03Async(
        ChainedResponseReceiver initializationProcessor,
        IApduProcessor commandProcessor,
        byte insSendRemaining,
        Scp03KeyParameters keyParams,
        CancellationToken cancellationToken,
        Action<Exception>? onRecoveryRequired)
    {
        if (keyParams.Keys.Dek.IsEmpty)
            throw new ArgumentException("Supply a data encryption key (DEK) for SCP03 setup.", nameof(keyParams));

        // Initialize SCP03 session (sends INITIALIZE UPDATE)
        var (state, hostCryptogram) = await ScpState.Scp03InitAsync(
                initializationProcessor,
                keyParams,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        try
        {
            // Construct the SCP processor, send EXTERNAL AUTHENTICATE with the host cryptogram, then
            // request the data encryptor. Dispose returned state on failure in this block, including
            // processor construction or EXTERNAL AUTHENTICATE. State and SessionKeys have
            // no finalizer; deterministic disposal owns their cleanup. Earlier Scp03InitAsync failures
            // have their own narrower cleanup scope.
            // Disposing state directly (rather than a possibly-not-yet-constructed scpProcessor) mirrors
            // InitScp11Async and stays correct even if the guarded block's first statement throws.
            try
            {
                var scpProcessor = new ScpProcessor(commandProcessor, state, onRecoveryRequired);
                var authCommand = new ApduCommand(
                    CLA_SECURE_MESSAGING,
                    INS_EXTERNAL_AUTHENTICATE,
                    SECURITY_LEVEL_CMAC_CDEC_RMAC_RENC,
                    0x00,
                    hostCryptogram);

                var authResponse = await scpProcessor.TransmitAsync(authCommand, true, false, cancellationToken)
                    .ConfigureAwait(false);
                if (authResponse.SW != SWConstants.Success)
                    throw ApduException.FromResponse(authResponse, authCommand, "SCP03 EXTERNAL AUTHENTICATE failed");

                var dataEncryptor = state.GetDataEncryptor();
                return (
                    new ChainedResponseReceiver(initializationProcessor.FirmwareVersion, scpProcessor,
                        insSendRemaining, onRecoveryRequired, reportProtectedFailures: false),
                    dataEncryptor);
            }
            catch
            {
                state.Dispose();
                throw;
            }
        }
        finally
        {
            // Zero hostCryptogram here — ApduCommand stores a reference (no clone), so zeroing
            // the source buffer is the caller's responsibility under the passthrough ownership model.
            CryptographicOperations.ZeroMemory(hostCryptogram);
        }
    }

    /// <summary>
    ///     Initializes an SCP11 session (supports variants a/b/c).
    /// </summary>
    private static async Task<(IApduProcessor, DataEncryptor)> InitScp11Async(
        ChainedResponseReceiver initializationProcessor,
        IApduProcessor commandProcessor,
        byte insSendRemaining,
        Scp11KeyParameters keyParams,
        CancellationToken cancellationToken,
        Action<Exception>? onRecoveryRequired)
    {
        // Initialize SCP11 session (performs ECDH key agreement)
        var state = await ScpState.Scp11InitAsync(
                initializationProcessor,
                keyParams,
                cancellationToken)
            .ConfigureAwait(false);

        // Dispose returned state on post-init failure. State and SessionKeys have no finalizer;
        // this guard owns cleanup until the secure processor takes over the returned state.
        try
        {
            var scpProcessor = CreateSecureProcessor(
                commandProcessor,
                state,
                initializationProcessor.FirmwareVersion,
                insSendRemaining,
                onRecoveryRequired);

            var dataEncryptor = state.GetDataEncryptor();
            return (scpProcessor, dataEncryptor);
        }
        catch
        {
            state.Dispose();
            throw;
        }
    }
}
