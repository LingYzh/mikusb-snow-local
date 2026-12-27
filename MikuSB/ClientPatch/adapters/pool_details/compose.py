"""Incremental adapters for the merged card and recruitment scripts."""
ROLE = "UMG/Role/RoleCard.lua"
SCREEN = "UMG/Gacha/umg_gacha.lua"
CATALOG = "Gacha/Gacha.lua"
RECORDS = "UMG/GachaInfo/Widgets/uw_gacha_info_record.lua"
DROP = "Item/DropWay/DropWayRegister.lua"
TRIALS = ("UMG/Activity/Widgets/uw_activity_template09.lua", "UMG/Activitytry/umg_activitytrydlc.lua")
FILES = (ROLE, SCREEN, CATALOG, RECORDS, DROP, *TRIALS)


def replace(path, text, old, new):
    if text.count(old) != 1:
        raise ValueError(f"{path} must follow the existing card and recruitment adapters")
    return text.replace(old, new)


def compose(path, text):
    if path == ROLE:
        old = """    local cfg = Gacha.GetCfg(nGachaId)
    if cfg and cfg:IsOpen() then return nGachaId end"""
        new = """    local cfg = Gacha.GetCfg(nGachaId)
    if not cfg or not cfg:IsOpen() then return end
    -- A direct banner's featured card must match the locked character.
    local function matches(card)
        return card and card[1] == g and card[2] == d and card[3] == p and card[4] == l
    end
    local featured = cfg.tbResourceInfo and cfg.tbResourceInfo[9]
    if cfg.tbPickUp or not featured or matches(featured) then return nGachaId end
    for id, candidate in pairs(Gacha.tbGacha) do
        if candidate.nType == cfg.nType and candidate.nProtectTag == cfg.nProtectTag
            and not candidate.tbPickUp and candidate.tbResourceInfo
            and matches(candidate.tbResourceInfo[9]) and candidate:IsOpen() then
            return id
        end
    end"""
    elif path == SCREEN:
        text = replace(path, text, "function tbClass:OnOpen(nId, options)\n    local requested = nId",
                       """function tbClass:OnOpen(nId, options)
    local requested = type(options) == "table" and options.nLocalTrialPool or nId""")
        old = "        if selected ~= self.nId or not self:IsOpen() then return end"
        new = """        if selected ~= self.nId or UI.GetUI('Gacha') ~= self then return end
        -- A stacked GachaTap disables its parent while the result still offers another draw.
        if not self:IsOpen() and not UI.IsOpen('GachaTap') then return end"""
    elif path == CATALOG:
        anchor = '        settingsKey="MikuSB.Gacha.Last." .. tostring(me:Id())}'
        text = replace(path, text, anchor, "        bLocalRecords=reply.bLocalRecords == true,\n" + anchor)
        old = "function Gacha.ExpectLocalPick(cmd)"
        new = """-- A locked selection can exclude the previewed character. Keep the original
-- pool for legacy servers and use an available direct child only in the local catalogue.
function Gacha.OpenTrialPool(girl)
    local params, card = girl.tbUIParam, girl.tbGDPL
    local cfg = Gacha.GetCfg(params[2])
    if cfg and cfg.tbPickUp and (cfg.nType == 4 or cfg.nType == 6) then
        local primary = cfg:GetCurrentPickUp()
        local _, reserve = Gacha.DecodePickUp(cfg:GetPickUp())
        if primary ~= 0 then
            for _, row in ipairs(cfg.tbPickUp) do
                if row[1] ~= primary and row[1] ~= reserve and CompareList(row[2], card) then
                    return FunctionRouter.GoTo(params[1], params[2], {nLocalTrialPool=row[1]})
                end
            end
        end
    end
    return FunctionRouter.GoTo(table.unpack(params))
end

-- Only the negotiated local server knows the persistent draw journal.
local nextRecordRequest, pendingRecords = 0, nil

function Gacha.CancelLocalRecords(widget)
    if pendingRecords and (not widget or pendingRecords.widget == widget) then
        UE4.Timer.Cancel(pendingRecords.timer)
        pendingRecords = nil
    end
end

local function finishLocalRecords(reply)
    local request = pendingRecords
    if not request or (reply and (reply.nLocalRequest ~= request.serial
        or reply.nGachaId ~= request.id)) then return end
    if reply then UE4.Timer.Cancel(request.timer) end
    pendingRecords = nil
    if request.view == Gacha.localView and request.view.uid == me:Id()
        and request.owner == UI.GetUI("GachaInfo") and IsValid(request.widget) then
        request.widget:OnLocalRecords(reply)
    end
end

function Gacha.RequestLocalRecords(widget, id)
    Gacha.CancelLocalRecords()
    if not Gacha.localView.bLocalRecords then
        UI.ShowTip("当前本机服务暂不支持查询招募记录。")
        return
    end
    nextRecordRequest = nextRecordRequest + 1
    local request = {serial=nextRecordRequest, id=id, view=Gacha.localView,
        owner=UI.GetUI("GachaInfo"), widget=widget}
    pendingRecords = request
    request.timer = UE4.Timer.Add(3, function()
        if pendingRecords == request then finishLocalRecords() end
    end)
    me:CallGS("LocalGacha_Records", json.encode({nGachaId=id, nLocalRequest=request.serial}))
end

s2c.Register("LocalGacha_Records", finishLocalRecords)

""" + old
    elif path == RECORDS:
        text = replace(path, text, "        if UI.IsOpen('GachaInfo') then",
                       "        if not self.bLocalRecords and UI.IsOpen('GachaInfo') then")
        text = replace(path, text, "function tbClass:OnDestruct()\n",
                       "function tbClass:OnDestruct()\n    Gacha.CancelLocalRecords(self)\n")
        old = "function tbClass:OnActive(nId)\n"
        new = """function tbClass:OnLocalRecords(reply)
    self.tbRecive = reply and not reply.sErr and reply.tbRecords or {}
    self:FinishRecive()
    if not reply or reply.sErr then
        UI.ShowTip(reply and reply.sErr or "本机招募记录读取超时，请重新打开记录页。")
    end
end

function tbClass:OnActive(nId)
    self.bLocalRecords = Gacha.LocalFree(nId)
    if self.bLocalRecords then
        -- Leave navigation available while the query is in flight.
        self.tbRecive = {}
        self:FinishRecive()
        Gacha.RequestLocalRecords(self, nId)
        return
    end
"""
    elif path == DROP:
        old = """                    if gdpl[1] == g and gdpl[2] == d and gdpl[3] == p and gdpl[4] == l then
                        return true"""
        new = """                    if gdpl[1] == g and gdpl[2] == d and gdpl[3] == p and gdpl[4] == l then
                        -- Type 6 has a display pool. Only its selectable child actually drops items.
                        if cfg.nType == 6 and cfg.tbPickUp then
                            local current = cfg:GetCurrentPickUp()
                            for _, row in ipairs(cfg.tbPickUp) do
                                local child = Gacha.GetCfg(row[1])
                                if child and (current == 0 or current == row[1])
                                    and self:CheckPool(child, g, d, p, l) then return true end
                            end
                            return false
                        end
                        return true"""
    elif path in TRIALS:
        old = "            if fun then fun(table.unpack(self.tbTryGirl.tbUIParam)) end"
        new = """            if fun == FunctionRouter.GoTo and self.tbTryGirl.tbUIParam[1] == FunctionType.Welfare then
                return Gacha.OpenTrialPool(self.tbTryGirl)
            end
""" + old
    else:
        return text
    return replace(path, text, old, new)
