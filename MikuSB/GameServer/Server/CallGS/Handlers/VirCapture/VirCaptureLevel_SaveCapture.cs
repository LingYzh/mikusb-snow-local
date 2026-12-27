using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;
using MikuSB.Enums.Item;

namespace MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;

[CallGSApi("VirCaptureLevel_SaveCapture")]
internal sealed class VirCaptureLevel_SaveCapture : ExplorationAction
{
    internal override async Task<JsonNode> Run(Expedition e, string api, JsonObject p, JsonNode? raw)
    {
        var map = p.U("nLevelID");
        var point = p.U("nRegionId");
        var run = e.Match(201, map, p.U("nSeed"));
        if (run == null || point == 0 || !GameData.VirCaptureCaptureRegionData.TryGetValue(map, out var region)) return Bad();
        var key = point.ToString();
        run.Options ??= new JsonObject();
        if (run.Options.ContainsKey(key)) return Bad("ui.TxtReceived");
        var gdpl = VirCaptureCaptureRewardResolver.ResolveGdpl(e, region, point);
        if (gdpl == null || gdpl.Count < 4 || gdpl[0] != (uint)ItemTypeEnum.TYPE_MONSTER_CARD ||
            !GameData.MonsterCardData.TryGetValue(GameResourceTemplateId.FromGdpl(gdpl), out var card)) return Bad();
        var act = Find("dlc/vircapture/timelist", e.Get(128, 1), "Id");
        var bag = e.Player.InventoryManager.InventoryData.Items.Values.Count(x => x.ItemType == ItemTypeEnum.TYPE_MONSTER_CARD);
        if (act == null || bag >= act.U("BagLimit")) return Bad("vircapture.vircapture_base22");
        var colorLimit = act["ColorLimit"].U(card.Color.ToString());
        if (colorLimit > 0 && e.Get(128, 10 + card.Color) >= colorLimit) return Bad("error.condition_limit");
        var item = await e.Player.InventoryManager.AddMonsterCardItem(gdpl[1], gdpl[2], gdpl[3], sendPacket: false);
        if (item == null) return Bad();

        run.Options[key] = item.UniqueId;
        OfflineState.Write(e.Player, 201, run);
        VirCaptureStateHelper.SetPointState(e.Player, map, point, 2, e.Sync);
        ExplorationLogin.InitializeMonster(item);
        e.Sync.Items.Add(item.ToProto());
        e.Set(128, 4, 1);
        e.Set(128, 5, (uint)bag + 1);
        e.Add(128, 10 + card.Color, 1);
        if (card.RikiId != 0) e.Add(135, card.RikiId, 1);
        CaptureProgress.AddExperience(e, card.Exp);
        CaptureTasks.Point(e, map, point);
        ExplorationMissions.Record(e, 201, 1);
        return new JsonObject
        {
            ["nLevelID"] = map, ["nRegionId"] = point, ["nAddItemId"] = item.UniqueId,
            ["tbGDPL"] = new JsonArray(gdpl.Select(n => JsonValue.Create(n)).ToArray())
        };
    }
}
