using System.Net;
using MikuSB.Database;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server;
using MikuSB.Proto;
using MikuSB.TcpSharp;

namespace MikuSB.GameServer.Game.Community;

// A transport failure can detach an already authenticated in-process player once.
// No lookup by provider/token, account fallback, or new session is performed here.
internal static class LocalReconnect
{
    private static readonly SessionRegistry Registry = new();
    internal static void Register(Connection connection) => Registry.Register(connection);
    internal static void Detach(Connection connection, bool revoke) =>
        Registry.Detach(connection, revoke, SaveSnapshot);
    internal static PlayerInstance? Resume(Connection connection, ReqReconnect request) =>
        Registry.Resume(connection, request);

    private static bool SaveSnapshot(PlayerInstance player)
    {
        if (player.InventoryManager == null || player.CharacterManager == null || player.LineupManager == null)
            return false;
        return CommunityStore.Transaction(() =>
            DatabaseHelper.TrySaveDatabaseType(player.Data) &&
            DatabaseHelper.TrySaveDatabaseType(player.InventoryManager.InventoryData) &&
            DatabaseHelper.TrySaveDatabaseType(player.CharacterManager.CharacterData) &&
            DatabaseHelper.TrySaveDatabaseType(player.LineupManager.LineupData));
    }

    internal sealed class SessionRegistry
    {
        internal const long LifetimeMs = 120_000;
        private sealed class Session(Connection origin)
        {
            internal Connection Origin { get; } = origin;
            internal long? Detached { get; set; }
            internal bool Saving { get; set; }
        }

        private readonly Dictionary<int, Session> sessions = [];
        private static bool Local(Connection connection) => IPAddress.IsLoopback(connection.RemoteEndPoint.Address);

        internal void Register(Connection connection)
        {
            if (connection.Player is not { Uid: > 0 } player) return;
            lock (sessions)
            {
                sessions.Remove(player.Uid);
                if (Local(connection) && connection.State == SessionStateEnum.ACTIVE &&
                    connection.IsOnline && player.Uid == player.Data.Uid && ReferenceEquals(player.Connection, connection)
                    && connection.SessionId.Length > 0)
                    sessions[player.Uid] = new Session(connection);
            }
        }

        internal void Detach(Connection connection, bool revoke, Func<PlayerInstance, bool> save, long? now = null)
        {
            if (connection.Player is not { } player) return;
            Session? current;
            lock (sessions)
            {
                if (!sessions.TryGetValue(player.Uid, out current) || !ReferenceEquals(current.Origin, connection)) return;
                if (revoke || connection.State != SessionStateEnum.ACTIVE || !ReferenceEquals(player.Connection, connection))
                {
                    sessions.Remove(player.Uid);
                    return;
                }
                if (current.Detached != null || current.Saving) return;
                current.Saving = true;
            }

            // Do not hold a registry lock while SQLite is writing. A newer login wins.
            var lost = now ?? Environment.TickCount64;
            bool saved;
            try { saved = save(player); }
            catch (Exception) { saved = false; }
            var remaining = LifetimeMs - ((now ?? Environment.TickCount64) - lost);
            lock (sessions)
            {
                if (sessions.GetValueOrDefault(player.Uid) != current) return;
                if (!saved || remaining <= 0)
                {
                    sessions.Remove(player.Uid);
                    return;
                }
                current.Detached = lost;
                _ = Expire(player.Uid, new WeakReference<Session>(current), remaining);
            }
        }

        private async Task Expire(int uid, WeakReference<Session> reference, long remaining)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(remaining));
            lock (sessions)
                if (reference.TryGetTarget(out var entry) && sessions.GetValueOrDefault(uid) == entry)
                    sessions.Remove(uid);
        }

        private static bool AnotherLogin(int uid)
        {
            lock (SocketListener.Connections)
                return SocketListener.Connections.Values.OfType<Connection>()
                    .Any(c => c.IsOnline && c.Player?.Uid == uid);
        }

        internal PlayerInstance? Resume(Connection connection, ReqReconnect request, long? now = null)
        {
            if (!Local(connection) || !connection.IsOnline || connection.Player != null ||
                connection.State != SessionStateEnum.WAITING_FOR_TOKEN || request.Pid is 0 or > int.MaxValue ||
                request.SessionId.Length == 0) return null;

            var uid = (int)request.Pid;
            lock (sessions)
            {
                if (!sessions.TryGetValue(uid, out var session) || session.Detached is not { } lost) return null;
                var elapsed = (now ?? Environment.TickCount64) - lost;
                if (elapsed is < 0 or >= LifetimeMs)
                {
                    sessions.Remove(uid);
                    return null;
                }
                var origin = session.Origin;
                if (origin.IsOnline || !StringComparer.Ordinal.Equals(request.SessionId, origin.SessionId) ||
                    origin.Player is not { } player || player.Uid != uid || player.Data.Uid != uid ||
                    !ReferenceEquals(player.Connection, origin) || AnotherLogin(uid) ||
                    !DatabaseHelper.UidInstanceMap.TryGetValue(uid, out var rows) ||
                    !ReferenceEquals(rows.OfType<PlayerGameData>().FirstOrDefault(), player.Data)) return null;

                sessions.Remove(uid);
                connection.SessionId = origin.SessionId;
                connection.Player = player;
                // Only this already validated reconnect can inherit an in-flight settlement.
                if (origin.LastSettlement is { } receipt && ReferenceEquals(receipt.Owner, player) &&
                    lost - receipt.Started is >= 0 and <= 12000)
                    connection.LastSettlement = receipt with { Started = now ?? Environment.TickCount64 };
                origin.LastSettlement = null;
                player.Connection = connection;
                connection.State = SessionStateEnum.ACTIVE;
                return player;
            }
        }
    }
}
