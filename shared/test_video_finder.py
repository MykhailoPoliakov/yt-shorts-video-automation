import json
import logging
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from shared import video_finder as finder

# The TikTok settings are the ones load_config validates.
CONFIG = Path(__file__).resolve().parents[1] / "downloaders" / "tiktok" / "config.json"


class FinderTests(unittest.TestCase):
    def setUp(self):
        self.config = finder.load_config(CONFIG)

    def test_validates_tiktok_scroll_limit_and_allows_older_configs(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            path = Path(temp) / "config.json"
            for value in (-1, 201, True, 1.5):
                path.write_text(json.dumps({**self.config, "max_tiktok_scrolls": value}), encoding="utf-8")
                with self.assertRaisesRegex(finder.FinderError, "max_tiktok_scrolls"):
                    finder.load_config(path)
            config = dict(self.config)
            config.pop("max_tiktok_scrolls", None)
            path.write_text(json.dumps(config), encoding="utf-8")
            self.assertNotIn("max_tiktok_scrolls", finder.load_config(path))

    def test_validates_new_tiktok_search_and_duration_limits(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            path = Path(temp) / "config.json"
            for key, value in (("tiktok_search_limit", 0), ("tiktok_search_limit", 101),
                               ("min_video_seconds", True), ("min_video_seconds", 181),
                               ("tiktok_max_clip_seconds", 7), ("tiktok_max_clip_seconds", 181)):
                with self.subTest(key=key, value=value):
                    path.write_text(json.dumps({**self.config, key: value}), encoding="utf-8")
                    with self.assertRaisesRegex(finder.FinderError, key):
                        finder.load_config(path)

    def test_reads_openai_key_from_maker_env_and_environment_takes_precedence(self):
        self.assertEqual(finder.ENV_FILE, finder.ROOT / "maker" / ".env")
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            path = Path(temp) / ".env"
            path.write_text('# keys\nYOUTUBE_API_V3=a\nYOUTUBE_API_V3=b\nOPENAI_API_KEY="file-key"\n',
                            encoding="utf-8")
            with patch.object(finder, "ENV_FILE", path), patch.dict("os.environ", {}, clear=True):
                self.assertEqual(finder.get_api_key(), "file-key")
                with patch.dict("os.environ", {"OPENAI_API_KEY": "env-key"}):
                    self.assertEqual(finder.get_api_key(), "env-key")

    def test_rejects_malformed_env_file(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            path = Path(temp) / ".env"
            path.write_text('OPENAI_API_KEY="unclosed\n', encoding="utf-8")
            with patch.object(finder, "ENV_FILE", path), patch.dict("os.environ", {}, clear=True):
                with self.assertRaises(finder.FinderError):
                    finder.get_api_key()
    def test_debug_log_marks_every_detail_line_but_not_user_warnings(self):
        formatter = finder.DebugFormatter("%(message)s")

        def line(name, level, text):
            return formatter.format(logging.makeLogRecord({"name": name, "levelno": level, "msg": text}))

        self.assertEqual(line("shared.astra", logging.INFO, "one\ntwo"), "[debug] one\n[debug] two")
        self.assertEqual(line("root", logging.WARNING, "Dashboard unavailable"), "Dashboard unavailable")


if __name__ == "__main__":
    unittest.main()
