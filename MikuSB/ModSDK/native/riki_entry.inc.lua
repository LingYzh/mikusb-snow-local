-- A single removable control on the archive's own canvas. No replacement of
-- RikiMain, its Plot button, its collectible counters or the still-image viewer.
do
    local entry
    function menu.ClearArchiveShortcut()
        local old = entry
        if not old then return end
        entry, modHost.riki = nil, nil
        if catalogInstance and catalogInstance.riki == old.panel then menu.CloseModCatalog() end
        if old.kit and IsValid(old.panel) then old.kit.detach() end
    end

    local function topCanvas(panel)
        local root = panel.WidgetTree and panel.WidgetTree.RootWidget
        if root and root.AddChildToCanvas then return root end
        local widget, last = panel.Plot
        while widget and widget ~= root and widget.GetParent do
            widget = widget:GetParent()
            if widget and widget.AddChildToCanvas then last = widget end
        end
        return last
    end

    -- In the native header the title and return controls occupy opposite
    -- corners. Avoid the two counters and every category's real button, too.
    local function position(panel, root, scale)
        local slate = UE4.USlateBlueprintLibrary
        local core = UE4.UGameCoreLibrary
        if not (slate and slate.GetLocalSize and slate.AbsoluteToLocal and root.GetCachedGeometry
            and core and core.GetAbsolutePosition) then return 694 end
        local geo = root:GetCachedGeometry()
        local size = slate.GetLocalSize(geo)
        if size.X < 700*scale or size.Y < 300*scale then return end
        local blocked = {}
        local function avoid(widget)
            if not widget or not widget.GetCachedGeometry then return end
            local g = widget:GetCachedGeometry()
            local area = slate.GetLocalSize(g)
            if area.X <= 0 or area.Y <= 0 then return end
            local p = slate.AbsoluteToLocal(geo,core.GetAbsolutePosition(g))
            if p.Y < 94*scale and p.Y+area.Y > 18*scale then
                blocked[#blocked+1] = {p.X-12*scale,p.X+area.X+12*scale}
            end
        end
        avoid(panel.Num)
        avoid(panel.Num2)
        for _, item in pairs(panel.tbCacheFunc or {}) do
            if item.btn then avoid(item.btn.BtnClick or item.btn) end
        end
        for _, x in ipairs({694,926,462,1158,230}) do
            local left = size.X/2+(x-800)*scale
            local right = left+212*scale
            local clear = left > 190*scale and right < size.X-190*scale
            for _, span in ipairs(blocked) do
                if left < span[2] and right > span[1] then clear = false break end
            end
            if clear then return x end
        end
    end

    local function active(item)
        return entry == item and login == item.epoch and modHost.atSource(item.panel)
    end

    local function launch(item)
        if not active(item) or pending or menu.ScreenBusy() or UI.IsOpen("MessageBox")
            or UI.IsOpen("Edit") or UI.IsOpen("ItemInfo") or UI.IsOpen("Gacha") then return end
        local info = item.info
        if not modHost.isModEnabled(info.modId) then return menu.ClearArchiveShortcut() end
        local ok, result = pcall(modRuntime.open, modRuntime, nil, info.modId, info.id, "riki")
        if ok and result then
            modHost.log("info","movies.riki","open " .. info.modId)
        else
            modHost.log("warn","movies.riki",ok and "catalog unavailable" or tostring(result))
            UI.ShowTip("片库暂时无法打开，请返回大厅后重试。")
        end
    end

    local function draw(item)
        if not item.info then
            if not modRuntime then modRuntime = makeModFactory()(modHost) end
            local available = modRuntime:collect(nil,nil,"riki")
            if not available.items[1] then
                menu.ClearArchiveShortcut()
                return true
            end
            item.info = available.items[1].public
        end
        local panel = item.panel
        local root = topCanvas(panel)
        if not root then return end
        local kit = makeCanvas(panel,nil,root)
        if not kit then return end
        local x = position(panel,root,kit.scale)
        if not x then return end
        item.kit = kit
        local name = item.info.short or shorten(item.info.title,7)
        local button = kit.button(x,26,212,60,utf8.len(name)>5 and 21 or 26,name,function() launch(item) end)
        button.place(x,26,212,60,46)
        button.style("223859","FFFFFF","315583")
        kit.block(x,26,4,60,"7ADDF3",3)
        kit.block(x+36,53,30,15,"FFFFFF",3)
        kit.block(x+41,57,12,3,"223859",4)
        local lid = kit.block(x+36,41,30,6,"FFFFFF",3).widget
        if lid.SetRenderTransformAngle then lid:SetRenderTransformAngle(-12) end
        modHost.log("info","movies.riki","ready x=" .. x)
        return true
    end

    local function mount(panel)
        if entry and entry.panel == panel then return end
        menu.ClearArchiveShortcut()
        if not menu.Ready() or pending then return end
        local item = {panel=panel,epoch=login}
        entry, modHost.riki = item, panel
        local attempts = 0
        local function attach()
            if entry ~= item then return end
            if not active(item) then return menu.ClearArchiveShortcut() end
            attempts = attempts+1
            local ok, mounted = pcall(draw,item)
            if ok and mounted then return end
            if ok and attempts < 3 then return UE4.Timer.NextFrame(attach) end
            menu.ClearArchiveShortcut()
            modHost.log("warn","movies.riki",ok and "header unavailable" or tostring(mounted))
        end
        UE4.Timer.NextFrame(attach)
    end

    local function unmount(name)
        if name == "rikimain" then menu.ClearArchiveShortcut() end
    end
    EventSystem.On(Event.UIOpen,function(panel)
        if panel and panel.sName == "rikimain" then mount(panel) end
    end)
    EventSystem.On(Event.UIDisable,unmount)
    EventSystem.On(Event.UIClose,unmount)
end
