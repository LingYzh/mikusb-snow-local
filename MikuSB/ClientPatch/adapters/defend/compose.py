"""Bind the native defense UI to the selected DLC. Keep source dates untouched."""
FILES = ("Challenge/Defend/Defend.lua", "UMG/DungeonsDefend/umg_defensemain.lua")


def once(text, old, new):
    if text.count(old) != 1:
        raise ValueError(old)
    return text.replace(old, new, 1)


_VIEW = """local cachedDlc, cachedActs, cachedPeriods
local function offlineActs()
    local dlc = me and DLC_Logic and DLC_Logic.GetCurConf and DLC_Logic.GetCurConf()
    if not dlc or not dlc.tbOfflineGroups then return end
    if dlc ~= cachedDlc or DefendLogic.tbActConf ~= cachedActs then
        cachedDlc, cachedActs, cachedPeriods = dlc, DefendLogic.tbActConf, {}
        for _, act in pairs(cachedActs) do
            if act.nDlcId == dlc.nId and act.nBeginTime > 0 and act.nBeginTime <= GetTime()
                and act.nEndTime > act.nBeginTime and (act.nLevelID or next(act.tbLevelID or {})) then
                local view = setmetatable({nBeginTime = dlc.nStartTime, nEndTime = dlc.nEndTime,
                    original = act}, {__index = act})
                table.insert(cachedPeriods, view)
            end
        end
        table.sort(cachedPeriods, function(a, b) return a.nId < b.nId end)
    end
    return cachedPeriods
end

local function offlineView(id)
    for _, act in ipairs(offlineActs() or {}) do
        if act.nId == id then return act end
    end
end

local function hasDefenseMap(conf)
    for _, id in ipairs(conf.tbLevelID or {conf.nLevelID}) do
        local level = DefendLogic.GetLevel(id)
        local path = level and level.sTaskPath:match('/Game/([^%.]+)%.')
        if not path then return false end
        if not UE4.UUMGLibrary.IsFileExist(path .. '.uasset') then
            -- Levels 33–36 spell DLC in the table and Dlc in the asset name.
            local indexed = path:gsub('Task_Defense_Level_DLC(3[3-6])$', 'Task_Defense_Level_Dlc%1')
            if indexed == path or not UE4.UUMGLibrary.IsFileExist(indexed .. '.uasset') then return false end
        end
    end
    local ui = conf.sUI and conf.sUI ~= '' and conf.sUI or 'DungeonsDefend'
    return DLC_Logic.HasOfflineUI(ui) and DLC_Logic.HasOfflineUI('Formation')
end

function DefendLogic.HasOfflineActs()
    for _, act in ipairs(offlineActs() or {}) do
        if hasDefenseMap(act) then return true end
    end
    return false
end

function DefendLogic.GetOpenConf()
    local acts = offlineActs()
    if acts then
        local id = me:GetAttribute(DefendLogic.GID, DefendLogic.ActId)
        -- The challenge hall needs a preview for the newly selected DLC. GetLevelConf
        -- still requires an exact match with the synchronized active ID.
        return offlineView(id) or acts[1]
    end"""


_PICK = """local pendingAct
EventSystem.On(Event.ConnectBreaken, function() pendingAct = nil end)
function DefendLogic.CheckOpenAct(back)
    FunctionRouter.CheckEx(FunctionType.Defend, function()
        local function request(_, row)
            if pendingAct then return end
            local id = row and row.id
            local act = id and offlineView(id)
            if id and (not act or not hasDefenseMap(act)) then return UI.ShowTip(Text('ui.TxtNotOpen')) end
            pendingAct = id or 0
            UI.ShowConnection()
            if act then
                me:CallGS('DefendLogic_CheckOpenAct', json.encode({nID = id, nDlcId = act.nDlcId}))
            else
                me:CallGS('DefendLogic_CheckOpenAct')
            end
        end
        local acts = offlineActs()
        if not acts then return request() end
        local rows = {}
        for i, act in ipairs(acts) do
            if hasDefenseMap(act) then
                local label = string.format('第 %d 场 · %d', i, act.nId)
                if act.nId == me:GetAttribute(DefendLogic.GID, DefendLogic.ActId) then
                    label = label .. (DefendLogic.IsInFight() and ' · 继续' or ' · 当前')
                end
                table.insert(rows, {label = label, short = string.format('第%d场·%d', i, act.nId), id = act.nId})
            end
        end
        if #rows == 0 then return UI.ShowTip(Text('ui.TxtNotOpen')) end
        if #rows == 1 then return request(1, rows[1]) end
        if type(back) == 'function' and UI.IsTop('Main') then
            return NativeSoloMenu.Choose('荣誉冲突', rows, request, back)
        end
        -- The home chooser requires Main on top. The themed and challenge pages
        -- use the same native Screen directly and cancel back to the current page.
        local rules, cond = {}, {tbSort = {0, false}}
        for i, row in ipairs(rows) do rules[i] = {row.short, i} end
        UI.Open('Screen', {tbSort = {rule = 1, sDesc = '荣誉冲突', tbRule = rules}}, cond, function()
            local row = rows[cond.tbSort[1]]
            if row then request(nil, row) else UI.ShowTip('请先选择场次') end
        end, function() end)
    end)
end

s2c.Register('DefendLogic_CheckOpenAct', function(reply)
    UI.CloseConnection()
    local wanted = pendingAct
    pendingAct = nil
    if not wanted then return end
    if reply and reply.nResumeId then
        local saved = DefendLogic.tbActConf[reply.nResumeId]
        if saved then
            return UI.ShowTip(string.format('请先返回第 %d 期，完成荣誉冲突活动 %d 的战斗', saved.nDlcId, saved.nId))
        end
    end
    if not reply or not reply.bOpen then return UI.ShowTip(Text('ui.TxtNotOpen')) end
    if wanted > 0 and (reply.nId ~= wanted or not offlineView(wanted)) then return end
    local id = me:GetAttribute(DefendLogic.GID, DefendLogic.ActId)
    if id ~= reply.nId then return end
    local conf = DefendLogic.GetOpenConf()
    if not conf or conf.nId ~= id then return end
    if wanted == 0 then conf.nBeginTime, conf.nEndTime = reply.nBeginTime, reply.nEndTime end
    Launch.SetType(LaunchType.DEFEND)
    DefendLogic.sUI = (conf.sUI and conf.sUI ~= '') and conf.sUI or 'DungeonsDefend'
    if DefendLogic.GetCurDiff() == 0 then
        UI.Open(DefendLogic.sDiffUI)
    elseif not UI.IsOpen(DefendLogic.sUI) then
        UI.Open(DefendLogic.sUI)
    end
end)

"""


