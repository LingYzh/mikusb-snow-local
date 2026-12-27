-- Use the same visible rows, title fallback and selection as OpenOfflineHistory.
-- The menu's mod host checks availability before requesting a snapshot.
function DLC_Logic.GetOfflineModActivities()
    local current = me:GetAttribute(DLC_Logic.nGID, DLC_Logic.ActId)
    local rows = {}
    for i, season in ipairs(DLC_Logic.GetOfflineSeasons()) do
        rows[i] = {
            id = season.nId, name = seasonName(season),
            hasMain = season.hasMain == true, current = season.nId == current,
        }
    end
    return rows
end
