using System.Text;
using MikuSB.Configuration;
using MikuSB.Enums.Player;
using MikuSB.GameServer.Command;
using Xunit;

namespace MikuSB.GameServer.Tests.Network;

public sealed class LocalControlTests
{
    [Theory]
    [InlineData("/account delete 712", true)]
    [InlineData("  / @3 account @42  delete   user@example.test ", true)]
    [InlineData("@42 g level -1 80", true)]
    [InlineData("  /ga skin -1 @12345", true)]
    [InlineData("/ga profile -01 @8", true)]
    [InlineData("/girl add -1 -p3 @12345", true)]
    [InlineData("/girl level 3 60 @42", false)]
    [InlineData("/account list", false)]
    [InlineData("/account create user@example.test auto", false)]
    [InlineData("help giveall", false)]
    [InlineData("/solo pass 1 owner_offer @42", true)]
    [InlineData(" @42 solo  pass  0005 owner_offer", true)]
    [InlineData("/solo pass +10 owner_offer @42", true)]
    [InlineData("/solo pass 10001 owner_offer @42", false)]
    [InlineData("/solo pass 7435 owner_offer @42", false)]
    [InlineData("/solo survey 1 owner_option @42", false)]
    [InlineData("/solo records 1 owner_welcome @42", false)]
    public void ConfirmsDeletionAndMassChanges(string command, bool expected) =>
        Assert.Equal(expected, LocalControl.NeedsConfirmation(command));

    [Theory]
    [InlineData("22 -p7 -l13 -s6", 7, 13, 6)]
    [InlineData("-1 p7 l13 s6", 7, 13, 6)]
    [InlineData("22 -p1", 1, 1, 1)]
    public async Task AcceptsDocumentedOptionsAndLegacySpelling(string command, int p, int l, int s)
    {
        var args = new CommandArg(command, new TestSender());
        Assert.Equal(p, await args.GetOption('p'));
        Assert.Equal(l, await args.GetOption('l'));
        Assert.Equal(s, await args.GetOption('s'));
    }

    [Fact]
    public async Task MalformedOptionIsReportedInsteadOfSilentlyDefaulting()
    {
        var sender = new TestSender();
        var args = new CommandArg("5 -pvery", sender);
        Assert.Null(await args.GetOption('p'));
        Assert.Single(sender.Messages);
    }

    [Fact]
    public async Task PreservesUnicodeAndMultilineResults()
    {
        var value = new LocalReply(true, "角色\n第二行", [new(41, "测试账号", "本地玩家", true)], [new(32, ulong.MaxValue, 75)],
            [new(5, "购买 5 级", "本地消耗 1000 数据金", "29_B-5")]);
        using var pipe = new MemoryStream();
        await LocalControl.WriteAsync(pipe, value, LocalControl.ReplyLimit, default);
        pipe.Position = 0;
        var read = await LocalControl.ReadAsync<LocalReply>(pipe, LocalControl.ReplyLimit, default);
        Assert.Equal(value.Text, read.Text);
        Assert.Equal(value.Players, read.Players);
        Assert.Equal(value.Characters, read.Characters);
        Assert.Equal(value.Choices, read.Choices);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(8193)]
    [InlineData(int.MaxValue)]
    public async Task RejectsBadFrameSizeBeforePayloadAllocation(int size)
    {
        using var pipe = new MemoryStream(BitConverter.GetBytes(size));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            LocalControl.ReadAsync<LocalRequest>(pipe, LocalControl.RequestLimit, default));
    }

    [Fact]
    public async Task InterruptedFrameCannotRunPartialInput()
    {
        using var pipe = new MemoryStream([12, 0, 0, 0, .. Encoding.UTF8.GetBytes("partial")]);
        await Assert.ThrowsAsync<EndOfStreamException>(() =>
            LocalControl.ReadAsync<LocalRequest>(pipe, LocalControl.RequestLimit, default));
    }

    [Fact]
    public async Task OlderHostWithoutSessionIdentityCannotReceiveCommands()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            LocalControl.SendAsync("unused", new(Guid.Empty, "shutdown", Confirmed: true), default));
    }

    private sealed class TestSender : ICommandSender
    {
        public List<string> Messages { get; } = [];
        public int GetSender() => (int)ServerEnum.Console;
        public ValueTask SendMsg(string msg) { Messages.Add(msg); return ValueTask.CompletedTask; }
    }
}
