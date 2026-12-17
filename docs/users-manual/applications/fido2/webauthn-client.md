# Registration and sign-in with the WebAuthn client

`WebAuthnClient` is the SDK's WebAuthn client: it does for your native application what a browser does for a web
page when a site asks for a passkey. This page is about that layer. It walks through creating a client, registering
a passkey for an account, and signing in with it, and explains what the client does at each step, what your
application must do, and what each failure means. Read [How FIDO2 works](how-fido2-works.md) first if registration,
assertions and relying parties are new to you.

The client handles the YubiKey side of a ceremony. It does not talk to your relying party: your application fetches
the relying party's options, gives them to the client, and sends the client's results back for the relying party to
verify. The SDK has no relying-party server and no JSON serializer for WebAuthn responses.

## Who does what

| Step | Done by |
| --- | --- |
| Generating a fresh challenge, choosing options, keeping the challenge until the response arrives | Your relying party's server |
| Fetching the options and passing them to the client | Your application |
| Deciding which relying parties this application may act for | Your application, in the `RpIdValidator` you give the client |
| Building and hashing the client data, deciding whether a PIN is needed, obtaining a PIN/UV auth token, translating extensions, choosing among matching credentials | The client |
| Offering a fingerprint or asking the person for a PIN | Your `ICredentialPrompt`, called by the client |
| Telling the person to touch the YubiKey | Your `IUserPresencePrompt`, called by the CTAP2 session under the client |
| Checking the touch, PIN or fingerprint, creating the key pair, signing | The YubiKey |
| Sending the results back | Your application |
| Verifying the challenge, origin, RP ID hash, flags, signature and attestation, and storing or checking the credential | Your relying party's server |

The last row is not optional. The client checks that a ceremony is one your application may perform; only the
relying party can check that its result is genuine and belongs to the right account. A credential the YubiKey created
is not registered until the relying party has verified it, and an assertion is not a sign-in until the relying party
has accepted it.

## Creating a client

A client needs three things: the origin it acts for, its options, and a YubiKey.

**The origin** is the web origin your application represents, such as `https://login.example.com`. The client writes
it into the client data of every ceremony, where your relying party checks it. `WebAuthnOrigin.TryParse` accepts an
HTTPS origin, or HTTP for `localhost` and names ending in `.localhost`; it keeps the scheme, host and port and drops
any path. Native, custom-scheme and opaque origins cannot be represented, so an application that registers passkeys
for a web relying party uses that relying party's web origin.

**The options**, `WebAuthnClientOptions`, carry three settings:

- `RpIdValidator` (required) decides whether this origin may act for the RP ID a request names. It is your
  application's security policy. [Relying-party authorization](relying-party-authorization.md) explains what it
  must check.
