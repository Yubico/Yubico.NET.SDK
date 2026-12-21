// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using Microsoft.Extensions.Logging;
using Spectre.Console;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Management;

namespace Yubico.YubiKit.Cli.Shared.Device;

/// <summary>
/// Discovers complete device views, filters eligibility, and selects or prompts according to the caller's policy.
/// Metadata enrichment is best-effort and local to each selection invocation, not authoritative live configuration.
/// </summary>
public sealed class DeviceSelector
{
    private static readonly ILogger Logger = YubiKitLogging.LoggerFactory.CreateLogger<DeviceSelector>();
    private readonly ConnectionType[] _transports;
    private readonly NonInteractiveSelection _nonInteractiveSelection;
    private readonly int? _serialNumber;
    private readonly IAnsiConsole _console;
    private readonly Func<CancellationToken, Task<IReadOnlyList<IYubiKey>>> _findAll;
    private readonly Func<IYubiKey, CancellationToken, Task<DeviceInfo?>> _readInfo;

    /// <param name="supportedTransports">
    /// Ordered concrete transports this endpoint supports. PreferFirstTransport prefers a device
    /// exposing the first entry; it does not select the transport of a later applet session.
    /// </param>
    /// <param name="nonInteractiveSelection">Explicit policy for multiple devices without interaction.</param>
    /// <param name="serialNumber">Optional target serial number.</param>
    /// <param name="requestedTransport">Optional restriction, not a discovery scope or a trimmed device view.</param>
    /// <param name="console">Console for prompts and diagnostics; defaults to the current terminal.</param>
    public DeviceSelector(
        ConnectionType[] supportedTransports,
        NonInteractiveSelection nonInteractiveSelection,
        int? serialNumber = null,
        ConnectionType? requestedTransport = null,
        IAnsiConsole? console = null)
        : this(supportedTransports, nonInteractiveSelection, console ?? AnsiConsole.Console,
            token => YubiKeyManager.FindAllAsync(cancellationToken: token),
            async (device, token) => await device.GetDeviceInfoAsync(
                new SessionCreationOptions { PreferredConnectionType = requestedTransport }, token),
            serialNumber, requestedTransport)
    {
    }

    // Only discovery and the live read are substituted in tests; filtering, retry, metadata reuse,
    // selection, and the real Spectre prompt all remain on the production path.
    internal DeviceSelector(
        ConnectionType[] supportedTransports,
        NonInteractiveSelection nonInteractiveSelection,
        IAnsiConsole console,
        Func<CancellationToken, Task<IReadOnlyList<IYubiKey>>> findAll,
        Func<IYubiKey, CancellationToken, Task<DeviceInfo?>> readInfo,
        int? serialNumber = null,
        ConnectionType? requestedTransport = null)
    {
        ArgumentNullException.ThrowIfNull(supportedTransports);
        if (supportedTransports.Length == 0 || supportedTransports.Any(type => type is not
                (ConnectionType.SmartCard or ConnectionType.HidFido or ConnectionType.HidOtp)))
        {
            throw new ArgumentException("Supply at least one concrete supported transport.", nameof(supportedTransports));
        }

        if (requestedTransport is { } transport && !supportedTransports.Contains(transport))
        {
            throw new ArgumentException(
                $"Transport {ConnectionTypeFormatter.Format(transport)} is not supported by this command.",
                nameof(requestedTransport));
        }

        _transports = requestedTransport is { } requested ? [requested] : [.. supportedTransports];
        _nonInteractiveSelection = nonInteractiveSelection;
        _serialNumber = serialNumber;
        _console = console;
        _findAll = findAll;
        _readInfo = readInfo;
    }

