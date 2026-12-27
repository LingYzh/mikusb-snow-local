"""Patch the activity templates and preserve embedded sign reward feedback."""

import sys
from pathlib import Path

from build_offline_activity_script import encode_lua, replace_once


def write_script(text: str, output: Path) -> None:
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_bytes(encode_lua(text))
    print(f"encoded {output.name}")


def patch_sign(sign: str) -> str:
    sign = replace_once(
        sign,
        '--检查签到是否已经完成',
        '''function Sign.IsDayClaimed(id, day)
    local current = Sign.GetSginTag(id)
    return day < current or (day == current and Sign.GetSginDayStatus(id) ~= 1)
end

function Sign.GetNextRewardDay(id)
    local current = Sign.GetSginTag(id)
    return Sign.GetSginDayStatus(id) == 1 and current or current + 1
end

--检查签到是否已经完成''',
    )
    sign = replace_once(
        sign,
        "                param1 = tonumber(tbLine.Param1),",
        "                param1 = nActivityId ~= 69 and tonumber(tbLine.Param1) or nil,",
    )
    sign = replace_once(
        sign,
        '        UI.CloseConnection()\n'
        '        if not UI.IsOpen("SignDay") then\n            return\n        end',
        '        UI.CloseConnection()\n'
        '        local callback = Sign.DaySignCallBack\n'
        '        Sign.DaySignCallBack = nil\n'
        '        if tbParam and tbParam.bCapped then UI.ShowTip("部分签到材料已达持有上限，仅发放可收取的数量。") end\n'
        '        if callback then callback() end\n'
        '        if not UI.IsOpen("SignDay") then\n'
        '            Item.Gain(tbParam and tbParam.tbRewards)\n'
        '            return\n'
        '        end',
    )
    sign = replace_once(
        sign,
        '''        if Sign.DaySignCallBack then
            Sign.DaySignCallBack()
            Sign.DaySignCallBack = nil
        end

''',
        '',
    )
    sign = replace_once(
        sign,
        '''function Sign.GetCurCalendar()
    local now = GetTime()
    for _, info in pairs(Sign.tbCalendar) do
        if IsInTime(info.nStartTime, info.nEndTime, now) then
            return info\x20
        end
    end
end''',
        '''function Sign.GetCurCalendar()
    local now = GetTime()
    local latest
    for _, info in pairs(Sign.tbCalendar) do
        if IsInTime(info.nStartTime, info.nEndTime, now) then
            return info
        end
        if info.nEndTime <= now and (not latest or latest.nEndTime < info.nEndTime) then
            latest = info
        end
    end
    return latest
end''',
    )
    sign = replace_once(sign, 'Sign.ShortSignCallback = nil\nfunction Sign.Req_ShortSign',
                        'local shortSignCallbacks = {}\nfunction Sign.Req_ShortSign')
    sign = replace_once(sign, '    Sign.ShortSignCallback = InCallBack',
                        '    shortSignCallbacks[InParam.Id] = InCallBack')
    sign = replace_once(
        sign,
        '        if not UI.IsOpen(sUI) then\n            return\n        end\n\n'
        '        if Sign.ShortSignCallback then\n'
        '            Sign.ShortSignCallback(InParam)\n'
        '            Sign.ShortSignCallback = nil\n'
        '        end',
        '        local callback = shortSignCallbacks[nActivityId]\n'
        '        shortSignCallbacks[nActivityId] = nil\n'
        '        if callback and UI.IsOpen(sUI) then\n'
        '            callback(InParam)\n'
        '            return\n'
        '        end\n'
        '        local activityUI = UI.GetUI("Activity")\n'
        '        if UI.IsOpen("Activity") and activityUI then\n'
        '            activityUI:RefreshOfflineShortSign(nActivityId)\n'
        '        end\n'
        '        Item.Gain(InParam and InParam.tbRewards)',
    )
    return sign


