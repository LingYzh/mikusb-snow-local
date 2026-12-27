"""Patch the current PAK's Activity.lua and encode it for the game loader."""

import sys
from pathlib import Path

from cryptography.hazmat.primitives.ciphers import Cipher, algorithms, modes


LUA_KEY = b"E1671E910EB54736B49908575F08CAFB"


def replace_once(source: str, old: str, new: str) -> str:
    if source.count(old) != 1:
        raise ValueError(f"expected one occurrence of {old!r}")
    return source.replace(old, new, 1)


def encode_lua(text: str) -> bytes:
    data = text.encode("utf-8")
    aligned = len(data) - len(data) % 16
    cipher = Cipher(algorithms.AES(LUA_KEY), modes.ECB())
    encryptor = cipher.encryptor()
    return encryptor.update(data[:aligned]) + encryptor.finalize() + data[aligned:]


def patch_activity(text: str) -> str:
    text = replace_once(
        text,
        "    --签到\n    if Sign.CheckOpen() then\n        return true\n    end\n",
        "    -- Offline activity list does not require an automatic sign popup.\n",
    )
    text = replace_once(
        text,
        "    -- 特别邀请打脸\n    if Activity.CheckSpInvite() then\n        return\n    end\n\n    --签到\n    if Sign.CheckOpen(true) then\n        return\n    end\n",
        "    -- Offline activity rewards remain available from their activity pages.\n",
    )
    text = replace_once(
        text,
        "s2c.Register('Activity_UpdateActiveWidget',function(tbParam)\n    UI.CloseConnection()",
        "s2c.Register('Activity_UpdateActiveWidget',function(tbParam)\n"
        "    UI.CloseConnection()\n"
        "    if tbParam and tbParam.sErr then return UI.ShowTip(tbParam.sErr) end",
    )
    text = replace_once(text, "return EnergyExchange.HaveAward()", "return EnergyExchange.HaveAward(tbConf.nId)")
    text = replace_once(
        text,
        '''        Activity.tbAwardCDList[tbParam.nId] = nil
    end

    local sUI = UI.GetUI("Activity")''',
        '''        Activity.tbAwardCDList[tbParam.nId] = nil
    end
    if tbParam and tbParam.sErr then return UI.ShowTip(tbParam.sErr) end

    local sUI = UI.GetUI("Activity")''',
    )
    text = replace_once(
        text,
        "----初始化\nfunction Activity._OnInit()",
        """-- Update the brush only after the current activity's image has loaded.
function Activity.SetPageArtBrush(image, texture, matchSize)
    if not IsValid(image) or not IsValid(texture) then return false end
    if texture:Cast(UE4.UPaperSprite) or texture:Cast(UE4.ULocalizedTexture)
        or texture:Cast(UE4.UVtaSlateTexture) then
        image:SetBrushFromAtlasInterface(texture, matchSize)
    elseif texture:Cast(UE4.UMaterialInterface) then
        image:SetBrushFromMaterial(texture)
    else
        image:SetBrushFromTexture(texture, matchSize)
    end
    return true
end

function Activity.SetPageArt(image, source, matchSize)
    if not IsValid(image) then return end
    local texture
    if (type(source) == "number" and source > 0) or (type(source) == "string" and source ~= "") then
        texture = GetTexture(image, source)
    end
    local loaded = Activity.SetPageArtBrush(image, texture, matchSize)
    image:SetVisibility(loaded and UE4.ESlateVisibility.SelfHitTestInvisible or UE4.ESlateVisibility.Collapsed)
end

function Activity.SetSignTitleFallback(widget, titleKey)
    local label = widget.OfflineSignTitle
    if not titleKey or titleKey == "" then
        WidgetUtils.Collapsed(label, true)
        return
    end
    if not label then
        local titleImage = widget.ImgTitle
        local layout = titleImage and UE4.UWidgetLayoutLibrary.SlotAsCanvasSlot(titleImage)
        if not layout then return end
        label = NewObject(UE4.UTextBlock, widget)
        if not label then return end
        local slot = titleImage:GetParent():AddChildToCanvas(label)
        slot:SetLayout(layout:GetLayout())
        slot:SetAutoSize(true)
        slot:SetZOrder(layout:GetZOrder())
        local timePanel = widget.PanelTime or widget.Time
        local font = timePanel and timePanel.Txtnew and timePanel.Txtnew.Font or label.Font
        font.Size = 58
        label:SetFont(font)
        label:SetShadowOffset(UE4.FVector2D(2, 3))
        label:SetShadowColorAndOpacity(UE4.FLinearColor(0, 0, 0, 0.85))
        widget.OfflineSignTitle = label
    end
    label:SetText(Text(titleKey))
    WidgetUtils.SelfHitTestInvisible(label)
end

----初始化
function Activity._OnInit()""",
    )

    return text


def main(source: Path, output: Path) -> None:
    text = patch_activity(source.read_text(encoding="utf-8-sig"))
    encrypted = encode_lua(text)
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_bytes(encrypted)
    print(f"encoded Activity.lua: {len(encrypted)} bytes")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit("usage: build_offline_activity_script.py source.lua output.lua")
    main(Path(sys.argv[1]), Path(sys.argv[2]))
