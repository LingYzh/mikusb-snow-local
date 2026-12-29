# Lua 扩展 API · v0.6.0

SDK 用 Lua 5.3 编写。0.6.0 保留 API 1，支持[可搜索目录、跨模组入口和本机导航](#可搜索的分类目录)。旧版只用菜单和活动快照的 Mod 仍能加载。下面的命令都在 `ModSDK` 目录运行，环境准备见 [README](../README.md)。

## 从一个入口开始

可以用 `python modsdk.py new my_menu --id local.my_menu --name "我的菜单"` 创建新工程，工具会一并生成编辑器配置。要从分组列表开始，在命令后加 `--template season_browser`。目标目录必须尚未创建。

手动编写时，只需把以下两个 UTF-8 文件放在同一目录。复制 [hello 示例](../examples/hello/) 时先换成自己的 `id` 和 `name`，脚本会从清单取显示名。

**manifest.json**

```json
{
  "id": "example.hello",
  "name": "你好，单机玩法",
  "version": "1.0.0",
  "api": 1,
  "entry": "main.lua",
  "capabilities": ["ui.menu"]
}
```

**main.lua**

```lua
---@type SnowSDK
local SDK = ...
local mod = SDK.Mod.register()

mod:onReady(function()
    SDK.UI.addMenu({
        title = mod.name,
        onClick = function()
            SDK.UI.showDetail(mod.name, "这是我的第一个菜单扩展。")
        end,
    })
end)
```

宿主把 SDK 作为第一个参数交给入口。保留开头的类型注解和 `local SDK = ...`，用下面的命令检查并打开详情。调试自己的项目时，把 `examples/hello` 换成清单所在目录。

```powershell
python modsdk.py check examples/hello
python modsdk.py debug examples/hello --steps "1,back,quit"
```

## 编辑器补全与清单提示

在 VS Code 启用 [Lua 扩展](https://marketplace.visualstudio.com/items?itemName=sumneko.lua)（`sumneko.lua`），然后按项目选择打开方式。

- **浏览 SDK 示例**时打开 [ModSDK.code-workspace](../ModSDK.code-workspace)，即可使用 Lua 补全和清单提示。只打开 `ModSDK` 文件夹时，根目录的 [.luarc.json](../.luarc.json) 仍会加载 [SnowSDK 类型定义](../types/SnowSDK.lua)。
- **开发自己的扩展**时直接打开 `new` 创建的新目录。`.luarc.json` 指向本机的类型目录，`.vscode/settings.json` 中的 `json.schemas` 指向本机的[清单格式](../schema/manifest.schema.json)。两份配置都只写入新项目。
- **使用 Neovim 等编辑器**时启用 [LuaLS](https://luals.github.io/wiki/configuration/)，让语言服务器以包含 `.luarc.json` 的目录为工作区。

在示例中输入 `SDK.UI.` 后按 Ctrl+Space，应能看到 `addMenu`、`showList`、`showDetail` 和 `notify`。在 `mod:` 后可补全两个生命周期方法。类型文件仅供编辑器使用，运行时无需导入。

### 手动配置或移动 SDK 后修复路径

在项目根目录的 `.luarc.json` 中将 `runtime.version` 设为 `"Lua 5.3"`，将 `workspace.library` 设为实际类型目录的路径数组，例如 `["D:/Tools/ModSDK/types"]`。

在 VS Code 工作区的 [JSON Schema 设置](https://code.visualstudio.com/docs/languages/json#_mapping-to-a-schema-in-the-workspace) 中更新 `json.schemas`。以下配置适用于直接打开 `ModSDK` 目录的情况。独立项目请把 `url` 改成清单格式文件的实际 URI，例如 `file:///D:/Tools/ModSDK/schema/manifest.schema.json`。将这些键合并到项目的 `.vscode/settings.json`，不要向清单添加 `$schema`。

```json
{
  "json.schemas": [
    {
      "fileMatch": ["**/manifest.json"],
      "url": "./schema/manifest.schema.json"
    }
  ]
}
```

编辑器能提示字段拼写和类型。用 `check` 验证入口是否存在、扩展 ID 是否冲突、Lua 语法能否编译，再用 `debug` 验证回调行为。

## 清单

只允许以下六个字段，全部必填。一个清单加载一个 Lua 入口。多个扩展按命令行中指定的目录顺序加载。

| 字段 | 要求 |
| --- | --- |
| `id` | 全局唯一，1–64 个字符。以小写英文字母开头，后接小写英文字母或数字，段间可用单个 `.`、`_` 或 `-`。例如 `author.seasons_2`。 |
| `name` | 单行显示名，1–48 个 Unicode 码点。首尾不能有空白，禁止控制字符及行、段分隔符。 |
| `version` | 扩展自己的版本号，三段十进制数字，如 `0.2.10`。单段只有 `0` 可以零开头。 |
| `api` | 整数 `1`，与 `SDK.apiVersion` 对应。`SDK.version` 是 SDK 的发布版本 `"0.6.0"`。 |
| `entry` | 清单目录下的相对路径，最多 160 个字符，以小写 `.lua` 结尾。除扩展名外，各段只用英文字母、数字、`_`、`-`，目录用 `/` 分隔，如 `src/menu.lua`。 |
| `capabilities` | 不重复的字符串数组。必须声明 `ui.menu`，其余按需声明 `game.activities`、`ui.catalog`、`game.catalog`、`game.navigation`、`game.movies` 和 `game.poolMovies`。 |

检查时会拒绝未知能力。运行时，宿主仅加载所需能力都可用的扩展。漏写 `game.activities` 就调用 `getActivities()` 会在调用处报错。

## 从注册到卸载

| 时机 | 可以做什么 |
| --- | --- |
| 入口顶层 | 用 `local mod = SDK.Mod.register()` 注册一次。读取 `mod.id`、`mod.name`、`mod.version`，声明下面两个回调。 |
| `mod:onReady(fn)` | 必填，注册一次。当前会话首次打开菜单时，宿主调用无参数的 `fn`，在这里用 `SDK.UI.addMenu` 注册至少一个入口。 |
| `onClick()`、`onPick(row, index)` | 响应一次选择，按需取数据，打开列表或详情。返回上页由宿主处理。 |
| `mod:onUnload(fn)` | 可选，最多注册一次。会话结束时，宿主调用无参数的 `fn`。在这里清理本会话的临时状态。 |

`SDK.Mod.register()` 默认读取清单。也可传入 `SDK.Mod.register({ id = "example.hello", name = "你好，单机玩法", version = "1.0.0" })`，三个值必须与清单一致。注册方法用点号，`mod:onReady` 和 `mod:onUnload` 用冒号。

如果入口或 `onReady` 抛出错误，宿主会记录错误并跳过这个扩展，其余扩展仍可使用。点击或选择回调抛错时，宿主提示错误并恢复当前页。重登会重新初始化，离线调试时可用 `reset` 模拟这个过程。

## 菜单与页面

只有 `onClick` 和 `onPick` 能打开页面或显示提示。一次回调最多打开一个页面。返回上页会恢复已有内容，不会重新执行上一次回调。

界面文字需为有效的 UTF-8，不能是空串或只有空白。正文支持换行，其他文字须为单行，均不接受制表符等控制字符。显示长度按 Unicode 码点计算，Lua 中可用 `utf8.len(text)`。中文或表情可能占多个字节，`#text` 返回的是字节数。

### SDK.UI.addMenu(menu)

仅在 `onReady` 内调用。传入一个 `SnowMenu` 表。

| 字段 | 类型 | 用法 |
| --- | --- | --- |
| `id` | `string`，可选 | 默认 `main`，格式同扩展 ID。同一扩展注册多个入口时分别命名。 |
| `title` | `string` | 非空单行，最多 128 个码点。 |
| `short` | `string`，可选 | 紧凑按钮上的短名，非空单行，最多 7 个码点。 |
| `onClick` | `function()` | 点击入口执行。 |

### 入口位置与排序

从 SDK 0.5.0 起，模组可以在 `addMenu` 里指定自己在单机中心的位置。每个入口单独声明。只需原有的 `ui.menu` 能力，旧模组省略位置时归入「其他玩法」。

| 可选字段 | 用法 |
| --- | --- |
| `placement` | `"dlc"` 加到历期 DLC 的期次之后，`"recruit"` 加到历期招募，`"tools"` 加到其他玩法，`"tab"` 使用自定义分类。 |
| `tab` | 自定义分类的名称，单行 1–7 字。单独填它就表示 `placement="tab"`。不能与前三种位置同时指定，也不能使用内置分类名、「模组」或「模组管理」。 |
| `direct` | 自 0.6.0 起可给自定义分类传布尔值。设为 `true` 且该栏只有一个可用入口时，点分类直接执行入口。多个入口共用同名分类时先显示列表。 |
| `shortcut` | 自 0.6.0 起可选 `"riki"`，在游戏图鉴首页增加同一片库的快捷入口。需要 `ui.catalog` 和 `game.movies`，每个模组至多声明一次。 |
| `order` | −999 到 999 之间的整数，默认 0。扩展入口按数值从小到大排列，相同值按加载和注册顺序排列。内置入口保持原顺序。 |
| `subtitle`、`detail` | 摘要和说明，分别最多 128 和 2048 字。只有说明可以换行。 |
| `keywords` | 额外搜索词，最多 896 字。中心自动索引标题、短名、模组名称和 ID。 |
| `action` | 操作按钮文字，最多 16 字。建议不超过 8 字，原生画布会省略过长的文字。 |

以下代码可以接在 `local mod = SDK.Mod.register()` 之后。使用同一个 `tab` 名称会汇入同一分类。分类按排序后第一次出现的位置排在「其他玩法」与「模组」之间。最后一个入口停用时分类会自动收起。

[CG 鉴赏](../mods/cg_gallery/main.lua)用 `tab=gallery.name, direct=true, shortcut="riki"` 同时声明两处入口。图鉴只有一个快捷位，由按加载顺序第一个可用的声明占用。其他模组仍可通过自己的中心入口打开。图鉴只提供片库浏览和播放所需的能力，不能从这里触发招募或切期。

```lua
mod:onReady(function()
    SDK.UI.addMenu({
        id = "notes", title = "观影笔记", tab = "影音工具", order = 10,
        subtitle = "观看提示", keywords = "过场 影片", action = "阅读笔记",
        detail = "查看本机片库的浏览方法。",
        onClick = function()
            SDK.UI.showDetail("观影笔记", "启用 CG 鉴赏后，在单机中心或图鉴首页打开片库。")
        end,
    })
end)
```

要把这个入口放在招募页，将 `tab = "影音工具"` 换成 `placement = "recruit"`。同一模组可以多次调用 `addMenu`，每次指定不同的 `id`，共用管理开关。[活动手册](../examples/custom_tab/main.lua)演示两个入口，[CG 鉴赏](../mods/cg_gallery/main.lua)演示内置分类。入口访问能力与之前一致，位置声明不会获得操作游戏其他控件的权限。

只有 `debug`、`preview` 和宿主加载时才执行 `onReady` 并验证这些字段。位置错误会让当前模组加载失败，之前注册的入口也不会发布。可在「模组」查看状态，再到日志查看字段错误。使用 `check` 只检查清单和语法。

### SDK.UI.showList(title, rows[, onPick])

`title` 是非空单行标题，最多 128 个码点。`rows` 是从下标 1 开始、没有空洞的数组。传入空数组会显示「暂无可显示的项目。」。

| 行字段 | 类型 | 用法 |
| --- | --- | --- |
| `label` | `string` | 选中时显示的完整标题，限制同 `title`。 |
| `short` | `string`，可选 | 按钮短名，限制同菜单的 `short`。 |
| `detail` | `string` | 省略 `onPick` 时每行必填。最多 2048 个码点，可以换行。 |

**自动详情**适合一层列表。在 `onClick` 内调用，确认后宿主用所选行的 `label` 和 `detail` 打开详情。游戏内的自绘列表支持同窗搜索。从详情返回时恢复原有搜索和选中项，点击右上角「×」会退出整个菜单。回调收到的始终是原始行号。

```lua
SDK.UI.showList("使用说明", {
    { label = "查看期次", detail = "选择分组，再选择期次。" },
    { label = "返回", detail = "关闭详情后回到上一层。" },
})
```

**自定义选择**适合分组或延迟生成详情。行表可附带自己的数据。宿主调用 `onPick(row, index)`，第一个参数是所选行的浅拷贝，第二个是从 1 开始的下标。

```lua
SDK.UI.showList("分组", {
    { label = "入门", items = { { label = "第一步", detail = "打开菜单。" } } },
}, function(row, index)
    SDK.Log.info("选择了第 " .. index .. " 组")
    SDK.UI.showList(row.label, row.items)
end)
```

### SDK.UI.showDetail(title, text) 与 SDK.UI.notify(text)

`showDetail` 打开详情，标题限制同列表标题，正文最多 2048 个码点，可用 `\n` 换行。`notify` 只显示一条不超过 256 个码点的单行提示，不增加页面。选择回调中如果没有打开新页面，宿主会恢复当前页。

## SDK.Game.getActivities()

在清单中声明 `["ui.menu", "game.activities"]`，然后在 `onClick` 或 `onPick` 中调用。每个回调首次调用时取一次底层数据，之后每次调用都得到独立的 `SnowActivity[]` 副本。修改副本不会切换活动或写入游戏。下次打开入口时重新读取，就能反映最新选择。

| 字段 | 类型 | 含义 |
| --- | --- | --- |
| `id` | `integer` | 正整数期号，可能跳号。用 `ipairs` 遍历数组，保持宿主顺序。 |
| `name` | `string` | 本地化名称，控制字符换成空格。缺失、空白或无效时回退为「第 N 期」。超过 512 个码点时，保留前 511 个码点和省略号。 |
| `hasMain` | `boolean` | 是否有主题首页。没有首页的期次也可以浏览。 |
| `current` | `boolean` | 是否为当前选中的期次。 |

[历期速览](../examples/season_browser/main.lua) 把期次分成「有主题首页」和「无主题首页」，隐藏空组，保留组内原顺序。它只缩短按钮和列表标题，详情展示快照中的完整名称。运行以下命令可浏览当前期，逐层返回，然后打开第二个扩展。

```powershell
python modsdk.py debug examples/season_browser examples/hello --steps "1,1,1,back,back,back,2,quit"
```

## 可搜索的分类目录

在清单中加入 `ui.catalog`。在 `onClick` 或 `onPick` 调用 `SDK.UI.showCatalog(title, groups, onPick)`。每个分类对应一个非空名称和一个可为空的行数组。行的自定义字段只传给 Lua 回调。渲染器只能看到下面列出的展示字段。

| 对象 | 字段与长度限制，按 Unicode 码点计 |
| --- | --- |
| 页面 | 标题最多 128 字，至少一个分类。 |
| 分类 | `label` 最多 24 字，`rows` 从 1 开始连续编号。可选 `short` 最多 7 字和 `empty` 最多 128 字。 |
| 行 | `label` 最多 128 字，`detail` 正文最多 2048 字、可换行，`action` 操作名最多 16 字。 |
| 行的可选项 | `short` 最多 7 字，`subtitle` 最多 128 字，`keywords` 最多 1024 字，`current` 为布尔值。 |

建议将页标题、分类短名、行短名和操作名控制在 5、7、7 和 8 个字以内。原生窗口按可用宽度省略较长内容，完整行名与说明可从「详情」打开。优先把短摘要放进 `subtitle`，用 ` · ` 分开并列内容，把进入条件写在 `detail` 第一行。自绘目录每页显示 24 项，左栏可同时显示七个分类。超过七个分类时，左栏每组六个，可用「上一组」「下一组」切换。

例如，把下面的函数体放进菜单的 `onClick`。清单的能力数组用 `["ui.menu","ui.catalog","game.catalog","game.navigation"]`。

```lua
local rows = {}
for _, item in ipairs(SDK.Game.getCatalog()) do
    rows[#rows + 1] = {
        label = "第 " .. item.id .. " 期",
        keywords = item.name,
        subtitle = item.summary,
        detail = item.condition or "请在原生页面核对进入条件。",
        current = item.current,
        action = item.current and "进入本期" or "切换并进入",
        period = item.id,
    }
end
SDK.UI.showCatalog("活动目录", {{label = "历期 DLC", rows = rows}}, function(row, index, group)
    SDK.Game.navigate("season", row.period)
end)
```

切换分类、搜索、选中行或查看详情只更新界面。点击操作键时才会调用 `onPick(row, index, group)`。两个序号均从 1 开始，指向筛选前的原始行和分类。搜索词最多 64 字，支持全角数字、期号和名称。期号用「第 36 期」格式放在标题开头或短标题，搜索 1 时可以排除第 10 期和第 11 期。页面切到其他 Mod 后逐级返回，分类、选中行和查询词会恢复。

### 本机数据与导航

| 接口 | 能力 | 说明 |
| --- | --- | --- |
| `SDK.Game.getCatalog()` | `game.catalog` | 返回和 `getActivities()` 相同的四个基础字段，另有可选 `summary` 和 `condition`，各最多 512 字。未选中期次的商店配置只表示有记录，进入时再由游戏判断是否可用。 |
| `SDK.Game.getDestinations()` | `game.navigation` | 按当前会话返回一组 `{id, label}`，例如 `gacha` 或 `house`。按返回内容生成列表，避免硬编码入口是否开放。 |
| `SDK.Game.navigate(key, id?)` | `game.navigation` | 只在选择回调中调用，移交给原生入口。传入刚取得的入口 ID，或使用下表的保留操作。不会提供任意发包和存档操作。 |
| `SDK.Game.getMovies()` | `game.movies` | 返回本机可见的角色与武器影片快照。每行包含 `id`、`name`、`kind`、`pool`、`poolId`、`version` 及可选的 `pair` 与 `source`。 |
| `SDK.Game.getMovies("pool")` | `game.movies` | 等同于无参数调用。现有模组仍只接收角色和武器影片。 |
| `SDK.Game.getMovies("scene")` | `game.movies` | 返回当前可见过场。`kind` 为 `scene`，另有 `collection`、`seconds`、`caption`、`keywords` 和 `sound`。没有卡池字段。 |
| `SDK.Game.getMovies("all")` | `game.movies` | 按卡池和过场的顺序返回两类快照。`pair` 仅在两版都可播放时给出。 |
| `SDK.Game.playMovie(id)` | `game.movies` | 在用户选择后按原始编号打开鉴赏页。[示例和卡池展示开关](Movies.md) |
| `SDK.Mod.getMenus()` | `ui.catalog` | 返回其他可用 Mod 的入口副本，每行含 `modId`、`name`、`version`、`id`、`title`、`placement`、`order` 及作者填写的展示字段。每个入口一行，不带回调。 |
| `SDK.UI.openMenu(modId, menuId)` | `ui.catalog` | 在选择回调中打开其他已注册入口。用 `getMenus()` 返回的 `modId` 和 `id`。不能循环打开当前返回路径上的 Mod。 |

| 保留操作 | 游戏内行为 |
| --- | --- |
| `navigate("season", 36)` | 期号必须为正整数。当前期直接打开内容，不改变日历偏好。切到别期需玩家在原生窗口再次确认，继续后会保存本地选期。 |
| `navigate("default")` | 确认后恢复跟随本机活动日历。 |
| `navigate("legacy")` | 装有单机中心时打开经典菜单。 |

一次回调只能打开一个页面或提交一次导航。回调抛错时尚未分派的导航会丢弃。宿主重新核验入口，失效时提示并保留当前页面。调试器使用模拟导航，详见[离线回放](Debug.md)。完整参考见[单机中心](../mods/solo_center/main.lua)。

## 日志与运行环境

- `SDK.Log.info(text)`、`SDK.Log.warn(text)`、`SDK.Log.error(text)` 分别记录普通信息、警告和错误。每条最长 2048 个码点，超长会截断。`print(...)` 也会写入普通日志。
- `SDK.Log.error` 记录错误后会继续执行下一行。需要中止当前执行时使用 Lua 的 `error(...)`。离线调试收到错误日志时会以非零状态退出。命令、样本、断点和逐行跟踪见[调试指南](Debug.md)。
- 基础函数包括 `assert`、`error`、`ipairs`、`next`、`pairs`、`pcall`、`select`、`tonumber`、`tostring`、`type`、`xpcall`、`print`。每个扩展有独立的 `math`、`string`、`table`、`utf8` 库副本，移除了 `math.randomseed` 与 `string.dump`。
- 不提供 `require`、`load`、`io`、`os`、`debug`、玩家对象、通用发包或存档写入接口。能力声明用于匹配宿主支持的接口。同进程 Lua 没有安全隔离保证，只加载可信脚本。
