# 原生菜单与单机中心

`native` 把显式选用的可信 Mod 和现有本地适配组合成可审阅的 Lua 源码。它会编译检查生成结果，不执行 Mod，也不启动游戏、安装补丁或生成 PAK。完整项目的构建脚本接受可重复的 `--mod` 选项，省略时沿用原有流程。

## 在独立目录预览

在 `ModSDK` 目录运行下面的 PowerShell 命令。Python 环境见 [README](../README.md)。保留同级 `ClientPatch/adapters` 下的两个本地片段即可，不需要客户端脚本树。

```powershell
$out = Join-Path ([System.IO.Path]::GetTempPath()) ("snow-mod-" + [guid]::NewGuid().ToString("N"))
python -B .\modsdk.py native .\examples\season_browser .\examples\hello --out $out
Get-ChildItem -LiteralPath $out -File -Recurse
```

每次都指定一个尚不存在、位于 `ClientPatch` 以外的目录。输出采用 UTF-8 和 LF 换行。

| 输出路径 | 可以审阅的内容 |
| --- | --- |
| `adapters/native_menu.inc.lua` | SDK 工厂、选中的 Mod、原菜单与宿主实现。按需合入自绘目录、检索与导航 |
| `adapters/history/history.lua` | 现有历期逻辑和只读访问器 `DLC_Logic.GetOfflineModActivities()`，需要活动详情时再生成 `DLC_Logic.GetOfflineModCatalog()` |
| `adapters/movies/movie_api.inc.lua` | 声明 `game.movies` 时生成影片目录和播放接口 |
| `adapters/movies/pool_movies.inc.lua` | 声明 `game.poolMovies` 时生成卡池播放与重播逻辑 |

[CG 鉴赏](Movies.md)和原生招募可以共用资源目录。完整工程使用 `verify_center.py --movies` 回放两类输入、分类、搜索、播放、开关和退出。

[图鉴入口](../native/riki_entry.inc.lua)随影片适配一起生成。图鉴首页打开后，优先将场记板放在顶部中央，若与收藏数或分类按钮冲突则在同一行另选空位。没有合适位置时保留单机中心的直达入口。原生图鉴脚本、剧情和静态 CG 入口保持原样。回放使用客户端的图鉴脚本和模拟控件，实际摆放仍需在游戏内检查。

这些文件用于审阅和隔离回放。不要覆盖现有适配文件。完整脚本组合时，SDK 工厂需要放到 `Online.lua` 文件开头，以免作者函数意外读取外层客户端局部变量。用下文的 `extend_transforms` 完成这一步。

## 进入与返回

单机中心按每个入口的声明组织分类。管理栏只用清单中的模组名称、版本、状态和位置。自绘窗口每页最多 6 个管理项，筛选、翻页和启停都复用当前画布。经典菜单末尾可回到单机中心。如果没有组合中心或中心不可用，兼容入口名为「扩展功能」。

- 选用 [snow.center](../mods/solo_center/main.lua) 时，大厅快捷按钮和设置末尾直接打开「单机中心」。游戏的独立 `Screen` 实例管理焦点、返回和关闭。[自绘控件](../native/canvas.inc.lua)建好后移除这个实例的旧筛选背景，添加覆盖整个视口的遮罩。其他窗口和官方蓝图保持原状。
- [目录](../native/catalog_custom.inc.lua)使用 1600 × 896 逻辑单位，按可用范围等比缩小。每页最多 24 项。七个以内的分类直接显示，更多分类每组六个。若当前版本缺少必要控件，当前登录内跳过后续自绘尝试，采用[原生多行列表](../native/catalog_native.inc.lua)或[分级列表](../native/catalog_simple.inc.lua)。重新登录后会重新检测。
- 只选用入门示例时，两个入口仍打开原先的「单机玩法」。原菜单检查本机会话、主界面、引导、功能屏蔽和待处理请求。至少一个扩展可用时才在末尾增加「扩展功能」，已有入口顺序不变。
- 普通 Mod 的 `showList`、`showDetail` 和分类目录共用[列表与正文页](../native/pages.inc.lua)。原菜单顺序可在「其他玩法 → 经典菜单」查看。左下返回上一级，右上「×」退出整组页面。完整说明、进度和回执在[阅读页](../native/reader.inc.lua)分页。切期、领取、扣款等确认沿用客户端的 `MessageBox`。
- 「历期速览」复用 `GetOfflineSeasons()` 的可见范围和顺序，以原生 `seasonName` 本地化名称，按原菜单读取当前期。只交给扩展 `id`、`name`、`hasMain` 和 `current` 四个字段的副本。详情返回列表不会重新取数，再次点开入口才读取新快照。浏览期间不调用切期接口。
- 原菜单会话失效时，运行时清理页面和已加载扩展。旧窗口排到下一帧的回调不能带入新会话。再次进入时重新加载。安装或移除扩展时需重新组合源码。已安装的模组可以直接在管理栏启停。