- `CredentialPrompt` (optional) lets your application approve built-in verification and collect a PIN when needed.
  Without a prompt, the client can use an enrolled fingerprint or a PIN you supply as `pinBytes`.
  [Asking the user for PINs, keys and touch](../../sdk-programming-guide/user-prompts.md#writing-a-credential-prompt)
  explains the prompt's contract.
- `MaxPromptAttempts` (default 3) limits how many times the client asks for the PIN in one ceremony, counting the
  first request and each retry after the YubiKey rejects a PIN.

**The YubiKey**, through `CreateWebAuthnClientAsync`, which opens a CTAP2 session and wraps it in a client. Settings
for that session go in the optional `SessionCreationOptions`: the `UserPresencePrompt` that tells the person to
touch the YubiKey, and `PreferredConnectionType` if you need to force the smart card interface. By default the
session uses the FIDO HID interface when the YubiKey exposes it, and the smart card interface otherwise. To wrap a
`Ctap2Session` you already opened, use the `WebAuthnClient` constructor instead.

Either way, the client owns the CTAP2 session once it is created and disposes it when you dispose the client. Use
`await using`, run one ceremony at a time on a client, and await each one completely before starting the next or
disposing the client. The YubiKey's connection belongs to the client for as long as it is open: opening another
session on the same YubiKey, for example a CTAP2 session to manage credentials, fails with
`ConnectionInUseException` until you dispose the client.

The client calls `GetInfoAsync` once per ceremony. A PIN change, fingerprint enrollment or configuration change
between ceremonies is visible on the next call. The client uses the same information throughout that call,
including any verification retry.

## Registering a passkey

Your relying party supplies the registration options. It generates a fresh, unpredictable challenge for every
ceremony and keeps it until the response arrives. It also supplies the user handle: a stable, opaque identifier for
the account, at most 64 bytes, that contains no personal information such as an email address. The person's name and
display name go in the separate `name` and `displayName` fields, which the YubiKey stores with a discoverable
credential and shows in account pickers.

### Sample: create a client and register a passkey

This fragment creates a client for one relying party and registers a discoverable credential. Start with a
[discovered YubiKey](../../sdk-programming-guide/finding-yubikeys.md) (`IYubiKey yubiKey`). Supply:

- Your application's `ICredentialPrompt credentialPrompt` and `IUserPresencePrompt touchPrompt`. See
  [Asking the user for PINs, keys and touch](../../sdk-programming-guide/user-prompts.md) for examples.
- `challenge` and `userHandle` as `ReadOnlyMemory<byte>`, and `userName` and `displayName` as strings.
- `registeredCredentialIds`, the account's existing credential IDs as an `IReadOnlyList<ReadOnlyMemory<byte>>`.
- A cancellation token `ct` and your application's `Func<RegistrationResponse, CancellationToken, Task>` named
  `sendRegistrationAsync` to return the result to the relying party.

```csharp
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Ctap2.Cose;
using Yubico.YubiKit.Ctap2.Credentials;
using Yubico.YubiKit.WebAuthn;
using Yubico.YubiKit.WebAuthn.Client;
using Yubico.YubiKit.WebAuthn.Client.Registration;
using Yubico.YubiKit.WebAuthn.Extensions;
using Yubico.YubiKit.WebAuthn.Extensions.Inputs;
using Yubico.YubiKit.WebAuthn.Preferences;

if (!WebAuthnOrigin.TryParse("https://login.example.com", out var origin))
    throw new InvalidOperationException("Invalid WebAuthn origin.");

var clientOptions = new WebAuthnClientOptions
{
    RpIdValidator = (requestOrigin, rpId) =>
        requestOrigin.StringValue == "https://login.example.com" &&
        rpId == "example.com",
    CredentialPrompt = credentialPrompt
};

var sessionOptions = new SessionCreationOptions
{
    UserPresencePrompt = touchPrompt
};

await using var client = await yubiKey.CreateWebAuthnClientAsync(
    origin, clientOptions, sessionOptions, ct);

var options = new PublicKeyCredentialCreationOptions
{
    Challenge = challenge,
    Rp = new PublicKeyCredentialRpEntity("example.com", "Example"),
    User = new PublicKeyCredentialUserEntity(userHandle, userName, displayName),
    PubKeyCredParams = [CoseAlgorithm.Es256, CoseAlgorithm.EdDsa],
    ExcludeCredentials = [
        .. registeredCredentialIds.Select(id => new PublicKeyCredentialDescriptor(id))
    ],
    ResidentKey = ResidentKeyPreference.Required,
    UserVerification = UserVerificationPreference.Required,
    Timeout = TimeSpan.FromMinutes(2),
    Extensions = new RegistrationExtensionInputs(CredProps: new CredPropsInput())
};

RegistrationResponse registration =
    await client.MakeCredentialAsync(options, cancellationToken: ct);

await sendRegistrationAsync(registration, ct);
```

The client calls `RpIdValidator` with `example.com` before it sends anything to the YubiKey. Because
`UserVerification` is `Required`, the client asks to use an enrolled fingerprint first. On a YubiKey with
only a PIN set, it asks for the PIN instead. The touch prompt tells the person when the YubiKey needs a touch
to create the credential.

To collect the PIN yourself instead of through the prompt, pass it by name:
`client.MakeCredentialAsync(options, pinBytes: pin, cancellationToken: ct)`. The client only borrows
those bytes; clear them in a `finally` block once the call has returned. A PIN returned by the prompt is the
client's to clear.

### What to send back

In `sendRegistrationAsync`, send `registration.CredentialId`, `registration.ClientData.JsonBytes`,
`registration.RawAttestationObject`, the `Value` of each entry in `registration.Transports` and any requested
extension results. The relying party must verify the response. Send the exact client data bytes: re-encoding the
JSON can change the hash the relying party uses for verification.

`Transports` lists the interfaces the YubiKey says it supports, such as `usb` and `nfc`, sorted and without
duplicates. The relying party stores them with the credential and later sends them back as hints in the allow list,
so a browser on another device knows how to reach this YubiKey. They describe the YubiKey, not the connection this
ceremony used: a YubiKey can list `nfc` while registering over USB on a computer with no NFC reader. The list is empty
when the YubiKey does not report its transports. Names the SDK does not know are kept as they are; use
`WebAuthnTransport.FromValue` to build one.

`registration.ClientExtensionResults?.CredProps?.ResidentKey` tells you whether the credential is discoverable.
The client supplies this `credProps` result from the choice it made. A `null` result means unknown; keep it
distinct from `false`.

## Signing in

For sign-in, the relying party sends a new challenge, its RP ID, and either an allow list of credential IDs or none:

- **With an allow list**, the relying party already knows the account, for example because the person typed a user
  name. The client finds which of the listed credentials this YubiKey holds and returns at most one match.
- **Without an allow list**, the YubiKey offers every discoverable credential it holds for the RP ID. This is the
  username-less passkey sign-in, and it can return several matches, one per account.

`GetAssertionAsync` returns a list of `MatchedCredential`. The YubiKey has already done its work for every entry
when the call returns: each match carries a finished assertion. `SelectAsync` hands you the chosen one without
talking to the YubiKey again, so letting the person choose costs no extra touch. An empty list is a normal result,
not an error: the YubiKey has no credential for this relying party.

### Sample: sign in and let the person choose an account

Create a `client` as in the registration example and pass a fresh `challenge` from your relying party. Your
`chooseAccount` picker can display `match.User?.DisplayName` or `match.User?.Name`. Return one of the supplied
matches, or `null` if the person cancels. The caller owns the client and disposes it after use.

```csharp
using Yubico.YubiKit.WebAuthn.Client;
using Yubico.YubiKit.WebAuthn.Client.Authentication;
using Yubico.YubiKit.WebAuthn.Preferences;

static async Task<AuthenticationResponse?> SignInAsync(
    WebAuthnClient client,
    ReadOnlyMemory<byte> challenge,
    Func<IReadOnlyList<MatchedCredential>, MatchedCredential?> chooseAccount,
    CancellationToken ct)
{
    var request = new PublicKeyCredentialRequestOptions
    {
        Challenge = challenge,
        RpId = "example.com",
        UserVerification = UserVerificationPreference.Required,
        Timeout = TimeSpan.FromMinutes(2)
    };

    var matches = await client.GetAssertionAsync(request, cancellationToken: ct);

    MatchedCredential? selected = matches.Count switch
    {
        0 => null,
        1 => matches[0],
        _ => chooseAccount(matches)
    };

    return selected is null ? null : await selected.SelectAsync(ct);
}
```

If the method returns an `AuthenticationResponse`, send `CredentialId`, the exact `ClientData.JsonBytes`,
`RawAuthenticatorData`, `Signature`, `User?.Id` and any requested extension results to the relying party for
verification. Without an allow list, the relying party finds the account by the user handle. It must still check
that the credential belongs to that account.

The names in the picker come from what the YubiKey stored at registration. They are for display only: they can be
missing, especially when the person was not verified, and nothing stops two accounts from having the same name.
Identify the account by the user handle, and never authorize anything by a display name.

Every match the YubiKey returned has already been signed, whichever one the person picks. Abandoning the picker, or
canceling `SelectAsync`, does not undo that.

## User verification

`UserVerification` on either options record says how much the relying party cares whether the person is verified,
not only present. The client decides from it, and from what the YubiKey reports about itself, whether to ask for the
PIN or a fingerprint:

| Preference | What the client does |
| --- | --- |
| `Required` | Proceeds only with verification. If neither a PIN nor a fingerprint is set up, the ceremony fails with `NotAllowed`. |
| `Preferred` (the default) | Verifies the person if the YubiKey has a PIN or fingerprint set up and the client can use it; otherwise continues without verification. |
| `Discouraged` | Normally skips verification. It still verifies when the YubiKey is configured to always require it, when the YubiKey requires verification to create a credential, or when an extension needs extra permissions. |

For both ceremonies, `pinBytes` takes precedence when a PIN is set, permitted for the operation and not due for
a forced change. Otherwise the client prefers a fingerprint to asking for the PIN. A rejected `pinBytes` value
ends the call. [PIN and user verification](pin-and-user-verification.md#verifying-with-a-fingerprint) explains
which fingerprint failures allow a PIN prompt.

If an unverified request fails because the YubiKey requires a PIN/UV auth token, the client retries once with
verification required. It shares the PIN prompt limit across the whole ceremony. A request that already included
a token or asked the YubiKey to verify the person gets no such retry.

## Cancellation and timeouts

The cancellation token you pass and the `Timeout` on the options both end a ceremony, with different results:

- **Your token** ends the call with `OperationCanceledException`.
- **`Timeout`** ends the call with `WebAuthnClientException` whose `Code` is `NotAllowed`. It has no default; `null`
  means no limit. A value must be positive, and values above ten minutes are treated as ten minutes. The clock
  starts after `RpIdValidator` has approved the request.

Both are requests, not deadlines. Over the FIDO HID interface, the SDK asks the YubiKey to stop waiting for a touch
and waits for its answer; over the smart card interface, a command already sent runs to completion. A ceremony that
finishes just as you cancel can therefore still succeed. Cancellation also undoes nothing: a credential the YubiKey
created before the cancellation stays on it. If that happens during registration, the relying party never sees the
credential, and a discoverable one occupies a slot on the YubiKey until it is deleted through
[credential management](credential-management.md).

## What happens if…

Use `WebAuthnClientException.Code` to decide what to offer next. For verification failures, show the remaining
attempts only when `RetriesRemaining` has a value. If you wrap a failure in a `WebAuthnClientException`, pass
the reported count or `null` between `code` and `message`. Both forms, with and without `innerException`,
accept the count.

- **…the YubiKey already holds one of the exclude-list credentials.** Registration fails with `InvalidState`. The
  YubiKey still waits for a touch before it says so, so the person is not told that the credential exists without
  being present.
- **…`RpIdValidator` returns `false` or throws.** The ceremony fails with `Security` before anything reaches the
  YubiKey. An exception from the validator is kept as `InnerException`.
- **…the options are malformed**, for example an empty RP ID or a timeout of zero. The ceremony fails with
  `InvalidRequest`, also before anything reaches the YubiKey.
- **…the client needs a PIN but cannot obtain it.** If the person declines PIN entry or you supplied neither a PIN
  nor a prompt, `WebAuthnClientException.Code` is `WebAuthnClientErrorCode.PinRequired`. `RetriesRemaining` is
  `null`. Offer PIN entry if the person wants to start again.
- **…verification fails.** A rejected PIN or fingerprint that ends the ceremony gives `NotAllowed`.
  `WebAuthnClientException.RetriesRemaining` is an `int?` read from the YubiKey after a rejection. A blocked PIN or
  blocked fingerprint verification gives zero; a temporary PIN lock gives `null`. A required PIN change also
  gives `NotAllowed` when the PIN is needed. If the YubiKey prohibits PIN use and has no built-in verification
  configured, required verification fails with `NotSupported`.
- **…nobody touches the YubiKey in time.** The YubiKey stops waiting and the ceremony fails with `Constraint`, the
  same code the client uses when the YubiKey has no room for another discoverable credential.
- **…the relying party asks for an algorithm or extension option the YubiKey cannot provide.** The ceremony fails
  with `NotSupported`. Most extensions the YubiKey does not support are left out silently instead; see
  [Extensions](extensions.md).
- **…another program or session holds the YubiKey.** `CreateWebAuthnClientAsync` throws
  `ConnectionInUseException`. Errors while connecting to the YubiKey, and some while reading its answers, reach you
  as the exception the lower layer threw, not as `WebAuthnClientException`.
- **…the ceremony fails partway.** The client does not switch to another interface or retry on its own, apart from
  the single verification retry described above. Ask the person whether to try again, and start a new ceremony with a
  new challenge from the relying party.

## Related

- [Relying-party authorization](relying-party-authorization.md): what `RpIdValidator` must check.
- [Asking the user for PINs, keys and touch](../../sdk-programming-guide/user-prompts.md): the prompt contracts and a
  passkey sign-in with an allow list.
- [Yubico.YubiKit.WebAuthn README](../../../../src/WebAuthn/README.md#getting-started): a local demonstration with
  registration and sign-in in one program.
- [Migrating from v1: WebAuthn](../../../migration/v1-to-v2.md#webauthn).
