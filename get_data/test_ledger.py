import contextvars
import io
import json
from pathlib import Path
import sqlite3
import subprocess
import tempfile
import unittest
from unittest.mock import patch

import ledger
import similarity
import video_finder


class LedgerTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)

    def usage(self):
        return json.loads((self.root / ".maker" / "usage.json").read_text(encoding="utf-8"))

    def test_before_request_and_failed_call_counts_against_shared_day(self):
        config = {"daily_ai_calls": 1, "estimated_usd_per_call": .02}
        with patch.object(video_finder, "urlopen", side_effect=TimeoutError()) as send:
            with self.assertRaisesRegex(ledger.FinderError, "reach Gemini"):
                with ledger.attempt(self.root, config, "plan", "first"):
                    video_finder.gemini_request({"model": "x"}, "privateKey")
            with self.assertRaisesRegex(ledger.FinderError, "daily_ai_calls"):
                with ledger.attempt(self.root, config, "render", "second"):
                    video_finder.gemini_request({"model": "x"}, "privateKey")
        send.assert_called_once()
        summary = self.usage()
        self.assertEqual((summary["ai_calls"], summary["failed"], summary["cost_usd"]), (1, 2, .02))
        self.assertNotIn("privateKey", str(summary))

    def test_cost_limit_and_unknown_price(self):
        with ledger.attempt(self.root, {}, "render") as job:
            ledger.reserve_call()
            self.assertIsNone(job.metrics()["cost_usd"])
        self.assertIsNone(self.usage()["cost_usd"])
        with ledger.attempt(self.root, {"estimated_usd_per_call": .1, "daily_budget_usd": .3}, "render"):
            ledger.reserve_call()
            ledger.reserve_call()
            with self.assertRaisesRegex(ledger.FinderError, "daily_budget_usd"):
                ledger.reserve_call()
        self.assertEqual(self.usage()["ai_calls"], 3)
        self.assertIsNone(self.usage()["cost_usd"])  # Prior call has no cost estimate.
        self.assertEqual(self.usage()["completed"], 2)

    def test_bad_limits_and_zero_network_allowance(self):
        for config in ({"daily_ai_calls": True}, {"daily_ai_calls": -1},
                       {"estimated_usd_per_call": .0000001}, {"estimated_usd_per_call": float("nan")},
                       {"daily_budget_usd": 3}, {"daily_budget_usd": "bad"}):
            with self.subTest(config=config), self.assertRaises(ledger.FinderError):
                ledger.validate_budget(config)
        with ledger.attempt(self.root, {"daily_ai_calls": 0}, "render"):
            with self.assertRaisesRegex(ledger.FinderError, "daily_ai_calls"):
                ledger.reserve_call()
        self.assertEqual(self.usage()["ai_calls"], 0)

    def test_api_diagnostic_does_not_expose_keys(self):
        body = io.BytesIO(b'{"error":{"message":"Failure: unknown key TOKEN"}}')
        self.assertEqual(video_finder.api_error(body, "TOKEN"), "Failure: unknown key [redacted]")
        for invalid in (b"[]", b"not-json", b'{"error":{"message":null}}'):
            self.assertEqual(video_finder.api_error(io.BytesIO(invalid), "TOKEN"), "No details provided.")

    def test_single_writer_and_nested_finder(self):
        def second():
            with ledger.attempt(self.root, {}, "render"):
                self.fail("Concurrent generator unexpectedly permitted")

        with ledger.attempt(self.root, {}, "render") as job:
            with ledger.attempt(self.root, {}, "search") as child:
                self.assertIs(child, job)
                ledger.reserve_call()
            with self.assertRaisesRegex(ledger.FinderError, "lock Maker"):
                contextvars.Context().run(second)
        self.assertEqual(self.usage()["ai_calls"], 1)

    def test_crash_recovery_does_not_remove_finished_or_unmarked_folders(self):
        with ledger.attempt(self.root, {}, "render") as old:
            old.remember([{"video_id": "id", "sha256": "digest"}])
        with sqlite3.connect(self.root / ".maker" / "ledger.sqlite") as db:
            db.execute("UPDATE attempts SET status='running'")
        db.close()
        stale = self.root / (".maker-tmp-" + old.id)
        stale.mkdir()
        (stale / ".owner").write_text(stale.name, encoding="ascii")
        other = self.root / ".maker-tmp-other"
        other.mkdir()
        (other / "video.mp4").write_bytes(b"untouched")
        with ledger.attempt(self.root, {}, "search") as job:
            with ledger.staging(self.root, job) as current:
                self.assertFalse(stale.exists())
                self.assertTrue(current.is_dir())
                self.assertEqual((other / "video.mp4").read_bytes(), b"untouched")
            self.assertFalse(current.exists())
            self.assertEqual(self.usage()["failed"], 1)
            self.assertEqual(job.db.execute("SELECT sha256 FROM clips").fetchone()[0], "digest")

    def test_visual_key_recognizes_reencoded_footage(self):
        first, second = self.root / "source.mp4", self.root / "converted.mp4"
        subprocess.run(["ffmpeg", "-v", "error", "-f", "lavfi", "-i", "testsrc2=s=240x240:r=8:d=5",
                        "-c:v", "libx264", str(first)], check=True)
        subprocess.run(["ffmpeg", "-v", "error", "-i", str(first), "-vf", "scale=180:180",
                        "-c:v", "libx264", "-crf", "26", str(second)], check=True)
        a = similarity.decode(similarity.visual_key(first, 5, "ffmpeg"))
        b = similarity.decode(similarity.visual_key(second, 5, "ffmpeg"))
        self.assertTrue(a and b)
        self.assertTrue(similarity.matches(a, [b]))
        self.assertFalse(similarity.matches(a, [[(0, 0)] * 5]))


if __name__ == "__main__":
    unittest.main()
