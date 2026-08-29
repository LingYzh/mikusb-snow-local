# Offline Activity Catalog and Profile Customization Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Expose a stable offline activity catalog with all character trials, persist trial rewards, and unlock/configure all profile avatars, frames, and lobby characters.

**Architecture:** Activity resource rows are loaded into `GameData` and reduced by a pure catalog selector: every `gacha_try` row remains available while non-trial rows are deduplicated by supported class. Focused CallGS handlers log and answer activity requests without retry loops. A profile bootstrap grants every loaded profile row idempotently and a pure presentation policy selects valid default slots; existing setters validate item categories before saving.

**Tech Stack:** C# / .NET 10, Newtonsoft.Json resource loading, SqlSugar persistence, xUnit test project, existing CallGS protocol layer.

**Spec:** `docs/superpowers/specs/2026-08-29-offline-activity-profile-design.md`

## Global Constraints

- Keep source, batch, and PowerShell filenames ASCII where Windows PowerShell 5.1 could read them.
- Do not modify or deploy plaintext overrides for encrypted client PAK/table resources.
- Derive the activity catalog from runtime resources; do not add account database schema.
- Reuse `RewardGrant`/`StageSettlement` for reward persistence and never grant UI metadata as an invented reward.
- Preserve unrelated worktree changes and never use PID/process based server shutdown.

---

### Task 1: Add test infrastructure and pure activity-resource catalog

**Files:**
- Create: `MikuSB/GameServer.Tests/GameServer.Tests.csproj`
- Create: `MikuSB/GameServer.Tests/Activity/OfflineActivityCatalogTests.cs`
- Create: `MikuSB/Common/Data/Excel/ActivityExcel.cs`
- Create: `MikuSB/Common/Data/Excel/GachaTryExcel.cs`
- Create: `MikuSB/Common/Data/Excel/GachaTryGirlExcel.cs`
- Create: `MikuSB/GameServer/Game/Activity/OfflineActivityCatalog.cs`
- Modify: `MikuSB/Common/Data/GameData.cs`
- Modify: `MikuSB/MikuSB.sln`

**Interfaces:**
- Consumes: `ExcelResource`, `ResourceEntity`, the resource loader’s `Loaded()` lifecycle.
- Produces: `GameData.ActivityData`, `GameData.GachaTryData`, `GameData.GachaTryGirlData`; `OfflineActivityCatalog.Build(IEnumerable<ActivityExcel>, ISet<string>) : IReadOnlyList<ActivityExcel>`; `OfflineActivityCatalog.IsKnownTrial(uint activityId, uint trialId) : bool`.

- [ ] **Step 1: Write the failing catalog tests**

```csharp
[Fact]
public void Build_keeps_every_gacha_try_row_and_latest_supported_non_trial_per_group()
{
    var rows = new[]
    {
        Row(1, "gacha_try", 10, 20240101),
        Row(2, "gacha_try", 10, 20250101),
        Row(3, "signin_monthly", 20, 20240101),
        Row(4, "signin_monthly", 20, 20250101),
        Row(5, "unknown", 30, 20260101),
    };

    var result = OfflineActivityCatalog.Build(rows, new HashSet<string> { "signin_monthly" });

    Assert.Equal(new uint[] { 1, 2, 4 }, result.Select(x => x.Id));
}

[Fact]
public void IsKnownTrial_requires_matching_activity_and_trial_id()
{
    OfflineActivityCatalog.SetTrialsForTesting(new[] { new GachaTryExcel { ActId = 12, TryGirl = [5] } });

    Assert.True(OfflineActivityCatalog.IsKnownTrial(12, 5));
    Assert.False(OfflineActivityCatalog.IsKnownTrial(12, 6));
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test MikuSB/GameServer.Tests/GameServer.Tests.csproj --no-restore`

Expected: FAIL because the test project and `OfflineActivityCatalog` do not exist.

- [ ] **Step 3: Create resource models and the smallest catalog implementation**

