using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Configuration;
using MikuSB.Data;
using MikuSB.GameServer.Command.Commands;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using Meals = MikuSB.GameServer.Server.CallGS.Handlers.Daily.VigourSupply_CheckRefresh;

namespace MikuSB.GameServer.Server.CallGS;

// Direct game packets already run in Connection.PlayerActions. Never accept a console command,
// user ID, reward ID or amount. The client picks an ordinal from its last server-issued list.
[CallGSApi("LocalSolo_Menu")]
internal sealed class NativeSoloMenu : ICallGSHandler
{
    private sealed record Offer(string Nonce, DateTimeOffset Until, string Topic, LocalSoloChoice[] Rows, bool Confirmation);
    private sealed class MenuSession(PlayerInstance player, Connection connection)
    {
        internal readonly string Token = Guid.NewGuid().ToString("N");
        internal readonly int Owner = player.Uid;
        internal readonly string Login = connection.SessionId;
        internal readonly long Generation = LocalPractice.Generation(player);
        internal Offer? Current;
    }

    private static readonly ConditionalWeakTable<Connection, MenuSession> Sessions = new();

    internal static void Advertise(PlayerInstance player, JsonObject request, JsonObject response)
    {
        if (ScriptRequest.UInt(request["nLocalMenuVersion"]) != 1 ||
            ScriptRequest.UInt(request["nLocalMenuLogin"]) is not (> 0 and var login) ||
            player.Connection is not { RemoteEndPoint: { } remote } peer ||
            !IPAddress.IsLoopback(remote.Address) || CommunityLogin.Active(peer) != player) return;
        var session = new MenuSession(player, peer);
        Sessions.AddOrUpdate(peer, session);
        response["nLocalMenuLogin"] = login;
        response["sLocalMenu"] = session.Token;
    }

    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var request = param.Length <= 512 ? ScriptRequest.Parse(param) : null;
        var serial = ScriptRequest.UInt(request?["nRequest"]);
        var token = ScriptRequest.Text(request?["sSession"]);
        var sync = new NtfSyncPlayer();
        var reply = await Process(connection, request, DateTimeOffset.UtcNow, sync);
        await CallGSRouter.SendScript(connection, "LocalSolo_Menu", JsonSerializer.Serialize(new {
            nRequest = serial, sSession = token, tbReply = reply
        }), sync.CalculateSize() == 0 ? null! : sync);
    }

    private static object Error(string message) => new { sKind = "error", sMessage = message };

    internal static async Task<object> Process(Connection connection, JsonObject? request, DateTimeOffset now, NtfSyncPlayer sync)
    {
        if (request == null || ScriptRequest.UInt(request["nRequest"]) == 0)
            return Error("请求无效，请重新打开单机玩法。");
        if (!Sessions.TryGetValue(connection, out var session) ||
            CommunityLogin.Active(connection) is not { } player || player.Uid != session.Owner ||
            connection.SessionId != session.Login || session.Generation != LocalPractice.Generation(player) ||
            ScriptRequest.Text(request["sSession"]) != session.Token)
            return new { sKind = "expired", sMessage = "登录已变化，请重新登录后再打开单机玩法。" };

        var op = ScriptRequest.Text(request["sAction"]);
        var topic = ScriptRequest.Text(request["sTopic"]);
        if (op == "list" && request.Count == 4 && topic is
            ("meal" or "house" or "pass" or "resign" or "wish" or "board" or "boss" or "dark" or "records" or "survey" or "inbox"))
        {
            session.Current = null;
            var list = await List(player, topic, now);
            var rows = list.Choices ?? [];
            var offer = new Offer(Guid.NewGuid().ToString("N"), now.AddMinutes(2), topic, rows, false);
            session.Current = offer;
            return new {
                sKind = "list", sMessage = list.Text, sOffer = offer.Nonce,
                tbRows = rows.Select(row => new { label = row.Label, detail = row.Detail }).ToArray()
            };
        }

        var current = session.Current;
        if (current == null || now >= current.Until || ScriptRequest.Text(request["sOffer"]) != current.Nonce)
            return Error("选择已过期或已处理，请刷新状态后再选。");
        if (op == "select" && !current.Confirmation && request.Count == 5)
        {
            var index = ScriptRequest.UInt(request["nChoice"]);
            if (index == 0 || index > current.Rows.Length) return Error("请从当前列表中选择一项。");
            var row = current.Rows[index - 1];
            var confirm = new Offer(Guid.NewGuid().ToString("N"), now.AddSeconds(30), current.Topic, [row], true);
            session.Current = confirm;
            return new {
                sKind = "confirm", sOffer = confirm.Nonce, sMessage = $"{row.Label}\n{row.Detail}",
                bDebit = current.Topic == "pass" && row.Id is 1 or 5 or 10
            };
        }
        if (op != "confirm" || !current.Confirmation || request.Count != 4)
            return Error("请先选择项目并确认。");

        // Consume the one-shot confirmation before awaiting any provider. A change in the
        // launcher, login, day, price, receipt or inventory invalidates the quoted option.
        session.Current = null;
        var selected = current.Rows[0];
        var actual = await List(player, current.Topic, now);
        if (actual.Choices?.Contains(selected) != true)
            return Error("项目状态已变化，请刷新后重新选择。");
        var text = current.Topic switch
        {
            "meal" => CommandReward.Meal(player, sync, (selected.Id, selected.Label), now),
            "house" => await CommandReward.House(player, sync, (selected.Id, selected.Label)),
            _ => (await CommandSolo.InPlayerQueue(player, current.Topic, now, sync, selected.Id, selected.Key, confirmed: true)).Text
        };
        // A provider may legitimately return a refusal, an invitation or a status without a
        // grant. Show exactly its message; never synthesize a successful reward notification.
        return new { sKind = "result", sMessage = text };
    }

    private static Task<LocalReply> List(PlayerInstance player, string topic, DateTimeOffset now)
    {
        if (topic == "meal")
        {
            var rows = LocalRewardOptions.Meals.Select(row => {
                var status = CommandReward.MealLabel(Meals.Inspect(player, row.Id, now));
                var detail = GameData.VigourMeals.TryGetValue(row.Id, out var meal)
                    ? $"{status} · 北京时间 {meal.Start:HH:mm}–{meal.End:HH:mm} · 体力 +{meal.VigourNum}"
                    : status;
                return new LocalSoloChoice(row.Id, row.Label, detail, now.ToOffset(TimeSpan.FromHours(8)).ToString("yyyyMMdd"));
            }).ToArray();
            return Task.FromResult(new LocalReply(true, string.Join('\n', rows.Select(r => $"{r.Label}  {r.Detail}")), Choices: rows));
        }
        if (topic == "house")
        {
            var rows = LocalRewardOptions.Areas.Select(row => new LocalSoloChoice(row.Id, row.Label,
                CommandReward.HouseLabel(player, row.Id), GameData.HouseOverview.GetValueOrDefault(row.Id).ToString())).ToArray();
            return Task.FromResult(new LocalReply(true, string.Join('\n', rows.Chunk(2).Select(group =>
                string.Join("     ", group.Select(r => $"{r.Label}  {r.Detail}")))), Choices: rows));
        }
        return CommandSolo.InPlayerQueue(player, topic, now, new NtfSyncPlayer());
    }
}