def patch_sign_marks(week: str) -> str:
    week = replace_once(
        week,
        'bFinished   = Sign.GetSginTag(self.nActivityId) >= value.nDayId,',
        'bFinished   = Sign.IsDayClaimed(self.nActivityId, value.nDayId),',
    )
    return replace_once(week, 'bNext        = Sign.GetSginTag(self.nActivityId) + 1 == value.nDayId',
                        'bNext        = Sign.GetNextRewardDay(self.nActivityId) == value.nDayId')


def patch_week_sign(week: str) -> str:
    week = patch_sign_marks(week)
    week = replace_once(
        week,
        '    if self.ImgTitle and TitleId > 0 then\n'
        '        SetTexture(self.ImgTitle, Resource.Get(TitleId), false)\n'
        '    end',
        '    Activity.SetPageArt(self.ImgTitle, TitleId, false)\n'
        '    Activity.SetSignTitleFallback(self, self.nActivityId == 69 and tbConfig.sTitleDes or nil)',
    )
    week = replace_once(
        week,
        '    if self.ImgPic and ImgPicId > 0 then\n'
        '        SetTexture(self.ImgPic,Resource.Get(ImgPicId),false)\n'
        '    end',
        '    Activity.SetPageArt(self.ImgPic, ImgPicId, false)',
    )
    return replace_once(
        week,
        '    if Icon and Icon > 0 then\n        SetTexture(self.Pose, Icon)\n    end',
        '    Activity.SetPageArt(self.Pose, Icon, true)',
    )


def patch_invitation(invite: str) -> str:
    invite = replace_once(
        invite,
        '    if tbConfig.nImgPic and tbConfig.nImgPic > 0 then\n'
        '        SetTexture(self.Pose, tbConfig.nImgPic)\n'
        '    end',
        '''    local poseBox = self.Pose and self.Pose:GetParent()
    if poseBox and poseBox.SetStretch then
        poseBox:SetStretch(UE4.EStretch.ScaleToFit)
    end
    Activity.SetPageArt(self.Pose, tbConfig.nImgPic, true)''',
    )
    start = invite.index("function tbClass:UpdatePanelImg()")
    end = invite.index("\nend\n", start) + len("\nend")
    return invite[:start] + '''function tbClass:UpdatePanelImg()
    local config = Activity.GetActivityConfig(self.nActivityId)
    local art = self:GetImgConfig(self:GetItem1()) or {}
    if self.nActivityId == 97 then
        art = {
            BtnBg = 1602438,
            BtnBg2 = "/Game/UI/Picture/DLC10/pic_activity34_003.pic_activity34_003",
            NameBg = 1602440,
        }
    end

    local title = art.TitleImg ~= 0 and art.TitleImg or config.nTitle
    local button = art.BtnBg ~= 0 and art.BtnBg or 1602795
    local lockedButton = art.BtnBg2 ~= 0 and art.BtnBg2 or 1602794
    local name = art.NameBg ~= 0 and art.NameBg or 1602797
    local claimed = Activity.GetDiyData(self.nActivityId, self.ReceiveID) > 0
    local locked = self.ReceiveTime and GetTime() < self.ReceiveTime

    Activity.SetPageArt(self.ImgTitle, title, true)
    Activity.SetPageArt(self.ImgName, name, false)
    Activity.SetPageArt(self.Imglnvite, claimed and lockedButton or button, false)
    Activity.SetPageArt(self.Image_1, locked and lockedButton or button, false)
    self.TxtInvite:SetText(claimed and "TxtOnlineInvited" or "TxtDLC7.EventBtnInvite")
end''' + invite[end:]