    /// <summary>Selects a device, or returns null when none match or an explicit choice is declined/unavailable.</summary>
    /// <param name="cancellationToken">Cancellation propagates, including from best-effort metadata reads.</param>
    /// <param name="allowInteraction">False for command paths that must never prompt, even on a terminal.</param>
    public async Task<DeviceSelection?> SelectDeviceAsync(
        CancellationToken cancellationToken = default,
        bool allowInteraction = true)
    {
        bool isInteractive = allowInteraction && _console.Profile.Capabilities.Interactive;
        var candidates = await FindCandidatesWithRetryAsync(isInteractive, cancellationToken);
        if (candidates.Count == 0)
        {
            return null;
        }

        if (candidates.Count == 1)
        {
            return await GetSelectionAsync(candidates[0], cancellationToken);
        }

        if (_serialNumber is not null)
        {
            _console.MarkupLine("[red]Multiple results match that serial number. Isolate the intended YubiKey and retry.[/]");
            return null;
        }

        if (isInteractive)
        {
            return await PromptAsync(candidates, cancellationToken);
        }

        var selected = _nonInteractiveSelection switch
        {
            NonInteractiveSelection.FirstEligible => candidates[0],
            NonInteractiveSelection.PreferFirstTransport =>
                candidates.FirstOrDefault(device => device.SupportsConnection(_transports[0])) ?? candidates[0],
            _ => null
        };

        if (selected is not null)
        {
            return await GetSelectionAsync(selected, cancellationToken);
        }

        _console.MarkupLine("[red]Multiple YubiKeys detected. An explicit selection is required; use --serial where available.[/]");
        return null;
    }

    private async Task<List<IYubiKey>> FindCandidatesWithRetryAsync(bool isInteractive, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var devices = await _findAll(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            // A serial learned only for display cannot bind the selected device to that number.
            var candidates = devices.Where(device => _transports.Any(device.SupportsConnection) &&
                (_serialNumber is null || device.SerialNumber == _serialNumber)).ToList();

            if (candidates.Count > 0)
            {
                return candidates;
            }

            _console.MarkupLine(_serialNumber is { } serial
                ? $"[red]No YubiKey found with serial number {serial}.[/]"
                : "[red]No YubiKey detected. Please insert a YubiKey and try again.[/]");
            _console.MarkupLine($"[grey]Supported transports: {string.Join(", ", _transports.Select(ConnectionTypeFormatter.Format))}[/]");
            if (!isInteractive || !await new ConfirmationPrompt("Retry?") { DefaultValue = true }
                    .ShowAsync(_console, cancellationToken))
            {
                return [];
            }
        }
    }

    private async Task<DeviceInfo?> ReadDisplayInfoAsync(IYubiKey device, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (device.CachedDeviceInfo is { } cached)
            return cached;
        try
        {
            var info = await _readInfo(device, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return info;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Logger.LogDebug(ex, "{ConnectionType} device info query failed", device.AvailableConnections);
            return null;
        }
    }

    private async Task<DeviceSelection> GetSelectionAsync(IYubiKey device, CancellationToken cancellationToken)
    {
        var info = await ReadDisplayInfoAsync(device, cancellationToken);
        return new DeviceSelection(device, device.SerialNumber ?? info?.SerialNumber,
            info?.FormFactor ?? FormFactor.Unknown,
            info?.FirmwareVersion.ToString() ?? "Unknown", device.AvailableConnections)
        {
            Info = info,
            DeviceName = device.Name ?? info?.Name
        };
    }

    private async Task<DeviceSelection?> PromptAsync(List<IYubiKey> candidates, CancellationToken cancellationToken)
    {
        var selections = new List<DeviceSelection>();
        // Ambiguous views can be siblings of the same key: never overlap live fallback reads.
        foreach (var candidate in candidates)
        {
            selections.Add(await GetSelectionAsync(candidate, cancellationToken));
        }

        var labels = selections.Select(FormatChoice).ToList();
        var indices = Enumerable.Range(0, labels.Count).OrderBy(index => labels[index]).ToList();
        indices.Add(-1);
        // Select by index, not label equality: identical labels must still select distinct devices.
        int selected = await new SelectionPrompt<int>()
            .Title("Multiple YubiKeys detected. Select one:")
            .PageSize(10)
            .UseConverter(index => index < 0 ? "Cancel" : Markup.Escape(labels[index]))
            .AddChoices(indices)
            .ShowAsync(_console, cancellationToken);
        return selected < 0 ? null : selections[selected];
    }

    private static string FormatChoice(DeviceSelection selection) =>
        DeviceSelection.Join(
            selection.DeviceName ?? "YubiKey",
            selection.SerialNumber is { } serial ? $"S/N {serial}" : null,
            selection.Info is null ? null : $"firmware {selection.FirmwareVersion}",
            ConnectionTypeFormatter.Format(selection.ConnectionType));

}