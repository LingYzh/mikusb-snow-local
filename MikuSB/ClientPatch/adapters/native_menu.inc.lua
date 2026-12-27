-- Reuse the game's single-select Screen and MessageBox.
NativeSoloMenu = NativeSoloMenu or {}
local menu = NativeSoloMenu
local login, serial, owner, token, pending = 0, 0

function menu.Ready()
    return token ~= nil and me and not Login.bOffLine and me:Id() == owner
end

local function atHome()
    return menu.Ready() and not (FunctionShield and FunctionShield.bEnable)
        and Map.GetCurrentID() == 2 and UI.IsTop("Main") and not GuideLogic.IsGuiding()
end

local function hasSurvey()
    return Questionnaire and (Questionnaire.CurID or 0) > 0 and Questionnaire.tbConfig
        and Questionnaire.tbConfig[Questionnaire.CurID]
        and not (Player and Player.tbSetting and Player.tbSetting.Questionnaire == 1)
end

function menu.Invalidate()
    login = login + 1
    local advertised = token ~= nil
    token, owner, pending = nil, nil, nil
    if IBLogic and IBLogic.SetLocalMall then IBLogic.SetLocalMall(false) end
    if not advertised then return end
    local main = UI.GetUI("Main")
    if not main or not IsValid(main) then return end
    if menu.ClearShortcut then menu.ClearShortcut(main) end
    if main.CanvasPanel_416 and not hasSurvey() then
        WidgetUtils.Collapsed(main.CanvasPanel_416)
    end
end

-- A top-level reconnect dialog need not change the active stack or me:Id().
EventSystem.On(Event.Kickout, menu.Invalidate)
EventSystem.On(Event.ConnectBreaken, menu.Invalidate)
EventSystem.On(Event.ReloginFail, menu.Invalidate)
EventSystem.On(Event.LoginFail, menu.Invalidate)

function menu.BeginLogin()
    menu.Invalidate()
    owner = me and me:Id()
    return login
end

function menu.ShowButton(main)
    if not menu.Ready() or not main or not main.BtnSurvey or not main.CanvasPanel_416 then return end
    if FunctionShield and FunctionShield.bEnable then return end
    WidgetUtils.SelfHitTestInvisible(main.CanvasPanel_416)
    if main.Red and not hasSurvey() then WidgetUtils.Collapsed(main.Red) end
    if menu.DrawShortcut then menu.DrawShortcut(main) end
    return true
end

function menu.Advertised(data)
    if token or not owner or data.nLocalMenuLogin ~= login or type(data.sLocalMenu) ~= "string"
        or #data.sLocalMenu ~= 32 or not me or Login.bOffLine or me:Id() ~= owner then return end
    token = data.sLocalMenu
    if IBLogic and IBLogic.SetLocalMall then IBLogic.SetLocalMall(true) end
    menu.ShowButton(UI.GetUI("Main"))
end

