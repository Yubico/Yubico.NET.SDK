# Reading and writing TLV data

YubiKey applications exchange most command and response data as ISO 7816-4 BER-TLV data objects: a tag, a
length, and a value, where the value of a constructed object is itself a sequence of TLV objects. Core provides
two types in `Yubico.YubiKit.Core.Utilities` for this data:

- `TlvReader` reads elements from bytes you already have, such as `ApduResponse.Data`. It borrows the bytes and
  never copies them.
- `TlvWriter` builds an encoding in a buffer that it owns and clears when you dispose it.

You need these types when you send raw APDUs, for example through `RawSmartCardSession`, or when you decode
data that an application session returns as raw bytes. Application sessions build and parse their own
commands, so ordinary use of an application package does not need them.

The examples below assume these directives:

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Core.Utilities;
```

## Tags and lengths

A tag is passed and returned as an `int` that holds the tag's raw big-endian bytes, 1 to 4 of them: `0x7C`,
`0x5F48`, `0x7F49`, `0xBF21`, `0x5FC105`. Use the values from the application's specification as written.

Lengths are definite: one byte from `0x00` to `0x7F`, or `0x81` to `0x84` followed by 1 to 4 length bytes.
The reader accepts long-form lengths that are longer than needed, such as `81 05`. The writer always writes
the shortest form.

## Read a response in order

When the specification fixes the order of the elements, read them with `ReadValue`. It returns the value of
the next element and throws `FormatException` if no element is left or the next element has a different
tag. Call `ThrowIfNotEmpty` when the response must not contain anything after the elements you read.

```csharp
// data: the response to a GENERAL AUTHENTICATE that returns 7C { 82 <response> }.
var outer = new TlvReader(data);
ReadOnlySpan<byte> template = outer.ReadValue(0x7C);
outer.ThrowIfNotEmpty();

var inner = new TlvReader(template);
ReadOnlySpan<byte> cryptogram = inner.ReadValue(0x82);
inner.ThrowIfNotEmpty();
```

The reader does not look inside a constructed value. To read nested elements, create a new reader over the
value, as the example does for `template`.

To walk a list whose elements you do not know in advance, call `TryRead` until it returns `false`. A
`TlvElement` gives the element's `Tag`, its `Value`, and its `EncodedValue`, which is the complete element:
tag, length and value.

```csharp
// data: a list of credential entries, each a 72 element.
var reader = new TlvReader(data);
var names = new List<string>();
while (reader.TryRead(out TlvElement element))
{
    if (element.Tag == 0x72)
        names.Add(System.Text.Encoding.UTF8.GetString(element.Value));
}
```

`TryRead` returns `false` only at the end of the data; a malformed element throws. Repeated tags are returned
each time they occur, so lists that repeat a tag read normally.

## Look up an element by tag

When the order does not matter, look an element up by its tag. `GetValue` throws `FormatException` if
the tag is missing; `TryGetValue` returns `false` instead, and returns `true` for an element that is present
with an empty value.

```csharp
// data: device fields such as 02 <serial> 05 <version>, in any order.
var reader = new TlvReader(data);
ReadOnlySpan<byte> version = reader.GetValue(0x05);
int? serial = reader.TryGetValue(0x02, out ReadOnlySpan<byte> serialBytes) && serialBytes.Length == 4
    ? System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(serialBytes)
    : null;
```

The reader returns raw value bytes, and each application defines how a number is encoded in them. Decode fixed-width
integers with `BinaryPrimitives` from `System.Buffers.Binary`, as the example does, and encode them the same way
before you pass the bytes to `TlvWriter.Write`.

A lookup checks the whole input, including elements you have already read, and does not move the reader's
position. Because it checks everything, malformed data anywhere in the input throws, even after the element
you asked for.

If the tag you look up occurs more than once, the lookup throws `FormatException`, because a repeated
field usually means the response is not what you expect. When the format allows a repeated field and the last
one should win, pass `TlvReaderOptions`:

```csharp
var reader = new TlvReader(data, new TlvReaderOptions { AllowDuplicateTags = true });
ReadOnlySpan<byte> lastValue = reader.GetValue(0x05);
```

The option affects lookups only. Repeats of tags you never look up are not checked.

## Finish reading before you await

`TlvReader` and `TlvElement` are `ref struct` types, and every value they return is a `ReadOnlySpan<byte>`.
None of these can be kept across an `await` or stored in a field. Parse the response in a synchronous method,
copy out what you keep, and await afterwards:

```csharp
static byte[] ParseCryptogram(ReadOnlySpan<byte> data)
{
    var outer = new TlvReader(data);
    var inner = new TlvReader(outer.ReadValue(0x7C));
    outer.ThrowIfNotEmpty();
    ReadOnlySpan<byte> cryptogram = inner.ReadValue(0x82);
    inner.ThrowIfNotEmpty();

    // Copy only after every check has passed, so a malformed response leaves no copy behind.
    return cryptogram.ToArray();
}
```

Parsing the whole response before the next command also means that a malformed response is rejected before
anything else is sent to the device.

## Write a command

Create a `TlvWriter` with `using`, write the elements, and pass `WrittenMemory` as the command data. Write
constructed elements with `PushNested`; disposing the returned scope writes the element's length.

```csharp
// raw: an open RawSmartCardSession with the application selected; challenge: the bytes to send.
using var writer = new TlvWriter();
using (writer.PushNested(0x7C))
{
    writer.Write(0x82, []);
    writer.Write(0x81, challenge);
}

