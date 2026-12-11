# SDK programming guide

Every YubiKey application in the SDK is used the same way. You find a YubiKey with `YubiKeyManager`, which gives
you an `IYubiKey`. You open a session for the application you need with that application's factory, such as
`await using var piv = await device.CreatePivSessionAsync(cancellationToken: cancellationToken)`. You call the
session's asynchronous methods one at a time, passing any PIN, password or key as an argument and clearing it
afterwards. When you are done, disposing the session closes the connection it opened and frees the YubiKey for the
next session. This section explains each part of that path once, so that the application sections can concentrate
on what each application does.

Read the first five pages in order before you write your first application; the rest you can read when you need
them.

1. [Finding and watching YubiKeys](finding-yubikeys.md): looking once or watching for changes, what an `IYubiKey`
   tells you without contacting the YubiKey, and who owns a monitor.
2. [Sessions and connections](sessions-and-connections.md): how a session and its connection are opened and
   disposed, the one-connection-per-YubiKey and one-session-per-connection rules, and the options a session takes.
3. [Async, cancellation and threads](async-cancellation-and-threads.md): what cancellation can and cannot stop once
   a command has reached the YubiKey, one operation at a time, and user-interface threads.
4. [Handling sensitive data](sensitive-data.md): who owns which buffer, and how to keep PINs and keys from lingering
   in memory or logs.
5. [Asking the user for PINs, keys and touch](user-prompts.md): collecting secrets, offering fingerprint
   verification and telling the person when to touch the YubiKey.
6. [Secure channels (SCP03 and SCP11)](secure-channel.md): encrypting and authenticating the traffic between your
   application and the YubiKey.
7. [Logging](logging.md): turning on the SDK's diagnostics, and what they contain.
8. [Native AOT and trimming](native-aot.md): what is supported, project settings, and native dependencies per
   operating system.
9. [Raw access: sending your own commands](raw-access.md): raw sessions and raw connections, and what you take on
   at each level.
10. [PIN complexity policy](pin-complexity.md): YubiKeys that refuse easily guessed PINs, and how a refusal reaches
    your code.
11. [YubiKey Bio Multi-protocol Edition](yubikey-bio-mpe.md): the shared PIN, the missing PUK, device-wide reset,
    and fingerprint verification for WebAuthn and PIV.
12. [Maintaining compatibility across firmware versions](compatibility.md): feature checks, firmware versions, and
    data from firmware newer than the SDK.

[Device discovery](../../usage/device-discovery.md) and [User interaction](../../usage/user-interaction.md) hold the
complete contracts for the two largest topics, and the [Core README](../../../src/Core/README.md) covers the same
ground at package level.
