---@type SnowSDK
local SDK = ...
local gallery = SDK.Mod.register()

local function openLibrary()
    local roles, weapons, versions = {}, {}, {}
    local cuts = {story={},event={},boss={},alternates={}}
    for _, movie in ipairs(SDK.Game.getMovies("all")) do
        local alternate = movie.version == "alternate"
        local marked = movie.source == "mapped" or movie.source == "declared"
        local version = alternate and (marked and "和谐版" or "另版") or "主版本"
        local row = {movie=movie.id, action="播放 CG"}
        local target
        if movie.kind == "scene" then
            local duration = math.floor(movie.seconds + .5)
            local clock = string.format("%d:%02d",duration//60,duration%60)
            row.label = movie.name
            row.subtitle = movie.caption .. "　·　" .. clock .. (movie.pair and "　·　" .. version or "")
            row.keywords = movie.keywords .. " " .. version .. " " .. movie.id
            local sound = movie.sound == "unconfirmed" and "尚未确认配音，可能无声。"
                or movie.sound == "embedded" and "使用影片内的声音。"
                or "声音由本机剧情音效提供。"
            row.detail = sound .. "点击全屏放大，按 Esc 或点击画面恢复。"
                .. (movie.pair and "\n可在播放器切换版本。每次切换均从片头播放。" or "")
                .. "\n本地独立点播，不进入战斗或推进剧情。"
            target = alternate and movie.pair and cuts.alternates or cuts[movie.collection]
        else
            local name = movie.name:gsub(" · ", "·")
            row.label = name
            row.subtitle = movie.pool .. "　·　" .. (movie.kind == "role" and "角色影片" or "武器影片") .. "　·　" .. version
            row.keywords = movie.pool .. " " .. name:gsub("·", "") .. " " .. movie.id .. " " .. version
            row.detail = "播放本机完整影片。可在播放器里切换上一部或下一部，返回片库会保留搜索和选择。"
            if movie.pair then
                row.detail = marked and "本机资源修正表记录了和谐版。可在播放器切换并从头对照。"
                    or "本机有同名另版文件，版本表未标明差异。可在播放器中切换对照。"
            end
            target = movie.kind == "role" and roles or weapons
            if alternate and movie.pair then target = versions end
        end
        target[#target+1] = row
    end
    SDK.UI.showCatalog(gallery.name, {
        {label="角色影片", rows=roles, empty="本机暂无可用角色影片"},
        {label="武器影片", rows=weapons, empty="本机暂无可用武器影片"},
        {label="版本对照", rows=versions, empty="本机暂无可对照的另版"},
        {label="主线过场", rows=cuts.story, empty="本机暂无主线过场"},
        {label="活动过场", rows=cuts.event, empty="本机暂无活动过场"},
        {label="首领过场", rows=cuts.boss, empty="本机暂无首领过场"},
        {label="过场另版", rows=cuts.alternates, empty="本机暂无可对照的过场另版"},
    }, function(row)
        SDK.Game.playMovie(row.movie)
    end)
end

gallery:onReady(function()
    SDK.UI.addMenu({
        title=gallery.name, tab=gallery.name, direct=true, shortcut="riki", action="打开片库",
        subtitle="角色与武器影片 · 剧情过场 · 版本对照",
        detail="按片名、角色或武器搜索，独立点播不会发起招募。可全屏播放或切换版本。",
        keywords="角色 武器 重播 影片 主线 活动 过场 版本 CG 鉴赏",
        onClick=openLibrary,
    })
end)
