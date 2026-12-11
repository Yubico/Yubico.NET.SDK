# YubiKey reference

This section describes the YubiKey itself rather than any one application: how a computer reaches it, the
command format the smart card applications share, and what a YubiKey reports about itself. Read it when an
application page refers to an interface, an APDU or a capability and you want the full picture.

- [USB and NFC interfaces](transports.md): the smart card, FIDO HID and OTP HID interfaces, which applications
  use each one, how the SDK names them, and what the operating system must provide.
- [APDUs](apdu.md): the command and response format of the smart card interface, status words, short and
  extended encoding, chaining, and the SDK's `ApduCommand` and `ApduResponse`.
- [Device information](device-information.md): serial number, firmware version, form factor, the
  applications supported and enabled on each transport, and configuration settings, read from discovery or
  live through the Management application.
