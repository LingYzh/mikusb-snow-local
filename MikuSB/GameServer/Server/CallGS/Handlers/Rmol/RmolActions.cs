using System.Collections.Concurrent;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;
using static MikuSB.GameServer.Server.CallGS.ScriptRequest;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Rmol;

[CallGSApi("DLC_RMOL_EnterLevel")]
[CallGSApi("DLC_RMOL_LevelGiveup")]
[CallGSApi("DLC_RMOL_LevelEnd")]
[CallGSApi("DLC_RMOL_Get_Grow_Level_Awards")]
[CallGSApi("DLC_RMOL_Get_Task_Awards")]
[CallGSApi("Online_RMOL_UpdatePlayerInfo")]
internal sealed class RmolActions : OfflineActionHandler
{
    private static readonly ConcurrentDictionary<string,RmolTables> Catalog = new();

    internal override async Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(
        PlayerInstance player, string api, JsonNode? args)
    {
        if (api == "Online_RMOL_UpdatePlayerInfo") return (Refuse("ui.TxtNotOpen"),null);
        if (args is not JsonObject request || Value(request,"Session") != 1) return (Refuse(),null);
        var tables = Catalog.GetOrAdd(OfflineActivityState.ResourceRoot, static _ => new RmolTables());
        if (!tables.Ready) return (Refuse("ui.TxtNotOpen"),null);
        var state = OfflineState.ReadLedger<Run>(player,Slot);
        var game = new RmolActions.Request(player,tables,state);
        return await game.Handle(api,request);
    }

    internal const uint Slot = 966;
    private const uint Progress = 172, Records = 173, Won = 1u << 31;
    private static JsonObject Refuse(string error="error.BadParam") =>
        new() { ["Err"]=error, ["sErr"]=error, ["sError"]=error };

    // Keep one pending run or its last receipt. A lost answer can then be retried
    // safely, even after a reload. No generated outcome is stored on entry.
    internal sealed class Run
    {
        public uint Number { get; set; }
        public uint Level { get; set; }
        public uint Girl { get; set; }
        public uint[] Skills { get; set; } = [];
        public string? Result { get; set; }
        public uint Exp { get; set; }
        public uint Day { get; set; }
        public bool Active => Number != 0 && Result == null;
    }

    private sealed class Request(PlayerInstance player, RmolTables t, Run run)
    {
        private uint Get(uint group,uint id) =>
            player.Data.Attrs.FirstOrDefault(a => a.Gid == group && a.Sid == id)?.Val ?? 0;
        private bool Passed(uint level) => (Get(Records,level) & Won) != 0;
        private uint Stars() => (uint)t.Challenge.Sum(id => BitOperations.PopCount(Get(Records,id) & 14));

        private void Set(ActivityReceipt receipt,uint group,uint id,uint value)
        {
            var attr = RewardGrant.GetOrCreateAttr(player,group,id);
            attr.Val = value;
            RewardGrant.SyncAttr(player,receipt.Sync,attr);
        }

        // Local JSON represents a pair such as {{27,10001}} as {"27":10001}.
        // Multi-condition rows still contain an array of arrays.
        private bool Meets(JsonNode? conditions) => conditions switch
        {
            null => true,
            JsonValue v => Text(v) == "",
            JsonObject obj => obj.All(kv => kv.Key switch
            {
                "1" => UInt(kv.Value) > 0 && player.Data.Level >= UInt(kv.Value),
                "27" => Passed(UInt(kv.Value)),
                _ => false
            }),
            JsonArray a => a.Count == 0 || (a[0] is JsonArray or JsonObject ? a.All(Meets) : Numbers(a) switch
            {
                [1, var value] => value > 0 && player.Data.Level >= value,
                [27, var id] => Passed(id),
                [30, 1, var count] => Stars() >= count,
                _ => false
            }),
            _ => false
        };

        private bool Refresh(ActivityReceipt receipt)
        {
            var day = OfflineActivityState.SignDayNow();
            if (day <= run.Day) return false;
            if (run.Day != 0)
            {
                if (Get(Progress,1) != 0) Set(receipt,Progress,1,0);
                if ((day+3)/7 != (run.Day+3)/7)
                    foreach (var id in t.Weekly)
                        if (Get(7,id) != 0) Set(receipt,7,id,0);
            }
            run.Day = day;
            return true;
        }

