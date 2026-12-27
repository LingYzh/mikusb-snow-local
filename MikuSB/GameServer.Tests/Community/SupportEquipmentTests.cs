using MikuSB.Database.Character;
using MikuSB.Database.Inventory;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.GameServer.Server.CallGS.Handlers.Girl;
using MikuSB.GameServer.Server.CallGS.Handlers.SupporterCard;
using Xunit;

namespace MikuSB.GameServer.Tests.Community;

public sealed partial class CommunityTests
{
    [Fact]
    public async Task Support_uses_the_client_model_and_only_transfers_the_confirmed_item_between_saved_presets()
    {
        using var data = new RebuildData();
        var card = data.Add(owner.InventoryManager.InventoryData);
        var a = new CharacterInfo { Guid = 1 };
        var b = new CharacterInfo { Guid = 2 };
        owner.CharacterManager.CharacterData.Characters.AddRange([a, b]);
        const string original = """{"EqId":1,"beEqId":100,"EqSlot":1}""";
        const string request = """{"EqId":2,"beEqId":100,"EqSlot":1,"Model":"ON_LOGISCARD_EQUIP","bForce":false,"BEqId":0}""";
        const string confirmed = """{"EqId":2,"beEqId":100,"EqSlot":1,"Model":"ON_LOGISCARD_EQUIP","bForce":true,"BEqId":1}""";
        const string unload = """{"EqId":2,"beEqId":100,"EqSlot":1,"Model":"ON_LOGISCARD_UNLOAD"}""";
        var teams = new RoleCard_SetSupporterTeamIndex();
        await teams.Handle(owner.Connection!, """{"Id":2,"Index":3}""", 0);
        await teams.Handle(owner.Connection!, """{"Id":2,"Index":4}""", 0);
        Assert.Equal(3u, b.SupportTeamIndex);
        Assert.Equal("Logistics_Change", SupporterCard_Equip.Apply(owner, ScriptRequest.Parse(original)).Api);
        Assert.Null(SupporterCard_Equip.Apply(owner, ScriptRequest.Parse(confirmed)).Api);
        Assert.Equal("Logistics_Confirm", SupporterCard_Equip.Apply(owner, ScriptRequest.Parse(request)).Api);
        Assert.Empty(b.SupportSlots);
        Assert.Equal(100u, a.SupportSlots[1]);
        Assert.Null(SupporterCard_Equip.Apply(owner, ScriptRequest.Parse(confirmed.Replace("EqSlot\":1", "EqSlot\":2"))).Api);
        var result = SupporterCard_Equip.Apply(owner, ScriptRequest.Parse(confirmed));
        Assert.Equal("Logistics_Equip", result.Api);
        Assert.Equal(0ul, result.Sync!.Items.Single(i => i.Id == 1).Slots[1]);
        Assert.Equal(100ul, result.Sync.Items.Single(i => i.Id == 2).Slots[11]);
        Assert.Equal(ItemFlagEnum.FLAG_LOCK | ItemFlagEnum.FLAG_USE, card.Flag);
        var loaded = Reload(owner);
        Assert.Equal(3u, loaded.CharacterManager.GetCharacterByGUID(2)!.SupportTeamIndex);
        Assert.Empty(loaded.CharacterManager.GetCharacterByGUID(1)!.SupportSlots);
        Assert.Equal(100u, loaded.CharacterManager.GetCharacterByGUID(2)!.SupportSlots[11]);
        Assert.Equal("Logistics_Equip", SupporterCard_Equip.Apply(loaded, ScriptRequest.Parse(unload)).Api);
        Assert.Null(SupporterCard_Equip.Apply(loaded, ScriptRequest.Parse(unload)).Api);
        loaded = Reload(loaded);
        Assert.Empty(loaded.CharacterManager.GetCharacterByGUID(2)!.SupportSlots);
        Assert.Equal(ItemFlagEnum.FLAG_LOCK, loaded.InventoryManager.InventoryData.SupportCards[100].Flag);
    }

    [Fact]
    public void Support_transfer_rolls_back_character_updates_if_the_inventory_row_is_missing()
    {
        using var data = new RebuildData();
        var card = data.Add(owner.InventoryManager.InventoryData);
        var a = new CharacterInfo { Guid = 1 };
        owner.CharacterManager.CharacterData.Characters.Add(a);
        var equip = ScriptRequest.Parse("""{"EqId":1,"beEqId":100,"EqSlot":1}""");
        Assert.NotNull(SupporterCard_Equip.Apply(owner, equip).Sync);
        db.Deleteable<InventoryData>().Where(row => row.Uid == owner.Uid).ExecuteCommand();
        equip!["Model"] = "ON_LOGISCARD_UNLOAD";
        Assert.Null(SupporterCard_Equip.Apply(owner, equip).Sync);
        Assert.Equal(ItemFlagEnum.FLAG_LOCK | ItemFlagEnum.FLAG_USE, card.Flag);
        Assert.Equal(100u, a.SupportSlots[1]);
        Assert.Equal(100u, Reload(owner).CharacterManager.GetCharacterByGUID(1)!.SupportSlots[1]);
    }

    [Theory]
    [InlineData("Logistics_Evolution")]
    [InlineData("SupportCard_Refine")]
    [InlineData("SupporterCard_Break")]
    [InlineData("SupporterSkill_Evolut")]
    [InlineData("SupporterCard_Upgrade")]
    [InlineData("SupporterCard_Equip")]
    [InlineData("RoleCard_SetSupporterTeamIndex")]
    [InlineData("SupporterCard_ResetInitialAffix")]
    [InlineData("SupporterCard_SelectAffix")]
    public void Support_failure_uses_an_error_branch_that_never_executes_the_success_callback(string api) =>
        Assert.Equal("ItemConsole_Synthesis", CallGSRouter.FailureCallback(api));
}
