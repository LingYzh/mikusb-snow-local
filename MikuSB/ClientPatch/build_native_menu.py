"""Compose readable Lua only. Online.lua includes all six-adapter baseline changes for that file."""
from __future__ import annotations
import argparse
import importlib.util
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parent

def once(body: str, source: str, target: str) -> str:
    if body.count(source) != 1:
        raise ValueError(f"Expected a single client anchor: {source!r}")
    return body.replace(source, target)

def online(body: str) -> str:
    spec = importlib.util.spec_from_file_location("local_adapters", ROOT / "build_local_adapters.py")
    adapters = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(adapters)
    body = adapters.online(body)
    extension = (ROOT / "adapters" / "native_menu.inc.lua").read_text(encoding="utf-8-sig")
    body = once(body, "function Online.RequestLocalPractice()\n",
                "do\n" + extension + "\nend\n\nfunction Online.RequestLocalPractice()\n"
                "    local menuLogin = NativeSoloMenu.BeginLogin()\n")
    body = once(body, "            nLocalPracticeVersion = 1,",
                "            nLocalMenuVersion = 1, nLocalMenuLogin = menuLogin,\n            nLocalPracticeVersion = 1,")
    body = once(body, "    local cfg = data.tbLocalTraining",
                "    if data.sLocalMenu then NativeSoloMenu.Advertised(data) end\n    local cfg = data.tbLocalTraining")
    return body

def main(body: str) -> str:
    body = once(body, """        if tbConf.sPreview then
            WidgetUtils.SetVisibleOrCollapsed(self.BtnPreview, DLC_Logic.CheckShowPreview())
        end""", """        WidgetUtils.SetVisibleOrCollapsed(self.BtnPreview, DLC_Logic.CheckShowPreview() == true)""")
    body = once(body, "function tbClass:OnClose()\n",
                'function tbClass:OnClose(sReason)\n'
                '    if sReason == "Logout" and NativeSoloMenu and NativeSoloMenu.Invalidate then NativeSoloMenu.Invalidate() end\n')
    body = once(body, "                Questionnaire.OpenQuestionnaire()",
              "                if NativeSoloMenu and NativeSoloMenu.Ready() then return NativeSoloMenu.Open() end\n"
              "                Questionnaire.OpenQuestionnaire()")
    body = once(body, "    Questionnaire.RefreshQuestionnaire()\n",
              "    Questionnaire.RefreshQuestionnaire()\n    if NativeSoloMenu then NativeSoloMenu.ShowButton(self) end\n")
    return once(body, "                WidgetUtils.Collapsed(self.CanvasPanel_416)\n",
              "                if not (NativeSoloMenu and NativeSoloMenu.ShowButton(self)) then\n"
              "                    WidgetUtils.Collapsed(self.CanvasPanel_416)\n"
              "                end\n")

def setup(body: str) -> str:
    return once(body, "        self.ListSystem:AddItem(pObj)\n    end\n",
                "        self.ListSystem:AddItem(pObj)\n    end\n"
                "    if NativeSoloMenu and NativeSoloMenu.AttachSettings then NativeSoloMenu.AttachSettings(self) end\n")

def dorm(body: str) -> str:
    body = once(body, "    --self:UpdateTaskInfo()",
                "    if NativeSoloMenu and NativeSoloMenu.Ready() then self:UpdateTaskInfo() end")
    body = once(body, "    -- WidgetUtils.Collapsed(self.PanelTask)\n    if not self.tbCfg then return end",
                """    if not self.PanelTask then return end
    WidgetUtils.Collapsed(self.PanelTask)
    if not self.tbCfg or not self.TxtTask or not self.Item then return end""")
    body = once(body, "        if tbTask then\n            local ret = HouseOverview.GetShowRedDotType",
                """        local reward = tbTask and tbTask.tbRewards and tbTask.tbRewards[1]
        if reward and reward[1] and reward[2] and reward[3] and reward[4] and reward[5] then
            local ret = HouseOverview.GetShowRedDotType""")
    return once(body, """                --Dump(widget.tbParam)
                if widget and widget.tbParam then
                    HouseOverview:GetReward(widget.tbParam.nAreaID,widget.tbParam.nTaskID)
                end""", """                if not widget or not widget.tbParam or self.tbCfg.nAreaID ~= tbData.nAreaID then return end
                if not NativeSoloMenu or not NativeSoloMenu.Ready() then return UI.ShowTip("请重新登录后再领取。") end
                local status = HouseOverview.GetShowRedDotType(tbData.nTaskID)
                if status == Achievement.STATUS_GOT then return UI.ShowTip("该区域奖励已领取。") end
                if status ~= Achievement.STATUS_CAN then return UI.ShowTip("请先完成该区域任务。") end
                HouseOverview:GetReward(tbData.nAreaID, tbData.nTaskID)""")

def dorm_tab(body: str) -> str:
    return once(body, "    -- if self.tbInfo.nTaskID then", """    if NativeSoloMenu and NativeSoloMenu.Ready() and self.tbInfo.nTaskID and self.Tip
        and HouseOverview.GetShowRedDotType(self.tbInfo.nTaskID) == Achievement.STATUS_CAN then
        WidgetUtils.SelfHitTestInvisible(self.Tip)
    end
    -- if self.tbInfo.nTaskID then""")

ADAPTERS = {
    "Launch/Online/Online.lua": online,
    "UMG/Main/umg_main.lua": main,
    "UMG/SetUp/umg_setup.lua": setup,
    "UMG/House/Mode/Widgets/uw_dorm_modeinfo.lua": dorm,
    "UMG/House/Mode/Widgets/uw_dorm_modeitemBtn.lua": dorm_tab,
}

def compose(source: Path, output: Path):
    if output.resolve().is_relative_to(source.resolve()):
        raise ValueError("Choose an independent review directory")
    staged = {}
    for name, transform in ADAPTERS.items():
        text = (source / name).read_text(encoding="utf-8-sig")
        staged[name] = transform(text)
    for name, text in staged.items():
        path = output / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8", newline="\n")
    return list(staged)

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    print(json.dumps(compose(args.source, args.output), indent=2))
