/* 仅生成本地 HTML，组件没有客户端对象或网络依赖。 */
const SoloUI = (() => {
  const paths = {
    logo: "M3 7 12 2l9 5v10l-9 5-9-5z M3 7l9 5 9-5 M12 12v10 M7 5l9 5v5",
    seasons: "M4 5h16v4H4z M5 9v11h14V9 M10 13h4",
    recruit: "M3 6h18v4a2 2 0 0 0 0 4v4H3v-4a2 2 0 0 0 0-4z M15 6v2m0 3v2m0 3v2",
    more: "M6 4h12l4 15-3 1-4-5H9l-4 5-3-1z M7 10h4m-2-2v4m6-1h.1m2-2h.1",
    mods: "M3 5h6a3 3 0 0 1 6 0h4v5a3 3 0 0 1 0 6v4h-6a3 3 0 1 0-6 0H3z",
    right: "m9 5 7 7-7 7", back: "m10 5-7 7 7 7 M3 12h18",
    enter: "M3 12h18 M14 5l7 7-7 7", cross: "M6 6l12 12M6 18 18 6",
    search: "M17 10a7 7 0 1 1-14 0 7 7 0 0 1 14 0ZM15 15l6 6",
    current: "M12 2v4m0 12v4M2 12h4m12 0h4M20 12a8 8 0 1 1-16 0 8 8 0 0 1 16 0 M11 12h2",
    empty: "M3 9h18v12H3zM3 9l4-6h10l4 6M3 13h5l2 3h4l2-3h5",
    check: "m4 12 5 5L20 6"
  };
  const icon = name => `<svg class="icon" viewBox="0 0 24 24" aria-hidden="true"><path d="${paths[name]}"/></svg>`;
  const escape = value => String(value).replace(/&/g, "&amp;").replace(/</g, "&lt;")
    .replace(/>/g, "&gt;").replace(/"/g, "&quot;");
  const name = item => item.name || item.label || "未命名活动";
  const label = item => item.label || (item.id ? `第 ${item.id} 期 · ${name(item)}` : item.name);

  function titlebar(title, fallback) {
    return `<header class="titlebar">
      <h1>${icon("logo")}${escape(title)}</h1>
      <div class="tools">${fallback ? '<button class="mode" data-action="fallback">简洁模式</button>' : ""}<button class="back" data-action="back">${icon("back")}返回 <kbd>Esc</kbd></button></div>
    </header>`;
  }

  function rail(categories, selected) {
    return `<nav class="rail" aria-label="单机分类" data-group="rail">${categories.map((cat, i) =>
      `<button data-category="${i}" aria-pressed="${selected === i}">
        ${icon(["seasons", "recruit", "more", "mods"][i] || "more")}${escape(cat.label)}${icon("right")}
      </button>`).join("")}</nav>`;
  }

  function search(query, placeholder) {
    return `<div class="search">${icon("search")}
      <input type="text" autocomplete="off" id="query"
        value="${escape(query)}" aria-label="${placeholder}" placeholder="${placeholder}">
      <button data-action="clear" aria-label="清空搜索" ${query ? "" : "hidden"}>${icon("cross")}</button>
      <kbd ${query ? "hidden" : ""}>/</kbd>
    </div>`;
  }

  function row(item, index, selected) {
    return `<button class="row" aria-pressed="${selected}" data-row="${index}" title="${escape(label(item))}">
      ${item.id ? `<span class="number">第 <b>${escape(item.id)}</b> 期</span>` : ""}
      <span class="row-name">${escape(name(item))}</span>
      ${item.current ? '<span class="current">当前</span>' : ""}
      ${icon("right")}
    </button>`;
  }

  function action(text, command, primary = true) {
    return `<button class="${primary ? "primary" : "secondary"}" data-action="${command}">
      ${escape(text)}${primary ? icon("enter") : ""}
    </button>`;
  }

  function empty(filtered, message) {
    return `<section class="empty" role="status">${icon(filtered ? "search" : "empty")}
      <h3>${filtered ? "没有匹配的结果" : escape(message || "暂无可见期次")}</h3>
      <p>${filtered ? "请换个关键词，或清空搜索查看全部。" : "返回后重新打开，查看本机可用的内容。"}</p>
      ${action(filtered ? "清空搜索" : "返回", filtered ? "clear" : "back", false)}
    </section>`;
  }

  // 几何山脊用于区分详情与列表，缩放时保持文本独立。
  function ridge(item, key) {
    return `<div class="ridge" aria-hidden="true">
      <svg viewBox="0 0 430 136" preserveAspectRatio="xMidYMid slice">
        <circle cx="320" cy="73" r="51" fill="#bfe9f2" opacity=".72"/>
        <g fill="none" stroke="#cceaf1" stroke-width=".7" opacity=".75">
          <circle cx="320" cy="73" r="63"/>
          <path d="M320 0v18m0 109v9M235 73h24m122 0h34M163 26h107m-44 8h12"/>
        </g>
        <path fill="#82b7cc" d="m0 84 87-25 43 18 52-18 44 12 22-11 16 7 42-19 48 26 51-26 25 13v75H0Z"/>
        <path fill="#53849d" d="m0 111 113-25 29 5 79-34 28 15 23-7 25 9 39-38 24 19 19 6 51 24v51H0Z"/>
        <path fill="#ddf6fa" d="m336 36 24 19 19 6 37 18-49-13-7-6-11-3-9-12 2 10-7-7-24 16zM221 57l28 15-24-7-5-4-17 8z"/>
        <path fill="#2c5d77" d="m128 132 95-37 26-4 33-12 12 3 29-17 33 13 32-7 42 14v51H128Z"/>
        <path fill="#163b54" d="M0 108 71 93l74 12 42-8 51 20 77-19 24-10 50 2 41-12v58H0Z"/>
        <path fill="none" stroke="#a0dbe4" stroke-width=".6" d="M256 128h151m-48-7v7m-55-4v4m35-4v4m45-4v4"/>
      </svg>
      <span>${item.id ? `第 <strong>${escape(item.id)}</strong> 期` : icon(key)}</span>
    </div>`;
  }

  function detail(item, key) {
    const period = item.id ? `<span class="inline-period">第 ${escape(item.id)} 期 · </span>` : "";
    return `<article class="detail" tabindex="0" aria-label="选中详情">
      ${ridge(item, key)}
      <div class="detail-copy">
        <h3>${period}${escape(name(item))}</h3>
        ${item.subtitle ? `<p class="subtitle">${escape(item.subtitle)}</p>` : ""}
        <p class="description">${escape(item.detail || "")}</p>
      </div>
      ${item.action ? action(item.action, "enter") : ""}
    </article>`;
  }
  return {icon, escape, name, label, titlebar, rail, search, row, action, empty, detail};
})();

/* 自绘原生界面的离线示意。导航、输入、选项和大厅入口仅需文字与矩形。 */
const SoloScreen = (() => {
  const ui = SoloUI;
  const {escape} = ui;
  function grid() {
    return '<span class="entry-grid" aria-hidden="true"><i></i><i></i><i></i><i></i></span>';
  }
  function entry(pressed = false) {
    return `<button class="lobby-entry${pressed ? " is-pressed" : ""}" data-action="open">${grid()}<b>单机中心</b></button>`;
  }
  function rikiEntry() {
    return `<button class="riki-entry" data-action="gallery">
      <i aria-hidden="true"><span></span></i><b>CG 鉴赏</b></button>`;
  }
  function editor(category, query) {
    const prompt = escape(category().placeholder || "搜索期号或名称");
    return `<div class="screen-bar" role="search" aria-label="${ui.escape(category().label)}">
      <input id="query" aria-label="${prompt}" placeholder="${prompt}" autocomplete="off" value="${escape(query)}">
      <div class="screen-tools" data-list="tools"></div></div>`;
  }
  function layout(title, category, query) {
    return `<section class="solo-screen" aria-label="${escape(title)}">
      <aside class="screen-rail">
        <div class="screen-brand">${grid()}<strong>${escape(title)}</strong></div>
        <nav class="screen-groups" aria-label="分类"></nav>
        <button class="screen-back" data-action="back"><span>返回大厅</span></button>
      </aside>
      <section class="screen-main">
        <header class="screen-head">
          <button class="screen-return" data-action="reader-back" hidden><span aria-hidden="true">‹</span><span>返回列表</span></button>
          <h2><span></span><b class="screen-count"></b></h2>
          <nav class="reader-tabs" aria-label="活动详情" hidden></nav>
          <div class="source-tools" hidden></div>
          <div class="screen-pager"></div>
          <button aria-label="关闭整个窗口" class="screen-close" data-action="close"><span>×</span></button>
        </header>
        ${editor(category, query)}
        <div class="screen-results" data-list="results"></div>
        <section aria-live="polite" class="screen-summary"></section>
      </section>
    </section>`;
  }
  function result(item, i, selected, wide) {
    const title = item.short || item.label;
    if (item.status) {
      const state = item.status === "已启用" ? "enabled" : "inactive";
      return `<button class="screen-result mod-choice" data-choice="${i}" aria-pressed="${selected}">
        <b>${escape(title)}</b><small class="${state}">${escape(item.status)}</small>
      </button>`;
    }
    const caption = item.label.replace(/^第\s*[0-9０-９]+\s*期\s*·\s*/, "");
    const note = item.current ? "当前" : wide && title !== item.label ? caption : "";
    return `<button class="screen-result" data-choice="${i}" aria-pressed="${selected}" aria-label="${escape(item.label)}">
      <b>${escape(title)}</b>${note ? `<small>${escape(note)}</small>` : ""}
    </button>`;
  }
  function action(label, key, enabled = true) {
    return `<button data-action="${key}"${enabled ? "" : " disabled"}><span>${escape(label)}</span></button>`;
  }
  function paginate(row, columns = 42, perPage = 12) {
    const name = row.label + (row.current ? "（当前期）" : "");
    const chars = Array.from(name);
    const art = perPage === 12 && hasArt(row.previewArt) ? row.previewArt : "";
    const long = chars.length > (art ? 20 : 32);
    const title = long ? (row.short || "完整说明") + (row.current ? "（当前期）" : "") : name;
    const paragraphs = [long ? row.label : "", row.subtitle, row.detail, row.action && !row.reader ? "确定后 · " + row.action : ""];
    const lines = [];
    for (const paragraph of paragraphs.filter(Boolean)) {
      for (const line of paragraph.split(/\r\n|[\r\n]/)) {
        const text = Array.from(line);
        if (!text.length) lines.push("");
        for (let i = 0; i < text.length;) {
          const width = art && columns === 42 && lines.length < 4 ? 26 : columns;
          let end = Math.min(i + width, text.length);
          // 拉丁字母、数字和空格按半格预估，给中文标点留出余量。
          if (art && columns === 42 && lines.length < 4) {
            let used = 0;
            end = i;
            while (end < text.length) {
              used += /[a-zA-Z0-9 ]/.test(text[end]) ? .6 : 1;
              if (used > width) break;
              end++;
            }
          }
          if (end > i + 1 && end < text.length && /[，。！？、：；）】》」”]/.test(text[end])) end--;
          lines.push(text.slice(i,end).join(""));
          i = end;
        }
      }
    }
    return {title, art, lines, perPage, source:row, columns, count: Math.max(1, Math.ceil(lines.length / perPage))};
  }
  function report(data, columns) {
    const book = paginate(data, columns, 10);
    book.context = data.context;
    book.refresh = data.refresh;
    book.report = true;
    if (!book.lines.some(line => line.trim())) {
      book.lines = [data.empty || "暂无可显示的内容。"];
      book.count = 1;
    }
    return book;
  }
  // 演示图内联绘制，不把用户提供的路径或内容插入图形。
  function coast() {
    return `<svg viewBox="0 0 416 234" aria-hidden="true">
        <path fill="#97d9eb" d="M0 0H416V234H0Z"/>
        <circle fill="#ffecbf" cx="278" cy="82" r="45"/>
        <path fill="#ddf5f6" d="M0 60h61l20-14h40l28 17h52l17 8H0Zm332-16 20-12h26l17 11h21v6h-87Z"/>
        <path fill="#6fb3d3" d="M0 107 95 62l53 44 24-12 73 39 46-14 28-18 34 6 63-34v83H0Z"/>
        <path fill="#447eab" d="M0 91l113 34 15-5 48 25h91l149-42v66H0Z"/>
        <path fill="#53b8c8" d="M0 141h416v93H0Z"/>
        <path fill="#e2f5e6" d="M167 152h81l-56 4h-44Zm67 14h45l-10 2h-46Zm-151 1 71-4-29 5H89Zm71 13h56l-29 3h-26Z"/>
        <path fill="#26567d" d="M267 179l32-26 77-13 40-11v105H118l55-15 63-11Z"/>
        <path fill="#183b60" d="M0 149l67 25 11 18 76 15 68 27H0Z"/>
        <path fill="#fdf3d5" d="M313 70h14l8 78-31 6Z"/>
        <path fill="#648dae" d="m324 103 5 47 6-2-8-78h-7Z"/>
        <path fill="#d56147" d="M307 78h26l-13-11Zm0 12h26v5h-26zm3 21h20l1 12h-22Z"/>
        <path fill="#203d5c" d="M310 79h20v11h-20zm5 56h7v15h-7Z"/>
        <path fill="#ffdfa2" d="M313 80h8v8h-8Z"/>
        <path stroke="#214765" fill="none" stroke-width="2" d="m136 37 9 5 9-8m9-6 6 3 7-5m4 31 9 4 8-8"/>
      </svg>`;
  }
  // 仅手绘的离线占位图。条目只能选择固定的键，不接受图片地址或标记。
  const illustrations = {
    coast:   ["#97d9eb"],
    jadeShard: ["#c7efec", "#488d91", "#22445f", "#ffe5a7", "extract"],
    violetShard: ["#e0dafb", "#7765ae", "#45366f", "#fff4d2", "extract"],
    jade:    ["#bde8e4", "#347c86", "#174262", "#f8e1b3", "portrait"],
    crimson: ["#f8d5d5", "#b04f67", "#622c57", "#ffeabf", "portrait"],
    violet:  ["#d8d7fa", "#7168b9", "#393b79", "#fdf4d2", "portrait"],
    blue:    ["#c7def5", "#4774bb", "#203865", "#9cf3f1", "weapon"],
    bronze:  ["#f4e0c4", "#c78650", "#704236", "#fff4cb", "weapon"],
    mint:    ["#cceadd", "#4a9282", "#204e62", "#caffdc", "weapon"],
    ice:     ["#d5e9f4", "#5294b8", "#2a496e", "#e7fbff", "crystal"],
    gold:    ["#f7e8ce", "#c98e45", "#785742", "#ffffdf", "crystal"]
  };
  const hasArt = key => Object.prototype.hasOwnProperty.call(illustrations, key);
  function sampleImage(key) {
    if (key === "coast") return coast();
    const [paper, mid, dark, light, shape] = illustrations[key];
    const svg = (view, content) => `<svg class="art-${shape}" viewBox="${view}"
      preserveAspectRatio="xMidYMid meet" aria-hidden="true">${content}</svg>`;
    if (shape === "portrait" || shape === "extract") {
      const portrait = `<path fill="${dark}" d="M114 232l25-51 33-16-19-77 27-45 50-14 39 32 2 77 30 55 7 41Z"/>
        <path fill="${mid}" d="M155 100q-7-66 57-77 80 2 59 98l-21-32-37-10-27 29-12 57Z"/>
        <path fill="#ffe5d2" d="M178 104l40-30 27 24-4 38-24 23-29-19Z"/>
        <path fill="${dark}" d="m185 110 19 3-3 5-12-2zm38 3 17-4-4 7-10 2Z"/>
        <path fill="${mid}" d="M189 147l-6 58-22 29h117l-17-65-24-21-21 19Z"/>
        <path fill="${light}" d="m181 163 35 31 29-33-7 44-22 22-19-18ZM150 68l17-16 10 23-17 16Z"/>
        <path fill="${dark}" d="m126 234 11-51 38-16 20 67zm123 0 10-66 30 9 16 57Z"/>`;
      if (shape === "portrait") return svg("102 -2 218 272.5",
        `<circle fill="${paper}" cx="211" cy="129" r="107"/>${portrait}`);
      return svg("0 0 116 116", `
        <path fill="${dark}" d="M58 2 107 30v56l-49 28L9 86V30Z"/>
        <path fill="${mid}" d="M58 7 102 33v50L58 109 14 83V33Z"/>
        <path fill="${paper}" d="M58 12 98 35v46L58 104 18 81V35Z"/>
        <g transform="translate(-7.5 13) scale(.31)">${portrait}</g>
        <path fill="${dark}" d="m18 78 40 12 40-12v4l-40 24-40-24Z"/>
        <path fill="${light}" d="m58 87 4 6 6 2-6 2-4 7-4-7-6-2 6-2Z"/>`);
    }
    if (shape === "weapon") {
      // 横向轮廓两端保留空隙。图层与交互区域分别定尺寸。
      if (key === "bronze") return svg("0 0 350 116", `
        <path fill="${dark}" d="M14 45h52l27-19h105l30 12 97 1 12 14-16 13h-87l-45 16-42-17-21 35-31-9 15-28H66L14 76Z"/>
        <path fill="${mid}" d="m35 49 46-3 22-14h100l16 11 94 1 10 9-56 7H123L67 51Z"/>
        <path fill="${dark}" d="m89 14 66 1-12 9H98Zm124 51 50 21-79-10Z"/>
        <path fill="${light}" d="m105 41 79-4 38 11-94 7zM42 60l12-3-12 6Z"/>
        <path fill="${paper}" d="m130 67-10 19-13 3 7-22Z"/>`);
      if (key === "mint") return svg("0 0 350 116", `
        <path fill="${dark}" d="m20 57 74-12 30-12h116l15 19h68l5 12h-88l-10 9-41-1-6 32-31-4 7-31-66-5-64 16Z"/>
        <path fill="${mid}" d="m46 57 75-13 19-7h78l24 13 28 7H95Zm120 16 15 2-6 20-12-2Z"/>
        <path fill="${dark}" d="m104 14 44 4 10 14-56-6Zm36 3 83 2 10 11-77-3Z"/>
        <path fill="${light}" d="m131 46 48-4 35 8-62 1ZM42 62l20-1-12 5Z"/>`);
      return svg("0 0 350 116", `
        <path fill="${dark}" d="M12 35h72l20-11h95l25 16h96l15 9v10h-99l-24 13h-64l-8 28h-37l7-38-56 2-42 14Z"/>
        <path fill="${mid}" d="m17 41 68 1 26-14h76l32 17h65l-25 9H100l-55-8ZM118 67h24l-7 26h-22Z"/>
        <path fill="${light}" d="m93 49 34-13h53l-20 13Zm104-2 21 3-11 4Z"/>
        <path fill="${dark}" d="M123 11h65v10h-65zm105 49 26 17h-61l-12-12Z"/>`);
    }
    return svg("108 17 200 200", `
      <path fill="${dark}" d="m133 77 75-44 75 44v85l-75 44-75-44Z"/>
      <path fill="${mid}" d="m145 83 63-36 63 36v72l-63 37-63-37Z"/>
      <path fill="${light}" d="m208 61 44 50-44 67-44-67Z"/>
      <path fill="${paper}" d="m208 61 44 50-44 9Z"/>
      <path fill="${dark}" d="m208 85 20 27-20 30-20-30Z"/>`);
  }
  function artwork(key, large = false) {
    const bg = illustrations[key][0];
    const image = sampleImage(key);
    return large ? `<figure class="reader-enlarged" style="background:${bg}">${image}<figcaption>示意图</figcaption></figure>` :
      `<button class="reader-art" data-action="enlarge" aria-label="查看大图" style="background:${bg}">${image}<span>查看大图</span></button>`;
  }
  function switches(key, labels, selected) {
    return labels.map((label, i) =>
      `<button data-${key}="${i}" aria-pressed="${i === selected}"><span>${escape(label)}</span></button>`).join("");
  }
  function readerTabs(index) {
    return switches("tab", ["概览","剧情","当期招募"], index);
  }
  function groupDrops(drops) {
    const unique = new Map();
    for (const drop of drops) {
      const key = JSON.stringify([drop.kind, drop.id == null ? drop.label : drop.id]);
      if (!unique.has(key)) unique.set(key, {label:drop.label, kind:drop.kind, sources:new Map()});
      const item = unique.get(key);
      if (!item.art && hasArt(drop.art)) item.art = drop.art;
      if (!item.intro && drop.intro) item.intro = drop.intro;
      if (drop.featured === true && (item.kind === "角色" || item.kind === "武器")) item.featured = true;
      const source = {
        poolId:drop.poolId, relatedIds:drop.relatedIds || [], featured:drop.featured === true,
        pool:drop.pool || "来源待确认", date:(drop.pool && drop.date) || "",
        bonus:drop.bonus || "", short:drop.shortPool, quantity:drop.quantity
      };
      item.sources.set(JSON.stringify([drop.poolId,source.pool,source.date,source.bonus,source.quantity]),source);
    }
    return Array.from(unique.values(), item => ({...item, sources: Array.from(item.sources.values())}));
  }
  function seasonBooks(row, columns) {
    const data = row.dlc;
    const story = paginate({label:row.label, short:row.short, previewArt:row.previewArt,
      detail: [data.story || "暂无剧情梗概。", "",
        data.origin && "复刻来源　" + data.origin,
        data.chapters && "关联章节", ...(data.chapters || [])
      ].filter(value => value != null).join("\n")}, columns);
    const items = groupDrops(data.drops || []);
    const filters = ["推荐","角色","武器"];
    if (items.some(item => item.kind === "道具")) filters.push("道具");
    const banners = data.banners || [];
    const pools = filters.map((label,index) => {
      const rows = items.filter(item => index ? item.kind === label : item.featured);
      return {view:"pool", title:row.label, hasBanners:!!banners.length, filters, filter:index, rows, noData:!items.length, byTrial:data.byTrial,
        count:Math.max(1, Math.ceil(rows.length / 6))};
    });
    return {tabs:[paginate(row, columns), story, pools[0]], pools, banners, items, title:row.label};
  }
  function itemPreview(item, backLabel = "返回招募") {
    const caption = item.sources[0].bonus || item.kind;
    const image = item.art ? sampleImage(item.art) : "<span>暂无图片</span>";
    return `<header class="item-header">
      <span>原生物品详情 · 只读示意</span>
      <button type="button" data-dismiss aria-label="关闭物品详情">×</button>
    </header>
    <section class="item-content">
      <div class="item-image">${image}</div>
      <div class="item-description">
        <h2 id="notice-title">${escape(item.label)}</h2>
        <p>${escape(caption)}</p>
        ${item.intro ? `<p>${escape(item.intro)}</p>` : ""}
      </div>
    </section>
    <footer class="item-footer">
      <button type="button" data-dismiss autofocus>${escape(backLabel)}</button>
    </footer>`;
  }
  function dropCard(item, index) {
    const {pool,date,bonus,short,quantity} = item.sources.find(s => s.quantity != null) || item.sources[0];
    const count = quantity == null ? "" : `<em>× ${escape(quantity)}</em>`;
    const extra = item.sources.length - 1;
    const thumb = item.art ? sampleImage(item.art) : "<span>暂无图片</span>";
    const kind = item.inPool ? item.kind + (item.featured ? " · 推荐" : " · 普通") :
      bonus ? "附加奖励 · " + bonus : [item.kind,date].filter(Boolean).join(" · ");
    return `<div class="pool-card">
      <button data-inspect="${index}" class="pool-inspect" aria-label="查看物品详情 · ${escape(item.label)}">
        <span class="pool-art">${thumb}</span>
        <span class="pool-record">
          <strong>${escape(item.label)}</strong>
          <span class="pool-source"><span class="pool-main"><span>${escape(short || pool)}</span>${count}</span>${extra ? `<b>等 ${extra+1} 个来源</b>` : ""}</span>
        </span>
      </button>
      <button data-item="${index}" class="pool-origin" aria-label="查看来源 · ${escape(item.label)} · ${escape(kind)}">
        <span class="pool-date">${escape(kind)}</span><span class="pool-link">来源 ›</span>
      </button>
    </div>`;
  }
  function poolPage(book, index) {
    const first = index * 6;
    const cards = book.rows.slice(first, first + 6).map((item,i) => dropCard(item,first+i));
    const summary = (book.byTrial ? "按本期试用匹配本地卡池，含复刻。" : "") +
      (book.filters.includes("道具") ? "道具为附加奖励。" : "");
    const none = book.noData ? "本期暂无可用的卡池资料。" : !book.filter ?
      "暂无可确认的推荐项。请切换分类查看全部角色或武器。" : "本期暂无这类物品。";
    const tabs = book.noData ? "" : `<nav class="pool-filters" aria-label="招募筛选">${switches("filter",book.filters,book.filter)}</nav>`;
    return `<h3 class="pool-title">当期招募</h3>${action("本期卡池","banners",book.hasBanners)}${tabs}${cards.length ?
      `<p class="pool-intro">${escape(book.title)}　共 ${book.rows.length} 项　${summary}</p>
      <div class="pool-grid">${cards.join("")}</div>` : `<p class="pool-intro">${escape(book.title)}</p><p class="pool-empty">${none}</p>`}`;
  }
  function bannerBook(season, source = null) {
    const rows = source ? season.banners.filter(b => source.links.has(b.id)) : season.banners;
    return {view:"banners", heading:source ? "关联卡池" : "本期卡池",
      backLabel:source ? "返回来源" : "返回招募", title:source ? source.item.label : season.title,
      rows, count:Math.max(1, Math.ceil(rows.length / 6)), selected:0, selection:[]};
  }
  function bannerPage(book, index) {
    const first = index * 6;
    const entries = book.rows.slice(first, first + 6).map((banner, i) =>
      `<button class="banner-row" data-banner="${first+i}" aria-pressed="${book.selected === first+i}">
        <span>${escape(banner.name)}</span><span>${escape(banner.mode)} · ${escape(banner.kind)}</span>
        <span>${escape(banner.focus || "暂无推荐")}</span><span>#${escape(banner.id)}</span>
      </button>`);
    const enabled = !!book.rows[book.selected];
    return `<h3 class="banner-title">${escape(book.title)}</h3>
      <b class="banner-total">共 ${book.rows.length} 个卡池</b>
      <div class="banner-heading"><span>卡池名称</span><span>类型</span><span>推荐对象</span><span>本地编号</span></div>
      <div class="banner-options">${entries.join("") || "<p>暂无关联卡池。</p>"}</div>
      <div class="screen-actions banner-actions">
        <span>同名卡池可按本地编号区分。</span>
        ${action("查看池内","members",enabled)}${action("打开招募","open-banner",enabled)}
      </div>`;
  }
  function memberBook(season, banner) {
    const rows = [];
    for (const item of season.items) {
      const sources = item.sources.filter(s => s.poolId === banner.id);
      if (sources.length) rows.push({...item, sources, inPool:true, featured:sources.some(s => s.featured)});
    }
    rows.sort((a,b) => Number(b.featured) - Number(a.featured));
    return {view:"members",heading:"卡池成员",backLabel:"返回卡池",banner,rows,
      count:Math.max(1,Math.ceil(rows.length / 6))};
  }
  function membersPage(book, index) {
    const first = index * 6;
    const cards = book.rows.slice(first, first + 6).map((item,i) => dropCard(item,first+i));
    const {id,name,mode,kind} = book.banner;
    return `<h3 class="banner-title">${escape(name)}</h3>${action("打开招募","open-banner")}
      <p class="pool-intro">本地编号 #${escape(id)}　${escape(mode)} · ${escape(kind)}　共 ${book.rows.length} 项</p>
      ${cards.length ? `<div class="pool-grid">${cards.join("")}</div>` : '<p class="pool-empty">本池暂无可用的成员资料。</p>'}`;
  }
  function bannerPreview(banner) {
    return `<header class="item-header">
      <span>打开招募 · 离线示意</span>
      <button type="button" data-dismiss aria-label="关闭说明">×</button></header>
      <section class="item-description banner-preview"><h2 id="notice-title">${escape(banner.name)}</h2>
      <p>${escape(banner.mode)} · ${escape(banner.kind)}　#${escape(banner.id)}</p>
      <p>实际入口由游戏处理。此处仅预览所选卡池，不会切期、抽取或消耗资源。</p></section>
      <footer class="item-footer"><button type="button" data-dismiss autofocus>返回</button></footer>`;
  }
  function itemBook(item, columns, inside = false) {
    const title = item.kind === "道具" ? "获得方式" : "关联卡池";
    const text = [item.kind === "道具" ? "附加奖励 · " + (item.sources[0].bonus || "道具") : item.kind];
    if (item.intro) text.push(item.intro);
    text.push("", `${title}　共 ${item.sources.length} 个来源`);
    for (const {pool,date,quantity} of item.sources) {
      text.push([pool, quantity != null && "× " + quantity, date].filter(Boolean).join("　"));
    }
    const book = paginate({label:item.label,short:item.kind+"详情",previewArt:item.art, detail:text.join("\n")},columns);
    book.view = "item";
    book.item = item;
    book.inside = inside;
    book.links = new Set();
    for (const source of item.sources) {
      if (source.poolId != null) book.links.add(source.poolId);
      for (const id of source.relatedIds) book.links.add(id);
    }
    book.backLabel = inside ? "返回池内" : "返回招募";
    book.heading = item.kind + "详情";
    return book;
  }
  function detail(book, index, refreshes = 0) {
    if (book.view === "pool") return poolPage(book,index);
    if (book.view === "banners") return bannerPage(book,index);
    if (book.view === "members") return membersPage(book,index);
    if (book.view === "zoom") return artwork(book.image,true);
    const lines = book.lines.slice(book.perPage * index, book.perPage * (index + 1));
    const button = !book.report ? "" : book.refresh ? action("刷新状态","refresh") : action("返回列表","return-list");
    const feedback = refreshes ? `<span role="status">已刷新状态 · 第 ${refreshes} 次</span>` : "";
    const controls = book.report ? `<div class="screen-actions reader-actions">${feedback}${button}</div>` : "";
    return `<h3>${escape(book.title)}</h3>${book.art && !index ? artwork(book.art) : ""}<article class="reader-copy">${lines.map(line =>
      `<p>${escape(line) || "&nbsp;"}</p>`).join("")}</article>${controls}`;
  }
  return {grid, layout, result, action, entry, rikiEntry, editor, detail, paginate, report, readerTabs, seasonBooks, itemBook, itemPreview, bannerBook, memberBook, bannerPreview};
})();
