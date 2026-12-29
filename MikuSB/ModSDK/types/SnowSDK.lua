---@meta

---入口用 `---@type SnowSDK` 标注 `local SDK = ...`。无需加载此文件。
---@class SnowSDK
---@field version '0.6.0' SDK 版本，与扩展版本独立。
---@field apiVersion 1 清单 api 所需的接口版本。
---@field Mod SnowModAPI 注册扩展。
---@field UI SnowUI 菜单、列表、详情与提示，需要 ui.menu。
---@field Game SnowGame 按需读取游戏数据。
---@field Log SnowLog 记录扩展日志。

---@class SnowModIdentity
---@field id string 扩展 ID。
---@field name string 显示名。
---@field version string 扩展版本。

---@class SnowModAPI
---@field canManage fun(): boolean 仅内置单机中心可管理本机安装的扩展。
---@field openManager fun() 仅内置单机中心的目录选择回调可调用。
---@field register fun(identity?: SnowModIdentity): SnowMod 在入口顶层调用一次。默认读取清单，显式传入的三个字段必须与清单一致。
---@field getMenus fun(): SnowRegisteredMenu[] 获取本会话中其他可用扩展的菜单副本。需要 ui.catalog。

---@class SnowMenuPresentation
---@field placement? 'dlc'|'recruit'|'tools'|'tab' 在单机中心归入历期 DLC、历期招募、其他玩法或自定义分类。默认 tools。
---@field tab? string 自定义分类名，最多 7 字。同名归为一栏。填写时可省略 placement。
---@field direct? boolean 此自定义分类只有一个入口时，点击栏目直接打开它。多个入口时显示列表。
---@field shortcut? 'riki' 在图鉴首页提供片库入口。需要 ui.catalog 和 game.movies。
---@field order? integer 扩展入口顺序，-999 至 999，默认 0。越小越靠前，同值按注册顺序。
---@field subtitle? string 入口副标题，单行，最多 128 字。
---@field detail? string 功能说明，最多 2048 字，可换行。
---@field keywords? string 额外搜索词，单行，最多 896 字。自动加入模组 ID 和名称。
---@field action? string 操作按钮文字，单行，最多 16 字，建议 8 字以内。

---@class SnowRegisteredMenu : SnowMenuPresentation
---@field modId string 所属 Mod 的清单 ID。
---@field name string 所属 Mod 的显示名。
---@field version string 所属 Mod 的版本。
---@field id string 入口 ID。
---@field title string 入口名称。
---@field short? string 紧凑按钮名称。

---@class SnowMod : SnowModIdentity
---@field onReady fun(self: SnowMod, fn: fun()) 必须用 mod:onReady(fn) 注册一次。宿主初始化当前会话时调用 fn。
---@field onUnload fun(self: SnowMod, fn: fun()) 可用 mod:onUnload(fn) 注册一次，在会话结束时清理状态。

---@class SnowMenu : SnowMenuPresentation
---@field id? string 本扩展内唯一，默认 main，格式同扩展 ID。
---@field title string 入口标题，单行，最多 128 个码点。
---@field short? string 紧凑按钮文字，单行，最多 7 个码点。
---@field onClick fun() 选中入口后调用，可打开列表或详情。

---@class SnowListRow
---@field label string 选中行时显示的标题，单行，最多 128 个码点。
---@field short? string 紧凑按钮文字，单行，最多 7 个码点。
---@field detail? string 未传 onPick 时必填。允许换行，最多 2048 个码点。

---@class SnowDetailRow : SnowListRow
---@field detail string 确认后自动展示的正文，允许换行，最多 2048 个码点。

---@class SnowCatalogRow : SnowDetailRow
---@field movie? string 通过本次 getMovies 获取的影片编号，供原生片库显示。
---@field subtitle? string 副标题，最多 128 个码点。
---@field keywords? string 额外搜索词，最多 1024 个码点。
---@field current? boolean 标示当前选择。
---@field action string 明确操作的按钮名，最多 16 个码点。

---@class SnowCatalogGroup<T>
---@field label string 分类标题，最多 24 个码点。
---@field short? string 侧栏和紧凑按钮标题，最多 7 个码点。
---@field empty? string 无可见项目时的提示，最多 128 个码点。
---@field rows T[] 可为空的连续数组。