-- A closing screen can run its callback before the next UI is active. Never
-- carry an old callback into the next login (including the same player's reconnect).
local function later(f)
    if not f then return end
    local session, epoch = token, login
    UE4.Timer.NextFrame(function()
        if token == session and login == epoch and atHome() then f() end
    end)
end

-- Reuse the settings list's own item template. Never change its selected tab,
-- setting data or index order. Only the Main button opens SetUp as a direct child.
function menu.AttachSettings(settings)
    if not atHome() or settings.bFromPause
        or settings.sFromUI or not FunctionRouter.IsOpenById(FunctionType.Setting) then return end
    local main = UI.GetUI("Main")
    if not main or not main.pIndex or settings.pParentIndex ~= main.pIndex then return end
    local session, epoch, closing = token, login, false
    local function open()
        if closing or session ~= token or login ~= epoch or not atHome() or UI.GetUI("SetUp") ~= settings then return end
        closing = true
        UI.Close(settings, function()
            if session ~= token or login ~= epoch then return end
            later(function()
                if UI.GetUI("Main") == main and not UI.IsOpen("SetUp") then menu.Open() end
            end)
        end)
    end
    local row = {tbData = {sName = "单机玩法"}, bSelect = false, fClick = open}
    settings.ListSystem:AddItem(settings.ListFactory:Create(row))
end

-- The optional SDK owns exactly one Screen while handing a page to its
-- successor. Foreign filters and the unmodified single-row picker stay modal.
function menu.ScreenBusy()
    return UI.IsOpen("Screen") and not (menu.CanSwap and menu.CanSwap())
end

local function prompt(text, ok, back, yes, no)
    if UI.IsOpen("MessageBox") then return end
    if menu.CanSwap and menu.CanSwap() then menu.CloseModCatalog() end
    local session, epoch, handled = token, login, false
    local function finish(f)
        if handled or token ~= session or login ~= epoch then return end
        handled = true
        later(f)
    end
    UI.Open("MessageBox", text, function() finish(ok) end, function() finish(back) end,
        false, true, function() finish(back) end, yes or "确定", no or "返回")
end

-- Localized header widgets treat SetText as a lookup key. A rendered caption
-- must use the literal setter. Plain TextBlocks only have SetText.
local function setLiteral(widget, text)
    if widget.ManualSetText then widget:ManualSetText(text)
    else widget:SetText(text) end
end

function menu.Choose(title, rows, onPick, onBack)
    if not atHome() or pending or UI.IsOpen("Screen") or UI.IsOpen("MessageBox") then return end
    if not rows or #rows == 0 then return UI.ShowTip("暂无可选择的项目。") end
    local buttons = {}
    for i, row in ipairs(rows) do
        local label = row.short or row.label
        if utf8.len(label) > 7 then label = i .. " " .. label:sub(1, utf8.offset(label, 5) - 1) .. "…" end
        buttons[i] = {label, i}
    end
    -- A non-nil rule hides sort arrows. Page zero retains native single selection.
    local grid = {tbSort = {rule = 1, sDesc = title, tbRule = buttons}}
    local selection = {tbSort = {0, false}}
    local session, epoch = token, login
    local function done(accepted)
        if token ~= session or login ~= epoch then return end
        later(function()
            if not accepted then
                if onBack then onBack() end
                return
            end
            local index = selection.tbSort[1]
            if not rows[index] then
                UI.ShowTip("请先选择一项，再点确定。")
                return menu.Choose(title, rows, onPick, onBack)
            end
            onPick(index, rows[index])
        end)
    end
    local screen = UI.Open("Screen", grid, selection, function() done(true) end, function() done(false) end)
    if not screen then return UI.ShowTip("选项列表暂时无法打开，请稍后再试。") end
    -- A stack reactivation has no filter parameters. Keep this instance's
    -- initialized lists and callbacks instead of rerunning the stock OnOpen.
    function screen:OnOpen() end
    -- Only override this new list's delegate. Existing filters and sort screens are untouched.
    local list = grid.tbSort.UI
    if list and list.TxtLevelSelect then
        setLiteral(list.TxtLevelSelect, title)
        list.ParentUI = { OnTabClick = function(_, page, state, data)
            screen:OnTabClick(page, state, data)
            if rows[data.idx] then setLiteral(list.TxtLevelSelect, rows[data.idx].label) end
        end }
    end
    return screen
end

local inspect, send
local function refresh(topic)
    return function() inspect(topic) end
end

local function report(topic, text, again, action)
    again, action = again or refresh(topic), action or "刷新状态"
    if menu.ShowReport and menu.ShowReport(topic.label,text,again,action) then return end
    prompt(text, again, menu.Open, action, "返回菜单")
end

local function showList(topic, reply)
    local rows = {{label = "查看进度", summary = true}}
    for i, row in ipairs(reply.tbRows or {}) do
        row.index = i
        if topic.id == "meal" or topic.id == "house" then
            row.short = row.label .. " " .. (row.detail:match("^[^ ]+") or "")
        end
        rows[#rows + 1] = row
    end
    if #rows == 1 then
        return report(topic, reply.sMessage)
    end
    menu.Choose(topic.label .. " · 选择后点确定", rows, function(_, row)
        if row.summary then
            report(topic, reply.sMessage, function() showList(topic, reply) end, "返回列表")
        else
            send(topic, {sAction = "select", sOffer = reply.sOffer, nChoice = row.index})
        end
    end, menu.Open)
end

local function deliver(request, reply)
    if token ~= request.session or not atHome() then return end
    local topic = request.topic
    if not reply or type(reply.sMessage) ~= "string" then
        return report(topic, "回执无效，请刷新状态后再试。")
    end
    if reply.sKind == "expired" then
        menu.Invalidate()
        return UI.ShowTip(reply.sMessage)
    end
    if reply.sKind == "list" then return showList(topic, reply) end
    if reply.sKind == "confirm" then
        return prompt(reply.sMessage, function()
            send(topic, {sAction = "confirm", sOffer = reply.sOffer})
        end, refresh(topic), reply.bDebit and "确认扣款" or "确定", "取消")
    end
    -- A successful boss invitation has its own original formation confirmation.
    if UI.IsOpen("MessageBox") then return end
    report(topic, reply.sMessage)
end

local function finishRequest(request, reply)
    if pending ~= request then return end
    pending = nil
    local resume = request.resume
    request.resume = nil
    if resume then return resume(deliver, request, reply) end
    return deliver(request, reply)
end

send = function(topic, args)
    if not atHome() or pending then return end
    serial = serial + 1
    args.nRequest, args.sSession = serial, token
    local request = {topic = topic, serial = serial, session = token}
    pending = request
    UE4.Timer.Add(8, function()
        finishRequest(request, {sMessage="未收到回执，请刷新状态核对结果。不会自动重复领取或扣款。"})
    end)
    me:CallGS("LocalSolo_Menu", json.encode(args))
end

inspect = function(topic)
    send(topic, {sAction = "list", sTopic = topic.id})
end

s2c.Register("LocalSolo_Menu", function(data)
    local request = pending
    if not request or not data or data.nRequest ~= request.serial or data.sSession ~= request.session then return end
    finishRequest(request, data.tbReply)
end)

function menu.Open()
    if not atHome() then return UI.ShowTip("请在登录完成后回到主界面，结束引导再试。") end
    if pending then return UI.ShowTip("正在查询单机玩法，请稍候。") end
    local rows = {
        {id = "meal", label = "体力补给"}, {id = "house", label = "基地总览"},
        {id = "pass", label = "通行证"}, {id = "resign", label = "补签"},
        {id = "wish", label = "星愿"}, {id = "board", label = "棋盘任务"},
        {id = "boss", label = "世界首领"}, {id = "dark", label = "暗区"},
        {id = "records", label = "战绩里程"}, {id = "survey", label = "本机问卷"},
        {id = "inbox", label = "反馈记录"}
    }
    local featured = 3
    if DLC_Logic and DLC_Logic.OpenOfflineHistory then
        table.insert(rows, featured, {label = "历期 DLC", open = DLC_Logic.OpenOfflineHistory})
        featured = featured + 1
    end
    if Gacha and Gacha.OpenOfflinePools then
        table.insert(rows, featured, {label = "历期招募", open = function()
            if not FunctionRouter.IsOpenById(FunctionType.Welfare) then
                return FunctionRouter.GoTo(FunctionType.Welfare)
            end
            Gacha.OpenOfflinePools()
        end})
    end
    if hasSurvey() then
        local question = Questionnaire.CurID
        rows[#rows + 1] = {label = "原问卷", open = function()
            if hasSurvey() and Questionnaire.CurID == question then
                Questionnaire.OpenQuestionnaire()
                Questionnaire.Clicking()
                UI.Call2("Main", "QuestionaireRed")
            end
        end}
    end
    menu.Choose("单机玩法 · 选择后点确定", rows, function(_, row)
        if row.open then row.open() else inspect(row) end
    end)
end
