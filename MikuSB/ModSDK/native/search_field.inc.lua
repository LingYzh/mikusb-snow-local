
-- Borrow only the styled text box. LoadUI does not run Edit:OnInit or
-- Edit:OnOpen, so the template never opens or binds its own confirmation.
local function mountSearch(screen, initial, onQuery, onSubmit)
    local function valid(value)
        if type(value) ~= "string" then return false end
        local length = utf8.len(value)
        return length and length <= 64 and not value:find("[%z\1-\31\127]")
            and not value:find("\194[\128-\159]") and not value:find("\226\128[\168\169]")
            and not value:find("\237[\160-\191]")
    end

    local ok, field = pcall(function()
        local cfg = UI.GetConfig and UI.GetConfig("Edit")
        local donor = cfg and cfg.UIWidgetClass and LoadUI and LoadUI(cfg.UIWidgetClass)
            or LoadWidget("/Game/UI/UMG/Edit/umg_edit.umg_edit_C")
        local box = donor and donor.EditNameTxt
        if not box or not valid(initial) then return end
        box:RemoveFromParent()
        WidgetUtils.Visible(box)
        if box.SetRenderOpacity then box:SetRenderOpacity(1) end
        box:SetHintText("搜索期号或名称")
        box:SetMaxInputNum(64)
        box.bCanInputSpace = true
        box:SetText(initial)

        local editor = {widget=box, donor=donor}
        local current, updating = initial, false
        function editor.alive()
            return not editor.disposed and IsValid(screen) and IsValid(box)
                and (not screen.IsOpen or screen:IsOpen())
        end
        function editor.covered()
            return not editor.disposed and IsValid(screen) and IsValid(box)
                and UI.tbWidget and UI.tbWidget[screen.pIndex] == screen
        end
        function editor.set(value)
            if not editor.alive() or not valid(value) then return false end
            current, updating = value, true
            box:SetText(value)
            updating = false
            return true
        end
        local function accept(value)
            if updating or not editor.alive() then return false end
            if valid(value) then return true end
            editor.set(current)
            return false
        end
        local function changed(_, value)
            if value == current or not accept(value) then return end
            editor.edited = true
            if editor.focus then editor.focus(true) end
            current = value
            onQuery(value)
        end
        local function committed(_, value, method)
            if editor.focus and editor.alive() then editor.focus(false) end
            if method ~= 1 or not accept(value) then return end
            editor.committed = true
            current = value
            screen:SetFocus()
            onSubmit(value)
        end
        box.OnTextChanged:Add(screen, changed)
        box.OnTextCommitted:Add(screen, committed)
        function editor.dispose()
            if editor.disposed then return end
            editor.disposed, editor.focus = true, nil
            if editor.timer and UE4.Timer.Cancel then UE4.Timer.Cancel(editor.timer) end
            editor.timer = nil
            if not IsValid(box) then return end
            local function unbind(event, fn)
                if event.Remove then event:Remove(screen,fn) end
            end
            pcall(unbind,box.OnTextChanged,changed)
            pcall(unbind,box.OnTextCommitted,committed)
        end
        return editor
    end)
    if ok then return field end
end

