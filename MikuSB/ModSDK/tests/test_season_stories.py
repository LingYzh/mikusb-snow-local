"""Read the native story fragment alone, with optional checks against local source tables."""
import json
import re
import unittest

import modsdk_core as core


PERIODS = {*range(1, 12), *range(23, 29), *range(30, 37)}
RESOURCES = core.SDK_ROOT.parent.parent / "Server/Resources"


def source_tables(case, *names):
    paths = [RESOURCES / (name + ".json") for name in names]
    if not all(path.is_file() for path in paths):
        case.skipTest("本机未附带剧情或活动源表")
    return [json.loads(path.read_text(encoding="utf-8-sig")) for path in paths]


class SeasonStories(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        lua = core.make_lua()
        source = (core.SDK_ROOT / "native/season_stories.inc.lua").read_text(encoding="utf-8")
        cls.story, stories = lua.execute(source + "\nreturn seasonStory, seasonStories", name="@season-stories")
        cls.ids = set(stories)
        doc = (core.SDK_ROOT / "docs/SeasonStorySources.md").read_text(encoding="utf-8")
        rows = [[s.strip(" `") for s in line.strip("|").split("|")]
                for line in doc.splitlines() if re.match(r"^\|\s*\d", line)]
        cls.sources = [row for row in rows if len(row) == 6]
        cls.reruns = [row for row in rows if len(row) == 3]

    def test_standalone_lookup(self):
        self.assertEqual(self.ids, PERIODS)
        self.assertIsNone(self.story())
        for key in (None, False, "10", -1, 0, 1.25, 12, 22, 29, 37, 999):
            with self.subTest(key=key):
                self.assertIsNone(self.story(key))

    def test_original_plain_text_per_season(self):
        self.assertEqual(len({self.story(i) for i in PERIODS}), len(PERIODS))
        for i in PERIODS:
            with self.subTest(season=i):
                text = self.story(i)
                self.assertIsInstance(text, str)
                self.assertTrue(45 <= len(text) <= 90, len(text))
                self.assertEqual(text, text.strip())
                self.assertRegex(text, r"[一-龥]")
                self.assertNotRegex(text, r"[<>\[\]{}\x00-\x1f\u2028\u2029]|&\w+;")
        self.assertIn("天空之泪", self.story(10))
        self.assertNotIn("电影", self.story(10))
        self.assertIn("胧嫣", self.story(36))
        self.assertNotIn("长颈鹿", self.story(36))

    def test_every_story_has_two_distinct_sources(self):
        self.assertCountEqual([int(row[0]) for row in self.sources], PERIODS)
        self.assertEqual(len({key for row in self.sources for key in row[3:5]}), 2 * len(PERIODS))
        for period, _, _, _, _, note in self.sources:
            with self.subTest(season=period):
                word, = re.findall(r"\*\*(.+?)\*\*", note)
                self.assertIn(word, self.story(int(period)))

    def test_local_openings_match_the_current_chapter(self):
        seasons, main, dlc, plot = source_tables(
            self, "dlc/dlc_activities", "chapter/chapter_main", "dlc/dlc1/chapter/chapter",
            "language/plot/plot_summary")
        self.assertCountEqual([r["ID"] for r in seasons], PERIODS)
        first_main = {r["ID"]: r["Level"][0] for r in main if r["Difficult"] == 1}
        first_dlc = {r["DLCID"]: r["Level"][0] for r in dlc if r["Type"] == 1}
        chapters = {r["ID"]: r.get("UnlockChapter") for r in seasons}
        summaries = {r["Key"]: r["zh_CN"] for r in plot}
        for period, title, first, key1, key2, note in self.sources:
            with self.subTest(season=title):
                i = int(period)
                chapter = chapters[i]
                self.assertEqual(int(first), first_main[chapter] if chapter else first_dlc[i])
                self.assertTrue(summaries[key1] and summaries[key2])
                opening = re.sub(r"<[^>]*>", "", summaries[key1] + "\n" + summaries[key2])
                word, = re.findall(r"\*\*(.+?)\*\*", note)
                self.assertIn(word, opening)
                for sentence in filter(None, re.split("[。！？]", self.story(i))):
                    self.assertNotIn(sentence, opening)

    def test_local_rerun_sources_are_separate(self):
        seasons, activities = source_tables(self, "dlc/dlc_activities", "activity/activities")
        former = {r["Id"]: r["CustomData1"] for r in activities if r["Class"] == "former_dlc"}
        actual = {}
        for season in seasons:
            match = re.search(r"\bFormer=(\d+)", season.get("DlcFuncConfId") or "")
            if match:
                record = int(match[1])
                source = re.search(r"\bFormerDLC=(\d+)", former[record])[1]
                actual[season["ID"]] = (record, int(source))
        titles = {period: title for period, title, *_ in self.sources}
        self.assertCountEqual([int(row[0]) for row in self.reruns], actual.keys())
        for period, record, label in self.reruns:
            activity, original = actual[int(period)]
            self.assertEqual(int(record), activity)
            self.assertEqual(label, f"第 {original} 期「{titles[str(original)]}」")
