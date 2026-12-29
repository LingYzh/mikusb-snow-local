/* 宿主只传入一次可见目录快照。所有序号在回调边界转换为 Lua 的 1 基。 */
window.SnowCenter = (() => {
  const ui = SoloUI;
  const small = window.matchMedia("(max-width: 840px)");
  const limit = text => Array.from(String(text || "")).slice(0, 64).join("");
  const normalize = text => String(text || "").toLowerCase().replace(/\s/g, "")
    .replace(/[０-９]/g, digit => String(digit.charCodeAt(0) - 65296));
  const period = text => normalize(text).match(/^第?0*(\d+)期?$/);
  const periodLabel = /^第\s*([0-9０-９]+)\s*期\s*[·・:：—-]?\s*/;
  let unmount;

  function prepare(row, index) {
    const match = (row.label || "").match(periodLabel) || (row.short || "").match(periodLabel);
    const id = match ? normalize(match[1]) : "";
    return {
      id, index, label: row.label || row.short || "未命名",
      name: (row.label || "").replace(periodLabel, "") || (id ? "未命名活动" : row.short),
      current: row.current === true, subtitle: row.subtitle, detail: row.detail, action: row.action,
      terms: normalize([row.label, row.short, row.keywords].join(" "))
    };
  }

  function matches(row, query) {
    const number = period(query);
    return row.id && number ? number[1] === row.id.replace(/^0+(?=\d)/, "") : row.terms.includes(normalize(query));
  }

  function render(page, onPick, onBack, onFallback) {
    if (unmount) unmount();
    const root = document.getElementById("preview");
    const find = selector => root.querySelector(selector);
    const groups = page.groups && page.groups.length ? page.groups : [{ label: "单机中心", rows: [] }];
    let group = groups[page.group - 1] ? page.group - 1 : 0;
    let index = (page.index || 1) - 1;
    let query = limit(page.query);
    let rows, filtered, expanded = false;

    function selectRow(next, focus) {
      index = next;
      const previous = find(".row[aria-pressed=true]");
      if (previous) previous.setAttribute("aria-pressed", "false");
      const selected = find(`[data-row="${index}"]`);
      if (selected) selected.setAttribute("aria-pressed", "true");
      const old = find(".detail");
      if (old) old.remove();
      find(".split").insertAdjacentHTML("beforeend",
        ui.detail(rows[index], ["seasons", "recruit", "more", "mods"][group] || "more"));
      find(".workspace").classList.toggle("expanded", expanded);
      if (focus) (expanded && small.matches ? find(".detail") : selected).focus();
      else if (selected && !expanded) {
        const list = selected.parentNode;
        const bounds = list.getBoundingClientRect();
        const row = selected.getBoundingClientRect();
        if (row.bottom > bounds.bottom) list.scrollTop += row.bottom - bounds.bottom;
      }
    }

    function refresh() {
      filtered = rows.filter(row => matches(row, query));
      const split = find(".split");
      const hasQuery = !!query;
      find('[data-action="clear"]').hidden = !hasQuery;
      find(".search kbd").hidden = hasQuery;
      if (!filtered.length) {
        split.innerHTML = ui.empty(!!normalize(query), groups[group].empty);
        return;
      }
      if (!filtered.some(row => row.index === index)) index = filtered[0].index;
      split.innerHTML = `<section class="list" aria-label="可用内容">
        <div class="list-title"><span>${group === 0 ? "活动期次" : "可用入口"}</span>
          <span aria-live="polite">共 ${filtered.length} 项</span></div>
        <div class="rows">${filtered.map(row => ui.row(row, row.index, row.index === index)).join("")}</div>
      </section>`;
      selectRow(index, false);
    }

    function draw() {
      const category = groups[group];
      rows = (category.rows || []).map(prepare);
      const current = rows.find(row => row.current);
      const caption = current && (current.id ? `当前第 ${current.id} 期` : `当前 · ${current.label}`);
      root.innerHTML = `<section class="window catalog">
        ${ui.titlebar(page.title || "单机中心", typeof onFallback === "function")}
        <div class="workspace">
          ${ui.rail(groups, group)}
          <div class="content">
            <div class="toolbar">
              <h2>${ui.escape(category.label)}</h2>
              ${current ? `<span class="current" title="${ui.escape(current.label)}">${ui.icon("current")}${ui.escape(caption)}</span>` : ""}
              ${ui.search(query, group < 2 ? "搜索期号或名称" : "搜索名称")}
            </div>
            <div class="split"></div>
          </div>
        </div>
        <footer class="footer">
          <span><kbd>↑ ↓</kbd>选择</span><span><kbd>/</kbd>搜索</span>
          <span><kbd>Enter</kbd>确定</span><span><kbd>Esc</kbd>返回</span>
        </footer>
      </section>`;
      refresh();
    }

    function clear() {
      query = "";
      find("#query").value = "";
      refresh();
      find("#query").focus();
    }

    function back() {
      if (expanded && small.matches) {
        expanded = false;
        find(".workspace").classList.remove("expanded");
        find(".row[aria-pressed=true]").focus();
        return true;
      }
      if (query) {
        clear();
        return true;
      }
      onBack();
      return false;
    }

    function chooseGroup(next, navigate = true) {
      if (groups[next].launch || groups[next].direct) {
        if (!navigate) return find(`[data-category="${next}"]`).focus();
        if (groups[next].launch) return groups[next].launch();
        return onPick({group:next+1,index:1,query:""});
      }
      if (next !== group) {
        group = next;
        index = 0;
        query = "";
        expanded = false;
        draw();
      }
      find(`[data-category="${group}"]`).focus();
    }

    function click(event) {
      const button = event.target.closest("button");
      if (!button || !root.contains(button)) return;
      const data = button.dataset;
      if (data.category !== undefined) return chooseGroup(+data.category);
      if (data.row !== undefined) {
        expanded = small.matches;
        return selectRow(+data.row, true);
      }
      if (data.action === "back") return back();
      if (data.action === "clear") return clear();
      if (data.action === "fallback" && onFallback) return onFallback();
      if (data.action === "enter" && rows[index] && rows[index].action) {
        onPick({group: group + 1, index: index + 1, query});
      }
    }

    function input(event) {
      if (event.target.id !== "query" || event.isComposing) return;
      query = limit(event.target.value);
      if (query !== event.target.value) event.target.value = query;
      refresh();
    }

    function keydown(event) {
      if (event.defaultPrevented || event.isComposing || event.keyCode === 229 ||
          event.ctrlKey || event.altKey || event.metaKey || document.querySelector("dialog[open]")) return;
      const key = event.key;
      const target = event.target.nodeType === 1 ? event.target : document.body;
      const editing = target.id === "query";
      const onRail = target.closest(".rail");
      const delta = key === "ArrowDown" ? 1 : key === "ArrowUp" ? -1 : 0;
      if (key === "Escape") back();
      else if (key === "/" && !editing && !expanded) find("#query").focus();
      else if (editing && (key === "Enter" || delta) && filtered.length) selectRow(index, true);
      else if (editing) return;
      else if (onRail && delta) chooseGroup((Number(target.dataset.category) + delta + groups.length) % groups.length, false);
      else if (onRail && key === "Enter" && Number(target.dataset.category) !== group) {
        chooseGroup(Number(target.dataset.category));
      }
      else if (onRail && (key === "ArrowRight" || key === "Enter") && filtered.length) selectRow(index, true);
      else if (target.closest(".detail") && key === "ArrowLeft") {
        if (expanded) back();
        else find(".row[aria-pressed=true]").focus();
      }
      else if (target.closest(".detail")) return;
      else if (key === "ArrowLeft") find(".rail [aria-pressed=true]").focus();
      else if (key === "ArrowRight" && target.closest(".row")) {
        if (small.matches) { expanded = true; selectRow(index, true); }
        else (find(".detail button") || find(".detail")).focus();
      }
      else if (delta && filtered.length && !expanded) {
        const position = filtered.findIndex(row => row.index === index);
        selectRow(filtered[(position + delta + filtered.length) % filtered.length].index, true);
      }
      else return;
      event.preventDefault();
    }

    function resize() {
      if (!small.matches && expanded) {
        expanded = false;
        find(".workspace").classList.remove("expanded");
      }
    }
    draw();
    root.addEventListener("click", click);
    root.addEventListener("input", input);
    root.addEventListener("compositionend", input);
    document.addEventListener("keydown", keydown);
    small.addListener(resize);
    unmount = () => {
      root.removeEventListener("click", click);
      root.removeEventListener("input", input);
      root.removeEventListener("compositionend", input);
      document.removeEventListener("keydown", keydown);
      small.removeListener(resize);
    };
    return {back, destroy: unmount};
  }

  return {render, matches: (row, query) => matches(prepare(row, 0), query)};
})();
