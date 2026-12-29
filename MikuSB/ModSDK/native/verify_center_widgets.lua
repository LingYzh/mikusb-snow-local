-- Offline engine fixture only. The native menu, center, history, search input,
-- UMG list/dialog and extension code come from the assembled client or SDK.
DLC_Logic.nGID, DLC_Logic.ActId = 15, 1
DLC_Logic.tbActivityConf = {
    [23] = {nId=23, sMainUI="Theme", nEnterStartTime=1, nCloseEndTime=10, tbShopId={123,124}},
    [4] = {nId=4, sMainUI="Missing", sOfflineMonth="2307", nEnterStartTime=1, nCloseEndTime=10, tbTryID={5}},
}
DLC_Logic.CheckShowPreview = no
DLC_Chapter = {tbChapter={}}
Localization.tbData["ui.TxtDLC12.BtnStory"] = "共用主题"
if not legacyMode then
    -- Two pages, including a title shared by 12 and 23, and a period
    -- available only through trials. IDs sort in descending order.
    for id = 1, 22 do
        DLC_Logic.tbActivityConf[id] = DLC_Logic.tbActivityConf[id] or {
            nId=id, sMainUI="Theme", nEnterStartTime=1, nCloseEndTime=10,
        }
    end
    Localization.tbData["ui.TxtDLC9.BtnStory"] = "逆风回声"
end
IsInTime = function(a, b) return a <= GetTime() and GetTime() < b end
UI.tbConfig.theme = {UIWidgetClass="/Game/Fixture.Theme"}
UI.tbConfig.activity = {UIWidgetClass="/Game/Fixture.Activity"}
UE4.UGameLibrary.SoftPathToString = function(path) return path end
UE4.UUMGLibrary.IsFileExist = yes
GachaTry = {GetConfig=yes}
Activity.IsOpen = yes
Activity.GetActivityConfig = function(id)
    return {nId=id, nHide=0, sTitleDes="mock.trial", sClass="gacha_try"}
end
local shop
ShopLogic = {
    HasOfflineDlcShop = function(conf) return conf.nId == me:GetAttribute(15, 1) end,
    OpenOfflineDlcShop = function(conf)
        assert(not shop, "重复进入活动商店")
        shop = conf.nId
    end,
}