        internal async Task<(JsonNode, NtfSyncPlayer?)> Handle(string api,JsonObject p)
        {
            if (!Meets(t.Session!["Condition"])) return (Refuse("ui.TxtNotOpen"),null);
            using var receipt = new ActivityReceipt(player);
            var dirty = Refresh(receipt);
            var rewards = new List<uint[]>();
            var probe = api == "DLC_RMOL_EnterLevel" && p.ContainsKey("Probe");
            JsonObject? result;
            if (probe)
            {
                if (Value(p,"Probe") == 0 || p.ContainsKey("Level")) return (Refuse(),null);
                result = new JsonObject { ["Probe"]=Value(p,"Probe"), ["Offline"]=1, ["Session"]=1,
                    ["Run"]=run.Number, ["Pending"]=run.Active ? run.Level : 0u };
            }
            else
            {
                result = api switch
                {
                    "DLC_RMOL_EnterLevel" => Enter(p),
                    "DLC_RMOL_LevelGiveup" => Finish(receipt,p,true),
                    "DLC_RMOL_LevelEnd" => Finish(receipt,p,false),
                    "DLC_RMOL_Get_Grow_Level_Awards" => ClaimGrowth(receipt,p,rewards),
                    "DLC_RMOL_Get_Task_Awards" => ClaimTasks(receipt,p),
                    _ => null
                };
            }
            if (result == null) return (Refuse(),null);
            if (!dirty && (probe || result.ContainsKey("Replay")))
                return (result,receipt.Sync.Custom.Count == 0 ? null : receipt.Sync);
            if (!await receipt.Commit(172,run.Number,rewards,() => OfflineState.Write(player,Slot,run),Slot))
                return (new JsonObject { ["Err"]="ui.TxtNotOpen", ["Retry"]=true, ["sErr"]="ui.TxtNotOpen" },null);
            return (result,receipt.Sync);
        }

        private bool ReadSkills(JsonNode? node,out uint[] skills)
        {
            skills = new uint[4];
            if (node is JsonArray { Count:<=4 } array)
            {
                for (var i=0;i<array.Count;i++)
                    if (array[i] != null && (skills[i]=UInt(array[i])) == 0) return false;
            }
            else if (node is JsonObject { Count:<=4 } obj)
            {
                foreach (var (slot,value) in obj)
                    if (slot.Length != 1 || slot[0] is < '1' or > '4' ||
                        (skills[slot[0]-'1']=UInt(value)) == 0) return false;
            }
            else return false;
            for (var i=0;i<4;i++)
            {
                var id = skills[i];
                if (id == 0) continue;
                if (id is < 200 or > 299 || Array.IndexOf(skills,id) != i ||
                    !Meets(t.Session![$"SkillSlotCondition{i+1}"]) || !t.Skills.TryGetValue(id,out var row) ||
                    !Meets(row["AvailableCondition"])) return false;
            }
            return true;
        }

        private JsonObject? Enter(JsonObject p)
        {
            var id = Value(p,"Level");
            var girl = Value(p,"Girl");
            var number = Value(p,"Run");
            var challenge = t.Challenge.Contains(id);
            if (number == 0 || (!challenge && !t.Normal.Contains(id)) ||
                !Meets(t.Session![challenge ? "ChallengeCondition" : "NormalCondition"]) ||
                !Meets(t.Levels[id]["Condition"]) || !t.Girls.TryGetValue(girl,out var npc) ||
                !Meets(npc["Condition"]) || !ReadSkills(p["SkillIDList"],out var skills)) return null;
            var payload = new JsonObject { ["Session"]=1, ["Level"]=id, ["Run"]=number };
            if (run.Active)
            {
                if (number != run.Number || run.Level != id || run.Girl != girl || !skills.SequenceEqual(run.Skills)) return null;
                payload["Replay"]=true;
                return payload;
            }
            if (number != run.Number + 1) return null;
            run.Level = id;
            run.Girl = girl;
            run.Skills = skills;
            run.Number = number;
            run.Result = null;
            run.Exp = 0;
            return payload;
        }

