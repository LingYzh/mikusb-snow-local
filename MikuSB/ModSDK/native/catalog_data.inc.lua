-- Group chapters once per visit. Only list chapters for which the history
-- picker can resolve at least one native story or formation page.
local function catalogChapters(seasons)
    local counts = {}
    for _, row in ipairs(seasons) do counts[row.id] = 0 end
    for _, chapter in pairs(DLC_Chapter and DLC_Chapter.tbChapter or {}) do
        local id = chapter.nDLCId
        if counts[id] then
            for _, level in ipairs(chapter.tbLevel or {}) do
                if offlineLevelUI(DLCLevel.Get(level)) then
                    counts[id] = counts[id] + 1
                    break
                end
            end
        end
    end
    return counts
end

local function catalogText(key)
    if type(key) ~= "string" or key == "" then return end
    local text = Text(key)
    if text and text ~= "" and text ~= key then return text end
end

-- These early story buttons predate the shared TxtDLC*.BtnStory convention.
local earlyTitle = {[1]="ui.TxtDLC1Name", [3]="ui.Dlc3MainBtn4"}

function DLC_Logic.GetOfflineModCatalog()
    local seasons = DLC_Logic.GetOfflineModActivities()
    local chapters = catalogChapters(seasons)
    local unlocked = FunctionRouter.IsOpenById(FunctionType.DLC)
    for _, row in ipairs(seasons) do
        local conf = DLC_Logic.tbActivityConf[row.id]
        row.name = catalogText(earlyTitle[row.id]) or row.name
        local parts = {row.hasMain and "有主题首页" or "无主题首页"}
        if chapters[row.id] > 0 then parts[#parts + 1] = chapters[row.id] .. " 个章节" end
        local trials = #offlineTrials(conf)
        if trials > 0 and DLC_Logic.HasOfflineUI("Activity") then
            parts[#parts + 1] = trials .. " 项角色试用"
        end
        -- Native shop tabs are resolved against the selected period only.
        if row.current and ShopLogic and ShopLogic.HasOfflineDlcShop and ShopLogic.HasOfflineDlcShop(conf) then
            parts[#parts + 1] = "活动商店"
        elseif not row.current and #(conf.tbShopId or {}) > 0 then
            parts[#parts + 1] = "已配置活动商店"
        end
        row.summary = table.concat(parts, " · ")
        if not unlocked then
            row.condition = "请先解锁 DLC 功能。"
        elseif row.current then
            row.condition = "可直接进入当前期。各项内容以游戏内解锁条件为准。"
        else
            row.condition = "确认后将切换并保存选期。各项内容以进入后实际开放情况为准。"
        end
    end
    return seasons
end

-- Details are resolved on demand inside the native host. Neither asset paths
-- nor the underlying game tables are part of the Mod's catalog snapshot.
local function positiveId(value)
    return type(value) == "number" and value > 0 and value % 1 == 0
end

-- First surviving chapter image in each period. DLC 3 has no surviving
-- level image, so use its own gallery entry 10073 (西瓜大战).
local periodCover = {
    [1]=1801013, [2]=1801015, [3]=3501048, [4]=1801016, [5]=1801019, [6]=1801022,
    [7]=1803048, [8]=1803056, [9]=1803062, [10]=1803082, [11]=1803086, [23]=1803089,
    [24]=1803093, [25]=1803099, [26]=1803105, [27]=1803111, [28]=1803116, [30]=1803124,
    [31]=1803134, [32]=1803138, [33]=1803142, [34]=1803146, [35]=1803156, [36]=1803161,
}
local originalPeriod = {[1801010]=1,[1801011]=1,[1801012]=1,[1803028]=2,[1803037]=3}

local function earlyIcon(id)
    return id and id >= 2400001 and id <= 2400004
end

local function installedPicture(id)
    if not (Resource and Resource.Get and UE4 and UE4.UUMGLibrary and UE4.UUMGLibrary.IsFileExist) then return end
    local path = Resource.Get(id)
    if type(path) ~= "string" then return end
    local asset, object = path:match("^/Game/(UI/Picture/[%w_/-]+)%.([%w_-]+)$")
    local name = asset and asset:match("([^/]+)$")
    if not name or asset:find("//",1,true) or name:lower() ~= object:lower() then return end
    -- These four localization wrappers exist, but their backing textures do
    -- not. Leave directly mapped replacements usable on other clients.
    if earlyIcon(id) and asset:find("^UI/Picture/Localization/") then return end
    if UE4.UUMGLibrary.IsFileExist(asset .. ".uasset") then return id end
end

-- Keep probes local to one chapter or detail request. Only the reader loads
-- textures. A missing file or unavailable resource service leaves text intact.
local function checkedPicture(id, checked)
    if not positiveId(id) then return end
    if checked[id] == nil then
        local ok, image = pcall(installedPicture, id)
        checked[id] = ok and image or false
    end
    return checked[id] or nil
end

offlineLevelPicture = function(cfg, period, checked)
    local picture = checkedPicture(cfg.nPictureLevel, checked)
    if picture then return picture end
    local origin = originalPeriod[cfg.nPictureLevel] or (positiveId(cfg.nDLCVersion) and cfg.nDLCVersion) or period
    if origin == 12 then origin = 23 end
    local cover = checkedPicture(periodCover[origin], checked)
    if cover then return cover, origin end
end

-- In these releases the level names contain only the difficulty.
local refreshTitle = {[1]="ui.TxtDLC1Refresh", [4]="ui.TxtDLC4.BtnRefresh"}

local function chapterDetails(lines, id, conf, chapters, checked)
    local picture
    local function consider(image)
        if not picture then picture = checkedPicture(image, checked) end
    end
    local function examples(names, count)
        if #names == 0 then return end
        local text = "「" .. table.concat(names, "」「") .. "」"
        lines[#lines+1] = text .. (count > #names and "等" or "")
    end
    -- ChapterLevel.Get initializes chapter conditions globally. The loaded
    -- level table already contains the title and art needed for this view.
    local mainId = conf.nUnlockChapter
    if positiveId(mainId) and Chapter and Chapter.GetChapterCfg and CHAPTER_LEVEL
        and ChapterLevel and ChapterLevel.tbLevel then
        local chapter = Chapter.GetChapterCfg(true, CHAPTER_LEVEL.EASY, mainId)
        local count, names = 0, {}
        for _, level in ipairs(chapter and chapter.tbLevel or {}) do
            local cfg = ChapterLevel.tbLevel[level]
            if cfg then
                count = count + 1
                if #names < 2 then names[#names+1] = catalogText(cfg.sFlag) or catalogText(cfg.sName) end
                consider(cfg.nPictureLevel)
            end
        end
        if count > 0 then
            lines[#lines+1] = string.format("独立主线　第 %d 章 · %d 项", mainId, count)
            chapters[#chapters+1] = lines[#lines]
            examples(names, count)
            if #names > 0 then chapters[#chapters+1] = lines[#lines] end
        end
    end
    if not (DLC_Chapter and DLC_Chapter.IsPlot and DLCLevel and DLCLevel.Get) then return picture end
    local ordered = {}
    for _, chapter in pairs(DLC_Chapter.tbChapter or {}) do
        if chapter.nDLCId == id and positiveId(chapter.nID) then ordered[#ordered+1] = chapter end
    end
    table.sort(ordered, function(a,b) return a.nID < b.nID end)
    for _, chapter in ipairs(ordered) do
        local story = chapter.nType == 1
        local count, names, former = 0, {}, nil
        for _, level in ipairs(chapter.tbLevel or {}) do
            local cfg = DLCLevel.Get(level)
            if offlineLevelUI(cfg) then
                count = count + 1
                -- A rerun can share a period with a new story. Its names use
                -- the original edition, but its artwork must not replace ours.
                local version = cfg.nDLCVersion
                if positiveId(version) and version ~= id and not (id == 23 and version == 12) then
                    former = version
                else
                    consider(cfg.nPictureLevel)
                end
                if story then
                    if #names < 2 then
                        local plot = cfg.nType == 2 or cfg.nType == 7
                        names[#names+1] = (plot and catalogText(cfg.sFlag)) or catalogText(cfg.sName)
                    end
                else
                    local name = catalogText(cfg.sName)
                    if name then names[#names == 0 and 1 or 2] = name end
                end
            end
        end
        if count > 0 then
            local category = story and "剧情" or "复刷"
            if former then category = category .. string.format("（第 %d 期复刻）", former) end
            lines[#lines+1] = string.format("第 %d 章　%s · %d %s", chapter.nID, category, count, story and "项" or "关")
            if story or #names < 2 then
                if story then chapters[#chapters+1] = lines[#lines] end
                examples(names, count)
                if story and #names > 0 then chapters[#chapters+1] = lines[#lines] end
            else
                local title = catalogText(refreshTitle[id])
                lines[#lines+1] = (title and title .. "　" or "") .. "「" .. names[1] .. "」至「" .. names[2] .. "」"
            end
        end
    end
    return picture
end

local function trialDetails(lines, conf)
    if not (Activity and Activity.GetActivityConfig and Activity.IsOpen and GachaTry and GachaTry.GetConfig)
        or not DLC_Logic.HasOfflineUI("Activity") then return end
    local trials = offlineTrials(conf)
    if #trials == 0 then return end
    local names = offlineTrialNames(trials)
    local roles = #names > 0 and table.concat(names, "、") .. " · " or ""
    lines[#lines+1] = "角色试用　" .. roles .. #trials .. " 项"
end

local earlyShop = {[1]="ui.TxtDLC1Shop", [2]="ui.TxtDLC2.Shop", [3]="ui.Dlc3MainBtn8", [7]="ui.TxtDLC7Shop"}

local function shopDetails(lines, id, conf)
    local tabs = conf.tbShopId or {}
    if #tabs == 0 then return end
    local title = catalogText(earlyShop[id] or string.format("ui.TxtDLC%d.BtnShop", id == 23 and 12 or id))
    local names, seen = {}, {}
    local shared
    for _, tabId in ipairs(tabs) do
        local tab = ShopLogic and ShopLogic.tbShopTabConf and ShopLogic.tbShopTabConf[tabId]
        if tab and tab.bDLCShop and (tab.nOnOff or 1) > 0 then
            local name = catalogText(tab.sGroupName) or catalogText(tab.sName)
            if name and not seen[name] then
                seen[name] = true
                names[#names+1] = name
            end
            -- Season 36 also links to both tabs of season 35.
            if id == 36 and tab.sJumpUI == "Dlc35Shop" then shared = "（含第 35 期）" end
        end
    end
    local groups = #names > 0 and table.concat(names, "、") or #tabs .. " 个分组"
    lines[#lines+1] = "活动商店　" .. (title and title .. " · " or "") .. groups .. (shared or "")
end

function DLC_Logic.GetOfflineModDetails(id)
    if not positiveId(id) then return end
    local conf = DLC_Logic.tbActivityConf and DLC_Logic.tbActivityConf[id]
    if not conf then return end
    -- The history picker also consults trial-only seasons. If those tables
    -- are still unavailable, keep the existing row rather than guessing access.
    local ok, seasons = pcall(DLC_Logic.GetOfflineSeasons)
    if not ok or not seasons then return end
    for _, season in ipairs(seasons) do
        if season.nId == id then
            local lines, chapters, checked = {}, {}, {}
            local picture = chapterDetails(lines, id, conf, chapters, checked)
            local icon = positiveId(conf.nIcon) and conf.nIcon or nil
            if earlyIcon(icon) then icon = checkedPicture(icon, checked) end
            -- An absent formation task can hide a valid image from the level
            -- picker. Its period cover remains usable independently.
            if not picture and not earlyIcon(icon) then picture = checkedPicture(periodCover[id], checked) end
            trialDetails(lines, conf)
            shopDetails(lines, id, conf)
            if #lines == 0 then lines[1] = season.hasMain and "可查看活动主题首页。" or "暂无活动详情。" end
            return {text=table.concat(lines,"\n"), chapters=table.concat(chapters,"\n"),
                picture=picture, icon=icon ~= picture and icon or nil}
        end
    end
end
