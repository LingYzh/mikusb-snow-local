# 离线活动客户端补丁

`Patch_OfflineActivities-WindowsNoEditor_1000_P.pak` 覆盖当前客户端的活动配置、活动页、特别邀请模板和两种短签模板。使用本机已准备的活动表和脚本。原表有 456 条记录，其中 421 条公开，35 条隐藏。两种地区配置分别能识别 420 和 418 条公开记录。

公开活动统一使用固定离线时间窗 `2025-01-01 04:00` 至 `2035-12-31 04:00`（UTC+8），并取消客户端条件、关闭标记及领奖后隐藏标记。原本无页签的 7 条活动归入常驻；原本页签 3 的限时角色活动归入限时。对应 ID 清单生成在 `GameServer/Game/Activity/offline_activity_ids.json`，由服务端登录同步使用。

妮塔活动 ID 283 的直接邀请发放本体与一把专武。已有本体和专武的存档可从活动页直接进入小游戏。其余活动奖励按 `nita_monopoly/tree` 配置领取。

## 单机中心与 Lua Mod SDK 0.6.0

当前自制包显式启用了[单机中心](../ModSDK/docs/Center.md)、[历期速览](../ModSDK/examples/season_browser/main.lua)和[CG 鉴赏](../ModSDK/docs/Movies.md)。本机登录后从大厅右上角或游戏设置末尾进入。「模组」查看安装和启停状态。已启用的功能按作者声明出现在对应分类。「其他玩法」提供历期速览。模组列表、同窗搜索、详情、进度和 DLC 内容选择共用自绘窗口，游戏原有的确认流程不变。「其他玩法 → 经典菜单」保留原菜单顺序。HTML 只供作者离线预览。重建时在 `build_client_scripts.py` 命令后增加 `--mod ../ModSDK/mods/solo_center --mod ../ModSDK/examples/season_browser --mod ../ModSDK/mods/cg_gallery`，具体路径见[构建和回放说明](../ModSDK/docs/Native.md)。

## 本地商城与月卡

建议同时更新服务端和自制活动包。收到本地会话标识后，商品列表、详情和购物车按同一份价格表显示。断线或换号会还原原始价格。只有现金标价的商品可在本地免扣领取，有游戏币价格时按有效折扣扣款。购买和兑换失败时不会播放购买成功提示。背包空间不足、重复外观、缺少配件对应的皮肤或价格已变化时，整单撤销。礼包和同一购物车中的皮肤也可作为配件的主体。

月卡消耗 30 比特金，立即获得 300 数据金。有效期为 30 个签到日，按北京时间每天 04:00 换日，包含开卡当天，最多持有两期。每日普通签到加赠 90 数据金、1 份体力补给和 1 张萤星卡券。当日先签到再开卡会补发一次，续期不会重复发放。全解锁存档中已满的签到材料只补到上限，其他奖励仍可领取。没有有效期记录的旧商品次数不会自动折算成新月卡。

月卡活动中的皮肤可单独领取一次。缺少加赠列表的客户端可从月卡说明进入活动，已拥有的皮肤不会重复入包。普通轮换商店的手动刷新使用表内价格与次数，打开商店和日、周、月到期自动换货免费。历史活动商店保留原有进度。

在安装了 Lupa 的 Python 环境中，从 `MikuSB` 目录运行以下回放。它只读取匹配版本的客户端脚本和服务端资源，所有购买请求都留在内存中。

```powershell
python -B -X utf8 'ClientPatch\verify_mall.py' '<Game\Content\Script>' '<Server\Resources>'
```

## 2.4.0 的本地适配

未选用中心时，大厅问卷按钮与游戏设置末尾共用「单机玩法」。菜单仅在本机协商完成后出现。前四项依次是体力补给、基地总览、历期 DLC 和历期招募。活动按原表提供 24 个期次，第 1 至 4 期缺少主题首页，可直达章节、试用和商店。选期写到本机账号，选择「恢复默认期」后继续跟随日期。招募沿用原生页面，10 页共 192 个有效池位，已达次数上限的新手池按原条件隐藏。

默认启用「CG 鉴赏」1.3.0。片库结束播放或中途退出后恢复来源页选曲，保留自选曲和互动皮肤的音乐设置。从「单机中心 → CG 鉴赏」或图鉴首页顶部的「CG 鉴赏」按名称选片，可在「模组」启用或停用。启用时，本机招募页每次切入带有匹配影片的卡池都会从头播放 CG。右侧重播在播放中和结束后都可用，切池、翻页或关闭会停止之前的播放。角色和武器在影片自然结束后才恢复原有动态立绘或展示帧，「中庭炉心」保留完整循环。自选池跟随实际选中的子池，不改变抽取目标、保底或存档。

片库新增主线、活动、首领过场和过场另版四栏。视频从本机读取，配音按已确认的时间点播放。全屏时隐藏控制栏，点击或按 Esc 返回原播放器。过场点播不会进入战斗、写入剧情进度或影响当期卡池。SDK 的影片目录、搜索、声音来源及离线回放命令见[使用说明](../ModSDK/docs/Movies.md)。

当前 Windows 资源中有 68 段卡池基础影片和 19 个同名版本文件，对应 192 个池位中的 190 个。「常守之誓」与「启程集结」没有匹配影片，沿用原画面。适配只在本机目录生效，遵循客户端版本判断及资源路径选择，不改抽卡出货动画。参见[逐池清单](../../Tools/SoloCenter-20261227/movie-0130/pools.csv)、[自选池映射](../../Tools/SoloCenter-20261227/movie-0130/choices.csv)、[影片索引](../ModSDK/native/movies.json)和[完整播放逻辑](../ModSDK/native/pool_movies.inc.lua)。