        private static bool Flag(JsonNode? node,out bool flag)
        {
            flag = false;
            return node is JsonValue v && v.TryGetValue(out flag);
        }

        private JsonObject? Finish(ActivityReceipt receipt,JsonObject p,bool giveup)
        {
            var level = Value(p,"Level");
            if (run.Number == 0 || run.Number != Value(p,"Run") || level != run.Level ||
                (!t.Normal.Contains(level) && !t.Challenge.Contains(level))) return null;
            var response = new JsonObject { ["Level"]=level, ["Run"]=run.Number };
            var row = t.Levels[level];
            var flags = Get(Records,level);
            var win = false;
            var challenge = t.Challenge.Contains(level);
            uint stars=0, way=0;
            var counts = new uint[4];
            if (!giveup)
            {
                if (!Flag(p["IsVictory"],out win) || p["tbInternalInfo"] is not JsonObject log) return null;
                way = Value(log,"EndReason");
                if (way is < 1 or > 5 || (way <= 4 && Numbers(row["VictoryCondition"]).ElementAtOrDefault((int)way-1) != 1))
                    return null;
                if (challenge)
                {
                    if (p["Stars"] is not JsonArray { Count:3 } current ||
                        row["StarCondition"] is not JsonArray { Count:3 } goals) return null;
                    for (var i=0;i<3;++i)
                    {
                        if (!Flag(current[i],out var reached)) return null;
                        var bit = 2u << i;
                        if (!reached) continue;
                        // GetStarInfo includes previously collected stars even on a defeat.
                        var condition = Numbers(goals[i]).FirstOrDefault();
                        if ((flags & bit) == 0 && condition is >= 1 and <= 7 &&
                            (!win || (condition is >= 2 and <= 5 && way != condition switch
                                { 2 => 1u, 3 => 2u, 4 => 4u, _ => 3u }))) return null;
                        stars |= bit;
                    }
                    if (win && (stars & 2) == 0) return null;
                }
                else if (p["Stars"] is not (JsonArray { Count:0 } or JsonObject { Count:0 })) return null;
                string[] fields = ["DoBuildSum","TravelCount","EscapeFromIslandCount","BuyCardCount"];
                for (var i=0;i<fields.Length;++i)
                {
                    if (log[fields[i]] == null) continue;
                    if (log[fields[i]] is not JsonValue value || !value.TryGetValue(out counts[i])) return null;
                }
            }
            var key = giveup ? "giveup" : $"{win}/{way}/{stars}/{string.Join(',',counts)}";
            if (run.Active)
            {
                run.Result = key;
                if (!giveup)
                {
                    if (win && (challenge || (flags & Won) == 0))
                    {
                        if (row["Rewards_Win"] is not JsonArray {Count:1} awards) return null;
                        var exp = RmolTables.Exp(Numbers(awards[0]));
                        if (exp == 0) return null;
                        var cap = Value(t.Session,"ExpLimit");
                        var today = Get(Progress,1);
                        if (cap > 0) exp = Math.Min(exp,cap - Math.Min(cap,today));
                        run.Exp = CreditExp(receipt,exp);
                        if (run.Exp > uint.MaxValue-today) return null;
                        if (run.Exp > 0) Set(receipt,Progress,1,today+run.Exp);
                    }
                    var updated = flags | (win ? Won : 0) | stars;
                    if (updated != flags) Set(receipt,Records,level,updated);
                    Record(receipt,win,way,counts);
                }
            }
            else
            {
                if (run.Result != key) return null;
                response["Replay"]=true;
                // The previous acknowledgement may have been lost before ExtraSync
                // reached Lua. Re-send current values, without granting anything again.
                if (!giveup)
                    foreach (var attr in player.Data.Attrs)
                        if ((attr.Gid == Progress && attr.Sid is 1 or 100) ||
                            (attr.Gid == Records && attr.Sid == level) ||
                            (attr.Gid == 7 && t.Tasks.Contains(attr.Sid)) ||
                            (attr.Gid == 14 && t.Missions.Any(row => Value(row,"MissionID") == attr.Sid)))
                            RewardGrant.SyncAttr(player,receipt.Sync,attr);
            }
            if (!giveup)
            {
                response["ExpGain"]=run.Exp;
                response["Awards"]=run.Exp > 0 ? new JsonArray(RmolTables.Reward(run.Exp)) : new JsonArray();
            }
            return response;
        }