-- Change only this detached instance. Some bridges expose a setter, others
-- expose just the style, and some silently discard assignments to a copy.
local function searchPalette(kit, box)
    local ink = kit.color("20314A")
    local function matches()
        local value
        if box.GetForegroundColor then
            local ok, color = pcall(box.GetForegroundColor,box)
            if ok then value = color end
        end
        value = value or (box.WidgetStyle and box.WidgetStyle.ForegroundColor)
        if not value then return false end
        local c, target = value.SpecifiedColor or value, ink.SpecifiedColor
        return c.A > .98 and math.abs(c.R-target.R) < .001 and math.abs(c.G-target.G) < .001
            and math.abs(c.B-target.B) < .001
    end
    local function foreground(tint)
        if box.SetForegroundColor then box:SetForegroundColor(tint.SpecifiedColor) end
    end
    local function styleInk(tint)
        local style = box.WidgetStyle
        if style and style.ForegroundColor then style.ForegroundColor = tint end
    end
    pcall(foreground,ink)
    local ok, dark = pcall(matches)
    if not (ok and dark) then
        pcall(styleInk,ink)
        ok, dark = pcall(matches)
    end
    local lightPaper = ok and dark
    local paper = lightPaper and "FFFFFF" or "243A55"
    if not lightPaper then
        -- Do not leave a write-only editor with dark ink on dark paper.
        ink = kit.color("FFFFFF")
        pcall(foreground,ink)
        pcall(styleInk,ink)
    end
    pcall(function()
        local style = box.WidgetStyle
        if style and style.FocusedForegroundColor then style.FocusedForegroundColor = ink end
    end)
    pcall(function()
        local fill = kit.color(paper)
        if box.SetBackgroundColor then box:SetBackgroundColor(fill.SpecifiedColor)
        elseif box.WidgetStyle and box.WidgetStyle.BackgroundColor then box.WidgetStyle.BackgroundColor = fill end
    end)
    return lightPaper, paper
end

-- Slate may focus the editable child inside a box. Poll only the focus
-- getters exported by this build. Without them, edit and commit still give
-- immediate feedback, and the native focused brush remains intact.
local function watchSearchFocus(field)
    local timer = UE4 and UE4.Timer
    if not timer or not timer.Add then return end
    local box, probes = field.widget, {}
    for _, key in ipairs({"HasKeyboardFocus","HasFocusedDescendants","HasAnyUserFocus"}) do
        local ok, getter = pcall(function() return box[key] end)
        if ok and getter then probes[#probes+1] = getter end
    end
    local function sample()
        field.timer = nil
        if not field.alive() then
            -- DoDisable marks a covered child closed until its stack returns.
            -- Keep its bindings, but do not poll a hidden editor.
            if field.covered() then return field.focus(false) end
            return field.dispose()
        end
        local focused = false
        for i = #probes,1,-1 do
            local ok, value = pcall(probes[i],box)
            if not ok or type(value) ~= "boolean" then table.remove(probes,i)
            elseif value then focused = true break end
        end
        if #probes == 0 then return end
        if focused then field.observedFocus = true end
        field.focus(focused)
        field.timer = timer.Add(.1,sample)
    end
    function field.resume()
        if not field.timer and #probes > 0 and not field.disposed then sample() end
    end
    field.resume()
end

-- The native editor draws the text, placeholder, IME composition, selection
-- and caret. The four non-interactive strips leave its full hit area intact.
local function drawSearch(kit, field)
    local box = field.widget
    local light, fill = searchPalette(kit,box)
    field.mode = light and "native" or "native-dark"
    local idle, active = light and "74869C" or fill, light and "3F58D8" or "42DBFC"
    local paper = kit.block(333,123,824,58,fill,2)
    local input = kit.add(box,332,122,826,60,6,true)
    local edges = {
        kit.block(332,122,826,1,idle,7), kit.block(332,181,826,1,idle,7),
        kit.block(332,123,1,58,idle,7), kit.block(1157,123,1,58,idle,7),
    }
    local width, focused, placeholder = 826, false
    local function outline()
        local t = focused and 3 or 1
        kit.move(edges[1],332,122,width,t)
        kit.move(edges[2],332,182-t,width,t)
        kit.move(edges[3],332,122+t,t,60-2*t)
        kit.move(edges[4],332+width-t,122+t,t,60-2*t)
    end
    function field.focus(state)
        if focused == state then return end
        focused = state
        for _, edge in ipairs(edges) do edge.tint(state and active or idle) end
        outline()
    end
    watchSearchFocus(field)
    return function(nextWidth, _, hint)
        if field.disposed then return end
        if width ~= nextWidth then
            width = nextWidth
            kit.move(paper,333,123,width-2,58)
            kit.move(input,332,122,width,60)
            outline()
        end
        if placeholder ~= hint then
            placeholder = hint
            box:SetHintText(hint)
        end
    end
end