---@class SnowUI
---@field addMenu fun(menu: SnowMenu) 只在 onReady 内注册菜单入口。
---@field showDetail fun(title: string, text: string) 打开详情。单行标题最多 128 个码点，正文最多 2048 个码点，可换行。
---@field notify fun(text: string) 显示一条单行提示，最多 256 个码点，不增加页面。
---@field openMenu fun(modId: string, menuId: string) 在选择回调里打开其他已注册扩展，返回时恢复原目录。需要 ui.catalog。
local UI = {}

---在 onClick 或 onPick 中显示列表。省略 onPick 时，每行必须有 detail。
---行可以附带自定义字段。宿主负责返回上页。
---@generic Row: SnowListRow
---@param title string 单行标题，最多 128 个码点。
---@param rows Row[] 连续数组，保留作者提供的顺序。
---@param onPick fun(row: Row, index: integer) 确认后回传所选行及从 1 开始的下标。
---@overload fun(title: string, rows: SnowDetailRow[])
function UI.showList(title, rows, onPick) end

---显示可搜索的分组目录。只在按下行操作时调用 onPick，两个下标均从 1 开始。
---@generic Row: SnowCatalogRow
---@param title string 页面标题，最多 128 个码点。
---@param groups SnowCatalogGroup<Row>[] 至少提供一个分类。
---@param onPick fun(row: Row, index: integer, group: integer) 回传原始行、行号和分类号。
function UI.showCatalog(title, groups, onPick) end

---@class SnowActivity
---@field id integer 正整数期号，可能跳号。
---@field name string 本地化名称，缺名时为「第 N 期」。
---@field hasMain boolean 是否有主题首页。
---@field current boolean 是否为当前选中的期次。

---@class SnowCatalogActivity : SnowActivity
---@field summary? string 已配置或可见的活动内容摘要。
---@field condition? string 进入或切换前应了解的条件。

---@class SnowDestination
---@field id string 本机宿主提供的入口标识。
---@field label string 菜单标题。

---@class SnowMovie
---@field id string 片库编号，原样保留空格，不是文件路径。
---@field kind 'role'|'weapon'|'scene' 角色、武器或剧情过场。
---@field name string 卡池对象或影片的显示名。
---@field pool? string 招募名称，剧情过场无此字段。
---@field poolId? integer 对应的一个本地卡池编号。
---@field collection? 'story'|'event'|'boss' 过场所属分类。
---@field seconds? number 过场的实际秒数。
---@field caption? string 过场简介。
---@field keywords? string 过场检索别名。
---@field sound? 'timeline'|'embedded'|'both'|'unconfirmed' 过场声音来源，实机播放效果取决于本地资源。
---@field version 'main'|'alternate' 主版本或另版。
---@field pair? string 可对照的另一版本编号。
---@field source? 'mapped'|'extra'|'cutscene'|'declared'|'single' 版本依据，见 Movies.md。

---@class SnowGame
---@field getMovies fun(scope?: 'pool'|'scene'|'all'): SnowMovie[] 需要 game.movies。默认为 pool，兼容既有模组。
---@field playMovie fun(id: string) 需要 game.movies。仅在用户选中后打开片库播放器，返回时保留当前位置。
---@field getActivities fun(): SnowActivity[] 只在 onClick 或 onPick 中调用。需要 game.activities，返回按宿主顺序排列的独立副本。
---@field getCatalog fun(): SnowCatalogActivity[] 需要 game.catalog。读取当前可见期次、内容摘要和进入条件。
---@field getDestinations fun(): SnowDestination[] 需要 game.navigation。获取本次可用的原生入口。
---@field navigate fun(key: string, id?: integer) 仅在 onPick 中移交给本机入口。season 需要正整数期号，其他入口不传期号。需要 game.navigation。

---@class SnowLog
---@field info fun(text: string) 普通信息，每条最多保留 2048 个码点。
---@field warn fun(text: string) 警告信息，每条最多保留 2048 个码点。
---@field error fun(text: string) 错误日志。要中止当前调用，应使用 Lua 的 error。
