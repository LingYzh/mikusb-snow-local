"""Snapshot compatibility, cutscene catalogue and gallery navigation. Neither test host can load a movie or write a game save."""
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
from dataclasses import replace

import modsdk_core as core
import modsdk_movies as movies
import modsdk_native as native
import modsdk_preview as preview
from test_catalog import CENTER, DATA, extension
from test_runtime import HOST

GALLERY, = core.load_project([core.SDK_ROOT / "mods/cg_gallery"])
BOUNDARY = """
local h, rows = ...
h.flags, h.writes = {}, 0
function h.movies() return rows end
function h.canManage() return true end
function h.isModEnabled(id) return h.flags[id]~=false end
function h.setEnabled(id, enabled)
    assert(id == "snow.cg_gallery")
    if h.fault then error("write failed") end
    h.flags[id] = enabled
    h.writes = h.writes + 1
    return true
end
local present = h.present
function h.present(page, cb)
    if h.failMovie and page.kind=="movie" then return false end
    return present(page, cb)
end
"""


def session(*mods, bundled=True):
    lua = core.make_lua()
    h = lua.execute(HOST)
    lua.execute(DATA, h)
    lua.execute(BOUNDARY, h, lua.table_from(list(movies.snapshots(include_scenes=True)), recursive=True))
    r = lua.execute(core.render_bundle(list(mods)))(h) if bundled else core.build_runtime(lua, mods, h)
    return h, r, lambda g, i, q="": lua.table(group=g, index=i, query=q)


