# 离线调试 Lua Mod

在 `ModSDK` 目录运行下面的命令。如果使用 Windows 便携包，把 `python modsdk.py` 换成 `.\modsdk.cmd` 即可。第一次使用先看[环境准备](../README.md)，查阅接口用[中文 API 文档](API.md)。

调试器使用 SDK 的 Lua 5.3 运行时和本地 JSON 活动样本，不启动游戏，不连接服务端，也不读取或修改存档。调试时会执行 Mod 代码，只加载可信的目录。

## 先跑通一次菜单

```powershell
python modsdk.py doctor
python modsdk.py check examples/season_browser examples/hello
python modsdk.py debug examples/season_browser examples/hello
```

`check` 检查清单和语法。`debug` 才会执行入口，依照命令行中的目录顺序显示已注册的菜单。

在终端每次输入一个操作，按回车确认。依次输入 `1`、`1`、`1`，即可从「扩展功能」进入「历期速览」，选「有主题首页」并打开第 36 期。此时应显示「星海回响」和「当前选中：是」。连续三次 `back` 回到「扩展功能」，再输入 `2` 查看第二个示例。

| 操作 | 作用 |
| --- | --- |
| `1`、`2` 等正整数 | 选择本页序号。序号从 1 开始，和活动期号无关。 |
| `back` | 逐级返回。在根菜单返回会离开「扩展功能」，终端会话仍保留。 |
| `open` | 离开「扩展功能」后重新进入。 |
| `show` | 重画当前页，不执行回调，也不重读活动快照。 |
| `reset` | 模拟重登，卸载现有实例，清除旧页面和回调，在同一个 Lua 环境中按已载入的源码重新初始化。 |
| `reload` | 重新读取清单、源码和活动样本，开启新的 Lua 环境。编辑文件后用它验证改动。 |
| `help`、`quit` | 显示帮助、卸载并退出。 |

交互时输错序号可直接重试。修改脚本后，如果 `reload` 报语法错误，按提示改好文件，再执行一次 `reload`。这里的重载仅用于离线预览，已构建的客户端脚本不会随之改变。

## 回放单机中心

SDK 0.6.0 的目录页可以在终端筛选、浏览和模拟导航。下面的命令加载[单机中心](../mods/solo_center/main.lua)及一个示例模组。想同时查看窗口布局，可以用浏览器打开[交互原型](../ui/solo_center/index.html)。

```powershell
python modsdk.py debug mods/solo_center examples/hello
python modsdk.py debug mods/solo_center --steps "1,query 第 ７ 期,1,enter,open,1,group 2,1,enter"
python modsdk.py debug mods/solo_center examples/hello --steps "1,group 3,query example.hello,1,enter,back,back,back" --json
```

首行命令进入交互调试，输入 `1` 打开单机中心。第二行先模拟进入第 7 期，再模拟打开历期招募。第三行从中心打开“你好，单机玩法”，返回后可检查分类、搜索词与选中项是否保留。

| 目录内操作 | 结果 |
| --- | --- |
| `group 序号` | 前三栏是历期 DLC、历期招募和其他玩法，自定义栏紧随其后。「模组」始终在最后。切换分类会清空原搜索。 |
| `query 星海`、`query 第 ７ 期` | 在当前分类内搜索。忽略大小写与空白，期号按整数精确匹配。最多保留 64 个 Unicode 码点。 |
| `query` | 清空搜索，恢复原列表。 |
| `1` 等数字 | 查看当前结果中对应行的详情。此时不会导航。 |
| `enter` | 在详情中确认按钮动作。进入其他模组时会实际执行该模组的离线回调。 |
| `back` | 依次离开详情、清空已有搜索、退出目录。 |

模拟游戏导航成功时，调试器记录 `navigate` 事件并离开模组菜单。输入 `open` 可重新进入。模拟始终使用本地样本，不会切换存档中的活动、执行招募或领取奖励。选择其他模组或“关于单机中心”时可以直接逐级返回。

### 验证多个入口和一个管理开关

