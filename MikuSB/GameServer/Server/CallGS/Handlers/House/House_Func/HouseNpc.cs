using System.Text.Json.Nodes;
using MikuSB.Database;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.House;

[HouseFunc("ChangeNpcSuit")]
[HouseFunc("ChangeNpcSuitByAreaId")]
[HouseFunc("ChangeGirlBeachSuitId")]
internal sealed class HouseNpc : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        var sync = new NtfSyncPlayer();
        var reply = Process(connection.Player!, ScriptRequest.Parse(param) ?? new(), sync, out var changed);
        if (changed != null)
            await connection.Player!.SendPacket(CmdIds.NtfSetAttr, changed);
        await CallGSRouter.SendScript(connection, "House_Request", reply, sync);
    }

    internal static string Process(PlayerInstance player, JsonObject request, NtfSyncPlayer sync, out NtfSetAttr? changed)
    {
        changed = null;
        var name = ScriptRequest.Text(request["FuncName"]) ?? "";
        var npc = HouseJson.UInt(request["NpcId"], uint.MaxValue);
        var suit = HouseJson.UInt(request["SuitId"], uint.MaxValue);
        var area = HouseJson.UInt(request["AreaId"]);
        var house = new OfflineHouse(player, sync);
        var attr = name == "ChangeGirlBeachSuitId" ? 8u : 7u;
        var ok = name switch
        {
            "ChangeNpcSuitByAreaId" => house.SetAreaSuit(npc, area, suit, out attr),
            "ChangeNpcSuit" or "ChangeGirlBeachSuitId" => suit <= ushort.MaxValue &&
                house.SetDecorAttribute(npc, attr, suit, false),
            _ => false
        };
        if (!ok) return HouseRequestScript.Reply(name, false);
        if (house.Changed)
        {
            DatabaseHelper.SaveDatabaseType(player.Data);
            var sid = npc * 50 + attr;
            changed = new NtfSetAttr { Gid = 101, Sid = sid, Val = HouseAttr.Read(player, sid) };
        }
        var response = new JsonObject { ["NpcId"] = npc, ["SuitId"] = suit };
        if (name == "ChangeNpcSuitByAreaId") response["AreaId"] = area;
        if (name == "ChangeNpcSuit") response["npcSuit"] = response.DeepClone();
        return HouseRequestScript.Reply(name, true, response);
    }
}
