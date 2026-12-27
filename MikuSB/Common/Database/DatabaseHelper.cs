using MikuSB.Database.Account;
using MikuSB.Internationalization;
using MikuSB.Util;
using SqlSugar;
using System.Collections.Concurrent;
using System.Globalization;

namespace MikuSB.Database;

public class DatabaseHelper
{
    public static Logger logger = new("Database");
    public static SqlSugarScope? sqlSugarScope;
    public static readonly ConcurrentDictionary<int, List<BaseDatabaseDataHelper>> UidInstanceMap = [];
    private static readonly HashSet<int> PendingSaves = [];
    private const long SaveInterval = TimeSpan.TicksPerMinute * 5;
    // The game server supplies the same gate used for packets and launcher actions.
    public static Func<int, SemaphoreSlim?>? ActivePlayerActions { private get; set; }

    public static void MarkDirty(int uid)
    {
        lock (PendingSaves) PendingSaves.Add(uid);
    }

    public static long LastSaveTick = DateTime.UtcNow.Ticks;

    private static int _saving = 0;
    private static Task? _saveTask;
    private static CancellationTokenSource? _cts;
    public static bool LoadAccount;
    public static bool LoadAllData;

    public void Initialize()
    {
        logger.Info(I18NManager.Translate("Server.ServerInfo.LoadingItem", I18NManager.Translate("Word.Database")));
        var f = new FileInfo(ConfigManager.Config.Path.DatabasePath + "/" + ConfigManager.Config.GameServer.DatabaseName);
        if (!f.Exists && f.Directory != null) f.Directory.Create();

        sqlSugarScope = new SqlSugarScope(new ConnectionConfig
        {
            ConnectionString = $"Data Source={f.FullName};",
            DbType = DbType.Sqlite,
            IsAutoCloseConnection = true,
            ConfigureExternalServices = new ConfigureExternalServices
            {
                SerializeService = new CustomSerializeService()
            }
        });

        InitializeSqlite();

        var baseType = typeof(BaseDatabaseDataHelper);
        var assembly = typeof(BaseDatabaseDataHelper).Assembly;
        var types = assembly.GetTypes().Where(t => t.IsSubclassOf(baseType));

        var list = sqlSugarScope.Queryable<AccountData>().ToList();
        foreach (var inst in list)
        {
            if (!UidInstanceMap.TryGetValue(inst.Uid, out var value))
            {
                value = [];
                UidInstanceMap[inst.Uid] = value;
            }

            value.Add(inst); // add to the map
        }

        // start dispatch server
        LoadAccount = true;

        var res = Parallel.ForEach(list, account =>
        {
            Parallel.ForEach(types, t =>
            {
                if (t == typeof(AccountData)) return; // skip the account data

                try
                {
                    typeof(DatabaseHelper).GetMethod(nameof(InitializeTable))?.MakeGenericMethod(t)
                        .Invoke(null, [account.Uid]);
                }
                catch (Exception e)
                {
                    logger.Error("Database initialization error: ", e);
                }
                
            }); // cache the data
        });

        while (!res.IsCompleted)
        {
            Thread.Sleep(100);
        }

        _cts = new CancellationTokenSource();
        _saveTask = RunAutoSave(_cts.Token);

        LoadAllData = true;
    }

    public static void InitializeTable<T>(int uid) where T : BaseDatabaseDataHelper, new()
    {
        var list = sqlSugarScope?.Queryable<T>()
            .Select(x => x)
            .Select<T>()
            .Where(x => x.Uid == uid)
            .ToList();

        foreach (var inst in list!.Select(instance => (instance as BaseDatabaseDataHelper)!))
        {
            if (!UidInstanceMap.TryGetValue(inst.Uid, out var value))
            {
                value = [];
                UidInstanceMap[inst.Uid] = value;
            }

            value.Add(inst); // add to the map
        }
    }

    public static void InitializeSqlite()
    {
        var baseType = typeof(BaseDatabaseDataHelper);
        var assembly = typeof(BaseDatabaseDataHelper).Assembly;
        var types = assembly.GetTypes().Where(t => t.IsSubclassOf(baseType));
        foreach (var type in types)
            typeof(DatabaseHelper).GetMethod("InitializeSqliteTable")?.MakeGenericMethod(type).Invoke(null, null);
    }

    // DO NOT DEL ReSharper disable once UnusedMember.Global
    public static void InitializeSqliteTable<T>() where T : BaseDatabaseDataHelper, new()
    {
        try
        {
            sqlSugarScope?.CodeFirst.InitTables<T>();
        }
        catch
        {
            // ignored
        }
    }

    public static T? GetInstance<T>(int uid, bool forceReload = false) where T : BaseDatabaseDataHelper, new()
    {
        try
        {
            if (!forceReload && UidInstanceMap.TryGetValue(uid, out var value))
            {
                var instance = value.OfType<T>().FirstOrDefault();
                if (instance != null) return instance;
            }
            var t = sqlSugarScope?.Queryable<T>()
                .Where(x => x.Uid == uid)
                .ToList();

            if (t is { Count: > 0 })
            {
                var instance = t[0];

                if (!UidInstanceMap.TryGetValue(uid, out var list))
                {
                    list = new List<BaseDatabaseDataHelper>();
                    UidInstanceMap[uid] = list;
                }
                else
                {
                    list.RemoveAll(i => i is T);
                }

                list.Add(instance);
                return instance;
            }

            return null;
        }
        catch (Exception e)
        {
            logger.Error("Unsupported type", e);
            return null;
        }
    }