def patch_activity_ui(activity: str) -> str:
    activity = replace_once(
        activity,
        '    if tbConfig.nBg then\n'
        '        self:ChangeBG(tbConfig.nBg)\n'
        '    elseif tbTemplate.nBg then\n'
        '        self:ChangeBG(tbTemplate.nBg)\n'
        '    end',
        '    local nBG = tbConfig.nBg\n'
        '    self:ChangeBG(nBG and nBG > 0 and nBG or tbTemplate.nBg)',
    )
    activity = replace_once(
        activity,
        '    if not nBG then return end\n'
        '    WidgetUtils.SelfHitTestInvisible(self.ImgBg)\n'
        '    AsynSetTexture(self.ImgBg, nBG)',
        '''    local path = nBG and nBG > 0 and Resource.Get(nBG) or nil
    if path == self.sOfflineBgPath then
        self:SetBgActive(true)
        return
    end
    self.sOfflineBgPath = path
    self.bOfflineBgReady = false
    self:SetBgActive(true)
    if not path then return end

    local request = (self.nOfflineBgRequest or 0) + 1
    self.nOfflineBgRequest = request
    local pathRef = UE4.UKismetSystemLibrary.MakeSoftObjectPath(path)
    UE4.UGameAssetManager.GameAsyncLoadAsset(pathRef, {self, function(owner, texture)
        if not IsValid(owner) or owner.nOfflineBgRequest ~= request or owner.sOfflineBgPath ~= path then
            return
        end
        owner.bOfflineBgReady = Activity.SetPageArtBrush(owner.ImgBg, texture, false)
        owner:SetBgActive(owner.bOfflineBgActive)
    end})''',
    )
    activity = replace_once(
        activity,
        '    WidgetUtils.SetCollapsedOrSelfHitTestInvisible(self.ImgBg, bActive)',
        '''    self.bOfflineBgActive = bActive
    self.ImgBg:SetVisibility(bActive and self.bOfflineBgReady
        and UE4.ESlateVisibility.SelfHitTestInvisible or UE4.ESlateVisibility.Collapsed)''',
    )
    return replace_once(
        activity,
        'function tbActivity:OnServerRefresh(nPos, bRefresh)',
        'function tbActivity:RefreshOfflineShortSign(nActivityId)\n'
        '    if Activity.OpenUI_Id ~= nActivityId or Sign.GetSginDayStatus(nActivityId) < 2 then return end\n'
        '    local widget = self.Switcher:GetActiveWidget()\n'
        '    if widget then\n'
        '        widget.isFirstOpen = false\n'
        '        widget.bReqDone = true\n'
        '    end\n'
        '    self:OnServerRefresh(nil, true)\n'
        'end\n\n'
        'function tbActivity:OnServerRefresh(nPos, bRefresh)',
    )


def patch_house_intro(page: str) -> str:
    page = replace_once(
        page,
        '        if self.sTransPos and self.nAreaId then',
        '        if self.bPhotoStudio then\n'
        '            HouseLogic.TransToPS(false)\n'
        '        elseif self.sTransPos and self.nAreaId then',
    )
    page = replace_once(
        page,
        '    self.sTransPos = tbActivityCfg.tbCustomData["TransPos"]',
        '    self.bPhotoStudio = tbActivityCfg.tbCustomData.PhotoStudio == true\n'
        '    self.sTransPos = tbActivityCfg.tbCustomData["TransPos"]',
    )
    return replace_once(
        page,
        '    local ui = UI.GetUI("Activity")',
        '''    self:SetPhotoStudioButton(self.bPhotoStudio)
    WidgetUtils.SetVisibleOrCollapsed(self.BtnGO, self.bPhotoStudio or (self.sTransPos and self.nAreaId))

    local ui = UI.GetUI("Activity")''',
    ).replace(
        'return tbClass',
        '''function tbClass:SetPhotoStudioButton(visible)
    local badge = self.PhotoStudioButton
    if not badge and visible and self.ImgGo then
        local canvas = self.ImgGo:GetParent()
        badge = NewObject(UE4.UBorder, self)
        local label = NewObject(UE4.UTextBlock, self)
        if not canvas or not badge or not label then return end

        badge:SetBrushColor(UE4.FLinearColor(0.35, 0.13, 0.20, 0.95))
        badge:SetHorizontalAlignment(UE4.EHorizontalAlignment.HAlign_Center)
        badge:SetVerticalAlignment(UE4.EVerticalAlignment.VAlign_Center)
        local font = self.TxtDetail and self.TxtDetail.ContentFont or label.Font
        font.Size = 27
        label:SetFont(font)
        label:SetText(Text("ui.TxtJump"))
        badge:SetContent(label)

        local slot = canvas:AddChildToCanvas(badge)
        local anchors = UE4.FAnchors()
        anchors.Minimum = UE4.FVector2D(0.5, 0.5)
        anchors.Maximum = anchors.Minimum
        slot:SetAnchors(anchors)
        slot:SetAlignment(UE4.FVector2D(0.5, 0.5))
        slot:SetSize(UE4.FVector2D(264, 70))
        self.PhotoStudioButton = badge
    end
    if visible then
        WidgetUtils.HitTestInvisible(badge)
    else
        WidgetUtils.Collapsed(badge, true)
    end
end

return tbClass''',
        1,
    )


