# Offline local client-server workspace / 离线本地双端工作区

This repository contains source code, a local launcher, an injection patch and deployment tooling for adapting an existing Windows client into a self-contained local client/server workspace for offline research and testing.

本仓库包含将已有 Windows 客户端适配为离线本地双端所需的源码、本地启动器、注入补丁和部署工具，用于离线研究与测试。

It does **not** distribute the target client, client assets, downloaded data, account data, captures or built runtime files.

本仓库**不**分发目标客户端、客户端资源、下载数据、账号数据、抓包或编译后的运行时文件。

## Current status / 当前状态

- The launcher waits for the local server to finish loading before starting the paired client.
- The local workflow includes shop, inventory, combat-reward, ordinary gacha, weapon/accessory and supporter-card adaptations developed in this workspace.
- The WPF launcher and the paired client use per-session loopback ports. Normal startup leaves hosts, VPN, system proxy, port forwarding and reserved port ranges unchanged.
- Open **控制台** (Ctrl+K) for commands, runtime logs and **保存并停止**. Closing the GUI keeps the server running.
- Launcher 2.4.1 reconnects to an elevated session in read-only mode under the same Windows account. The optional [offline overlay](MikuSB/ClientPatch/README.md) adds the in-game center and CG gallery.

- 启动器等本地服务端加载完成后再启动配套客户端。
- 本工作区已包含商店、背包、战斗奖励、常规抽卡、武器/配件及后勤卡等离线适配。
- WPF 启动器与客户端按会话同步本机端口。正常启动不改 hosts、VPN、系统代理、端口转发或保留范围。
- 从启动器开服和启动游戏均不弹命令行窗口。退出游戏后，在 **控制台 → 保存并停止** 中正常关服。
- 新建账号默认全解锁，已有账号沿用原存档。支持角色试用、常规关卡与日常领奖、基地任务、队员养成、部分单人活动和小游戏。需要独立战斗服务器、跨服排行或外部资格的内容仍有限制。
- 启动器 2.4.1 支持同一 Windows 账号跨权限查看服务状态和端口。[单机中心](MikuSB/ModSDK/docs/Center.md)提供历期 DLC、历期招募与模组管理。[CG 鉴赏 1.3.0](MikuSB/ModSDK/docs/Movies.md)支持从单机中心独立栏目和图鉴首页进入，播完或提前返回时恢复来源页选曲。

## Requirements / 环境要求

1. Windows 10/11 and the .NET 10 SDK. Confirm it is available with `dotnet --info`.
2. A compatible, normally installed Windows client. Its **root** must contain `Game\Binaries\Win64\Game.exe`.
3. A writable workspace path. An ASCII-only path such as `D:\LocalWorkspace` is recommended for Windows PowerShell compatibility.
4. Network access for the first server start when the public resource archive has not yet been downloaded.

1. Windows 10/11 与 .NET 10 SDK；可用 `dotnet --info` 确认。
2. 一份已正常安装且兼容的 Windows 客户端；其**根目录**内必须存在 `Game\Binaries\Win64\Game.exe`。
3. 可写入的工作区路径。为兼容 Windows PowerShell，推荐使用 `D:\LocalWorkspace` 这类纯 ASCII 路径。
4. 如果尚未下载公开资源档案，首次启动服务端时需要网络连接。

## First-time deployment / 首次部署

### 1. Clone and prepare / 克隆并准备目录

Clone this repository into a new writable directory. Do not place the client installation inside that directory, and do not copy a pre-existing `Server\` directory into it.

将仓库克隆到新的可写目录。不要将客户端安装目录放入该目录，也不要把已有的 `Server\` 运行时目录复制进来。

```powershell
git clone <your-repository-url> D:\LocalWorkspace
Set-Location D:\LocalWorkspace
```

Before continuing, close all client processes. Verify the chosen path is the **client root** rather than the `Game` folder itself:

继续前请关闭所有客户端进程。确认选择的是**客户端根目录**，而不是 `Game` 文件夹本身：

```powershell
Test-Path 'E:\Client\Game\Binaries\Win64\Game.exe'
```

The result must be `True`.

结果必须为 `True`。

### 2. Build the local runtime / 构建本地运行时

Allow script execution only for the current PowerShell window, then provide the verified client root to the setup script:

仅为当前 PowerShell 窗口允许脚本执行，然后把已验证的客户端根目录交给部署脚本：

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\Setup-LocalWorkspace.ps1 -ClientRoot 'E:\Client'
```