```csharp
[ResourceEntity("activity/activities.json")]
public sealed class ActivityExcel : ExcelResource
{
    [JsonProperty("Id")] public uint Id { get; set; }
    [JsonProperty("GroupId")] public uint GroupId { get; set; }
    [JsonProperty("Class")] public string Class { get; set; } = string.Empty;
    [JsonProperty("StartTime")] public List<long> StartTime { get; set; } = [];
    public override uint GetId() => Id;
    public override void Loaded() => GameData.ActivityData[Id] = this;
}

public static IReadOnlyList<ActivityExcel> Build(
    IEnumerable<ActivityExcel> source, ISet<string> supportedClasses) =>
    source.Where(x => x.Class == "gacha_try")
        .Concat(source.Where(x => x.Class != "gacha_try" && supportedClasses.Contains(x.Class))
            .GroupBy(x => (x.Class, x.GroupId))
            .Select(x => x.OrderByDescending(FirstStart).ThenByDescending(x => x.Id).First()))
        .OrderBy(x => x.Id)
        .ToList();
```

Implement `GachaTryExcel` with `ActId` and `TryGirl`, implement `GachaTryGirlExcel` with `ID`, `TrialId`, and `LevelId`, then register each row in its corresponding `GameData` collection. Add `Microsoft.NET.Test.Sdk`, `xunit`, `xunit.runner.visualstudio`, and project references to Common/GameServer in `GameServer.Tests.csproj`, then add it to the solution.

- [ ] **Step 4: Run catalog tests and the solution build**

Run: `dotnet test MikuSB/GameServer.Tests/GameServer.Tests.csproj`

Expected: PASS.

Run: `dotnet build MikuSB/MikuSB.sln --no-restore`

Expected: `Build succeeded`.

- [ ] **Step 5: Commit the resource catalog task**

```powershell
git add MikuSB/Common/Data/GameData.cs MikuSB/Common/Data/Excel/ActivityExcel.cs MikuSB/Common/Data/Excel/GachaTryExcel.cs MikuSB/Common/Data/Excel/GachaTryGirlExcel.cs MikuSB/GameServer/Game/Activity/OfflineActivityCatalog.cs MikuSB/GameServer.Tests MikuSB/MikuSB.sln
git commit -m "feat: load offline activity and trial catalog"
```

### Task 2: Implement safe activity CallGS responses and trace protocol gaps

**Files:**
- Create: `MikuSB/GameServer/Server/CallGS/Handlers/Activity/Activity_Flag.cs`
- Create: `MikuSB/GameServer/Server/CallGS/Handlers/Activity/OnlineActivity_Request.cs`
- Modify: `MikuSB/GameServer/Server/CallGS/Handlers/Activity/Activity_Refresh.cs`
- Modify: `MikuSB/GameServer/Server/CallGS/CallGSRouter.cs`
- Modify: `MikuSB/GameServer.Tests/Activity/OfflineActivityCatalogTests.cs`

**Interfaces:**
- Consumes: `OfflineActivityCatalog.Build`, `CallGSRouter.SendScript`, and client `Activity_Flag`, `OnlineActivity_Request`, `Activity_Refresh` requests.
- Produces: exact-name success responses for recognized activity IDs, a recoverable unavailable response for unknown/unsupported IDs, and bounded request logging for all `Activity_*`/`OnlineActivity_*` APIs.

- [ ] **Step 1: Write failing response-shape and selection tests**

```csharp
[Fact]
public void Try_activity_is_published_even_when_historically_expired()
{
    var row = Row(12, "gacha_try", 12, 20230623);
    var result = OfflineActivityCatalog.Build([row], new HashSet<string>());

    Assert.Contains(result, x => x.Id == 12);
}

[Fact]
public void Unsupported_activity_id_is_not_in_catalog()
{
    var result = OfflineActivityCatalog.Build([Row(999, "unknown", 1, 20260101)], new HashSet<string>());

    Assert.Empty(result);
}
```

- [ ] **Step 2: Run the activity test suite to verify the new assertions fail**

Run: `dotnet test MikuSB/GameServer.Tests/GameServer.Tests.csproj --filter FullyQualifiedName~OfflineActivityCatalogTests`

Expected: FAIL until activity rows and the selector make the expected visibility decision.

- [ ] **Step 3: Add handlers that preserve client liveness and state integrity**

```csharp
[CallGSApi("Activity_Flag")]
public sealed class Activity_Flag : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        return CallGSRouter.SendScript(connection, "Activity_Flag", "{}");
    }
}
```