def patch_quest_page(page: str) -> str:
    return replace_once(
        page,
        '        if tbConfig.tbCustomData1[1] and tonumber(tbConfig.tbCustomData1[1]) > 0 then',
        '        if (tonumber(tbConfig.tbCustomData1[1]) or 0) > 0 then',
    )


def patch_energy_logic(script: str) -> str:
    start = script.index('function EnergyExchange.GetEnergy()')
    end = script.index('function EnergyExchange.LoadConf()', start)
    return script[:start] + '''function EnergyExchange.GetEnergy(activityId)
    return Activity.GetDiyData(activityId, EnergyExchange.CostEnergy)
end

function EnergyExchange.GetAwardFlags(activityId)
    local raw = me:GetStrAttribute(EnergyExchange.StrTaskGroup, activityId)
    return raw and raw ~= "" and json.decode(raw) or {}
end

function EnergyExchange.CheckAward(nodeId, activityId, flags, energy)
    local node = EnergyExchange.tbAwardList[nodeId]
    if not node then return -2 end
    flags = flags or EnergyExchange.GetAwardFlags(activityId)
    energy = energy or EnergyExchange.GetEnergy(activityId)
    if flags[tostring(nodeId)] then return 2 end
    if energy < node.nCost then return -1 end
    if #node.tbPreID == 0 then return 1 end
    for _, id in ipairs(node.tbPreID) do
        if flags[tostring(id)] then return 1 end
    end
    return 0
end

function EnergyExchange.HaveAward(activityId)
    local flags = EnergyExchange.GetAwardFlags(activityId)
    local energy = EnergyExchange.GetEnergy(activityId)
    for nodeId in pairs(EnergyExchange.tbAwardList) do
        if EnergyExchange.CheckAward(nodeId, activityId, flags, energy) == 1 then
            return true
        end
    end
    return false
end

''' + script[end:]


def patch_energy_page(page: str) -> str:
    page = replace_once(
        page,
        '''    local TitleId = self.tbConfig.nTitle
    if self.ImgTitle and TitleId > 0 then
        SetTexture(self.ImgTitle, Resource.Get(TitleId), false)
    end''',
        '    Activity.SetPageArt(self.ImgTitle, self.tbConfig.nTitle, false)',
    )
    page = replace_once(
        page,
        '''    local BgId = self.tbConfig.nBg
    if self.ImgBG and BgId > 0 then
        SetTexture(self.ImgBG,Resource.Get(BgId),false)
    end''',
        '    Activity.SetPageArt(self.ImgBG, self.tbConfig.nBg, false)',
    )
    page = replace_once(
        page,
        '''        local nMax = self.tbConfig.tbCustomData[1]
        local nUsed = MultDrop.GetLastCount()
        self.TxtNum:SetText(tostring(EnergyExchange.GetEnergy()))''',
        '        self.TxtNum:SetText(tostring(EnergyExchange.GetEnergy(self.tbConfig.nId)))',
    )
    return replace_once(page, '{tbCol = tbCol, tbNextCol = tbNextCol}',
                        '{tbCol = tbCol, tbNextCol = tbNextCol, activityId = self.tbConfig.nId}')


