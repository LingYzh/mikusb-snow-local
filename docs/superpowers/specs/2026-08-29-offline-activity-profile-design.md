# Offline Activity Catalog and Profile Customization Design

## Goal

Make the local/offline client expose a stable, usable activity catalog that includes every character trial, grant the rewards needed for their associated weapon paths, and fully unlock usable profile avatars, frames, and lobby characters.

## Context

The runtime resource set contains 455 activity definitions, 311 `gacha_try` windows, 140 trial-character entries, 610 profile items, 189 weapon templates, and 281 weapon-part templates. The current server only handles `Activity_Refresh` as a no-op. Runtime logs show unhandled `Activity_Flag` and `OnlineActivity_Request` calls. Existing accounts receive all character cards but have no `ShowItems`; profile items are loaded but never issued automatically.

Opening every historical activity at once is intentionally out of scope. It produces duplicated groups, overlapping schedules, and many activities whose gameplay protocol is not implemented. The requested offline behavior is therefore a curated always-open catalog: every supported activity type has one stable entry and every character trial configured in the local resource set is available.

## User-visible behavior

- The activity page no longer reduces to First Recharge. It presents the curated, supported activity entries and the complete character-trial set.
- A trial can be entered and its normal reward flow is processed by the server. Rewards that are weapon parts, weapons, profile items, or standard materials are persisted to the account and synchronized to the client.
- Activity buttons that require a protocol not yet supported by the local server return a clear, successful unavailable response rather than indefinitely loading or pretending a reward was granted.
- On login, every profile item in the loaded resource table is owned. This includes `TYPE_PROFILE` avatars and `TYPE_FRAME` frames, plus other profile categories represented by the same table.
- Every account has a valid default lobby character, avatar, and avatar frame. Players may switch lobby character through `PlayerSetting_ChangeShowCard` and may switch avatar/frame through `PlayerSetting_SetProfileFace`.

## Architecture

### Activity catalog and protocol boundary

Add an activity service that builds a deterministic offline catalog from the loaded activity resources. Its selection policy is:

1. Retain each configured `gacha_try` activity so all character-trial rows remain discoverable.
2. For each non-trial activity class that the server supports, retain the newest resource row for its group/class.
3. Mark retained catalog entries as open in local-server state, independently of historical start/end timestamps.
4. Do not advertise non-trial activity classes until the corresponding server flow exists.

Register handlers for observed activity calls (`Activity_Flag`, `OnlineActivity_Request`, and `Activity_Refresh`). Each handler must log the request shape and return the requesting API name with a valid response payload. Activity APIs that have no implemented flow return a non-retrying, client-visible unavailable result. This makes the remaining protocol gaps observable without a frozen screen.

The client may also filter the page using its own encrypted/local tables. The implementation must not patch or redistribute encrypted game PAK files. If the request trace shows that client-side filtering prevents the catalog from appearing, the result is documented as a client-resource boundary and any subsequent runtime overlay is designed separately and kept reversible.

### Trial entry and rewards

Map every configured trial entry to its `gacha_try` activity and stage identifier. Reuse the existing stage-settlement reward service as the only reward writer: it already grants valid GDPLN rows using `RewardGrant` and persists inventory/player updates. Extend stage lookup only where the actual trial request proves a missing mapping; do not manufacture awards solely from UI metadata.

The offline bootstrap continues to grant all eligible weapons and weapon parts, and trial rewards are additive and idempotently claimed. The claimed-state key must be per player and per trial/stage so a reconnect cannot duplicate rewards.

### Profile ownership and presentation

Add an idempotent profile bootstrap in `PlayerInstance.OnEnterGame`. It issues every row from `GameData.ProfileData` through `InventoryManager.AddProfileItem`, which already rejects duplicates. After issuance, choose the first owned valid item of `TYPE_PROFILE` and `TYPE_FRAME` when the corresponding show slot is unset or points to an invalid item. Choose the first owned character for the lobby character slot under the same rule.

Harden profile setters so `PlayerSetting_SetProfileFace` accepts a requested avatar only when the owned item is `TYPE_PROFILE`, and a requested frame only when it is `TYPE_FRAME`. `PlayerSetting_ChangeShowCard` continues to require an owned character GUID. All setter responses synchronize `ShowItems` and persist the player record.

## Data and persistence

- Existing `PlayerGameData.Attrs` store idempotent bootstrap/version markers and per-trial claim state.
- Existing `InventoryData.Items` store profile items and weapon parts; no schema migration is needed.
- Existing `PlayerGameData.ShowItems` stores the lobby character, avatar, and frame at the enum-defined slot indexes.
- The activity catalog is derived from resources at runtime. It is not copied into the account database.

## Error handling

- Malformed activity request payloads never throw through the CallGS router. They are logged with the API name and return a valid unavailable/empty response.
- Unknown activity IDs do not alter player state.
- A trial reward is only granted after a confirmed successful completion request carrying a known configured trial/stage ID.
- Invalid inventory IDs or item kinds in profile setters return `error.BadParam` and leave the saved presentation untouched.

## Verification

1. Build the full solution with `dotnet build MikuSB.sln`.
2. Add focused automated tests for catalog selection, profile bootstrap/default selection, profile setter item-type validation, and trial claim idempotency.
3. Start a clean local account and inspect the login trace: profile item count must include all loaded profile rows and `ShowItems` must contain valid lobby/face/frame entries.
4. Open the activity page, enter at least two distinct character trials, settle them successfully, and verify that each claimed reward appears in inventory exactly once.
5. Switch lobby character, avatar, and avatar frame in the profile UI; reconnect and confirm the selections persist.
6. Confirm any unsupported activity button returns a recoverable response without an endless spinner; use the logged request to drive the next follow-up implementation.

## Constraints

- Keep all project source, batch, and PowerShell file names ASCII when Windows PowerShell 5.1 is involved.
- Do not modify or deploy plaintext overrides for encrypted client PAK/table resources.
- Preserve existing dirty worktree changes; do not reset or overwrite unrelated files.
- Do not use process/PID-based server shutdown automation.