## 自定义界面与资源

画布用 `UImage` 画色块，`UTextBlock` 显示文字，`UButton` 处理点击。将设计颜色从 sRGB 转为线性 RGB 后按色值缓存。输入、选择和翻页复用原有网格。不会打开编辑弹窗、加载网页或访问远端图片。

[输入控件](../native/search_field.inc.lua)保留同一个可见的 `UEditableTextBox`，文字、光标、选区和输入法都由它绘制，最多 64 字。能读回深色前景时使用白底和蓝色焦点框，日志为 `input=native`。前景不可验证时使用深底和青色焦点框，日志为 `input=native-dark`。控件公开焦点查询时每 100 毫秒采样一次，边框仅在状态变化时重绘。缺少查询接口时保留原生焦点样式，在首次编辑和提交事件中同步边框。日志不记录搜索内容。

一次访问共用一个 `Screen`。[页面转交](../native/catalog_native.inc.lua)在下一帧接收一次选择，保留原有控件，替换当前数据与回调。日志中 `center.canvas ready` 代表首次挂载，`swap` 代表原地切页。等待回执时锁定重复提交，关闭窗口后忽略晚到的答复。临时压栈后恢复原有页面。原生确认框、实际玩法和退出中心各自有独立的窗口生命周期。

内置中心点开「历期 DLC」详情时，宿主按可见期号读取[章节、试用与商店](../native/catalog_data.inc.lua)，优先选本期主线概念图，再选同版本活动关卡图，最后尝试活动入口图。只有已安装的本地图片参与加载。`center.detail picture=level` 表示关卡图，`activity` 表示入口图，`none` 会改用全宽正文。只在第一页放图，图片保留原始比例。资源路径、底层表和回调均留在宿主。

[大厅入口](../native/lobby.inc.lua)只处理本机协商成功后当前大厅的按钮实例。保留原始命中区、点击回调和红点，在同一个父层绘制蓝色活动条、青色竖线、白色四格和文字。右侧以 28 段透明度渐隐，悬停和按下只改变底色。断线时解绑并恢复旧图层。带本地化的标题优先用 `ManualSetText` 直显中文，避免自动添加 `ui.` 前缀。

### DLC 详情与招募图鉴

[阅读器](../native/reader.inc.lua)只对内置中心提供的可见 DLC 期号增加页签。剧情显示[开篇梗概](SeasonStorySources.md)和本期主线、剧情章节。进入卡片和大图时保留同一个 `Screen`、编辑器和选中项。[图鉴](../native/season_gallery.inc.lua)按筛选分别记录页码，复用六个卡位，返回列表时释放本次索引。

[索引生成器](../tools/season_links.py)按活动组和下一期起始试用划分时间段，从试用编队反查角色和武器。只纳入有正权重且有对应 UP 标记的直池。自选入口通过实际子池核对，忽略父级的占位掉落。相同目标、保护类型、名称和掉落表的复刻合并。生成文件仅含编号、目标键和表名。更新本机配置时，先在 `ModSDK` 目录检查差异，核实后加 `--write` 重建并复查。

