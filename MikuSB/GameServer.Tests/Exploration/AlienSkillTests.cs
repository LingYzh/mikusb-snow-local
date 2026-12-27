using MikuSB.GameServer.Server.CallGS.Handlers.AlienDefense;
using MikuSB.Util;
using Xunit;

namespace MikuSB.GameServer.Tests.Exploration;

public sealed partial class ExplorationTests
{
    [Theory]
    [InlineData(600, false, true, 100)]
    [InlineData(599, false, true, 0)]
    [InlineData(601, false, true, 0)]
    [InlineData(600, false, false, 0)]
    [InlineData(0, true, false, 127)]
    [InlineData(600, true, true, 127)]
    public async Task Alien_second_price_honors_explicit_entries_and_requires_a_matching_medal_budget(
        uint budget, bool explicitCost, bool sameCash, uint price)
    {
        var original = ConfigManager.Config.Path.ResourcePath;
        try
        {
            ConfigManager.Config.Path.ResourcePath = Path.Combine(original, $"alien-{budget}-{explicitCost}-{sameCash}");
            Table("cash/cash", """[{"ID":53,"GDPL":"4,1,26,1"},{"ID":54,"GDPL":"4,1,27,1"}]""");
            Table("dlc/AlienDefense/alienlist", """[{"Id":4,"CashID":53}]""");
            var cost = explicitCost ? "[[53,150],[53,127]]" : """{"53":150}""";
            Table("dlc/AlienDefense/aliendefense_pal_main", $$$"""
                [{"SeasonID":4,"Id":1,"Pal_Type":1,"ExtraPassive02":[3301],"ExtraPassive02Cost":{"53":100},
                  "ExtraPassive03":[99001,99002],"ExtraPassive03Cost":{{{cost}}},
                  "ExtraPassive04":[99005,99006],"ExtraPassive04Cost":{"53":150}}]
                """);
            Table("dlc/AlienDefense/alienaward", $$"""
                [{"SeasonID":4,"Index":1,"ScoreAward":[[4,1,{{(sameCash ? 26 : 27)}},1,{{budget}}]]}]
                """);
            Set(143, 1, 4);
            Set(143, 252, 1);
            Set(143, 302, 0x111); // Old save already paid for the first rank of every slot.
            var action = new AlienDefenseActions();
            const string request = """{"nPalIdx":1,"nSkillIdx":2}""";
            const string upgrade = "AlienDefense_UpgradeSkill";
            Set(1, 107, 99);
            Assert.NotNull((await Call(action, upgrade, request))["sErr"]);
            Assert.Equal(0x111u, Get(143, 302));
            Assert.Equal(99u, Get(1, 107));
            Set(1, 107, 300);
            var result = await Call(action, upgrade, request);
            Assert.Equal(price > 0, result["sErr"] == null);
            Assert.Equal(price > 0 ? 0x121u : 0x111u, Get(143, 302));
            Assert.Equal(300u - price, Get(1, 107));
            Assert.NotNull((await Call(action, upgrade, request))["sErr"]);
            Assert.Equal(300u - price, Get(1, 107));
        }
        finally { ConfigManager.Config.Path.ResourcePath = original; }
    }
}