Parse `nId`/`nID` defensively in all three activity handlers. A known published activity returns `{}` and does not mutate reward state. An unknown or unsupported ID returns the existing unavailable error shape. Update router logging to include `Activity_*` and `OnlineActivity_*` with the existing 500-character cap. Keep the response API equal to the request API.

- [ ] **Step 4: Run activity tests and build**

Run: `dotnet test MikuSB/GameServer.Tests/GameServer.Tests.csproj --filter FullyQualifiedName~OfflineActivityCatalogTests`

Expected: PASS.

Run: `dotnet build MikuSB/MikuSB.sln --no-restore`

Expected: `Build succeeded`.

- [ ] **Step 5: Commit the protocol task**

```powershell
git add MikuSB/GameServer/Server/CallGS/Handlers/Activity MikuSB/GameServer/Server/CallGS/CallGSRouter.cs MikuSB/GameServer.Tests/Activity/OfflineActivityCatalogTests.cs
git commit -m "feat: handle offline activity requests"
```

### Task 3: Add idempotent profile ownership bootstrap and defaults

**Files:**
- Create: `MikuSB/GameServer/Game/Player/ProfilePresentationPolicy.cs`
- Create: `MikuSB/GameServer.Tests/Player/ProfilePresentationPolicyTests.cs`
- Modify: `MikuSB/GameServer/Game/Player/PlayerInstance.cs`
- Modify: `MikuSB/GameServer/Server/CallGS/Handlers/Misc/PlayerSetting_SetProfileFace.cs`
- Modify: `MikuSB/GameServer/Server/CallGS/Handlers/Misc/PlayerSetting_ChangeShowCard.cs`

**Interfaces:**
- Consumes: `GameData.ProfileData`, `InventoryManager.AddProfileItem`, `PlayerGameData.ShowItems`, `ProfileShowItemTypeEnum`.
- Produces: `ProfilePresentationPolicy.IsValidFace(BaseGameItemInfo?)`, `IsValidFrame(BaseGameItemInfo?)`, `ApplyDefaults(IList<ulong>, IReadOnlyCollection<BaseGameItemInfo>, IReadOnlyCollection<GameCharacterInfo>)`; a `PlayerInstance.GrantOfflineProfilesAndPresentation()` login-time bootstrap.

- [ ] **Step 1: Write failing policy tests**

```csharp
[Fact]
public void ApplyDefaults_sets_only_missing_or_invalid_face_frame_and_lobby_slots()
{
    var showItems = new List<ulong>();
    var inventory = new[]
    {
        Item(101, ItemTypeEnum.TYPE_PROFILE),
        Item(102, ItemTypeEnum.TYPE_FRAME),
    };
    var characters = new[] { Character(88) };

    ProfilePresentationPolicy.ApplyDefaults(showItems, inventory, characters);

    Assert.Equal((ulong)88, showItems[(int)ProfileShowItemTypeEnum.SHOWITEM_GIRL - 1]);
    Assert.Equal((ulong)101, showItems[(int)ProfileShowItemTypeEnum.SHOWITEM_FACE - 1]);
    Assert.Equal((ulong)102, showItems[(int)ProfileShowItemTypeEnum.SHOWITEM_FRAME - 1]);
}

[Fact]
public void IsValidFace_and_IsValidFrame_reject_the_other_profile_kind()
{
    Assert.False(ProfilePresentationPolicy.IsValidFace(Item(2, ItemTypeEnum.TYPE_FRAME)));
    Assert.False(ProfilePresentationPolicy.IsValidFrame(Item(1, ItemTypeEnum.TYPE_PROFILE)));
}
```

- [ ] **Step 2: Run the policy tests to verify they fail**

Run: `dotnet test MikuSB/GameServer.Tests/GameServer.Tests.csproj --filter FullyQualifiedName~ProfilePresentationPolicyTests`

Expected: FAIL because `ProfilePresentationPolicy` does not exist.

- [ ] **Step 3: Implement the policy and login bootstrap**

