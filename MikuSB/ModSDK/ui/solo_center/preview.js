/* 本地作者预览。演示数据和页面操作均与游戏隔离。 */
(() => {
  const ui = SoloUI;
  const main = document.getElementById("preview");
  const fixture = document.getElementById("fixture");
  const params = new URLSearchParams(location.search);
  const mode = params.get("mode") || "native";
  fixture.value = params.get("case") || "default";
  if (!fixture.value) fixture.value = "default";
  const sample = fixture.value;
  fixture.hidden = ["entry","kit","riki"].includes(mode);
  const link = (target, data = sample) => `?mode=${target}&case=${data}`;
  document.querySelectorAll(".preview-bar a").forEach(a => {
    const target = new URL(a.href).searchParams.get("mode");
    if (target === mode) a.setAttribute("aria-current", "page");
    a.href = link(target);
  });
  fixture.onchange = () => location.search = link(mode, fixture.value);

  function season(id, name, hasMain, current = false) {
    return {
      label: `第 ${id} 期 · ${name || "未命名活动"}`, short: `第${id}期`, keywords: name + (hasMain ? " 有主题首页" : " 无主题首页"), current,
      subtitle: hasMain ? "有主题首页 · 3 个章节 · 2 项角色试用 · 活动商店" : "无主题首页 · 关卡 · 角色试用",
      detail: "需解锁 DLC 功能，且该活动仍在可见列表中。\n进入后可查看已开放的内容，关卡与试用另有解锁条件。",
      action: current ? "进入本期" : "切换并进入", dlc:{}
    };
  }
  const fixtures = {
    default: [
      [36,"暖风拂境"], [35,"落日余晖"], [34,"流光假日"], [33,"巡夜之约"], [32,"雪境长歌"], [31,"星夜微光"],
      [30,"春日来信"], [28,"遥远旅途"], [27,"迷途海岸"], [26,"夜航指南"], [25,"光与影"], [24,"永昼"],
      [23,"极光彼岸"], [11,"白昼航线"], [10,"极夜行动"], [9,"海港往事"], [8,"清晨序曲"], [7,"雪原演练"],
      [6,"约定之地"], [5,"林间小屋"], [4,"冬季行动"], [3,"复归航线"], [2,"旧日来信"], [1,"初次集结"]
    ].map(([id, name]) => season(id, name, id > 7, id === 36)),
    tools: Array.from({length: 72}, (_, i) => season(72 - i, "雪原演练", i < 65, i === 0)),
    edge: [season(42,"",true), season(38,"漫长极夜中的群星来信 🌌 穿越雪线与海岸，重返最初约定的那一天。当第一缕晨光越过废弃的观测站，我们循着旧地图上的标记一路向北，沿途点亮沉寂已久的信号塔，直到最后一封迟来的信抵达港口。",true,true), season(5,"",false)],
    empty: []
  };
  const page = {
    kind: "catalog", title: "单机中心", group: Number(params.get("group")) || 1,
    index: ({edge: 2, tools: 25})[sample] || 1,
    query: params.get("query") || ({"search-role":"胧嫣", "search-weapon":"潮声回廊", focus:"10", "focus-dark":"10", search: "来信", miss: "月球来信", tools: "演练", child: "36"})[sample] || "",
    groups: [
      { label: "历期 DLC", placeholder: "搜索期号、名称、推荐角色或武器", empty: "暂无可见期次", rows: fixtures[sample] || fixtures.default },
      { label: "历期招募", rows: [
        {label: "当期、常驻与往期卡池", short: "卡池目录", subtitle: "可查看招募记录，打开目录不会抽取。", keywords: "招募 卡池 记录",
          detail: "需解锁招募功能。可在原页面浏览卡池名单及招募记录。", action: "打开卡池目录"}
      ]},
      { label: "其他玩法", rows: ["体力补给","基地总览","通行证","补签","棋盘任务","世界首领"].map(label =>
        ({label, subtitle: "本机玩法", detail: "登录后在大厅打开。具体要求和当前进度请在原菜单中查看。", action: "打开"})) },
      {label: "模组", placeholder:"搜索模组名称或 ID", empty:"没有可管理的模组", rows:[]}
    ]
  };
  // 只有作者样例含模拟子页。导出工具保留 Mod 提供的首个目录快照。
  Object.assign(fixtures.default[0], {
    previewArt: "coast",
    detail: [
      "可直接进入当前期。各项内容以游戏内解锁条件为准。",
      "",
      "活动章节",
      "第 36 章　剧情 · 15 项，首项「雾影迷踪」",
      "第 37 章　危机洞察 · 6 关",
      "第 38 章　霜痕街区 · 6 关",
      "",
      "独立主线　第 29 章 · 19 项，含「桃溪处」「火种」等",
      "角色试用　胧嫣 · 瑞狐 · 2 项",
      "活动商店　拂风驿站",
    ].join("\n")
  });
  Object.assign(fixtures.default[14], {
    subtitle: "有主题首页 · 1 个章节 · 2 项角色试用 · 活动商店",
    detail: [
      "确认后将切换并保存选期。各项内容以进入后实际开放情况为准。",
      "",
      "复刷关卡　6 关，从「光隙留影 · 简单」至「光隙留影 · 深渊」",
      "独立主线　第 17 章 · 18 项，含「夜魇与她」「巧夺」等",
      "角色试用　薇蒂雅 · 龙舌兰 · 2 项",
      "活动商店　特营集市",
      "",
      "进入条件　需解锁对应功能，关卡以游戏内开放状态为准。"
    ].join("\n")
  });
  // 章节名和三位角色名用于校对长度。梗概、来源、编号与推荐关系均为合成样本，不标示官方日期。
  const drops = [
    ["a","胧嫣 · 瑞狐","角色","jade","风过山林","",true],
    ["b","克罗瑞娜 · 绯月","角色","crimson","月照海岸","",true],
    ["c","米娅 · 星彩","角色","violet","星途回响","",true],
    ["a","潮声回廊","武器","blue","回声工坊","",true],
    ["d","落日序曲","武器","bronze","黄昏信使","",true],
    ["e","林间微光","武器","mint","远山补给","",true],
    ["f","极光观测站特别纪念型 · 折叠式长程信标","武器","blue","极光观测站联合实验室特别招募计划","",true],
    ["g","旅途初晴","角色","","山海同行","",true],
    ["a","胧嫣 · 瑞狐","角色","jade","海岛相约","",false],
    ["a","胧嫣 · 瑞狐","角色","jade","风过山林","",true],
    ["h","南风","角色","jade","旅途伙伴"],
    ["i","逐日","角色","crimson","旅途伙伴"],
    ["j","冬星","角色","violet","旅途伙伴"],
    ["k","风信标","武器","blue","营地补给"]
  ].map(([id,label,kind,art,pool,date,featured]) => ({id,label,kind,art,pool,date,featured}));
  const rewards = [
    ["提取物·里芙-狂猎", "重复角色转化", "里芙·狂猎", 60, "重复获得角色「里芙 · 狂猎」时转化", "用于提升对应角色的能力。"],
    ["特选补给箱", "累计奖励", "特选武器 130 次", 1, "在特选武器招募中累计招募 130 次后获得", "可打开并选择一份补给。"],
    ["嘉奖识别码", "武器附赠", "橙色武器", 25, "获得橙色武器时附赠", "可在循环中心兑换稀有物资的凭证。"],
    ["提取物·安卡希雅-辉夜", "重复角色转化", "安卡希雅·辉夜", 60, "重复获得角色「安卡希雅 · 辉夜」时转化", "用于提升对应角色的能力。"],
    ["远行补给箱", "累计奖励", "联合观测站特选武器 130 次", 1, "联合观测站特选武器招募累计 130 次后获得", "供长途调查使用的补给。"],
    ["配给识别码", "武器附赠", "蓝色武器", 25, "获得蓝色武器时附赠", "可在循环中心兑换补给。"]
  ];
  for (let i = 1; i <= 54; i++) {
    const [label,bonus,shortPool,quantity,pool,intro] = rewards[(i-1) % rewards.length];
    drops.push({id:"s" + i, kind:"道具", label:i <= 6 ? label : "补给晶片 " + i,
      bonus, shortPool, quantity, pool, intro, art:i === 1 ? "jadeShard" : i === 4 ? "violetShard" : i % 5 ? i % 2 ? "ice" : "gold" : ""});
  }
  for (const id of ["s3","s5"]) {
    const reward = drops.find(drop => drop.id === id);
    for (let i = 2; i <= (id === "s3" ? 38 : 2); i++) {
      drops.push({...reward, pool:reward.pool + " · 第 " + i + " 组"});
    }
  }
  for (let i = 1; i <= 46; i++) {
    drops.push({id:"w" + i, kind:"武器", label:"观测装备 " + i, pool:"常驻武器招募",
      art:["mint","bronze","blue"][i % 3]});
  }
  // 同一件物品横跨多个来源，详情本身也可以翻页。
  for (let i = 1; i <= 13; i++) drops.push({...drops[6], pool:"远行补给 · 第 " + i + " 组"});
  // 由演示期次内的推荐样本和普通成员组成卡池。复刻名称允许相同，本地编号唯一。
  const unitKey = row => row.kind + "/" + row.id;
  const featured = new Set(drops.filter(row => row.featured).map(unitKey));
  const common = drops.filter(row => !featured.has(unitKey(row)) && row.kind !== "道具");
  const seen = new Set();
  const banners = [];
  const linkedDrops = [];
  for (const row of drops) {
    const key = [unitKey(row),row.pool].join("/");
    if (!featured.has(unitKey(row)) || seen.has(key)) continue;
    seen.add(key);
    const i = banners.length;
    const mode = i % 2 ? "特选" : "标准";
    const id = 360101 + i;
    const name = row.pool.split(" · 第 ")[0];
    const ordinary = common.filter(other => other.kind === row.kind);
    const rotate = i * 5 % ordinary.length;
    const members = [row,...ordinary.slice(rotate),...ordinary.slice(0,rotate)].slice(0,11);
    banners.push({id,name,mode,kind:row.kind,focus:row.label});
    members.forEach((entry,index) => {
      linkedDrops.push({...entry,poolId:id,featured:index===0,shortPool:name,
        pool:`${mode} · ${row.pool}　#${id}`});
    });
  }
  // 附加奖励可能由多个池的行为触发。只保留有关联依据的编号，不混入普通成员。
  for (const reward of drops.filter(row => row.kind === "道具")) {
    const related = reward.bonus === "累计奖励" ? banners.filter(b => b.mode === "特选" && b.kind === "武器") :
      reward.bonus === "武器附赠" ? banners.filter(b => b.kind === "武器") : [];
    linkedDrops.push({...reward,relatedIds:related.map(b => b.id)});
  }
  const edition = fixtures.default[0];
  const names = Array.from(new Set(banners.map(b => b.focus))).join(" ");
  edition.keywords += " " + names + " " + names.replace(/[·・]/g,"");
  fixtures.default[0].dlc = {
    story:"海岸上空接连出现反常的雾带，许久没有点亮的灯塔也传来了断续的信号。为查明信号的来历，小队沿着旧航线走访港口，寻找曾在这里值守的观测员。",
    origin:"荒城栖花 · 第 36、37 章",
    chapters:["第 36 章　剧情 · 15 项，首项「雾影迷踪」","第 37 章　危机洞察 · 6 关",
      "第 38 章　霜痕街区 · 6 关","独立主线　第 29 章 · 19 项，含「桃溪处」「火种」等"],
    drops:linkedDrops, banners, byTrial:true
  };
  fixtures.default[14].dlc = {
    story:"长夜笼罩观测站，原定返航的队伍迟迟没有传来消息。循着雪地里留下的路标，调查小队向最后一次收到联络的地方出发。",
    chapters:["复刷关卡　光隙留影 · 6 关","独立主线　第 17 章 · 18 项，含「夜魇与她」「巧夺」等"]
  };
  fixtures.default[1].dlc = {drops:drops.slice(0,5).map(item => ({...item,featured:false,date:""}))};
  const examples = {
    illustrated:[1,0], plain:[15,0], story:[1,1], "story-plain":[15,1],
    recruit:[1,2], "recruit-last":[1,2,0,1], "recruit-empty":[15,2],
    "recruit-uncertain":[2,2], "recruit-many":[1,2,3,7], "recruit-bonus":[1,2,3,0],
    banners:[1,2], "linked-banners":[1,2,0,1,6], members:[1,2], "member-source":[1,2], "pool-open":[1,2],
    inspect:[1,2,0,0,3,false,true], "inspect-extract":[1,2,3,0,0,false,true],
    "inspect-long":[1,2,0,1,6,false,true],
    "bonus-item":[1,2,3,0,2], item:[1,2,0,1,6], image:[1,0,0,0,null,true]
  };
  if (examples[sample]) {
    const [index,tab,filter,sheet,item,zoom,inspect] = examples[sample];
    page.index = index;
    page.previewReader = true;
    page.previewDlc = {tab,filter,sheet,item,zoom,inspect,route:sample};
  }
  fixtures.default[0].children = {
    label: "第 36 期 · 暖风拂境", placeholder: "搜索本期内容",
    rows: [
      {label:"主题首页", subtitle:"查看本期活动与可用入口", detail:"活动开放情况以游戏内解锁条件为准。", action:"打开首页"},
      {label:"活动章节", subtitle:"3 个章节", detail:"进入章节后可查看关卡与解锁条件。", action:"查看章节"},
      {label:"角色试用", subtitle:"2 项角色试用", detail:"选择可用的角色体验关卡。", action:"查看试用"},
      {label:"活动商店", subtitle:"拂风驿站", detail:"打开商店不会购买商品。", action:"查看商店"}
    ]
  };
  page.previewChild = sample === "child";
  page.previewFocus = sample === "focus" || sample === "focus-dark";
  page.darkField = sample === "focus-dark";
  const other = page.groups[2].rows;
  Object.assign(other[1], {
    action: "查看进度", subtitle: "基地进度与入住情况", detail: "可刷新当前状态，查看可领取的内容。",
    report: {label:"基地进度", context:"本地状态", refresh:true, empty:"暂无基地进度。请刷新状态或返回菜单。",
      detail: sample === "progress-empty" ? "" : [
        "基地等级　12 级",
        "当前经验　860 / 1200",
        "已开放房间　6 间",
        "已入住房间　4 间",
        "可安排入住　2 间",
        "",
        "今日任务　3 / 5",
        "可领取奖励　2 项",
        "待办事项　查看已完成的基地任务",
        "刷新仅查看状态，不会领取奖励。"
      ].join("\n")}
  });
  if (sample === "receipt" || sample === "receipt-last") {
    other.push({label:"本地回执", subtitle:"查看保存在本机的记录", detail:"逐页查看反馈内容。", action:"查看回执",
      report: {label:"反馈记录", context:"其他玩法", detail:[
        ...Array.from({length:20}, (_, i) => `记录 ${23 - i}　${["已查看基地进度","已查看今日任务","已打开活动目录"][i % 3]}`),
        "记录 3　已查看补给状态", "记录 2　已打开基地总览", "记录 1　已查看通行证进度"
      ].join("\n")}});
  }
  if (["progress","progress-empty","receipt","receipt-last"].includes(sample)) {
    page.group = 3;
    page.index = sample.startsWith("receipt") ? other.length : 2;
    page.previewReport = true;
    page.previewLast = sample === "receipt-last";
  }
  if (sample === "list" || sample === "reader") {
    const rows = [
      {label:"使用说明", subtitle:"浏览和操作", action:"查看说明", reader:true, detail:[
        "本页用于演示离线目录中的长文分页。",
        "左侧分类切换不同目录，右侧显示可选项目。",
        "选择项目只会更新摘要，主操作需要单独确认。",
        "搜索框可以输入期号、名称或关键词。",
        "输入数字 1 只查找第 1 期。",
        "输入第 １ 期也能找到相同的条目。",
        "输入中文时，确认候选词后再更新结果。",
        "从列表打开子页，原有搜索和选择会被保留。",
        "左下角返回上一级，右上角可以关闭整个窗口。",
        "当查询没有结果时，点击清空就能恢复目录。",
        "下一页继续说明活动入口。",
        "活动入口",
        "打开历期 DLC 后，可以选择想查看的活动。",
        "蓝紫色表示选中，当前期另有文字标记。",
        "详情中列出主题首页、章节和可用的玩法。",
        "活动条件以游戏内提示为准。",
        "进入本期后，可以继续选择具体内容。",
        "点击返回上一级可直接回到先前选中的活动。",
        "查看卡池目录不会进行招募。",
        "其他玩法和模组也使用相同的目录布局。",
        "预览中的所有动作都只演示本页反馈。",
        "本页不会连接游戏或修改存档。",
        "可以切换上一页重新查看操作说明。"
      ].join("\n")},
      {label:"体力补给", subtitle:"补给时段与领取状态", detail:"符合时间要求后可在原菜单中领取。", action:"打开"},
      {label:"基地总览", subtitle:"查看基地进度", detail:"展示入住情况与可领取内容。", action:"打开"},
      {label:"通行证", subtitle:"任务与奖励", detail:"查看当前进度及已达到的奖励档位。", action:"打开"}
    ];
    page.groups = [{label:"常用功能", placeholder:"搜索名称", rows}];
    page.previewReader = sample === "reader";
  }
  // 作者原型以同一份开关状态更新侧栏、功能入口和管理信息。导出的静态快照不会携带模拟回调。
  if (page.groups.length === 4) {
    const [dlc,recruit,tools,manager] = page.groups;
    const gallery = {label:"CG 鉴赏", rows:[], launch:() => location.href="movies.html?from=center"};
    const sets = [
      {label:"历期速览", id:"example.season_browser", version:"1.1.0", group:tools, enabled:true,
        rows:[{label:"历期速览", action:"浏览期次", subtitle:"按主题首页分组", detail:"查看本机可用期次和当前选期。"}]},
      {label:"CG 鉴赏", id:"snow.cg_gallery", version:"1.3.0", group:gallery, enabled:true,
        rows:[{label:"CG 鉴赏", action:"打开片库", subtitle:"角色与武器影片 · 剧情过场 · 版本对照", detail:"在单机中心或游戏图鉴首页打开片库。"}]}
    ];
    const extra = {label:"影像工具", rows:[]};
    if (sample === "custom") sets.push({label:"摄影助手", id:"demo.photo", version:"1.0.0", group:extra, enabled:true,
      rows:["镜头预设","构图参考"].map(label => ({label,action:"查看预设",subtitle:"摄影助手",detail:"预览模组自定义的两个入口。"}))});
    if (sample === "no-mods") sets.length = 0;
    const base = [recruit.rows.slice(),tools.rows.slice()];
    function rebuild() {
      recruit.rows = base[0].slice();
      tools.rows = base[1].slice();
      gallery.rows = [];
      extra.rows = [];
      manager.rows = sets.map(mod => {
        if (mod.enabled) mod.group.rows.push(...mod.rows);
        const status = mod.enabled ? "已启用" : "已停用";
        const location = mod.group === gallery ? "单机中心 › CG 鉴赏\n图鉴首页 › CG 鉴赏" :
          mod.rows.map(row => mod.group.label + " › " + row.label).join("\n");
        return {label:mod.label,status,subtitle:status + " · v" + mod.version, keywords:mod.id + " " + status,
          detail:(mod.enabled ? location : "启用后恢复此模组的功能入口。") + "\n" + mod.id,
          action:mod.enabled ? "停用模组" : "启用模组", toggle() { mod.enabled = !mod.enabled; rebuild(); }};
      });
      tools.rows.push(...["经典菜单","关于单机中心"].map(label => ({label, action:"查看", detail:"单机中心自带功能。"})));
      page.groups.splice(0,page.groups.length,dlc,recruit,tools,...[gallery,extra].filter(g => g.rows.length),manager);
    }
    rebuild();
    if (sample === "mods" || sample === "no-mods") page.group = page.groups.length;
    if (sample === "custom") page.group = page.groups.indexOf(extra)+1;
  }
  const notice = document.getElementById("notice");
  function pick(result, row = page.groups[result.group - 1].rows[result.index - 1]) {
    notice.innerHTML = `<section>
      <h2 id="notice-title">${ui.escape(row.label)}</h2>
      <p>演示动作 · ${ui.escape(row.action || "打开")}</p>
      <p>此预览没有连接游戏。当前期、进度和存档均保持不变。</p>
    </section><form class="actions" method="dialog">${ui.action("返回预览", "dismiss")}</form>`;
    notice.showModal();
  }
  let controller;
  function leave() {
    if (controller) controller.destroy();
    main.onclick = null;
    main.innerHTML = `<section class="window return-state"><h2>已退出单机中心</h2>
      <p>这里模拟返回上层菜单。</p>${ui.action("重新打开", "reopen")}</section>`;
    main.querySelector("button").onclick = () => location.reload();
    main.querySelector("button").focus();
  }

  function native() {
    document.body.classList.add("has-screen");
    notice.className = "screen-dialog";
    const screen = SoloScreen;
    let size;
    const groups = page.groups.length ? page.groups : [{label: page.title, rows: []}];
    const limit = text => Array.from(text || "").slice(0, 64).join("");
    let group = groups[page.group - 1] ? page.group - 1 : 0;
    let selected = (page.index || 1) - 1, query = limit(page.query);
    let choices, offset, child = null, reading = false;
    let book, sheet, refreshes, season, tab, entryFocus;
    const nested = [];
    const parents = [];
    const category = () => child || groups[group];
    const active = () => category().rows[selected];
    const current = () => category().rows.findIndex(row => row.current);
    const find = selector => main.querySelector(selector);
    main.innerHTML = screen.layout(page.title, category, query);
    const input = find("#query");
    function drawGroups() {
      find(".screen-groups").innerHTML = groups.map((item, i) =>
        `<button data-group="${i}" aria-pressed="${i === group}"><span>${ui.escape(item.short || item.label)}</span></button>`).join("");
      find('[data-group][aria-pressed="true"]').scrollIntoView({block:"nearest"});
    }
    drawGroups();

    find(".screen-bar").classList.toggle("is-dark", !!page.darkField);
    function filter() {
      size = category().rows[0]?.status ? 6 : 24;
      choices = [];
      category().rows.forEach((row,i) => {
        if (window.SnowCenter.matches(row, query)) choices.push(i);
      });
      if (!choices.includes(selected)) selected = choices.length ? choices[0] : -1;
      offset = Math.floor(Math.max(0, choices.indexOf(selected)) / size) * size;
    }
    function summary(row) {
      const phrases = (row.subtitle || "").split(/\s*·\s*/).filter(Boolean);
      const keep = [];
      for (const phrase of phrases) {
        if (Array.from(keep.concat(phrase).join(" · ")).length > 40) break;
        if (!keep.includes(phrase)) keep.push(phrase);
      }
      const condition = (row.detail || "").split(/[\n\r]/).find(line => line && !row.label.includes(line.slice(0, 18)));
      const single = category().rows.length === 1 && row.short && row.short !== row.label && !/^第\s*\d+\s*期/.test(row.short);
      const title = single ? "确定后" + row.action : row.label + (row.current ? "（当前期）" : "");
      return `<h3>${ui.escape(title)}</h3>
        <p>${ui.escape(keep.join(" · "))}</p>
        ${!single && condition && !keep.includes(condition) ? `<p class="screen-condition">${ui.escape(condition)}</p>` : ""}
        <div class="screen-actions">${row.dlc ? screen.action("招募图鉴","atlas") : ""}${row.reader ? "" : screen.action("详情","detail")}${screen.action(row.action || "打开","confirm")}</div>`;
    }
    function draw(focus) {
      const row = active();
      const count = choices.length;
      const list = choices.slice(offset, offset + size);
      const wide = list.length <= 6;
      const section = category();
      const report = reading && book.report;
      if (reading && book.source && book.columns !== readerColumns()) {
        const columns = readerColumns();
        Object.assign(book, report ? screen.report(book.source, columns) : screen.paginate(book.source, columns));
        sheet = Math.min(sheet, book.count - 1);
      }
      find(".screen-back span").textContent = report ? "返回菜单" : reading || parents.length ? "返回上一级" : "返回大厅";
      find(".screen-bar").hidden = find(".screen-results").hidden = reading;
      find(".screen-summary").classList.toggle("is-reader", reading);
      find(".screen-summary").classList.toggle("has-art", Boolean(reading && book.art && !sheet));
      find(".screen-return").hidden = !reading;
      const tabs = Boolean(reading && season && !nested.length);
      const kind = reading && book.view;
      find(".screen-return span:last-child").textContent = kind === "zoom" ? "返回详情" : (reading && book.backLabel) || "返回列表";
      find(".screen-head").classList.toggle("has-tabs",tabs);
      find(".screen-head").classList.toggle("has-source",kind === "item");
      const tools = find(".source-tools");
      tools.hidden = kind !== "item";
      tools.innerHTML = kind !== "item" ? "" :
        (book.inside ? "" : screen.action("关联卡池","linked",season.banners.some(b => book.links.has(b.id)))) +
        screen.action("物品详情","inspect-source");
      find(".reader-tabs").hidden = !tabs;
      find(".reader-tabs").innerHTML = tabs ? screen.readerTabs(tab) : "";
      input.placeholder = section.placeholder || (section.rows[0]?.status ? "搜索模组名称或 ID" : "搜索名称或关键词");
      input.setAttribute("aria-label",input.placeholder);
      find(".screen-groups").querySelectorAll("button").forEach((button, i) => button.setAttribute("aria-pressed", String(group === i)));
      find(".screen-head h2 span").textContent = kind === "zoom" ? "图片预览" : reading && book.heading ? book.heading : report ? row.label : reading ? "详情" : section.label;
      find(".screen-count").textContent = reading ? book.context || "" : (query ? "匹配 " : "共 ") + count + " 项";
      find(".screen-bar").setAttribute("aria-label",section.label);
      find(".screen-tools").innerHTML = screen.action("清空", "clear", !!query) +
        (current() >= 0 ? screen.action("当前期","current") : "");
      const currentPage = reading ? sheet : offset / size;
      const totalPages = reading ? book.count : Math.ceil(count / size);
      find(".screen-pager").innerHTML = totalPages <= 1 ? (report ? "<b>1 / 1</b>" : "") :
        screen.action("上一页","prev", currentPage > 0) + `<b>${currentPage + 1} / ${totalPages}</b>` +
        screen.action("下一页","next", currentPage + 1 < totalPages);
      const results = find(".screen-results");
      results.className = "screen-results" + (wide ? " is-list" : "") + (list.length === 1 ? " is-single" : "");
      if (!reading) results.innerHTML = list.map(i => screen.result(section.rows[i], i, selected === i, wide)).join("");
      find(".screen-main").classList.toggle("is-sparse",wide);
      const empty = query ? "没有匹配的结果" : section.empty || "暂无可用内容";
      find(".screen-summary").innerHTML = reading ? screen.detail(book, sheet, refreshes) : row ? summary(row) : `<h3>${ui.escape(empty)}</h3>
        <p>${query ? "清空搜索，或换个关键词再试。" : "请切换分类，查看其他内容。"}</p>
        <div class="screen-actions">${screen.action("确定", "confirm", false)}</div>`;
      find(".screen-summary").scrollTop = 0;
      if (focus) {
        const target = find(focus) || input;
        target.focus({preventScroll:true});
        target.scrollIntoView({block:"nearest"});
      }
    }
    window.addEventListener("resize", () => {
      if (reading && book.source && find(".screen-main") && book.columns !== readerColumns()) draw();
    });
    function onInput(event) {
      if (event.isComposing) return;
      const next = limit(input.value);
      if (input.value !== next) input.value = next;
      if (next === query) return;
      query = next;
      selected = query ? -1 : Math.max(current(), 0);
      filter();
      draw();
    }
    input.addEventListener("input", onInput);
    input.addEventListener("compositionend", onInput);
    function enterChild(section) {
      parents.push({child, group, query, selected});
      child = section;
      input.value = query = "";
      selected = Math.max(current(), 0);
      filter();
      draw('[data-choice][aria-pressed="true"]');
    }
    function readerColumns() {
      return innerWidth < 570 ? Math.max(12, Math.floor((find(".screen-main").clientWidth - 56) / 14)) : 42;
    }
    function readDetail(report = null, last = false, initial = 0) {
      const columns = readerColumns();
      nested.length = 0;
      tab = initial;
      entryFocus = initial === 2 ? '[data-action="atlas"]' :
        active().reader || report ? '[data-action="confirm"]' : '[data-action="detail"]';
      season = !report && active().dlc ? screen.seasonBooks(active(), columns) : null;
      book = report ? screen.report(report, columns) : season ? season.tabs[tab] : screen.paginate(active(), columns);
      sheet = last ? book.count - 1 : 0;
      refreshes = 0;
      reading = true;
      draw(".screen-return");
    }
    function openTab(index, filter) {
      book.savedSheet = sheet;
      if (filter !== undefined) season.tabs[2] = season.pools[filter];
      tab = index;
      book = season.tabs[index];
      sheet = book.savedSheet || 0;
      draw(filter !== undefined ? '[data-filter][aria-pressed="true"]' : '[data-tab][aria-pressed="true"]');
    }
    function openNested(next, focus) {
      nested.push({book, sheet, focus});
      book = next;
      sheet = 0;
      draw(".screen-return");
    }
    function back() {
      if (reading && nested.length) {
        const previous = nested.pop();
        book = previous.book;
        sheet = previous.sheet;
        return draw(previous.focus);
      }
      if (reading) {
        reading = false;
        return draw(entryFocus);
      }
      if (!parents.length) return leave();
      ({child, group, query, selected} = parents.pop());
      input.value = query;
      filter();
      draw('[data-choice][aria-pressed="true"]');
    }
    function modal(button, content) {
      notice.classList.add("item-dialog");
      notice.innerHTML = content;
      notice.querySelectorAll("[data-dismiss]").forEach(close => close.onclick = () => notice.close());
      notice.addEventListener("close", () => {
        notice.classList.remove("item-dialog");
        if (button.isConnected) button.focus({preventScroll:true});
      }, {once:true});
      notice.showModal();
    }
    function act(button) {
      if (!button || button.disabled) return;
      const {action, choice, group: target} = button.dataset;
      if (action === "close") return leave();
      if (action === "back" || action === "return-list" || action === "reader-back") return back();
      if (button.dataset.tab !== undefined) return openTab(+button.dataset.tab);
      if (button.dataset.filter !== undefined) return openTab(2, +button.dataset.filter);
      if (action === "atlas") return readDetail(null,false,2);
      if (action === "banners" || action === "linked") {
        return openNested(screen.bannerBook(season,action === "linked" ? book : null),'[data-action="' + action + '"]');
      }
      if (button.dataset.banner !== undefined) {
        book.selected = book.selection[sheet] = +button.dataset.banner;
        return draw('[data-banner="' + book.selected + '"]');
      }
      if (action === "members") {
        return openNested(screen.memberBook(season,book.rows[book.selected]),'[data-banner="' + book.selected + '"]');
      }
      if (action === "open-banner") return modal(button,screen.bannerPreview(book.banner || book.rows[book.selected]));
      if (action === "inspect-source") return modal(button,screen.itemPreview(book.item,"返回来源"));
      if (button.dataset.inspect !== undefined) {
        const label = book.view === "members" ? "返回池内" : "返回招募";
        return modal(button,screen.itemPreview(book.rows[+button.dataset.inspect], label));
      }
      if (button.dataset.item !== undefined) {
        const item = book.rows[+button.dataset.item];
        return openNested(screen.itemBook(item, readerColumns(), book.view === "members"), '[data-item="' + button.dataset.item + '"]');
      }
      if (action === "enlarge") return openNested({view:"zoom", image:book.art, count:1}, ".reader-art");
      if (action === "refresh") {
        book = screen.report(active().report, readerColumns());
        sheet = Math.min(sheet, book.count - 1);
        refreshes++;
        return draw('[data-action="refresh"]');
      }
      if (action === "detail") return readDetail();
      if (reading && (action === "prev" || action === "next")) {
        sheet += action === "prev" ? -1 : 1;
        if (book.view === "banners") book.selected = book.selection[sheet] || sheet * 6;
        return draw(".screen-pager button:enabled");
      }
      if (action === "confirm") {
        if (category().launch) return category().launch();
        if (active()?.toggle) {
          const here = category();
          active().toggle();
          group = groups.indexOf(here);
          drawGroups();
          filter();
          return draw('[data-choice][aria-pressed="true"]');
        }
        if (active() && active().children) return enterChild(active().children);
        if (active() && active().report) return readDetail(active().report);
        if (active() && active().reader) return readDetail();
        if (active()) pick({group: group + 1, index: selected + 1, query}, active());
        return;
      }
      let focus = '[data-choice][aria-pressed="true"]';
      if (target !== undefined) {
        if (groups[+target].launch) return groups[+target].launch();
        if (groups[+target].direct) return pick({group:+target+1,index:1,query:""});
        if (+target === group) return child || reading ? back() : undefined;
        parents.length = 0;
        child = null;
        reading = false;
        group = +target;
        input.value = query = "";
        selected = Math.max(current(), 0);
        focus = '[data-group][aria-pressed="true"]';
      } else if (choice !== undefined) selected = +choice;
      else if (action === "clear" || action === "current") {
        input.value = query = "";
        selected = Math.max(current(), 0);
        if (action === "clear") focus = "#query";
      } else if (action === "prev" || action === "next") selected = choices[offset + (action === "prev" ? -size : size)];
      filter();
      draw(focus);
    }
    main.onclick = event => {
      const button = event.target.closest("button");
      act(button);
    };
    document.addEventListener("keydown", event => {
      if (!find(".solo-screen") || notice.open || event.isComposing || event.keyCode === 229) return;
      if (event.key === "Escape") return query && !reading ? act(find('[data-action="clear"]')) : back();
      if (event.key === "Enter" && (event.target === input || event.target.closest('[data-action="confirm"]'))) {
        event.preventDefault();
        return;
      }
      if (event.target === input) return;
      if (event.key === "/" && !reading) { event.preventDefault(); input.focus(); input.select(); return; }
      const button = event.target.closest("[data-choice],[data-group],[data-tab],[data-filter],[data-item],[data-inspect],[data-banner]");
      if (!button || !event.key.startsWith("Arrow")) return;
      const grid = button.closest(".pool-grid");
      const list = grid || button.parentElement;
      const items = grid ? Array.from(grid.querySelectorAll(button.hasAttribute("data-item") ? "[data-item]" : "[data-inspect]")) : Array.from(list.children);
      const style = getComputedStyle(list);
      const columns = style.display === "flex" ? items.length : style.gridTemplateColumns.split(" ").length;
      const step = {ArrowDown: columns, ArrowUp: -columns, ArrowRight: 1, ArrowLeft: -1}[event.key];
      const next = items[items.indexOf(button) + step];
      if (next) next.focus();
      event.preventDefault();
    });
    filter();
    draw();
    if (page.previewFocus) {
      input.focus();
      input.setSelectionRange(1, 1);
    }
    if (page.previewChild && active() && active().children) enterChild(active().children);
    if (page.previewReader && active()) readDetail();
    if (season && page.previewDlc) {
      const setup = page.previewDlc;
      if (setup.tab) openTab(setup.tab, setup.filter);
      if (setup.sheet) {
        sheet = Math.min(setup.sheet, book.count - 1);
        draw(".screen-return");
      }
      const attr = setup.inspect ? "data-inspect" : "data-item";
      const target = setup.zoom ? find(".reader-art") : find('[' + attr + '="' + setup.item + '"]');
      if (target) act(target);
      if (setup.route === "linked-banners") act(find('[data-action="linked"]'));
      if (["banners","members","member-source","pool-open"].includes(setup.route)) {
        act(find('[data-action="banners"]'));
        if (setup.route !== "banners") {
          act(find('[data-banner="3"]'));
          act(find('[data-action="members"]'));
          if (setup.route === "member-source") act(find('[data-item="0"]'));
          if (setup.route === "pool-open") act(find('[data-action="open-banner"]'));
        }
      }
    }
    if (page.previewReport && active() && active().report) readDetail(active().report, page.previewLast);
  }

  function kit() {
    const screen = SoloScreen;
    const tokens = getComputedStyle(document.documentElement);
    const colors = ["screen-surface","screen-rail","screen-rail-active","screen-stripe","screen-title","screen-ink","screen-muted","screen-field-edge","screen-option","screen-on","screen-focus","screen-dark-field","screen-dark-hint","screen-dark-focus","entry-blue","entry-glint","entry-hover","entry-pressed","riki-entry","riki-hover","riki-edge","reader-tab","reader-active","reader-card","reader-hover","reader-accent","reader-zoom","reader-source-bg","reader-source-hover","reader-art-well","banner-row","banner-choice","banner-trigger"];
    colors.push("mod-enabled","mod-inactive");
    main.innerHTML = `<article class="window kit">
      <h1>单机中心 · 自定义原生窗口</h1>
      <p>本页供作者离线检查。色块、文本与输入框均按原生控件可绘制的形状设计，所有名称和状态为演示数据。</p>
      <h2>颜色与尺寸</h2>
      <section class="swatches">${colors.map(key => `<div style="--chip:var(--${key})">${key}<code>${tokens.getPropertyValue("--" + key)}</code></div>`).join("")}</section>
      <p>以 1920 × 1080 为基准，窗口 1600 × 896，侧栏宽 286。内容宽 1222，期次每项 192 × 68，间距 14。最多 6 列 4 排，共 24 项。</p>
      <h2>搜索与选择</h2>
      <div class="kit-components">${screen.editor(()=>page.groups[0],"")}
        <div class="screen-results">${fixtures.default.slice(0,6).map((row,i)=>screen.result(row,i,i===1,false)).join("")}</div>
      </div>
      <p><a href="${link("native","focus-dark")}">深底白字与光标</a>　<a href="${link("native","focus")}">白底深色文字与光标</a></p>
      <p>两种输入框都使用 25 像素文字和 3 像素内描边。输入即时筛选，清除后恢复当前期。按 Enter 不会进入活动。选中项使用蓝紫底，“当前”标记会保留在原期次。</p>
      <h2>功能入口与模组管理</h2>
      <p><a href="${link("native","mods")}">管理启停</a>　<a href="${link("native","custom")}">模组自定义分类</a>　<a href="${link("native","no-mods")}">未安装模组</a></p>
      <p>每个模组只显示一行状态，选中后可查看版本、入口位置与启停操作。停用模组会收起它的所有入口。功能按用途归入各自的分类。</p>
      <div class="kit-components"><div class="screen-results is-list">${["已启用","已停用"].map((status,i) => screen.result({label:["历期速览","CG 鉴赏"][i],status},i,false,true)).join("")}</div></div>
      <h2>同窗目录与阅读</h2>
      <p><a href="${link("native","child")}">第 36 期子目录</a>　<a href="${link("native","list")}">单分类列表</a>　<a href="${link("native","reader")}">长文分页详情</a></p>
      <p><a href="${link("native","illustrated")}">图文详情</a>　<a href="${link("native","plain")}">无图详情</a></p>
      <p>图文版首屏右上预留 416 × 234，前 4 行正文避让插图，其余行使用全宽。无图时不留空位。示意图仅供布局参考。</p>
      <p>从第 36 期返回，搜索词和选择保持不变。详情每页 12 行，左上可直接返回列表。左下角返回上一级，右上角 × 关闭整个窗口。</p>
      <h2>历期 DLC 详情</h2>
      <p>剧情、招募来源、编号与推荐关系为合成示例，不标示历史开放日期。插图由原创几何图形绘制。预览仅供阅读。</p>
      <p><a href="${link("native","illustrated")}">概览</a>　<a href="${link("native","story")}">剧情</a>　<a href="${link("native","story-plain")}">无图剧情</a>　<a href="${link("native","image")}">查看大图</a></p>
      <p>只有历期 DLC 详情显示三页签。首图可展开为 1184 × 666。上方返回与 Esc 都回到刚才查看的内容。</p>
      <p><a href="${link("native","recruit")}">当期招募</a>　<a href="${link("native","recruit-last")}">末页与缺图</a>　<a href="${link("native","item")}">多来源详情</a>　<a href="${link("native","recruit-many")}">大量道具</a></p>
      <p>每页 3 × 2 项，单张 374 × 264。推荐只收录有明确依据的角色与武器。其他分类展示全部对应物品，每一类单独保留页码。道具需要通过重复角色转化、武器附赠或累计奖励获得。卡片上方打开只读物品详情示意，底部“来源 ›”展开全部来源，来源页内的图片可以放大。</p>
      <p><a href="${link("native","inspect")}">武器物品详情</a>　<a href="${link("native","inspect-extract")}">提取物详情</a>　<a href="${link("native","inspect-long")}">长名称与返回</a></p>
      <p>顶部 216 像素和底部 48 像素是两个独立按钮。图位固定为 374 × 132，武器以完整横图等比缩放，角色保留头像边距，提取物显示人物和六边形外框。</p>
      <p><a href="${link("native","recruit-empty")}">没有卡池资料</a>　<a href="${link("native","recruit-uncertain")}">没有可确认的推荐</a></p>
      <p><a href="${link("native","recruit-bonus")}">附加奖励与数量</a>　<a href="${link("native","bonus-item")}">完整获得方式</a></p>
      <p>来源一行优先保留数量。来源过长时仅省略名称，点进详情查看完整条件和每次获得的数量。介绍与获得方式之间隔一空行。</p>
      <h2>按期次、来源和卡池浏览</h2>
      <p><a href="${link("native","search-role")}">搜索推荐角色</a>　<a href="${link("native","search-weapon")}">搜索推荐武器</a>　<a href="${link("native","banners")}">本期卡池</a>　<a href="${link("native","linked-banners")}">物品关联卡池</a></p>
      <p>“招募图鉴”直接打开当期招募。用“本期卡池”查看全部卡池，或从物品来源点击“关联卡池”只看相关卡池。每页最多六行，选中行后再点“查看池内”。相同名称用本地编号区分。</p>
      <p><a href="${link("native","members")}">单个卡池成员</a>　<a href="${link("native","member-source")}">池内成员来源</a>　<a href="${link("native","pool-open")}">打开招募示意</a></p>
      <p>池内只显示该池成员，卡片分别标注推荐或普通。来源页可查看物品详情或放大图片。返回会保留筛选、页码和选中行。打开招募只显示所选卡池信息，不会发起招募。</p>
      <h2>进度与本地回执</h2>
      <p><a href="${link("native","progress")}">基地总览</a>　<a href="${link("native","progress-empty")}">暂无进度</a>　<a href="${link("native","receipt")}">本地回执</a>　<a href="${link("native","receipt-last")}">长回执末页</a></p>
      <p>操作页每页最多 10 行。刷新仅更新本页的演示反馈，返回菜单保留上次选择，× 关闭整个窗口。</p>
      <h2>图鉴入口</h2><div class="riki-sample">${screen.rikiEntry()}</div>
      <p>图鉴首页上沿居中，宽 212、高 60，场记板和文字共用一个点击区。<a href="?mode=riki">查看位置示意</a></p>
      <h2>大厅入口</h2>${entrySample()}
      <p>图案和文字共用 177 × 34 的蓝色渐隐按钮。左侧高光宽 3，前 64 为实色。四块 12 × 12 的白色矩形间距 4，左上起点 (13,3)，右上方块上移 1。按下仅改变底色。</p>
      <p><a href="?mode=entry">常态入口</a>　<a href="?mode=entry&state=pressed">按下状态</a></p>
      <h2>预览状态</h2>
      <p><a href="${link("native","default")}">常规</a>　<a href="${link("native","default")}&group=2">卡池目录</a>　<a href="${link("native","tools")}">多页</a>　<a href="${link("native","search")}">搜索</a>　<a href="${link("native","miss")}">无匹配</a>　<a href="${link("native","empty")}">空目录</a>　<a href="${link("native","edge")}">长标题</a></p>
    </article>`;
    main.querySelector(".screen-tools").innerHTML = screen.action("清空","clear")+screen.action("当前期","current");
    main.onclick = event => {
      if (event.target.closest(".riki-entry")) location.href = "movies.html?from=riki";
      else if (event.target.closest("button")) location.search = link("native","default");
    };
  }
  function entrySample() {
    return `<div class="entry-sample">
      <span aria-hidden="true" class="entry-neighbor">${ui.icon("seasons")}<b>启航补给</b></span>
      <span aria-hidden="true" class="entry-neighbor">${ui.icon("current")}<b>新路启航</b></span>
      ${SoloScreen.entry(mode === "entry" && params.get("state") === "pressed")}</div>`;
  }
  if (mode === "native") native();
  else if (mode === "kit") kit();
  else if (mode === "riki") {
    main.innerHTML = `<section class="riki-sample" aria-label="图鉴入口位置示意">
      <header><b>图鉴</b>${SoloScreen.rikiEntry()}<span>返回</span></header>
      <article>${["角色","武器","后勤","敌人","时装","剧情回顾","探索","纪念品"].map(t=>`<span>${t}</span>`).join("")}</article></section>`;
    main.querySelector("button").onclick = () => location.href = "movies.html?from=riki";
  }
  else if (mode === "entry") {
    main.innerHTML = entrySample();
    main.querySelector("button").onclick = () => location.search = link("native");
  } else controller = window.SnowCenter.render(page, pick, leave, () => location.search = link("native"));
})();