def compose(name, text):
    if name == FILES[0]:
        text = once(text, 'function DefendLogic.GetOpenConf()', _VIEW)
        i = text.index('function DefendLogic.CheckOpenAct()')
        j = text.index('-- 根据期数获取开启时间', i)
        text = text[:i] + _PICK + text[j:]
        text = once(text, 'local tbConf = DefendLogic.tbActConf[nId]',
                    'local tbConf = offlineView(nId) or DefendLogic.tbActConf[nId]')
        text = once(text, 'table.insert(tbSpecialTime, tbConf)',
                    'table.insert(tbSpecialTime, offlineView(tbConf.nId) or tbConf)')
        text = once(text, 'local cmd = { nDiffId = nDiffID}',
                    'local cmd = {nID = DefendLogic.GetIDAndDiff(), nDiffId = nDiffID}')
        text = once(text, 'json.encode({tbIdList = tbIdList})',
                    'json.encode({nID = DefendLogic.GetIDAndDiff(), tbIdList = tbIdList})')
        text = once(text, "    DefendLogic.nSeed = tbRet.nSeed",
                    "    if not tbRet or not tbRet.nSeed then return UI.ShowTip(Text('ui.TxtNotOpen')) end\n    DefendLogic.nSeed = tbRet.nSeed")
        for key in ('CheckGetAward', 'CheckGetScoreAward'):
            start = 'function DefendLogic.' + key + '()'
            text = once(text, start, start + '\n    if offlineActs() and not offlineView(DefendLogic.GetIDAndDiff()) then return false end')
        return text
    if name == FILES[1]:
        text = once(text, '\n    if self.LBtnShop then ',
                    """
    -- Early periods have no BP, and some DlcInfo cells are labels rather than widgets.
    if DefendLogic.tbLevelAwardList[self.nId] then WidgetUtils.Visible(self.Score_btn)
    else WidgetUtils.Collapsed(self.Score_btn) end
    if self.defenseDlc ~= self.ActCfg.nDlcId then
        if self.LBtnShop then self.LBtnShop:RemoveFromParent() self.LBtnShop = nil end
        if self.LBtnMission then self.LBtnMission:RemoveFromParent() self.LBtnMission = nil end
        self.defenseDlc = self.ActCfg.nDlcId
    end
    local function widgetExists(index)
        local ref = self.ActCfg.tbDlcInfo[index]
        local path = type(ref) == 'string' and ref:match('^/Game/([^%.]+)%.')
        return path and UE4.UUMGLibrary.IsFileExist(path .. '.uasset')
    end
    if self.LBtnShop then """)
        for key, index in (('Shop', 1), ('Mission', 2)):
            cmd = '        self.LBtn' + key + ' = WidgetUtils.AddChildToPanel'
            text = once(text, '    else\n' + cmd, f'    elseif widgetExists({index}) then\n' + cmd)
        text = once(text, '        self.TowerInfo:Show(self.tbLevelConf)', """        self.TowerInfo:Show(self.tbLevelConf)
        if self.ActCfg.nLevelID or DefendLogic.IsInFight() then
            WidgetUtils.Collapsed(self.TowerInfo.BtnReset)
            WidgetUtils.Collapsed(self.TowerInfo.New)
        end""")
        return text
    raise KeyError(name)