        private uint CreditExp(ActivityReceipt receipt,uint exp)
        {
            var old = Get(Progress,100);
            exp = Math.Min(exp,t.MaxExp-Math.Min(t.MaxExp,old));
            if (exp > 0) Set(receipt,Progress,100,old+exp);
            return exp;
        }

        private void Record(ActivityReceipt receipt,bool win,uint way,uint[] counts)
        {
            var stars = Stars();
            uint Change(uint type,uint level) => type switch
            {
                358 => Passed(level) ? 1u : 0u,
                359 => stars,
                >=360 and <=363 when win && way == type-359 => 1u,
                364 when win => 1u,
                >=365 and <=368 => counts[type-365],
                _ => 0u
            };
            foreach (var id in t.Tasks)
            {
                var type = OfflineActivityQuests.QuestType(id);
                var value = Change(type,OfflineActivityQuests.Parameters(id).FirstOrDefault());
                if (value != 0) OfflineActivityQuests.RecordGameResult(player,receipt.Sync,id,value,type >= 360);
            }
            foreach (var row in t.Missions)
            {
                var id = Value(row,"MissionID");
                var type = Value(row,"Type");
                var old = Get(14,id);
                if ((old & 1) != 0) continue;
                var value = Change(type,Numbers(row["Param"]).FirstOrDefault());
                var next = Math.Min(Value(row,"CheckValue"), type >= 360 ? (ulong)(old >> 1) + value : value);
                if (next > (old >> 1)) Set(receipt,14,id,(uint)next << 1);
            }
        }

        private JsonObject? ClaimGrowth(ActivityReceipt receipt,JsonObject p,List<uint[]> rewards)
        {
            if (p["Levels"] is not JsonArray { Count:>0 and <=30 } levels) return null;
            var max = t.GrowLevel(Get(Progress,100));
            var awards = new JsonArray();
            var owned = new JsonArray();
            foreach (var id in Numbers(levels))
            {
                if (id < 2 || id > max || Get(Progress,100+id) != 0) return null;
                if (Numbers(t.Growth[id-1]["Award"]) is not [_,_,_,_,>0] reward) return null;
                Set(receipt,Progress,100+id,1);
                // Default offline profiles already own the unique level-20 badge.
                // Report it separately and keep the rest of a quick claim deliverable.
                if (reward is [11, var detail, var part, var rank, 1])
                {
                    var template = GameResourceTemplateId.FromGdpl(11,detail,part,rank);
                    if (player.InventoryManager.InventoryData.Items.Values.Any(x =>
                        x.TemplateId == template && x.ItemCount > 0 && x.Expiration == 0))
                    {
                        owned.Add(id);
                        continue;
                    }
                }
                rewards.Add(reward);
                awards.Add(JsonSerializer.SerializeToNode(reward));
            }
            return new JsonObject { ["Levels"]=levels.DeepClone(), ["Awards"]=awards, ["Owned"]=owned };
        }

        private JsonObject? ClaimTasks(ActivityReceipt receipt,JsonObject p)
        {
            if (p["Tasks"] is not JsonArray { Count:>0 and <=23 } tasks) return null;
            var awards = new JsonArray();
            foreach (var id in Numbers(tasks))
            {
                if (!t.Tasks.Contains(id) || OfflineActivityQuests.Claimable(player,id) is not {Count:1} rewards) return null;
                var exp = RmolTables.Exp(rewards[0]);
                if (exp == 0) return null;
                var accepted = CreditExp(receipt,exp);
                if (accepted > 0) awards.Add(RmolTables.Reward(accepted));
                OfflineActivityQuests.MarkClaimed(player,receipt.Sync,id);
            }
            return new JsonObject { ["Tasks"]=tasks.DeepClone(), ["Awards"]=awards };
        }
    }
}
