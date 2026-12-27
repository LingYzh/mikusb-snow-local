using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.Database.Character;
using MikuSB.Database.Inventory;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Player;
using SqlSugar;
using Xunit;

namespace MikuSB.GameServer.Tests.Festival;

// The festival fixture only clones attributes. Give this claim its actual 20207/20211
// inventory templates and independent player/inventory rows for a durable receipt.
internal sealed class BoardClaimFixture : IDisposable
{
    private readonly SqlSugarScope? previous = DatabaseHelper.sqlSugarScope;
    private readonly SqlSugarScope db = new(new ConnectionConfig
    {
        ConnectionString = "Data Source=:memory:;Pooling=False;",
        DbType = DbType.Sqlite, IsAutoCloseConnection = false,
        ConfigureExternalServices = new ConfigureExternalServices { SerializeService = new CustomSerializeService() }
    });
    private readonly ulong supply = GameResourceTemplateId.FromGdpl(5, 29, 5, 2);
    private readonly ProfileExcel portrait = new() { Genre = 9, Detail = 2, Particular = 43, Level = 5,
        I18n = "profile.draw035", LuaType = "profile_face" };
    private readonly bool addedSupply, addedPortrait;
    private readonly int uid;

    internal BoardClaimFixture(PlayerInstance player)
    {
        uid = player.Uid;
        db.CodeFirst.InitTables<PlayerGameData, InventoryData, CharacterData>();
        db.Insertable(player.Data).ExecuteCommand();
        db.Insertable(player.InventoryManager.InventoryData).ExecuteCommand();
        addedSupply = GameData.SuppliesData.TryAdd(supply,
            new SuppliesExcel { Genre = 5, Detail = 29, Particular = 5, Level = 2, GMnumRaw = 999 });
        addedPortrait = GameData.ProfileData.TryAdd(portrait.GetId(), portrait);
        DatabaseHelper.sqlSugarScope = db;
    }

    internal void RejectInventory() => db.Ado.ExecuteCommand(
        "CREATE TRIGGER refuse BEFORE UPDATE ON inventory_data BEGIN SELECT RAISE(IGNORE); END;");
    internal void AllowInventory() => db.Ado.ExecuteCommand("DROP TRIGGER refuse;");

    internal void CheckSaved(bool paid)
    {
        var row = db.Queryable<PlayerGameData>().Single(p => p.Uid == uid);
        foreach (var id in new uint[] { 20207, 20211 })
            Assert.Equal(paid ? 3u : 2u, row.Attrs.Single(a => a.Gid == 14 && a.Sid == id).Val);
        var bag = db.Queryable<InventoryData>().Single(p => p.Uid == uid);
        if (!paid) Assert.Empty(bag.Items);
        else
        {
            Assert.Equal(30u, bag.Items.Values.Single(i => i.TemplateId == supply).ItemCount);
            Assert.Equal(1u, bag.Items.Values.Single(i => i.TemplateId == GameResourceTemplateId.FromGdpl(9, 2, 43, 5)).ItemCount);
        }
    }

    public void Dispose()
    {
        DatabaseHelper.sqlSugarScope = previous;
        if (addedSupply) GameData.SuppliesData.Remove(supply);
        if (addedPortrait) GameData.ProfileData.Remove(portrait.GetId());
        db.Dispose();
    }
}
