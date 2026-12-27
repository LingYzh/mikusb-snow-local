using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS;

namespace MikuSB.GameServer.Game.House;

internal sealed partial class OfflineHouse
{
    public bool BuyPuzzleMap()
    {
        if (sync == null) return false;
        var bought = Read(3173);
        var prices = LocalTables.Rows("house/BuyPuzzleRefreshPrice");
        if (bought >= prices.Length || Read(MapsLeft) == uint.MaxValue) return false;
        var price = LocalTables.Value(prices.FirstOrDefault(row =>
            LocalTables.Value(row, "Index") == bought + 1), "Price");
        var map = Read(MapId) == 0 ? NextMap() : Read(MapId);
        if (price == 0 || map == 0 || !RewardGrant.TryConsumeCash(player, sync, Gold, price))
            return false;
        Set(3173, bought + 1);
        if (Read(MapId) == 0)
            StartMap(map);
        else
            Set(MapsLeft, Read(MapsLeft) + 1);
        return true;
    }

    public bool SetBornArea(uint area, uint girls)
    {
        // HouseKeyConfigList uses bits 1–6. The selection screen reads the first resident word.
        if ((area & ~0x7eu) != 0 || (girls & ~0x7ffffffeu) != 0) return false;
        for (uint id = 1; id <= 30; id++)
            if ((girls & (1u << (int)id)) != 0 && !IsResident(id))
                return false;
        Set(3188, area);
        Set(3186, girls);
        return true;
    }

    public bool FoldFurniture(uint area, uint id, bool fold)
    {
        if (area is 0 or > 50 || !GameData.HouseFurniture.TryGetValue(id, out var row) ||
            row.AreaId != area || row.Index > 30 || !HasFurniture(id)) return false;
        var sid = area * 50 + 23;
        var mask = 1u << (int)row.Index;
        Set(sid, fold ? Read(sid) | mask : Read(sid) & ~mask);
        return true;
    }

    private uint[]? OwnedGift(uint furnitureId)
    {
        foreach (var item in GameData.DormGiftData.Values)
        {
            if (GameData.HouseGifts.GetValueOrDefault(item.Param1)?.FurnitureTmpId != furnitureId) continue;
            var template = GameResourceTemplateId.FromGdpl(item.Genre, item.Detail, item.Particular, item.Level);
            if (player.InventoryManager.InventoryData.Items.Values.Any(i => i.TemplateId == template && i.ItemCount != 0))
                return [item.Genre, item.Detail, item.Particular, item.Level, 1];
        }
        return null;
    }

    public bool AddOwnedFurniture(uint area, uint index, uint count)
    {
        // The old storage wrapper sends only the index. Resolve the owned gift and use
        // the regular delivery path, including inventory consumption and favor.
        if (count != 1 || index is 0 or >= 100) return false;
        var furniture = GameData.HouseFurniture.Values.FirstOrDefault(r => r.AreaId == area && r.Index == index);
        return furniture != null && OwnedGift(furniture.FurnitureTmpId) is { } gift && Give(area, [gift]).Count == 1;
    }

    public bool SetDecorAttribute(uint detail, uint attr, long number, bool add)
    {
        // Npc 0 is the analyst. Rooms, favor and reward bits have dedicated server rules.
        if (detail == 0 ? attr != 7 : !GameData.BedroomGirls.Contains(detail)) return false;
        if (attr is not (7 or 8 or >= 23 and <= 29) || number is < int.MinValue or > uint.MaxValue)
            return false;
        var sid = detail * 50 + attr;
        var result = number + (add ? Read(sid) : 0);
        if (result is < 0 or > uint.MaxValue) return false;
        var value = (uint)result;
        switch (attr)
        {
            case 7:
                if (value > 1 && !LocalTables.Rows("house/npc_suit").Any(row =>
                        LocalTables.Value(row, "NpcId") == detail && LocalTables.Value(row, "SuitId") == value &&
                        (LocalTables.Value(row, "AutoGet") == 1 || OwnsOutfit(LocalTables.Numbers(row["NeedItem"])))))
                    return false;
                break;
            case 8:
                if (value > 1 && (value != 80 || !CanSwitchOutfit(detail, 80))) return false;
                break;
            case 23:
                var mask = 0u;
                foreach (var row in GameData.HouseFurniture.Values)
                    if (row.AreaId == detail && row.Index <= 30 && HasFurniture(row.FurnitureTmpId))
                        mask |= 1u << (int)row.Index;
                if ((value & ~mask) != 0) return false;
                break;
            default:
                if (value == 0) break;
                var area = value & 0xffff;
                var suit = value >> 16;
                if (area is 0 or 80 || (suit != 1 && suit != area) || !CanSwitchOutfit(detail, area)) return false;
                for (var i = detail * 50 + 24; i <= detail * 50 + 29; i++)
                    if (i != sid && (Read(i) & 0xffff) == area) return false;
                break;
        }
        Set(sid, value);
        return true;
    }

    private static bool CanSwitchOutfit(uint detail, uint area)
    {
        // HouseTalk uses HasSwimwear for beach 80, HasAreaSuit + an area list elsewhere.
        var options = LocalTables.Rows("house/talk_options")
            .FirstOrDefault(row => LocalTables.Value(row, "NpcId") == detail);
        if (options == null) return false;
        foreach (var (key, condition) in options)
        {
            if (!key.StartsWith("OptionCondition", StringComparison.Ordinal)) continue;
            if (area == 80 && ScriptRequest.Text(condition) == "HasSwimwear") return true;
            if (condition is JsonArray { Count: >= 2 } args && ScriptRequest.Text(args[0]) == "HasAreaSuit" &&
                LocalTables.Numbers(args[1]).Contains(area)) return true;
        }
        return false;
    }