```csharp
private async ValueTask GrantOfflineProfilesAndPresentation()
{
    foreach (var profile in GameData.ProfileData.Values)
        await InventoryManager.AddProfileItem((ItemTypeEnum)profile.Genre, profile.Detail, profile.Particular, profile.Level, false);

    ProfilePresentationPolicy.ApplyDefaults(
        Data.ShowItems,
        InventoryManager.InventoryData.Items.Values,
        CharacterManager.CharacterData.Characters);

    DatabaseHelper.SaveDatabaseType(InventoryManager.InventoryData);
    DatabaseHelper.SaveDatabaseType(Data);
}
```

Call this method from `OnEnterGame` after character manager initialization and before login serialization. Make the save conditional on a detected change. In `PlayerSetting_SetProfileFace`, reject a face item unless `ItemType == TYPE_PROFILE`, and reject a frame item unless `ItemType == TYPE_FRAME`; retain `error.BadParam` as the response. In `PlayerSetting_ChangeShowCard`, reject a zero/non-owned GUID and return its existing safe response.

- [ ] **Step 4: Run policy tests and build**

Run: `dotnet test MikuSB/GameServer.Tests/GameServer.Tests.csproj --filter FullyQualifiedName~ProfilePresentationPolicyTests`

Expected: PASS.

Run: `dotnet build MikuSB/MikuSB.sln --no-restore`

Expected: `Build succeeded`.

- [ ] **Step 5: Commit the profile task**

```powershell
git add MikuSB/GameServer/Game/Player/PlayerInstance.cs MikuSB/GameServer/Game/Player/ProfilePresentationPolicy.cs MikuSB/GameServer/Server/CallGS/Handlers/Misc/PlayerSetting_SetProfileFace.cs MikuSB/GameServer/Server/CallGS/Handlers/Misc/PlayerSetting_ChangeShowCard.cs MikuSB/GameServer.Tests/Player/ProfilePresentationPolicyTests.cs
git commit -m "feat: unlock and configure offline profiles"
```

### Task 4: Verify trial settlement and runtime behavior

**Files:**
- Modify: `MikuSB/GameServer/Server/CallGS/Handlers/Chapter/StageSettlement.cs` only if an observed successful trial settlement uses a known trial level absent from all three level tables.
- Modify: `MikuSB/HANDOFF.md`

**Interfaces:**
- Consumes: logged activity/trial request payloads, `OfflineActivityCatalog.IsKnownTrial`, `StageSettlement.GrantAsync`, and existing `RewardGrant` persistence.
- Produces: a documented, reproducible manual validation trace; a narrow stage lookup extension only when a captured trial request proves it is necessary.

- [ ] **Step 1: Build and start the local server without changing client PAK files**

Run: `dotnet build MikuSB/MikuSB.sln --no-restore`

Expected: `Build succeeded`.

Then start the normal local-server flow and sign in with an existing test account.

- [ ] **Step 2: Verify login synchronization and profile persistence**

Check `Server/Config/Logs/Server.log` for the `RspLogin` summary. Confirm `showItems` is at least 6 and `items` increased by the loaded profile rows absent before bootstrap. In the profile UI, switch an avatar, frame, and lobby character; reconnect and verify the selections remain.

- [ ] **Step 3: Verify activity and trial requests**

Open the activity page and at least two character-trial entries. Copy the logged `Activity_*`/`OnlineActivity_*` payloads into `MikuSB/HANDOFF.md`. Confirm an unsupported button returns to the UI rather than spinning indefinitely. For each trial, complete a successful battle and verify the reward appears once in inventory after reconnecting.

- [ ] **Step 4: Narrowly extend settlement only from evidence**

If a successful trial completion logs a known `LevelId` that `StageSettlement` cannot resolve, add that resource table to the existing ordered lookup and add a test using its actual GDPLN reward row. Do not add a synthetic reward or a generic completion shortcut.

- [ ] **Step 5: Run final automated verification and commit runtime documentation**

Run: `dotnet test MikuSB/GameServer.Tests/GameServer.Tests.csproj`

Expected: PASS.

Run: `dotnet build MikuSB/MikuSB.sln --no-restore`

Expected: `Build succeeded`.

```powershell
git add MikuSB/HANDOFF.md MikuSB/GameServer/Server/CallGS/Handlers/Chapter/StageSettlement.cs MikuSB/GameServer.Tests
git commit -m "docs: record activity and trial validation"
```
