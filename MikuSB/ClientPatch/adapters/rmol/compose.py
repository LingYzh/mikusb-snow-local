"""Compose small text overlays for the existing solo RMOL flow, with exact anchor checks."""
from pathlib import Path

HERE=Path(__file__).resolve().parent
BASE='_Mod/RMOL/'
CORE=BASE+'DLC_RMOL.lua'
MAIN=BASE+'UMG/umg_rmol_main.lua'
NORMAL=BASE+'UMG/umg_rmol_process_level.lua'
CHALLENGE=BASE+'UMG/umg_rmol_challenge.lua'
FORMATION=BASE+'UMG/umg_rmol_formation.lua'
PAUSE=BASE+'UMG/umg_fight_rmol_pause.lua'
REWARD=BASE+'UMG/umg_rmol_reward.lua'
FILES=(CORE,MAIN,NORMAL,CHALLENGE,FORMATION,PAUSE,REWARD)

def compose(path,text):
    path=str(path).replace('\\','/')
    text=text.replace('\r\n','\n')
    def swap(old,new):
        nonlocal text
        hits=text.count(old)
        if hits!=1:raise ValueError((path,hits,old))
        text=text.replace(old,new,1)
    def after(anchor,body):swap(anchor,anchor+'\n'+body)
    def before(anchor,body):swap(anchor,body+'\n'+anchor)
    if path==CORE:
        after("local RMOL_Config = require '_Mod.RMOL.Core.RMOL_Config'.new_config()",
              '\n'+(HERE/'lua/offline.lua').read_text('utf-8').rstrip())
        swap('if nStarTime and nTime < nStarTime then','if not DLC_RMOL.IsOffline() and nStarTime and nTime < nStarTime then')
        swap('if nEndTime and nTime >= nEndTime then','if not DLC_RMOL.IsOffline() and nEndTime and nTime >= nEndTime then')
        after('    PVPIsOpen = function(self)',"        if DLC_RMOL.IsOffline() then return false, '单机模式不提供联机匹配' end")
        after('    Enter = function(self, nGirlID, tbSkillID, funCallback)',
              """        if DLC_RMOL.IsOffline() and (solo.pending or not DLC_RMOL.CheckOfflineLevel(self, nGirlID)) then return end""")
        swap("me:CallGS('DLC_RMOL_EnterLevel', json.encode({ Session = self.Session.ID, Level = self.ID, SkillIDList = tbSkillID, Girl = nGirlID }))",
             "sendLevel(enterApi, { Session = self.Session.ID, Level = self.ID, SkillIDList = tbSkillID, Girl = nGirlID })")
        for name,var in [('LevelEnd','endApi'),('LevelGiveup','giveupApi')]:
            start="        me:CallGS('DLC_RMOL_"+name+"',\n            json.encode({"
            stop='            })\n        )'
            old=text[text.index(start):text.index(stop,text.index(start))+len(stop)]
            swap(old,old.replace(start,'        sendLevel('+var+', {').replace(stop,'        })'))
        for name,var in [('EnterLevel','enterApi'),('LevelEnd','endApi'),('LevelGiveup','giveupApi')]:
            after("s2c.Register('DLC_RMOL_"+name+"', function(tbParam)",
                  "    if received("+var+", tbParam) then return end")
        after("s2c.Register('Online_RMOL_UpdatePlayerInfo', function(_)",
              "    if DLC_RMOL.IsOffline() or (_ and (_.Err or _.sErr)) then notify('单机模式不提供联机匹配') return end")
        for name in ('Get_Grow_Level_Awards','Get_Task_Awards'):
            after("s2c.Register('DLC_RMOL_"+name+"', function(tbParam)",
                  """    if DLC_RMOL.IsOffline() and (tbParam.Err or tbParam.sErr) then
        notify(tbParam.Retry and '奖励保存失败，请重新领取' or '领取条件未满足或奖励已领取')
        return
    end""")
        after("    EventSystem.Trigger('DLC_RMOL_Get_Grow_Level_Awards_Return', tbParam.Levels, tbParam.Awards)",
              """    if DLC_RMOL.IsOffline() and tbParam.Owned and #tbParam.Owned > 0 then
        notify('徽章已拥有，领取进度已保存')
    end""")
        marker='local DLC_RMOL_Girl = {'
        at=text.index(marker)
        end=text.index('        return true\n',at)
        block=text[at:end]
        swap(block,block+"""        if DLC_RMOL.IsOffline() and not modelReady(self.ModelPath) then
            return false, '无法确认当前角色的本地模型'
        end
""")
    elif path==MAIN:
        after('function tbClass:FlushTime()',"""    if DLC_RMOL.IsOffline() then
        WidgetUtils.SelfHitTestInvisible(self.CanvasPanel_113)
        WidgetUtils.Collapsed(self.TxtDay)
        WidgetUtils.SelfHitTestInvisible(self.TxtTime)
        self.TxtTime:SetText('本地单机')
        return
    end""")
    elif path in (NORMAL,CHALLENGE):
        method='SafeOpen' if path==NORMAL else 'Open'
        before("                UI."+method+"('RMOLFormation', tbLevel)",
               "                if not DLC_RMOL.CheckOfflineLevel(tbLevel) then return end")
    elif path==FORMATION:
        swap("""    local tbStoreSlots = json.decode(UE4.UUserSetting.GetString(string.format('DLC_RMOL_SkillSlots_%d', me:Id()), "{}"))""",
             """    local cached = UE4.UUserSetting.GetString(string.format('DLC_RMOL_SkillSlots_%d', me:Id()), "{}")
    local tbStoreSlots
    if DLC_RMOL.IsOffline() then
        local ok, slots = pcall(json.decode, cached)
        tbStoreSlots = {}
        if ok and type(slots) == 'table' then
            for i=1,4 do
                if type(slots[i]) == 'number' then tbStoreSlots[i] = slots[i] end
            end
        end
    else
        tbStoreSlots = json.decode(cached)
    end""")
        after('    self.tbCurGirl = DLC_RMOL.GetGirl(nStoreGirlID)',"""    if DLC_RMOL.IsOffline() then
        local session = DLC_RMOL.GetSession(1)
        if not self.tbCurGirl or not self.tbCurGirl:Available() then self.tbCurGirl = DLC_RMOL.GetGirl(1) end
        local seen = {}
        for i=1,4 do
            local skill = self.tbSkillSlots[i]
            if skill and (skill.Type ~= 'passive' or seen[skill.ID] or not session:CheckSkillSlot(i) or not skill:Available()) then
                self.tbSkillSlots[i] = nil
            elseif skill then
                seen[skill.ID] = true
            end
        end
    end""")
        after('function tbClass:OnOpen(Level, ...)',"""    if DLC_RMOL.IsOffline() and (not Level or Level.Type == 'PVP') then
        UI.Close(self)
        UI.Open('MessageTip', '单机模式不提供联机匹配')
        return
    end""")
    elif path==PAUSE:
        before('                        DLC_RMOL.CurLevel:Giveup(tbInternalInfo)',"""                        if DLC_RMOL.IsOffline() then
                            DLC_RMOL.CurLevel:Giveup(tbInternalInfo, function() GoToMainLevel() end)
                            return
                        end""")
    elif path==REWARD:
        after('    EventSystem.Remove(self.nGotAwardsHandle)',"    EventSystem.Remove(self.nGotTaskAwardsHandle)")
        after("    self.nGotTaskAwardsHandle = EventSystem.On('DLC_RMOL_Get_Task_Awards_Return', function()",
              """        if DLC_RMOL.IsOffline() then
            local _, hasNew = self.tbSession:HaveNew()
            self.tbRewardsList.New = hasNew
            EventSystem.TriggerTarget(self.tbRewardsList, 'FLUSH')
        end""")
    else:raise ValueError(path)
    return text
