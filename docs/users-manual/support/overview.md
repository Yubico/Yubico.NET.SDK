# Supporting routines

The YubiKey applications share a few data formats and text encodings. This section explains each one once,
with the SDK types that read and write it.

- [TLV](tlv.md): the tag-length-value encoding inside most smart card data, such as PIV data objects and
  device information, and the SDK's `TlvReader` and `TlvWriter`.
- [Text encodings: Base32 and ModHex](text-encodings.md): Base32 for OATH secrets and ModHex for Yubico OTP,
  why each exists, and what the SDK provides for them.
