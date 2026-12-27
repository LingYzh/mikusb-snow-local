using Google.Protobuf;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Server;
using MikuSB.GameServer.Server.Packet.Recv.LocalCommunity;
using MikuSB.Proto;
using MikuSB.TcpSharp;
using System.Net;
using Xunit;

namespace MikuSB.GameServer.Tests.Community;

public sealed partial class CommunityTests
{
    private static ReqReconnect ResumeRequest(Connection source) => new()
    {
        Pid = (ulong)source.Player!.Uid, SessionId = source.SessionId, WorldChannel = 1
    };

    [Fact]
    public void Reconnect_requires_registered_loopback_saved_identity_and_single_use()
    {
        var old = owner.Connection!;
        var good = ResumeRequest(old);
        var registry = new LocalReconnect.SessionRegistry();
        registry.Register(old);
        Assert.Null(registry.Resume(Connect(), good, 101));
        var saved = false;
        registry.Detach(old, false, p =>
        {
            // A pending save must never expose a resumable player.
            Assert.Null(registry.Resume(Connect(), good, 101));
            saved = true;
            return p == owner;
        }, 100);
        Assert.True(saved);
        Assert.Null(registry.Resume(Connect(), good, 101));
        old.IsOnline = false;
        var wrongOwner = good.Clone();
        wrongOwner.Pid++;
        Assert.Null(registry.Resume(Connect(), wrongOwner, 101));
        var wrongSession = good.Clone();
        wrongSession.SessionId = "unrelated-local-session";
        Assert.Null(registry.Resume(Connect(), wrongSession, 101));
        Assert.Null(registry.Resume(Connect(ip: IPAddress.Parse("192.0.2.1")), good, 101));
        var alreadyBound = NewPlayer().Connection!;
        Assert.Null(registry.Resume(alreadyBound, good, 101));
        var current = Connect();
        Assert.Same(owner, registry.Resume(current, good, 100 + LocalReconnect.SessionRegistry.LifetimeMs - 1));
        Assert.Same(owner, current.Player);
        Assert.Same(current, owner.Connection);
        Assert.Equal(SessionStateEnum.ACTIVE, current.State);
        Assert.Equal(good.SessionId, current.SessionId);
        Assert.Null(registry.Resume(Connect(), good, 101));
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("logout")]
    [InlineData("save-failed")]
    [InlineData("replaced")]
    [InlineData("removed")]
    [InlineData("nonloopback-origin")]
    [InlineData("unregistered")]
    public void Ineligible_sessions_always_require_normal_login(string reason)
    {
        var registry = new LocalReconnect.SessionRegistry();
        var old = reason == "nonloopback-origin" ? Connect(owner, IPAddress.Parse("192.0.2.2")) : owner.Connection!;
        var request = ResumeRequest(old);
        if (reason != "unregistered") registry.Register(old);
        registry.Detach(old, reason == "logout", _ => reason != "save-failed", 10);
        old.IsOnline = false;
        if (reason == "replaced") registry.Register(Connect(owner));
        if (reason == "removed") DatabaseHelper.UidInstanceMap.TryRemove(owner.Uid, out _);
        var target = Connect();
        Assert.Null(registry.Resume(target, request, reason == "expired" ? 120010 : 11));
        Assert.Null(target.Player);
        Assert.Equal("", target.SessionId);
        Assert.Equal(SessionStateEnum.WAITING_FOR_TOKEN, target.State);
    }

    [Fact]
    public void Real_checkpoint_saves_all_rows_before_resume_and_fails_closed_on_a_missing_inventory()
    {
        var old = owner.Connection!;
        var request = ResumeRequest(old);
        LocalReconnect.Register(old);
        owner.Data.Name = "Saved before disconnect";
        LocalReconnect.Detach(old, revoke: false);
        old.IsOnline = false;
        Assert.Equal(owner.Data.Name, db.Queryable<MikuSB.Database.Player.PlayerGameData>()
            .Single(p => p.Uid == owner.Uid).Name);
        var current = Connect();
        Assert.Same(owner, LocalReconnect.Resume(current, request));
        // A new successful login, distinct from the just-consumed resume, registers the next ticket.
        var next = Connect(owner);
        LocalReconnect.Register(next);
        var second = ResumeRequest(next);
        owner.Data.Name = "Must roll back";
        db.Deleteable<InventoryData>().Where(b => b.Uid == owner.Uid).ExecuteCommand();
        LocalReconnect.Detach(next, revoke: false);
        next.IsOnline = false;
        Assert.Null(LocalReconnect.Resume(Connect(), second));
        Assert.Equal("Saved before disconnect", db.Queryable<MikuSB.Database.Player.PlayerGameData>()
            .Single(p => p.Uid == owner.Uid).Name);
    }

    [Fact]
    public async Task Reconnect_handler_uses_the_retained_player_and_does_not_run_new_character_grants()
    {
        var old = owner.Connection!;
        var request = ResumeRequest(old);
        LocalReconnect.Register(old);
        LocalReconnect.Detach(old, revoke: false);
        old.IsOnline = false;
        var current = Connect();
        await new HandlerReqReconnect().OnHandle(current, request.ToByteArray(), 0);
        Assert.Same(owner, current.Player);
        Assert.Equal(SessionStateEnum.ACTIVE, current.State);
        Assert.Empty(owner.CharacterManager.CharacterData.Characters);
        Assert.Empty(owner.InventoryManager.InventoryData.Items);
        var replay = Connect();
        await new HandlerReqReconnect().OnHandle(replay, request.ToByteArray(), 0);
        Assert.Null(replay.Player);
    }
}
