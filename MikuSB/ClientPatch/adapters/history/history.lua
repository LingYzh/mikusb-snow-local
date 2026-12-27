-- The calendar in tbActivityConf stays intact. Only the selected period gets
-- its own view, so no other feature sees a different clock or original date.
local offlineStart, offlineEnd = 1735675200, 2082657600
local selected, selectedSource, missionTimes, missionRows, periodic
local function copyRow(source)
    local result = {}
    for key, value in pairs(source) do result[key] = value end
    return result
end

local seasonName
local function offlinePeriod(source)
    if not source or source.nEnterStartTime <= 0 or source.nCloseEndTime <= source.nEnterStartTime
        or source.nEnterStartTime > GetTime() or not IsInTime(offlineStart, offlineEnd) then return source end
    local times = AchievementDLC and AchievementDLC.tbTiemConf
    local rows = AchievementDLC and AchievementDLC.tbGroupConfig
    if selectedSource == source and times == missionTimes and rows == missionRows then return selected end
    selectedSource, missionTimes, missionRows, periodic = source, times, rows, {}
    selected = copyRow(source)
    if not selected.sDes or selected.sDes == '' then
        selected.sDes = seasonName({nId = source.nId, month = source.sOfflineMonth})
        if selected.sDes == '' then selected.sDes = '第' .. source.nId .. '期' end
    end
    selected.nStartTime, selected.nEnterStartTime = offlineStart, offlineStart
    selected.nEndTime, selected.nCloseEndTime = offlineEnd, offlineEnd
    selected.tbDlcFuncConfId = copyRow(source.tbDlcFuncConfId or {})
    selected.tbOfflineGroups, selected.tbMissionGroup, selected.tbOfflineTasks = {}, {}, {}
    for _, group in ipairs(source.tbMissionGroup or {}) do
        local time = times and times[group]
        -- The last group listed for season 34 actually starts with season 35.
        if not time or (time.nStartTime < source.nCloseEndTime and time.nEndTime > source.nEnterStartTime) then
            table.insert(selected.tbMissionGroup, group)
            local groupRows = {}
            selected.tbOfflineGroups[group] = groupRows
            for _, task in ipairs(rows and rows[group] or {}) do
                local view = copyRow(task)
                view.nStartTime, view.nEndTime = offlineStart, offlineEnd
                table.insert(groupRows, view)
                selected.tbOfflineTasks[task.nId] = view
                if task.nRefreshRule > 0 and not next(task.tbSelectRule or {}) then
                    table.insert(periodic, task.nId)
                end
            end
        end
    end
    selected.tbDlcFuncConfId.Mission = selected.tbMissionGroup
    return selected
end

function DLC_Logic.OfflineMission(group, task)
    local conf = DLC_Logic.GetCurConf()
    if not conf or not conf.tbOfflineGroups then return end
    if task then return conf.tbOfflineTasks[task] end
    return conf.tbOfflineGroups[group]
end

function DLC_Logic.OfflineMissionTime(group)
    local conf = DLC_Logic.GetCurConf()
    if conf and conf.tbOfflineGroups and conf.tbOfflineGroups[group] then
        return conf.nStartTime, conf.nEndTime
    end
end

function DLC_Logic.OfflinePeriodic()
    local conf = DLC_Logic.GetCurConf()
    if conf and conf.tbOfflineGroups then return periodic end
end

function DLC_Logic.OfflineFormer(chapter, kind)
    local entries = Activity and Activity.tbClassConfig and Activity.tbClassConfig.former_dlc
    for _, act in ipairs(entries or {}) do
        if act.nHide == 0 and act.tbCustomData and act.tbCustomData[kind] == chapter
            and Activity.IsOpen(act.nId) then return act end
    end
end