def patch_energy_column(column: str) -> str:
    return replace_once(column, 'pWidget:Display(EnergyExchange.tbAwardList[self.Data.tbCol[nLine]])',
                        'pWidget:Display(EnergyExchange.tbAwardList[self.Data.tbCol[nLine]], self.Data.activityId)')


def patch_energy_node(node: str) -> str:
    node = node.replace('EnergyExchange.CheckAward(self.tbData.nID)',
                        'EnergyExchange.CheckAward(self.tbData.nID, self.nActivityId)')
    node = replace_once(node, '                local cfg = Activity.GetEnergyExchangeAct()\n', '')
    node = replace_once(node, '                    nId = cfg.nId,', '                    nId = self.nActivityId,')
    return replace_once(node, 'function tbClass:Display(tbData)\n    self.tbData = tbData',
                        'function tbClass:Display(tbData, activityId)\n    self.nActivityId = activityId\n    self.tbData = tbData')


def patch_new_task_page(page: str) -> str:
    return replace_once(
        page,
        '''function tbClass:OnOpen()
    local cfg,actId = SevenDay:GetNowOpenSevenDayCfg(SevenDay.ActTypeDef.GuideSevenDay)
    if cfg and actId then''',
        '''function tbClass:OnOpen(tbParam)
    local actId = type(tbParam) == "table" and tbParam.nActivityId
    local cfg = actId and SevenDay.tbConfig[actId]
    if not cfg then
        cfg, actId = SevenDay:GetNowOpenSevenDayCfg(SevenDay.ActTypeDef.GuideSevenDay)
    end
    if cfg and actId then''',
    )


def patch_calendar(calendar: str) -> str:
    return replace_once(
        calendar,
        '''    local now = GetTime()
    local _, nNowMonth, nNowDay = TimeStampToDate(now)''',
        '''    local now = GetTime()
    local bCurrent = IsInTime(tbConf.nStartTime, tbConf.nEndTime, now)
    WidgetUtils.SetCollapsedOrSelfHitTestInvisible(self.TodayPanel, bCurrent)
    WidgetUtils.SetCollapsedOrSelfHitTestInvisible(self.Line_Position, bCurrent)
    if not bCurrent then return end
    local _, nNowMonth, nNowDay = TimeStampToDate(now)''',
    )


def patch_month_sign(page: str) -> str:
    page = replace_once(page, 'bTag = (index < nSignDay) and 1 or 0,',
                        'bTag = Sign.IsDayClaimed(Id(), index) and 1 or 0,')
    return replace_once(
        page,
        '''        if self.bPopMain then
            tbParam.bGetAni = (index == nSignDay)
        else
            tbParam.bTag = (index <= nSignDay) and 1 or 0
        end''',
        '''        if self.bPopMain then
            tbParam.bGetAni = index == nSignDay and Sign.IsDayClaimed(Id(), index)
        end''',
    )


def patch_dorm_furniture_page(page: str) -> str:
    return replace_once(
        page,
        '''        if #tbInfo == 5 or (#tbInfo == 8 and tbInfo[6] < 0)  then
            SetTexture(self.ImgDormOng1,tbInfo[5])
        end
       \x20
        if #tbInfo == 6 or (#tbInfo == 8 and tbInfo[6] > 0) then
    \t   SetTexture(self.ImgDorm1,tbInfo[5])
    \t   SetTexture(self.ImgDorm2,tbInfo[6])
        end

        if #tbInfo == 8 then
           SetTexture(self.ImgTitle2,tbInfo[7])
           self.SeriesTypeOnOpen = tbInfo[8]
        end''',
        '''        local single = #tbInfo == 5 or (#tbInfo == 8 and tbInfo[6] < 0)
        local pair = #tbInfo == 6 or (#tbInfo == 8 and tbInfo[6] > 0)
        Activity.SetPageArt(self.ImgDormOng1, single and tbInfo[5], false)
        Activity.SetPageArt(self.ImgDorm1, pair and tbInfo[5], false)
        Activity.SetPageArt(self.ImgDorm2, pair and tbInfo[6], false)
        Activity.SetPageArt(self.ImgTitle2, #tbInfo == 8 and tbInfo[7], false)
        self.SeriesTypeOnOpen = #tbInfo == 8 and tbInfo[8] or 1''',
    )


