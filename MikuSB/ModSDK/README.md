# 本地 Lua Mod SDK 0.6.0

[CG 鉴赏 1.3.0](docs/Movies.md) 支持招募影片、主线、活动、首领过场和各类另版。所有分类均支持画面内全屏，退出播放或自然结束后恢复来源页音乐。点「单机中心 → CG 鉴赏」或图鉴首页顶部的「CG 鉴赏」直接打开片库。「其他玩法」提供历期速览。「模组」只用于查看安装信息和管理启停。便携版用 Center.cmd 体验同样的菜单流程，播放与开关采用离线模拟。

用一份清单和一个 Lua 文件为「单机中心」增加入口。0.6.0 沿用 API 1。列表、详情和目录共用一个窗口。搜索使用原生编辑器，能显示插入光标和选区。内置中心的[历期 DLC 详情](docs/Center.md)提供开篇梗概、章节、试用、商店和本期关联卡池。点击卡片图片或名称打开游戏原生物品详情，点底部「来源 ›」查看全部来源和附加奖励。点「关联卡池」可进一步浏览名单，按本地编号打开对应招募。普通扩展继续使用现有的声明式接口。

[中文 API](docs/API.md) · [离线调试](docs/Debug.md) · [宿主接口](docs/Host.md) · [原生菜单适配](docs/Native.md) · [类型提示](types/SnowSDK.lua) · [清单规范](schema/manifest.schema.json)

## 第一次运行

**Windows x64 便携包**　完整解压后双击根目录的 `Center.cmd`。在终端输入 `1` 进入[单机中心](docs/Center.md)，输入 `query 36` 按期号搜索，输入 `1` 查看详情。`back` 返回，`quit` 退出。`Demo.cmd` 可以单独体验两款入门示例。

便携包内已带运行库。在 `ModSDK` 目录打开 PowerShell，使用以下命令。本文和其他文档中以 `python modsdk.py` 开头的命令，都可以改用 `.\modsdk.cmd`。

```powershell
.\modsdk.cmd doctor
.\modsdk.cmd new my.first --name "我的第一个菜单"
.\modsdk.cmd debug my.first
```

**工作区源码**　在 `MikuSB/ModSDK` 目录使用 Python 3.10 或更新版本。先运行 `doctor`。当前工作区也能复用已有的 Lua 5.3 验证环境。若本机没有可用的 `lupa.lua53`，请在独立虚拟环境安装 [requirements.txt](requirements.txt) 中的依赖，或直接使用便携包。SDK 运行时不下载依赖。

```powershell
python modsdk.py doctor
python modsdk.py check examples/season_browser examples/hello
python modsdk.py debug examples/season_browser examples/hello
python modsdk.py debug mods/solo_center examples/season_browser
python modsdk.py preview mods/solo_center examples/season_browser --out out/center.html
```

离线示例读取的是[模拟数据](fixtures/default.json)，不需要运行游戏或服务端。`debug` 会执行所选 Mod 的 Lua 代码，只加载你信任的项目。运行时限制了可见接口，但没有为不受信任的代码提供沙盒。

## 写一个 Mod

如果想让一个模组拥有多个入口，可以直接从[活动手册模板](examples/custom_tab/main.lua)开始。它在「活动工具」提供两个功能，在「模组」共用一个开关。两步就能在终端试用。

```powershell
python modsdk.py new my.tools --template custom_tab --name "我的手册"
python modsdk.py debug mods/solo_center my.tools
```