The script performs the following work:

脚本会完成以下工作：

1. Publishes `Server\MikuSB.exe`, the local server.
2. Publishes `Server\SnowLauncher.exe`, the injected client launcher.
3. Copies the tracked patch DLL to `Server\Patch\MikuSB-Patch.dll`.
4. Creates `Server\Config\Config.json` and writes the supplied client path plus a local `-userdir` path.
5. Publishes the GUI as a single self-contained executable at the repository root.

1. 发布本地服务端 `Server\MikuSB.exe`。
2. 发布注入式客户端启动器 `Server\SnowLauncher.exe`。
3. 将已追踪补丁 DLL 复制到 `Server\Patch\MikuSB-Patch.dll`。
4. 创建 `Server\Config\Config.json`，写入所提供的客户端路径及本地 `-userdir` 路径。
5. 在仓库根目录发布自包含的单文件图形启动器。

The selected client path is written only to ignored runtime state; it is never written into the source-controlled configuration template.

所选客户端路径只会写入被忽略的运行时状态，不会写入受版本控制的配置模板。

### 3. Launch and ports / 启动与端口

![本地启动器首页](MikuSB/MikuSB.LocalLauncher.Preview/docs/home.jpg)

Open `SnowbreakLocalLauncher.exe` and select **启动游戏**. The arrow offers separate server and client actions. The server binds the sockets, loads resources and saves, then reports the actual ports through a same-user named pipe scoped to this installation. The client uses these values for that process only. The legacy routing script is outside the normal launch path.

打开 `SnowbreakLocalLauncher.exe`，点 **启动游戏** 即可。右侧箭头可以单独启动服务端或客户端。服务端先绑定端口，读完资源和存档后才报告就绪。同一 Windows 账户、同一目录下的客户端从命名管道读取本次端口。正常启动无需管理员权限，也不调用旧版路由脚本。此前手动配置的系统规则会原样保留。

如果之前以管理员权限开服，普通权限重开同一启动器会显示「只读同步」、实际端口和运行日志。需要发指令或保存停服时，点「以管理员重开」并由本人处理 Windows 授权。若服务是用普通权限启动的，按提示用普通权限重新打开启动器。「同步中」表示仍在等候已有服务报告状态。

| Service / 服务 | Preferred TCP port / 首选端口 | Setting / 配置项 |
| --- | ---: | --- |
| Game / 游戏 | 24130 | `GameServer.Port` |
| Login / 登录 | 31443 | `HttpServer.HttpsPort` |
| HTTP | 21500 | `HttpServer.Port` |
| Local proxy / 本地代理 | 18888 | `Proxy.Port` |

With default settings the listeners bind to `127.0.0.1`. An occupied or restricted port is skipped. If the next 32 candidates are unavailable, the OS selects a free port. An automatic switch lasts for the current session. Disable `GameServer.AutoPort` only to pin the game port. Other listeners adapt independently.

在设置中可以检测端口、改游戏首选端口和开关自动切换。端口被占用或受限时，程序先试相邻的 32 个候选，再由操作系统分配空闲端口。自动切换仅在本次运行中生效。关闭自动切换只会固定游戏端口，登录、HTTP 和代理仍会自动选端口。保存设置不影响正在运行的服务。

- **VPN / TUN 登录回环** 默认开启。客户端明确使用本次会话的本地 SOCKS5 代理。登录域名交给本机代理解析，已解析到本机的固定登录入口也会转到实际登录端口。系统代理、VPN、hosts 和旧端口转发均保持原样。
- 登录回环可在“启动设置 → 本地连接”切换，对下次启动的游戏生效。配置键为 `Loader.UseLocalLoginProxy`，需要本地代理 `Proxy.Enabled` 开启。它与原有的 `Loader.SetAllProxy` 环境变量开关独立。服务端运行时点击“检测回环”可以测试本机代理到登录服务的 TCP 路径，无需填写账号。
- `Ctrl+K` 打开内置控制台，`Ctrl+,` 打开启动设置，`Ctrl+L` 查看启动记录，`Esc` 返回。首页按 `F5` 启动，设置页按 `F5` 检测端口或回环。
- [WPF 组件预览](MikuSB/MikuSB.LocalLauncher.Preview/docs/index.html)包括首页、设置、控制台表单、搜索选择器和不同窗口尺寸。滚动条悬浮显示，静止后淡出。