class MovieTests(unittest.TestCase):
    def test_names_variants_and_source_only_fragments(self):
        items = list(movies.snapshots())
        by_id = {row["id"]: row for row in items}
        self.assertEqual((len(items), len(by_id)), (87, 87))
        self.assertEqual(sum(m["kind"] == "weapon" for m in items), 33)
        self.assertEqual(by_id["weapon 51507"]["name"], "捕心先锋")
        self.assertEqual(by_id["role_girl020a"]["pair"], "role_girl020a_a")
        self.assertEqual(sum(m.get("source") == "extra" for m in items), 4)
        for m in items:
            self.assertFalse({"path", "item", "audio"} & m.keys())
            if m.get("pair"):
                self.assertEqual(by_id[m["pair"]]["pair"], m["id"])
        self.assertFalse(movies.fragments([CENTER]))
        self.assertEqual(len(native.render_adapters([CENTER, GALLERY])), 4)

    def test_cutscene_catalogue_and_native_only_metadata(self):
        items = list(movies.snapshots(include_scenes=True))
        self.assertEqual(items[:87], list(movies.snapshots()))
        self.assertEqual(len({r["id"] for r in items}), 184)
        by_id = {r["id"]: r for r in items if r["kind"] == "scene"}
        self.assertEqual(len(by_id), 97)
        self.assertEqual(sum("pair" in r for r in by_id.values()), 48)
        for row in by_id.values():
            self.assertFalse({"path", "clip", "cues", "folder", "audio", "pool"} & row.keys())
            self.assertTrue(row["name"] and row["caption"] and row["seconds"] > 0)
            if "pair" in row:
                sibling = by_id[row["pair"]]
                self.assertEqual((sibling["pair"], sibling["name"]), (row["id"], row["name"]))
                self.assertNotEqual(row["version"], sibling["version"])
        for invalid in ({"folder": "../"}, {"clip": "../bad"}, {"pair": "nonexistent"},
                        {"sound": "both"}, {"sound": "timeline", "cues": [[0, "Play_../../test"]]},
                        {"sound": "timeline", "cues": [[600, "Play_after_end"]]}):
            broken = movies.scenes()
            broken[0].update(invalid)
            with patch.object(movies.json, "loads", return_value=broken):
                with self.assertRaises(core.SDKError):
                    movies.scenes()

    def test_movie_scopes_and_cutscene_playback(self):
        m = extension("probe", """
local rows=SDK.Game.getMovies("scene")
assert(#rows==97 and #SDK.Game.getMovies("all")==184)
assert(#SDK.Game.getMovies()==87 and #SDK.Game.getMovies("pool")==87)
local original=rows[1].id
assert(rows[1].kind=="scene" and rows[1].collection=="story" and rows[1].seconds>0)
assert(not rows[1].clip and not rows[1].pool and not rows[1].cues)
rows[1].id="mutated"
assert(SDK.Game.getMovies("scene")[1].id==original)
SDK.UI.showCatalog("x",{{label="x",rows={{label="x",movie=original,action="播放",detail="x"}}}},
    function(row) SDK.Game.playMovie(row.movie) end)
""", "game.movies", "ui.catalog")
        for bundled in (True, False):
            h, r, select = session(m, bundled=bundled)
            self.assertTrue(r.open(r, h.close, "probe"))
            h.reply(select(1, 1))
            self.assertEqual((h.page.kind, h.page.movie), ("movie", "scene_openingscene"))
            h.reply(None)
            self.assertEqual((h.page.kind, h.writes, len(h.routes)), ("catalog", 0, 0))
        invalid = extension("probe", 'SDK.Game.getMovies("filesystem")', "game.movies", "ui.catalog")
        h, r, _ = session(invalid)
        self.assertFalse(r.open(r, h.close, "probe"))
        self.assertEqual((h.writes, len(h.logs)), (0, 1))

    def test_gallery_and_return_filter(self):
        for bundled in (True, False):
            h, r, select = session(CENTER, GALLERY, bundled=bundled)
            self.assertTrue(r.open(r, h.close, "snow.center"))
            self.assertEqual(len(h.page.groups[2].rows), 1)
            self.assertEqual(h.page.groups[4].label, "CG 鉴赏")
            self.assertTrue(h.page.groups[4].direct)
            jump = select(2, 1, "常驻")
            jump.direct = 4
            h.reply(jump)
            groups = h.page.groups
            self.assertEqual([len(groups[i].rows) for i in range(1, 8)], [35, 33, 19, 18, 36, 19, 24])
            h.reply(select(7, 2, "过场"))
            self.assertEqual(h.page.movie, groups[7].rows[2].movie)
            h.reply(None)
            self.assertEqual((h.page.group, h.page.index, h.page.query), (7, 2, "过场"))
            h.reply(select(3, 1, "瑞狐"))
            stale = h.reply
            self.assertEqual(h.page.movie, "role_girl024_a")
            h.reply(None)
            self.assertEqual((h.page.group, h.page.index, h.page.query), (3, 1, "瑞狐"))
            self.assertFalse(stale(None))
            h.failMovie = True
            h.reply(select(2, 1))
            self.assertEqual((h.page.kind, h.page.group), ("catalog", 2))
            h.reply(None)
            self.assertEqual((h.page.group, h.page.index, h.page.query), (2, 1, "常驻"))
            self.assertEqual((h.writes, len(h.routes)), (0, 0))

    def test_archive_binds_one_enabled_gallery_without_loading_unrelated_mods(self):
        other = replace(GALLERY, manifest={**GALLERY.manifest, "id": "other", "name": "其他片库"})
        unrelated = replace(CENTER, source='error("should not load")')
        for bundled in (True, False):
            h, r, _ = session(unrelated, GALLERY, other, bundled=bundled)
            root, _ = r.collect(r, None, None, "riki")
            self.assertEqual((len(root["items"]), len(h.logs), h.reads), (1, 0, 0))
            self.assertFalse(r.open(r, h.close, "other", "main", "riki"))
            self.assertTrue(r.open(r, h.close, "snow.cg_gallery", "main", "riki"))
            self.assertEqual(h.page.groups[1].label, "角色影片")
            h.reply(None)
            self.assertEqual(h.closed, 1)
            h.flags["snow.cg_gallery"] = False
            self.assertFalse(r.open(r, h.close, "snow.cg_gallery", "main", "riki"))
            self.assertTrue(r.open(r, h.close, "other", "main", "riki"))
            h.flags["other"] = False
            root, _ = r.collect(r, None, None, "riki")
            self.assertEqual((len(root["items"]), len(h.logs), h.reads, h.writes), (0, 0, 0, 0))

    def test_preference_rebuild_and_reset(self):
        h, r, select = session(CENTER, GALLERY)
        r.open(r, h.close, "snow.center")
        self.assertEqual(len(h.page.groups[5].rows), 1)
        self.assertEqual(h.page.groups[5].rows[1].action, "停用模组")
        self.assertIn("单机中心 › CG 鉴赏\n图鉴首页 › CG 鉴赏", h.page.groups[5].rows[1].detail)
        h.fault = True
        h.reply(select(5, 1))
        self.assertEqual(h.writes, 0)
        self.assertEqual(h.page.groups[5].rows[1].action, "停用模组")
        h.fault = False
        old = h.reply
        old(select(5, 1, "cg"))
        self.assertFalse(old(select(5, 1)))
        self.assertEqual(h.writes, 1)
        self.assertEqual(h.page.groups[4].rows[1].action, "启用模组")
        self.assertEqual((h.page.group, h.page.query), (4, "cg"))
        self.assertEqual(len(h.page.groups[2].rows), 1)
        r.reset(r)
        self.assertFalse(r.open(r, h.close, "snow.cg_gallery"))
        r.open(r, h.close, "snow.center")
        h.reply(select(4, 1))
        self.assertEqual(h.writes, 2)
        self.assertEqual(h.page.groups[4].label, "CG 鉴赏")
        self.assertEqual(h.page.group, 5)
        h.reply(select(4, 1))
        self.assertEqual(h.page.title, "CG 鉴赏")

    def test_no_paths_or_background_playback(self):
        for action in ('SDK.Game.playMovie("role_girl020a")', 'SDK.Mod.openManager()'):
            m = extension("probe", action, "game.movies", "ui.catalog")
            h, r, _ = session(m)
            self.assertFalse(r.open(r, h.close, "probe"))
            self.assertEqual((h.writes, len(h.logs)), (0, 1))
        m = extension("probe", """
assert(not SDK.Mod.canManage())
local rows = SDK.Game.getMovies()
rows[1].id = "../fake.mp4"
assert(SDK.Game.getMovies()[1].id~="../fake.mp4")
SDK.UI.showCatalog("x",{{label="x",rows={{label="x",action="播放",detail="x"}}}},
    function() SDK.Game.playMovie(rows[1].id) end)
""", "game.movies", "ui.catalog")
        h, r, select = session(m)
        self.assertTrue(r.open(r, h.close, "probe"))
        h.reply(select(1, 1))
        self.assertEqual(h.page.kind, "catalog")
        self.assertEqual(len(h.logs), 1)

    def test_switch_is_optional_and_unique(self):
        manifest = {**GALLERY.manifest, "capabilities": ["ui.menu", "game.poolMovies"]}
        with self.assertRaises(core.SDKError):
            core.validate_manifest(manifest)
        second = replace(GALLERY, manifest={**GALLERY.manifest, "id": "other"})
        with self.assertRaises(core.SDKError):
            movies.provider([GALLERY, second])
        only = replace(GALLERY, manifest={**GALLERY.manifest, "capabilities": ["ui.menu", "ui.catalog", "game.movies"]})
        output = movies.extend({movies.GACHA: ("base", lambda text: text)}, [only])
        self.assertEqual(set(output), {movies.GACHA})
        self.assertIn("provider = nil", output[movies.GACHA][1]("function Gacha.PullOpenTime()"))

    def test_movie_html_escapes_data(self):
        page = dict(kind="catalog", group=1, index=1, title="CG", query="",
                    groups=[dict(label="test", rows=[dict(label="</script>", movie="role_girl020a")])])
        encoded = preview.catalog_json(page)
        self.assertNotIn("</script>", encoded)
        self.assertEqual(json.loads(encoded)["groups"][0]["rows"][0]["pairId"], "role_girl020a_a")
        content = preview.document(page)
        self.assertIn("播放仅模拟", content)
        self.assertNotIn("http://", content)
        self.assertNotRegex(content, r'<(?:script|img|iframe)\b[^>]*\bsrc="(?:https?:|file:|//)')

    def test_explicit_icon_directory(self):
        with tempfile.TemporaryDirectory() as temp:
            folder = Path(temp)
            self.assertFalse(preview.movie_icons(folder))
            icon = folder / "1-20-2-1.webp"
            icon.write_bytes(b"broken")
            with self.assertRaises(core.SDKError):
                preview.movie_icons(folder)
            icon.write_bytes(b"RIFF\x04\x00\x00\x00WEBP")
            mapping = preview.movie_icons(folder)
            self.assertEqual(set(mapping), {"role_girl020a", "role_girl020a_a"})
            self.assertEqual(mapping["role_girl020a"], mapping["role_girl020a_a"])
            self.assertTrue(mapping["role_girl020a"].startswith("data:image/webp;base64,"))
