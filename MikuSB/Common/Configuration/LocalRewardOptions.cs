namespace MikuSB.Configuration;

/// <summary>Only menu labels and existing resource IDs are shared with the UI.</summary>
public static class LocalRewardOptions
{
    public static IReadOnlyList<(uint Id, string Label)> Meals { get; } =
        [(1, "午餐"), (2, "晚餐")];

    public static IReadOnlyList<(uint Id, string Label)> Areas { get; } =
        [(1, "拼图"), (2, "按摩"), (3, "水枪"), (4, "摄影"), (5, "酒馆"), (6, "投掷")];
}