#### Integrated console / 内置控制台

The GUI starts the server in its non-interactive `--launcher` mode. The server opens the client through the same launch service as the standalone client launcher. Use Ctrl+K to choose commands, select a player and search by name. Closing the GUI leaves the session running. Reopen it to reconnect. Stop the server with **保存并停止** once the client is closed.

按 **Ctrl+K** 打开控制台。右侧提供帮助、账号、角色、发放物品、本地领奖、单机玩法、调试和启动游戏八类表单。先选在线玩家，再按名字查找角色或物品，底部预览实际指令。调整角色只列出已拥有的角色，添加时会过滤已拥有的角色。角色操作和物品发放默认指定单个。选择全部、删除离线账号及存档、停止服务均会二次确认。

- 创建账号时 UID 留空可自动分配。玩家和角色都能直接按名字找。用 `@91004` 精确找玩家，用 `#4` 精确找该玩家的角色。切换玩家时会清除原角色选择。
- 物品可按名称、小队、资源名或图标编号搜索。用空格组合关键词。粘贴完整编号如 `14/1/81/1` 或 `14-1-81-1` 可精确定位。6 项缺少原译名的个人资料标为「本地名」。
- 回到「全部指令」可输入原命令。按 Enter 发送，方向键 ↑ / ↓ 查看历史，Tab 补全唯一匹配项。按 Esc 逐层返回。
- 切到「运行日志」查看最近的服务端日志，清屏不删除文件。关掉窗口后重新打开可继续操作，手动输入的历史和回显只存在本次启动器进程中。
- 独立的 `Start-LocalServer.cmd` 与 `Start-LocalGame.cmd` 保留原交互控制台，供手动启动时使用。

### 4. First start / 首次启动