招募记录保存本机成功抽取的结果，按保底组列出 91 天内最近 200 条。活动商店复用第 33 期的原生部件，覆盖 48 个独立页签。第 35 和 36 期共用的商品按相同编号累计。荣誉冲突支持 48 场，弑神斗场在有映射的 11 个活动期提供上下半期，前 10 组仅提供个人演练。

原有自制包的 33 个条目中，31 个保持原样。`Launch/Online/Online.lua` 在原训练和首领逻辑上接入菜单，`UMG/Activity/Widgets/uw_activity_template09.lua` 增加历史入口联动。服务端、启动器和自制包分别有恢复副本。只回退自制包会失去新增的游戏内入口、关卡失败提示和绘梦沙盘等适配。参见[验收与回退](../../Tools/activity-art-audit/deep-client-20261227/Verification.md)。

### 沿用的 2.3.0 功能

基地布置从客户端读取实际行列数，水枪剧情在成功结算后记录引导。进击行动的「险境边缘」使用现有教学地图和试用编队。房间转换先等本房退房回执。世界首领的本地邀请在主界面确认，只登记个人任务。

## 生成与检查

客户端更新后，使用同一版本已准备好的活动配置、试用表和可读脚本。先在独立目录生成候选，任何一处脚本定位失败都要检查新版本调用关系。保留正在使用的旧包，输出路径另选空目录。

```powershell
python 'ClientPatch\build_offline_activities.py' '<new extracted activities.txt>' `
  'ClientPatch\OfflineActivities\Game\Content\Settings\activity\activities.txt' `
  'GameServer\Game\Activity\offline_activity_ids.json' `
  --trials '<new extracted gacha_try.txt>' `
  'ClientPatch\OfflineActivities\Game\Content\Settings\activity\gacha_try\gacha_try.txt' `
  --energy-graph '<new extracted activity\energy_exchange\graph.txt>'

python -B 'ClientPatch\build_client_scripts.py' '<new extracted Game\Content\Script>' `
  '<separate review directory>' `
  --stage 'ClientPatch\OfflineActivities\Game\Content\Script' `
  --mod 'ModSDK\mods\solo_center' --mod 'ModSDK\examples\season_browser' --mod 'ModSDK\mods\cg_gallery'

& 'D:\Snow\Tools\repak\repak.exe' pack --version V8B --mount-point '../../../' `
  'ClientPatch\OfflineActivities' `
  '<new output directory>\Patch_OfflineActivities-WindowsNoEditor_1000_P.pak'
```

脚本补丁取消登录时自动弹出的“特别邀请”和签到，活动本身仍可从活动页进入。短签在活动页领奖后刷新领取标记并显示奖励。切换活动后，加载完成的背景只更新当前活动。特别邀请的立绘按原图比例显示，缺少皮肤映射时使用模板的通用按钮和名牌。

斑斓漫想（69）的活动页蓝图绑定 `umg_weeksign4`，独立签到窗使用 `umg_weeksign5`。两者都隐藏缺图控件并在切到有图的活动时恢复。活动使用模板背景和本地化文字标题，原背景、艺术字和立绘需要对应版本的资源包。羽蜕（97）的 DLC07 背景缺失，使用安装包内 DLC10 的同一主题邀请背景、立绘、按钮和名牌。DLC10 的本地化标题仍指向现有的 DLC07 标题贴图。

已核对 421 项公开活动的配置，共 1,006 处图片引用，覆盖活动背景、图标、标题、配图、短签配图及邀请皮肤。53 个本地化图片索引另行核对了默认纹理，其中仅斑斓漫想的默认标题纹理缺失。

候选包使用 V8B，挂载路径为 `../../../`。核对解包条目、活动索引和脚本回放后，退出游戏并保存停止服务，备份原有同名自制包。游戏目录只替换 `data\game\Game\Content\Paks` 里的这一个自制包，保留所有官方文件。服务端和启动器使用同一发行版。

活动 614、615、617 的试用角色分别为 118、105、119，已核对客户端和服务端现有的角色配置及试用关卡。`offline_gacha_try_additions.json` 同时用于生成客户端试用表和编译服务端活动索引。

「契影定格」调用基地现有的摄影棚确认和传送流程，按钮外观由补丁补齐。暖调闲聚和恋风漪岸使用客户端同主题活动配置提供的按钮贴图和目的地。

可以重新生成逐项静态核对表。表中的试玩项需要进入游戏确认。

```powershell
python 'ClientPatch\audit_offline_activities.py' '<extracted Game\Content>' `
  '<server Resources>' '<installed UI asset index>' '<output .tsv>' `
  --art-review '<activity image reference audit.tsv>' `
  --trial-spine-index '<installed Spine/Hero asset index>'
```

体力兑换按当前活动 ID 同步余额和领奖记录。奖励图按客户端 `graph.txt` 的实际列生成，保留分叉前的空单元格。体力兑换和拼图按关卡配置的体力成本累计活动进度，离线战斗继续使用原有的体力余额行为。

月签按 UTC+8 每月首日 04:00 换月，短签继续按已领取天数推进。当前公开签到配置均未设置补签货币。启动器的「单机玩法 → 补签」按两次成功签到间的缺口，每期每天免费补一次。历史日历在没有正在进行的配置时展示最近一期原始日期。

新人七天乐已接入单项任务、阶段和一键领奖。部分任务需要接入对应的玩法事件。常规委托总奖励、充值资格和限时租借的回收流程仍需继续核对。