function DLC_Logic.OfflineChapter(row)
    if not row then return end
    local conf = DLC_Logic.GetCurConf()
    if not conf or not conf.tbOfflineGroups then return row end
    local former = DLC_Logic.OfflineFormer(row.nID, row.nType == 1 and 'Story' or 'Refresh')
    if row.nDLCId ~= conf.nId and not former then return row end
    local view = copyRow(row)
    view.OpenTime, view.CloseTime = conf.nStartTime, conf.nEndTime
    return view
end

-- UI.GetConfig can still contain an old blueprint after a client update.
-- Follow the same file-existence check used by CheckShowPreview before opening it.
local checkedUI = {}
function DLC_Logic.HasOfflineUI(name)
    if not name or name == '' then return false end
    if checkedUI[name] then return true end
    local cfg = UI.GetConfig(name)
    if not cfg or not cfg.UIWidgetClass then return false end
    local path = UE4.UGameLibrary.SoftPathToString(cfg.UIWidgetClass) or ''
    local asset = path:match('/Game/([^%.]+)%.')
    if asset and UE4.UUMGLibrary.IsFileExist(asset .. '.uasset') then
        checkedUI[name] = true
        return true
    end
    return false
end

-- TryID can be an activity ID even when no group of that number exists (18, 25).
-- A shared group alone cannot identify a period. Use the listed public trial IDs.
local function offlineTrials(conf)
    local rows = {}
    for _, id in ipairs(conf.tbTryID or {}) do
        local act = Activity.GetActivityConfig(id)
        if act and act.nHide == 0 and act.sClass == 'gacha_try'
            and GachaTry.GetConfig(id) and Activity.IsOpen(id) then
            table.insert(rows, {id = id, label = string.format('试用 %d', id), detail = Text(act.sTitleDes)})
        end
    end
    return rows
end

function DLC_Logic.OfflineTrialActivities(ids)
    local conf = DLC_Logic.GetCurConf()
    if not conf or not conf.tbOfflineGroups or ids ~= conf.tbTryID then return end
    local list = {}
    for _, row in ipairs(offlineTrials(conf)) do
        table.insert(list, Activity.GetActivityConfig(row.id))
    end
    return list
end

