    if SeasonBossLogic and SeasonBossLogic.HasOfflineTerms and SeasonBossLogic.HasOfflineTerms(conf.nId) then
        add('弑神斗场', function() SeasonBossLogic.OpenOfflineTerms(conf.nId, back) end)
    end
