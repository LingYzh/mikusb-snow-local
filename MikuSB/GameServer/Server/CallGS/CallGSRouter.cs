using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using MikuSB.Util;
using System.Reflection;
using System.Text.Json;

namespace MikuSB.GameServer.Server.CallGS;

public static class CallGSRouter
{
    private static readonly Logger Logger = new("CallGS");
    private static readonly Dictionary<string, ICallGSHandler> Handlers = BuildHandlers();
    private const string UnavailableTipKey = "ui.TxtNotOpen";

    public static void Init() => Logger.Info($"Registered {Handlers.Count} CallGS handlers.");

    private static Dictionary<string, ICallGSHandler> BuildHandlers()
    {
        var handlers = new Dictionary<string, ICallGSHandler>(StringComparer.Ordinal);
        foreach (var type in Assembly.GetExecutingAssembly().GetTypes())
        foreach (var attr in type.GetCustomAttributes<CallGSApiAttribute>())
        {
            var handler = (ICallGSHandler)Activator.CreateInstance(type)!;
            if (handler is OfflineActionHandler action)
            {
                action.Api = attr.Api;
                action.Settlement = attr.Settlement;
            }
            else if (attr.Settlement)
                throw new InvalidOperationException($"Settlement {attr.Api} must implement OfflineActionHandler.");
            handlers.Add(attr.Api, handler);
        }
        return handlers;
    }

    internal static OfflineActionHandler? FindSettlement(string api) =>
        Handlers.GetValueOrDefault(api) is OfflineActionHandler { Settlement: true } action ? action : null;

    // These success callbacks unconditionally play PaySuccess, grant a UI popup or emit ExchangeSuc.
    // IBLogic_ChangeLimit(false) closes the waiting dialog, shows BadParam and leaves limits intact.
    internal static bool ShopRequest(string api) =>
        api is "Item_Exchange" or "Cash_Exchange" or "IBLogic_ShoppingCart" or "IBLogic_BuyGoods" or
            "ShopLogic_BuyGoods" or "ShopLogic_Buy" or "ShopLogic_BuyItem" or "ShopLogic_ExchangeGoods";

    private const string ShopErrorCallback = "IBLogic_ChangeLimit";

    // Both buy callbacks play PaySuccess unconditionally. The limit callback closes the
    // pending dialog and leaves stock unchanged when a response has no nLimit.
    internal static Task RejectShopRequest(Connection connection, NtfSyncPlayer? sync = null, string? error = null) =>
        SendScript(connection, ShopErrorCallback, error == null ? "false" : JsonSerializer.Serialize(new { sErr = error }), sync!);

    // Logistics callbacks apply success unconditionally. ItemConsole.lua returns immediately
    // on sErr after closing the waiting indicator and displaying the localized item error.
    internal const string SupportErrorCallback = "ItemConsole_Synthesis";
    internal static bool SupportRequest(string api) =>
        api is "Item_Recycle" or "Weapon_Replace" or
            "Logistics_Evolution" or "SupportCard_Refine" or "SupporterCard_Break" or "SupporterSkill_Evolut" or
            "RoleCard_SetSupporterTeamIndex" or "SupporterCard_Equip" or "SupporterCard_Upgrade" or
            "SupporterCard_FixedResetInitialAffix" or "SupporterCard_ResetInitialAffix" or "SupporterCard_ResetAffix" or
            "SupporterCard_SelectInitialAffix" or "SupporterCard_SelectAffix" or "SupporterCard_ReceiveFixedItem";

    internal static Task RejectSupportRequest(Connection connection, string error = "error.BadParam") =>
        SendScript(connection, SupportErrorCallback, LocalTables.Error(error).ToJsonString());

