# 接入一个 Lua 5.3 宿主

本节适用于维护菜单或编写测试工具的人。只写 Mod 可以直接读[作者 API](API.md)。宿主负责展示控件、向 SDK 提供数据以及确定会话何时结束。

## 最小接入

先按[构建指南](../README.md)生成 `out/my-mods.lua`。加载此文件只会得到工厂函数。以下代码在独立的 Lua 5.3 环境中走完一次「打开第一个示例、查看详情、退出」的流程。内置 Lua 环境不提供 `dofile` 时，宿主可在构建阶段合入同一份 Lua 源码，详见[原生适配](Native.md)。

```lua
local create = dofile("out/my-mods.lua")
local page, reply
local host = {
    has = function(cap)
        return cap == "ui.menu" or cap == "game.activities"
    end,
    activities = function()
        return { { id = 36, name = "示例活动", hasMain = true, current = true } }
    end,
    present = function(view, respond)
        page, reply = view, respond
        print(page.title)
    end,
    notify = function(message) print(message) end,
    log = function(level, id, message) print(level, id, message) end,
}

local session = create(host)
local closed = false
assert(session:available())
session:open(function() closed = true end)
reply(1)  -- 历期速览
reply(1)  -- 有主题首页
reply(1)  -- 第 36 期
assert(page.kind == "detail" and page.text:find("示例活动"))
for _ = 1, 4 do reply(nil) end
assert(closed)
session:reset()
```

## 宿主提供的函数

这些函数使用点号调用，不传 `self`。应在同一 Lua 环境中同步提供结果。只有 `present` 的回复可以稍后触发。

| 函数 | 约定 |
| --- | --- |
| `host.has(cap)` | 对当前会话可用的能力返回 `true`。宿主必须具备 `ui.menu`，数据可用时再声明 `game.activities`。 |
| `host.activities()` | 按可见顺序返回活动数组，每一行的 `id` 是正整数，另有 `name`、`hasMain`、`current`。不需要该能力时无需提供此函数。 |
| `host.catalog()` | `game.catalog` 的活动快照，允许额外提供 `summary`、`condition`。 |
| `host.destinations()` | `game.navigation` 的可用入口。每行提供 `id` 与 `label`，只交付数据。 |
| `host.navigate(key, id)` | 用户选择后的单次请求。宿主重新检查状态、确认要求及入口白名单，接受时返回 `true`，拒绝时返回 `false, 原因`。只有 `season` 接受期号。 |
| `host.present(page, reply)` | 列表页提供 `kind="list"`、`title` 与 `rows`，每行只含 `label` 和可选的 `short`。详情页提供 `kind="detail"`、`title` 和 `text`。打开失败时明确返回 `false`。 |
| `host.notify(text)` | 显示短提示，不替换页面。 |
| `host.log(level, modId, text)` | 接收 `info`、`warn`、`error` 级别的诊断。建议保留模块 ID 和原始行号。 |

控件关闭后调用当前的 `reply(index)` 确认列表选项，第一项是 1。选项序号只用于当前页面。返回上一级时调用 `reply(nil)`。若用户点「×」直接退出所有层级，调用 `reply(nil, true)`，此时不会重开父页或调用宿主的 `onBack`。每次渲染都应保存新的回复函数。已使用、已重开或已重置的旧回复返回 `false`，不再导航。

声明 `ui.catalog` 的宿主也会收到 `kind="catalog"` 页面。`groups` 含分类名和各自的 `rows`，`group`、`index` 与 `query` 用于恢复位置。在宿主内完成切页、搜索和选中预览。按确定才调用 `reply({group=g, index=i, query=q})`。两个编号都从 1 开始，使用原始数组序号。若第 36 期过滤后在首行，仍应回传它过滤前的序号。没有结果时禁用确定。数据字段见[中文 API](API.md)。

## 运行时对象

| 调用 | 行为 |
| --- | --- |
| `create(host)` | 返回独立运行时。每个宿主使用自己的实例。此时尚未执行 Mod 的入口。 |
| `session:available(modId?)` | 查询是否有能力匹配的候选扩展，可选传入具体 ID。查询不执行作者代码。初始化失败的扩展在本次会话内跳过。 |
| `session:open(onBack)` | 首次打开时按顺序初始化可用扩展。返回到宿主时调用无参数的 `onBack`。如果没有可用菜单或初始开窗失败，尝试返回宿主并返回 `false`。 |
| `session:open(onBack, modId, menuId)` | 直接打开指定扩展的菜单，默认入口是 `main`。扩展或入口不可用时返回 `false`。宿主此时可打开自己的备用菜单。 |
| `session:resume(group)` | 仅在宿主启用 `host.keepOrigin = true` 且已接受导航时可用。从目标菜单返回原页并恢复查询和选择。可选的 `group` 可切至另一分类，届时清空搜索。每次导航最多恢复一次，重新打开或重置后失效。选期改变时宿主应重新打开，以更新快照。 |
| `session:reset()` | 先废弃旧回复，再按逆序卸载，清空本次会话的扩展状态。登录切换、断线和宿主结束时调用。下次打开会重新初始化。 |

宿主应在菜单已打开时阻止重复提交，登录失效时关闭旧界面并调用 `reset`。运行时会记录脚本异常，丢弃失败回调产生的待显示页面。初始化失败的模块不会留下半套入口，其他模块仍可运行。作者主动调用 `SDK.Log.error` 只记录日志。

[运行时源码](../runtime.lua) · [独立运行与单文件构建的对照测试](../tests/test_runtime.py)

## 影片与本机模组管理

中心目录中 `page.groups[n].direct == true` 表示可直接打开该分类的唯一入口。点击时用 `reply({group=g, index=i, query=q, direct=n})` 提交来源栏、原行号和搜索词。即使搜索结果为空也能进入并返回。普通分类和管理栏不能作为直达目标。

图鉴首页通过 `runtime:collect(nil, nil, "riki")` 获取可用的片库快捷入口。取第一项的 `public.modId` 和 `public.id`，点按时使用 `runtime:open(onBack, modId, id, "riki")` 再次核对开关和归属。关闭或停用来源页面时移除快捷入口并结束播放。原生宿主还检查登录会话、当前窗口和引导状态。

声明支持 `game.movies` 的宿主需提供 `host.movies()` 和 `page.kind == "movie"` 的展示逻辑。宿主按当前版本和资源范围再次核对 `page.movie`，退出时调用 `reply(nil)`，关闭中心调用 `reply(nil, true)`。原生播放器由宿主管理。仅需要目录和播放时无需声明 `game.poolMovies`。

`host.canManage()` 表明能否保存本机开关。`host.isModEnabled(id)` 读取偏好，默认为启用。`host.setEnabled(id, active)` 在用户显式选择开关后写入并返回是否成功。运行时读回确认，停用时触发卸载，随后重建入口并保留管理页的搜索和选择。缺少读写能力时仅提供信息查看。只读环境仍应遵守此前保存的停用状态。见 [CG 鉴赏与本机开关](Movies.md)。

只有内置 `snow.center` 可以把最后一个分类标为 `manageMods = true`。运行时按已安装清单生成该栏，包括停用和加载失败的模组。展示行的 `status` 用于状态文字，实际清单、设置和回调由运行时持有。管理选择不会转发到模组。旧版中心仍能用 `SDK.Mod.openManager()` 打开独立管理页。

独立宿主调用 `session:open(onBack)` 时显示「扩展功能」平铺选择器，适合调试任意入口。游戏内调用 `session:open(onBack, "snow.center")` 使用[作者声明的位置](API.md#入口位置与排序)。分类随启停变化，宿主不要用固定序号识别管理页。
