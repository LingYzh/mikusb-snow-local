-- Optional QA only. UI, events, player attributes and transport are provided
-- by the existing offline review harness. All period data below is synthetic.
DLC_Logic.nGID, DLC_Logic.ActId = 15, 1
DLC_Logic.tbActivityConf = {
    [23] = {sMainUI="Theme", nEnterStartTime=1, nCloseEndTime=10},
    [4] = {sMainUI="Missing", sOfflineMonth="2307", tbTryID={5}, nEnterStartTime=1, nCloseEndTime=10},
}
Localization.tbData["ui.TxtDLC12.BtnStory"] = "共用主题"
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

local epoch = loginStart()
local main = UI.Open("Main")
local originalTooltip = main.BtnSurvey:GetToolTipText()
advertise(epoch, "x")
assert(main.BtnSurvey:GetToolTipText() == originalTooltip, "经典入口覆盖了游戏的提示文字")
local count = #sent
sync(15, 1, 23)

local function screen(expected)
    local list = assert(UI.GetUI("Screen")).tbList[1].UI
    assert(list.TxtLevelSelect.value == expected, list.TxtLevelSelect.value)
    return list.tbList
end

local solo = "单机玩法 · 选择后点确定"
local function openMods(viaSettings)
    if viaSettings then
        local _, items = activeSettings(main)
        assert(title(items[#items]) == "单机玩法")
        assert(items[#items].BtnClick:GetToolTipText() == "original")
        click(items[#items].BtnClick)
        frame()
    else
        click(main.BtnSurvey)
    end
    local rows = screen(solo)
    assert(#rows == 14 and rows[3].text.value == "历期 DLC" and rows[4].text.value == "历期招募")
    assert(rows[#rows].text.value == "扩展功能")
    pickReal(#rows)
    rows = screen("扩展功能")
    assert(#rows == 2 and rows[1].text.value == "历期速览" and rows[2].text.value == "你好，单机玩法")
end

openMods(true)
pickReal(1)
local groups = screen("历期速览")
assert(#groups == 2 and groups[1].text.value == "有主题首页" and groups[2].text.value == "无主题首页")
pickReal(1)
assert(screen("有主题首页（1 期）")[1].text.value == "当前23期")
pickReal(1)
local box = assert(UI.GetUI("MessageBox"))
assert(box.TxtMsg.value:find("共用主题") and box.TxtMsg.value:find("当前选中：是"))
click(box.BtnOk)
frame()
screen("有主题首页（1 期）")
pickReal(nil, false)
pickReal(2)
screen("无主题首页（1 期）")
pickReal(1)
box = assert(UI.GetUI("MessageBox"))
assert(box.TxtMsg.value:find("2023.07", 1, true))
click(box.BtnNo)
frame()
screen("无主题首页（1 期）")
pickReal(nil, false)
pickReal(nil, false)
screen("扩展功能")
pickReal(nil, false)
screen(solo)
pickReal(nil, false)

openMods(false)
pickReal(2)
box = assert(UI.GetUI("MessageBox"))
assert(box.TxtMsg.value:find("这是我的第一个菜单扩展。"))
box:DoEsc()
frame()
screen("扩展功能")
pickReal(nil, false, true)
NativeSoloMenu.Invalidate()
frame()
assert(not UI.IsOpen("Screen"))
assert(main.BtnSurvey:GetToolTipText() == originalTooltip)
results = {extraRequests=#sent-count, selected=me:GetAttribute(15, 1)}
