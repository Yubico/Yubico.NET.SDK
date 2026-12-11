# Logging

When something goes wrong between your application and a YubiKey, the SDK's log usually says where: which key
discovery found, which interface a session opened, which command the YubiKey rejected. The SDK writes through
`Microsoft.Extensions.Logging`, the same abstraction ASP.NET Core and the generic host use, and writes nothing
until you give it a logger factory. This page explains how to turn logging on, what the SDK writes at each level,
what it never writes, and how to keep the output useful.

## Turning logging on

The SDK has one process-wide setting: `YubiKitLogging.LoggerFactory` (namespace `Yubico.YubiKit.Core`). It starts
as a factory that discards everything. Set it once, with `YubiKitLogging.Configure`, before your first SDK call:

- **Before the first SDK call.** Many SDK types create their logger the first time they are used and keep it.
  Configuring later reaches only loggers created afterwards, so part of the output would still be discarded.
- **Once.** The setting is global to the process, not per session or per async flow. `YubiKitLogging.UseTemporary`
  swaps it for the length of a `using` block, for a diagnostic run, but it is not safe while other code uses the
  SDK at the same time.
- **For as long as the SDK runs.** You own the factory. Keep it, and its providers, alive until every session,
  connection and monitor has been disposed, because disposal itself can log. Passing `null` to `Configure` turns
  logging off again.

| Your application | Where the factory comes from |
| --- | --- |
| Console tool or script | `LoggerFactory.Create`, as in the sample below |
| Generic host or worker service | `YubiKitLogging.Configure(host.Services.GetRequiredService<ILoggerFactory>())`, after building the host and before starting it |
| ASP.NET Core | The same call on `app.Services`, after `builder.Build()` |
| Tests | `YubiKitLogging.UseTemporary(factory)` in a test that does not run in parallel with other SDK tests |

The SDK does not register itself with dependency injection; the one call above connects it to your container's
factory.

### Sample: console logging for the SDK only

This complete `Program.cs` shows the SDK's own messages from Debug upwards and everything else from Warning
upwards, then runs a discovery. It needs the `Microsoft.Extensions.Logging.Console` package.

```csharp
using Microsoft.Extensions.Logging;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;

// Declared first, so it is disposed last, after everything that logs through it.
using ILoggerFactory loggerFactory = LoggerFactory.Create(builder =>
{
    builder.AddSimpleConsole(options => options.SingleLine = true);
    builder.SetMinimumLevel(LogLevel.Warning);
    builder.AddFilter("Yubico.YubiKit", LogLevel.Debug);
});

// Before the first SDK call: SDK types create their loggers when they are first used.
YubiKitLogging.Configure(loggerFactory);

IReadOnlyList<IYubiKey> keys = await YubiKeyManager.FindAllAsync();
Console.WriteLine($"{keys.Count} YubiKey(s) found.");
```

## Categories and levels

SDK loggers use the full type name as their category, such as
`Yubico.YubiKit.Core.Devices.YubiKeyMonitor` for device monitoring or `Yubico.YubiKit.Piv.PivSession` for a PIV
session. That lets you raise or lower one area at a time:

| Category prefix | What it covers |
| --- | --- |
| `Yubico.YubiKit.Core.Devices` | Discovery, grouping, device information, monitoring |
| `Yubico.YubiKit.Core.Transports.SmartCard`, `Yubico.YubiKit.Core.Transports.Hid` | Opening and closing smart card and HID connections, operating-system listeners |
| `Yubico.YubiKit.Core.Protocols` | Commands sent to the YubiKey, secure channels, HID framing |
| `Yubico.YubiKit.<Application>`, such as `Yubico.YubiKit.Oath` | Each application's session and its operations |

Use the `Yubico.YubiKit` prefix to set a level for the entire SDK without changing the default for the rest
of your application.

| Level | What the SDK writes |
| --- | --- |
| `Trace` | Each smart-card command sent to the YubiKey, as its header bytes and the length of its data, and the application identifier of each SELECT. HID reports, as their length. |
| `Debug` | Steps inside operations and state changes: sessions initialized, PINs verified (not their value), FIDO2 relying-party identifiers, serial numbers read. |
| `Information` | Connections opened, monitoring started, and in some applications operations that change the YubiKey, such as a reset or a key import. |
| `Warning` | Something failed but the SDK carried on: a transport that did not answer in time during discovery, a scan that will be retried, a cleanup step that failed. |
| `Error` | Failures the SDK could not recover from. |

Trace output is large and slows every exchange; turn it on for one category while you investigate, not in
production. Information is a reasonable level for production.

## What is never logged, and what can be

The SDK does not write PINs, passwords, keys, or the contents of commands and responses to the log, at any
level; where the size matters, it writes the length. The one exception is the application identifier in a SELECT
command, which is public.

Some things in the log can still identify people: serial numbers, smart card reader names, and FIDO2
relying-party identifiers such as `example.com`, which reveal which services someone uses. Treat SDK logs as
personal data when you choose where they go and how long you keep them.

Exceptions follow their own path. When the SDK logs an exception, the provider writes its message and the
messages of its inner exceptions, which can come from the operating system or from your own callbacks. Keep
secrets and identifying text out of the exceptions your prompts throw. Raising the level to Warning reduces routine
output but does not filter what an exception contains.

## Configuring from appsettings.json and Serilog

Because the SDK uses ordinary categories, the usual configuration sources work. In a host that reads
`appsettings.json`, set levels under `Logging:LogLevel`:

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Yubico.YubiKit": "Warning",
      "Yubico.YubiKit.Core.Devices": "Debug"
    }
  }
}
```

With Serilog, connect it to the host with `UseSerilog()` from `Serilog.Extensions.Hosting`, set SDK levels with
`MinimumLevel.Override("Yubico.YubiKit", ...)`, and pass the host's `ILoggerFactory` to `YubiKitLogging.Configure`
as for any host. The [logging guide](../../LOGGING.md) has complete set-ups for both.

## What happens if…

- **…you configure logging after the first SDK call.** Messages from types already used are discarded for the rest
  of the process. Move `Configure` to the start of `Main`, or restart.
- **…you dispose the factory while the SDK is still working.** Messages written afterwards, including during
  disposal of sessions and monitors, are lost or, depending on the provider, cause exceptions inside SDK calls.
  Dispose the factory last.
- **…a logging provider throws.** The exception can surface from the SDK call that was logging, and it can stop
  cleanup that was in progress, such as a monitor shutting down. Use providers that do not throw.
- **…you see nothing.** Check that `Configure` ran before the first SDK call, that a provider such as the console
  is registered, and that no filter on `Yubico.YubiKit` or on the default level removes the messages.

## Related

- [Logging guide](../../LOGGING.md): configuration for console applications, hosts, ASP.NET Core, appsettings and
  Serilog, and logging in tests.
- [Handling sensitive data](sensitive-data.md#what-the-sdk-logs): logs and secrets.
