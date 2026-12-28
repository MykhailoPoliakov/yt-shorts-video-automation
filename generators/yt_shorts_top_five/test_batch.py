import contextlib
import io
import json
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

from generators.yt_shorts_top_five import ideas, maker


class BatchTests(unittest.TestCase):
    def setUp(self):
        stack = contextlib.ExitStack()
        self.addCleanup(stack.close)
        self.root = Path(stack.enter_context(tempfile.TemporaryDirectory()))
        self.config = maker.video_finder.load_config(maker.ROOT / maker.TIKTOK / "config.json")
        self.config.update(clip_count=1, min_video_seconds=1, min_clip_seconds=1)
        render = maker.yt_maker.load_config(maker.ROOT / maker.TOP_FIVE / "config.json")
        render.update(width=240, height=426, fps=5)
        for directory, config in (("get_data", self.config), ("create_video", render)):
            path = self.root / directory
            path.mkdir()
            (path / "config.json").write_text(json.dumps(config), encoding="utf-8")
        stack.enter_context(patch.object(maker, "ROOT", self.root))
        stack.enter_context(patch.object(maker, "TOP_FIVE", Path("create_video")))
        stack.enter_context(patch.object(maker, "TIKTOK", Path("get_data")))
        stack.enter_context(patch.object(maker.tiktok_finder, "ROOT", self.root / "get_data"))
        stack.enter_context(patch.object(maker.video_finder, "get_api_key", return_value="key"))
        stack.enter_context(patch.object(maker.tiktok_finder, "get_api_key", return_value="key"))
        self.request = stack.enter_context(patch.object(maker.video_finder, "ai_request"))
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
                patch.object(maker.tiktok_finder, "ai_request", return_value=review), \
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
                         ["x", "--channel-id", "a/b"], ["x", "--workers", "5"],
                         ["x", "--offline"], ["x", "--smart-order", "--format", "story"],
                         ["x", "--plan-id", "a" * 32, "-c", "2"], ["x", "--plan-id", "wrong"],
                         ["theme", "--from-folder", "clips", "-c", "2"],
                         ["--auto", "--from-folder", "clips"]):
                with self.subTest(args=args), self.assertRaises(SystemExit):
                    maker.main(args)
        make.assert_not_called()
        self.request.assert_not_called()

    def test_quick_offline_local_renders_without_search_or_credentials(self):
        source = self.root / "source folder"
        source.mkdir()
        for i in (3, 1, 2):
            subprocess.run(["ffmpeg", "-v", "error", "-f", "lavfi", "-i",
                            f"color=c=0x{0x333333 * i:06x}:s=160x240:r=5:d=9",
                            "-c:v", "libx264", str(source / f"0{i}-Save {i}.mp4")], check=True)
        args = ["--offline", "--from-folder", str(source), "--format", "quick", "--workers", "2",
                "--mute-source", "--normalize", "--dynamic", "--subtitles", "--smart-order",
                "--channel-id", "channel_01", "--plan-id", "a" * 32, "--", "-My Roblox saves"]
        with patch.object(maker.tiktok_finder, "find_and_download") as search:
            self.assertEqual(maker.main(args), 0, self.err.getvalue())
            self.assertEqual(maker.main(args), 1)
            self.assertIn("already exists", self.err.getvalue())
        search.assert_not_called()
        self.request.assert_not_called()
        reports = list((self.root / "create_video" / "output").glob("*/metadata.json"))
        self.assertEqual(len(reports), 1)
        data = json.loads(reports[0].read_text(encoding="utf-8"))
        self.assertEqual(data["format"], "quick")
        self.assertAlmostEqual(data["duration_seconds"], 27, delta=.5)
        self.assertEqual(data["channel_id"], "channel_01")
        self.assertEqual(data["plan_id"], "a" * 32)
        self.assertEqual(data["usage"]["ai_calls"], 0)
        self.assertEqual(data["narration"], ["Save 1", "Save 2", "Save 3"])
        self.assertTrue(all(s["video_id"].startswith("local:") for s in data["sources"]))
        self.assertEqual([s["rights"] for s in data["sources"]], ["unverified"] * 3)
        self.assertEqual(data["video_sha256"], maker.tiktok_finder.fingerprint(
            reports[0].parent / data["video_file"]))
        self.assertEqual(len(list(source.iterdir())), 3)

    def test_one_metadata_call_can_supply_story_commentary(self):
        script = ["A jump starts the race.", "A fall changes the lead.", "The final jump decides it."]
        self.request.return_value = {"title": "Who keeps the lead?", "caption": "A surprise ending",
                                     "description": "Crossing the finish line.", "narration": script}
        data = maker.generate_metadata("Race", ["Jump", "Fall", "Win"], {**self.config, "format": "story"})
        self.assertEqual(data["narration"], script)
        self.request.assert_called_once()
        self.assertIn("not a ranking", self.request.call_args.args[0]["input"][0]["text"])
        self.request.return_value["narration"] = ["Only one line."]
        with self.assertRaises(maker.video_finder.FinderError):
            maker.generate_metadata("Race", ["Jump", "Win"], {**self.config, "narrate": True})

    def test_auto_plan_and_metadata_share_limit_including_retries(self):
        self.config.update(daily_ai_calls=1, estimated_usd_per_call=.1)
        (self.root / "get_data" / "config.json").write_text(json.dumps(self.config))
        with patch.object(maker.video_finder, "ai_request", maker.tiktok_finder.ai_request), \
                patch.object(maker.video_finder.astra, "build_opener") as opener:
            send = opener.return_value.open
            send.side_effect = TimeoutError()
            self.assertEqual(maker.main(["--auto"]), 1)
            self.assertEqual(maker.main(["--auto"]), 1)
            send.assert_called_once()
        report = json.loads((self.root / ".maker" / "usage.json").read_text())
        self.assertEqual(report["ai_calls"], 1)
        self.assertEqual(report["failed"], 2)
        self.assertEqual(report["cost_usd"], .1)
        self.assertIn("daily_ai_calls", self.err.getvalue())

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
