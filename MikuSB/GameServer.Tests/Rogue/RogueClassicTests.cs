using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Rogue;
using Xunit;

namespace MikuSB.GameServer.Tests.Rogue;

public sealed partial class RogueContracts
{
    [Fact]
    public async Task Classic_crosses_three_pages_with_random_fight_rest_and_event_choices()
    {
        await Call("RogueLogic_EnterRogue");
        const string tables = "dlc/dlc1/rogue/";
        var map = RogueData.Rows(tables + "map1").Where(r => r.U("MapID") == 10003).ToDictionary(r => r.U("ID"));
        var node = map[10001];
        uint rest = 0;
        HashSet<uint> effects = [];
        for (var i = 0; i < map.Count && node["Next"].At(0).Num() > 0; i++)
        {
            node = map[node["Next"].At(0).Num()];
            var id = node.U("ID");
            var type = node.U("Node");
            var request = new JsonObject { ["nID"] = id, ["nType"] = type };
            if (type != 0) await Call("RogueLogic_ClientMoveNext", request.ToJsonString());
            var level = node.U("LevelID");
            if (type == 4)
                request["nSelectIndex"] = rest++ % 3 + 1;
            if (type == 2)
            {
                var idx = id is 10021 or 10051 or 20021 ? 3u : 1u;
                var cfg = RogueData.Find(tables + "random", node.U("RandomID"))!;
                var effect = cfg["Effect" + idx].Ids();
                effects.Add(effect[0]);
                if (effect[0] == 6) level = effect[1];
                request["nSelectIndex"] = idx;
            }
            if (level == 0)
                await Call("RogueLogic_FinishNode", request.ToJsonString());
            else
            {
                request["nState"] = 1;
                request["nLevelID"] = level;
                var seed = (await Call("RogueLogic_FinishNode", request.ToJsonString())).At(0).U("nSeed");
                Assert.True(seed > 0);
                request["nState"] = 2;
                request["nSeed"] = seed;
                request["tbKill"] = new JsonObject { ["unit"] = 2 };
                await Call("Rogue_LevelSettlement", request.ToJsonString());
            }
            Assert.Equal(id, Read(25, 1).U("nCurNode"));
            Assert.Equal(2u, Read(25, 2)[id.ToString()].U("nState"));
        }
        Assert.True(effects.SetEquals([1, 3, 4, 6]));
        Assert.True(rest >= 3);
        Assert.Equal(30101u, Read(25, 1).U("nCurNode"));
        Assert.Equal(0u, Read(25, 1).U("nAvaActTimes"));
    }
}
