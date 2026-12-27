"""Compose all local Lua changes from the same client tree. No archive or install operations."""
from pathlib import Path
from hashlib import sha256
from functools import partial
from contextlib import redirect_stdout
import argparse
import json
import sys

from build_offline_activity_script import patch_activity
from build_offline_sign_scripts import activity_adapters, write_script
import build_local_adapters as base
import build_native_menu as native
import build_card_callbacks as cards
import build_replay_adapters as gameplay
from adapters.gacha import compose as gacha
from adapters.history import compose as history
from adapters.rmol import compose as rmol
from adapters.sevendays import compose as sevendays
from adapters.girlrush import compose as girlrush
from adapters.modes import compose as modes
from adapters.tower import compose as tower
from adapters.duel import compose as duel
from adapters.shop import compose as shop
from adapters.mall import compose as mall
from adapters.defend import compose as defend
from adapters.boss import compose as boss
from adapters.pool_details import compose as pool_details


def transforms():
    items = {}

    def register(group, patches):
        for name, patch in patches.items():
            if name in items:
                raise ValueError(f"Conflicting local changes: {name}")
            items[name] = group, patch

    register("activity", {"Activity/Activity.lua": patch_activity})
    register("activity", activity_adapters())
    # native.online starts with base.online. Never apply its training hook twice.
    register("solo", {k: v for k, v in base.ADAPTERS.items() if k != "Launch/Online/Online.lua"})
    register("menu", native.ADAPTERS)
    register("cards", cards.ADAPTERS)
    for group, module in (("stages", gameplay), ("pools", gacha), ("history", history), ("rmol", rmol),
                          ("sevendays", sevendays), ("girlrush", girlrush), ("modes", modes),
                          ("tower", tower), ("duel", duel),
                          ("shop", shop), ("defend", defend), ("boss", boss)):
        register(group, {name: partial(module.compose, name) for name in module.FILES})
    # Additional changes to already adapted callbacks must preserve earlier fixes.
    def extend(module, name, previous, text):
        return module.compose(name, previous(text))

    for group, module in (("details", pool_details), ("mall", mall)):
        for name in module.FILES:
            if name in items:
                origin, previous = items[name]
                items[name] = origin + "+" + group, partial(extend, module, name, previous)
            else:
                register(group, {name: partial(module.compose, name)})
    return items


def compose(source: Path, review: Path, output: Path | None = None, *, mods=()):
    steps = transforms()
    if mods:
        sdk = str(Path(__file__).resolve().parent.parent / "ModSDK")
        sys.path.insert(0, sdk)
        try:
            import modsdk_core
            import modsdk_native
            steps = modsdk_native.extend_transforms(steps, modsdk_core.load_project(mods))
            vm = modsdk_core.make_lua()
        finally:
            sys.path.pop(0)
    folders = [p.resolve() for p in (source, review, output) if p is not None]
    for i, folder in enumerate(folders):
        for other in folders[i + 1:]:
            if folder.is_relative_to(other) or other.is_relative_to(folder):
                raise ValueError("Use independent source, review and staging directories")
    if review.exists() and any(review.iterdir()):
        raise ValueError("Choose an empty review directory")
    texts = {}
    for name, (group, patch) in sorted(steps.items()):
        raw = (source / name).read_bytes()
        text = patch(raw.decode("utf-8-sig").replace("\r\n", "\n"))
        if not isinstance(text, str) or not text.strip():
            raise ValueError(name)
        if mods:
            modsdk_core.check_lua(vm, text, "@" + name)
        texts[name] = group, sha256(raw).hexdigest(), text

    manifest = []
    for name, (group, digest, text) in texts.items():
        plain = review / name
        plain.parent.mkdir(parents=True, exist_ok=True)
        plain.write_bytes(text.encode("utf-8"))
        entry = dict(file=name, group=group, source=digest, review=sha256(plain.read_bytes()).hexdigest())
        if output:
            staged = output / name
            staged.parent.mkdir(parents=True, exist_ok=True)
            write_script(text, staged)
            entry["staged"] = sha256(staged.read_bytes()).hexdigest()
        manifest.append(entry)
    return manifest


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="Readable Game/Content/Script source")
    parser.add_argument("review", type=Path, help="New directory for plain scripts")
    parser.add_argument("--stage", type=Path, help="Optional package staging tree ending in Game/Content/Script")
    parser.add_argument("--mod", type=Path, action="append", default=[],
                        help="Explicitly include a trusted local Lua Mod directory (repeatable)")
    args = parser.parse_args()
    with redirect_stdout(sys.stderr):
        result = compose(args.source, args.review, args.stage, mods=args.mod)
    print(json.dumps(result, indent=2))
