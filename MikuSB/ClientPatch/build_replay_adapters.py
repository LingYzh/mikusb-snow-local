"""Small client-side fixes for local battle, shop and house replies using provided Lua sources."""
from pathlib import Path

FILES = ("Launch/Role/Role.lua", "Launch/Daily/Daily.lua", "House/HouseMessageHandle.lua", "Purchase/IBShop.lua")


def compose(path, text):
    def after(anchor, insertion):
        nonlocal text
        if text.count(anchor) != 1:
            raise ValueError(f"{path} expected one {anchor!r}")
        text = text.replace(anchor, anchor + insertion, 1)

    # Only intercept explicit failures. Keep every success path and callback intact.
    if path == FILES[0]:
        after("s2c.Register(Role.REQ_ENTER_LEVEL, function(tbRet)\n",
              "    if tbRet.sErr then\n"
              "        var.nSeed = nil\n"
              "        UI.CloseConnection()\n"
              "        return UI.ShowTip(Text(tbRet.sErr))\n"
              "    end\n")
        after("s2c.Register(Role.REQ_LEVEL_MOPUP, function(tbParam)\n    UI.CloseConnection()\n",
              "    if tbParam.sErr then return UI.ShowTip(Text(tbParam.sErr)) end\n")
    elif path == FILES[1]:
        after("s2c.Register('Daily_LevelMoppingUp', function(tbParam)\n    UI.CloseConnection()\n",
              "    if tbParam.sErr then return UI.ShowTip(Text(tbParam.sErr)) end\n")
    elif path == FILES[2]:
        # Actors already received the updated state. The panel can close in flight.
        after("            HousePlayerChar:ShowOrUpdatePlayerRing()\n        end\n    end\n    local ui = UI.GetUI('DormMaster')\n",
              "    if not ui then return end\n")
    elif path == FILES[3]:
        after("s2c.Register('IBLogic_ChangeLimit', function(tbParam)\n    UI.CloseConnection()\n",
              "    if tbParam and tbParam.sErr then return UI.ShowTip(Text(tbParam.sErr)) end\n")
    else:
        raise ValueError(path)
    return text


def generate(source, output):
    source, output = Path(source).resolve(), Path(output).resolve()
    if source == output or output in source.parents or source in output.parents:
        raise ValueError("Use a separate output tree")
    for path in FILES:
        result = compose(path, (source / path).read_text(encoding="utf-8-sig"))
        dest = output / path
        dest.parent.mkdir(parents=True, exist_ok=True)
        dest.write_text(result, encoding="utf-8", newline="\n")


if __name__ == "__main__":
    import argparse
    cli = argparse.ArgumentParser()
    cli.add_argument("source", type=Path)
    cli.add_argument("output", type=Path)
    args = cli.parse_args()
    generate(args.source, args.output)