```powershell
python tools/season_links.py ../../Server/Resources
python -B -X utf8 -m unittest discover -s tests -p "test_season*.py" -v
```

[运行时查询](../native/season_pools.inc.lua)在打开「招募图鉴」或「当期招募」后才读取 `Gacha.GetPoolCfg`。搜文字时按需缓存推荐对象和卡池名称，不解析掉落表。物品按四段模板编号合并。重复转化、武器附赠和特选累计奖励来自 `Item.Character2Piece`、`Gacha.tbWeaponExtra` 和 `Gacha.tbGachaAccumulateBox`。浏览不会读取个人保底或修改选择。

[卡池列表](../native/season_picker.inc.lua)用名称键、保护类型和有序掉落表匹配 `Gacha.tbGacha` 中的直接池。图鉴里合并的复刻在列表中逐个显示真实编号。附加奖励按转化对象、附赠对象或累计类型关联。只有点「查看池内」才整理该池的直接掉落，推荐标记以当前池为准。

「打开招募」仅供内置 `snow.center` 的可见期次使用。宿主先检查原窗口、当前场景、`game.navigation` 和目标配置，再调用本地适配器 `Gacha.OpenOfflinePool(id)`。它只接受本次请求对应的实例和目标。超时、缺池或窗口失效不会转到默认池。普通 Mod 不能借此传入任意卡池编号。独立 SDK 的原生片段需要配套的招募适配器才能执行这个按钮，离线演示只模拟打开。

关卡配图从实际关卡和复刻归属取值。已确认缺底图的本地化入口不传给纹理加载器，改用核验过的同一期直接图。用期次封面代替关卡原图时，正文会标注来源。

[图像解析](../native/season_images.inc.lua)使用客户端的 `Resource.GetPaintingID` 和本地资源映射。角色卡片优先 P5，来源大图优先 P4，武器优先 P7。缩略图和大图共用[画刷与蒙版逻辑](../native/season_art.inc.lua)，按画刷的实际宽高等比内接。提取物的 `Icon` 只是底框，`EXIcon` 提供人像。可见提取物按需借用未挂载的原生物品控件中的 `PanelPiece`，换页时复用。无法取得蒙版时改用人像，连人像也缺失时显示文字。

[物品详情](../native/season_preview.inc.lua)只接收宿主生成的卡片。主区域调用游戏的 `UI.Open("ItemInfo", g, d, p, l, 1)`，不传背包实例、商城参数或培养回调。保持游戏自己的获取途径按钮。原窗口仍在，返回时不重建列表。若以 Top 类型打开且默认不响应 Esc，只让这一个预览实例支持 Esc。原生详情不可用时转到同一项的来源页。底行「来源 ›」始终直接打开来源页。

实机排查时可对照以下日志。画刷绑定成功只能确认加载路径，图片实际显示仍需在客户端检查。

| 日志 | 可核对的内容 |
| --- | --- |
| `center.gallery` | `pools` 为本地关联版本数，`skipped` 为无法核对的版本或模板数。`pictures` 为已绑定的图片数与卡片数，`masks` 为已叠加原生蒙版数与本页提取物数。 |
| `center.art` | 各角色、武器类型和道具图源首次加载时记录画刷宽高，区分卡片与大图。 |
| `center.preview` | `window=ItemInfo` 表示原生物品窗口已经打开，`window=sources` 表示回退到同一张卡片的来源说明。 |
| `center.detail` | 剧情页期号、大图类别和详情图类型。 |
| `center.pool` | 列表记录期号、筛选类型和本地编号数量。`requested=1` 仅表示已发起目标编号的招募请求，实际打开结果还需核对原生窗口。 |
| `center.input` | 编辑器关闭时汇总焦点、编辑与回车。缺少焦点查询或焦点持续时间太短都可能出现 `focusSeen=0`。日志不含输入内容，无法判断光标位置。 |

