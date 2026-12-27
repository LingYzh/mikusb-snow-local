using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

[ResourceEntity("achievement/quest_s.json")]
public sealed class HousePuzzleQuestExcel : ExcelResource
{
    public uint ID { get; set; }
    public uint StageID { get; set; }
    public uint UniqueID { get; set; }
    public uint CheckValue { get; set; } = 1;
    [JsonProperty] private JToken? PreID { get; set; }
    [JsonProperty] private JToken? Rewards { get; set; }
    public uint[] Prerequisites { get; private set; } = [];
    public uint[][] Awards { get; private set; } = [];

    public override uint GetId() => ID;
    public override void Loaded()
    {
        Prerequisites = [.. JsonTokenLists.ReadUIntList(PreID)];
        Awards = JsonTokenLists.ReadUIntTable(Rewards).Where(row => row.Count >= 4)
            .Select(row => row.ToArray()).ToArray();
        GameData.HousePuzzleQuests[ID] = this;
        if (UniqueID != 0)
            GameData.PuzzleQuestIds[UniqueID] = ID;
    }
}

[ResourceEntity("dlc/starwish/main.json")]
public sealed class StarWishExcel : ExcelResource
{
    public uint ID { get; set; }
    public string StartTime { get; set; } = "";
    public string EndTime { get; set; } = "";
    public uint[] StoryQuest { get; set; } = [];
    public uint[] RepeatQuest { get; set; } = [];
    public uint[][] RepeatQuestAward { get; set; } = [];
    public uint[] DormGift { get; set; } = [];
    public override uint GetId() => ID;
    public override void Loaded() => GameData.StarWishPeriods[ID] = this;
}

[ResourceEntity("dlc/starwish/storyquest.json")]
public sealed class StarWishQuestExcel : ExcelResource
{
    public uint ID { get; set; }
    public uint? Prequest { get; set; }
    public uint? TreeStage { get; set; }
    public uint CheckValue { get; set; } = 1;
    public uint[][] Award { get; set; } = [];
    public override uint GetId() => ID;
    public override void Loaded() => GameData.StarWishQuests[ID] = this;
}

[ResourceEntity("dlc/starwish/storyquest_page.json")]
public sealed class StarWishPageExcel : ExcelResource
{
    public uint ID { get; set; }
    public uint[] Quests { get; set; } = [];
    public uint[][] Award { get; set; } = [];
    public override uint GetId() => ID;
    public override void Loaded() => GameData.StarWishPages[ID] = this;
}

[ResourceEntity("dlc/starwish/jigsaw.json")]
public sealed class StarWishPieceExcel : ExcelResource
{
    public uint ID { get; set; }
    public uint Score { get; set; }
    public override uint GetId() => ID;
    public override void Loaded() => GameData.StarWishPieces[ID] = Score;
}

[ResourceEntity("dlc/starwish/score_award.json")]
public sealed class StarWishScoreExcel : ExcelResource
{
    public uint ID { get; set; }
    public uint Score { get; set; }
    public uint[] Award { get; set; } = [];
    public override uint GetId() => ID;
    public override void Loaded() => GameData.StarWishScores[ID] = this;
}