def patch_limited_role(script: str) -> str:
    start = script.index('function LimitedRole.CanJoin(tbActivityConf)')
    end = script.index('-- 检测限时道具回收', start)
    return script[:start] + '''function LimitedRole.GetActivityConf(activityId)
    for _, config in pairs(LimitedRole.tbLimitRole) do
        if config.nActivityId == activityId then return config end
    end
end

function LimitedRole.CanJoin(activityConfig)
    if activityConfig and LimitedRole.GetActivityConf(activityConfig.nId) then return true end
    return false, {'ui.TxtNotOpen'}
end

''' + script[end:]


def patch_limited_role_page(page: str) -> str:
    return replace_once(
        page,
        '''function uw_activity_template36.OnOpen(self)
    if not self.tbConf then return end''',
        '''function uw_activity_template36.OnOpen(self, tbParam)
    if tbParam and tbParam.nActivityId then
        self.tbConf = LimitedRole.GetActivityConf(tbParam.nActivityId)
    end
    if not self.tbConf then return end''',
    )


def patch_selectable_reward(page: str) -> str:
    return replace_once(
        page,
        'function tbActiveContent12:DoShowItem(tbParam)\n',
        '''function tbActiveContent12:DoShowItem(tbParam)
    if tbParam and tbParam.tbActualRewards then
        Item.Gain(tbParam.tbActualRewards)
        self:ShowMain()
        return
    end
''',
    )


def patch_trial_page(page: str) -> str:
    page = replace_once(page, '    if self.ImgBg then SetTexture(self.ImgBg, tbTryGirl.nBg) end',
                        '    Activity.SetPageArt(self.ImgBg, tbTryGirl.nBg, false)')
    page = replace_once(page, '        WidgetUtils.SelfHitTestInvisible(self.ImgBg)\n        if tbTryGirl.sBgColor',
                        '        if tbTryGirl.sBgColor')
    page = replace_once(
        page,
        '''    if tbTryGirl.nPose > 0 then
        WidgetUtils.SelfHitTestInvisible(self.ImgRolePose)
        SetTexture(self.ImgRolePose, tbTryGirl.nPose, true)
        SetTexture(self.ImgSrRole, tbTryGirl.nPose, true)''',
        '''    Activity.SetPageArt(self.ImgRolePose, tbTryGirl.nPose, true)
    Activity.SetPageArt(self.ImgSrRole, tbTryGirl.nPose, true)
    if tbTryGirl.nPose > 0 then''',
    )
    page = replace_once(page, '''    else
        WidgetUtils.Collapsed(self.ImgRolePose)
    end

    WidgetUtils.SetVisibleOrCollapsed(self.BtnGacha''', '''    end

    WidgetUtils.SetVisibleOrCollapsed(self.BtnGacha''')
    page = replace_once(
        page,
        '''function tbClass:ShowSpine(bShow, path)
    local pCamera''',
        '''function tbClass:ShowSpine(bShow, path)
    local request = (self.nSpineRequest or 0) + 1
    self.nSpineRequest = request
    if self.ShowTimer then
        UE4.Timer.Cancel(self.ShowTimer)
        self.ShowTimer = nil
    end
    local pCamera''',
    )
    page = replace_once(
        page,
        '''                self.ShowTimer = nil
                pCamera = PreviewMain.GetCamera()
                local spine = UE4.UGameAssetManager.GameLoadAssetFormPath(ResourceAmend.AmendSpinePath(path))
                UE4.UGameLocalPlayer.SetAutoAdapteToScreen(false)''',
        '''                if not IsValid(self) or self.nSpineRequest ~= request or not self.bShowSpine then return false end
                self.ShowTimer = nil
                pCamera = PreviewMain.GetCamera()
                local spine = UE4.UGameAssetManager.GameLoadAssetFormPath(ResourceAmend.AmendSpinePath(path))
                if not IsValid(spine) then
                    self:ClearSpine()
                    return false
                end
                UE4.UGameLocalPlayer.SetAutoAdapteToScreen(false)''',
    )
    page = replace_once(
        page,
        '''                    uiActivity:SetBgActive(false)
                end
            end
            if bDelay then
                self.ShowTimer = UE4.Timer.NextFrame(function()
                    fDo()
                end)
            else
                fDo()
            end''',
        '''                    uiActivity:SetBgActive(false)
                end
                return true
            end
            if bDelay then
                self.ShowTimer = UE4.Timer.NextFrame(function()
                    fDo()
                end)
            else
                return fDo()
            end''',
    ).replace(
        '                fDoShowSpine(false)\n                uiActivity:PlayAnimationForward(uiActivity.spine_out)',
        '                if fDoShowSpine(false) then uiActivity:PlayAnimationForward(uiActivity.spine_out) end',
        1,
    )
    return replace_once(
        page,
        '''    self:ShowSpine(false)
    if self.ShowTimer then
        UE4.Timer.Cancel(self.ShowTimer)
        self.ShowTimer = nil
    end''',
        '    self:ShowSpine(false)',
    )