依次输入 `1`、`group 4` 查看两个入口，输入 `group 5` 管理模组。入口也能加入历期 DLC、历期招募或其他玩法。用法见[入口位置与排序](docs/API.md#入口位置与排序)。

1. 在终端运行 `python modsdk.py new my.first --name "我的第一个菜单"`。如果已创建，直接打开该目录。希望从分组列表开始时，在新工程命令后加 `--template season_browser`。
2. 用安装了 LuaLS 的编辑器打开新工程。修改 `main.lua` 的详情文字，保留开头的 `---@type SnowSDK`。输入 `SDK.UI.` 可补全页面方法。要同时查看所有示例，可打开 [ModSDK.code-workspace](ModSDK.code-workspace)。
3. 运行 `python modsdk.py debug my.first`。输入 `1` 打开详情。修改并保存脚本后，在预览中输入 `reload` 再选一次。用 `reset` 可单独模拟重登。
4. 需要断点时运行 `python modsdk.py debug examples/season_browser --break example.season_browser:15`。在菜单中输入 `1`，暂停后用 `locals` 查看变量，`step` 单步，`disable` 取消本轮断点。详见[调试指南](docs/Debug.md)。

| 示例 | 可参考的用途 |
| --- | --- |
| [你好，单机玩法](examples/hello/main.lua) | 读取清单信息，注册一个菜单，展示一页详情 |
| [活动手册](examples/custom_tab/main.lua) | 创建自定义分类，给两个独立功能设置顺序、搜索词与操作文字 |
| [CG 鉴赏](mods/cg_gallery/main.lua) | 独立侧栏与图鉴快捷入口共用片库，管理开关同时控制两个入口和卡池播放 |
| [历期速览](examples/season_browser/main.lua) | 获取活动快照，按有无主题首页分组，保留跳号和当前标记，处理空数据与长标题 |
| [单机中心](mods/solo_center/main.lua) | 展示分类目录、按各模组的声明安排入口，按用户选择进入宿主已提供的功能 |

## 检查、回放与构建

命令路径相对当前目录。多个项目按参数顺序加入，重复 ID 会报错。新建、构建和适配预览都使用新的输出路径。再次运行时请换一个目标名，已有文件不会被覆盖。

```powershell
python modsdk.py check examples/season_browser examples/hello --json
python modsdk.py debug examples/season_browser --fixture fixtures/edge.json --steps "1,1,2,back,back,back,quit" --json
python modsdk.py build examples/season_browser examples/hello --out out/my-mods.lua
python modsdk.py native examples/season_browser examples/hello --out out/native-review
```

| 命令 | 结果 |
| --- | --- |
| `doctor` | 报告 Python、Lua、SDK 版本和运行库位置 |
| `new` | 生成清单、Lua 入口及项目内的 LuaLS 与 VS Code 清单提示配置 |
| `check` | 检查清单、能力、入口路径、重名和 Lua 语法，不执行作者代码 |
| `debug` | 可交互调试或用 `--steps` 批量回放。`--trace` 输出执行行和局部变量摘要 |
| `preview` | 执行可信 Mod，导出首个分类目录为离线 HTML，可在浏览器里模拟操作 |
| `build` | 生成单个 Lua 源码文件，返回供宿主调用的工厂函数。见[宿主接口](docs/Host.md) |
| `native` | 结合现有本地菜单与活动适配生成源码预览，供[原生组合和回放](docs/Native.md)使用 |

`build` 和 `native` 都不会安装到游戏、改动正式包或新增服务端路由。清单可以声明 `ui.menu`、`game.activities`、`ui.catalog`、`game.catalog` 和 `game.navigation`。导航由宿主核对可用入口和确认条件。SDK 没有直接写存档、结算奖励、控制战斗或发任意网络请求的接口。离线的 `reload` 只重载本次预览。

## 验证与维护

在 SDK 目录运行 `python -B -X utf8 -m unittest discover -s tests -v`。便携包对应命令为 `..\Runtime\python.exe -B -X utf8 -m unittest discover -s tests -v`。测试覆盖清单与语法、两种加载方式、会话隔离、界面回放、断点和错误恢复。清单 Schema 与 LuaLS 的两项外部工具检查会在缺少 `jsonschema` 或 Lua 语言服务器时跳过。可用当前进程的 `LUALS` 环境变量指定语言服务器程序。

便携版包含 [CPython 3.13.17 Windows x64 嵌入包](https://www.python.org/downloads/release/python-31317/)和 Lupa 2.9 的 Lua 5.3 模块。完整工程的 `tools/package_windows.py` 接收已下载的 `--python-zip`、已解开的 Lupa 2.9 Windows x64 CPython 3.13 wheel 目录 `--libs` 及新的输出目录 `--out`。构建工具会校验输入摘要并生成 ZIP 内的 `SHA256SUMS.txt`。无需加入游戏文件、个人配置或存档。
