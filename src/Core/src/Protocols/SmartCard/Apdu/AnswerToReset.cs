// Copyright 2025 Yubico AB
//
// Licensed under the Apache License, Version 2.0 (the "License").
// You may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

using System.Security.Cryptography;
namespace Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;

public class AnswerToReset
{
    private readonly byte[] _bytes;

    internal ReadOnlySpan<byte> Bytes => _bytes;

    public AnswerToReset(ReadOnlySpan<byte> bytes)
    {
        _bytes = bytes.ToArray();
    }

    public override bool Equals(object? obj) =>
        obj switch
        {
            AnswerToReset atr => this == atr,
            _ => false
        };

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.AddBytes(_bytes);
        return hash.ToHashCode();
    }

    public override string ToString() => BitConverter.ToString([.. _bytes]);

    public static bool operator ==(AnswerToReset? l, AnswerToReset? r) =>
        (l, r) switch
        {
            (AnswerToReset _, null) => false,
            (null, AnswerToReset _) => false,
            (AnswerToReset left, AnswerToReset right) => left._bytes.Length == right._bytes.Length && CryptographicOperations.FixedTimeEquals(left._bytes.AsSpan(), right._bytes.AsSpan()),
            (null, null) => true
        };

    public static bool operator !=(AnswerToReset? l, AnswerToReset? r) => !(l == r);
}
