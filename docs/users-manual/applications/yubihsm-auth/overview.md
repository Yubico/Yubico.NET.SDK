# YubiHSM Auth

A YubiHSM 2 is Yubico's hardware security module. An application that uses it first authenticates with a
long-lived authentication key stored in the HSM, and both sides derive fresh session keys from that key for every
session. Usually the host derives its copy of the authentication key from a password each time. YubiHSM Auth moves
that key onto a YubiKey instead: the YubiKey stores it as a credential, protected by a credential password and, if
you choose, a touch, and calculates the session keys whenever your application asks. The long-lived key never
leaves the YubiKey, so a stolen password alone no longer opens the HSM.

Use YubiHSM Auth when people or services authenticate to a YubiHSM 2 and you want that authentication tied to a
physical key. The SDK's part is the YubiKey: storing and managing credentials and calculating session keys. Talking
to the YubiHSM 2 itself, through its connector, is the job of an HSM library such as Yubico's libyubihsm.

## How an authentication works

The YubiHSM 2 authentication protocol is based on SCP03, the GlobalPlatform secure channel, adapted to the HSM's
own command format. One authentication involves three parties:

1. Your application, through its HSM library, asks the YubiHSM 2 to open a session with a particular
   authentication key object and sends a random host challenge.
2. The YubiHSM 2 answers with its own challenge and a cryptogram that proves it holds the long-lived key.
3. Your application passes both challenges, the YubiHSM 2's cryptogram and the credential password to the
   YubiKey. The YubiKey checks the password, waits for a touch if the credential requires one, and returns three
   session keys: S-ENC, S-MAC and S-RMAC.
4. The HSM library uses the session keys to prove itself to the YubiHSM 2, then to encrypt and authenticate
   every command and response for the rest of the session.

The YubiKey and the YubiHSM 2 must hold the same long-lived key, or, for an asymmetric credential, each must know
the other's public key. Getting the keys onto both devices is called enrollment, and
[Credentials](credentials.md) explains it.

## What the YubiKey holds

- **Credentials**, up to 32. Each has a label, a long-lived key of one of two kinds, a 16-byte credential password,
  an optional touch requirement, and a count of the password attempts left. A symmetric credential holds two
  AES-128 keys; an asymmetric one, on firmware 5.6 and later, holds an elliptic-curve P-256 private key.
- **One management key**, 16 bytes, which authorizes adding and deleting credentials. Its factory value is 16
  zero bytes. [Management key](management-key.md) explains it.

Both secrets have eight attempts. Running out of credential-password attempts deletes that credential; running
out of management-key attempts blocks management until the application is reset.

## What you need

- The `Yubico.YubiKit.YubiHsm` package, which brings `Yubico.YubiKit.Core` with it. See
  [How to install](../../getting-started/how-to-install.md).
- A YubiKey with firmware 5.4.3 or later. Later features need later firmware:

  | Feature | Firmware | Gate |
  | --- | --- | --- |
  | YubiHSM Auth, symmetric credentials | 5.4.3 | `HsmAuthSession.Features.HsmAuth` |
  | Asymmetric credentials, `GetChallengeAsync` | 5.6.0 | `HsmAuthSession.Features.Asymmetric`, `HsmAuthSession.Features.GetChallenge` |
  | `GetChallengeAsync` with a credential password | 5.7.1 | `HsmAuthSession.Features.GetChallengeWithPassword` |
  | Changing a credential password | 5.8.0 | `HsmAuthSession.Features.PasswordChange` |

- The YubiHSM Auth application enabled. It is on by default on firmware 5.7 and later; on earlier firmware it
  must be turned on first. `DeviceCapabilities.HsmAuth` in the device information shows whether it is enabled,
  and [Enable and disable applications](../management/enable-and-disable-applications.md) shows how to turn it on.
- The smart card interface, over USB or NFC.
- For anything beyond managing credentials: a YubiHSM 2, its connector, and an HSM library.

## The YubiHSM Auth session

`device.CreateHsmAuthSessionAsync()` opens an `HsmAuthSession` over the smart card interface. Listing credentials
needs no secret, and `device.ListHsmAuthCredentialsAsync()` does it in one call. Every other operation takes the
secret it needs as an argument: the management key as a `ReadOnlyMemory<byte>`, and the credential password as a
`CredentialPassword`. The session remembers neither; each call presents its own. When the YubiKey rejects one, the
call throws `HsmAuthAuthenticationException`, whose `RetriesRemaining` says how many attempts are left. The
session makes one attempt per call and leaves any retry to you.

For credentials that require touch, set `SessionCreationOptions.UserPresencePrompt` when you create the session;
the session calls it before calculating session keys, as
[Session keys](session-keys.md#asking-for-the-touch) describes. The session can also run over a secure channel to
the YubiKey, like any smart-card application; see
[Secure channels](../../sdk-programming-guide/secure-channel.md).

## Pages in this section

- [Credentials](credentials.md): symmetric and asymmetric credentials, enrolling on both devices, the credential
  password, touch, retries, listing and deleting.
- [Session keys](session-keys.md): calculating the session keys for a YubiHSM 2 authentication, and what your
  application does with them.
- [Management key](management-key.md): what the management key authorizes, rotating it, retries, and resetting
  the application.

## Related

- [Yubico.YubiKit.YubiHsm README](../../../../src/YubiHsm/README.md): the package's operations and constraints in
  brief.
- [HsmAuthTool](../../../../src/YubiHsm/examples/HsmAuthTool/README.md): a command-line example that lists, adds,
  generates and deletes credentials, calculates session keys and changes the management key.
- [Migrating from v1: YubiHSM](../../../migration/v1-to-v2.md#yubihsm): credential passwords, retry exceptions and
  touch notification.
