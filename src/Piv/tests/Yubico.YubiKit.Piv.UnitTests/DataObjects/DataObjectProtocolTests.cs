// Copyright 2026 Yubico AB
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

using System.Runtime.InteropServices;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Piv.Backends;
using Yubico.YubiKit.Piv.DataObjects;

namespace Yubico.YubiKit.Piv.UnitTests.DataObjects;

/// <summary>
/// Security regression test: <see cref="DataObjectProtocol.PutObjectAsync"/> builds its outgoing
/// command payload in an owned byte array. Per <see cref="ApduCommand"/>'s
/// documented ownership contract, whoever owns that buffer must zero it after transmission if it may
/// carry sensitive material (PIV PIN-only mode routes a plaintext management key through this exact
/// path via <c>PutObjectAsync(PrintedInformation, ...)</c>).
/// </summary>
public class DataObjectProtocolTests
{
    [Theory]
    [InlineData(0, "5C0100")]
    [InlineData(1, "5C0101")]
    [InlineData(0x100, "5C020100")]
    [InlineData(0x10000, "5C03010000")]
    [InlineData(0xFFFFFF, "5C03FFFFFF")]
    public async Task RawObjectCommands_EncodeIdentifiersWithoutAliasing(int objectId, string identifierTlv)
    {
        var commands = new List<string>();
        var backend = new CapturingBackend { OnSend = command => commands.Add(Convert.ToHexString(command.Data.Span)) };
        var token = TestContext.Current.CancellationToken;

        await DataObjectProtocol.GetObjectAsync(backend, objectId, token);
        await DataObjectProtocol.PutObjectAsync(backend, objectId, null, token);

        Assert.Equal([identifierTlv, identifierTlv + "5300"], commands);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    [InlineData(0x1000000)]
    public async Task RawObjectCommands_RejectOutOfWidthIdentifiersBeforeTransmission(int objectId)
    {
        var backend = new CapturingBackend();
        var token = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>("objectId", () =>
            DataObjectProtocol.GetObjectAsync(backend, objectId, token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>("objectId", () =>
            DataObjectProtocol.PutObjectAsync(backend, objectId, null, token));

        Assert.Null(backend.LastCommand);
    }

    [Fact]
    public async Task PutObjectAsync_ZeroesInternalWriteBufferAfterTransmission()
    {
        byte[] managementKeyLikeData = Enumerable.Range(1, 24).Select(i => (byte)i).ToArray();
        var backend = new CapturingBackend();

        await DataObjectProtocol.PutObjectAsync(
            backend,
            DataObject.PrintedInformation,
            managementKeyLikeData,
            TestContext.Current.CancellationToken);

        Assert.NotNull(backend.LastCommand);
        Assert.True(MemoryMarshal.TryGetArray(backend.LastCommand!.Value.Data, out var segment));

        // The full backing array (not just the logical Data slice) must be zeroed - the payload
        // buffer is not shared with anything else after the command is sent.
        Assert.All(segment.Array!.AsSpan(segment.Offset, segment.Count).ToArray(), b => Assert.Equal(0, b));
    }

    [Fact]
    public async Task PutObjectAsync_TransmitsRealDataBeforeZeroing()
    {
        // Sanity check for the test above: prove the captured command actually contained the real
        // plaintext bytes at the moment of transmission (i.e. the zeroing assertion isn't vacuously
        // true because nothing was ever sent).
        byte[] managementKeyLikeData = Enumerable.Range(1, 24).Select(i => (byte)i).ToArray();
        var backend = new CapturingBackend();
        byte[]? observedAtSendTime = null;
        backend.OnSend = command => observedAtSendTime = command.Data.ToArray();

        await DataObjectProtocol.PutObjectAsync(
            backend,
            DataObject.PrintedInformation,
            managementKeyLikeData,
            TestContext.Current.CancellationToken);

        Assert.NotNull(observedAtSendTime);
        Assert.True(observedAtSendTime!.AsSpan().IndexOf(managementKeyLikeData) >= 0);
    }

    [Fact]
    public async Task PutObjectAsync_NonSecretData_StillZeroesBufferHarmlessly()
    {
        // Zeroing must not corrupt behavior for the many non-secret callers (certs, CHUID, CCC,
        // ADMIN DATA); this only proves the fix doesn't throw / break the normal success path.
        var backend = new CapturingBackend();

        var exception = await Record.ExceptionAsync(() => DataObjectProtocol.PutObjectAsync(
            backend,
            DataObject.Chuid,
            new byte[] { 0x30, 0x02, 0xAA, 0xBB },
            TestContext.Current.CancellationToken));

        Assert.Null(exception);
    }

    [Fact]
    public async Task PutObjectAsync_DeleteObject_DoesNotThrowWhenZeroingEmptyBuffer()
    {
        var backend = new CapturingBackend();

        var exception = await Record.ExceptionAsync(() => DataObjectProtocol.PutObjectAsync(
            backend,
            DataObject.Chuid,
            data: null,
            TestContext.Current.CancellationToken));

        Assert.Null(exception);
    }

    // === GetObjectAsync / UnwrapDataObjectResponse: original response buffer must be zeroed ===

    [Fact]
    public async Task GetObjectAsync_WrappedResponse_ZeroesOriginalResponseBuffer()
    {
        // Simulates reading the PRINTED object while PIN-protected mode is enabled: the raw GET
        // DATA response is "53 LL [ 88 LL2 [ 89 LL3 <24-byte clear-text management key> ] ]".
        byte[] key = Enumerable.Range(1, 24).Select(i => (byte)i).ToArray();
        byte[] printedInner = [0x88, 0x1A, 0x89, 0x18, .. key];
        byte[] wrapped = [0x53, (byte)printedInner.Length, .. printedInner];

        var backend = new GetDataCapturingBackend(wrapped);

        var result = await DataObjectProtocol.GetObjectAsync(
            backend, DataObject.PrintedInformation, TestContext.Current.CancellationToken);

        // Sanity: the returned value is a distinct, correctly-unwrapped copy of the real data -
        // the zeroing assertion below isn't vacuously true because nothing was ever produced.
        Assert.Equal(printedInner, result.ToArray());

        Assert.NotNull(backend.CapturedRawDataArray);
        // Clear zeroes the response owner's full storage, including SW. This assertion observes only
        // its Data portion; it does not check the trailing status bytes or the constructor's source array.
        int dataLength = backend.CapturedCount - 2;
        Assert.All(
            backend.CapturedRawDataArray!.AsSpan(backend.CapturedOffset, dataLength).ToArray(),
            b => Assert.Equal(0, b));
    }

    [Fact]
    public async Task GetObjectAsync_UnwrappedResponse_DoesNotZeroReturnedBuffer()
    {
        // The unwrapped branch also returns a distinct owned copy, then clears the raw response.
        // This assertion checks the deliverable survives that cleanup.
        byte[] notWrapped = [0x30, 0x02, 0xAA, 0xBB]; // does not start with 0x53

        var backend = new GetDataCapturingBackend(notWrapped);

        var result = await DataObjectProtocol.GetObjectAsync(
            backend, DataObject.Chuid, TestContext.Current.CancellationToken);

        Assert.Equal(notWrapped, result.ToArray());
    }

    [Theory]
    [InlineData(0, "5300")]
    [InlineData(127, "537F")]
    [InlineData(128, "538180")]
    [InlineData(255, "5381FF")]
    [InlineData(256, "53820100")]
    [InlineData(3000, "53820BB8")]
    public async Task PutObjectAsync_WrapsDataInMinimalLengthDataTag(int dataLength, string expectedHeader)
    {
        byte[] data = Enumerable.Range(0, dataLength).Select(i => (byte)i).ToArray();
        var backend = new ScriptedBackend();

        await DataObjectProtocol.PutObjectAsync(backend, DataObject.Authentication, data, TestContext.Current.CancellationToken);

        var command = Assert.Single(backend.Commands);
        Assert.Equal(0xDB, command.Ins);
        Assert.Equal(0x3F, command.P1);
        Assert.Equal(0xFF, command.P2);
        Assert.Equal("5C035FC105" + expectedHeader + Convert.ToHexString(data), Convert.ToHexString(backend.SentData[0]));
    }

    [Theory]
    [InlineData("5303AABBCC", "AABBCC")]
    [InlineData("538103AABBCC", "AABBCC")]   // longer-than-needed length
    [InlineData("5300", "")]
    [InlineData("5301AA5300", "AA")]         // bytes after the 53 element are ignored
    public async Task GetObjectAsync_ReturnsValueOfDataTag(string response, string expected)
    {
        var backend = new ScriptedBackend([.. Convert.FromHexString(response), 0x90, 0x00]);

        byte[] result = await DataObjectProtocol.GetObjectAsync(backend, DataObject.Chuid, TestContext.Current.CancellationToken);

        Assert.Equal(expected, Convert.ToHexString(result));
    }

    [Theory]
    [InlineData("5305AABB")]   // value shorter than its length
    [InlineData("53")]         // length missing
    [InlineData("5380AA0000")] // indefinite length
    [InlineData("5385000000000001")] // five length bytes
    public async Task GetObjectAsync_MalformedDataTag_ThrowsBadResponseException(string response)
    {
        var backend = new ScriptedBackend([.. Convert.FromHexString(response), 0x90, 0x00]);

        await Assert.ThrowsAsync<BadResponseException>(() =>
            DataObjectProtocol.GetObjectAsync(backend, DataObject.Chuid, TestContext.Current.CancellationToken));
    }

    private sealed class GetDataCapturingBackend(byte[] responseWithoutSw) : IBackend
    {
        public byte[]? CapturedRawDataArray { get; private set; }

        public int CapturedOffset { get; private set; }

        public int CapturedCount { get; private set; }

        public Task<Initialization> ReadInitialStateAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Not needed for these tests.");

        public Task<ApduResponse> SendAsync(
            ApduCommand command,
            bool throwOnError = true,
            CancellationToken cancellationToken = default)
        {
            var response = new ApduResponse(responseWithoutSw, unchecked((short)0x9000));

            Assert.True(MemoryMarshal.TryGetArray(response.RawData, out var segment));
            CapturedRawDataArray = segment.Array;
            CapturedOffset = segment.Offset;
            CapturedCount = segment.Count;

            return Task.FromResult(response);
        }
    }

    private sealed class CapturingBackend : IBackend
    {
        public ApduCommand? LastCommand { get; private set; }

        public Action<ApduCommand>? OnSend { get; set; }

        public Task<Initialization> ReadInitialStateAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Not needed for these tests.");

        public Task<ApduResponse> SendAsync(
            ApduCommand command,
            bool throwOnError = true,
            CancellationToken cancellationToken = default)
        {
            OnSend?.Invoke(command);
            LastCommand = command;
            return Task.FromResult(new ApduResponse([], unchecked((short)0x9000)));
        }
    }
}