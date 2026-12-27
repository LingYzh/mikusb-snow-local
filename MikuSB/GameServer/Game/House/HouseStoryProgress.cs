using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.House;

// House interactions and direct story requests share one set of progress and claim flags.
internal sealed partial class HouseStoryProgress(PlayerInstance player, NtfSyncPlayer sync, uint group)
{
    internal const uint Puzzle = 156, Wish = 180;
    private readonly Dictionary<uint, PlayerAttr> attrs = player.Data.Attrs
        .Where(a => a.Gid == group).ToDictionary(a => a.Sid);
    private uint Read(uint sid) => attrs.GetValueOrDefault(sid)?.Val ?? 0;

    private void Set(uint sid, uint value)
    {
        if (Read(sid) == value)
            return;
        if (!attrs.TryGetValue(sid, out var attr))
        {
            attrs[sid] = attr = new PlayerAttr { Gid = group, Sid = sid };
            player.Data.Attrs.Add(attr);
        }
        attr.Val = value;
        RewardGrant.SyncAttr(player, sync, attr);
    }

    private uint ProgressSlot(uint id) => 3 * id + (group == Puzzle ? 1u : 100u);

    private bool Complete(uint id) => group == Puzzle
        ? GameData.HousePuzzleQuests.TryGetValue(id, out var puzzle) && Read(ProgressSlot(id)) >= puzzle.CheckValue
        : GameData.StarWishQuests.TryGetValue(id, out var story) && Read(ProgressSlot(id)) >= story.CheckValue;

    private bool Available(uint id)
    {
        if (Complete(id))
            return false;
        if (group == Puzzle)
            return GameData.HousePuzzleQuests.TryGetValue(id, out var puzzle) &&
                   puzzle.Prerequisites.All(Complete) && (puzzle.StageID == 0 ||
                       GameData.HousePuzzleQuests.Values.All(p => p.StageID != puzzle.StageID - 1 || Complete(p.ID)));

        return Period is { } period && period.StoryQuest.Contains(id) &&
               GameData.StarWishQuests.TryGetValue(id, out var story) &&
               (story.Prequest is null or 0 || Complete(story.Prequest.Value));
    }

    // Condition 34 on the partner island refers to a currently playable story quest.
    internal bool CanAdvanceWish(uint id) => group == Wish && Available(id);

    private void FinishWish(uint id)
    {
        var story = GameData.StarWishQuests[id];
        Set(ProgressSlot(id), story.CheckValue);
        if (story.TreeStage is { } stage && stage > Read(3))
            Set(3, stage);
    }

    private void RestoreIslandWish()
    {
        // A previous version could store the island points or finish the firework
        // task without updating the tree. Reuse only work present in the save.
        const uint firework = 703;
        if (CanAdvanceWish(firework) && CaptureTasks.RestoreWish(new Expedition(player, sync), firework))
            FinishWish(firework);
    }

    public bool SetPart(uint id, uint pos, uint value)
    {
        if (pos is < 1 or > 30 || value > 1 || !Available(id) ||
            group == Wish && pos > GameData.StarWishQuests[id].CheckValue)
            return false;
        var slot = ProgressSlot(id) + 2;
        var mask = 1u << (int)pos;
        Set(slot, value == 1 ? Read(slot) | mask : Read(slot) & ~mask);
        return true;
    }

    public bool ClearParts(uint id)
    {
        if (!Available(id))
            return false;
        Set(ProgressSlot(id) + 2, 0);
        return true;
    }

    public async Task<JsonObject?> Advance(uint id, bool showPop)
    {
        if (!Available(id))
            return null;

        var slot = ProgressSlot(id);
        var reply = new JsonObject { ["nID"] = id };
        if (group == Puzzle)
        {
            var task = GameData.HousePuzzleQuests[id];
            var next = Read(slot) + 1;
            if (next == task.CheckValue && task.Awards.Length > 0 && Read(slot + 1) == 0)
            {
                await RewardGrant.GrantManyAsync(player, sync, task.Awards);
                Set(slot + 1, 1);
                reply["tbRewards"] = RewardGrant.ToAwardArray(task.Awards);
            }
            Set(slot, next);
            reply["nAdd"] = 1;
        }
        else
        {
            var story = GameData.StarWishQuests[id];
            // For a multi-object task the client sends one completion after all distinct positions.
            if (story.CheckValue is 0 or > 30)
                return null;
            var required = ((1u << (int)story.CheckValue) - 1) << 1;
            if (story.CheckValue > 1 && (Read(slot + 2) & required) != required)
                return null;
            FinishWish(id);
            if (id == 701) RestoreIslandWish();
            reply["bShowPop"] = showPop;
        }
        return reply;
    }
}
