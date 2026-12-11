# Manage stored credentials

Every passkey on a YubiKey takes one of a limited number of storage slots, and the person may want to see which
accounts they belong to, remove one they no longer use, or correct the name shown in account pickers. This page
builds a console program that lists every discoverable credential on a YubiKey, grouped by relying party, and then
shows how to delete one and how to update its user information. It works at the CTAP2 layer, with
an `ICtap2Session` and the `CredentialManagement` helper; the WebAuthn client has no credential-management methods.

## Before you start

You need:

- .NET 10 and the `Yubico.YubiKit.Ctap2` package, which brings `Yubico.YubiKit.Core` with it:

  ```bash
  dotnet add package Yubico.YubiKit.Ctap2 --prerelease
  ```

  On Linux, also set up [udev rules for HID access](../../../linux-setup.md#udev-rules-for-hid-device-access).
- A YubiKey with firmware 5.2 or later that supports one of the credential-management commands below.
- A FIDO2 PIN set on the YubiKey, and the person who knows it. Every credential-management operation needs a PIN/UV
  auth token, and the program asks for the PIN once.
- No other open session on the YubiKey. If your application holds a `WebAuthnClient` for it, dispose the client
  first.

Credential management sees only discoverable credentials. Non-discoverable credentials are not stored on the YubiKey
(see [How FIDO2 works](how-fido2-works.md#discoverable-and-non-discoverable-credentials)), so they cannot be listed or
deleted.

## What the YubiKey does

The YubiKey keeps each discoverable credential with the relying party it belongs to, and answers four kinds of
question about them:

- **Metadata**: how many discoverable credentials it holds and roughly how many more it could store. The second
  number is an estimate, not a reservation; how much room a credential takes depends on its algorithm and user
  information.
- **Relying parties**: each relying party with at least one credential, as a `RelyingPartyInfo` with the RP entity
  and the SHA-256 hash of the RP ID. The YubiKey may shorten a long RP ID for display, so always pass the returned
  `RpIdHash` on, never a hash you compute from the displayed text.
- **Credentials of one relying party**: each as a `StoredCredentialInfo` with the user entity, the credential ID, the
  public key, the `credProtect` policy, the large-blob key if there is one, and whether the credential was created
  for third-party payment.
- **Changes**: deleting a credential, and replacing the name and display name stored with it.

Listing is a sequence of commands: the YubiKey answers the first request with the first entry and a count, and
expects one follow-up request for each remaining entry, with no other command in between. The helper sends the whole
sequence inside one call and returns the complete list, so do not start anything else on the same YubiKey until that
call has returned.

Choose the command from `GetInfoAsync` before creating the helper. `CredentialManagement` uses the command you
choose for every call and never tries the other one on its own.

- If `credMgmt` is `true`, use the standard command (the default) and request the `CredentialManagement`
  permission. Leave out the RP ID so the token covers metadata and every relying party.
- Otherwise, if `Versions` includes `FIDO_2_1_PRE` and `credentialMgmtPreview` is `true`, pass
  `usePreviewCommand: true` for the CTAP 2.1 pre-release command. Use `ClientPin.GetPinTokenAsync` for a token
  without permissions. You can list and delete credentials, but only the standard command can update user information.

[PIN/UV auth tokens](pin-uv-auth-tokens.md) explains why the RP ID matters.

## The complete program

This `Program.cs` lists stored passkeys by relying party and shows how much space is left. Use a console project
with implicit `using` directives enabled. Connect only the YubiKey you want to inspect.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.Ctap2.CredentialManagement;
using Yubico.YubiKit.Ctap2.Credentials;
using Yubico.YubiKit.Ctap2.Pin;

var device = await YubiKeyManager.FindFirstAsync(
    interfaces: ConnectionType.HidFido | ConnectionType.SmartCard);

await using var session = await device.CreateCtap2SessionAsync();
var info = await session.GetInfoAsync();

bool hasStandardCommand = info.Options.GetValueOrDefault("credMgmt");
bool usePreviewCommand = !hasStandardCommand && info.Versions.Contains("FIDO_2_1_PRE") &&
    info.Options.GetValueOrDefault("credentialMgmtPreview");
if (!hasStandardCommand && !usePreviewCommand)
{
    Console.WriteLine("Credential management is unavailable.");
    return;
}

if (!info.Options.GetValueOrDefault("clientPin"))
{
    Console.WriteLine("Set a FIDO2 PIN first.");
    return;
}

using var clientPin = new ClientPin(session,
    info.PinUvAuthProtocols.Contains(2)
        ? new PinUvAuthProtocolV2()
        : new PinUvAuthProtocolV1());

byte[] token;
using (var pin = new ConsoleCredentialReader().ReadCredential(
           Ctap2CredentialOptions.ForCtap2Pin()))
{
    if (pin is null)
        return;

    token = usePreviewCommand
        ? await clientPin.GetPinTokenAsync(pin.Memory)
        : await clientPin.GetPinUvAuthTokenUsingPinAsync(
            pin.Memory, PinUvAuthTokenPermissions.CredentialManagement);
}

try
{
    using var credentials = new CredentialManagement(session, clientPin.Protocol, token, usePreviewCommand);

    var metadata = await credentials.GetCredentialsMetadataAsync();
    Console.WriteLine($"{metadata.ExistingResidentCredentialsCount} passkeys stored.");
    Console.WriteLine($"Room for about {metadata.MaxPossibleRemainingResidentCredentialsCount} more.");

    var parties = await credentials.EnumerateRelyingPartiesAsync();

    foreach (var party in parties.RelyingParties)
    {
        Console.WriteLine(party.RelyingParty.Id);

        using var stored = await credentials.EnumerateCredentialsAsync(party.RpIdHash);

        foreach (var credential in stored.Credentials)
        {
            var user = credential.User;
            Console.WriteLine($"  {user.DisplayName ?? user.Name ?? "(no name)"}");
            Console.WriteLine($"  {Convert.ToHexString(credential.CredentialId.Id.Span)}");
        }
    }
}
finally
{
    CryptographicOperations.ZeroMemory(token);
}
```

## What the program leaves to you

**How to ask for the PIN.** `ConsoleCredentialReader` masks the typing in a terminal and returns the PIN as UTF-8
bytes in a buffer that clears itself on disposal. When input is redirected it reads a `string` instead, which it
cannot clear. The reader's limits count characters, while the YubiKey counts code points and bytes, so they are only a
first check; the YubiKey makes the final decision. In a graphical application, follow
[Handling sensitive data](../../sdk-programming-guide/sensitive-data.md). The program makes one attempt; a wrong PIN
ends it with `CtapException`. If you loop, read `ClientPin.GetPinRetriesAsync` between attempts as shown in
[PIN and user verification](pin-and-user-verification.md#retries-and-blocking).

**Object lifetimes.** `ClientPin` disposes the protocol when it is disposed, and `CredentialManagement` borrows both
the protocol and the token, so the program declares `clientPin` before `credentials` and lets them be disposed in
the reverse order. The token belongs to the program, which clears it in `finally`. Each `CredentialEnumerationResult`
holds copies of what the YubiKey returned, including each credential's large-blob key, and clears them when disposed.

**What to show.** User names and RP IDs identify the person's accounts. Show them to the person who asked, and keep
them, and credential IDs, out of logs unless your logging policy allows them.

## Delete a credential

Deleting removes a discoverable credential from the YubiKey and frees its slot. The YubiKey cannot undo it, and the
relying party still lists the credential for the account until the person removes it there too; tell the person to
do that, or they may be offered a sign-in method that no longer exists.

Use the `credentials` helper inside the token's `try` block, while its token is valid. Supply the selected
`StoredCredentialInfo credential` from the listing and a `CancellationToken cancellationToken`. Use the program's
imports and confirm the person's choice before deleting.

```csharp
await credentials.DeleteCredentialAsync(credential.CredentialId, cancellationToken);
```

Deleting a credential does not delete data stored for it in the YubiKey's large-blob storage. If the credential had a
large-blob key, remove that entry first with `LargeBlobStorage.DeleteBlobAsync`, using a token that also has the
`LargeBlobWrite` permission.

## Update the user information

Updating replaces the name and display name stored with a credential, for example after the person renamed their
account. The user handle must stay the same; the YubiKey rejects a different one. A name or display name you leave
`null` or empty is removed from the credential, not kept. This changes only what the YubiKey shows in account
pickers; the relying party's account is unaffected. Use `credentials` inside the token's `try` block with the
same imports, selected `credential` and `cancellationToken` as for deletion.

```csharp
var renamed = new PublicKeyCredentialUserEntity(credential.User.Id, "alice@example.com", "Alice Example");
await credentials.UpdateUserInformationAsync(credential.CredentialId, renamed, cancellationToken);
```

`PublicKeyCredentialUserEntity` is in `Yubico.YubiKit.Ctap2.Credentials`. List the credentials again to see the
result.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| No matching YubiKey is connected | `FindFirstAsync` throws `InvalidOperationException` | Ask the person to insert one, or watch for it as described in [Finding and watching YubiKeys](../../sdk-programming-guide/finding-yubikeys.md). |
| Another session or program holds the YubiKey | `CreateCtap2SessionAsync` throws `ConnectionInUseException` | Dispose your other session or WebAuthn client, or ask the person to close the other program. |
| The YubiKey advertises neither command | The program stops before asking for the PIN. | Leave credential management out of the menu. |
| You call `UpdateUserInformationAsync` with `usePreviewCommand: true` | `NotSupportedException` before anything is sent | Offer updates only when `credMgmt` is `true`. |
| No PIN is set | `clientPin` is `false` | Set a PIN first; see [PIN and user verification](pin-and-user-verification.md). |
| Wrong PIN | `CtapException` with `CtapStatus.PinInvalid` | Ask again, showing the attempts left. |
| Too many wrong PINs in a row, or the PIN is blocked | `CtapStatus.PinAuthBlocked` or `CtapStatus.PinBlocked` | Ask for the YubiKey to be reinserted, or, when blocked, explain that only a reset helps. |
| A PIN change is required | `CtapStatus.PinPolicyViolation` from the token request, and `AuthenticatorInfo.ForcePinChange` is `true` | Change the PIN first. |
| The YubiKey holds no discoverable credentials | `RelyingParties` is empty. `ReportedTotal` is `0` for an explicit zero count or `null` for `NoCredentials`. | Check the list itself to decide whether there is anything to show. |
| The credential to delete or update no longer exists | `CtapException` with `CtapStatus.NoCredentials` | List the credentials again. |
| The token has expired or been replaced | `CtapException` with `CtapStatus.PinAuthInvalid` | Get a new token, which means asking for the PIN again. |
| A follow-up request during listing fails | The listing call throws; you get no partial list | Start the listing again. |

A failed or canceled delete or update does not prove that the YubiKey left the credential unchanged. List the
credentials again before you decide what to do next.

## Related

- [Yubico.YubiKit.Ctap2 README](../../../../src/Ctap2/README.md#get-an-assertion): credential-management results at
  package level.
- [FidoTool](../../../../src/Ctap2/examples/FidoTool/README.md#credentials): `credentials list` and
  `credentials delete`.
- [Migrating from v1: FIDO2](../../../migration/v1-to-v2.md#fido2).
