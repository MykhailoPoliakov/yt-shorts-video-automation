import contextlib
import io
import json
import random
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from generators.yt_long_memes import maker


def meme(author, seconds=8, score=1.0, title="meme"):
    return {"author": author, "seconds": seconds, "score": score, "title": title}


class LongMemeTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.config = maker.load_config()

    def test_order_opens_strongest_and_alternates_accounts(self):
        records = [meme("a", score=1)] * 3 + [meme("b", score=1)] * 3 + [meme("c", score=9)]
        ordered = maker.arrange(records, random.Random(1))
        self.assertEqual(ordered[0]["author"], "c")
        self.assertFalse(any(x["author"] == y["author"] for x, y in zip(ordered, ordered[1:])))

    def test_fills_ten_to_eleven_minutes_with_youtube_chapters(self):
        records = [meme("a", seconds=9) for _ in range(90)]
        chosen, end_card = maker.select(records, self.config)
        total = sum(r["seconds"] for r in chosen) + self.config["end_card_seconds"]
        self.assertTrue(600 <= total <= 660)
        self.assertNotIn(id(end_card), [id(r) for r in chosen])
        starts = [start for start, _ in maker.chapter_groups(chosen, 60, total)]
        self.assertEqual(starts[0], 0)
        self.assertGreaterEqual(len(starts), 3)
        self.assertTrue(all(b - a >= 10 for a, b in zip(starts, [*starts[1:], total])))
        with self.assertRaisesRegex(maker.video_finder.FinderError, "need"):
            maker.select(records[:10], self.config)

    def test_description_has_chapters_and_credits_within_youtube_limits(self):
        records = [meme(f"account_number_{i}" * 2) for i in range(400)]
        text = maker.describe(self.config, [(0, "Start <here>"), (61, "More")], records)
        self.assertIn("00:00 Start here\n01:01 More", text)
        self.assertIn("Credits: @account_number_0", text)
        self.assertIn("#funny #instagram #memes", text)
        self.assertLessEqual(len(text.encode("utf-8")), 5000)
        self.assertNotIn("<", text)

    def test_ai_text_is_cleaned_and_missing_chapter_names_filled(self):
        groups = [(0, [meme("a")]), (60, [meme("b")])]
        reply = {"title": "the internet <has> no chill 💀", "chapters": ["Bro what"], "tags": []}
        with patch.object(maker.video_finder, "ai_request", return_value=reply) as request:
            title, names, _ = maker.write_text(groups, self.config, "", [], "key")
        self.assertEqual(title, "THE INTERNET HAS NO CHILL 💀")
        self.assertEqual(names, ["Bro what", "Memes part 2"])
        request.assert_called_once()

    def test_renders_landscape_bundle_that_maker_can_import(self):
        source = self.root / "memes"
        source.mkdir()
        for i, (size, sound) in enumerate([("90x160", True), ("160x90", False), ("90x160", True),
                                           ("120x120", True), ("90x160", False)], 1):
            args = ["ffmpeg", "-v", "error", "-f", "lavfi", "-i", f"testsrc2=s={size}:r=10:d=6"]
            if sound:
                args += ["-f", "lavfi", "-i", f"sine=f={200 + i * 50}:d=6"]
            subprocess.run([*args, "-pix_fmt", "yuv420p", "-c:v", "libx264", "-c:a", "aac",
                            str(source / f"{i}.mp4")], check=True)
        config = {**self.config, "min_seconds": 28, "max_seconds": 34, "end_card_seconds": 4,
                  "chapter_seconds": 10, "width": 320, "height": 180, "fps": 10}
        with patch.object(maker, "ROOT", self.root), contextlib.redirect_stdout(io.StringIO()):
            video = maker.make_video(config, from_folder=source, channel_id="UC1", offline=True)
        data = json.loads((video.parent / "metadata.json").read_text(encoding="utf-8"))
        self.assertEqual((data["format"], data["category_id"], data["channel_id"]), ("long_memes", "24", "UC1"))
        self.assertAlmostEqual(data["duration_seconds"], 28, delta=.5)
        self.assertEqual(len(data["sources"]), 4)
        with maker.Image.open(video.parent / data["thumbnail_file"]) as thumbnail:
            self.assertEqual(thumbnail.size, (1280, 720))
        probe = subprocess.run(["ffprobe", "-v", "error", "-show_entries", "stream=codec_type,width,height",
                                "-of", "json", str(video)], capture_output=True, check=True)
        streams = json.loads(probe.stdout)["streams"]
        self.assertEqual([(s["codec_type"], s.get("width")) for s in streams], [("video", 320), ("audio", None)])


if __name__ == "__main__":
    unittest.main()
