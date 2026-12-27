using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

[ResourceEntity("house/gift_exchange.json")]
public class GiftExchangeExcel : ExcelResource
{
    public uint Index { get; set; }
    public uint? NeedGold { get; set; }
    public uint? LimitId { get; set; }
    public uint? LimitCount { get; set; }
    public uint? SaleOffScale { get; set; }
    public string? SaleOffBeginTime { get; set; }
    public string? SaleOffEndTime { get; set; }
    [JsonProperty("ShopType")] private JToken? ShopTypeRaw { get; set; }
    [JsonProperty("GiftId")] private JToken? GiftIdRaw { get; set; }
    [JsonProperty("Gift")] private JToken? GiftRaw { get; set; }
    [JsonProperty("NeedItems")] private JToken? NeedItemsRaw { get; set; }
    [JsonProperty("NeedMoney")] private JToken? NeedMoneyRaw { get; set; }
    [JsonProperty("ShopBan")] private JToken? ShopBanRaw { get; set; }

    [JsonIgnore] public uint ShopType => JsonTokenLists.ReadUInt(ShopTypeRaw);
    [JsonIgnore] public uint GiftId => resolvedGiftId ?? JsonTokenLists.ReadUInt(GiftIdRaw);
    private uint? resolvedGiftId;
    [JsonIgnore] public List<uint> Gift => JsonTokenLists.ReadUIntList(GiftRaw);
    [JsonIgnore] public List<List<uint>> NeedItems => JsonTokenLists.ReadUIntTable(NeedItemsRaw);
    [JsonIgnore] public uint NeedMoney => JsonTokenLists.ReadUInt(NeedMoneyRaw);
    [JsonIgnore] public uint ShopBan => JsonTokenLists.ReadUInt(ShopBanRaw);

    public override uint GetId() => GiftId;

    public override void Loaded()
    {
        if (GiftId == 0)
            return;
        if (Index != 0)
            GameData.GiftExchangeByIndex[Index] = this;
    }

    public override void AfterAllDone()
    {
        // The shop displays Gift's item template. Some older rows have a stale GiftId.
        if (Gift is [8, var detail, var particular, var level] &&
            GameData.DormGiftData.TryGetValue(DormGiftExcel.Key(8, detail, particular, level), out var item))
            resolvedGiftId = item.Param1;
        if (GiftId != 0)
            GameData.GiftExchangeData[GiftId] = this;
    }
}
