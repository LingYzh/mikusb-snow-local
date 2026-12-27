-- Only one native list page is materialized at a time. The same item widgets are reused.
function tbClass:ShowLocalPage(index, id)
    local view = self.localView
    if not view or view ~= Gacha.localView or not view.pages[index] then return end
    if self.localPage and view.pageOf[self.nId] == self.localPage then
        view.previous[self.localPage] = self.nId
    end
    self.localPage, self.localRows = index, view.pages[index]
    if view.pageOf[id] ~= index then id = view.previous[index] or self.localRows[1].nGachaId end
    self.tbCacheGroup, self.bCheckInit, self.nCacheID = {}, nil, id
    self:OnRspOpenTime()
end

function tbClass:AddLocalNavigation(first)
    local view, n = self.localView, self.localPage
    if not view or #view.pages <= 1 then return first end
    local function button(label, dest)
        local item = self.ItemContent:GetChildAt(first)
        if not item then
            item = LoadWidget('/Game/UI/UMG/Gacha/Widgets/uw_gacha_list.uw_gacha_list_C')
            self.ItemContent:AddChild(item)
        end
        first = first + 1
        item:Display({sLocalNav=label, bSelect=false, OnTouch=function()
            if self:CanInput() and not UI.IsOpen('Connection') and not UI.IsOpen('GachaTap') then
                self:ShowLocalPage(dest)
            end
        end})
        WidgetUtils.SelfHitTestInvisible(item)
    end
    if n == 1 and view.hasCurrent then
        button("往期招募  ›", view.lastArchive or 2)
    else
        local start = view.hasCurrent and 2 or 1
        view.lastArchive = n
        if view.hasCurrent then button("‹  当期与常驻", 1) end
        if n > start then button("‹  上一页", n - 1) end
        if n < #view.pages then
            button(string.format("下一页  %d/%d  ›", n - start + 1, #view.pages - start + 1), n + 1)
        end
    end
    return first
end
