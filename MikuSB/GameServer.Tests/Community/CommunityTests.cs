using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json.Nodes;
using Google.Protobuf;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.Database.Character;
using MikuSB.Database.Inventory;
using MikuSB.Database.Lineup;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Character;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Lineup;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server;
using MikuSB.GameServer.Server.CallGS.Handlers.Community;
using MikuSB.GameServer.Server.Packet;
using MikuSB.GameServer.Server.Packet.Recv.Friend;
using MikuSB.GameServer.Server.Packet.Recv.LocalCommunity;
using MikuSB.GameServer.Server.Packet.Recv.Mail;
using MikuSB.GameServer.Server.Packet.Send.Friend;
using MikuSB.Proto;
using MikuSB.TcpSharp;
using MikuSB.Util;
using SqlSugar;
using Xunit;

namespace MikuSB.GameServer.Tests.Community;

// OfflineProgressData supplies the normal reward tables. Each test owns its own SQLite
// file, fake session and game rows. No listener, real socket connection or account is used.
[Collection("Offline progress")]
public sealed partial class CommunityTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("MikuSB-Community-");
    private readonly SqlSugarScope? previousDb = DatabaseHelper.sqlSugarScope;
    private readonly List<TestConnection> connections = [];
    private readonly List<int> ids = [];
    private readonly SqlSugarScope db;
    private readonly uint today = OfflineActivityState.SignDayNow();
    private readonly PlayerInstance owner;

    private sealed class TestConnection(IPAddress ip) : Connection(
        new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp), new IPEndPoint(ip, 0)), IDisposable
    {
        public override void Start() => State = SessionStateEnum.WAITING_FOR_TOKEN;
        public void Dispose()
        {
            Socket.Dispose();
            CancelToken.Dispose();
        }
    }

    public CommunityTests()
    {
        db = new SqlSugarScope(new ConnectionConfig
        {
            ConnectionString = $"Data Source={Path.Combine(folder.FullName, "players.db")};Pooling=False;",
            DbType = DbType.Sqlite,
            IsAutoCloseConnection = true,
            ConfigureExternalServices = new ConfigureExternalServices { SerializeService = new CustomSerializeService() }
        });
        DatabaseHelper.sqlSugarScope = db;
        db.CodeFirst.InitTables<PlayerGameData, InventoryData, CharacterData, LineupData>();
        owner = NewPlayer();
    }

    private TestConnection Connect(PlayerInstance? player = null, IPAddress? ip = null)
    {
        var connection = new TestConnection(ip ?? IPAddress.Loopback);
        connections.Add(connection);
        if (player != null)
        {
            player.Connection = connection;
            connection.Player = player;
            connection.SessionId = "test-session-" + connections.Count;
            connection.State = SessionStateEnum.ACTIVE;
        }
        return connection;
    }

    private PlayerInstance NewPlayer(uint level = 35)
    {
        var uid = 910_000 + ids.Count;
        ids.Add(uid);
        var row = new PlayerGameData { Uid = uid, Name = $"User{uid}", Level = level };
        DatabaseHelper.CreateInstance(row);
        return Open(row);
    }

    private PlayerInstance Open(PlayerGameData data)
    {
        var player = new PlayerInstance(data) { Uid = data.Uid };
        player.InventoryManager = new InventoryManager(player);
        player.CharacterManager = new CharacterManager(player);
        player.LineupManager = new LineupManager(player);
        Connect(player);
        return player;
    }

    private PlayerInstance Reload(PlayerInstance player)
    {
        DatabaseHelper.UidInstanceMap.TryRemove(player.Uid, out _);
        return Open(DatabaseHelper.GetInstance<PlayerGameData>(player.Uid)!);
    }

    private static byte[] Id(ulong id) => new SimpleUint { Data = id }.ToByteArray();
    private static byte[] Text(string value) => new SimpleString { Data = value }.ToByteArray();
    private static IDArray Ids(params int[] values) => new() { Ids = { values.Select(x => (ulong)x) } };
    private static async Task<T> Reply<T>(CommunityRequest handler, PlayerInstance actor, byte[] request)
        where T : IMessage<T> =>
        Assert.IsType<T>(await handler.Reply(actor.Connection!, request));
    private static async Task<bool> Bool(CommunityRequest handler, PlayerInstance actor, byte[] request) =>
        (await Reply<SimpleBoolean>(handler, actor, request)).Data;
    private static async Task<ulong> Number(CommunityRequest handler, PlayerInstance actor, ulong id) =>
        (await Reply<SimpleUint>(handler, actor, Id(id))).Data;

    public void Dispose()
    {
        foreach (var connection in connections) connection.Dispose();
        foreach (var id in ids) DatabaseHelper.UidInstanceMap.TryRemove(id, out _);
        DatabaseHelper.sqlSugarScope = previousDb;
        db.Dispose();
        folder.Delete(recursive: true);
    }

    [Fact]
    public async Task Native_handlers_are_unique_and_unbound_or_malformed_requests_cannot_mutate()
    {
        int[] requests = [
            3, 11, 13, 15, 17, 19, 23, 25, 27, 29, 31, 33, 35, 37, 39, 41, 43, 45, 47, 55, 57, 59, 61
        ];
        var types = typeof(Handler).Assembly.GetTypes();
        var unknown = Connect();
        foreach (var id in requests)
        {
            var type = Assert.Single(types, t => t.GetCustomAttribute<Opcode>()?.CmdId == id);
            var handler = Assert.IsAssignableFrom<Handler>(Activator.CreateInstance(type));
            if (id == CmdIds.ReqReconnect)
            {
                await handler.OnHandle(unknown, [0x80]);
                Assert.Null(unknown.Player);
                continue;
            }
            var native = Assert.IsAssignableFrom<CommunityRequest>(handler);
            Assert.Equal(id + 1, native.Response);
            Assert.Equal(native.Failure.ToByteArray(), (await native.Reply(unknown, Id(1))).ToByteArray());
            Assert.Equal(native.Failure.ToByteArray(), (await native.Reply(owner.Connection!, [0x80])).ToByteArray());
            Assert.Equal(native.Failure.ToByteArray(), (await native.Reply(owner.Connection!, new byte[65537])).ToByteArray());
        }
        Assert.Empty(owner.Data.StrAttrs);
        Assert.Empty(owner.Data.Attrs);
        Assert.False(await Bool(new HandlerReqRecord(), owner, Text("unsupported")));
    }

    [Fact]
    public async Task Account_guide_and_signature_persist_and_never_select_a_request_supplied_player()
    {
        var other = NewPlayer();
        var request = new ReqAccountInfo { Provider = other.Data.Name }.ToByteArray();
        var info = await Reply<AccountInfo>(new HandlerReqAccountInfo(), owner, request);
        Assert.Equal((ulong)owner.Uid, info.Pid);
        Assert.Equal(owner.Data.Name, info.Account);
        Assert.Equal(0u, info.NewGuide);
        Assert.NotEmpty(Assert.IsType<AccountInfo>(await new HandlerReqAccountInfo().Reply(Connect(), request)).ErrorInfo);
        Assert.Equal(1ul, await Number(new HandlerReqSetNewGuide(), owner, 1));
        Assert.Equal(1ul, await Number(new HandlerReqSetNewGuide(), owner, 1));
        Assert.False(await Bool(new HandlerReqSetNewGuide(), owner, Id(0)));
        var text = new string('雪', 20);
        Assert.Equal(text, (await Reply<SimpleString>(new HandlerReqResign(), owner, Text(text))).Data);
        Assert.False(await Bool(new HandlerReqResign(), owner, Text(text + "x")));
        var back = Reload(owner);
        Assert.Equal(1u, CommunitySettings.Account(back).NewGuide);
        Assert.Equal(5u, back.Data.Attrs.Single(a => a.Gid == 4 && a.Sid == 0).Val);
        Assert.Equal(text, back.ToServerFriendProto().Sign);
        var snapshot = new Proto.Player();
        CommunityLogin.Fill(back, snapshot);
        Assert.Equal(text, snapshot.Sign);
        Assert.NotEqual(text, other.Data.Signature);
    }

    [Fact]
    public async Task Roster_accepts_key_value_updates_and_deletion_but_rejects_a_foreign_owner_or_bad_entry()
    {
        var handler = new HandlerReqSetCustomRoster();
        var delta = new CustomRoster { Pid = (ulong)owner.Uid, Roster = { ["monster:1"] = "霜" } };
        Assert.True(await Bool(handler, owner, delta.ToByteArray()));
        delta.Pid++;
        Assert.False(await Bool(handler, owner, delta.ToByteArray()));
        delta.Pid--;
        delta.Roster["monster:1"] = "Changed";
        delta.Roster["monster:2"] = "a\nb";
        Assert.False(await Bool(handler, owner, delta.ToByteArray()));
        var back = Reload(owner);
        var roster = CommunitySettings.Read(back).ToRoster(back);
        Assert.Equal((ulong)owner.Uid, roster.Pid);
        Assert.Equal("霜", Assert.Single(roster.Roster).Value);
        Assert.True(await Bool(handler, back, new StringArray { List = { "monster:1", "" } }.ToByteArray()));
        Assert.Empty(CommunitySettings.Read(Reload(back)).Roster);
    }

    [Theory]
    [InlineData("普通备注", true)]
    [InlineData("Alpha 3", true)]
    [InlineData("  ", false)]
    [InlineData("bad\ntext", false)]
    [InlineData("abc|def", false)]
    [InlineData("a\u202Eb", false)]
    public async Task Local_word_check_uses_client_mask_and_refuses_controls(string input, bool allowed) =>
        Assert.Equal(allowed, await Bool(new HandlerReqWordFilter(), owner, Text(input)));

    [Fact]
    public async Task World_counter_uses_the_saved_phase_and_rejects_an_unknown_name()
    {
        var root = ConfigManager.Config.Path.ResourcePath;
        try
        {
            var directory = Directory.CreateDirectory(Path.Combine(folder.FullName, "challenge", "worldboss"));
            File.WriteAllText(Path.Combine(directory.FullName, "worldbosslist.json"),
                """[{"Id":1,"ActID":2,"LevelList":[2511]}]""");
            ConfigManager.Config.Path.ResourcePath = folder.FullName;
            foreach (var (sid, val) in new (uint, uint)[] { (1011, 1), (1012, 4567890), (1016, 1), (1017, 2) })
                RewardGrant.GetOrCreateAttr(owner, 179, sid).Val = val;
            var handler = new HandlerReqGlobalCounter();
            var value = await Reply<GlobalCounterInfo>(handler, owner, Text("WorldBoss_Global_2511"));
            Assert.Equal("WorldBoss_Global_2511", value.CounterName);
            Assert.Equal(4u, value.Value);
            Assert.Equal("", (await Reply<GlobalCounterInfo>(handler, owner, Text("WorldBoss_Global_0001"))).CounterName);
        }
        finally { ConfigManager.Config.Path.ResourcePath = root; }
    }

    [Fact]
    public void Chat_channels_persist_and_log_only_requests_do_not_echo_or_keep_private_text()
    {
        var handler = new CommunityActions();
        var (_, sync) = handler.Apply(owner, "Chat_BlockSettings", JsonNode.Parse("[1,0,1,0]"));
        Assert.NotNull(sync);
        for (uint i = 1; i <= 4; i++)
        {
            Assert.Equal(i % 2, sync.Custom[owner.ToShiftedAttrKey(126, i)]);
            Assert.Equal(i % 2, sync.Custom[owner.ToPackedAttrKey(126, i)]);
        }
        Assert.NotNull(handler.Apply(owner, "Chat_BlockSettings", JsonNode.Parse("[0,1,2,1]")).Payload["sErr"]);
        var back = Reload(owner);
        Assert.Equal(2, back.Data.Attrs.Where(x => x.Gid == 126).Sum(x => (int)x.Val));
        var peer = NewPlayer();
        var report = JsonNode.Parse($$"""{"Pid":{{peer.Uid}},"Type":3,"Reason":2,"Content":"private text"}""");
        handler.Apply(back, "Chat_Report", report);
        handler.Apply(back, "Chat_Report", report);
        handler.Apply(back, "FavMailLog", JsonNode.Parse("""{"tbLog":{"FavorMailAction":[42,1,"private sender","private mail"]}}"""));
        handler.Apply(back, "FavMailLog", JsonNode.Parse("""{"tbLog":{"FavorMailAction":[42,2,"private sender","private mail"]}}"""));
        handler.Apply(back, "FavMailLog", JsonNode.Parse("""{"tbLog":{"AnimePlay":[2,"private sequence",1]}}"""));
        var counts = OfflineState.Read<CommunityActions.LocalCounts>(back, CommunityActions.Slot);
        Assert.Equal(1u, counts.ReportReasons[1]);
        Assert.Equal((1u, 1u, 1u, 1u), (counts.Removed, counts.Recovered, counts.Played, counts.Skipped));
        Assert.DoesNotContain("private", CommunityStore.GetSlot(back, CommunityActions.Slot));
        Assert.Equal("", handler.ResponseApi("Chat_Report"));
        Assert.Equal("", handler.ResponseApi("FavMailLog"));
        Assert.Equal("Chat_BlockSettings", handler.ResponseApi("Chat_BlockSettings"));
    }
}
