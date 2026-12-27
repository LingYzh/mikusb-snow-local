-- The same six rows serve a whole season and a filtered item source.
-- Store an index per page so switching back never selects a different rerun.
local function makeSeasonPicker(kit,button,setPager,inspect,open)
    local picker, rows, headers = {}, {}, {}
    local offers, page, selected
    local total = kit.label(1188,154,334,42,24,"53647B",true)
    local hint = kit.label(364,774,682,40,22,"53647B")
    hint.set("同名卡池可按本地编号区分。")
    local columns = {
        {384,300,25,"卡池名称",12}, {704,196,22,"类型",8},
        {920,320,23,"推荐对象",13}, {1260,242,21,"本地编号",10}
    }
    for i,c in ipairs(columns) do headers[i] = kit.label(c[1],202,c[2],32,21,"53647B") end
    local function current() return offers[selected[page]] end
    local function choose(i)
        selected[page] = (page-1)*6+i
        picker.draw()
    end
    for i=1,6 do
        local y = 244+(i-1)*80
        local cells = {}
        local hit = button(364,y,1158,72,22,"",function() choose(i) end)
        for j,c in ipairs(columns) do cells[j] = kit.label(c[1],y+18,c[2],36,c[3],"20314A") end
        rows[i] = function(data,active)
            hit.show(data ~= nil)
            for _,cell in ipairs(cells) do cell.show(data ~= nil) end
            if not data then return end
            if active then hit.style("5055D6","FFFFFF","4246C6")
            else hit.style("EEF2F7","20314A","DFE5EE") end
            local names = {data.label,data.kind,data.lead.label,"#"..data.id}
            for j,value in ipairs(names) do
                cells[j].set(shorten(value,columns[j][5]),active and "FFFFFF" or "20314A")
            end
        end
    end
    local members = button(1076,758,192,64,25,"查看池内",function() inspect(current()) end)
    local enter = button(1284,758,238,64,25,"打开招募",function() open(current()) end)
    enter.style("5055D6","FFFFFF","4246C6")
    local function show(on)
        total.show(on)
        hint.show(on)
        members.show(on)
        enter.show(on)
        for i,label in ipairs(headers) do
            label.show(on)
            if on then label.set(columns[i][4]) end
        end
    end
    function picker.draw()
        show(true)
        total.set("共 "..#offers.." 个卡池")
        setPager(page,math.ceil(#offers/6))
        for i, bind in ipairs(rows) do
            local at = (page-1)*6+i
            bind(offers[at],selected[page] == at)
        end
    end
    function picker.turn(step)
        local to = page+step
        local first = (to-1)*6+1
        if first < 1 or first > #offers then return end
        page = to
        selected[page] = selected[page] or first
        picker.draw()
    end
    function picker.start(list)
        offers, page, selected = list, 1, {1}
    end
    function picker.hide()
        show(false)
        for _,bind in ipairs(rows) do bind(nil) end
    end
    function picker.reset()
        picker.hide()
        offers, page, selected = nil,nil,nil
    end
    return picker
end
