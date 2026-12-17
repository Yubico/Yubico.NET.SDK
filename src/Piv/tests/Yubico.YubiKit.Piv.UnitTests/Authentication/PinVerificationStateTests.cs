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

using System.Reflection;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Piv.Authentication;
using Yubico.YubiKit.Tests.Shared;

namespace Yubico.YubiKit.Piv.UnitTests.Authentication;

public class PinVerificationStateTests
{
    [Theory]
    [InlineData(0x90, 0x00, true)]
    [InlineData(0x63, 0xC0, false)]
    [InlineData(0x63, 0xC3, false)]
    [InlineData(0x63, 0xCF, false)]
    [InlineData(0x69, 0x83, false)]
    public async Task IsPinVerifiedAsync_MapsStatusWord(byte sw1, byte sw2, bool expected)
    {
        var backend = new ScriptedBackend([sw1, sw2]);

        bool result = await AuthenticationProtocol.IsPinVerifiedAsync(backend, TestContext.Current.CancellationToken);

        Assert.Equal(expected, result);
        var command = Assert.Single(backend.Commands);
        Assert.Equal(0x00, command.Cla);
        Assert.Equal(0x20, command.Ins);
        Assert.Equal(0x00, command.P1);
        Assert.Equal(0x80, command.P2);
        Assert.Empty(backend.SentData[0]);
    }

    [Theory]
    [InlineData(0x6A, 0x80)]
    [InlineData(0x6D, 0x00)]
    [InlineData(0x63, 0x00)]
    public async Task IsPinVerifiedAsync_OtherStatus_ThrowsApduException(byte sw1, byte sw2)
    {
        var backend = new ScriptedBackend([sw1, sw2]);

        var exception = await Assert.ThrowsAsync<ApduException>(() =>
            AuthenticationProtocol.IsPinVerifiedAsync(backend, TestContext.Current.CancellationToken));

        Assert.Equal((short)((sw1 << 8) | sw2), exception.StatusWord);
    }

    [Theory]
    [InlineData(0x90, 0x00)]
    [InlineData(0x63, 0xC3)]
    public async Task IsPinVerifiedAsync_ResponseWithData_ThrowsBadResponseException(byte sw1, byte sw2)
    {
        var backend = new ScriptedBackend([0x01, sw1, sw2]);

        await Assert.ThrowsAsync<BadResponseException>(() =>
            AuthenticationProtocol.IsPinVerifiedAsync(backend, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task IsPinVerifiedAsync_Session_QueriesCardOnEveryCall()
    {
        var backend = new ScriptedBackend([0x63, 0xC3], [0x90, 0x00]);
        await using var session = await CreateSessionAsync(backend);

        Assert.False(await session.IsPinVerifiedAsync(TestContext.Current.CancellationToken));
        Assert.True(await session.IsPinVerifiedAsync(TestContext.Current.CancellationToken));

        Assert.Equal(2, backend.Commands.Count);
        Assert.All(backend.Commands, command => Assert.Equal(0x20, command.Ins));
        Assert.All(backend.SentData, Assert.Empty);
    }

    [Theory]
    [InlineData(0x63, 0xC4, 4)]
    [InlineData(0x69, 0x83, 0)]
    public async Task GetPinAttemptsAsync_Fallback_KeepsRetryMapping(byte sw1, byte sw2, int expected)
    {
        var backend = new ScriptedBackend([sw1, sw2]);

        int result = await AuthenticationProtocol.GetPinAttemptsAsync(backend, TestContext.Current.CancellationToken);

        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task GetPinAttemptsAsync_Fallback_WhenAlreadyVerified_ThrowsInvalidOperationException()
    {
        var backend = new ScriptedBackend([0x90, 0x00]);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            AuthenticationProtocol.GetPinAttemptsAsync(backend, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetPinAttemptsAsync_Fallback_OtherStatus_ThrowsApduException()
    {
        var backend = new ScriptedBackend([0x6A, 0x80]);

        await Assert.ThrowsAsync<ApduException>(() =>
            AuthenticationProtocol.GetPinAttemptsAsync(backend, TestContext.Current.CancellationToken));
    }

    private static async Task<PivSession> CreateSessionAsync(ScriptedBackend backend)
    {
        var connection = new RecordingSmartCardConnection([0x90, 0x00], [5, 7, 0, 0x90, 0x00],
            [0x01, 0x01, 0x0A, 0x02, 0x02, 0x00, 0x00, 0x05, 0x01, 0x01, 0x90, 0x00]);
        var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        typeof(PivSession).GetField("_backend", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(session, backend);
        return session;
    }
}
