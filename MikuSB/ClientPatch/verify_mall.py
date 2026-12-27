"""Replay the supplied client Lua and local IB catalog without a client or a socket."""
import argparse
from datetime import datetime, timedelta, timezone
from decimal import Decimal
import json
from pathlib import Path

from lupa.lua54 import LuaRuntime

from adapters.mall import compose as mall
from build_client_scripts import transforms


def stamp(value, *_):
    if not value:
        return -1
    date = datetime.strptime(value.strip("[]"), "%Y%m%d%H%M")
    return int(date.replace(tzinfo=timezone(timedelta(hours=8))).timestamp())


def verify(scripts, resources):
    vm = LuaRuntime(unpack_returned_tuples=True)
    env = vm.globals()
    env.ParseTime = stamp
    vm.execute((mall.HERE / "replay.lua").read_text("utf-8"))
    steps = transforms()
    original = {}
    for path in mall.FILES:
        source = (scripts / path).read_text("utf-8-sig")
        original[path] = source
        adapted = steps[path][1](source)
        vm.compile(adapted, name="@" + path)
        if path in (mall.IB, mall.MONTH, mall.EVENT, mall.DIAMOND, mall.CELL, mall.ORDINARY, mall.DETAIL):
            env[Path(path).stem] = vm.execute(adapted, name="@" + path)
    vm.execute((mall.HERE.parent / "native_menu.inc.lua").read_text("utf-8"))
    raw = json.loads((resources / "purchase/ibgoods.json").read_text("utf-8-sig"))
    # Match LoadIBGoods, which ignores unaddressable legacy rows.
    rows = [row for row in raw if row.get("GoodsId") and isinstance(row.get("Type"), int)]
    assert rows and len({r["GoodsId"] for r in rows}) == len(rows)
    env.catalog = vm.table_from(rows, recursive=True)
    env.setup()
    checks = 0
    for row in rows:
        if row["Type"] == 3:
            continue
        currency, amount = row.get("Cost2") or row["Cost"]
        slot = 2 if row.get("Cost2") else 1
        start, end = (stamp(row.get(k)) for k in ("OffStartTime", "OffEndTime"))
        for now in {env.now, *(v for t in (start, end) if t > 0 for v in (t - 1, t))}:
            active = start <= now and (end < 0 or now < end)
            rate = Decimal(str(row.get("OffRate") or 0))
            expected = int(amount * rate / 100) if active and rate > 0 else amount
            env.check_quote(row["GoodsId"], now, slot, 0 if currency == 100 else currency,
                            0 if currency == 100 else expected)
            checks += 1
    env.check_widgets(vm.execute(original[mall.MONTH], name="@unmodified-month-card"))
    env.check_callbacks()
    print(f"Mall OK: {len(rows)} goods, {checks} quotes, month card, event, exchange, cart, session reset")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("scripts", type=Path)
    parser.add_argument("resources", type=Path)
    args = parser.parse_args()
    verify(args.scripts, args.resources)
