import contextlib
import io
import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import MagicMock, patch

import tiktok_finder as finder
from video_finder import FinderError, load_config


class TikTokFinderTests(unittest.TestCase):
    def setUp(self):
        self.config = load_config(Path(__file__).with_name("config.json"))
        self.config.update({"clip_count": 1, "search_pages": 1})

    def test_search_filters_invalid_links_and_low_views(self):
        page = MagicMock()
        page.locator.return_value.evaluate_all.return_value = [
            {"href": "https://www.tiktok.com/@one/video/123", "title": "a", "views": "1.1M"},
            {"href": "https://www.tiktok.com/@two/video/456?foo=1", "title": "b", "views": "12.5K"},
            {"href": "https://www.tiktok.com/@three/video/789", "title": "c", "views": "999"},
            {"href": "https://example.com/@fake/video/123", "title": "d", "views": "3M"},
            {"href": "/@one/video/123", "title": "a", "views": "1.1M"},
        ]
        result = finder.collect_candidates(page, self.config)
        self.assertEqual([(item["url"], item["views"]) for item in result], [
            ("https://www.tiktok.com/@one/video/123", 1100000),
            ("https://www.tiktok.com/@two/video/456", 12500),
        ])

    def test_sends_two_frames_to_gemini_without_claiming_full_video(self):
        capture = {"sample_seconds": [2.5, 7.5], "frames": [b"first", b"second"]}
        with patch.object(finder, "gemini_request", return_value={
            "accepted": True, "reason": "gameplay", "title": "A dark hallway",
        }) as call:
            result = finder.review_frames(capture, "roblox", self.config, "test-key")
        self.assertTrue(result["accepted"])
        self.assertEqual(result["title"], "A dark hallway")
        body = call.call_args.args[0]
        images = [item for item in body["input"] if item["type"] == "image"]
        self.assertEqual([item["data"] for item in images], ["Zmlyc3Q=", "c2Vjb25k"])
        self.assertIn("Do not claim to have watched", body["input"][0]["text"])
        with patch.object(finder, "gemini_request", return_value={"accepted": True}):
            with self.assertRaisesRegex(FinderError, "incomplete frame review"):
                finder.review_frames(capture, "roblox", self.config, "test-key")
        for title in ("", " ", "x" * 81, "two\nlines"):
            with patch.object(finder, "gemini_request", return_value={
                "accepted": True, "reason": "gameplay", "title": title,
            }):
                with self.assertRaisesRegex(FinderError, "incomplete frame review"):
                    finder.review_frames(capture, "roblox", self.config, "test-key")

    def test_capture_checks_duration_and_seeks_to_two_frames(self):
        page = MagicMock()
        page.url = "https://www.tiktok.com/@u/video/123"
        video = page.locator.return_value.first
        video.evaluate.side_effect = [20.0, None, None]
        video.screenshot.side_effect = [b"one", b"two"]
        capture = finder.capture_frames(page, {"url": "https://www.tiktok.com/@u/video/123"}, self.config)
        self.assertEqual(capture["sample_seconds"], [2.5, 7.5])
        self.assertEqual(capture["frames"], [b"one", b"two"])
        self.assertEqual([call.args[1] for call in video.evaluate.call_args_list[1:]], [2.5, 7.5])
        video.evaluate.side_effect = [7.9]
        self.assertIsNone(finder.capture_frames(page, {"url": "https://www.tiktok.com/@u/video/123"}, self.config))
        page.url = "https://www.tiktok.com/login"
        with self.assertRaisesRegex(FinderError, "redirected"):
            finder.capture_frames(page, {"url": "https://www.tiktok.com/@u/video/123"}, self.config)

    def test_persistent_session_prompts_only_when_login_is_needed(self):
        candidate = {"url": "https://www.tiktok.com/@a/video/1", "channel": "a", "views": 20000}
        capture = {"duration_seconds": 12, "sample_seconds": [2.5, 7.5], "frames": [b"a", b"b"]}
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            playwright = MagicMock()
            context = playwright.__enter__.return_value.chromium.launch_persistent_context.return_value
            page = context.new_page.return_value
            context.pages = [page]
            page.url = "https://www.tiktok.com/search/video"
            page.get_by_role.return_value.first.is_visible.return_value = True
            with patch.object(finder, "ROOT", root), patch.object(finder, "get_api_key", return_value="key"), \
                    patch("playwright.sync_api.sync_playwright", return_value=playwright), \
                    patch("builtins.input", return_value="") as prompt, \
                    patch.object(finder, "collect_candidates", return_value=[candidate]), \
                    patch.object(finder, "capture_frames", return_value=capture), \
                    patch.object(finder, "review_frames", return_value={
                        "accepted": True, "reason": "Gameplay", "title": "Hallway",
                    }), patch.object(finder, "create_output", return_value=root / "output") as output, \
                    contextlib.redirect_stdout(io.StringIO()):
                self.assertEqual(finder.find_and_download("theme", self.config, ffmpeg="ffmpeg-x", ffprobe="probe-x"),
                                 root / "output")
            prompt.assert_called_once()
            context.close.assert_called_once()
            self.assertEqual(
                playwright.__enter__.return_value.chromium.launch_persistent_context.call_args.args[0],
                str(root / ".tiktok-browser-profile"),
            )
            self.assertEqual(output.call_args.kwargs, {"ffmpeg": "ffmpeg-x", "ffprobe": "probe-x"})

    def test_only_accepted_videos_saved_and_shortfall_saves_nothing(self):
        candidates = [
            {"url": "https://www.tiktok.com/@a/video/1", "channel": "a", "title": "a", "views": 20000},
            {"url": "https://www.tiktok.com/@b/video/2", "channel": "b", "title": "b", "views": 10000},
        ]
        capture = {"duration_seconds": 12, "sample_seconds": [2.5, 7.5], "frames": [b"a", b"b"]}
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            path = root / "config.json"
            path.write_text(json.dumps(self.config), encoding="utf-8")
            playwright = MagicMock()
            context = playwright.__enter__.return_value.chromium.launch_persistent_context.return_value
            context.pages = []
            context.new_page.return_value.url = "https://www.tiktok.com/search/video"
            context.new_page.return_value.get_by_role.return_value.first.is_visible.return_value = False
            with patch.object(finder, "ROOT", root), patch.object(finder, "get_api_key", return_value="key"), \
                    patch("playwright.sync_api.sync_playwright", return_value=playwright), \
                    patch("builtins.input", return_value="") as prompt, \
                    patch.object(finder, "collect_candidates", return_value=candidates), \
                    patch.object(finder, "capture_frames", return_value=capture), \
                    patch.object(finder, "download_tiktok_videos") as download, \
                    patch.object(finder, "review_frames", side_effect=[
                        {"accepted": False, "reason": "reaction", "title": ""},
                        {"accepted": True, "reason": "gameplay", "title": "A scary hallway"},
                    ]), contextlib.redirect_stdout(io.StringIO()):
                def create_video(candidates, output, source, **kwargs):
                    output.mkdir()
                    (output / "1.mp4").write_bytes(b"video")
                download.side_effect = create_video
                self.assertEqual(finder.main(["--config", str(path)]), 0)
                prompt.assert_not_called()
            context.close.assert_called_once()
            output = list((root / "output").iterdir())
            self.assertEqual(len(output), 1)
            self.assertEqual({file.name for file in output[0].iterdir()}, {"1.mp4", "info.json"})
            details = json.loads((output[0] / "info.json").read_text(encoding="utf-8"))
            self.assertEqual(details, {"search_title": self.config["theme"], "videos": [
                {"filename": "1.mp4", "title": "A scary hallway"},
            ]})
            self.assertEqual(download.call_args.args[0][0]["url"], candidates[1]["url"])

        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            path = root / "config.json"
            path.write_text(json.dumps(self.config), encoding="utf-8")
            playwright = MagicMock()
            context = playwright.__enter__.return_value.chromium.launch_persistent_context.return_value
            context.pages = []
            context.new_page.return_value.url = "https://www.tiktok.com/search/video"
            context.new_page.return_value.get_by_role.return_value.first.is_visible.return_value = False
            with patch.object(finder, "ROOT", root), patch.object(finder, "get_api_key", return_value="key"), \
                    patch("playwright.sync_api.sync_playwright", return_value=playwright), \
                    patch("builtins.input", return_value=""), \
                    patch.object(finder, "collect_candidates", return_value=candidates), \
                    patch.object(finder, "capture_frames", return_value=capture), \
                    patch.object(finder, "review_frames", return_value={
                        "accepted": False, "reason": "reaction", "title": "",
                    }), \
                    contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
                self.assertEqual(finder.main(["--config", str(path)]), 1)
            self.assertFalse((root / "output").exists())

    def test_downloads_valid_videos_and_rejects_other_sites(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            candidates = [{"url": "https://www.tiktok.com/@a/video/123"}]
            output = root / "videos"
            source = root / "source"
            path = source / "123.mp4"
            downloader = MagicMock()
            downloader.__enter__.return_value = downloader

            def download(url, *, download):
                path.write_bytes(b"video")
                return {"id": "123", "ext": "mp4"}

            downloader.extract_info.side_effect = download
            downloader.prepare_filename.return_value = str(path)
            with patch("yt_dlp.YoutubeDL", return_value=downloader) as factory, \
                    patch.object(finder, "save_compatible_video") as save, contextlib.redirect_stdout(io.StringIO()):
                self.assertEqual(finder.download_tiktok_videos(candidates, output, source), output)
            self.assertFalse(factory.call_args.args[0]["overwrites"])
            self.assertEqual(downloader.extract_info.call_count, 1)
            save.assert_called_once_with(path, output / "1.mp4", "ffmpeg", "ffprobe")
            self.assertEqual(path.read_bytes(), b"video")
            with self.assertRaisesRegex(FinderError, "Invalid TikTok"):
                finder.download_tiktok_videos([{"url": "https://example.com/@a/video/123"}],
                                               root / "other", root / "other-source")
            self.assertFalse((root / "other").exists())
            with self.assertRaisesRegex(FinderError, "more than once"):
                finder.download_tiktok_videos(candidates * 2, root / "other", root / "other-source")

    def test_five_video_output_contains_only_files_and_matching_titles(self):
        candidates = [{"url": f"https://www.tiktok.com/@a/video/{i}", "ai_title": f"Title {i}"}
                      for i in range(1, 6)]
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)

            def download(items, ready, source, **kwargs):
                ready.mkdir()
                source.mkdir()
                (source / "temporary").write_bytes(b"raw")
                for number, item in enumerate(items, 1):
                    (ready / f"{number}.mp4").write_bytes(item["ai_title"].encode())

            with patch.object(finder, "download_tiktok_videos", side_effect=download):
                output = finder.create_output(candidates, "scary roblox", root)
            self.assertEqual({path.name for path in root.iterdir()}, {output.name})
            self.assertEqual({path.name for path in output.iterdir()},
                             {"1.mp4", "2.mp4", "3.mp4", "4.mp4", "5.mp4", "info.json"})
            info = json.loads((output / "info.json").read_text(encoding="utf-8"))
            self.assertEqual(info, {"search_title": "scary roblox", "videos": [
                {"filename": f"{i}.mp4", "title": f"Title {i}"} for i in range(1, 6)
            ]})
            for item in info["videos"]:
                self.assertEqual((output / item["filename"]).read_bytes(), item["title"].encode())

    def test_saves_compatible_video_without_reencoding_or_overwriting(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            source = root / "source.mp4"
            destination = root / "compatible.mp4"
            source.write_bytes(b"source video")
            with patch.object(finder, "compatible_video", return_value=True), \
                    patch("tiktok_finder.subprocess.run") as run:
                finder.save_compatible_video(source, destination)
                self.assertEqual(destination.read_bytes(), b"source video")
                source.write_bytes(b"changed")
                finder.save_compatible_video(source, destination)
            run.assert_not_called()
            self.assertEqual(destination.read_bytes(), b"source video")
            with patch.object(finder, "compatible_video", return_value=False):
                with self.assertRaisesRegex(FinderError, "Existing file is not compatible"):
                    finder.save_compatible_video(source, destination)
            self.assertEqual(destination.read_bytes(), b"source video")

    def test_detects_hevc_and_incompatible_audio(self):
        response = MagicMock()
        response.stdout = json.dumps({
            "format": {"format_name": "mov,mp4"},
            "streams": [{"codec_type": "video", "codec_name": "h264", "pix_fmt": "yuv420p"},
                        {"codec_type": "audio", "codec_name": "aac"}],
        })
        with patch("tiktok_finder.subprocess.run", return_value=response):
            self.assertTrue(finder.compatible_video(Path("clip.mp4")))
            data = json.loads(response.stdout)
            data["streams"][0]["codec_name"] = "hevc"
            response.stdout = json.dumps(data)
            self.assertFalse(finder.compatible_video(Path("clip.mp4")))
            data["streams"][0]["codec_name"] = "h264"
            data["streams"][1]["codec_name"] = "opus"
            response.stdout = json.dumps(data)
            self.assertFalse(finder.compatible_video(Path("clip.mp4")))

    def test_converts_incompatible_video_and_cleans_up_on_failure(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            source = root / "source.mp4"
            destination = root / "compatible.mp4"
            source.write_bytes(b"original")

            def convert(command, **kwargs):
                Path(command[-1]).write_bytes(b"converted")

            with patch.object(finder, "compatible_video", side_effect=[False, True]), \
                    patch("tiktok_finder.subprocess.run", side_effect=convert):
                finder.save_compatible_video(source, destination)
            self.assertEqual(destination.read_bytes(), b"converted")
            self.assertEqual(source.read_bytes(), b"original")
            self.assertEqual({path.name for path in root.iterdir()}, {"source.mp4", "compatible.mp4"})

            destination.unlink()
            with patch.object(finder, "compatible_video", side_effect=[False, False]), \
                    patch("tiktok_finder.subprocess.run", side_effect=convert):
                with self.assertRaisesRegex(FinderError, "incompatible video"):
                    finder.save_compatible_video(source, destination)
            self.assertFalse(destination.exists())
            self.assertEqual({path.name for path in root.iterdir()}, {"source.mp4"})

    def test_download_failure_does_not_publish_partial_folder(self):
        from yt_dlp.utils import DownloadError

        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            downloader = MagicMock()
            downloader.__enter__.return_value = downloader
            downloader.extract_info.side_effect = DownloadError("unavailable")
            with patch("yt_dlp.YoutubeDL", return_value=downloader), contextlib.redirect_stdout(io.StringIO()):
                with self.assertRaisesRegex(FinderError, "yt-dlp download failed"):
                    finder.create_output([{"url": "https://www.tiktok.com/@a/video/123", "ai_title": "A clip"}],
                                         "theme", root)
            self.assertEqual(list(root.iterdir()), [])


if __name__ == "__main__":
    unittest.main()
