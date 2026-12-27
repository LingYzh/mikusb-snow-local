using System.Text.Json;
using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Activity;

[CallGSApi("NitaMonolopy_GameSettlement")]
public sealed class NitaMonolopy_GameSettlement : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var player = connection.Player!;
        var saved = player.Data.StrAttrs.FirstOrDefault(x => x.Gid == NitaMonolopyState.StrGroupId && x.Sid == 1);
        var request = ActivityRequestParser.ReadRequest(param);
        if (saved == null || string.IsNullOrEmpty(saved.Val))
        {
            await CallGSRouter.SendScript(connection, "NitaMonolopy_GameSettlement", "{\"sErr\":\"ui.TxtNotOpen\"}");
            return;
        }
        var game = ActivityRequestParser.ReadRequest(saved.Val);
        if (!NitaMonolopyState.CurrentRound(player, request) ||
            !NitaMonolopyState.Number(request, "nMoney", out var money) ||
            !NitaMonolopyState.Number(game, "CurMoney", out var savedMoney) || money > savedMoney)
        {
            await CallGSRouter.SendScript(connection, "NitaMonolopy_GameSettlement", "{\"sErr\":\"error.BadParam\"}");
            return;
        }

        var sync = new NtfSyncPlayer();
        var attrCount = player.Data.Attrs.Count;
        var experience = RewardGrant.GetOrCreateAttr(player, NitaMonolopyState.GroupId, NitaMonolopyState.TreeExperienceSid);
        var past = experience.Val;
        experience.Val = uint.MaxValue - experience.Val < money ? uint.MaxValue : experience.Val + money;
        RewardGrant.SyncAttr(player, sync, experience);
        var rounds = RewardGrant.GetOrCreateAttr(player, NitaMonolopyState.GroupId, NitaMonolopyState.RoundSid);
        var previousRound = rounds.Val;
        if (rounds.Val < uint.MaxValue) rounds.Val++;
        RewardGrant.SyncAttr(player, sync, rounds);
        var cells = player.Data.StrAttrs.Where(x => x.Gid == NitaMonolopyState.StrGroupId &&
            (x.Sid == 1 || x.Sid is >= 10 and < 110) && !string.IsNullOrEmpty(x.Val)).Select(a => (a, a.Val)).ToArray();
        foreach (var (attr, _) in cells)
        {
            attr.Val = "";
            sync.CustomStr[player.ToShiftedAttrKey(attr.Gid, attr.Sid)] = "";
        }
        if (!DatabaseHelper.TrySaveDatabaseType(player.Data))
        {
            experience.Val = past;
            rounds.Val = previousRound;
            player.Data.Attrs.RemoveRange(attrCount, player.Data.Attrs.Count - attrCount);
            foreach (var (attr, value) in cells) attr.Val = value;
            await CallGSRouter.SendScript(connection, "NitaMonolopy_GameSettlement", """{"sErr":"error.BadParam"}""");
            return;
        }
        await CallGSRouter.SendScript(connection, "NitaMonolopy_GameSettlement",
            JsonSerializer.Serialize(new { nMoney = money, nEX = experience.Val }), sync);
    }
}

[CallGSApi("NitaMonolopy_GetTreeAward")]
public sealed class NitaMonolopy_GetTreeAward : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var index = ActivityRequestParser.ReadId(ActivityRequestParser.ReadRequest(param), "nTreeIdx");
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        if (!NitaMonolopyState.TryClaim(player, sync, index, out var rewards))
        {
            await CallGSRouter.SendScript(connection, "NitaMonolopy_GetTreeAward", "{\"sErr\":\"error.BadParam\"}");
            return;
        }
        await RewardGrant.GrantManyAsync(player, sync, rewards);
        RewardGrant.Save(player);
        await CallGSRouter.SendScript(connection, "NitaMonolopy_GetTreeAward", JsonSerializer.Serialize(new { nTreeIdx = index }), sync);
    }
}

[CallGSApi("NitaMonolopy_GetAllTreeAward")]
public sealed class NitaMonolopy_GetAllTreeAward : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var request = ActivityRequestParser.ReadRequest(param);
        if (request.ValueKind != JsonValueKind.Object || request.EnumerateObject().Any())
        {
            await CallGSRouter.SendScript(connection, "NitaMonolopy_GetAllTreeAward", """{"sErr":"error.BadParam"}""");
            return;
        }
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        var indices = new List<uint>();
        var rewards = new List<uint[]>();
        for (uint index = 1; index <= NitaMonolopyState.Levels.Length; index++)
        {
            if (!NitaMonolopyState.TryClaim(player, sync, index, out var levelRewards))
                continue;
            indices.Add(index);
            rewards.AddRange(levelRewards);
        }
        await RewardGrant.GrantManyAsync(player, sync, rewards);
        if (indices.Count > 0)
            RewardGrant.Save(player);
        await CallGSRouter.SendScript(connection, "NitaMonolopy_GetAllTreeAward",
            JsonSerializer.Serialize(new { tbTreeIdx = indices, tbRewards = rewards }), sync);
    }
}