function DLC_Logic.GetOfflineSeasons()
    local result = {}
    local now = GetTime()
    if not IsInTime(offlineStart, offlineEnd) then return result end
    for id, conf in pairs(DLC_Logic.tbActivityConf) do
        if conf.nEnterStartTime > 0 and conf.nEnterStartTime <= now
            and conf.nCloseEndTime > conf.nEnterStartTime and Condition.Check(conf.tbCondition) then
            local main = DLC_Logic.HasOfflineUI(conf.sMainUI)
            if main or (#offlineTrials(conf) > 0 and DLC_Logic.HasOfflineUI('Activity')) then
                table.insert(result, {nId = id, sDes = conf.sDes, month = conf.sOfflineMonth, sMainUI = conf.sMainUI, hasMain = main})
            end
        end
    end
    table.sort(result, function(a, b) return a.nId > b.nId end)
    return result
end

local function offlineWord(key)
    if type(key) ~= 'string' or key == '' then return end
    local value = Text(key)
    if value and value ~= key and value ~= '' then return value end
end

-- A single trial can contain several operators. Alternate outfits often
-- reuse a character across activities, so group by the localized card key.
local function offlineTrialNames(trials)
    local names, seen = {}, {}
    for _, trial in ipairs(trials) do
        local group = GachaTry.GetConfig(trial.id)
        for _, index in ipairs(type(group) == "table" and group.tbTryGirl or {}) do
            local record = GachaTry.GetTryGirlConf and GachaTry.GetTryGirlConf(index)
            local gdpl = record and record.tbGDPL
            if type(gdpl) == "table" and #gdpl >= 4 and UE4.UItem and UE4.UItem.FindTemplate then
                local template = UE4.UItem.FindTemplate(table.unpack(gdpl,1,4))
                local key = template and template.I18N
                local name = offlineWord(key)
                if name and not seen[key] then
                    seen[key] = true
                    local title = offlineWord(key .. "_title")
                    names[#names+1] = title and name .. " · " .. title or name
                end
            end
        end
    end
    return names
end

function DLC_Logic.OpenOfflineTrials(conf, onBack)
    local rows = offlineTrials(conf)
    if #rows == 0 or not DLC_Logic.HasOfflineUI('Activity')
        or not FunctionRouter.IsOpenById(FunctionType.Activity) then return UI.ShowTip(Text('ui.TxtNotOpen')) end
    local function open(_, row)
        local current = DLC_Logic.GetCurConf()
        if current and current.nId == conf.nId and Activity.IsOpen(row.id) then UI.SafeOpen('Activity', row.id) end
    end
    if #rows > 1 and NativeSoloMenu and NativeSoloMenu.Choose then
        for index, row in ipairs(rows) do
            local names = offlineTrialNames({row})
            local label = row.detail
            if not label or label == '' or label:match('^activity%.') then label = '队员试用' end
            row.label = string.format('%d · %s', index, label)
            row.detail = #names > 0 and table.concat(names, '、') or '查看本期可试用的队员'
            row.actionText = '查看试用'
        end
        return NativeSoloMenu.Choose(string.format('第 %d 期 · 角色试用', conf.nId), rows, open, onBack or DLC_Logic.OpenOfflineHistory)
    end
    return open(1, rows[1])
end

-- Early releases may have no surviving themed page. Keep the original chapter,
-- level, entry-cost and formation checks, using the same launch type as the widget.
local function offlineLevelUI(cfg)
    if not cfg then return end
    if DLC_Chapter.IsPlot(cfg.nID) then
        if DLC_Logic.HasOfflineUI('StoryInfo') then return 'StoryInfo' end
    elseif DLC_Logic.HasOfflineUI('Formation') then
        local path = (cfg.sTaskPath or ''):match('/Game/([^%.]+)%.')
        if path and UE4.UUMGLibrary.IsFileExist(path .. '.uasset') then return 'Formation' end
    end
end

-- The menu needs the same human-readable names as the chapter screen.
-- Keep the numeric routing id separate from the visible text.
local offlineLevelPicture -- Optional resolver supplied by the center's catalog adapter.
local function offlineLevelRow(cfg, target, period, pictures)
    local plot = target == 'StoryInfo'
    local title = offlineWord(cfg.sName)
    local name = plot and offlineWord(cfg.sFlag)
    if name and title and not title:find(name, 1, true) then title = title .. ' · ' .. name end
    local summary = plot and '剧情 · 打开剧情页' or '战斗 · 进入编队'
    if not plot and cfg.tbConsumeVigor then
        local cost = (cfg.tbConsumeVigor[1] or 0) + (cfg.tbConsumeVigor[2] or 0)
        summary = summary .. ' · 体力 ' .. cost
    end
    local picture, source = cfg.nPictureLevel
    if offlineLevelPicture then
        picture, source = offlineLevelPicture(cfg, period, pictures)
        if source then summary = summary .. string.format('\n示意图 · 第 %d 期封面', source) end
    end
    local description = offlineWord(cfg.sDes)
    local detail = description and summary .. '\n\n' .. description or summary
    return {id=cfg.nID, label=title or name or ('关卡 ' .. cfg.nID), detail=detail,
        levelPicture=picture, actionText=plot and '查看剧情' or '进入编队'}
end

function DLC_Logic.OpenOfflineLevels(chapterId, onBack)
    if not (NativeSoloMenu and NativeSoloMenu.Choose) then return UI.ShowTip(Text('ui.TxtNotOpen')) end
    local chapter = DLC_Chapter.GetChapterCfg(chapterId)
    if not chapter or not DLC_Chapter.CheckChapterOpen(chapterId) then return UI.ShowTip(Text('ui.TxtNotOpen')) end
    local rows, pictures = {}, offlineLevelPicture and {}
    for _, levelId in ipairs(chapter.tbLevel) do
        local cfg = DLCLevel.Get(levelId)
        local target = offlineLevelUI(cfg)
        if target then table.insert(rows, offlineLevelRow(cfg, target, chapter.nDLCId, pictures)) end
    end
    if #rows == 0 then return UI.ShowTip(Text('ui.TxtNotOpen')) end
    return NativeSoloMenu.Choose(string.format('第 %d 章', chapterId), rows, function(_, row)
        local cfg = DLCLevel.Get(row.id)
        local target = offlineLevelUI(cfg)
        if not target or not DLC_Chapter.CheckChapterOpen(chapterId) then return UI.ShowTip(Text('ui.TxtNotOpen')) end
        local unlocked, msg = Condition.Check(cfg.tbCondition)
        if not unlocked then return UI.ShowTip(msg and msg[1] or Text('ui.TxtNotOpen')) end
        local cost = cfg.tbConsumeVigor or {}
        if target == 'Formation' and not Cash.CheckMoney(Cash.MoneyType_Vigour, (cost[1] or 0) + (cost[2] or 0)) then
            return UI.ShowTip(Text('ui.TxtEnergyTips'))
        end
        Launch.SetType(cfg.nDLCVersion == 3 and LaunchType.DLC3_CHAPTER or LaunchType.DLC1_CHAPTER)
        DLC_Chapter.SetChapterID(chapterId)
        DLC_Chapter.SetLevelID(row.id)
        if target == 'StoryInfo' then UI.Open(target, row.id) else UI.Open(target, nil, nil, cfg) end
    end, onBack or DLC_Logic.OpenOfflineHistory)
end

function DLC_Logic.OpenOfflineContents(conf)
    if not (NativeSoloMenu and NativeSoloMenu.Choose) then return DLC_Logic.OpenOfflineTrials(conf) end
    local name = string.format('第 %d 期 DLC', conf.nId)
    local rows = {}
    local function add(label, action)
        table.insert(rows, {label = label, detail = name, action = action})
    end
    local function back() DLC_Logic.OpenOfflineContents(conf) end
    if DLC_Logic.HasOfflineUI(conf.sMainUI) then add('活动主界面', DLC_Logic.CheckOpenAct) end
    if #offlineTrials(conf) > 0 and DLC_Logic.HasOfflineUI('Activity') then
        add('角色试用', function() DLC_Logic.OpenOfflineTrials(conf, back) end)
    end
    if ShopLogic and ShopLogic.HasOfflineDlcShop and ShopLogic.HasOfflineDlcShop(conf) then
        add('活动商店', function() ShopLogic.OpenOfflineDlcShop(conf) end)
    end
    if DefendLogic and DefendLogic.HasOfflineActs and FunctionRouter.IsOpenById(FunctionType.Defend)
        and DefendLogic.HasOfflineActs() then
        add('荣誉冲突', function() DefendLogic.CheckOpenAct(back) end)
    end
    if SeasonBossLogic and SeasonBossLogic.HasOfflineTerms and SeasonBossLogic.HasOfflineTerms(conf.nId) then
        add('弑神斗场', function() SeasonBossLogic.OpenOfflineTerms(conf.nId, back) end)
    end

    -- The first four themed mission pages are absent. Their real achievements
    -- are still payable through the stock reward handler after completion.
    local earned = {}
    for _, group in ipairs(conf.tbMissionGroup or {}) do
        for _, task in ipairs(DLC_Logic.GetMissionGroup(group)) do
            if AchievementDLC.CheckAchievementReward(task) == Achievement.STATUS_CAN then
                table.insert(earned, {id = task.nId, label = Text(task.sName), detail = Text(task.sDescribe)})
            end
        end
    end
    if #earned > 0 then
        add('已完成任务', function()
            NativeSoloMenu.Choose(name .. ' · 领取任务奖励', earned, function(_, task)
                local current = DLC_Logic.GetCurConf()
                if current and current.nId == conf.nId and current.tbOfflineTasks[task.id] then
                    AchievementDLC.GetReward(task.id, function(reply)
                        if reply and reply.tbRewards and #reply.tbRewards > 0 then Item.Gain(reply.tbRewards)
                        else UI.ShowTip(Text(reply and reply.sErr or 'ui.TxtNotOpen')) end
                    end)
                end
            end, back)
        end)
    end
    local chapters = {}
    for _, chapter in pairs(DLC_Chapter.tbChapter or {}) do
        if chapter.nDLCId == conf.nId then table.insert(chapters, chapter) end
    end
    table.sort(chapters, function(a, b) return a.nID < b.nID end)
    for _, chapter in ipairs(chapters) do
        local id = chapter.nID
        local category = chapter.nType == 1 and '剧情' or '复刷'
        if DLC_Logic.OfflineFormer(id, chapter.nType == 1 and 'Story' or 'Refresh') then category = '复刻' .. category end
        for _, levelId in ipairs(chapter.tbLevel) do
            if offlineLevelUI(DLCLevel.Get(levelId)) then
                add(string.format('%s · %d',category,id), function() DLC_Logic.OpenOfflineLevels(id, back) end)
                break
            end
        end
    end
    local links = conf.tbDlcFuncConfId or {}
    if conf.nId == 32 and links.Rmol and DLC_RMOL and DLC_RMOL.OpenOffline then
        add('绘梦沙盘', function()
            if not DLC_RMOL.OpenOffline(1) then UI.ShowTip(Text('ui.TxtNotOpen')) end
        end)
    end
    for _, link in ipairs({{'Former','复刻活动'}, {'Puzzle','拼图'}, {'Nita','妮塔之邀'}}) do
        local act = links[link[1]] and Activity.GetActivityConfig(links[link[1]])
        if act and act.nHide == 0 and Activity.IsOpen(act.nId) and DLC_Logic.HasOfflineUI('Activity') then
            add(link[2], function() UI.SafeOpen('Activity', act.nId) end)
        end
    end
    local party = FunTimed and FunTimed.GetOfflineSession and FunTimed.GetOfflineSession()
    if party and party:CheckOpen() and DLC_Logic.HasOfflineUI('SevenDays') then
        add('七日派对', function()
            UI.Open('SevenDays', party.nSession)
            party:SetCheckNew()
        end)
    end
    if GirlRush and GirlRush.GetOfflineSeason and GirlRush.GetOfflineSeason()
        and GirlRush.IsOpen(false) and DLC_Logic.HasOfflineUI('GirlRushLevel') then
        add('异绪消解', GirlRush.CheckOpen)
    end
    if links.ClimbTower and ClimbTower and ClimbTower.GetSeasonView
        and ClimbTower.GetSeasonView(links.ClimbTower) and ClimbTower.CheckInSeason()
        and DLC_Logic.HasOfflineUI('ClimbTower') then
        add('限时爬塔', function() UI.Open('ClimbTower') end)
    end
    if links.Donoduel and DonoDuelConfig and DonoDuelConfig.GetOfflineSeason
        and DonoDuelConfig:GetOfflineSeason() and DonoDuelConfig:CheckOpenConfig()
        and DLC_Logic.HasOfflineUI('DonoDuelMainRoom') then
        add('多诺·巅峰对决', function() DonoDuel:OpenMainMap() end)
    end
    local opening = (conf.sOP or ''):match('/Game/([^%.]+)%.')
    if opening and UE4.UUMGLibrary.IsFileExist(opening .. '.uasset') then
        add('活动序幕', function() DialogueMgr.PlaySequence(conf.sOP) end)
    end
    if DLC_Logic.CheckShowPreview() then add('剧情预告', DLC_Logic.PlayPreview) end
    if #rows == 0 then return UI.ShowTip(Text('ui.TxtNotOpen')) end
    return NativeSoloMenu.Choose(name, rows, function(_, row)
        local current = DLC_Logic.GetCurConf()
        if current and current.nId == conf.nId then row.action() end
    end, DLC_Logic.OpenOfflineHistory)
end

function DLC_Logic.SelectOfflineSeason(id)
    if not FunctionRouter.IsOpenById(FunctionType.DLC) then return UI.ShowTip(Text('ui.TxtNotOpen')) end
    if id ~= 0 then
        local available = false
        for _, row in ipairs(DLC_Logic.GetOfflineSeasons()) do
            if row.nId == id then available = true break end
        end
        if not available then return UI.ShowTip(Text('ui.TxtNotOpen')) end
    end
    UI.ShowConnection()
    me:CallGS('DLCLogic_CheckOpenAct', json.encode({nDlcId = id}))
end

-- The shipped table omits Des in several builds. Use the same localized story
-- title as the themed page. Season 23 uses Dlc12's widgets and string IDs.
seasonName = function(season)
    local id = season.nId
    local key
    if id >= 7 then
        key = string.format('ui.TxtDLC%d.BtnStory', id == 23 and 12 or id)
    elseif id == 2 or id == 4 or id == 5 or id == 6 then
        key = string.format('ui.TxtDLC%d.Title', id)
    end
    local name = key and Text(key)
    if name and name ~= '' and name ~= key then return name end
    if season.sDes and season.sDes ~= '' then
        name = Text(season.sDes)
        if name and name ~= '' and name ~= season.sDes then return name end
    end
    if season.month then return '20' .. season.month:sub(1, 2) .. '.' .. season.month:sub(3, 4) end
    return ''
end

function DLC_Logic.OpenOfflineHistory()
    if not (NativeSoloMenu and NativeSoloMenu.Choose) then return UI.ShowTip(Text('ui.TxtNotOpen')) end
    local rows = {{id = 0, label = '恢复默认期', detail = '跟随本机活动日历'}}
    local current = me:GetAttribute(DLC_Logic.nGID, DLC_Logic.ActId)
    for _, season in ipairs(DLC_Logic.GetOfflineSeasons()) do
        local name = seasonName(season)
        local marker = current == season.nId and '（当前）' or ''
        local mode = season.hasMain and '' or ' · 关卡与试用'
        local label = string.format('第%d期 %s%s%s', season.nId, name, mode, marker)
        local short = '第' .. season.nId .. '期'
        if name:match('^20%d%d%.%d%d$') then
            short = season.nId .. '·' .. (season.nId < 10 and name:sub(3) or season.month)
        elseif name ~= '' then
            local limit = 7 - #tostring(season.nId)
            local gap = utf8.len(name) < limit and ' ' or ''
            short = season.nId .. gap .. name:sub(1, (utf8.offset(name, limit + 1) or #name + 1) - 1)
        end
        table.insert(rows, {id = season.nId, short = short, label = label, detail = mode})
    end
    if DreamCard and DreamCard.OpenOfflinePeriods then
        table.insert(rows, {label = '纷愿绮梦', action = DreamCard.OpenOfflinePeriods})
    end
    if Rogue3DLogic and Rogue3DLogic.OpenOfflinePeriods then
        table.insert(rows, {label = '悖论迷宫', action = Rogue3DLogic.OpenOfflinePeriods})
    end
    return NativeSoloMenu.Choose('历期 DLC', rows, function(_, row)
        if row.action then return row.action() end
        DLC_Logic.SelectOfflineSeason(row.id)
    end, NativeSoloMenu.Open)
end

local function offlineOpKey(id)
    return 'offline_dlc_op_' .. id
end

local function rememberLegacyOp()
    local id = me:GetAttribute(DLC_Logic.nGID, DLC_Logic.ActId)
    if id > 0 and me:GetAttribute(DLC_Logic.nGID, DLC_Logic.OpFinish) == 1
        and DLC_Logic.CheckFirst('offline_dlc_op_migrated') then
        DLC_Logic.SetFirstCheck(offlineOpKey(id), false)
        DLC_Logic.SetFirstCheck('offline_dlc_op_migrated', false)
    end
end
