// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using System.Buffers;
using System.Security.Cryptography;
using System.Text;

namespace Yubico.YubiKit.Cli.Shared.Output;

/// <summary>
/// Owns credential bytes for the shortest practical CLI lifetime and zeros them on disposal.
/// </summary>
/// <remarks>
/// Implements <see cref="IMemoryOwner{T}"/> so prompted credentials flow directly into SDK
/// surfaces that take ownership of a secret buffer, including
/// <c>ICredentialPrompt.RequestSecretAsync</c>. <see cref="Memory"/> is always sized
/// <b>exactly</b> to the secret: the SDK transmits the whole of it, so a longer buffer would
/// send trailing padding as part of the credential.
/// </remarks>
public sealed class SecureCredential : IMemoryOwner<byte>
{
    /// <summary>Sentinel returned by the read helpers when the user abandoned the prompt.</summary>
    private const int Declined = -1;
    private byte[]? _buffer;
    private readonly int _length;
    private readonly ArrayPool<byte>? _pool;

    private delegate int CredentialReader(Span<byte> buffer);

    private SecureCredential(byte[] buffer, int length, ArrayPool<byte>? pool = null)
    {
        _buffer = buffer;
        _length = length;
        _pool = pool;
    }

    /// <summary>
    /// Gets the credential bytes, sized exactly to the secret.
    /// </summary>
    /// <remarks>
    /// Mirrors <c>DisposableArrayPoolBuffer.Memory</c> in Core, which is the shape SDK surfaces
    /// taking ownership of a secret expect. Callers must not mutate the contents.
    /// </remarks>
    public Memory<byte> Memory
    {
        get
        {
            var buffer = _buffer;
            ObjectDisposedException.ThrowIf(buffer is null, this);
            return buffer.AsMemory(0, _length);
        }
    }

    /// <summary>
    /// Encodes a non-empty string as UTF-8 and owns the resulting bytes until disposal.
    /// </summary>
    /// <param name="value">The non-empty credential text to encode.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="value"/> is <see langword="null"/> or empty.
    /// </exception>
    /// <remarks>
    /// Disposal clears the encoded bytes, but the source string cannot be cleared from managed
    /// memory. Prefer an interactive prompt when the credential was not already supplied as text.
    /// </remarks>
    public static SecureCredential FromUtf8String(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            throw new ArgumentException("Credential value cannot be empty.", nameof(value));
        }

