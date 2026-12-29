-- Canvas-only engine boundary for the assembled native menu. Track the
-- elements produced by the real kit. Interact through UMG button delegates.
local replay = {failures=0}
local function remove(widget)
    local parent = widget.parent
    if parent and parent.children then
        for i, child in ipairs(parent.children) do
            if child == widget then table.remove(parent.children, i) break end
        end
    end
    widget.parent = nil
end

local function rootFor(screen,header)
    local root = ctrl()
    -- The stock card can paint outside the replacement. Hiding only the
    -- named buttons or scroll area leaves their ancestors and siblings intact.
    local shade, shell, card = ctrl(), ctrl(), ctrl()
    root.children = {shade, shell}
    root.stock = {shade, shell}
    shell.children = {card, screen.ScrollContent, screen.BtnSubmit, screen.BtnOk}
    local function link(parent)
        for _, child in ipairs(parent.children) do
            child.parent, child.RemoveFromParent = parent, remove
            function child:GetParent() return self.parent end
            function child:SetRenderOpacity(value) self.opacity = value end
            function child:GetRenderOpacity() return self.opacity or 1 end
        end
    end
    link(root)
    link(shell)
    function screen:PlayOpenAnimation()
        card:SetVisibility(UE4.ESlateVisibility.Hidden)
        UE4.Timer.NextFrame(function()
            if not self.stopped then card:SetVisibility(UE4.ESlateVisibility.Visible) end
        end)
    end
    function screen:StopAllAnimations() self.stopped = true end
    function root:GetChildrenCount() return #self.children end
    function root:GetChildAt(i) return self.children[i+1] end
    function root:RemoveChild(w)
        if w.parent ~= self then return false end
        remove(w)
        return true
    end
    function root:AddChildToCanvas(widget)
        assert(not widget.parent, "控件仍挂在原父级")
        self.children[#self.children+1] = widget
        widget.parent = self
        local slot = {}
        function slot:SetAnchors(a)
            local anchor = header and 0 or .5
            assert(a.Minimum.X == .5 and a.Minimum.Y == anchor and a.Maximum.X == .5 and a.Maximum.Y == anchor)
        end
        function slot:SetPosition(v) widget.x, widget.y = v.X + 800, v.Y + (header and 0 or 448) end
        function slot:SetSize(v) widget.w, widget.h = v.X, v.Y end
        function slot:SetZOrder(z) widget.z = z end
        widget.Slot = slot
        return slot
    end
    return root
end

replay.rootFor = rootFor
function replay.prepare(failAfterMount)
    UE4.UButton, UE4.UImage, UE4.UTextBlock = "button", "image", "text"
    UE4.FAnchors = function() return {} end
    UE4.FLinearColor = function(r,g,b,a) return {R=r,G=g,B=b,A=a} end
    UE4.FSlateColor = function() return {} end
    UE4.UUMGLibrary.GetSlateColorFromHex = function(hex)
        local function channel(n) return tonumber(hex:sub(n,n+1),16) / 255 end
        return {SpecifiedColor=UE4.FLinearColor(channel(1),channel(3),channel(5),channel(7))}
    end
    UE4.ETextJustify = {Center="center"}
    UE4.UWidgetLayoutLibrary = {
        GetViewportSize=function() return UE4.FVector2D(1920,1080) end,
        GetViewportScale=function() return 1 end,
    }
    function NewObject(kind, screen)
        assert(screen == UI.GetUI("Screen") or screen == UI.GetUI("RikiMain"))
        if failAfterMount and kind == "image" then
            local root = screen.WidgetTree.RootWidget
            if #root.children > #root.stock then
                replay.failures = replay.failures + 1
                error("模拟已挂载遮罩后无法继续创建图片")
            end
        end
        local w = ctrl()
        w.kind, w.enabled, w.RemoveFromParent = kind, true, remove
        function w:SetColorAndOpacity(color) self.color = color.SpecifiedColor or color end
        function w:SetRenderOpacity(value) self.opacity = value end
        if kind == "button" then
            function w:SetIsEnabled(value) self.enabled = value end
            function w:SetBackgroundColor(color) self.background = color end
        elseif kind == "text" then
            w.Font = {Size=18}
            function w:SetFont(font) self.Font = Copy(font) end
            function w:SetJustification(value) self.justify = value end
        else
            assert(kind == "image")
            function w:SetBrushFromAtlasInterface(texture, match)
                assert(match)
                self.texture = texture.id
                self.Brush = {ImageSize={X=600,Y=200}}
            end
        end
        return w
    end
    local loadUI, loadWidget = LoadUI, LoadWidget
    function LoadUI(name)
        local w = loadUI(name)
        if name == "screen" then
            w.WidgetTree = {RootWidget=rootFor(w)}
        elseif w and w.EditNameTxt then
            w.EditNameTxt.kind, w.EditNameTxt.RemoveFromParent = "edit", remove
            function w.EditNameTxt:SetRenderOpacity(value) self.opacity = value end
        end
        return w
    end
    function LoadWidget(path)
        local w = loadWidget(path)
        if w and w.text then
            for _, text in ipairs({w.text, w.text_1, w.untext}) do text.Font = {Size=18} end
        elseif w and w.TxtLevelSelect then
            w.TxtLevelSelect.Font = {Size=18}
        end
        return w
    end
end

function replay.checkFallback(screen, epoch)
    local root = screen.WidgetTree.RootWidget
    if replay.epoch ~= epoch then
        replay.epoch = epoch
        replay.attempts = (replay.attempts or 0) + 1
    end
    assert(replay.failures == replay.attempts, "一次登录应只尝试一次不兼容的画布")
    assert(#root.children == #root.stock, "创建中断后残留自绘控件")
    for i, child in ipairs(root.stock) do
        assert(root.children[i] == child and child.visible and child:GetRenderOpacity() == 1,
            "创建中断后原生背景没有恢复")
    end
    assert(screen.ScrollContent.visible and screen.BtnOk.visible and screen.BtnSubmit.visible)
end

function replay.run(context)
    local main = context.main
    local choose, oldHistory = NativeSoloMenu.Choose, 0
    function NativeSoloMenu.Choose(title, ...)
        if title == "历期 DLC" then oldHistory = oldHistory + 1 end
        return choose(title, ...)
    end
    local function current()
        local w = assert(UI.GetUI("Screen"), "未显示自绘窗口")
        assert(w == UI.GetTop():GetTopChild())
        local root = w.WidgetTree.RootWidget
        for _, stock in ipairs(root.stock) do
            assert(stock.parent ~= root or not stock.visible, "原生背景或白卡片仍在自绘窗口下方")
        end
        return w
    end
    local function elements()
        return current().WidgetTree.RootWidget.children
    end
    local function checkGeometry()
        local hits, mask, minZ = {}, nil, math.huge
        for _, w in ipairs(elements()) do
            if w.kind and w.visible then
                if w.kind == "image" and w.vis == UE4.ESlateVisibility.Visible then
                    assert(not mask and w.x == -160 and w.y == -92 and w.w == 1920 and w.h == 1080,
                        "遮罩未完整覆盖视口或另有图片拦截点击")
                    local c = w.color
                    assert(c.A > 0 and c.A < 1 and math.max(c.R,c.G,c.B) < .25, "遮罩应为半透明暗底")
                    mask = w
                else
                    minZ = math.min(minZ, w.z)
                    assert(w.x >= 0 and w.y >= 0 and w.w > 0 and w.h > 0
                        and w.x+w.w <= 1600 and w.y+w.h <= 896, "控件超出画布 " .. w.kind)
                    if w.kind == "button" or w.kind == "edit" then
                        assert(w.vis == UE4.ESlateVisibility.Visible)
                        for _, other in ipairs(hits) do
                            assert(w.x+w.w <= other.x or w.x >= other.x+other.w
                                or w.y+w.h <= other.y or w.y >= other.y+other.h, "控件点击区域重叠")
                        end
                        hits[#hits+1] = w
                    else
                        assert(w.vis == UE4.ESlateVisibility.HitTestInvisible)
                    end
                end
            end
        end
        assert(mask and mask.z < minZ, "缺失拦截底层点击的全屏遮罩")
    end
    local function find(kind, x, y, width)
        local match
        for _, w in ipairs(elements()) do
            if w.visible and w.kind == kind and w.x == x and (not y or w.y == y)
                and (not width or w.w == width) then
                assert(not match, "点击区重复 " .. kind .. " x=" .. x)
                match = w
            end
        end
        return match
    end
    local function button(x, y)
        local w = assert(find("button", x, y), "找不到按钮 " .. x .. "," .. tostring(y))
        assert(w.w > 0 and w.h > 0 and w.z == 8006 and w.background.A == 0)
        return w
    end
    local function tap(x, y)
        local w = button(x, y)
        assert(w.enabled, "按钮不可用 " .. x)
        click(w)
        frame()
    end
    local function text(value, x)
        for _, w in ipairs(elements()) do
            if w.visible and w.kind == "text" and (not x or w.x == x) and w.value:find(value, 1, true) then
                assert(utf8.len(w.value) and w.Font.Size > 0 and w.color)
                return w
            end
        end
        error("未显示文字 " .. value)
    end
    local function field()
        local box = assert(find("edit", 332, 122), "同窗输入框缺失")
        assert(not box.focused and box.limit == 64 and box.visible and not UI.IsOpen("Edit"))
        return box
    end
    local function searchValue(value)
        local box = field()
        assert(box:GetText() == value and box.hint:find("搜索"), "原生搜索输入未保留 " .. value)
        assert(box.opacity == 1 and box.z == 8006 and box.h == 60, "文字、选区和光标必须随编辑器可见")
        assert(not find("text",350), "输入区仍然有独立文字覆盖层")
        local top = assert(find("image",332,122,box.w))
        assert(top.z > box.z and (top.h == 1 or top.h == 3))
        assert(top.vis == UE4.ESlateVisibility.HitTestInvisible and find("image",333,123,box.w-2))
    end
    local function checkFill(image, hex)
        local c = image.color
        for i, key in ipairs({"R","G","B"}) do
            local s = tonumber(hex:sub(2*i-1,2*i),16) / 255
            local linear = s <= .04045 and s/12.92 or ((s+.055)/1.055)^2.4
            assert(math.abs(c[key] - linear) < .0001, "未将 #" .. hex .. " 的 " .. key .. " 转为线性颜色")
        end
        assert(c.A == 1)
    end
    local function reader(needle)
        assert(button(332,32).w == 190 and text("返回",336).visible)
        assert(not UI.IsOpen("MessageBox") and not find("edit",332,122), "详情未切换到自绘阅读页")
        checkGeometry()
        local heading = assert(find("text",364,148), "阅读页标题缺失")
        assert(heading.value ~= "")
        local body = {}
        for i = 0,11 do
            local line = find("text",364,214+i*48)
            if line then body[#body+1] = line.value end
        end
        local value = heading.value .. "\n" .. table.concat(body)
        assert(#body > 0 and value:find(needle,1,true), value)
    end
    local function open()
        click(main.BtnSurvey)
        frame()
        text("单机中心")
        text("共用主题", 364)
        searchValue("")
        return current()
    end
    local function closed()
        assert(not UI.IsOpen("Screen") and not UI.IsOpen("Edit") and not UI.IsOpen("MessageBox"))
        assert(UI.GetTop() == main and oldHistory == 0, "返回大厅前打开了旧往期列表")
        context.unchanged()
    end

    frame() -- let the native card's opening animation finish
    if movieReplay then
        return movieReplay.run(context,current,find,tap,text,field,searchValue,closed)
    end
    local screen, box = current(), field()
    box:SetText("共用主题")
    context.cover(screen)
    assert(current()==screen and field()==box)
    searchValue("共用主题")
    box:SetText("")
    local count = #elements()
    checkGeometry()
    local panel = assert(find("image",0,0,1600))
    assert(panel.h == 896 and find("image",0,0,286).h == 896)
    checkFill(find("image",0,0,286), "1D2C41")
    checkFill(find("image",1284,758), "5055D6")
    searchValue("")
    assert(box.w == 826 and box.h == 60)
    for i, label in ipairs({"历期 DLC","历期招募","其他玩法","模组"}) do
        local tab = button(0,148+(i-1)*86)
        assert(tab.w == 286 and tab.h == 76)
        local caption = text(label,4)
        assert(caption.y >= tab.y and caption.y+caption.h <= tab.y+tab.h)
    end
    local cells = {}
    for i = 1, 23 do
        local x, y = 332+(i-1)%6*206, 214+(i-1)//6*82
        local cell = button(x,y)
        cells[i] = cell
        assert(cell.w == 192 and cell.h == 68)
        local caption = text("第" .. (24-i) .. "期",x+4)
        assert(caption.y >= y and caption.y+caption.h <= y+cell.h)
    end
    assert(not find("button",1362,460) and not find("button",1354,35))
    assert(button(1284,758).enabled and not button(1174,122).enabled)
    text("进入本期")
    local oldEnter = button(1284).click
    local firstFill, nextFill = find("image",332,214), find("image",538,214)
    checkFill(firstFill, "5055D6")
    local normal = nextFill.color.R
    assert(firstFill.color.R ~= normal)
    tap(538,214)
    assert(firstFill.color.R == normal)
    checkFill(nextFill,"5055D6")
    text("第 22 期",364)
    text("切换并进入")
    tap(1156,460)
    text("第 1 期",364)
    tap(1348,122)
    text("共用主题",364)
    assert(not UI.IsOpen("MessageBox"))

    -- All filtering happens in the current window and preserves the input.
    box:SetText("共用主题")
    searchValue("共用主题")
    local focusRing = find("image",332,122,box.w)
    assert(focusRing.h == 3)
    checkFill(focusRing,"42DBFC")
    checkFill(find("image",333,123,box.w-2),"243A55")
    checkGeometry()
    assert(#elements() == count and field() == box and current() == screen)
    assert(button(332,214).w == 604 and button(950,214).w == 604)
    tap(950,214)
    text("第 12 期",364)
    box:SetText("第 ４ 期")
    searchValue("第 ４ 期")
    checkGeometry()
    assert(button(332,214).w == 1222 and button(1102).y < 758)
    assert(button(1174,122).enabled and not cells[2].visible)
    click(cells[2]) -- stale click from the old two-column arrangement
    text("2023.07",364)
    box.OnTextCommitted:fire(box:GetText(),1)
    frame()
    assert(current() == screen and not UI.IsOpen("MessageBox"))
    -- Follow a real center row through the private season lookup. Only the
    -- asset manager is simulated. No image is loaded during typing or selection.
    local original, originalGet, calls = Resource, GetTexture, 0
    local sprite, localized = UE4.UPaperSprite, UE4.ULocalizedTexture
    UE4.UPaperSprite, UE4.ULocalizedTexture = "sprite", "localized"
    DLC_Logic.tbActivityConf[4].nIcon = 2400004
    Resource = {Get=function(id)
        if id==2400004 then return "/Game/UI/Picture/DLC4/example.example" end
    end}
    function GetTexture(_,id)
        calls = calls + 1
        assert(id==2400004)
        return {id=id,Cast=function(_,kind) return kind=="localized" end}
    end
    assert(calls == 0)
    tap(1102)
    assert(current() == screen)
    reader("2023.07")
    reader("角色试用")
    local art
    for _, w in ipairs(elements()) do if w.texture then art=w end end
    assert(calls==1 and art and art.visible and art.texture==2400004,"原生详情未从已选择的期次加载配图")
    assert(art.x==1106 and art.w==416 and math.abs(art.h-416/3)<.01)
    assert(find("text",364,214).w == 700 and find("text",364,406).w == 1158)
    -- The same Screen handles the synopsis and its enlarged picture. A
    -- missing gacha table must not block returning to the original search.
    do
        local previous = Gacha
        Gacha = nil
        tap(766,32)
        reader("耶洛沙")
        tap(1106,154)
        text("返回详情",336)
        checkGeometry()
        assert(art.visible and art.w==1184 and not find("button",766,32))
        context.back(true)
        reader("耶洛沙")
        tap(890,32)
        text("暂无可用的卡池资料")
        checkGeometry()
        assert(not art.visible and not find("button",940,145))
        tap(642,32)
        reader("角色试用")
        assert(current()==screen and art.visible and calls==1)
        Gacha = previous
        context.unchanged()
    end
    Resource, GetTexture = original, originalGet
    UE4.UPaperSprite, UE4.ULocalizedTexture = sprite, localized
    DLC_Logic.tbActivityConf[4].nIcon = nil
    oldEnter()
    assert(not UI.IsOpen("MessageBox") and current() == screen)
    context.back(true)
    assert(current() == screen and not UI.IsOpen("MessageBox"))
    assert(not art.visible)
    tap(1102)
    reader("角色试用")
    assert(not art.visible and find("text",364,214).w==1158,"缺图后残留旧图或留白")
    tap(332,32)
    searchValue("第 ４ 期")
    tap(1284)
    context.answer("第 4 期",false)
    searchValue("第 ４ 期")
    text("2023.07",364)
    context.unchanged()

    box = field()
    box:SetText("没有匹配%[")
    searchValue("没有匹配%[")
    checkGeometry()
    text("没有匹配的结果",364)
    assert(not find("button",1102) and not button(1284).enabled)
    click(button(1284))
    frame()
    assert(not UI.IsOpen("MessageBox") and field() == box)
    tap(1174,122)
    assert(box:GetText() == "" and button(1284).enabled)
    searchValue("")
    box:SetText("逆 风")
    searchValue("逆 风")
    text("逆风回声",364)
    context.back(true)
    assert(field() == box and box:GetText() == "")
    searchValue("")
    text("共用主题",364)
    context.back()
    closed()

    -- Reproduce the observed "36" search with a non-contiguous period id.
    DLC_Logic.tbActivityConf[36] = {nId=36, sMainUI="Theme", nEnterStartTime=1, nCloseEndTime=10}
    Localization.tbData["ui.TxtDLC36.BtnStory"] = "雪原回响" .. string.rep("雪",505) .. "末尾"
    local second = open()
    box:SetText("4")
    oldEnter()
    frame()
    assert(second ~= screen and current() == second and field():GetText() == "")
    local inline = field()
    for _, query in ipairs({"36", "雪原"}) do
        inline:SetText(query)
        searchValue(query)
        assert(field() == inline and button(332,214).w == 1222)
        text("第 36 期",364)
        text("雪原回响",364)
    end
    -- A commit can carry the final IME text without a preceding final change.
    inline.value = "雪原回响"
    inline.OnTextCommitted:fire(inline:GetText(),1)
    frame()
    assert(current() == second and not UI.IsOpen("MessageBox"))
    searchValue("雪原回响")
    tap(1102)
    reader("雪原回响")
    tap(1354,35)
    reader("末尾")
    tap(1100,35)
    reader("雪原回响")
    tap(332,32)
    assert(current()==second and field()==inline)
    searchValue("雪原回响")
    local long = string.rep("雪",62) .. "回响"
    inline:SetText(long)
    searchValue(long)
    assert(field() == inline and inline:GetText() == long)
    tap(1498,32)
    closed()
    DLC_Logic.tbActivityConf[36] = nil
    Localization.tbData["ui.TxtDLC36.BtnStory"] = nil
    open()
    tap(36,790)
    closed()

    open()
    field():SetText("23")
    tap(0,234)
    checkGeometry()
    assert(field():GetText() == "" and field().w == 1048 and not find("button",1348,122))
    text("卡池目录")
    text("当期、常驻与往期卡池")
    tap(1102)
    reader("往期")
    tap(36,790)
    text("卡池目录")
    assert(not pools and not UI.IsOpen("MessageBox"))
    tap(1284)
    assert(pools == 1)
    closed()

    -- A cancel must restore a non-first search match, not just the query.
    open()
    field():SetText("共用主题")
    tap(950,214)
    tap(1284)
    context.answer("第 12 期",false)
    searchValue("共用主题")
    text("第 12 期",364)
    checkFill(find("image",950,214),"5055D6")
    tap(332,214)
    local parent, editor, mask = current(), field(), find("image",-160,-92)
    local function contents()
        tap(1284)
        assert(current()==parent and field()==editor and find("image",-160,-92)==mask,"进入二级菜单时重建了窗口")
        checkGeometry()
        text("第 23 期 DLC")
        text("活动主界面")
        text("活动商店")
        assert(button(950,214).w == 604 and not context.shop() and not UI.IsOpen("MessageBox"))
    end
    contents()
    tap(36,790)
    assert(oldHistory == 0 and not context.shop() and current()==parent and field()==editor)
    searchValue("共用主题")
    text("第 23 期",364)
    checkFill(find("image",332,214),"5055D6")
    contents()
    tap(950,214)
    assert(not context.shop())
    tap(1284)
    assert(context.shop() == 23, "未进入第 23 期活动商店 " .. (tips[#tips] or ""))
    closed()

    -- Test the actual LocalSolo_Menu dispatch without a server or any
    -- selectable reward. Each numbered request is checked by the transport.
    local function houseReports()
        local lines = {}
        for i=1,21 do lines[i] = string.format("基地进度 %02d",i) end
        local function report(action, content, page)
            local pages = math.ceil(#content / 10)
            reader(content[(page-1)*10+1])
            assert(find("text",364,148).value == "基地总览")
            assert(find("text",1220,45).value == page .. " / " .. pages)
            assert((find("button",1100,35) ~= nil) == (page > 1))
            assert((find("button",1354,35) ~= nil) == (page < pages))
            for i=1,10 do
                local line = assert(find("text",364,214+(i-1)*48))
                assert(line.value == (content[(page-1)*10+i] or ""), "回执翻页漏行或串页")
            end
            assert(not find("text",364,694) and not find("text",364,742))
            text("返回菜单",40)
            text(action,1288)
            assert(button(1284,758).enabled)
            context.unchanged()
        end
        local function source()
            searchValue("基地总览")
            text("其他玩法",332)
            text("基地总览",364)
            checkFill(find("image",0,320,286),"344A65")
            context.unchanged()
        end
        local sheet = open()
        tap(0,320)
        field():SetText("基地总览")
        source()
        tap(1284)
        assert(current()==sheet and not button(1284).enabled)
        local first = context.houseQuery(1)
        first({sKind="list",sMessage="",tbRows={}})
        report("刷新状态",{"暂无进度信息。可以刷新状态，或返回菜单稍后再看。"},1)
        local previousRefresh = button(1284,758).click
        tap(1284,758)
        local refreshed = context.houseQuery(2)
        previousRefresh()
        first({sKind="list",sMessage="旧回执",tbRows={}})
        assert(current()==sheet and not UI.IsOpen("MessageBox") and not button(1284).enabled)
        refreshed({sKind="list",sMessage=table.concat(lines,"\n"),tbRows={}})
        assert(current()==sheet)
        report("刷新状态",lines,1)
        tap(1354,35)
        report("刷新状态",lines,2)
        tap(1354,35)
        report("刷新状态",lines,3)
        tap(1100,35)
        report("刷新状态",lines,2)
        tap(36,790)
        source()

        tap(1284)
        context.houseQuery(3)({sKind="list",sMessage="基地进度摘要",sOffer="offline-list",
            tbRows={{label="房间一",detail="状态 已开放"}}})
        text("查看进度",364)
        text("房间一")
        tap(1284)
        report("返回列表",{"基地进度摘要"},1)
        tap(1284,758)
        text("查看进度",364)
        text("房间一")
        context.unchanged()
        tap(36,790)
        source()

        -- Inject a synthetic quote directly as a reply. Only press Cancel.
        tap(1284)
        context.houseQuery(4)({sKind="confirm",sMessage="模拟确认，仅测试取消",bDebit=true,sOffer="offline-quote"})
        assert(not UI.IsOpen("Screen"))
        local modal = context.message("模拟确认，仅测试取消")
        assert(modal.DoubleBtns.visible and modal.BtnNo.visible and not modal.SingleBtn.visible)
        assert(modal.TxtConfirm_1.value == "确认扣款" and modal.TxtCancel_1.value == "取消")
        context.answer("模拟确认，仅测试取消",false)
        context.houseQuery(5)({sKind="message",sMessage="状态已刷新。"})
        report("刷新状态",{"状态已刷新。"},1)
        local staleRefresh = button(1284,758).click
        tap(1498,32)
        staleRefresh()
        frame()
        closed()

        local function inspect(number)
            local window = open()
            tap(0,320)
            field():SetText("基地总览")
            local query = button(1284)
            click(query)
            click(query)
            frame()
            local answer = context.houseQuery(number)
            assert(current()==window and not query.enabled)
            return answer, window
        end
        -- A timeout resolves in place. A late answer must not replace the receipt.
        local add, timeout = UE4.Timer.Add
        UE4.Timer.Add = function(delay, fn, ...)
            if delay == 8 then timeout = fn end
            return add(delay,fn,...)
        end
        local late, original = inspect(6)
        UE4.Timer.Add = add
        assert(timeout)()
        frame()
        late({sKind="message",sMessage="超时后的旧消息"})
        assert(current()==original)
        reader("未收到回执")
        tap(1498,32)
        closed()

        -- A foreign filter can be opened over this child by the game.
        -- Only the covered center is ours to close.
        local reply, covered = inspect(7)
        local filter = UI.OpenByType("Screen", UE4.EUIType.Child,
            {tbSort={rule=1,tbRule={{"临时筛选",1}}}}, {tbSort={0,false}}, nothing, nothing)
        assert(filter and filter ~= covered and UI.GetUI("Screen")==filter)
        reply({sKind="message",sMessage="原页面已被覆盖"})
        assert(UI.GetUI("Screen")==filter and UI.tbWidget[covered.pIndex] ~= covered)
        UI.Close(filter)
        frame()
        closed()

        -- Relogin can reuse the same account and token. Neither a queued
        -- cancel refresh nor an outstanding response belongs to the new visit.
        local quote = inspect(8)
        quote({sKind="confirm",sMessage="上一轮的确认",sOffer="old"})
        click(context.message("上一轮的确认").BtnNo)
        context.relogin()
        closed()
        local stale = inspect(9)
        context.relogin()
        stale({sKind="message",sMessage="上一轮的回执"})
        closed()

        -- The close affordances stay live while the request is in flight.
        for index = 10,11 do
            local delayed = inspect(index)
            if index == 10 then tap(1498,32) else context.back() end
            closed()
            delayed({sKind="message",sMessage="不再打开已主动关闭的菜单"})
            closed()
        end
    end
    houseReports()

    -- The SDK example provides a real three-level browse/reader stack.
    local function browse(filtered)
        local shell = open()
        local input = field()
        tap(0,320)
        input:SetText("历期速览")
        text("历期速览")
        text("浏览期次")
        tap(1284)
        checkGeometry()
        assert(current()==shell and field()==input)
        text("有主题首页")
        text("无主题首页")
        assert(not UI.IsOpen("MessageBox"))
        tap(1284)
        checkGeometry()
        assert(current()==shell and field()==input)
        text("当前23期")
        if filtered then
            -- The second filtered item is well beyond the second source row.
            field():SetText("共用主题")
            tap(950,214)
            text("第12期",954)
            checkFill(find("image",950,214),"5055D6")
        end
        tap(1284)
        assert(current()==shell)
        if filtered then
            reader("第 12 期")
            reader("当前选中：否")
        else
            reader("共用主题")
            reader("当前选中：是")
        end
    end
    browse(true)
    context.back()
    searchValue("共用主题")
    text("第12期",954)
    checkFill(find("image",950,214),"5055D6")
    tap(36,790)
    text("无主题首页")
    context.back(true)
    text("浏览期次")
    searchValue("历期速览")
    text("历期速览")
    field():SetText("关于单机中心")
    text("查看说明")
    tap(1284)
    reader("关于单机中心")
    reader("Lua Mod SDK")
    tap(36,790)
    text("查看说明")
    tap(0,406)
    text("查看信息")
    text("其他玩法 › 历期速览")
    tap(1284)
    reader("当前环境只支持查看模组信息")
    tap(36,790)
    text("查看信息")
    tap(36,790)
    closed()
    browse()
    local oldBack = button(36,790).click
    tap(1498,32)
    oldBack()
    frame()
    closed()

    -- A new login for the same uid and token invalidates every prior layer.
    browse()
    oldBack = button(36,790).click
    context.relogin()
    oldBack()
    frame()
    closed()

    open()
    field():SetText("4")
    tap(1284)
    click(context.message("第 4 期").BtnOk)
    context.relogin()
    closed()
    open()
    local stale = button(1284).click
    box = field()
    NativeSoloMenu.Invalidate()
    box:SetText("4")
    box.OnTextCommitted:fire("4",1)
    stale()
    frame()
    assert(pools == 1)
    closed()
end

return replay
