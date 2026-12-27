using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.House;

[HouseFunc("SetPlayerRingInfo")]
public sealed class SetPlayerRingInfo : IHouseFuncHandler
{
    public Task Handle(Connection connection, string param)
    {
        var root = HouseJson.ParseObject(param);
        var ring = HouseJson.UInt(root?["RingId"], uint.MaxValue);
        var pos = HouseJson.UInt(root?["RingPos"]);
        var offset = root?.ContainsKey("RingOffset") == true ? HouseJson.UInt(root["RingOffset"], uint.MaxValue) : 0;
        var reply = new JsonObject { ["RingId"] = ring, ["RingPos"] = pos, ["RingOffset"] = offset };
        var changes = new Dictionary<uint, uint>();
        if (pos is >= 1 and <= 10 && offset <= 2 && (ring == 0 || OwnsRing(connection, ring)))
        {
            // One owned ring occupies one slot across both hands. Preserve both neighbouring slots.
            var target = HouseAttr.PlayerRingInfoSidBase + pos;
            for (var sid = HouseAttr.PlayerRingInfoSidBase + 1; sid <= HouseAttr.PlayerRingInfoSidBase + 10; ++sid)
            {
                var before = HouseAttr.Read(connection.Player!, sid);
                var next = before;
                if (ring != 0)
                    for (var shift = 0; shift <= 20; shift += 10)
                        if (((before >> shift) & 1023) == ring)
                            next &= ~(1023u << shift);
                if (sid == target)
                {
                    var shift = (int)offset * 10;
                    next = (next & ~(1023u << shift)) | (ring << shift);
                }
                if (sid == target || before != next)
                    changes[sid] = next;
            }
        }
        return HouseAttr.CommitChoice(connection, "SetPlayerRingInfo", reply, changes);
    }

    private static bool OwnsRing(Connection connection, uint id)
    {
        if (id > 50) return false;
        var row = LocalTables.Rows("house/ring_item").FirstOrDefault(r => LocalTables.Value(r, "GirlId") == id);
        if (row == null) return false;
        var gdpl = LocalTables.Numbers(row["tbGDPL"]);
        return gdpl.Length == 4 &&
            connection.Player!.InventoryManager.GetSkinItemByTemplateId(GameResourceTemplateId.FromGdpl(gdpl)) != null;
    }
}

[HouseFunc("ReadGirlLoveStory")]
[HouseFunc("GetGirlExLoveReward")]
[HouseFunc("GetHouseLevelReward")]
public sealed class ReadGirlLoveStory : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        if (HouseJson.ParseObject(param) is not { } request)
            return;
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        var house = new OfflineHouse(player, sync);
        var name = request["FuncName"]!.GetValue<string>();
        var response = new JsonObject();
        uint[][] awards;
        if (name == "GetHouseLevelReward")
        {
            var level = HouseJson.UInt(request["Level"]);
            awards = await house.ClaimLevel(level);
            response["Level"] = level;
        }
        else
        {
            var girl = HouseJson.UInt(request["GirlId"]);
            var index = HouseJson.UInt(request["Index"]);
            awards = name == "GetGirlExLoveReward" ? await house.ClaimReturnGift(girl) : await house.ClaimStory(girl, index);
            response["GirlId"] = girl;
            response["Index"] = index;
        }
        if (house.Changed)
            RewardGrant.Save(player);
        response[name == "GetGirlExLoveReward" ? "tbRewards" : "tbReward"] = RewardGrant.ToAwardArray(awards);
        await CallGSRouter.SendScript(connection, "House_Request",
            HouseRequestScript.Reply(name, awards.Length > 0, response), sync);
    }
}