下面的[活动手册](../examples/custom_tab/main.lua)在「活动工具」中注册两个入口。先选第 5 栏的模组并停用它。自定义栏随即收起，管理栏移动到第 4 栏，仍选中活动手册。重新启用后，第 4 栏重新显示「活动工具」。选第二项可查看活动统计。

```powershell
python modsdk.py debug mods/solo_center examples/custom_tab --steps "1,group 5,1,enter,1,enter,group 4,2,enter,back,quit"
```

调试器把开关保存在本次进程中，支持 `reset` 与 `reload`。用 `--json` 可检查两条 `preference` 事件及管理行的 `status`。只有选择功能才会读取样本活动。HTML 导出是静态快照，点开关只展示模拟动作。

## 用断点查看当前期标记

```powershell
python modsdk.py debug examples/season_browser --break example.season_browser:15
```

输入 `1` 打开「历期速览」，调试器会在[示例脚本](../examples/season_browser/main.lua#L15)计算标题之前暂停。输入 `locals` 可以看到 `number=第 36 期`。输入 `step` 执行这一行，再输入 `locals`，此时应能看到 `title=第 36 期（当前）`。输入 `disable` 让剩余期次继续生成。

| 暂停时的命令 | 作用 |
| --- | --- |
| `locals` 或 `l` | 查看这一行执行前的具名局部变量摘要。 |
| `step` 或 `s` | 运行到下一条执行的 Mod 源码行，可以进入函数。 |
| `continue`、`c` 或回车 | 继续到下一个断点。循环中可能再次停在同一行。 |
| `disable` 或 `d` | 在本次 Lua 环境中取消所有断点并继续。`reload` 会重新设置断点。 |

`--break` 使用清单里的 `id` 和入口文件中从 1 开始的行号，可重复传入。空行和注释可能没有可执行指令。只在交互模式用断点，和 `--steps` 或 `--json` 一起使用会报错。暂停时仅提供表中的命令，不能求值表达式或改写变量。

想知道一次操作执行了哪些代码，可以用逐行跟踪。下面的命令会选择「有主题首页」组的第二项，打开第 34 期的详情。

```powershell
python modsdk.py debug examples/season_browser --trace --steps "1,1,2"
```

跟踪只记录已选 Mod 的源码行。局部变量摘要取 Lua 当前栈帧前 12 个槽位中的具名变量，字符串最多展示 64 个码点，二进制串显示为 `<binary>`，表和函数仅显示类型。每次启动或 `reload` 最多跟踪 1000 行，达到上限会提示并继续运行。未指定 `--trace` 和 `--break` 时，调试器不会安装逐行钩子。

## 换样本复现边界情况

```powershell
python modsdk.py debug examples/season_browser --fixture fixtures/empty.json --steps "1,back"
python modsdk.py debug examples/season_browser --fixture fixtures/edge.json --steps "1,1,1,back,2"
```

| 样本 | 可以验证的行为 |
| --- | --- |
| [default.json](../fixtures/default.json) | 默认顺序为 36、34、7、1。前两期有主题首页，后两期没有，当前选中第 36 期。 |
| [empty.json](../fixtures/empty.json) | 列表为空时给出提示，仍能正常返回。 |
| [edge.json](../fixtures/edge.json) | 第 42 期缺名称，第 5 期名称为空，均回退到期号。第 38 期含长标题和表情符号，可比较列表省略号与完整详情。 |

样本中的名称为演示数据。自定义样本用 UTF-8 JSON 保存，`--fixture` 路径相对于执行命令的目录。`id` 为正整数，`hasMain` 和 `current` 必须是布尔值。`name`、目录摘要 `summary` 和进入条件 `condition` 可省略、置为 `null` 或填写字符串。缺少后两项时，目录使用演示说明。调试器保留数组顺序，允许期号跳号。

```json
{
  "activities": [
    {"id": 36, "name": "星海回响", "hasMain": true, "current": true},
    {"id": 7, "hasMain": false, "current": false, "summary": "无主题首页 · 角色试用", "condition": "需先解锁 DLC 功能。"}
  ]
}
```

## 自动回放和错误定位

```powershell
python modsdk.py debug examples/season_browser examples/hello --steps "1,1,1,back,back,back,2,quit"
python modsdk.py debug examples/hello --steps "1,back,reset,1,reload,1" --json
```

`--steps` 接受用英文逗号分隔的一组操作，最后一步执行完自动退出。`quit` 可以省略，写了就必须放在最后。空步骤、越界序号、在详情页输入序号等会立即停止回放，并指出出错步骤。

`--json` 输出一个带 `ok` 和 `events` 的 JSON 对象。单独使用时只打开首页，适合检查入口注册。配合 `--steps` 可以在 PowerShell 中检查实际显示过的页面。

```powershell
$report = python modsdk.py debug examples/season_browser --steps "1,1,1" --json | ConvertFrom-Json
$report.events | Where-Object { $_.event -eq 'page' } | Select-Object kind,title
```

| `event` | 记录的内容 |
| --- | --- |
| `page` | `kind`、`title`。列表有 `rows`，每行含 `label` 及可选的 `short`。详情有 `text`。 |
| `page` 且 `kind = catalog` | `groups` 是目录快照，`group`、`index` 是从 1 开始的分类和原始行号。没有结果时 `index` 为 0。`query` 是搜索词，`visible` 按显示顺序列出匹配的原始行号，`view` 为 `list` 或 `detail`。 |
| `step`、`leave` | 回放的 `index` 和 `command`，或退出根菜单的时点。 |
| `activities` | 每次宿主提供活动快照时的 `count`。返回上页不应重复读取。 |
| `catalog`、`destinations` | 活动目录和模拟入口各自的 `count`。筛选、查看详情与返回沿用同一快照。 |
| `navigate` | 模拟目标 `key`、期号 `id`（其他入口为 `null`）、`label`、`text` 和 `simulated: true`。 |
| `log` | `level`、`modId` 和 `text`，包括 Lua 出错时的调用栈。 |
| `trace` | `source`、`line`、`locals`，只在启用跟踪时产生。 |
| `notify`、`help`、`error` | 提示、帮助或调试器错误的 `text`。 |

成功返回进程退出码 `0`。回放错误、文件错误、Lua 异常或 `SDK.Log.error` 会返回 `1`，命令行参数解析错误返回 `2`。脚本主动记录错误仍会继续执行。

回调抛出异常时，先看错误日志。`example.hello/main.lua:9` 表示清单 ID 为 `example.hello` 的扩展在 `main.lua` 第 9 行出错。前缀是 Mod ID，实际目录可能叫 `examples/hello`。用 `--break example.hello:9` 重新执行出错操作，就可以在这一行之前查看变量。

离线调试可核对数据、回调和返回顺序。实际界面上的按钮宽度、焦点、手柄操作和真实重登仍需在客户端验证。

## 导出可交互的目录预览

```powershell
python modsdk.py preview mods/solo_center examples/season_browser --out out/center.html
python modsdk.py preview examples/hello mods/solo_center --menu 2 --fixture fixtures/edge.json --out out/edge.html
```

`preview` 加载可信的本地 Mod，执行所选菜单回调，截取它打开的第一个 `showCatalog` 目录。默认选菜单 1。导出的 HTML 可直接打开，包含目录展示字段、样式和交互脚本。搜索、切换分类和查看详情都在本机完成，进入动作只会显示模拟结果。页面不包含 Lua 回调、调试记录或游戏会话。

若选择的是普通列表或详情，请换用 `debug`。更新 Mod 后需指定一个新路径重新导出。游戏内不加载此文件。

[CG 鉴赏和模组开关的回放](Movies.md)可以用 `debug` 模拟选片和返回。用 `python -B .\modsdk.py debug .\mods\cg_gallery --steps "1,group 5,query 极深天穹,1,enter,back,quit" --json` 可检查活动过场的选片编号和返回位置。`preview` 支持 `--movie-icons` 传入本机缩略图目录。
