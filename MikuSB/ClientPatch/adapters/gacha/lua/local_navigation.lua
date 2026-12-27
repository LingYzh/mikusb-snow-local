function tbClass:DisplayLocalNavigation()
    local label = self.tbData.sLocalNav
    self.currentWidget = nil
    WidgetUtils.Collapsed(self.VerticalBox)
    WidgetUtils.Collapsed(self.TagUp)
    WidgetUtils.Collapsed(self.TagSP1)
    WidgetUtils.Collapsed(self.TagSP2)
    WidgetUtils.Collapsed(self.TagTime)
    WidgetUtils.Collapsed(self.TagRookie)
    WidgetUtils.Collapsed(self.Icon)
    WidgetUtils.Collapsed(self.Role)
    self.TxtName:SetText(label)
    self.TxtCheckName:SetText(label)
    self:SetSelect()
end