        var bytes = Encoding.UTF8.GetBytes(value);
        return new SecureCredential(bytes, bytes.Length);
    }

    /// <summary>
    /// Prompts for a credential, encoding interactive text as UTF-8 or reading raw bytes from
    /// redirected standard input after removing line endings.
    /// </summary>
    /// <returns>
    /// The credential, or <see langword="null"/> if the user declined to supply one — either by
    /// pressing Escape, pressing Enter with an empty entry, or supplying an empty line or
    /// end-of-input on redirected input.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// Interactive input contains invalid Unicode text, or the interactive UTF-8 encoding or
    /// redirected raw input exceeds <paramref name="maxByteLength"/> bytes.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="label"/> is <see langword="null"/>, empty, or consists only of white-space characters.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="maxByteLength"/> is less than one.
    /// </exception>
    /// <remarks>
    /// <see langword="null"/> means exactly one thing: no credential was supplied. It never
    /// signals an input error. This mirrors the <c>ICredentialPrompt</c> contract so console
    /// prompts and SDK prompts agree on what a declined credential looks like.
    /// The limit counts encoded bytes, not UTF-16 code units or Unicode code points. Interactive
    /// input validates surrogate pairs but does not normalize text; redirected input is not
    /// validated as UTF-8. Applet-specific credential rules remain the caller's responsibility.
    /// Reads are synchronous and have no cancellation-token or native-input interruption contract.
    /// </remarks>
    public static SecureCredential? Prompt(string label, int maxByteLength = 128)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxByteLength);

        return ReadWithPooledBuffer(
            maxByteLength,
            ArrayPool<byte>.Shared,
            buffer => Console.IsInputRedirected
                ? ReadRedirectedInput(buffer, Console.OpenStandardInput())
                : ReadMaskedConsoleInput(
                    label,
                    buffer,
                    () => Console.ReadKey(intercept: true)));
    }

    public void Dispose()
    {
        var buffer = Interlocked.Exchange(ref _buffer, null);
        if (buffer is null)
        {
            return;
        }

        CryptographicOperations.ZeroMemory(buffer);
        _pool?.Return(buffer);
    }

    internal byte[] DangerousGetBufferForTesting() =>
        _buffer ?? throw new ObjectDisposedException(nameof(SecureCredential));

    internal static SecureCredential? FromConsoleKeysForTesting(
        IReadOnlyList<ConsoleKeyInfo> keys,
        int maxByteLength = 128,
        ArrayPool<byte>? pool = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxByteLength);

        var index = 0;
        pool ??= ArrayPool<byte>.Shared;
        return ReadWithPooledBuffer(
            maxByteLength,
            pool,
            buffer => ReadMaskedConsoleInput(
                label: string.Empty,
                buffer,
                () => keys[index++],
                writePrompt: false));
    }

    internal static int ReadMaskedConsoleInputForTesting(
        IReadOnlyList<ConsoleKeyInfo> keys,
        byte[] buffer)
    {
        var index = 0;
        return ReadMaskedConsoleInput(
            label: string.Empty,
            buffer,
            () => keys[index++],
            writePrompt: false);
    }

    /// <summary>
    /// Reads a masked line of console input.
    /// </summary>
    /// <returns>
    /// The number of bytes written to <paramref name="buffer"/>, or <see cref="Declined"/> if
    /// the user pressed Escape to abandon the prompt.
    /// </returns>
    private static int ReadMaskedConsoleInput(
        string label,
        Span<byte> buffer,
        Func<ConsoleKeyInfo> readKey,
        bool writePrompt = true)
    {
        if (writePrompt)
        {
            Console.Error.Write($"{label}: ");
        }

        var length = 0;
        var pendingHighSurrogate = '\0';

        try
        {
            while (true)
            {
                var key = readKey();
                if (key.Key is ConsoleKey.Enter)
                {
                    if (pendingHighSurrogate is not '\0')
                    {
                        pendingHighSurrogate = '\0';
                        throw new InvalidOperationException("Credential contains malformed UTF-16 input.");
                    }

                    if (writePrompt)
                    {
                        Console.Error.WriteLine();
                    }

                    return length;
                }

                if (key.Key is ConsoleKey.Escape)
                {
                    pendingHighSurrogate = '\0';
                    CryptographicOperations.ZeroMemory(buffer);
                    if (writePrompt)
                    {
                        Console.Error.WriteLine();
                    }

                    return Declined;
                }

                if (key.Key is ConsoleKey.Backspace)
                {
                    if (pendingHighSurrogate is not '\0')
                    {
                        pendingHighSurrogate = '\0';
                    }
                    else if (length > 0)
                    {
                        var scalarStart = length - 1;
                        while (scalarStart > 0 && IsUtf8ContinuationByte(buffer[scalarStart]))
                        {
                            scalarStart--;
                        }

                        CryptographicOperations.ZeroMemory(buffer[scalarStart..length]);
                        length = scalarStart;
                    }

                    continue;
                }

                if (char.IsControl(key.KeyChar))
                {
                    // A control key interrupts a partially entered surrogate pair.
                    pendingHighSurrogate = '\0';
                    continue;
                }

                Rune scalar;
                if (pendingHighSurrogate is not '\0')
                {
                    if (!Rune.TryCreate(pendingHighSurrogate, key.KeyChar, out scalar))
                    {
                        pendingHighSurrogate = '\0';
                        throw new InvalidOperationException("Credential contains malformed UTF-16 input.");
                    }

                    pendingHighSurrogate = '\0';
                }
                else if (char.IsHighSurrogate(key.KeyChar))
                {
                    pendingHighSurrogate = key.KeyChar;
                    continue;
                }
                else if (char.IsLowSurrogate(key.KeyChar))
                {
                    pendingHighSurrogate = '\0';
                    throw new InvalidOperationException("Credential contains malformed UTF-16 input.");
                }
                else
                {
                    scalar = new Rune(key.KeyChar);
                }

                var byteCount = scalar.Utf8SequenceLength;
                if (length + byteCount > buffer.Length)
                {
                    throw new InvalidOperationException("Credential value is too long.");
                }

                length += scalar.EncodeToUtf8(buffer[length..]);
            }
        }
        catch
        {
            CryptographicOperations.ZeroMemory(buffer);
            throw;
        }
    }

    private static bool IsUtf8ContinuationByte(byte value) => (value & 0b1100_0000) == 0b1000_0000;

    private static SecureCredential? ReadWithPooledBuffer(
        int maxByteLength,
        ArrayPool<byte> pool,
        CredentialReader readCredential)
    {
        var buffer = pool.Rent(maxByteLength);
        var wasOwnershipTransferred = false;

        try
        {
            var length = readCredential(buffer.AsSpan(0, maxByteLength));
            if (length <= 0)
            {
                return null;
            }

            var credential = new SecureCredential(buffer, length, pool);
            wasOwnershipTransferred = true;
            return credential;
        }
        finally
        {
            if (!wasOwnershipTransferred)
            {
                ClearAndReturn(buffer, pool);
            }
        }
    }

    private static void ClearAndReturn(byte[] buffer, ArrayPool<byte> pool)
    {
        CryptographicOperations.ZeroMemory(buffer);
        pool.Return(buffer);
    }

    /// <summary>
    /// Reads raw bytes through the end of one line of redirected input.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Terminates on line feed or end-of-input only. Treating a carriage return as a terminator
    /// would leave the line feed of a CRLF pair unread, and the <b>next</b> prompt in the same
    /// process would then see an empty line and report the credential as declined — breaking
    /// every flow that reads two secrets, such as confirmation and change-PIN.
    /// </para>
    /// <para>
    /// Every carriage return is discarded, including one embedded within a line, so a credential of exactly
    /// <c>buffer.Length</c> bytes followed by CRLF is accepted instead of being rejected as
    /// over-long. This reader does not preserve carriage returns as credential content or validate
    /// the remaining bytes as UTF-8.
    /// </para>
    /// </remarks>
    internal static int ReadRedirectedInput(Span<byte> buffer, Stream input)
    {
        var length = 0;

        while (true)
        {
            var value = input.ReadByte();
            if (value < 0 || value is '\n')
            {
                return length;
            }

            if (value is '\r')
            {
                continue;
            }

            if (length == buffer.Length)
            {
                throw new InvalidOperationException("Credential value is too long.");
            }

            buffer[length++] = (byte)value;
        }
    }
}