using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.GameServer.Server.CallGS.Handlers.Community;

namespace MikuSB.GameServer.Game.Diagnostics;

internal static class LocalFeedback
{
    private const uint LanguageSlot = 404;
    private static readonly string[] VoiceNames = ["Chinese", "Japanese", "English(US)", "Korean"];
    private static readonly string[] TextNames = ["zh_CN", "zh_TW", "ja_JP", "ko_KR", "en_US", "de_DE", "fr_FR", "es_ES", "id_ID", "th_TH"];
    private static readonly ConditionalWeakTable<PlayerInstance, Session> Sessions = new();
    private static long questionReceipts, profileReports, chatReports, voiceChanges, packEvents;
    private static string lastText = "未设置", lastVoice = "未设置";

    private sealed class Session
    {
        internal readonly HashSet<uint> Forms = [];
        internal readonly Dictionary<uint, long> RecentReports = [];
    }

    internal sealed class Preferences
    {
        public string? Text { get; set; }
        public string? Voice { get; set; }
    }

    internal static void Restore(PlayerInstance player)
    {
        // Never display unchecked strings from an old save in the console.
        try
        {
            var state = OfflineState.Read<Preferences>(player, LanguageSlot);
            if (Array.IndexOf(TextNames, state.Text) >= 0) Volatile.Write(ref lastText, state.Text!);
            if (Array.IndexOf(VoiceNames, state.Voice) >= 0) Volatile.Write(ref lastVoice, state.Voice!);
        }
        catch (JsonException) { } // Locale diagnostics must never block login.
    }

    internal static bool ValidCardVoice(uint detail, uint voice)
    {
        if (detail == 0 || voice > VoiceNames.Length) return false;
        var info = LocalTables.Rows("setting/card_switch_voices").FirstOrDefault(row => LocalTables.Value(row, "CardName") == detail);
        return info != null && (voice == 0 || LocalTables.Numbers(info["Domestic"]).Contains(voice) ||
            LocalTables.Numbers(info["Oversea"]).Contains(voice));
    }

    internal static bool ChangeLanguage(PlayerInstance player, JsonObject? request)
    {
        var type = LocalTables.Value(request, "nType");
        var name = ScriptRequest.Text(request?["sLan"]);
        if (name == null) return false;
        var voice = Array.IndexOf(VoiceNames, name) + 1;
        var text = Array.IndexOf(TextNames, name) >= 0;
        switch (type)
        {
            case 1 or 2 when voice != 0 || text:
                Interlocked.Increment(ref packEvents);
                return true;
            case 5 when voice != 0:
                var detail = LocalTables.Value(request, "sEx");
                if (!ValidCardVoice(detail, (uint)voice)) return false;
                // RoleCard:SetCardVoices sends the native attr first and this hint two seconds later.
                // The user may have already switched again, or reset all voices to zero.
                if (player.Data.Attrs.All(a => a.Gid != 136 || a.Sid != detail))
                {
                    RewardGrant.GetOrCreateAttr(player, 136, detail).Val = (uint)voice;
                    MikuSB.Database.DatabaseHelper.MarkDirty(player.Uid);
                }
                Interlocked.Increment(ref voiceChanges);
                return true;
            case 3 when voice != 0:
            case 4 when text:
                Preferences state;
                try { state = OfflineState.Read<Preferences>(player, LanguageSlot); }
                catch (JsonException) { return false; }
                if (type == 3) Volatile.Write(ref lastVoice, name);
                else Volatile.Write(ref lastText, name);
                if ((type == 3 ? state.Voice : state.Text) == name) return true;
                if (type == 3) state.Voice = name;
                else state.Text = name;
                OfflineState.Write(player, LanguageSlot, state);
                return true;
            default:
                return false;
        }
    }

    internal static bool NoticeQuestionnaire(PlayerInstance player, JsonObject? request)
    {
        // No external proof of completion. Acknowledge only a local signal, at most once
        // per mutex in this session. No answer, request secret, GID 57 flag or reward.
        var id = LocalTables.Value(request, "nId");
        if (id == 0 || LocalTables.Value(request, "nTime") == 0) return false;
        var form = LocalTables.Rows("questionnaire/questionnaire").FirstOrDefault(row => LocalTables.Value(row, "QuestID") == id);
        var mutex = LocalTables.Value(form, "MutexID");
        if (mutex is 0 or > 320000) return false;
        var session = Sessions.GetOrCreateValue(player);
        lock (session)
        {
            if (!session.Forms.Add(mutex)) return false;
        }
        Interlocked.Increment(ref questionReceipts);
        return true;
    }

    internal static bool ProfileReport(PlayerInstance player, JsonObject? request, long now)
    {
        var id = LocalTables.Value(request, "nPid");
        var reason = LocalTables.Value(request, "nReason");
        if (player.Connection == null || CommunityLogin.Active(player.Connection) != player ||
            id is 0 or > int.MaxValue || id == player.Uid || reason is < 1 or > 4 ||
            !LocalFriends.ServerContact((int)id) && LocalFriends.Existing((int)id) == null) return false;
        var session = Sessions.GetOrCreateValue(player);
        lock (session)
        {
            // Report.lua uses a 60s cooldown per recipient. IDs live in memory only.
            if (session.RecentReports.TryGetValue(id, out var last) && now - last < 60) return false;
            CommunityActions.LocalCounts counts;
            try { counts = OfflineState.Read<CommunityActions.LocalCounts>(player, CommunityActions.Slot); }
            catch (JsonException) { return false; }
            if (counts.ProfileReasons is not { Length: 4 }) return false;
            if (counts.ProfileReasons[reason - 1] < uint.MaxValue) counts.ProfileReasons[reason - 1]++;
            OfflineState.Write(player, CommunityActions.Slot, counts);
            foreach (var old in session.RecentReports.Where(p => now - p.Value >= 60).Select(p => p.Key).ToArray())
                session.RecentReports.Remove(old);
            session.RecentReports[id] = now;
        }
        Interlocked.Increment(ref profileReports);
        return true;
    }

    internal static void ChatReport() => Interlocked.Increment(ref chatReports);

    internal static string Summary() =>
        $"最近文本 {Volatile.Read(ref lastText)}，语音 {Volatile.Read(ref lastVoice)}，角色语音切换 {Interlocked.Read(ref voiceChanges)}，语音包操作 {Interlocked.Read(ref packEvents)}\n" +
        $"问卷完成通知 {Interlocked.Read(ref questionReceipts)}，资料反馈 {Interlocked.Read(ref profileReports)}，聊天反馈 {Interlocked.Read(ref chatReports)}。均仅在本机处理。";
}
