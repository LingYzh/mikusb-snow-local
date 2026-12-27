using MikuSB.Data;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using Newtonsoft.Json.Linq;
using System.Text.Json;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Activity;

[CallGSApi("Activity_GetAward")]
public sealed class Activity_GetAward : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        if (!ActivityRequestParser.TryReadActivityId(param, out var id) ||
            !OfflineActivityState.IsPublished(id) ||
            !GameData.ActivityData.TryGetValue(id, out var activity))
        {
            await CallGSRouter.SendScript(connection, "ActivityQuest_GetReward", "{}");
            return;
        }

        if (activity.Class == "free_items" && (activity.CantRecvAward != 1 || id == 283))
        {
            var player = connection.Player!;
            var attr = RewardGrant.GetOrCreateAttr(player, OfflineActivityState.GroupId, id * 10 + 3);
            IReadOnlyList<uint>[] rewards = (activity.CustomData as JArray)?
                .OfType<JArray>()
                .Select(row => (IReadOnlyList<uint>)row.Select(value => value.Value<uint>()).ToArray())
                .Where(row => row.Count >= 4)
                .ToArray() ?? [];
            if (id == 283 && activity.CustomData1 is JArray extras)
            {
                // CustomData1 previews all tree rewards. Include just the first weapon in the invitation.
                var weapon = extras.OfType<JArray>().FirstOrDefault(row =>
                    row.Count >= 4 && row[0].Value<uint>() == (uint)ItemTypeEnum.TYPE_WEAPON);
                if (weapon is not null)
                    rewards = [.. rewards, weapon.Take(4).Select(value => value.Value<uint>()).ToArray()];
            }
            var sync = new NtfSyncPlayer();
            if (attr.Val == 0)
            {
                if (id == 283)
                    rewards = rewards.Where(reward => !HasNitaInvitationItem(player, reward)).ToArray();
                await RewardGrant.GrantManyAsync(player, sync, rewards);
                attr.Val = 1;
                RewardGrant.SyncAttr(player, sync, attr);
                RewardGrant.Save(player);
            }
            else
            {
                rewards = [];
            }
            var payload = JsonSerializer.Serialize(new { nId = id, tbRewards = RewardGrant.ToAwardArray(rewards) });
            await CallGSRouter.SendScript(connection, "Activity_UpdateActiveWidget", payload, sync);
            return;
        }

        if (activity.Class == "diy_ssr")
        {
            using var choiceRequest = JsonDocument.Parse(param);
            var sync = new NtfSyncPlayer();
            var result = await OfflineCharacterChoice.Claim(connection.Player!, sync, activity, choiceRequest.RootElement);
            await CallGSRouter.SendScript(connection, "ActivityQuest_GetReward", result.ToJsonString(), sync);
            return;
        }

        if (activity.Class == "signin_monthly")
        {
            using var request = JsonDocument.Parse(param);
            var rewardType = request.RootElement.TryGetProperty("nType", out _)
                ? ActivityRequestParser.ReadId(request.RootElement, "nType") : 1;
            var isShort = rewardType == 2;
            var player = connection.Player!;
            if (rewardType is not (1 or 2) || !OfflineSignRewards.Activities.TryGetValue(id, out var shortActivity) ||
                shortActivity != isShort)
            {
                await CallGSRouter.SendScript(connection, isShort ? "ShortSign" : "DaySign", $$"""{"nId":{{id}},"tbRewards":[]}""");
                return;
            }
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var today = OfflineActivityState.SignDay(now);
            using var receipt = new ActivityReceipt(player);
            var (tag, status, lastClaim, changed) = OfflineActivityState.RefreshSign(player, id, isShort, today);
            IReadOnlyList<IReadOnlyList<uint>> rewards = OfflineSignRewards.Get(id, tag.Val, isShort);
            var sync = receipt.Sync;
            var previous = lastClaim.Val;
            var receive = status.Val == 1 && previous < today && rewards.Count > 0;
            var capped = false;
            if (receive)
            {
                status.Val = 2;
                lastClaim.Val = today;
                if (id == 1 && !isShort)
                {
                    var combined = rewards.ToList();
                    if (!OfflineMonthCard.AddDaily(player, sync, now, combined))
                    {
                        await CallGSRouter.SendScript(connection, "DaySign", JsonSerializer.Serialize(new { nId = id, sErr = "error.BadParam", tbRewards = Array.Empty<int[]>() }));
                        return;
                    }
                    capped = OfflineSignRewards.FitSupplies(player, combined);
                    rewards = combined;
                }
            }
            else rewards = [];
            RewardGrant.SyncAttr(player, sync, tag);
            RewardGrant.SyncAttr(player, sync, status);
            if (receive || changed)
            {
                var rows = rewards.Where(r => !LocalEventRewards.Owned(player, r)).ToArray();
                if (!await receipt.Commit(id, tag.Val, rows,
                    receive ? () => LocalEventRewards.TrackMissedSigns(player, id, previous, today) : null,
                    LocalEventRewards.Slot))
                {
                    rewards = [];
                    capped = false;
                    sync = new NtfSyncPlayer();
                }
            }
            var payload = JsonSerializer.Serialize(new { nId = id, tbRewards = RewardGrant.ToAwardArray(rewards), bCapped = capped });
            await CallGSRouter.SendScript(connection, isShort ? "ShortSign" : "DaySign", payload, sync);
            return;
        }

        if (activity.Class == "energy_exchange")
        {
            using var request = JsonDocument.Parse(param);
            var nodeId = ActivityRequestParser.ReadId(request.RootElement, "nID");
            var player = connection.Player!;
            var sync = new NtfSyncPlayer();
            var result = await OfflineEnergyExchange.Claim(player, sync, id, nodeId);
            var payload = result.Reward is { } reward
                ? JsonSerializer.Serialize(new { nId = id, tbRewards = RewardGrant.ToAwardArray([reward]) })
                : JsonSerializer.Serialize(new { nId = id, sErr = result.Error });
            await CallGSRouter.SendScript(connection, "ActivityQuest_GetReward", payload, sync);
            return;
        }

        if (id == 51 && activity.Class == "monthcard_reward")
        {
            var (result, sync) = await OfflineMonthCard.ClaimActivity(connection.Player!, activity, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            await CallGSRouter.SendScript(connection, "ActivityQuest_GetReward", result.ToJsonString(), sync);
            return;
        }

        if (activity.Class is "recharge" or "first_recharge" or "monthcard_reward")
        {
            // No verified purchase/order is present in the local activity tables.
            await CallGSRouter.SendScript(connection, "ActivityQuest_GetReward",
                JsonSerializer.Serialize(new { nId = id, sErr = "ui.TxtNotOpen", tbRewards = Array.Empty<int[]>() }));
            return;
        }

        using var questRequest = JsonDocument.Parse(param);
        var questSync = new NtfSyncPlayer();
        var questId = ActivityRequestParser.ReadId(questRequest.RootElement, "nQuestId");
        var taskRewards = questId != 0
            ? await OfflineActivityQuests.ClaimAndSave(connection.Player!, questSync, activity, [questId])
            : [];
        await CallGSRouter.SendScript(connection, "ActivityQuest_GetReward",
            JsonSerializer.Serialize(new { nId = id, tbRewards = RewardGrant.ToAwardArray(taskRewards) }), questSync);
    }

    private static bool HasNitaInvitationItem(Game.Player.PlayerInstance player, IReadOnlyList<uint> reward)
    {
        var template = GameResourceTemplateId.FromGdpl(reward);
        return player.CharacterManager.CharacterData.Characters.Any(item => item.TemplateId == template && item.Expiration == 0)
            || player.InventoryManager.InventoryData.Weapons.Values.Any(item => item.TemplateId == template);
    }
}