    internal static string FailureCallback(string api) => SupportRequest(api) ? SupportErrorCallback :
        ShopRequest(api) ? ShopErrorCallback : Handlers.GetValueOrDefault(api) switch
    {
        OfflineActionHandler action => action.ResponseApi(api),
        null => "",
        // Legacy handlers often send a different script on success, or only an inventory sync.
        _ => api switch
        {
            "Achievement_OnAddSomeOne" or "PSCamera_SetLog" or "Activity_Refresh" => "ActivityQuest_Refresh",
            "Activity_Flag" => "ActivityQuest_Flag",
            "Activity_GetAward" => "ActivityQuest_GetReward",
            "Activity_GetRoleFestivalLevelReward" or "Activity_SetRoleFestivalMessageBeRead" =>
                "SetRoleFestivalMessageFocusClose",
            "ClimbTowerLogic_OneClicReward" => "ClimbTowerLogic_GetReward",
            "Extra_Mission_GetSumAward" or "Extra_Mission_GetTaskAward" or "Extra_Mission_OpenTask" =>
                "Activity_UpdateActiveWidget",
            "Lineup_Update" or "Lineups_Update" => "UpdateLineup",
            "Seven_day_getAchievementAward" => "GetAchievementAwardRsp_SevenDay",
            "Seven_day_getAllRewardCanGet" => "GetAllAwardRsp_SevenDay",
            "Seven_day_getIndexAward" => "GetIndexAwardRsp_SevenDay",
            "ShopLogic_RefreshGoods" or "ShopLogic_UpdateShop" => "ShopLogic_GetGoodsList",
            "Chapter_LevelFail" or "Daily_LevelFail" or "GachaTry_LevelFail" or "Chapter_SyncGuideLevelPassData" or
                "ClimbTowerLogic_RecordChallenged" or "DecryptLogic_CleanSubIDCompleted" or "JigsawPuzzle_EnterLog" or
                "LimitedTime_CheckLimitedItemRecycle" or "RandomShowGirl_SetMainBg" or "SettingChange" or
                "Gacha_GetOpenPool" or "Gacha_GetPool" or "Gacha_GetPoolList" => "",
            _ => api
        }
    };

    public static async Task Route(Connection connection, ReqCallGS req, ushort seqNo)
    {
        if (!Handlers.TryGetValue(req.Api, out var handler))
        {
            // The Lua dispatcher throws on unknown names. Never dispatch an unrecognised request back to it.
            var name = req.Api.Length <= 128 && req.Api.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
                ? req.Api : "<invalid>";
            Logger.Warn($"No handler for CallGS API: {name}");
            return;
        }
        if (connection.Player is not { } player) return;
        try
        {
            if (OfflineActivityState.RefreshSessionDay(player, OfflineActivityState.SignDayNow()) is { } reset)
            {
                DatabaseHelper.SaveDatabaseType(player.Data);
                await connection.SendPacket(CmdIds.NtfSyncAttr, reset);
                if (OfflineFriendVigor.HasLocalFriend(player))
                    await connection.SendPacket(CmdIds.NtfFriendVigor, OfflineFriendVigor.Status(player, player.SessionDay));
            }
            if (player.RefreshVigor())
            {
                var sync = new NtfSyncPlayer();
                player.SyncVigor(sync);
                await connection.SendPacket(CmdIds.NtfSyncAttr, sync);
            }
            await handler.Handle(connection, req.Param, seqNo);
            await player.OnHeartBeat();
        }
        catch (Exception e)
        {
            Logger.Error($"[{req.Api}] {e.GetType().Name}", e);
            var callback = FailureCallback(req.Api);
            if (callback.Length != 0) await SendUnavailableResponse(connection, callback);
        }
    }

    public static async Task SendScript(Connection connection, string api, string arg, NtfSyncPlayer extra = null!)
    {
        var rsp = new NtfCallScript { Api = api, Arg = ClientScriptJson.ForLua(arg), ExtraSync = extra };
        await connection.SendPacket(CmdIds.NtfScript, rsp);
    }

    private static Task SendUnavailableResponse(Connection connection, string api)
    {
        // Shop Lua retries on sErr with no timeout, which freezes the loading spinner.
        // Return an empty success object so the client can exit the wait loop.
        if (api == ShopErrorCallback) return RejectShopRequest(connection);
        if (api is "Weapon_Evolution" or "Weapon_ReplacePart" or "Weapon_ShowDefaultPart")
            return SendScript(connection, api, "\"error.BadParam\"");
        if (api.StartsWith("ShopLogic_", StringComparison.Ordinal))
            return SendScript(connection, api, "{}");

        // Many client Lua handlers treat sErr/sError as a recoverable failure path,
        // which is preferable to leaving the request hanging forever.
        return SendScript(connection, api, $$"""{"sErr":"{{UnavailableTipKey}}","sError":"{{UnavailableTipKey}}"}""");
    }
}