    public static T GetInstanceOrCreateNew<T>(int uid) where T : BaseDatabaseDataHelper, new()
    {
        var instance = GetInstance<T>(uid);
        if (instance != null) return instance;

        instance = new T
        {
            Uid = uid
        };
        CreateInstance(instance);

        return instance;
    }

    public static List<T>? GetAllInstance<T>() where T : BaseDatabaseDataHelper, new()
    {
        try
        {
            return sqlSugarScope?.Queryable<T>()
                .Select(x => x)
                .ToList();
        }
        catch (Exception e)
        {
            logger.Error("Unsupported type", e);
            return null;
        }
    }

    public static void UpdateInstance<T>(T instance) where T : BaseDatabaseDataHelper, new()
    {
        sqlSugarScope?.Updateable(instance).ExecuteCommand();
    }

    public static void CreateInstance<T>(T instance) where T : BaseDatabaseDataHelper, new()
    {
        sqlSugarScope?.Insertable(instance).ExecuteCommand();
        if (!UidInstanceMap.TryGetValue(instance.Uid, out var value))
        {
            value = [];
            UidInstanceMap[instance.Uid] = value;
        }
        value.Add(instance);
    }

    public static void DeleteInstance<T>(int key) where T : BaseDatabaseDataHelper, new()
    {
        try
        {
            sqlSugarScope?.Deleteable<T>().Where(x => x.Uid == key).ExecuteCommand();
        }
        catch (Exception e)
        {
            logger.Error("An error occurred while delete the database", e);
        }
    }

    public static void DeleteAllInstance(int key)
    {

        var value = UidInstanceMap[key];
        var baseType = typeof(BaseDatabaseDataHelper);
        var assembly = typeof(BaseDatabaseDataHelper).Assembly;
        var types = assembly.GetTypes().Where(t => t.IsSubclassOf(baseType));
        foreach (var type in types)
        {
            var instance = value.Find(x => x.GetType() == type);
            if (instance != null)
                typeof(DatabaseHelper).GetMethod("DeleteInstance")?.MakeGenericMethod(type)
                    .Invoke(null, [key]);
        }

        if (UidInstanceMap.TryRemove(key, out _))
            lock (PendingSaves) PendingSaves.Remove(key);
    }

    public static void Stop()
    {
        _cts?.Cancel();
    }

    public static async Task WaitAsync()
    {
        if (_saveTask != null)
            await _saveTask;
    }

    private static async Task RunAutoSave(CancellationToken token)
    {
        LastSaveTick = DateTime.UtcNow.Ticks;
        try
        {
            while (!token.IsCancellationRequested)
            {
                CalcSaveDatabase();
                await Task.Delay(100, token);
            }
        }
        catch (OperationCanceledException)
        {
            // exit normally
            // Console.WriteLine($"RunAutoSave exit! - OperationCanceledException");
        }
    }

    // Auto save per 5 min
    public static void CalcSaveDatabase()
    {
        if (LastSaveTick + SaveInterval > DateTime.UtcNow.Ticks) return;
        SaveDatabase();
    }

    public static void SaveDatabase() => TrySaveDatabase();

    public static bool TrySaveDatabase()
    {
        if (Interlocked.Exchange(ref _saving, 1) == 1) return false;
        int[] batch;
        lock (PendingSaves)
        {
            batch = [.. PendingSaves];
            PendingSaves.Clear();
        }
        var completed = false;
        var deferred = false;
        try
        {
            var prev = DateTime.Now;
            var saved = true;
            var save = typeof(DatabaseHelper).GetMethod(nameof(TrySaveDatabaseType))!;
            foreach (var uid in batch)
            {
                if (!UidInstanceMap.TryGetValue(uid, out var value)) continue;
                // Never let the timer persist a half-applied receipt, or wait for a
                // busy session while other players are ready to save.
                var gate = ActivePlayerActions?.Invoke(uid);
                if (gate != null && !gate.Wait(0))
                {
                    MarkDirty(uid);
                    deferred = true;
                    continue;
                }
                try
                {
                    foreach (var instance in value.ToArray())
                        saved &= save.MakeGenericMethod(instance.GetType()).Invoke(null, [instance]) is true;
                }
                finally { gate?.Release(); }
            }
            if (!saved) return false;
            completed = true;
            if (deferred) return false;
            var t = (DateTime.Now - prev).TotalSeconds;
            logger.Info(I18NManager.Translate("Server.ServerInfo.SaveDatabase",
                Math.Round(t, 2).ToString(CultureInfo.InvariantCulture)));

            return true;
        }
        catch (Exception e)
        {
            logger.Error("An error occurred while saving the database", e);
            return false;
        }
        finally
        {
            // Preserve updates queued during I/O. A failed batch remains eligible for a retry.
            if (!completed)
                lock (PendingSaves) PendingSaves.UnionWith(batch);
            // A skipped player normally finishes in milliseconds. Retry soon,
            // retaining the normal interval for a genuine database failure.
            LastSaveTick = DateTime.UtcNow.Ticks - (completed && deferred ? SaveInterval - 5 * TimeSpan.TicksPerSecond : 0);
            Volatile.Write(ref _saving, 0);
        }
    }

    // DO NOT DEL ReSharper save database from cache
    public static void SaveDatabaseType<T>(T instance) where T : BaseDatabaseDataHelper, new() =>
        TrySaveDatabaseType(instance);

    public static bool TrySaveDatabaseType<T>(T instance) where T : BaseDatabaseDataHelper, new()
    {
        try
        {
            if (sqlSugarScope == null) return false;
            return sqlSugarScope.Updateable(instance).ExecuteCommand() > 0;
        }
        catch (Exception e)
        {
            logger.Error("An error occurred while saving the database", e);
            return false;
        }
    }
}
