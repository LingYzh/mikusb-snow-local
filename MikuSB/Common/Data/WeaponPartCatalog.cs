using MikuSB.Data.Excel;
using MikuSB.Enums.Item;

namespace MikuSB.Data;

// Item.LoadAllItems bans both disabled parts and awards of disabled weapons.
// Build once after both resources load, regardless of their load order.
public sealed class WeaponPartCatalog
{
    private readonly HashSet<ulong> available = [];
    private readonly HashSet<ulong> disabled = [];
    private readonly HashSet<uint> disabledAttributes = [];

    public bool CanGrant(ulong template) => available.Contains(template);
    public bool IsDisabled(ulong template) => disabled.Contains(template);
    public bool IsDisabledAttribute(uint sid) => disabledAttributes.Contains(sid);

    // Weapon.GetPartAwardInfo concatenates decimal detail and particular.
    public static bool TryGetAttributeId(ulong template, out uint sid) =>
        uint.TryParse($"{(template >> 16) & 65535}{(template >> 32) & 65535}", out sid);

    public void Rebuild(IEnumerable<WeaponPartsExcel> parts, IEnumerable<WeaponExcel> weapons)
    {
        available.Clear();
        disabled.Clear();
        disabledAttributes.Clear();
        foreach (var part in parts)
        {
            var id = GameResourceTemplateId.FromGdpl(part.Genre, part.Detail, part.Particular, part.Level);
            if (part.Close == 1) disabled.Add(id);
            else available.Add(id);
        }
        foreach (var weapon in weapons)
            if (weapon.IsClosed && weapon.TryGetWeaponPartsAward(out var g, out var d, out var p, out var l) &&
                g == (uint)ItemTypeEnum.TYPE_WEAPON_PART)
                disabled.Add(GameResourceTemplateId.FromGdpl(g, d, p, l));

        available.ExceptWith(disabled);
        foreach (var id in disabled)
            if (TryGetAttributeId(id, out var sid)) disabledAttributes.Add(sid);
        // A second, available level can share the same client attribute.
        foreach (var id in available)
            if (TryGetAttributeId(id, out var sid)) disabledAttributes.Remove(sid);
    }
}
