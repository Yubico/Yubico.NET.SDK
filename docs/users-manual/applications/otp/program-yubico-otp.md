# OTP: Program a Yubico OTP slot

This page builds a console program that programs one slot of a YubiKey with a new Yubico OTP credential: a public
ID based on the YubiKey's serial number, and a freshly generated private ID and AES key. Afterwards, touching the
YubiKey types OTPs that your validation service can check once it has the secrets. Read
[Yubico OTP](yubico-otp.md) first if you have not decided where the OTPs will be validated.

## Before you start

You need:

- .NET 10 and the `Yubico.YubiKit.YubiOtp` package, installed as in the [OTP overview](overview.md#what-you-need).
- A YubiKey with firmware 5.0 or later and the OTP application enabled.
- A slot you may overwrite. Programming replaces the slot's configuration and its secrets for good, and on a new
  YubiKey slot 1 holds the factory credential that YubiCloud knows. Use slot 2 unless you mean to replace it.
- The slot's access code, if it has one. This program assumes it has none; [Slots](slots.md#access-codes) shows
  how to pass one.
- A way to hand the private ID and AES key to your validation service securely. The program marks the place.

## What the YubiKey does

`PutConfigurationAsync` sends the whole configuration to the slot in one write: the public ID, private ID, AES key
and typing settings, and the new access code if you give one. The YubiKey replaces whatever the slot held. From
then on, a touch of the right length makes the YubiKey build an OTP from those values and type it.

The public ID here starts with `FF 00`, followed by the YubiKey's serial number in four bytes, most significant
byte first. This is also the layout `yk` and OtpTool use for `--serial-public-id`. In ModHex it
starts with `vv`, which is the prefix YubiCloud requires for credentials uploaded by their owners, and the serial
number keeps it unique across your YubiKeys. If your validation service assigns public IDs, use its value instead.

The session reads the serial number with `GetSerialNumberAsync`, through the OTP application itself. If you
use `yk` or OtpTool with an assigned ID, replace `--serial-public-id` with `--public-id` for hexadecimal or
`--public-id-modhex` for [ModHex](../../support/text-encodings.md#modhex-for-yubico-otp). The distinction
matters: `cb` represents the byte `CB` in hexadecimal but `01` in ModHex.

## The complete program

Connect only the YubiKey you intend to change. This `Program.cs` uses slot 2 and asks before replacing an existing
configuration. Change `Slot.Two` to `Slot.One` to use the other slot, and update the slot number in the messages.

```csharp
using System.Buffers.Binary;
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.YubiOtp;

var device = await YubiKeyManager.FindFirstAsync(
    interfaces: ConnectionType.HidOtp | ConnectionType.SmartCard);

await using var session = await device.CreateYubiOtpSessionAsync();
const Slot slot = Slot.Two;

if (session.GetConfigState().IsConfigured(slot))
{
    Console.Write("Slot 2 is already programmed. Type REPLACE to overwrite it: ");
    if (Console.ReadLine() != "REPLACE")
        return;
}

int serial = await session.GetSerialNumberAsync();
byte[] publicId = new byte[6];
publicId[0] = 0xFF;
BinaryPrimitives.WriteInt32BigEndian(publicId.AsSpan(2), serial);

byte[] privateId = RandomNumberGenerator.GetBytes(6);
byte[] aesKey = [];

try
{
    aesKey = RandomNumberGenerator.GetBytes(16);

    using var config = new YubiOtpSlotConfiguration(publicId, privateId, aesKey);
    await session.PutConfigurationAsync(slot, config);

    // Register the three values with your validation service before clearing them.
    Console.WriteLine($"Slot 2 programmed. Public ID (ModHex): {ModHex.Encode(publicId)}");
}
finally
{
    CryptographicOperations.ZeroMemory(privateId);
    CryptographicOperations.ZeroMemory(aesKey);
}
```

The displayed public ID matches the first 12 characters the YubiKey types. See
[Text encodings](../../support/text-encodings.md#modhex-for-yubico-otp) for the mapping.

## What the program leaves to you

**Registering the secrets.** After programming the slot and before clearing the generated secrets, send the
public ID, private ID and AES key to the validation service over an encrypted connection. Associate the public
ID with the person's account.
Decide what happens when that fails: the slot already holds the new credential, so either retry the
registration or program the slot again.

**Typing settings.** The configuration starts with Enter after the OTP. Change it before
`PutConfigurationAsync`, for example with `config.AppendCr(false)`.
[Yubico OTP](yubico-otp.md#before-you-program-a-slot) lists the other settings.

**Protecting the slot.** To stop anyone from overwriting the credential later, pass a six-byte `accessCode` to
`PutConfigurationAsync`. Store the code; without it, nobody can change the slot again.

**Clearing the secrets.** The configuration copies the values you give it and clears its copies when you dispose
it. The program clears its own arrays in `finally`, after the write and the registration have finished.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| No matching YubiKey is connected | `FindFirstAsync` throws `InvalidOperationException`. | Ask the person to insert a YubiKey. |
| Another program, or another session in yours, is using the YubiKey | `CreateYubiOtpSessionAsync` throws `ConnectionInUseException`. | Close the other program or dispose the other session, then try again. |
| A value has the wrong length | The `YubiOtpSlotConfiguration` constructor throws `ArgumentException`: the public ID must be at most 16 bytes, the private ID 6 and the AES key 16. | Fix the input. Nothing was sent. |
| The slot has an access code that you did not pass, or passed wrongly | The write fails and the slot keeps its old configuration. Over the smart card interface, `PutConfigurationAsync` throws `InvalidOperationException`. | Ask for the access code and pass it as `currentAccessCode`. |
| The serial number cannot be read | `GetSerialNumberAsync` fails. | Use a public ID from your validation service instead. |
| Registration with the validation service fails | Nothing from the SDK: the slot is already programmed. | Retry the registration while you still hold the secrets, or program the slot again. |

## Related

- [Yubico OTP](yubico-otp.md): what the OTP contains and how a service checks it.
- [OtpTool](../../../../src/YubiOtp/examples/OtpTool/README.md): `yubiotp SLOT` programs a slot the same way.
- [Yubico.YubiKit.YubiOtp README](../../../../src/YubiOtp/README.md): the configuration types and their
  constraints.
