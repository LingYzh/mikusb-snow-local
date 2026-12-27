using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

[ResourceEntity("shop/goods.json")]
public class ShopGoodsExcel : ExcelResource
{
    [JsonProperty("ShopId")] private JToken? ShopIdRaw { get; set; }
    [JsonProperty("GoodsId")] private JToken? GoodsIdRaw { get; set; }
    [JsonProperty("GDPLN")] private JToken? GdplnRaw { get; set; }
    [JsonProperty("Price1")] private JToken? Price1Raw { get; set; }
    [JsonProperty("Price2")] private JToken? Price2Raw { get; set; }
    [JsonProperty("LimitType")] private JToken? LimitTypeRaw { get; set; }
    [JsonProperty("LimitNum")] private JToken? LimitNumRaw { get; set; }
    [JsonProperty("Weight")] private JToken? WeightRaw { get; set; }

    [JsonIgnore] public uint ShopId => JsonTokenLists.ReadUInt(ShopIdRaw);
    [JsonIgnore] public uint GoodsId => JsonTokenLists.ReadUInt(GoodsIdRaw);
    [JsonIgnore] public List<uint> Gdpln => JsonTokenLists.ReadUIntList(GdplnRaw);
    [JsonIgnore] public List<uint> Price1 => JsonTokenLists.ReadUIntList(Price1Raw);
    [JsonIgnore] public List<uint> Price2 => JsonTokenLists.ReadUIntList(Price2Raw);
    [JsonIgnore] public uint LimitType => JsonTokenLists.ReadUInt(LimitTypeRaw);
    [JsonIgnore] public uint LimitNum => JsonTokenLists.ReadUInt(LimitNumRaw);
    [JsonIgnore] public uint Weight => JsonTokenLists.ReadUInt(WeightRaw);
    [JsonIgnore] public bool Deliverable { get; private set; } = true;

    public override void AfterAllDone()
    {
        var item = Gdpln;
        if (item is not [var genre, var detail, var particular, var level, > 0])
        {
            Deliverable = false;
            return;
        }
        var id = GameResourceTemplateId.FromGdpl(item);
        // Check the catalog once at startup, after every item template has loaded.
        bool Matches(uint g, uint d, uint p, uint l) =>
            genre == g && detail == d && particular == p && level == l;
        Deliverable = genre switch
        {
            1 => GameData.CardData.Values.Any(i => Matches(i.Genre, i.Detail, i.Particular, i.Level)),
            2 => GameData.WeaponData.Values.Any(i => Matches(i.Genre, i.Detail, i.Particular, i.Level) && !i.IsClosed),
            3 => GameData.SupportCardData.Any(i => Matches(i.Genre, i.Detail, i.Particular, i.Level) && !i.IsClosed),
            4 => GameData.OtherItemData.ContainsKey(id),
            5 => GameData.SuppliesData.ContainsKey(id),
            6 => GameData.WeaponParts.CanGrant(id),
            7 => GameData.CardSkinData.Values.Any(i => Matches(i.Genre, i.Detail, i.Particular, i.Level)),
            16 => GameData.ProfileData.Values.Any(i => Matches(i.Genre, i.Detail, i.Particular, i.Level)),
            17 => GameData.WeaponSkinData.Values.Any(i => Matches(i.Genre, i.Detail, i.Particular, i.Level)),
            22 or 23 => GameData.HousePhotoTemplates.Contains(id),
            _ => true
        };
    }

    public override uint GetId() => GoodsId == 0 ? ShopId : GoodsId;

    public override void Loaded()
    {
        if (GoodsId == 0)
            return;

        GameData.ShopGoodsData[GoodsId] = this;
        if (!GameData.ShopGoodsByShop.TryGetValue(ShopId, out var list))
        {
            list = [];
            GameData.ShopGoodsByShop[ShopId] = list;
        }

        list.Add(this);
    }
}