    internal bool SetAreaSuit(uint detail, uint area, uint suit, out uint attr)
    {
        attr = 0;
        if (!GameData.BedroomGirls.Contains(detail) || area is 0 or 80 or > ushort.MaxValue ||
            suit is 0 or > ushort.MaxValue) return false;
        for (uint i = 24; i <= 29; i++)
        {
            var current = Read(detail * 50 + i);
            if ((current & 0xffff) == area)
            {
                attr = i;
                break;
            }
            if (current == 0 && attr == 0) attr = i;
        }
        // Never evict an unrelated area from a full legacy save.
        return attr != 0 && SetDecorAttribute(detail, attr, (suit << 16) | area, false);
    }

    private bool OwnsOutfit(uint[] item)
    {
        if (item.Length != 4) return false;
        var template = GameResourceTemplateId.FromGdpl(item);
        var bag = player.InventoryManager.InventoryData;
        return bag.Skins.Values.Any(i => i.TemplateId == template) ||
               bag.Items.Values.Any(i => i.TemplateId == template && i.ItemCount != 0);
    }

    public bool SaveWall(uint wall, JsonNode? layout, uint? columns = null, uint? rows = null)
    {
        // HouseCustomWall.GetWallLayout starts at 19000 + wall - 1. Only wall 1 exists
        // in customize_item. Adjacent IDs would overlap without a different client stride.
        if (wall != 1) return false;
        if (layout is JsonObject { Count: 0 }) layout = new JsonArray();
        if (layout is not JsonArray { Count: <= 100 } entries) return false;
        var items = LocalTables.Rows("house/customize_item");
        if (!items.Any(row => LocalTables.Value(row, "WallID") == wall)) return false;
        var placed = new SortedDictionary<uint, uint>();
        var footprints = new List<(uint Start, uint Width, uint Height)>(entries.Count);
        foreach (var entry in entries)
        {
            if (entry is not JsonArray { Count: 2 } pair) return false;
            var id = ScriptRequest.UInt(pair[0]);
            var pos = ScriptRequest.UInt(pair[1]);
            var item = items.FirstOrDefault(row => LocalTables.Value(row, "FurnitureTmpId") == id &&
                LocalTables.Value(row, "WallID") == wall);
            if (item == null || id is 0 or > ushort.MaxValue || pos is 0 or > ushort.MaxValue ||
                !placed.TryAdd(id, pos)) return false;
            // Old single-cell tables omitted both dimensions.
            var width = item.ContainsKey("Width") ? LocalTables.Value(item, "Width") : 1u;
            var height = item.ContainsKey("Height") ? LocalTables.Value(item, "Height") : 1u;
            if (width is 0 or > ushort.MaxValue || height is 0 or > ushort.MaxValue) return false;
            footprints.Add((pos - 1, width, height));
            if (!HasFurniture(id) && !LocalTables.Rows("house/gift").Any(row =>
                    LocalTables.Value(row, "FurnitureTmpId") == id && LocalTables.Value(row, "DefaultHad") == 1) &&
                OwnedGift(id) == null) return false;
        }
        if (!FitsWall(wall, footprints, columns, rows)) return false;
        var sid = 19000u;
        foreach (var (id, pos) in placed)
            Set(sid++, id | (pos << 16));
        while (sid < 19100) Set(sid++, 0);
        return true;
    }

    private static bool FitsWall(uint wall, List<(uint Start, uint Width, uint Height)> items,
        uint? liveColumns, uint? liveRows)
    {
        // The local panel supplies the furniture's actual GridSize. Keep the old layout
        // path when neither coordinate is present. A measured table must agree with both.
        if (liveColumns.HasValue != liveRows.HasValue) return false;
        JsonObject? grid;
        try
        {
            grid = LocalTables.Rows("_Mod/Local/house-walls").FirstOrDefault(row => LocalTables.Value(row, "WallID") == wall);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
        var columns = liveColumns ?? LocalTables.Value(grid, "Columns");
        var rows = liveRows ?? LocalTables.Value(grid, "Rows");
        if ((grid != null || liveColumns != null) &&
            (columns == 0 || rows == 0 || (ulong)columns * rows > ushort.MaxValue)) return false;
        if (grid != null && (columns != LocalTables.Value(grid, "Columns") ||
                            rows != LocalTables.Value(grid, "Rows"))) return false;

        items.Sort(static (a, b) => a.Start.CompareTo(b.Start));
        for (var i = 0; i < items.Count; i++)
        {
            var (start, width, height) = items[i];
            // Even without the stride, two intersecting first-row spans must overlap or wrap.
            if (start + (ulong)width * height > ushort.MaxValue ||
                i > 0 && items[i - 1].Start + items[i - 1].Width > start) return false;
            if (columns == 0) continue;
            var x = start % columns;
            var y = start / columns;
            if (x + width > columns || y + height > rows) return false;
            for (var j = 0; j < i; j++)
            {
                var other = items[j];
                var left = other.Start % columns;
                if (y < other.Start / columns + other.Height &&
                    x < left + other.Width && left < x + width) return false;
            }
        }
        return true;
    }
}