-- Keep the game's widget and button dispatch. Record the actual children of
-- both UMG panels, including the lists added outside Screen.tbList.
local function recordPanel(panel)
    panel.children = {}
    function panel:ClearChildren() self.children = {} end
    function panel:AddChild(child)
        self.children[#self.children + 1] = child
        child.parent = self
    end
    panel.AddChildToWrapBox = panel.AddChild
    function panel:GetChildrenCount() return #self.children end
    function panel:GetChildAt(i) return self.children[i+1] end
    panel.ScrollToStart = nothing
end
local function manualText(self, value)
    self.value, self.manual = value, true
end
local function caption(control)
    -- Localized titles treat ordinary SetText input as a key. Also exercise
    -- a plain TextBlock on an older client without the literal setter.
    if not (legacyMode and mobile) then
        control.ManualSetText = manualText
        control.SetText = function(self, value) self.value = "ui." .. value end
    end
    control.GetText = function(self) return self.value end
end
local editPath = "/Game/UI/UMG/Edit/umg_edit.umg_edit_C"
local loadWidget, missingEdit = LoadWidget, false
UE4.UKismetSystemLibrary.MakeSoftClassPath = function(path) return path end
function LoadWidget(path)
    if path == editPath then return nativeLoadWidget(path) end
    local widget = loadWidget(path)
    if widget.SortList then
        recordPanel(widget.SortList)
        caption(widget.TxtLevelSelect)
    end
    return widget
end
local function textEvent()
    return {
        Add = function(self, owner, callback)
            assert(not self.callback, "重复绑定输入事件")
            self.owner, self.callback = owner, callback
        end,
        fire = function(self, ...)
            if self.callback then self.callback(self.owner, ...) end
        end,
    }
end
UI.tbConfig.screen.HideOnOpenOther = true
-- Exercise OpenByType's child override even if the Edit config says Top.
UI.tbConfig.edit = Copy(UI.tbConfig.messagebox)
UI.tbConfig.edit.UIWidgetClass = "edit"
Player.GetMaxNameNum = function() return 20 end
Cash = {}
local originalLoad = LoadUI
function LoadUI(name)
    if name == editPath then name = "edit" end
    if missingEdit and name == "edit" then return end
    if name == "screen" then
        local widget = originalLoad(name)
        recordPanel(widget.ScrollContent)
        widget.BtnOk.SetIsEnabled = function(self, value) self.enabled = value end
        return widget
    end
    if name ~= "edit" then return originalLoad(name) end
    local widget = setmetatable(originalLoad("messagebox"), {__index=Edit})
    fill(widget, "BtnCancel BtnConfirm Currency BG EditName Money EditSignature EditNameTxt TxtTitle")
    local box = widget.EditNameTxt
    box.OnTextChanged, box.OnTextCommitted = textEvent(), textEvent()
    box.parent = widget.EditName
    function box:RemoveFromParent() self.parent = nil end
    function box:SetHintText(hint) self.hint = hint end
    function box:SetMaxInputNum(n) self.limit = n end
    function box:SetFocus() self.focused = true end
    function box:GetText() return self.value end
    function box:SetText(value)
        self.value = value
        self.OnTextChanged:fire(value)
    end
    caption(widget.TxtTitle)
    if mobile then widget.BG.TxtPopupTips = ctrl() end
    caption(widget.BG.TxtPopupTips or widget.BG)
    widget.Money.Init = nothing
    return widget
end

-- A version without the public AddTab extension can still build its first
-- list internally. Hide the method only after native OnOpen has completed.
local open, duplicate = UI.Open, nil
function UI.Open(name, ...)
    if (name == "Screen" or name == "Edit" or name == "MessageBox") and UI.IsOpen(name) then
        -- Some adapters protect UI.Open with pcall. Keep the failure visible.
        duplicate = name
        error("重复打开 " .. name)
    end
    local widget = open(name, ...)
    if legacyMode and name == "Screen" and widget then widget.AddTab = false end
    return widget
end

-- The actual device-back function resolves the topmost dialog/child.
local clock = 0
UE4.UGameplayStatics.GetTimeSeconds = function() return clock end
me.IsLogined = yes
PreviewSkin = {CanEsc=yes}
DialogueMgr = {IsPlayingSequence=no}
Audio = {PlaySounds=nothing}
local function back(gamepad)
    clock = clock + 1
    local dispatch = gamepad and UI.GamepadDeviceBack or UI.OnDeviceBack
    assert(dispatch() == nil)
    frame()
end

local epoch = loginStart()
local main = UI.Open("Main")
local originalTooltip = main.BtnSurvey:GetToolTipText()
advertise(epoch, "x")
sync(15, 1, 23)
assert(NativeSoloMenu.Ready() and main.CanvasPanel_416.visible)
assert(main.BtnSurvey:GetToolTipText() == originalTooltip, "大厅入口覆盖了游戏的提示文字")
local expected, writes, houseLists = #sent, 0, 0
local function write() writes = writes + 1 end
me.SetAttribute = write
UE4.UUserSetting = {SetBool=write, SetInt=write, Save=write}

local function screen(expectedTitle)
    -- A failed custom list closes its shell before queuing the stock picker.
    if canvasFailure and not UI.IsOpen("Screen") then frame() end
    local widget = assert(UI.GetUI("Screen"), "未显示 " .. expectedTitle .. " " .. (tips[#tips] or ""))
    local list = widget.tbList[1].UI
    assert(list.TxtLevelSelect.value == expectedTitle, tostring(list.TxtLevelSelect.value))
    return list.tbList
end
local function home()
    local rows = screen("单机中心")
    assert(#rows == 4)
    for i, name in ipairs({"历期 DLC", "历期招募", "其他玩法", "模组"}) do
        assert(rows[i].text.value == name, rows[i].text.value)
    end
end
local function message(needle)
    local box = assert(UI.GetUI("MessageBox"), "未显示 " .. needle)
    assert(box.TxtMsg.value:find(needle, 1, true), box.TxtMsg.value)
    return box
end
local function answer(needle, accept)
    local box = message(needle)
    click(accept and box.BtnOk or box.BtnNo)
    frame()
end
local function unchanged()
    assert(not duplicate, "重复打开 " .. tostring(duplicate))
    assert(main.BtnSurvey:GetToolTipText() == originalTooltip, "重开后原生提示文字被覆盖")
    assert(#sent == expected + houseLists, "未经预期的请求或重复刷新")
    assert(writes == 0 and me:GetAttribute(15, 1) == 23)
    assert(#gain == 0)
end
-- The offline transport records even failed attempts. Only acknowledge a
-- single, explicitly requested read. Never permit select or confirm here.
local function houseQuery(number)
    assert(number == houseLists + 1 and #sent == expected + number, "基地查询次数异常")
    local request = lastSent()
    local body = request.body
    assert(request.api == "LocalSolo_Menu" and body.sAction == "list" and body.sTopic == "house")
    assert(body.nRequest == number and body.sSession == string.rep("x",32))
    for key in pairs(body) do
        assert(key == "nRequest" or key == "sSession" or key == "sAction" or key == "sTopic", key)
    end
    houseLists = number
    unchanged()
    return function(reply)
        s2c.Dispatch("LocalSolo_Menu",json.encode({
            sSession=body.sSession, nRequest=body.nRequest, tbReply=reply,
        }))
        frame()
        unchanged()
    end
end
local function relogin()
    epoch = loginStart(true)
    expected = expected + 1
    advertise(epoch, "x")
    frame()
end
local saved = saves
local function finish()
    unchanged()
    assert(not UI.IsOpen("Screen") and not UI.IsOpen("Edit") and not UI.IsOpen("MessageBox"))
    assert(not NativeSoloMenu.Ready() and saves == saved + 1)
    assert(houseLists == (canvasReplay and not canvasFailure and 11 or 0))
    results = {extraRequests=#sent-expected-houseLists, writes=writes, selected=me:GetAttribute(15, 1), shop=shop}
end

-- Exercise the search component independently of the production layout.
-- The real LoadWidget, Edit, Screen and WrapBox row scripts all run here.
local function verifySearchField()
    local shell = UI.Open("Screen", {tbSort={rule=1, tbRule={}}}, {tbSort={0,false}}, nothing, nothing)
    local owner = shell.tbList[1].UI.SortList
    local changes, submits, focus = {}, {}, 0
    shell.SetFocus = function() focus = focus + 1 end
    local function query(s) changes[#changes+1] = s end
    local function submit(s) submits[#submits+1] = s end
    missingEdit = true
    assert(not testSearchField(shell, "", query, submit))
    missingEdit = false

    local untouched = LoadWidget(editPath)
    local field = assert(testSearchField(shell, "初始", query, submit))
    local box, donor = field.widget, field.donor
    assert(box == donor.EditNameTxt and not box.parent and box.visible)
    assert(not donor.__bInit and not donor.pIndex and not donor.BtnConfirm.click and not UI.IsOpen("Edit"))
    assert(untouched ~= donor and untouched.EditNameTxt.parent == untouched.EditName)
    assert(not untouched.EditNameTxt.OnTextChanged.callback and not untouched.EditNameTxt.limit)
    owner:AddChildToWrapBox(box)
    assert(owner:GetChildAt(0) == box and UI.GetUI("Screen") == shell)
    assert(box:GetText() == "初始" and box.limit == 64 and box.bCanInputSpace and box.hint:find("期号"))
    assert(#changes == 0 and #submits == 0 and focus == 0 and not box.focused)
    box:SetText("第 ４ 期")
    assert(#changes == 1 and changes[1] == "第 ４ 期")
    for _, method in ipairs({0, 2, 3}) do box.OnTextCommitted:fire(box:GetText(), method) end
    assert(#submits == 0 and focus == 0)
    box.OnTextCommitted:fire(box:GetText(), 1)
    assert(#submits == 1 and submits[1] == "第 ４ 期" and focus == 1 and #changes == 1)
    assert(field.set("") and box:GetText() == "" and #changes == 1)

    local limit = string.rep("雪", 64)
    box:SetText(limit)
    assert(#changes == 2 and changes[2] == limit)
    for _, invalid in ipairs({limit.."风", "换\n行", "\0", "\226\128\168", "\237\160\128", "\255"}) do
        assert(not field.set(invalid))
        box:SetText(invalid)
        box.OnTextCommitted:fire(invalid, 1)
        assert(box:GetText() == limit and #changes == 2 and #submits == 1 and focus == 1)
    end
    assert(not box.focused)
    -- The dispatcher executes a Child's custom action, honors its veto and
    -- closes it with the default response. Immediate repeated back is ignored.
    local cleared = 0
    shell.CanEsc = function() return function() cleared = cleared + 1 end end
    back(true)
    UI.OnDeviceBack()
    assert(cleared == 1 and UI.GetUI("Screen") == shell)
    shell.CanEsc = no
    back()
    assert(UI.GetUI("Screen") == shell)
    shell.CanEsc = nil
    back(true)
    assert(not UI.IsOpen("Screen") and UI.GetTop() == main)
    box:SetText("过期")
    box.OnTextCommitted:fire("过期", 1)
    assert(#changes == 2 and #submits == 1 and focus == 1)
    unchanged()
end
verifySearchField()
if canvasReplay then canvasReplay.prepare(canvasFailure) end
if movieReplay then movieReplay.prepare() end

-- Settings closes normally, including the game's own one-time settings save.
local settings, items = activeSettings(main)
assert(#items == #settings.tbFun + 1 and title(items[#items]) == "单机中心")
assert(items[#items].BtnClick:GetToolTipText() == "original")
click(items[#items].BtnClick)
frame()
assert(not UI.IsOpen("SetUp") and saves == saved + 1)

local function closeToMain(overlay)
    -- Reactivating Main always refreshes the native questionnaire. Count
    -- this exact no-op separately from all progress/season mutations.
    local originalWrite, refreshes = me.SetAttribute, 0
    local groupId, subId = Questionnaire.GROUPID, Questionnaire.SUBID_CURRENT
    Questionnaire.GROUPID, Questionnaire.SUBID_CURRENT = 57, 0
    function me:SetAttribute(group, key, value)
        assert(group==57 and key==0 and value==0)
        refreshes = refreshes+1
    end
    UI.Close(overlay)
    frame()
    me.SetAttribute = originalWrite
    Questionnaire.GROUPID, Questionnaire.SUBID_CURRENT = groupId, subId
    assert(refreshes==1)
end
local function cover(screen)
    -- A stack load calls OnOpen again on every child, with no filter data.
    PreviewMain.HiddenCard, main.StopAnimation = nothing, nothing
    local overlay = UI.OpenByType("MessageBox",UE4.EUIType.Stack,"临时覆盖",nothing,nothing,false,true,nothing)
    assert(overlay and not screen:IsOpen())
    closeToMain(overlay)
    assert(UI.GetUI(screen.sName)==screen and screen:IsOpen())
end
if canvasReplay and not canvasFailure then
    canvasReplay.run({
        cover=cover, main=main, message=message, answer=answer, back=back, shop=function() return shop end,
        unchanged=unchanged, relogin=relogin, houseQuery=houseQuery, closeToMain=closeToMain,
    })
    if movieReplay then
        unchanged()
        assert(not UI.IsOpen("Screen") and not UI.IsOpen("Edit") and not UI.IsOpen("MessageBox"))
        results = {extraRequests=#sent-expected, writes=writes, selected=me:GetAttribute(15,1), shop=0}
        return
    end
    return finish()
end
cover(assert(UI.GetUI("Screen")))

if not legacyMode then
    local function center()
        local widget = assert(UI.GetUI("Screen"), "未显示单机中心 " .. (tips[#tips] or ""))
        assert(widget.visible and main:GetTopChild() == widget)
        if canvasFailure then canvasReplay.checkFallback(widget, epoch) end
        local lines = widget.ScrollContent.children
        assert(#lines == 4 or #lines == 5, "目录行数 " .. #lines)
        for _, line in ipairs(lines) do
            assert(line.nPage == 0 and #line.tbList == #line.SortList.children)
            assert(line.TxtLevelSelect.manual and utf8.len(line.TxtLevelSelect.value), "标题必须为完整的字面文本")
            for index, item in ipairs(line.tbList) do
                assert(item == line.SortList.children[index] and not item.Up.visible and not item.Down.visible)
                assert(item.text.value == item.untext.value and item.text.value == item.text_1.value)
            end
        end
        assert(lines[1].TxtLevelSelect.value == "单机中心")
        assert(#lines[1].tbList == 4 and #lines[3].tbList <= 12)
        return widget, lines
    end
    local function row(i)
        local _, lines = center()
        return lines[i].tbList
    end
    local function detail(needle)
        local _, lines = center()
        local summary = ""
        for i = 4, #lines do
            summary = summary .. lines[i].TxtLevelSelect.value
        end
        assert(summary:find(needle, 1, true), summary)
    end
    local function find(i, label)
        for _, item in ipairs(row(i)) do
            if item.text.value == label then return item end
        end
    end
    local function button(i, label)
        return assert(find(i, label), "第 " .. i .. " 行缺少 " .. label)
    end
    local function selected(i, label)
        local chosen = button(i, label)
        for _, item in ipairs(row(i)) do
            assert((item.nState ~= 0) == (item == chosen), "选中状态异常 " .. item.text.value)
            assert(item.UnCheck.visible == (item ~= chosen))
        end
    end
    local function tap(i, label)
        click(button(i, label).checked1)
        frame()
    end
    local function tools(labels)
        local names = {}
        for i, item in ipairs(row(2)) do names[i] = item.text.value end
        assert(table.concat(names, "/") == labels, table.concat(names, "/"))
    end
    local function accept()
        click(center().BtnOk)
        frame()
    end
    local function search(initial, value, cancel)
        tap(2, "搜索")
        local edit = assert(UI.GetUI("Edit"))
        local box = edit.EditNameTxt
        assert(edit.TxtTitle.value == "搜索" and (edit.BG.TxtPopupTips or edit.BG).value == "单机中心")
        assert(box.limit == 64 and box.bCanInputSpace and box.value == initial and box.hint:find("期号"))
        assert(main:GetTopChild() == edit and edit.nRuntimeOpenType == UE4.EUIType.Child)
        local calls, confirm = 0, edit.fConfirm
        edit.fConfirm = function(...)
            calls = calls + 1
            return confirm(...)
        end
        box:SetText(value)
        cover(edit)
        assert(edit.nType == 3 and edit.fConfirm and box:GetText()==value)
        if cancel == "esc" then back() else
            click(cancel and edit.BtnCancel or edit.BtnConfirm)
            frame()
        end
        assert(calls == (cancel and 0 or 2), "原生 Edit 回调次数 " .. calls)
        assert(not UI.IsOpen("Edit"))
        center()
    end
    local function openCenter()
        click(main.BtnSurvey)
        selected(1, "历期 DLC")
    end

    for i, label in ipairs({"历期 DLC", "历期招募", "其他玩法", "模组"}) do
        assert(row(1)[i].text.value == label)
    end
    local first = center()
    selected(1, "历期 DLC")
    selected(3, "第23期")
    detail("共用主题")
    detail("进入本期")
    assert(first.BtnOk.enabled)
    local _, lines = center()
    assert(lines[3].TxtLevelSelect.value:find("第 1 / 2 页", 1, true))
    tools("搜索/当前期/下一页/详情")
    assert(#row(3) == 12 and row(3)[12].text.value == "第12期")
    local stale = button(3, "第21期").checked1.click
    local oldTool = button(2, "下一页").checked1.click
    tap(3, "第22期")
    selected(3, "第22期")
    detail("切换并进入")
    assert(not UI.IsOpen("MessageBox"))
    tap(2, "下一页")
    assert(center() == first and #row(3) == 11 and row(3)[1].text.value == "第11期")
    assert(lines[3].TxtLevelSelect.value:find("第 2 / 2 页", 1, true))
    tools("搜索/当前期/上一页/详情")
    tap(3, "第9期")
    stale()
    oldTool()
    frame()
    selected(3, "第9期")
    detail("逆风回声")
    tap(2, "上一页")
    assert(#row(3) == 12)
    tap(2, "下一页")
    tap(2, "当前期")
    selected(3, "第23期")
    unchanged()

    search("", "共用主题")
    assert(#row(3) == 2 and row(3)[2].text.value == "第12期")
    tools("搜索/清空/当前期/详情")
    back(true)
    assert(center() == first and not find(2, "清空"))
    selected(3, "第23期")
    search("", "第 １ 期")
    assert(#row(3) == 1)
    selected(3, "第1期")
    tap(2, "当前期")
    assert(not find(2, "清空"))
    selected(3, "第23期")
    search("", "逆 风")
    assert(#row(3) == 1)
    selected(3, "第9期")
    search("逆 风", "第4期", true)
    selected(3, "第9期")
    search("逆 风", "第4期", "esc")
    selected(3, "第9期")
    search("逆 风", "不存在%[")
    assert(#row(3) == 0 and not find(2, "详情"))
    detail("没有匹配的结果")
    assert(first.BtnOk.enabled == false)
    -- Dispatch even a disabled button's queued event. It must have no route.
    accept()
    assert(not UI.IsOpen("MessageBox") and #row(3) == 0)
    tap(2, "清空")
    assert(#row(3) == 12 and first.BtnOk.enabled)
    search("", "第４期")
    assert(#row(3) == 1)
    selected(3, "第4期")
    detail("2023.07")
    detail("切换并进入")
    local behind = button(1, "历期招募").checked1.click
    tap(2, "详情")
    local box = message("2023.07")
    message("角色试用")
    message("确认后将切换并保存选期")
    behind()
    click(first.BtnOk)
    assert(UI.GetUI("Screen") == first and UI.GetUI("MessageBox") == box)
    click(box.SingleBtn.visible and box.BtnOK2 or box.BtnOk)
    frame()
    selected(3, "第4期")
    unchanged()
    accept()
    message("保存到本机账号")
    answer("第 4 期", false)
    selected(3, "第4期")
    assert(#row(3) == 1 and find(2, "清空"))
    detail("2023.07")
    unchanged()

    tap(1, "历期招募")
    selected(1, "历期招募")
    tools("搜索/详情")
    tap(2, "详情")
    message("当期、常驻与往期卡池")
    back(true)
    assert(not pools and not UI.IsOpen("MessageBox"))
    selected(3, "卡池目录")
    accept()
    assert(pools == 1 and not UI.IsOpen("Screen"))
    unchanged()

    openCenter()
    accept()
    local rows = screen("第 23 期 DLC")
    assert(rows[1].text.value == "活动主界面" and rows[2].text.value == "活动商店")
    pickReal(2)
    assert(shop == 23 and not UI.IsOpen("Screen"))
    unchanged()

    openCenter()
    tap(1, "其他玩法")
    selected(1, "其他玩法")
    tap(3, "恢复默认期")
    accept()
    answer("恢复默认期并保存", false)
    tap(1, "模组")
    assert(#row(3) == 1)
    detail("查看信息")
    tap(1, "其他玩法")
    search("", "历期速览")
    tap(3, "历期速览")
    accept()
    assert(#screen("历期速览") == 2)
    pickReal(nil, false)
    selected(1, "其他玩法")
    selected(3, "历期速览")
    search("历期速览", "经典菜单")
    tap(3, "经典菜单")
    accept()
    rows = screen("单机玩法 · 选择后点确定")
    assert(rows[3].text.value == "历期 DLC" and rows[4].text.value == "历期招募")
    pickReal(nil, false)
    unchanged()

    local periods = DLC_Logic.tbActivityConf
    DLC_Logic.tbActivityConf = {}
    openCenter()
    detail("暂无可见期次")
    assert(#row(3) == 0 and not center().BtnOk.enabled)
    tools("搜索")
    back()
    DLC_Logic.tbActivityConf = periods
    openCenter()
    back()
    assert(not UI.IsOpen("Screen"))
    openCenter()
    stale()
    selected(3, "第23期")
    click(center().BtnSubmit)
    frame()
    assert(not UI.IsOpen("Screen"))
    openCenter()
    search("", "4")
    accept()
    click(message("第 4 期").BtnOk)
    relogin()
    assert(not UI.IsOpen("Screen") and not UI.IsOpen("MessageBox"))
    openCenter()
    local old = button(1, "历期招募").checked1.click
    tap(2, "搜索")
    local oldEdit = assert(UI.GetUI("Edit"))
    NativeSoloMenu.Invalidate()
    oldEdit.fConfirm("4", oldEdit)
    old()
    frame()
    assert(pools == 1)
    finish()
    return
end

-- Old clients retain the original hierarchical picker and its details.
home()
pickReal(1)
local rows = screen("历期 DLC")
assert(#rows == 3 and rows[1].text.value == "搜索" and rows[2].text.value == "第23期")
pickReal(1)
local edit = assert(UI.GetUI("Edit"))
assert(edit.EditNameTxt.limit == 64)
edit.EditNameTxt:SetText("第４期")
click(edit.BtnConfirm)
frame()
rows = screen("历期 DLC")
assert(#rows == 3 and rows[2].text.value == "清空搜索" and rows[3].text.value == "第4期")
pickReal(3)
message("2023.07")
unchanged()
answer("角色试用", false)
pickReal(3)
answer("2023.07", true)
message("保存到本机账号")
unchanged()
answer("第 4 期", false)
rows = screen("历期 DLC")
assert(#rows == 3 and rows[2].text.value == "清空搜索" and rows[3].text.value == "第4期")
pickReal(2)
assert(screen("历期 DLC")[2].text.value == "第23期")
pickReal(nil, false)
home()
unchanged()

-- Only information is available from the read-only manager.
pickReal(4)
assert(#screen("模组")==2 and screen("模组")[2].text.value == "历期速览")
pickReal(2)
answer("其他玩法 › 历期速览", false)
pickReal(nil, false)
home()
-- Open the second, real Mod and return to its original catalog category.
pickReal(3)
rows = screen("其他玩法")
assert(rows[#rows-2].text.value == "历期速览")
pickReal(#rows-2)
answer("历期速览", true)
assert(#screen("历期速览") == 2)
pickReal(1)
assert(screen("有主题首页（1 期）")[1].text.value == "当前23期")
pickReal(1)
message("共用主题")
back()
screen("有主题首页（1 期）")
pickReal(nil, false)
screen("历期速览")
pickReal(nil, false)
screen("其他玩法")
pickReal(nil, false)
home()
pickReal(nil, false)
assert(not UI.IsOpen("Screen"))
unchanged()

-- Survey shortcut, current-period content picker and native shop hand-off.
click(main.BtnSurvey)
home()
pickReal(1)
pickReal(2)
message("共用主题")
unchanged()
answer("当前期", true)
rows = screen("第 23 期 DLC")
assert(rows[1].text.value == "活动主界面" and rows[2].text.value == "活动商店")
pickReal(2)
assert(shop == 23 and not UI.IsOpen("Screen"))
unchanged()

-- Recruitment is lazy. Visiting a category or dismissing a detail must never
-- start its native query. Confirming only hands off to the existing shortcut.
click(main.BtnSurvey)
pickReal(2)
assert(screen("历期招募")[2].text.value == "卡池目录")
pickReal(2)
answer("当期、常驻与往期卡池", false)
assert(not pools)
pickReal(2)
answer("当期、常驻与往期卡池", true)
assert(pools == 1 and not UI.IsOpen("Screen"))
unchanged()

click(main.BtnSurvey)
pickReal(3)
rows = screen("其他玩法")
assert(rows[2].text.value == "体力补给" and rows[#rows-3].text.value == "恢复默认期")
pickReal(2)
answer("体力补给", false)
unchanged()
pickReal(#rows-3)
answer("恢复默认期", true)
answer("恢复默认期并保存", false)
screen("其他玩法")
pickReal(nil, false)
home()
unchanged()

pickReal(3)
rows = screen("其他玩法")
assert(rows[#rows-1].text.value == "经典菜单")
pickReal(#rows-1)
answer("经典菜单", true)
rows = screen("单机玩法 · 选择后点确定")
assert(rows[3].text.value == "历期 DLC" and rows[4].text.value == "历期招募")
assert(rows[#rows].text.value == "单机中心")
pickReal(nil, false)
unchanged()

-- Queue an accepted switch, then relogin with the same uid and mock token.
-- Only the new login handshake may reach the transport.
click(main.BtnSurvey)
pickReal(1)
pickReal(3)
answer("2023.07", true)
click(message("保存到本机账号").BtnOk)
relogin()
assert(NativeSoloMenu.Ready() and not UI.IsOpen("Screen") and not UI.IsOpen("MessageBox"))
unchanged()
click(main.BtnSurvey)
home()
pickReal(nil, false, true)
NativeSoloMenu.Invalidate()
frame()
finish()