给 Mod 作者开放的是 [`showCatalog` 等声明式接口](API.md)，控件创建留在宿主。需要改通用布局时，先更新[组件与原型](../ui/solo_center/README.md)，核对布局，再同步画布数值和回放用例。

## 维护者接入

完整工程中，先取 `ClientPatch/build_client_scripts.py` 返回的变换表，再按下面的方式组合。已有的 `compose()` 继续走原流程。SDK 不会在进程内改写构建器的全局注册表。下面的例子在内存里检查两份完整候选脚本。

```python
import sys
from pathlib import Path
import modsdk_core as core
import modsdk_native as native

sys.path.insert(0, str(native.CLIENT_PATCH))
from build_client_scripts import transforms

mods = core.load_project(["examples/season_browser", "examples/hello"])
steps = native.extend_transforms(transforms(), mods)
source = Path("../../Tools/Current_PAK_Extract/Game/Content/Script")
lua = core.make_lua()
for name in (native.ONLINE, native.LOGIC):
    group, transform = steps[name]
    candidate = transform((source / name).read_text(encoding="utf-8-sig"))
    core.check_lua(lua, candidate, "@" + name)
    print(group, name)
```

`extend_transforms(transforms(), [])` 保留全部原变换。显式启用时只扩展 `Launch/Online/Online.lua` 和 `DLC/DLC_Logic.lua`。两项都先执行原变换，再要求原始本地片段完整、唯一地出现。若脚本版本不匹配或重复接入，检查会报错。更新时先比对这两处源码。只对可信的本地 Lua 使用这个功能，同进程运行无法隔离恶意代码。

## 验证

一般开发和便携包使用下面的独立测试。它在 Lua 5.3 中执行现有菜单、历期片段与两个示例，替换界面、时钟、事件和玩家数据。测试覆盖菜单顺序、能力缺失、跳号与本地化、重登、重复回调、开窗失败、只读快照和输出目录保护。

```powershell
python -B -m unittest discover -s tests -p test_native.py -v
```

完整工程可另用 [verify_client.py](../native/verify_client.py) 在内存中组合并编译全部明文脚本。第一项参数是已经准备好的 `Game/Content/Script` 目录。可选的 `--review` 会导入指定目录的 `review.py`，只传入可信的本地回放工具目录。省略该参数可单独检查组合和编译。

```powershell
python -B .\native\verify_client.py '..\..\Tools\Current_PAK_Extract\Game\Content\Script' `
  --review '..\..\Tools\activity-art-audit\deep-client-20261227\native_review'
```

本地 2.4.0 基线验证包含 97 个脚本。额外回放采用模拟引擎、合成期次和实际界面 Lua，覆盖桌面与触屏的自绘窗口、画布中断、原生多行、分级选择和经典入口。用例检查同窗输入、跨页选择、详情与回执翻页、返回原查询、重新登录、重复操作以及取消确认。用于验证进度页的模拟查询单独计数，浏览不应发出写入或扣款请求。实际像素观感、输入法和手柄仍需实机检查。

在完整工作区里，可从 `ModSDK` 目录生成一份包含单机中心和历期速览的预览，另用原始控件脚本回放。下面的输出目录每次新建。便携版只提供本地片段，完整客户端脚本和构建工具需由维护者自行准备。

```powershell
$scripts = '..\..\Tools\Current_PAK_Extract\Game\Content\Script'
$review = '..\..\Tools\activity-art-audit\deep-client-20261227\native_review'
$out = Join-Path ([System.IO.Path]::GetTempPath()) ("snow-center-" + [guid]::NewGuid().ToString("N"))
python -B .\modsdk.py native .\mods\solo_center .\examples\season_browser --out "$out\fragments"
python -B .\native\verify_center.py $scripts --review $review
python -B ..\ClientPatch\build_client_scripts.py $scripts "$out\review" --stage "$out\stage" `
  --mod .\mods\solo_center --mod .\examples\season_browser
```
