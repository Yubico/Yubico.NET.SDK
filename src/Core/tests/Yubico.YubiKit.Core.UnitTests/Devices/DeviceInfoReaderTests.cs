using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Devices.Naming;
using Yubico.YubiKit.Core.Protocols.Fido.Hid;
using Yubico.YubiKit.Core.Protocols.Otp.Hid;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.UnitTests.Protocols.SmartCard.Apdu.Fakes;

namespace Yubico.YubiKit.Core.UnitTests.Devices;

public class DeviceInfoReaderTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ProtocolDeviceInfo_ReadAsync_NamesReportedFirmwareWithFinalOrUnknownQualifier(bool unknownQualifier, bool usbC)
    {
        var fields = DeviceInfoFixtures.EncodedFields([5, 7, 0], [5, 2, 2], unknownQualifier ? 3 : 2, usbC, nfc: usbC);
        using var connection = new FakeSmartCardConnection();
        connection.EnqueueResponse(new byte[] { 0x90, 0x00 });
        byte[] response = [(byte)fields.Length, .. fields, 0x90, 0x00];
        connection.EnqueueResponse(response);

        var info = await ProtocolDeviceInfo.ReadAsync(connection, TestContext.Current.CancellationToken);

        Assert.Equal(usbC ? "YubiKey 5C NFC" : "YubiKey 5A", DeviceNameFormatter.Format(info));
        Assert.Equal(new FirmwareVersion(5, unknownQualifier ? 2 : 7, unknownQualifier ? 2 : 0), info.FirmwareVersion);
    }

    [Theory]
    [InlineData(ConnectionType.SmartCard)]
    [InlineData(ConnectionType.HidFido)]
    [InlineData(ConnectionType.HidOtp)]
    public async Task ReadAsync_FourPagesWithMoreDataOnlyOnPageZero_ParsesFinalNameAndQualifier(ConnectionType transport)
    {
        // Page 0 parses on its own and announces three more pages; the reader must read pages 1 to 3 before returning.
        var script = new PageScript(
            BuildPage((0x05, [0, 0, 1]), (0x02, [1, 2, 3, 4]), (0x10, [3])),
            BuildPage((0x19, [0x01, 3, 6, 0, 0, 0x02, 1, 1, 0x03, 4, 0, 0, 0, 42])),
            BuildPage((0x70, [0xDE, 0xAD])),
            BuildPage((0x1B, "Beta YubiKey PQC C NFC"u8.ToArray())));
        using var protocol = CreateProtocol(transport, script);

        var info = await DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken);

        Assert.Equal([0, 1, 2, 3], script.RequestedPages);
        Assert.Equal("Beta YubiKey PQC C NFC", info.Name);
        Assert.Equal("Beta YubiKey PQC C NFC", DeviceNameFormatter.Format(info));
        Assert.Equal(new FirmwareVersion(6, 0, 0), info.FirmwareVersion);
        Assert.Equal(VersionQualifierType.Beta, info.VersionQualifier.Type);
        Assert.Equal(42, info.VersionQualifier.Iteration);
        Assert.Equal(0x01020304, info.SerialNumber);
    }

    public static TheoryData<ConnectionType, string> LaterPageFailures
    {
        get
        {
            var cases = new TheoryData<ConnectionType, string>();
            foreach (var transport in new[] { ConnectionType.SmartCard, ConnectionType.HidFido, ConnectionType.HidOtp })
                foreach (var failure in new[] { "transport", "length", "tlv", "duplicate-name" })
                    cases.Add(transport, failure);
            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(LaterPageFailures))]
    public async Task ReadAsync_LaterPageFails_ThrowsInsteadOfReturningEarlierPages(ConnectionType transport, string failure)
    {
        byte[] secondPage = failure switch
        {
            "length" => [2, 0x01],
            "tlv" => [3, 0x01, 2, 0xFF],
            "duplicate-name" => BuildPage((0x1B, "Other"u8.ToArray())),
            _ => []
        };
        var script = new PageScript(UsefulFirstPage(), secondPage)
        {
            FailurePage = failure == "transport" ? (byte)1 : null
        };
        using var protocol = CreateProtocol(transport, script);
        var expectedException = failure == "transport" ? typeof(IOException) : typeof(BadResponseException);

        await Assert.ThrowsAsync(expectedException, () =>
            DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken));

        Assert.Equal([0, 1], script.RequestedPages);
    }

    [Theory]
    [InlineData(ConnectionType.SmartCard)]
    [InlineData(ConnectionType.HidFido)]
    [InlineData(ConnectionType.HidOtp)]
    public async Task ReadAsync_CanceledWhileLaterPageBlocked_ThrowsInsteadOfReturningEarlierPages(ConnectionType transport)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var script = new PageScript(UsefulFirstPage()) { BlockPage = 1 };
        using var protocol = CreateProtocol(transport, script);
        var read = DeviceInfoReader.ReadAsync(protocol, null, cancellation.Token);
        try
        {
            await script.BlockEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.False(read.IsCompleted);
            await cancellation.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
            Assert.Equal([0, 1], script.RequestedPages);
        }
        finally
        {
            await cancellation.CancelAsync();
            // Drain the fake before protocol teardown, even if the runner has canceled the test.
            _ = await Record.ExceptionAsync(() => read.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None));
        }
    }

    [Fact]
    public async Task ReadAsync_OtpLaterPageHasInvalidCrc_ThrowsInsteadOfReturningEarlierPages()
    {
        var secondFrame = BuildOtpFrame(BuildPage((0x70, [1])));
        secondFrame[^1] ^= 0xFF;
        using var protocol = new FakeOtpHidProtocol(BuildOtpFrame(UsefulFirstPage()), secondFrame);

        var ex = await Assert.ThrowsAsync<BadResponseException>(() =>
            DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken));

        Assert.Contains("CRC", ex.Message, StringComparison.Ordinal);
        Assert.Equal([0, 1], protocol.RequestedPages);
    }

    [Fact]
    public async Task ReadAsync_OtpEmptyResponse_ThrowsBadResponse()
    {
        using var protocol = new FakeOtpHidProtocol(Array.Empty<byte>());

        var ex = await Assert.ThrowsAsync<BadResponseException>(() =>
            DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken));

        Assert.Contains("empty", ex.Message, StringComparison.Ordinal);
        Assert.Equal([0], protocol.RequestedPages);
    }

    [Fact]
    public async Task ReadAsync_EmptyConfigLockedValue_ThrowsFieldAwareBadResponse()
    {
        // Audit 21: a valid two-byte TLV container with an empty config-locked field.
        var protocol = new FakeSmartCardProtocol([0x02, 0x0A, 0x00]);

        var ex = await Assert.ThrowsAsync<BadResponseException>(() =>
            DeviceInfoReader.ReadAsync(protocol, new FirmwareVersion(5, 7, 2), TestContext.Current.CancellationToken));

        Assert.Contains("tag 0x0A", ex.Message);
        Assert.Contains("length 0", ex.Message);
        Assert.Equal([0], protocol.RequestedPages);
    }

    [Fact]
    public async Task ProtocolDeviceInfo_ReadAsync_Success_DoesNotDisposeTheBorrowedConnection()
    {
        var connection = new FakeSmartCardConnection();
        connection.EnqueueResponse(new byte[] { 0x90, 0x00 });
        byte[] response = [.. BuildPage(RequiredFields()), 0x90, 0x00];
        connection.EnqueueResponse(response);

        var info = await ProtocolDeviceInfo.ReadAsync(connection, TestContext.Current.CancellationToken);

        Assert.Equal(0x01020304, info.SerialNumber);
        // The connection is borrowed. This fake's counter observes synchronous Dispose calls only;
        // its completed no-op DisposeAsync supplies no asynchronous-disposal oracle.
        Assert.Equal(0, connection.DisposeCount);
    }

    [Fact]
    public async Task ProtocolDeviceInfo_ReadAsync_Failure_DoesNotDisposeTheBorrowedConnection()
    {
        var connection = new FakeSmartCardConnection();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ProtocolDeviceInfo.ReadAsync(connection, TestContext.Current.CancellationToken));

        // The connection is borrowed. This counter detects synchronous disposal, not the fake's no-op DisposeAsync.
        Assert.Equal(0, connection.DisposeCount);
    }

    [Fact]
    public async Task ReadAsync_SmartCardSinglePage_ParsesDeviceInfo()
    {
        var protocol = new FakeSmartCardProtocol(BuildPage(RequiredFields()));

        var info = await DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken);

        Assert.Equal(0x01020304, info.SerialNumber);
        Assert.Equal(new FirmwareVersion(5, 7, 2), info.FirmwareVersion);
        Assert.Equal((byte)0x2A, info.ChallengeResponseTimeout);
        Assert.Equal([0], protocol.RequestedPages);
    }

    [Fact]
    public async Task ReadAsync_UnknownDuplicatesWithinAndAcrossPages_PreservesKnownMetadata()
    {
        var protocol = new FakeSmartCardProtocol(
            [0x09, 0x7E, 0x01, 0xAA, 0x7E, 0x01, 0xBB, 0x10, 0x01, 0x01],
            [0x06, 0x7E, 0x01, 0xCC, 0x07, 0x01, 0x0F]);

        var info = await DeviceInfoReader.ReadAsync(protocol, new FirmwareVersion(5, 7, 2),
            TestContext.Current.CancellationToken);

        Assert.Equal((byte)15, info.ChallengeResponseTimeout);
        Assert.Equal([0, 1], protocol.RequestedPages);
    }

    [Fact]
    public async Task ReadAsync_RepeatedKnownTagAcrossPages_IsRejected()
    {
        var protocol = new FakeSmartCardProtocol(
            [0x06, 0x07, 0x01, 0x0F, 0x10, 0x01, 0x01],
            [0x03, 0x07, 0x01, 0x10]);

        var error = await Assert.ThrowsAsync<BadResponseException>(() => DeviceInfoReader.ReadAsync(protocol,
            new FirmwareVersion(5, 7, 2), TestContext.Current.CancellationToken));

        Assert.Contains("07", error.Message);
        Assert.Equal([0, 1], protocol.RequestedPages);
    }

    [Fact]
    public async Task ReadAsync_MalformedUnknownTlv_IsRejectedBeforeFieldDecoding()
    {
        var protocol = new FakeSmartCardProtocol([0x06, 0x07, 0x01, 0x0F, 0x7E, 0x02, 0xAA]);

        await Assert.ThrowsAsync<BadResponseException>(() => DeviceInfoReader.ReadAsync(protocol,
            new FirmwareVersion(5, 7, 2), TestContext.Current.CancellationToken));

        Assert.Equal([0], protocol.RequestedPages);
    }

    [Fact]
    public async Task ReadAsync_SmartCardMoreData_ReadsNextPage()
    {
        var protocol = new FakeSmartCardProtocol(
            BuildPage((0x10, [0x01])),
            BuildPage(RequiredFields()));

        var info = await DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken);

        Assert.Equal([0, 1], protocol.RequestedPages);
        Assert.Equal(0x01020304, info.SerialNumber);
        Assert.Equal(new FirmwareVersion(5, 7, 2), info.FirmwareVersion);
    }

    [Fact]
    public async Task ReadAsync_SmartCardMoreDataCount_ReadsRemainingPages()
    {
        var protocol = new FakeSmartCardProtocol(
            BuildPage((0x10, [0x02])),
            BuildPage((0x10, [0x01])),
            BuildPage(RequiredFields()));

        var info = await DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken);

        Assert.Equal([0, 1, 2], protocol.RequestedPages);
        Assert.Equal(0x01020304, info.SerialNumber);
        Assert.Equal(new FirmwareVersion(5, 7, 2), info.FirmwareVersion);
    }

    [Fact]
    public async Task ReadAsync_SmartCardMoreDataCountOnFirstPage_ReadsRemainingPagesWithoutRepeatedMoreDataTag()
    {
        var protocol = new FakeSmartCardProtocol(
            BuildPage((0x10, [0x02])),
            BuildPage((0x70, [0x00])),
            BuildPage(RequiredFields()));

        var info = await DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken);

        Assert.Equal([0, 1, 2], protocol.RequestedPages);
        Assert.Equal(0x01020304, info.SerialNumber);
        Assert.Equal(new FirmwareVersion(5, 7, 2), info.FirmwareVersion);
    }

    [Fact]
    public async Task ReadAsync_SmartCardMoreDataCountZero_StopsAfterCurrentPage()
    {
        var protocol = new FakeSmartCardProtocol(
            BuildPage([.. RequiredFields(), (0x10, [0x00])]),
            BuildPage((0x0A, [0x00])));

        var info = await DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken);

        Assert.Equal([0], protocol.RequestedPages);
        Assert.Equal(0x01020304, info.SerialNumber);
        Assert.Equal(new FirmwareVersion(5, 7, 2), info.FirmwareVersion);
    }

    [Fact]
    public async Task ReadAsync_SmartCardInvalidPageLength_ThrowsPageAwareBadResponse()
    {
        var protocol = new FakeSmartCardProtocol([0x02, 0x01]);

        var ex = await Assert.ThrowsAsync<BadResponseException>(
            () => DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken));

        Assert.Contains("page 0", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("declared 2", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("actual 1", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ReadAsync_SmartCardDuplicateMoreDataTags_ThrowsPageAwareBadResponse()
    {
        var protocol = new FakeSmartCardProtocol(BuildPage((0x10, [0x01]), (0x10, [0x01])));

        var ex = await Assert.ThrowsAsync<BadResponseException>(
            () => DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken));

        Assert.Contains("Duplicate", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("page 0", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ReadAsync_SmartCardDuplicateMoreDataTagsAfterAccumulatingTlvs_ThrowsPageAwareBadResponse()
    {
        var protocol = new FakeSmartCardProtocol(
            BuildPage((0x70, [0x00]), (0x10, [0x01])),
            BuildPage((0x10, [0x01]), (0x10, [0x01])));

        var ex = await Assert.ThrowsAsync<BadResponseException>(
            () => DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken));

        Assert.Equal([0, 1], protocol.RequestedPages);
        Assert.Contains("Duplicate", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("page 1", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ReadAsync_FieldsOnThreePages_CombinesFieldsFromEveryPage()
    {
        var protocol = new FakeSmartCardProtocol(
            BuildPage((0x05, [5, 7, 2]), (0x10, [0x02])),
            BuildPage((0x02, [1, 2, 3, 4]), (0x07, [0x2A])),
            BuildPage((0x1B, "Key"u8.ToArray()), (0x0D, [0x00])));

        var info = await DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken);

        Assert.Equal([0, 1, 2], protocol.RequestedPages);
        Assert.Equal(new FirmwareVersion(5, 7, 2), info.FirmwareVersion);
        Assert.Equal(0x01020304, info.SerialNumber);
        Assert.Equal((byte)0x2A, info.ChallengeResponseTimeout);
        Assert.Equal("Key", info.Name);
        Assert.True(info.HasNfcSupportedTransport);
    }

    [Fact]
    public async Task ReadAsync_SameFieldOnTwoPages_ThrowsBadResponse()
    {
        var protocol = new FakeSmartCardProtocol(
            BuildPage((0x05, [5, 7, 2]), (0x02, [1, 2, 3, 4]), (0x10, [0x01])),
            BuildPage((0x02, [5, 6, 7, 8])));

        var ex = await Assert.ThrowsAsync<BadResponseException>(
            () => DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken));

        Assert.Contains("tag 0x02", ex.Message, StringComparison.Ordinal);
        Assert.Equal([0, 1], protocol.RequestedPages);
    }

    [Fact]
    public async Task ReadAsync_UnknownTagRepeated_IsAccepted()
    {
        // Only tags the decoder looks up are checked for duplicates.
        var protocol = new FakeSmartCardProtocol(
            BuildPage([.. RequiredFields(), (0x70, [0x01]), (0x70, [0x02]), (0x10, [0x01])]),
            BuildPage((0x70, [0x03])));

        var info = await DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken);

        Assert.Equal(0x01020304, info.SerialNumber);
    }

    [Fact]
    public async Task ReadAsync_MalformedTlvOnFirstPage_ThrowsBadResponse()
    {
        // The firmware element announces three value bytes but only one follows.
        var protocol = new FakeSmartCardProtocol([3, 0x05, 3, 0x05]);

        var exception = await Assert.ThrowsAsync<BadResponseException>(
            () => DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken));
        Assert.IsType<FormatException>(exception.InnerException);
    }

    [Fact]
    public async Task ReadAsync_EmptyMoreDataValue_StopsAfterCurrentPage()
    {
        var protocol = new FakeSmartCardProtocol(
            BuildPage([.. RequiredFields(), (0x10, [])]),
            BuildPage((0x0A, [0x00])));

        var info = await DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken);

        Assert.Equal([0], protocol.RequestedPages);
        Assert.Equal(0x01020304, info.SerialNumber);
    }

    [Fact]
    public async Task ReadAsync_MultiByteMoreDataValue_UsesLastByteAsRemainingPages()
    {
        var protocol = new FakeSmartCardProtocol(
            BuildPage((0x10, [0x05, 0x01])),
            BuildPage(RequiredFields()));

        var info = await DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken);

        Assert.Equal([0, 1], protocol.RequestedPages);
        Assert.Equal(0x01020304, info.SerialNumber);
    }

    [Fact]
    public async Task ReadAsync_FidoSinglePage_ParsesDeviceInfo()
    {
        var protocol = new FakeFidoHidProtocol(BuildPage(RequiredFields()));

        var info = await DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken);

        Assert.Equal(0x01020304, info.SerialNumber);
        Assert.Equal(new FirmwareVersion(5, 7, 2), info.FirmwareVersion);
        Assert.Equal([0], protocol.RequestedPages);
    }

    [Fact]
    public async Task ReadAsync_FidoMoreDataCount_ReadsRemainingPages()
    {
        var protocol = new FakeFidoHidProtocol(
            BuildPage((0x10, [0x02])),
            BuildPage((0x70, [0x00])),
            BuildPage(RequiredFields()));

        var info = await DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken);

        Assert.Equal([0, 1, 2], protocol.RequestedPages);
        Assert.Equal(0x01020304, info.SerialNumber);
        Assert.Equal(new FirmwareVersion(5, 7, 2), info.FirmwareVersion);
    }

    [Fact]
    public async Task ReadAsync_OtpSinglePage_ParsesDeviceInfo()
    {
        var frame = BuildOtpFrame(BuildPage(RequiredFields()));
        var protocol = new FakeOtpHidProtocol(frame);

        var info = await DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken);

        Assert.Equal(0x01020304, info.SerialNumber);
        Assert.Equal(new FirmwareVersion(5, 7, 2), info.FirmwareVersion);
        Assert.Equal([0], protocol.RequestedPages);
    }

    [Fact]
    public async Task ReadAsync_OtpMoreDataCount_ReadsRemainingPages()
    {
        var protocol = new FakeOtpHidProtocol(
            BuildOtpFrame(BuildPage((0x10, [0x02]))),
            BuildOtpFrame(BuildPage((0x70, [0x00]))),
            BuildOtpFrame(BuildPage(RequiredFields())));

        var info = await DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken);

        Assert.Equal([0, 1, 2], protocol.RequestedPages);
        Assert.Equal(0x01020304, info.SerialNumber);
        Assert.Equal(new FirmwareVersion(5, 7, 2), info.FirmwareVersion);
    }

    [Fact]
    public async Task ReadAsync_OtpInvalidCrc_ThrowsBadResponse()
    {
        // Valid frame then corrupt the trailing CRC byte.
        var frame = BuildOtpFrame(BuildPage(RequiredFields()));
        frame[^1] ^= 0xFF;
        var protocol = new FakeOtpHidProtocol(frame);

        var ex = await Assert.ThrowsAsync<BadResponseException>(
            () => DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken));

        Assert.Contains("CRC", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ReadAsync_UnsupportedProtocol_ThrowsNotSupported()
    {
        var protocol = new FakeUnsupportedProtocol();

        await Assert.ThrowsAsync<NotSupportedException>(
            () => DeviceInfoReader.ReadAsync(protocol, null, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReadAsync_DefaultVersionProvided_OverridesFirmwareVersionTlv()
    {
        // The page carries firmware-version TLV 0x05 = 5.7.2, but a non-null defaultVersion must
        // win, proving the reader passes defaultVersion through to DeviceInfo.Decode.
        var protocol = new FakeSmartCardProtocol(BuildPage(RequiredFields()));
        var defaultVersion = new FirmwareVersion(5, 4, 3);

        var info = await DeviceInfoReader.ReadAsync(protocol, defaultVersion, TestContext.Current.CancellationToken);

        Assert.Equal(defaultVersion, info.FirmwareVersion);
    }

    private static byte[] UsefulFirstPage() => BuildPage(
        (0x05, [5, 7, 0]), (0x02, [1, 2, 3, 4]),
        (0x1B, "Prefix"u8.ToArray()), (0x10, [1]));

    private static IProtocol CreateProtocol(ConnectionType transport, PageScript script) => transport switch
    {
        ConnectionType.SmartCard => new FakeSmartCardProtocol { Script = script },
        ConnectionType.HidFido => new FakeFidoHidProtocol { Script = script },
        ConnectionType.HidOtp => new FakeOtpHidProtocol { Script = script, FramePages = true },
        _ => throw new ArgumentOutOfRangeException(nameof(transport))
    };

    private sealed class PageScript(params byte[][] pages)
    {
        private readonly Queue<byte[]> _pages = new(pages);
        public List<byte> RequestedPages { get; } = [];
        public byte? FailurePage { get; init; }
        public byte? BlockPage { get; init; }
        public TaskCompletionSource BlockEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<byte[]> ReadAsync(byte page, CancellationToken cancellationToken)
        {
            RequestedPages.Add(page);
            if (page == FailurePage)
                throw new IOException("Scripted later-page failure.");
            if (page == BlockPage)
            {
                BlockEntered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            return _pages.Dequeue();
        }
    }

    private static byte[] BuildPage(params ReadOnlySpan<(int Tag, byte[] Value)> fields)
    {
        var encoded = DeviceInfoFixtures.Encode(fields);
        return [(byte)encoded.Length, .. encoded];
    }

    private static byte[] BuildOtpFrame(byte[] page)
    {
        // YubiKey OTP appends the one's-complement CRC (FCS) in little-endian so the residue
        // over [page][FCS] equals ChecksumUtils.ValidResidue.
        var crc = ChecksumUtils.CalculateCrc(page, page.Length);
        var fcs = (ushort)~crc;
        var frame = new byte[page.Length + 2];
        page.CopyTo(frame, 0);
        frame[page.Length] = (byte)(fcs & 0xFF);
        frame[page.Length + 1] = (byte)((fcs >> 8) & 0xFF);

        // Guard: the constructed frame must satisfy the reader's CRC check.
        Assert.True(ChecksumUtils.CheckCrc(frame, frame.Length));
        return frame;
    }

    private static (int Tag, byte[] Value)[] RequiredFields() =>
    [
        (0x0A, [0x00]),
        (0x04, [(byte)FormFactor.UsbAKeychain]),
        (0x18, [0x00]),
        (0x03, [0x00, 0x01]),
        (0x01, [0x00, 0x01]),
        (0x0E, [0x00]),
        (0x0D, [0x00]),
        (0x14, [0x00]),
        (0x15, [0x00]),
        (0x06, [0x00, 0x00]),
        (0x07, [0x2A]),
        (0x08, [0x00]),
        (0x05, [0x05, 0x07, 0x02]),
        (0x02, [0x01, 0x02, 0x03, 0x04])
    ];

    private sealed class FakeSmartCardProtocol(params byte[][] pages) : ISmartCardProtocol
    {
        public PageScript Script { get; init; } = new(pages);

        public List<byte> RequestedPages => Script.RequestedPages;

        public async Task<ApduResponse> TransmitAndReceiveAsync(
            ApduCommand command,
            bool throwOnError = true,
            CancellationToken cancellationToken = default)
        {
            var page = await Script.ReadAsync(command.P1, cancellationToken);
            return new ApduResponse(page, unchecked((short)0x9000));
        }

        public Task<ReadOnlyMemory<byte>> SelectAsync(
            ReadOnlyMemory<byte> applicationId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public void Configure(FirmwareVersion version, ProtocolConfiguration? configuration = null) { }

        public void Dispose() { }
    }

    private sealed class FakeFidoHidProtocol(params byte[][] pages) : IFidoHidProtocol
    {
        public PageScript Script { get; init; } = new(pages);

        public List<byte> RequestedPages => Script.RequestedPages;

        public bool IsChannelInitialized => true;

        public FirmwareVersion? FirmwareVersion => null;

        public Task InitializeAsync(CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public async Task<ReadOnlyMemory<byte>> SendCommandAsync(
            byte command,
            ReadOnlyMemory<byte> data,
            global::Yubico.YubiKit.Core.Credentials.UserPresenceNotification userPresenceNotification,
            CancellationToken cancellationToken = default)
        {
            return await Script.ReadAsync(data.Span[0], cancellationToken);
        }

        public void Configure(FirmwareVersion version, ProtocolConfiguration? configuration = null) { }

        public void Dispose() { }
    }

    private sealed class FakeOtpHidProtocol(params byte[][] frames) : IOtpHidProtocol
    {
        public PageScript Script { get; init; } = new(frames);
        public bool FramePages { get; init; }

        public List<byte> RequestedPages => Script.RequestedPages;

        public FirmwareVersion? FirmwareVersion => null;

        public async Task<ReadOnlyMemory<byte>> SendAndReceiveAsync(
            byte slot,
            ReadOnlyMemory<byte> data,
            CancellationToken cancellationToken = default)
        {
            var response = await Script.ReadAsync(data.Length == 0 ? (byte)0 : data.Span[0], cancellationToken);
            return FramePages ? BuildOtpFrame(response) : response;
        }

        public Task<ReadOnlyMemory<byte>> ReadStatusAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public void Configure(FirmwareVersion version, ProtocolConfiguration? configuration = null) { }

        public void Dispose() { }
    }

    private sealed class FakeUnsupportedProtocol : IProtocol
    {
        public void Configure(FirmwareVersion version, ProtocolConfiguration? configuration = null) { }

        public void Dispose() { }
    }
}