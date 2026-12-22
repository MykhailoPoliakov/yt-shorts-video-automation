import contextlib
import io
import json
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

import maker
from create_video import ideas


class BatchTests(unittest.TestCase):
    def setUp(self):
        stack = contextlib.ExitStack()
        self.addCleanup(stack.close)
        self.root = Path(stack.enter_context(tempfile.TemporaryDirectory()))
        self.config = maker.video_finder.load_config(maker.ROOT / "get_data" / "config.json")
        self.config.update(clip_count=1, min_video_seconds=1, min_clip_seconds=1)
        render = maker.yt_maker.load_config(maker.ROOT / "create_video" / "config.json")
        render.update(width=240, height=426, fps=5)
        for directory, config in (("get_data", self.config), ("create_video", render)):
            path = self.root / directory
            path.mkdir()
            (path / "config.json").write_text(json.dumps(config), encoding="utf-8")
        stack.enter_context(patch.object(maker, "ROOT", self.root))
        stack.enter_context(patch.object(maker.tiktok_finder, "ROOT", self.root / "get_data"))
        stack.enter_context(patch.object(maker.video_finder, "get_api_key", return_value="key"))
        stack.enter_context(patch.object(maker.tiktok_finder, "get_api_key", return_value="key"))
        self.request = stack.enter_context(patch.object(maker.video_finder, "gemini_request"))
        self.out = stack.enter_context(contextlib.redirect_stdout(io.StringIO()))
        self.err = stack.enter_context(contextlib.redirect_stderr(io.StringIO()))

    def test_auto_eight_full_renders_with_synthetic_downloads(self):
        topics = [f"Roblox jump {i}" for i in range(8)]
        self.request.side_effect = [{"topics": topics}] + [
            {"title": f"How did player {i} escape?", "caption": f"Close call {i}",
             "description": "A narrow escape.", "tags": ["Roblox"], "hashtags": []}
            for i in range(8)
        ]

        def search(topic, config, key):
            self.assertFalse(config["visible_browser"])
            # Repeat the same result ordering for each topic to force history checks.
            for i in range(8):
                yield {"url": f"https://www.tiktok.com/@a/video/{i}", "channel": "a"}

        def download(candidates, output, source, **kwargs):
            output.mkdir()
            index = int(candidates[0]["url"].split("/")[-1])
            subprocess.run([kwargs["ffmpeg"], "-nostdin", "-v", "error", "-f", "lavfi", "-i",
                            f"color=c=0x{(index+1)*0x110000:06x}:s=160x240:r=5:d=1.4",
                            "-c:v", "libx264", str(output / "1.mp4")], check=True)

        review = {"accepted": True, "reason": "safe", "title": "Quick Escape",
                  "kid_safe": True, "speech_language": "english", "text_language": "none"}
        with patch.object(maker.tiktok_finder, "search_candidates", side_effect=search), \
                patch.object(maker.tiktok_finder, "download_tiktok_videos", side_effect=download) as downloads, \
                patch.object(maker.tiktok_finder, "gemini_request", return_value=review), \
                patch("builtins.input", side_effect=AssertionError("unexpected question")):
            self.assertEqual(maker.main(["--auto", "-c", "8"]), 0, self.err.getvalue())
        self.assertEqual(downloads.call_count, 8)
        output = self.root / "create_video" / "output"
        self.assertEqual(len(list(output.glob("*/*.mp4"))), 8)
        self.assertEqual({record["theme"] for record in ideas.history(output)}, set(topics))
        self.assertIn("Completed: 8/8", self.out.getvalue())
        self.assertNotIn("Candidate:", self.out.getvalue())
        self.assertEqual(self.err.getvalue(), "")

    def test_cancel_before_search(self):
        self.request.return_value = {"topics": ["Roblox race"]}
        with patch("builtins.input", return_value="n"), patch.object(maker, "make_short") as make:
            self.assertEqual(maker.main(["--auto", "-q"]), 0)
        make.assert_not_called()

    def test_result_file_reports_only_completed_video(self):
        result = self.root / "result.json"
        with patch.object(maker, "make_short", return_value=self.root / "video.mp4"):
            self.assertEqual(maker.main(["theme", "--result-file", str(result)]), 0)
        self.assertEqual(json.loads(result.read_text(encoding="utf-8")),
                         {"video_file": str(self.root / "video.mp4")})
        with patch.object(maker, "make_short", side_effect=maker.video_finder.FinderError("failed")):
            missing = self.root / "missing.json"
            self.assertEqual(maker.main(["theme", "--result-file", str(missing)]), 1)
            self.assertFalse(missing.exists())

    def test_confirm_edit_reroll_and_visible_browser(self):
        self.request.side_effect = [{"topics": ["Fast jumps", "Tall towers"]}, {"topics": ["Lucky falls"]}]
        with patch("builtins.input", side_effect=["r 1", "2 Hidden doors", "y"]), \
                patch.object(maker, "make_short", return_value=Path("result.mp4")) as make:
            self.assertEqual(maker.main(["--auto", "Minecraft", "-c", "2", "-q", "-b"]), 0)
        self.assertIn("Minecraft", self.request.call_args.args[0]["input"][0]["text"])
        self.assertEqual([call.args[0] for call in make.call_args_list], ["Lucky falls", "Hidden doors"])
        self.assertTrue(all(call.kwargs["browser"] for call in make.call_args_list))

    def test_manual_count_and_shortfall(self):
        with patch.object(maker, "make_short", side_effect=[
                maker.tiktok_finder.NotEnoughClips("Too few"), Path("done.mp4")]) as make:
            self.assertEqual(maker.main(["Same prompt", "-c", "2"]), 1)
        self.assertEqual([call.args[0] for call in make.call_args_list], ["Same prompt"] * 2)
        self.assertIn("Completed: 1/2", self.out.getvalue())

    def test_text_style_applies_to_the_entire_batch(self):
        with patch.object(maker, "make_short", return_value=Path("result.mp4")) as make:
            self.assertEqual(maker.main(["theme", "-c", "2", "--text-style", "podium"]), 0)
        self.assertEqual([call.kwargs["text_style"] for call in make.call_args_list], ["podium", "podium"])

    def test_replacements_require_confirmation_and_are_bounded(self):
        self.request.side_effect = [{"topics": ["Fast jumps"]}, {"topics": ["Lucky falls"]}]
        with patch("builtins.input", side_effect=["y", "n"]) as confirm, \
                patch.object(maker, "make_short", side_effect=maker.tiktok_finder.NotEnoughClips("none")) as make:
            self.assertEqual(maker.main(["--auto", "-q"]), 1)
        self.assertEqual(confirm.call_count, 2)
        self.assertEqual(make.call_count, 1)

    def test_bad_arguments_do_not_start_search(self):
        with patch.object(maker, "make_short") as make:
            for args in ([], ["--auto", "-c", "0"], ["--auto", "--text-style", "unknown"],
                         ["theme", "--from-folder", "clips", "-c", "2"],
                         ["--auto", "--from-folder", "clips"]):
                with self.subTest(args=args), self.assertRaises(SystemExit):
                    maker.main(args)
        make.assert_not_called()
        self.request.assert_not_called()

    def test_old_and_duplicate_topics_filtered(self):
        self.request.side_effect = [
            {"topics": ["OLD theme", "Race Day", "race DAY!", "Новая тема"]},
            {"topics": ["Lucky jumps"]},
        ]
        self.assertEqual(ideas.generate("Roblox", 2, ["old theme"], self.config), ["Race Day", "Lucky jumps"])

    def test_repeated_title_or_non_english_caption_regenerated(self):
        path = self.root / "create_video" / "output" / "last"
        path.mkdir(parents=True)
        (path / "metadata.json").write_text(json.dumps({"title": "How did that happen?"}))
        good = {"title": "Can the last jumper win?", "caption": "One tiny ledge", "description": "Jump!",
                "tags": ["Roblox", "прыжок"], "hashtags": ["#прыжок"]}
        self.request.side_effect = [{**good, "title": "HOW DID THAT HAPPEN!"},
                                    {**good, "caption": "Один прыжок"}, good]
        data = maker.generate_metadata("Roblox", ["Jump"], self.config)
        self.assertEqual(data["title"], good["title"])
        self.assertEqual(data["caption"], good["caption"])
        self.assertEqual(data["tags"], ["Roblox"])
        self.assertEqual(data["hashtags"], ["#Shorts"])


if __name__ == "__main__":
    unittest.main()
