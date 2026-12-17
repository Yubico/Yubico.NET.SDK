# TLV

Most data that crosses the smart card interface is packed as TLV (tag, length, value): a tag that says what
an element is, the length of its value, and the value itself. You meet it when you read or write a PIV data
object with `GetObjectAsync` and `PutObjectAsync`, when you decode the device information a YubiKey returns,
when you read a protocol specification that describes a command's data, and when you send your own commands
through [raw access](../sdk-programming-guide/raw-access.md). Certificates and public keys are TLV too, in
the ASN.1 DER form. This page explains how tags and lengths are encoded, and how to read and build TLV data
with the SDK's `TlvReader` and `TlvWriter`.

## One element

Here is one element:

```text
08 04 72 26 9A 33
```

The tag is `08`, the length is `04`, and the four bytes `72 26 9A 33` are the value. A reader that knows the
data's layout, its schema, sees tag `08`, reads the length, takes that many bytes, and moves on to the next
element. That is what makes TLV useful: elements of different and varying sizes can follow each other in one
buffer, optional elements can be left out, and a reader can skip elements it does not know.

The tag names what the value means. In ASN.1 DER, the encoding used by certificates, the tag names a data
type instead: `02` is always an INTEGER, whether it is an RSA modulus or a serial number. The YubiKey
applications mostly use tags that name the field: in a PIV public key, `81` is the RSA modulus and `82` the
public exponent.

## Tags

The YubiKey applications use BER-TLV, which ISO 7816-4 adopts from ASN.1 BER. A tag is one byte, unless the
low five bits of its first byte are all set (`xx11111`), in which case the tag continues into the next byte.
`5F` and `7F` are therefore the first byte of two-byte tags such as `5F50` or `7F49`, while `53` and `7C` are
complete one-byte tags.

Each byte after the first sets its top bit if yet another byte follows, so a tag can run to three bytes or
more. The SDK's TLV types handle tags of one to four bytes. You pass a tag as an `int` that holds its bytes in
order, written as the specification writes them: `0x7C`, `0x5F50`, `0x5FC105`.

PIV data objects are named by three-byte identifiers, such as `5F C1 05` for the certificate in slot 9A. When
you read or write an object, the identifier travels as the value of a `5C` element. The object's own name is
not a tag inside the data.

## Lengths

A length below 128 is one byte. A larger length starts with a byte `8x`, where `x` says how many length bytes
follow:

| Value length | Encoded length | Example |
| --- | --- | --- |
| 0 to 127 | One byte | `20` for 32 |
| 128 to 255 | `81` and one byte | `81 A7` for 167 |
| 256 to 65,535 | `82` and two bytes | `82 01 00` for 256 |
| 65,536 to 16,777,215 | `83` and three bytes | `83 01 83 B0` for 99,248 |
| 16,777,216 and up | `84` and four bytes | `84 01 00 00 00` for 16,777,216 |

The length counts bytes, not items: a value holding two 4-byte integers has length 8. A length of zero is
valid and means the element has no value. The SDK writes every length in the shortest form. It reads any
definite length up to `int.MaxValue`, including a long form that is longer than it needs to be, such as
`81 05` for 5. It rejects the indefinite-length form `80`, which the YubiKey applications do not use, and any
length that starts with a byte from `85` to `FF`.

## Nesting

A value can itself be a sequence of TLV elements. PIV's GENERAL AUTHENTICATE command, for example, sends a
`7C` template whose value holds the elements of the request:

```text
7C 0A                      template, 10 bytes
   81 08 3D 12 ... 0D      challenge, 8 bytes
```

Reading nested data is two steps: read the outer element, then read its value as a new sequence. Building it
means writing the inner elements inside the outer one; the outer length is the size of everything inside it,
headers included, which is why the template above is `0A` (10) bytes long and not 8.

## The SDK's TLV types

The types are in `Yubico.YubiKit.Core.Utilities`:

| Type | What it does |
| --- | --- |
| `TlvReader` | Reads elements from bytes you already have. `TryRead` walks them in order, `ReadValue(tag)` reads the next element and checks that it has the tag you expect, and `ThrowIfNotEmpty` checks that nothing is left over. `GetValue(tag)` and `TryGetValue(tag, out value)` look up one element by tag anywhere in the input. |
| `TlvElement` | One element returned by `TryRead`: its `Tag`, its `Value`, and its `EncodedValue`, which is the whole element with tag and length. |
| `TlvReaderOptions` | Set `AllowDuplicateTags` for a format in which a tag may repeat and the last occurrence should win. |
| `TlvWriter` | Builds an encoding. `Write(tag, value)` writes one element, and `PushNested(tag)` starts a constructed element that ends when you dispose the scope it returns. `WrittenSpan` and `WrittenMemory` show the result, and `Encode()` copies it. |

Read in order with `ReadValue` when the specification fixes the order of the elements, and look elements up
with `GetValue` or `TryGetValue` when it does not. A lookup searches the whole input, including elements you
have already read, and does not move the reader. Neither kind of method looks inside a constructed value: to
read nested elements, create a new `TlvReader` over the outer element's value.

