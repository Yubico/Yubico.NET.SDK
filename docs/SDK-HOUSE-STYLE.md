# SDK House Style

This document defines the intended v2 SDK style. It is the working standard for module consolidation and future refactors.

The goal is not to make every module abstract in the same way. The goal is to make every module readable in the same way.

## Core Principles

- Keep protocol flow visible.
- Prefer flat code over deep helper chains.
- Prefer plain data carriers over operation-specific command objects.
- Use shared Core primitives instead of reimplementing transport, APDU, TLV, logging, or security infrastructure.
- Extract helpers only when they make the session method easier to read without hiding the wire behavior.
- Do not penalize essential protocol complexity. Remove accidental complexity.

## Compiler and Analyzer Hygiene

- Shipping code and tests must compile without compiler or enabled analyzer warnings. Test projects inherit the repository's warnings-as-errors setting; do not weaken it or suppress diagnostics to get a green build.
- Make nullable flow explicit with guards or typed assertions, rather than relying on indirect conditions or adding unjustified null-forgiving operators.
- Await async test operations instead of blocking on tasks (`xUnit1031`). In xUnit v3, pass `TestContext.Current.CancellationToken` to cancellable calls and waits (`xUnit1051`); cancellation-specific tests use linked token sources.
- Preserve the behavior under test: distinguish invocation from completion in responsiveness tests, and release native/fake barriers before teardown. Uncancelled cleanup requires a local lifetime justification and a finite timeout.