Keep the GUI open while it starts the server and client. If `Server\Resources` is missing, the server first retrieves the required public resource archive; wait for that operation to finish before treating startup as failed. Server logs are available under `Server\Config\Logs\`.

保持 GUI 打开，等待其启动服务端和客户端。如果缺少 `Server\Resources`，服务端会先获取所需的公开资源档案；完成前请不要将其视为启动失败。服务端日志位于 `Server\Config\Logs\`。

For separate starts, run the following scripts in order.

也可按以下顺序分开启动。

```text
Start-LocalServer.cmd
Start-LocalGame.cmd
```

At shutdown, close the client first, then confirm **保存并停止** in the launcher.

关闭游戏或启动器会保留服务。请先退出客户端，再到启动器里确认「保存并停止」。

## Updating an existing runtime / 更新已有运行时

Exit the client, use **保存并停止** in the launcher, close the launcher, then run the setup command with `-Rebuild`.

请先退出客户端，在启动器内「保存并停止」服务，关闭启动器，再使用同一命令加上 `-Rebuild`。

```powershell
.\Setup-LocalWorkspace.ps1 -ClientRoot 'E:\Client' -Rebuild
```

`-Rebuild` refreshes executable files, the patch DLL, the GUI and the configured client path. Player data, downloaded resources and other runtime configuration remain in place.

`-Rebuild` 会更新可执行文件、补丁 DLL、GUI 与已配置的客户端路径。玩家数据、下载资源和其他运行时配置会保留在原处。

## Repository layout / 仓库边界

| Path / 路径 | Purpose / 用途 |
| --- | --- |
| `MikuSB\` | Source code, source configuration template and tracked patch DLL / 源码、配置模板和已追踪补丁 DLL |
| Root scripts and docs / 根目录脚本与文档 | Deployment, login routing and handoff / 部署、登录路由与交接说明 |
| `data\`, `Server\`, `Patches\`, `Tools\`, captures | Ignored local client/runtime state / 被忽略的客户端与运行时本地状态 |

Never commit a client installation, downloaded resources, player database, captured traffic or generated build output. The `.gitignore` is intentionally scoped to protect those boundaries.

请勿提交客户端、下载资源、玩家数据库、抓包或生成的构建输出。`.gitignore` 已专门限定这些边界。

## Mobile terminal deployment / 移动终端部署支持

This workspace supports cross-compiling and running the local server standalone on ARM64 mobile terminal environments (e.g., Linux / POSIX user-space layers).

本工作区支持将本地服务端交叉编译并在 ARM64 架构的移动终端环境（如 Linux / POSIX 用户态层）中独立运行。

### 1. Build mobile runtime / 构建移动端运行时

Run the mobile publishing script from PowerShell:

在 PowerShell 中运行移动端发布脚本：

```powershell
.\Publish-MobileServer.ps1 -OutputDirectory Server_arm64
```

The script publishes a self-contained ARM64 runtime (`linux-arm64`) using directory deployment (`PublishSingleFile=false` to avoid loader page-alignment constraints on mobile environments), copies configuration templates, and generates an automated `start.sh` launcher.

该脚本会发布一个自包含的 ARM64 运行时（`linux-arm64`），采用目录部署形式（`PublishSingleFile=false`，以规避移动端环境下的加载器内存页对齐限制），复制配置模板并生成自动化的 `start.sh` 启动脚本。

### 2. Run on mobile terminal / 在移动终端中运行

1. Transfer the generated directory to the mobile environment.
2. In host environments lacking standard Glibc dynamic linkers, use a user-space runner (`glibc-runner` via `grun ./MikuSB`) or a container layer (`proot-distro`).
3. Ensure the required runtime environment variables are configured:
    - `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1`
    - `TMPDIR` redirected to a writable path within the local sandbox.
4. Execute `./start.sh` to start the local service listening on loopback ports.

1. 将生成的目录传输到移动终端环境中。
2. 在缺少标准 Glibc 动态链接器的宿主环境中，可配合用户态运行器（通过 `glibc-runner` 执行 `grun ./MikuSB`）或轻量容器（如 `proot-distro`）提供标准环境。
3. 确保配置了必要的运行时环境变量：
    - `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1`
    - `TMPDIR` 重定向至本地沙盒内的可写路径。
4. 执行 `./start.sh` 即可启动监听本地回环端口的服务。

## In-game center and CG gallery / 单机中心与 CG 鉴赏

The optional [client overlay](MikuSB/ClientPatch/README.md) is built separately from matching local client files. Setup leaves the game directory untouched. The gallery plays videos from the installed client. This repository contains the [Lua SDK](MikuSB/ModSDK/README.md), adapters and tests.

部署脚本只更新本地运行环境。游戏内界面需使用匹配客户端版本的[自制活动包](MikuSB/ClientPatch/README.md)。更新前请单独备份现有自制包。启用单机中心后，从大厅右上角或设置末尾打开「单机中心 → 历期招募」，可以浏览当期、常驻和往期招募。独立点播请选「单机中心 → CG 鉴赏」，也可点图鉴首页顶部的场记板。视频均来自本机客户端。「模组」只管理已安装模组，已启用的功能由作者指定分类或创建独立侧栏。模组开发、类型提示与离线调试见 [Lua SDK 0.6.0](MikuSB/ModSDK/README.md)。

## Local shop and monthly card / 本地商城与月卡

Use the matching [client overlay](MikuSB/ClientPatch/README.md) and server together. A listed game-currency price comes out of the local balance. Cash-only products are free locally. The local checkout does not initiate platform payments.

有游戏币价格的商品按折后标价扣本地余额，只有现金标价的商品显示「本地免扣」。月卡按 30 个签到日计，可续至两期。每日奖励随普通签到发放，先签到后开卡会补发当天奖励。新建存档仍默认全解锁，已有比特金、数据金和银币余额在重登时保留。

## Handoff / 交接

See [HANDOFF.md](HANDOFF.md) for the current implementation state, deployment verification record, rollback context and Windows PowerShell constraints.

当前实现状态、部署验证记录、回滚背景与 Windows PowerShell 注意事项请见 [HANDOFF.md](HANDOFF.md)。