def activity_adapters():
    return {
        "Activity/Sign.lua": patch_sign,
        "Activity/EnergyExchange.lua": patch_energy_logic,
        "Activity/LimitedRole.lua": patch_limited_role,
        "UMG/ActivitySign14/umg_weeksign1.lua": patch_sign_marks,
        "UMG/ActivitySign14/umg_weeksign2.lua": patch_sign_marks,
        "UMG/ActivitySign14/umg_weeksign3.lua": patch_sign_marks,
        "UMG/ActivitySign14/umg_weeksign4.lua": patch_week_sign,
        "UMG/ActivitySign14/umg_weeksign5.lua": patch_week_sign,
        "UMG/ActivitySign14/umg_weeksign6.lua": patch_sign_marks,
        "UMG/Activitydate/Widgets/uw_activity_calendar.lua": patch_calendar,
        "UMG/Activitydate/Widgets/uw_activitydate.lua": patch_month_sign,
        "UMG/Activitydate/umg_activitydate.lua": patch_month_sign,
        "UMG/Activity/Widgets/uw_activity_template15.lua": patch_dorm_furniture_page,
        "UMG/Activity/Widgets/uw_activity_template18.lua": patch_energy_page,
        "UMG/Activity/Widgets/uw_activity_template18_item1.lua": patch_energy_column,
        "UMG/Activity/Widgets/uw_activity_template18_item2.lua": patch_energy_node,
        "UMG/Activity/Widgets/uw_activity_template36.lua": patch_limited_role_page,
        "UMG/Activity/Widgets/uw_activity_template09.lua": patch_trial_page,
        "UMG/Activity/Widgets/uw_activity_template12.lua": patch_selectable_reward,
        "UMG/Activity/Widgets/uw_activity_template23.lua": patch_invitation,
        "UMG/Activity/Widgets/uw_activity_template30.lua": patch_house_intro,
        "UMG/Activity/Widgets/uw_activity_template02.lua": patch_quest_page,
        "UMG/Activity/umg_activity.lua": patch_activity_ui,
        "UMG/NewTask/Widgets/uw_activity_newtask.lua": patch_new_task_page,
    }


def main(source: Path, output: Path) -> None:
    for path, patch in activity_adapters().items():
        write_script(patch((source / path).read_text(encoding="utf-8-sig")), output / path)


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit("usage: build_offline_sign_scripts.py source-script-dir output-script-dir")
    main(*(Path(arg) for arg in sys.argv[1:]))
