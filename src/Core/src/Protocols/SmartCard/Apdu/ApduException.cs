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

namespace Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;

/// <summary>
///     The exception that is thrown when an ISO 7816 application returns an unsuccessful status word.
/// </summary>
/// <remarks>
///     <para>
///         Every instance carries the status word the device returned in <see cref="StatusWord" />. The status word
///         is never 0x9000 (success); it can be an error, a warning (62xx or 63xx) or a vendor-defined
///         status. The constructors and the <see cref="FromResponse" /> and <see cref="FromStatusWord" />
///         factories reject 0x9000 with <see cref="ArgumentOutOfRangeException" />.
///     </para>
///     <para>
///         The command header (<see cref="Cla" />, <see cref="Ins" />, <see cref="P1" />, <see cref="P2" />)
///         is optional. Each value is null when the exception was created without the command.
///     </para>
///     <para>
///         When throwOnError is enabled, the Core exchange API throws for any final status other than 0x9000,
///         including warnings. With it disabled, inspect the returned response's raw status before clearing it.
///     </para>
/// </remarks>
[Serializable]
public class ApduException : Exception
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ApduException" /> class with the status word the
    ///     device returned and a message that describes the failure.
    /// </summary>
    /// <param name="sw">The unsuccessful status word the device returned. Must not be 0x9000.</param>
    /// <param name="message">The message that describes the error.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="sw" /> is 0x9000 (success).</exception>
    public ApduException(short sw, string message) :
        base(message)
    {
        StatusWord = ValidateStatusWord(sw);
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="ApduException" /> class with the status word the
    ///     device returned, a message that describes the failure, and the exception that caused it.
    /// </summary>
    /// <param name="sw">The unsuccessful status word the device returned. Must not be 0x9000.</param>
    /// <param name="message">The error message that explains the reason for the exception.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="sw" /> is 0x9000 (success).</exception>
    public ApduException(short sw, string message, Exception innerException) :
        base(message, innerException)
    {
        StatusWord = ValidateStatusWord(sw);
    }

    /// <summary>
    ///     Gets the status word (SW), the ISO 7816 value that identifies the error or warning the device
    ///     returned.
    /// </summary>
    /// <value>
    ///     An industry-defined or vendor-defined status word other than 0x9000.
    /// </value>
    public short StatusWord { get; }

    /// <summary>
    ///     Gets or sets the APDU class associated with this exception.
    /// </summary>
    /// <value>
    ///     The class value of the command APDU when the exception occurred.
    /// </value>
    public byte? Cla { get; set; }

    /// <summary>
    ///     Gets or sets the APDU instruction associated with this exception.
    /// </summary>
    /// <value>
    ///     The instruction of the command APDU when the exception occurred.
    /// </value>
    public byte? Ins { get; set; }

    /// <summary>
    ///     Gets or sets the P1 parameter associated with this exception.
    /// </summary>
    /// <value>
    ///     The first parameter of the command APDU when the exception occurred.
    /// </value>
    public byte? P1 { get; set; }

    /// <summary>
    ///     Gets or sets the P2 parameter associated with this exception.
    /// </summary>
    /// <value>
    ///     The second parameter of the command APDU when the exception occurred.
    /// </value>
    public byte? P2 { get; set; }

    /// <summary>
    ///     Creates an <see cref="ApduException" /> from an APDU response with a descriptive error message.
    /// </summary>
    /// <param name="response">The APDU response with an unsuccessful status word.</param>
    /// <param name="command">Optional command that produced this response for additional context.</param>
    /// <param name="additionalContext">Optional additional context to include in the error message.</param>
    /// <returns>A new <see cref="ApduException" /> with status word and descriptive message.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The status word of <paramref name="response" /> is 0x9000.</exception>
    public static ApduException FromResponse(
        ApduResponse response,
        ApduCommand? command = null,
        string? additionalContext = null)
    {
        if (response.SW == SWConstants.Success)
        {
            throw new ArgumentOutOfRangeException(
                nameof(response),
                "The response reports success (SW=0x9000). An ApduException requires an unsuccessful status word.");
        }

        var statusMessage = SWConstants.GetStatusMessage(response.SW);
        var message = additionalContext is not null
            ? $"{additionalContext}: {statusMessage} (SW=0x{response.SW:X4})"
            : $"{statusMessage} (SW=0x{response.SW:X4})";

        var exception = new ApduException(response.SW, message);

        if (command is not { } cmd)
            return exception;

        exception.Cla = cmd.Cla;
        exception.Ins = cmd.Ins;
        exception.P1 = cmd.P1;
        exception.P2 = cmd.P2;

        return exception;
    }

    /// <summary>
    ///     Creates an <see cref="ApduException" /> with a status word and optional context.
    /// </summary>
    /// <param name="sw">The unsuccessful status word. Must not be 0x9000.</param>
    /// <param name="additionalContext">Optional additional context to include in the error message.</param>
    /// <returns>A new <see cref="ApduException" /> with status word and descriptive message.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="sw" /> is 0x9000 (success).</exception>
    public static ApduException FromStatusWord(short sw, string? additionalContext = null)
    {
        var statusMessage = SWConstants.GetStatusMessage(sw);
        var message = additionalContext is not null
            ? $"{additionalContext}: {statusMessage} (SW=0x{sw:X4})"
            : $"{statusMessage} (SW=0x{sw:X4})";

        return new ApduException(sw, message);
    }

    private static short ValidateStatusWord(short sw) =>
        sw == SWConstants.Success
            ? throw new ArgumentOutOfRangeException(
                nameof(sw),
                "Status word 0x9000 reports success. An ApduException requires an unsuccessful status word.")
            : sw;
}