`TryRead` returns repeated tags each time they occur, so a list that repeats a tag reads normally. A lookup is
stricter. If the tag you look up occurs more than once, `GetValue` and `TryGetValue` throw, because a repeated
field usually means the data is not what you expected. Pass `new TlvReaderOptions { AllowDuplicateTags = true }`
when the format allows the repeat.

### When the data is wrong

The reader throws `FormatException` for anything it cannot accept:

- The data is malformed: a tag, length or value is cut short, a tag is longer than four bytes, or a length
  uses a form the SDK rejects.
- The element is not the one you asked for: `ReadValue` finds a different tag or nothing left, or `GetValue`
  does not find the tag.
- A tag you look up occurs more than once, unless you allowed it.
- `ThrowIfNotEmpty` finds bytes left over.

The message names the tag and the byte offset, never the value bytes, so it is safe to log. A lookup checks
the whole input, so malformed data anywhere throws, even after the element you asked for.

Application sessions report a malformed response from the YubiKey as `BadResponseException`, from
`Yubico.YubiKit.Core`, with the reader's `FormatException` as its inner exception. When you parse a response
to a raw APDU yourself, do the same: catch `FormatException` around the reader calls and throw
`new BadResponseException(message, ex)`, so your callers handle one exception for a bad reply.

The reader checks that the data is well formed as TLV, not that it follows a particular schema. After reading,
check that each value has the length the schema requires. The writer throws `ArgumentException` for a tag that
is not well formed, such as `0x1F` on its own, and writes nothing.

### Who owns the bytes

The reader never copies. Every value it returns, and every `TlvElement`, is a slice of the bytes you gave it,
so it changes if you change that buffer and reads zeros once you clear it. Copy what you keep with `ToArray()`.
When the input is secret, clear it after reading, and clear your copies when you are done with them.

`TlvReader`, `TlvElement` and the `ReadOnlySpan<byte>` values they return are `ref struct` types. None of
them can be stored in a field or kept across an `await`. Read everything you need from a response, copy out
what you keep, and only then await the next operation.

The writer is the opposite. It copies everything you write into a buffer it owns, and disposing it clears that
buffer; when the buffer grows, the writer clears the old one. `WrittenSpan` and `WrittenMemory` are views of
the buffer, valid until the next write or until you dispose the writer. An `ApduCommand` keeps a reference to
the memory you give it, so keep the writer undisposed until the command has been sent. `Encode()` returns a
copy that you own; clear it when it holds a secret. The writer never clears the buffers you passed to it.

## Sample: reading and building nested TLV

`PivSession.GetObjectAsync` returns the contents of a PIV data object, which are themselves TLV. For a
certificate object they are a `70` element with the certificate, a `71` element saying whether it is
compressed, and an `FE` element that is always empty. This fragment reads such contents in order, looks up the
certificate by its tag, and then builds the `7C` template shown above. Three placeholder bytes take the place
of the certificate and eight of the challenge, so it runs without a YubiKey.

```csharp
using Yubico.YubiKit.Core.Utilities;

// Contents of a certificate object, as GetObjectAsync returns them.
byte[] contents = [0x70, 0x03, 0x30, 0x01, 0x00, 0x71, 0x01, 0x00, 0xFE, 0x00];

var reader = new TlvReader(contents);
while (reader.TryRead(out TlvElement element))
{
    Console.WriteLine($"Tag {element.Tag:X2}, {element.Value.Length} bytes");
}

// A lookup searches the whole input, even after TryRead has reached the end.
Console.WriteLine(reader.TryGetValue(0x70, out ReadOnlySpan<byte> certificate)
    ? $"Certificate: {certificate.Length} bytes"
    : "No certificate.");

// Build 7C { 81 challenge }. Disposing the scope writes the 7C element's length.
byte[] challenge = [0x3D, 0x12, 0xD6, 0x71, 0xF7, 0x32, 0x75, 0x0D];
using var writer = new TlvWriter();
using (writer.PushNested(0x7C))
{
    writer.Write(0x81, challenge);
}

Console.WriteLine(Convert.ToHexString(writer.WrittenSpan)); // 7C0A81083D12D671F732750D
```

None of these bytes is secret, so the fragment clears nothing. To read the certificate itself, use
`PivSession.GetCertificateAsync`, which decodes this structure for you.

## DER and ASN.1

`TlvReader` and `TlvWriter` handle the TLV framing that YubiKey applications use. They do not check the
stricter DER rules or decode ASN.1 types such as INTEGER and OBJECT IDENTIFIER. For certificates, keys in
SubjectPublicKeyInfo or PKCS #8 form, signatures and other DER data, use `AsnReader` and `AsnWriter` from
`System.Formats.Asn1`.

## Related

- [Reading and writing TLV data](../../usage/tlv-processing.md): more samples, including writing a command for
  a raw APDU, OpenPGP header lists, and the full [memory ownership](../../usage/tlv-processing.md#memory-ownership)
  rules.
- [APDUs](../yubikey-reference/apdu.md): the commands and responses that carry TLV data.
- [Core README: read and write TLV data](../../../src/Core/README.md#read-and-write-tlv-data): the types at
  package level.