var command = new ApduCommand(0x00, 0x87, 0x03, 0x9B, writer.WrittenMemory);
ApduResponse response = await raw.TransmitAndReceiveAsync(command, cancellationToken: cancellationToken);
```

`ApduCommand` keeps a reference to `WrittenMemory`, not a copy. Keep the writer undisposed until the
exchange has finished: in the example the writer's `using` declaration covers the `await`. A writer
disposed early leaves the command with zeros.

For a command with a single element, the constructor writes it: `using var writer = new TlvWriter(0x71, name);`.
Write an empty value with `writer.Write(tag, [])`.

Scopes nest and must be closed in reverse order, which `using` blocks do for you. `WrittenSpan`,
`WrittenMemory` and `Encode` throw `InvalidOperationException` while a scope is open.

Two methods write bytes that are not one complete element:

- `WriteHeader(tag, length)` writes only a tag and a length. Use it for formats that list tags and lengths
  without values, such as an OpenPGP extended header list (`7F48`), or write the value next with `WriteRaw`.
- `WriteRaw(bytes)` appends bytes unchanged, such as an element you read earlier (`element.EncodedValue`) or
  a value written after `WriteHeader`. The writer does not check them.

```csharp
// privateKey: the key parts, already concatenated in the order 7F48 lists them.
using var writer = new TlvWriter();
using (writer.PushNested(0x4D))
{
    writer.Write(0xB6, []);
    using (writer.PushNested(0x7F48))
    {
        writer.WriteHeader(0x92, privateKey.Length);
    }

    writer.Write(0x5F48, privateKey);
}
```

A tag that is not well formed, for example `0x1F` on its own, throws `ArgumentException` and writes nothing.

## Memory ownership

| What | Owner | What you do |
| --- | --- | --- |
| Input to `TlvReader` | You | The reader never copies or clears it. Values are slices of it; clear the input when you are done if it holds secrets. |
| Values returned by the reader | You, through the input | Copy what you keep with `ToArray()`. A copy of secret data is yours to clear. |
| Data passed to `Write`, `WriteRaw` or the constructor | You | The writer copies it. Clear your own buffer when it holds secrets. |
| The writer's buffer | The writer | Dispose the writer. `Dispose` clears the buffer, and the writer clears its old buffer whenever it grows. |
| `WrittenSpan` and `WrittenMemory` | The writer | A view that is valid until the next write or `Dispose`. After either it can read zeros. |
| The array returned by `Encode()` | You | A new copy. Clear it with `CryptographicOperations.ZeroMemory` when it holds secrets. |

The writer does not use `ArrayPool`, so a view kept too long reads zeros, never another caller's data.

Use `Encode()` only when the bytes must outlive the writer, and clear the copy yourself:

```csharp
byte[] encoded;
using (var writer = new TlvWriter(0x88, secretKey))
{
    encoded = writer.Encode();
}

try
{
    // Use encoded here, for example as command data that you send later.
}
finally
{
    CryptographicOperations.ZeroMemory(encoded);
}
```

Writing to a disposed writer, or reading its output, throws `ObjectDisposedException`. The writer is not
thread safe.

## Errors

The reader throws `FormatException` for any malformed input: a truncated tag, length or value; a tag longer
than 4 bytes; an indefinite length (`0x80`); a length byte from `0x85` to `0xFF`; or a length larger than
`int.MaxValue`. It also throws it for a missing or unexpected tag from `ReadValue` or `GetValue`, for a
repeated tag from a lookup, and for leftover bytes from `ThrowIfNotEmpty`. Messages name the tag and byte
offset, never value bytes, so they are safe to log.

Application sessions report a malformed device response as `BadResponseException` (namespace
`Yubico.YubiKit.Core`) and keep the reader's `FormatException` as an inner exception. When you parse a response
from a raw APDU yourself and want the same contract, catch `FormatException` around the reader calls and throw
`new BadResponseException(message, ex)`.

The reader does not move when a `Read` method throws, and the `Get` methods never move it.

## DER and ASN.1

These types read and write the TLV framing that YubiKey applications use. They do not check DER rules, decode
ASN.1 types such as INTEGER or OBJECT IDENTIFIER, or handle indefinite lengths. For X.509 certificates, keys in
SubjectPublicKeyInfo or PKCS #8 form, signatures and other DER data, use `AsnReader` and `AsnWriter` from
`System.Formats.Asn1`.