See [Testing Guidelines](TESTING.md#warning-free-test-code) for examples and exceptions, and [Commit Guidelines](COMMIT_GUIDELINES.md#pre-push-and-pr-gate) for the upstream gate.

## Flat Protocol Flow

Most public session methods should follow this rhythm:

```text
Session method
  -> validate inputs
  -> ensure feature support
  -> build payload/APDU/DTO visibly
  -> transmit through Core protocol/backend
  -> parse response
  -> zero sensitive buffers in finally
```

This is preferred:

The following is an illustrative method shape; `Ins`, `GetKeyInfoTag`, `_protocol`, and `ParseKeyInfo`
stand for the owning applet's actual constants, backend, and parser.

```csharp
public async Task<KeyInfo[]> ListKeyInformationAsync(CancellationToken cancellationToken = default)
{
    ThrowIfDisposed();

    var command = new ApduCommand(
        cla: 0x80,
        ins: Ins.GetData,
        p1: 0x00,
        p2: 0x00,
        data: GetKeyInfoTag);

    var response = await _protocol.TransmitAndReceiveAsync(command, cancellationToken: cancellationToken).ConfigureAwait(false);

    return ParseKeyInfo(response.Data.Span);
}
```

This is discouraged:

```csharp
var command = new GetKeyInfoCommand();
return await command.ExecuteAsync(_protocol, cancellationToken).ConfigureAwait(false);
```

## What We Avoid

Do not introduce operation-specific command classes such as:

- `AuthenticateCommand`
- `PutKeyCommand`
- `GetDataCommand`
- `VerifyPinCommand`
- `GenerateKeyCommand`
- `CalculateCommand`

Avoid command classes that contain protocol logic, own execution, or require readers to jump across files to understand one APDU.

The v1 SDK made flows harder to follow by hiding behavior inside special command classes. v2 should preserve the lessons from the Android and Python SDKs: keep protocol code flat where flat code is clearer.

## Allowed Abstractions

Use these freely when they clarify behavior:

- Plain `ApduCommand` and `ApduResponse`.
- Plain CTAP/CBOR request or response DTOs when they are data carriers, not executors.
- Protocol constants and enums for INS, tags, slots, algorithms, policies, and status values.
- Small pure helpers such as `EncodeX`, `ParseY`, and `ValidateZ`.
- TLV builders/parsers and Core utility types.
- Fake protocol/test helpers that capture transmitted APDUs.
- Sensitive-buffer lifecycle wrappers, if the session method still makes the transmitted command visible.

Allowed helpers should be boring and local. They should not create a new architecture layer.

## Helper Depth

Helper depth should be minimal.

Prefer:

```text
Session method -> small private Encode/Parse helper
```

Avoid:

```text
Session method -> command object -> request builder -> executor -> response object -> parser service
```

A helper is justified when:

- The same protocol encoding appears repeatedly.
- The parse logic is independently testable.
- The helper has no side effects.
- The helper name states a protocol fact, not an architectural role.
- The session method remains understandable without opening the helper.

A helper is not justified when:

- It exists only to make modules look more layered.
- It hides which APDU or CTAP command is sent.
- It combines validation, encoding, transmission, parsing, and state mutation.

## Session Shape

Application modules should converge on this shape when possible:

- Public `IYubiKey` extension method creates the session.
- Session has a static `CreateAsync` factory.
- Session derives from `ApplicationSession` when it owns an applet/application protocol.
- Session accepts and propagates `CancellationToken` on async operations.
- Session owns protocol disposal consistently.
- Session uses `IsSupported(...)` / `EnsureSupports(...)` for firmware and feature gates.
- Session keeps public API operations readable and close to the wire behavior.

Applet `CreateAsync` methods use `ApplicationSession.ConstructInitializedAsync` for connection validation,
binding before wire I/O, and cleanup on initialization failure. Applet initializers call `PrepareProtocolAsync`
to register their protocol, reject unsupported SCP combinations, and prepare FIDO HID before backend discovery.
They then select the applet and discover firmware before calling `ConfigureProtocolAsync` for configuration
and optional SCP establishment. Backend rebinding and applet-specific state remain local. The factory uses
`InitializeSessionAsync` to set `IsInitialized` only after the applet initializer completes, including metadata
discovery and cache population. Security Domain reset uses the same completion boundary after clearing readiness.
Keep raw-session initialization contracts separate, including lazy raw FIDO channel initialization.

Readiness means the initializer completed. It is separate from applet authorization and from the
provenance of the effective firmware version. Raw HID sessions currently retain inherited `0.0.0`;
major-zero feature checks are optimistic policy. Shared `IsSupported` queries do not guarantee runtime
command success, and protected `EnsureSupports` remains derived-session enforcement machinery.

Core guards logical exchanges, not complete multi-exchange public workflows. Callers await and
serialize those workflows before disposal; a prompt callback must return without disposing its own
session. Exchange drain supplies no lease for later parsing, cache updates, or callbacks.

Pass creation-only SCP parameters directly to the initializer; retain them only when a later operation needs
them, as Security Domain reinitialization does. `ApplicationSession.Protocol` owns protocol lifetime; avoid
duplicate applet fields unless typed operational access requires them. Backend contracts describe shared
operations, not lifecycle symmetry: FIDO selection exists only on its SmartCard backend, and Management reset
exists only on its SmartCard backend. Sessions dispatch these transport-specific operations explicitly.
Management and YubiOTP discover initial state through static transport-specific helpers beside their backends,
then construct operational backends after protocol configuration. Do not create OTP backends with placeholder
firmware or programming sequence values. FIDO HID firmware discovery reads the already-prepared protocol state.

The durable applet API grammar is in [Applet public API](architecture/applet-public-api.md). Applet factories take
`SessionCreationOptions?` and a final defaulted cancellation token; required domain inputs remain positional;
options objects are reserved for real growth axes or policy groups; and applet dependency-injection registrations
are not part of the SDK surface.

For multi-transport modules, a backend adapter can be appropriate when it removes transport branching from every operation. The backend should stay narrow and mechanical.

## Native Adapter Roles And Layout

Use a finite role vocabulary without imposing a universal class hierarchy:

- `<Platform>HidInterface` identifies an OS report interface and selects its route.
- `<Platform>FidoHidConnection` / `<Platform>OtpHidConnection` forward typed operations and enforce local packet contracts.
- `<Platform><Protocol>HidNativeOwner` names the admission, native lifetime, shutdown and physical-claim authority.
- `I<Platform>HidReportApi` / `<Platform>HidReportApi` name mechanical native report operations and resource handling subordinate to that owner. A separate feature-report seam is appropriate when its execution contract differs, as on Windows.
- Request storage, readiness reactors and input bridges retain mechanism-specific names and responsibilities; they are not competing connection schedulers.

Keep native declarations and ABI types under `src/Core/src/Native/{Windows,MacOS,Linux,Desktop}/`;
managed HID behavior under `src/Core/src/Transports/Hid/{Windows,MacOS,Linux}/`; and portable
PC/SC behavior under `src/Core/src/Transports/SmartCard/`. Prefer one independently meaningful
primary type per matching file, with small private helpers nested. Do not split DTOs or add layers
solely for symmetry. Audit open, operations, cancellation/completion and shutdown/release in that order.

Use `physicalClaim`, `cancellationToken`, `reportApi`, `inputBridge`, `readReactor`, `nativeResources`,
`reportId`, `payload`, `bytesTransferred` and `expectedReportLength` where those meanings apply.
Keep shutdown request, native completion, input quiescence and proven native release distinct.
Preserve native ABI spellings, public parameter contracts and existing cross-platform `IO` facade spelling.
The consistency follow-up names the macOS input bridge `MacOSHidInputBridge`, its mechanical
report seam `MacOSHidReportApi`, and its extracted lifetime authorities
`MacOSFidoHidNativeOwner` / `MacOSOtpHidNativeOwner`. Portable USB/NFC PC/SC connections use
`PcscConnection`, backed by `PcscConnectionNativeOwner` and `PcscNativeResources`.
These internal names do not change the public `PscsConnectionKind` or
`DesktopSmartCardDeviceListener` contracts. Mechanical moves and structural extractions retain
separate review and evidence. The Windows checkpoint at
`bdac2f4f4224fa0ccf92006971af8659736aa2b1` and the later Windows/macOS results at
`0f10775cecfb61f74d20851417746a5816863bb7` retain their tested-source limits. The received Mac
results are PR-summary-only on this host; OTP permission and expert-facade permission/topology blocks
remain. Windows first-open and mixed ceremony outcomes, sealed/AOT and HID-driver gaps also remain
explicit. None of these results validates the combined audit/upstream candidate. See the
[integration evidence review](https://github.com/Yubico/Yubico.NET.SDK/blob/db72706b9ebda1f9ff95fede125e270c755966d0/docs/research/documentation-audit/integrations/windows-upstream-20261113/intake-review/report.md#4-received-execution-evidence-and-its-limits).

## SmartCard And APDU Style

SmartCard modules should use Core APDU infrastructure directly:

- Use plain `ApduCommand` for APDU construction.
- Keep CLA, INS, P1, P2, and payload shape visible in the session method or nearby private helper.
- Use Core `TlvReader` and `TlvWriter` for BER-TLV data, `System.Formats.Asn1` (`AsnReader`, `AsnWriter`) for
  DER, and Core APDU status utilities, instead of local clones.
- Use app-specific INS and tag constants, preferably near the session or protocol model.
- Prefer private static `ParseX(ReadOnlySpan<byte>)` helpers for response parsing.
- Add fake-protocol tests for byte-level command behavior when hardware is not required.

Do not add a separate command-object hierarchy for SmartCard applets.

## CTAP And CBOR Style

CTAP2 and WebAuthn can use request builders or DTOs where CBOR structure is complex, but request construction should remain inspectable.

- Prefer one canonical CTAP request-building convention.
- Avoid hand-rolled CBOR copies when a shared pure helper already exists.
- Keep PIN/UV auth parameter construction explicit and zero sensitive buffers.
- Use data DTOs for request/response shape, not executor objects.
- WebAuthn should delegate CTAP2 behavior to Ctap2 and avoid duplicating protocol logic.

## Sensitive Data Style

Follow the root `CLAUDE.md` security rules as non-negotiable SDK practice:

- Zero PINs, PUKs, management keys, SCP material, tokens, credential secrets, and secret-derived buffers with `CryptographicOperations.ZeroMemory()`.
- Use `CryptographicOperations.FixedTimeEquals()` for secret-derived comparisons.
- Do not log PINs, keys, credentials, challenge-response secrets, or sensitive payloads.
- Use `Span<byte>` and `stackalloc` for small synchronous buffers.
- Use `ArrayPool<byte>.Shared.Rent()` with `try/finally` for larger temporary buffers.
- Use `Memory<byte>` / `ReadOnlyMemory<byte>` for data that crosses async boundaries.
- The two typed HID `ReceiveAsync` methods and their direct implementation/forwarding paths use `Task<byte[]>`. This is an API-specific exception; see [typed HID receive ownership](MEMORY-MANAGEMENT.md#typed-hid-receive-ownership).
- Avoid `.ToArray()` unless data must escape the current scope.
- Do not store a privately cloned sensitive `byte[]` in a struct.
- Use sealed disposable classes for owned sensitive buffers.

For sensitive APDU/CTAP payloads, the preferred lifecycle is:

```text
encode payload
transmit payload
zero encoded payload in finally
zero source/intermediate buffers in finally
```

If a public API accepts caller-owned sensitive data, document whether the SDK copies it and whether the caller must zero it.

## Error And Status Style

- Use Core APDU and CTAP status models where available.
- Convert retry status words into retry-aware exceptions or explicit retry metadata.
- Use `EnsureSupports(...)` for unsupported firmware/features instead of duplicating version checks.
- Do not use exceptions for ordinary control flow.
- Protocol-required probing via exceptions is acceptable only when the protocol provides no non-exception signal; keep it local and documented.
- Preserve cancellation. Do not swallow `OperationCanceledException` except at CLI/UI boundaries where it maps to a user-visible cancellation result. A failure during cleanup must not replace the failure that caused it.

### Exception contract

Prefer a shared exception when callers handle the failure the same way across applets. For an applet-specific
exception, use the applet prefix, failure category and `Exception`, as in `PivAuthenticationException`.
Use `RetriesRemaining` for retry counts and `StatusWord` for APDU status words on exceptions. Keep domain
codes such as `WebAuthnClientException.Code` so callers can distinguish failures without parsing messages.

Each exception belongs to the layer that throws it. A generic codec does not know where its input came from, so
it reports `FormatException` instead of blaming the device or the caller.

| Situation | Throw |
|---|---|
| A generic codec (`TlvReader`, `Base32`) reads malformed input | `FormatException` |
| Encoded key material (PKCS #8, SubjectPublicKeyInfo, an ISO/IEC 7816-8 public key) is malformed | `CryptographicException`. ASN.1 structure errors keep `AsnContentException`. |
| A raw construction API (`CreateFromValue`, `CreateFromParameters`) gets incomplete or wrong-width input | `ArgumentException` or a derived type, with the public parameter's name as `ParamName` |
| A device response is malformed or fails verification | `BadResponseException`. Only device protocols, applet sessions and their domain helpers (such as PIV `SlotMetadata` and OpenPGP `ApplicationRelatedData`) throw it. |
| The device returns an unsuccessful status word | `ApduException` or a derived type, constructed with that status word. Never construct one for 0x9000 or for malformed data. |
| An operation succeeds where the protocol required another outcome, such as the YubiKey accepting the PIN sent to block it | `InvalidOperationException` |
| The SDK or device does not support a feature, algorithm or encoding | `NotSupportedException`. Check support before parsing, so an unsupported key type is not reported as malformed data. |

When you write or change a throw or a catch:

- Translate at the boundary where the translation adds meaning, usually where a protocol or session parses a
  response: catch the codec's `FormatException` or `CryptographicException` and throw
  `new BadResponseException(message, ex)`. Translate once per path. Keep the original as `InnerException`,
  and keep status words, retry counts and the command header.
- Catch narrowly. Put only the parse call inside the `try`, with no `await` in it. Do not translate
  cancellation, exceptions from caller callbacks, transport failures or provider failures unrelated to the
  data. A filter on `InvalidOperationException` excludes `ObjectDisposedException`. Validate device data where
  you read it, such as a key-agreement key's curve and point, rather than translating exceptions from a later
  consumer like a cryptography provider or a caller-supplied protocol implementation.
- Do not report device data as `ArgumentException`, or caller input as `BadResponseException`.
- When you change an exception type, update every catch that implements recovery so it behaves the same:
  optional-metadata fallbacks, protocol workarounds, `TryDecode` methods that return `false`, and optional
  extension outputs.
- Messages name the operation and the field that failed. They never contain response bytes, secrets or
  unresolved resource placeholders; see [Exception and log messages](WRITING-STYLE.md#exception-and-log-messages).
- Change the `<exception>` XML documentation, the unit tests, the [migration guide](migration/v1-to-v2.md)
  and first-party consumers such as the CLI in the same change as the behavior.

## Testing Style

Tests should verify behavior that would catch real regressions.

- Prefer fake protocol/backend tests for exact APDU/CTAP bytes and parser behavior.
- Prefer integration tests only when real hardware behavior is essential.
- Do not write validation-only tests that only prove framework guard clauses work.
- Do not add skipped placeholder tests.
- Use `Tests.Shared` hardware filtering and traits for integration tests.
- Mark slow and user-presence tests with shared test categories.
- Keep destructive hardware tests behind explicit reset/setup helpers.

The best module tests make protocol flow safer without forcing command classes into production code.

## Documentation Style

Module documentation follows the [writing style guide](WRITING-STYLE.md). It says where security ownership
rules, hardware reset and setup requirements for integration tests, and protocol gotchas that explain flat code
belong; start at [Where content belongs](WRITING-STYLE.md#where-content-belongs).

## Module Consistency Checklist

Before refactoring a module, check:

- Does the session expose a clear factory/extension creation path?
- Does the public method show validation, feature gate, command construction, transmit, parse, and cleanup?
- Are protocol constants named and local enough to read the method?
- Are helpers pure and shallow?
- Are sensitive buffers zeroed, including encoded command payloads?
- Are async methods accepting and propagating cancellation tokens?
- Are status/retry errors handled consistently?
- Are hardware-only behaviors tested through integration tests?
- Are byte-level protocol behaviors tested without hardware when feasible?
- Are README and module `CLAUDE.md` accurate?

## North Star

Same architectural rhythm, not more abstraction.

The SDK should feel like one developer with one plan wrote it, but that plan is deliberately flat: visible protocol flow, minimal helper depth, strong Core reuse, strong security hygiene, and tests that prove the bytes.
