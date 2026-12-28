import contextlib
import io
import json
import shutil
import tempfile
import unittest
from pathlib import Path
from urllib.parse import parse_qs, urlsplit
from unittest.mock import MagicMock, patch

from downloaders.tiktok import tiktok_finder as finder
from shared.video_finder import FinderError, load_config


ENGLISH = {"speech_language": "english", "text_language": "none", "kid_safe": True}


class TikTokFinderTests(unittest.TestCase):
    def setUp(self):
        history = tempfile.TemporaryDirectory()
        self.addCleanup(history.cleanup)
        repo = patch.object(finder, "REPO", Path(history.name))
        repo.start()
        self.addCleanup(repo.stop)
        self.config = load_config(Path(__file__).with_name("config.json"))
        self.config.update({"clip_count": 1, "tiktok_search_limit": 1,
                            "min_video_seconds": 1, "max_clip_seconds": 15, "tiktok_max_clip_seconds": 15,
                            "max_tiktok_scrolls": 0, "visual_dedup": False})

    def test_search_canonicalizes_deduplicates_and_broadens(self):
        batches = [
            ["https://m.tiktok.com/@one/video/123?foo=1",
             "https://www.tiktok.com.evil.example/@bad/video/1",
             "https://www.tiktok.com@evil.example/@bad/video/2",
             "http://www.tiktok.com/@bad/video/3",
             "https://www.tiktok.com/@bad/video/not-a-number",
             "/@bad/video/4", "https://[", None],
            ["https://www.tiktok.com/@one/video/123", "https://tiktok.com/@two/video/456"],
            ["https://www.tiktok.com/@alias/video/456", "https://www.tiktok.com/@three/video/789"],
        ]
        page = MagicMock()
        page.locator.return_value.evaluate_all.side_effect = batches
        with contextlib.redirect_stdout(io.StringIO()):
            results = list(finder.search_browser(page, "scary roblox clips",
                           {**self.config, "tiktok_search_limit": 3}, "key", TimeoutError))
        self.assertEqual(results, [
            {"url": "https://www.tiktok.com/@one/video/123", "channel": "one"},
            {"url": "https://www.tiktok.com/@bad/video/4", "channel": "bad"},
            {"url": "https://www.tiktok.com/@two/video/456", "channel": "two"},
            {"url": "https://www.tiktok.com/@three/video/789", "channel": "three"},
        ])
        queries = [parse_qs(urlsplit(call.args[0]).query)["q"][0] for call in page.goto.call_args_list]
        self.assertEqual(queries, ["scary roblox clips", "scary roblox", "scary roblox gameplay"])

    def test_waits_for_user_to_complete_browser_verification(self):
        page = MagicMock()
        links = page.locator.return_value
        links.first.wait_for.side_effect = [TimeoutError(), None]
        links.evaluate_all.return_value = ["/@a/video/1"]
        with contextlib.redirect_stdout(io.StringIO()) as output:
            results = list(finder.search_browser(page, "theme", self.config, "key", TimeoutError))
        self.assertEqual(results, [{"url": "https://www.tiktok.com/@a/video/1", "channel": "a"}])
        self.assertIn("sign in or complete", output.getvalue())
        first, retry = links.first.wait_for.call_args_list
        self.assertEqual(first.kwargs["timeout"], 15000)
        self.assertTrue(175000 <= retry.kwargs["timeout"] <= 180000)

        page = MagicMock()
        page.locator.return_value.first.wait_for.side_effect = TimeoutError()
        with contextlib.redirect_stdout(io.StringIO()), \
                self.assertRaisesRegex(FinderError, "did not show results after waiting"):
            list(finder.search_browser(page, "theme", self.config, "key", TimeoutError))

    def test_login_redirect_to_home_returns_to_search(self):
        page = MagicMock()
        page.url = "https://www.tiktok.com/login"
        page.wait_for_function.side_effect = lambda *a, **kw: setattr(page, "url", "https://www.tiktok.com/")
        search_url = "https://www.tiktok.com/search/video?q=game"
        finder.wait_for_verification(page, MagicMock(), search_url, TimeoutError)
        self.assertEqual(page.goto.call_args.args[0], search_url)

    def test_non_english_topic_uses_english_search_terms(self):
        page = MagicMock()
        page.locator.return_value.evaluate_all.return_value = []
        with patch.object(finder, "generate_search_queries", return_value=["Roblox jumps"]):
            list(finder.search_browser(page, "прыжки", self.config, "key", TimeoutError))
        self.assertEqual(parse_qs(urlsplit(page.goto.call_args.args[0]).query)["q"], ["Roblox jumps"])

    def test_scrolls_for_more_candidates_and_deduplicates(self):
        page = MagicMock()
        page.locator.return_value.evaluate_all.side_effect = [
            ["/@a/video/1"], ["/@a/video/1", "/@b/video/2"],
            ["/@a/video/1", "/@b/video/2"],
        ]
        config = {**self.config, "max_tiktok_scrolls": 2}
        with contextlib.redirect_stdout(io.StringIO()):
            results = list(finder.search_browser(page, "theme", config, "key", TimeoutError))
        self.assertEqual([item["channel"] for item in results], ["a", "b"])
        self.assertEqual(page.mouse.wheel.call_count, 2)

    def test_closes_dedicated_browser_when_search_stops_early(self):
        playwright = MagicMock()
        context = playwright.__enter__.return_value.chromium.launch_persistent_context.return_value
        context.pages = [MagicMock()]
        with patch("playwright.sync_api.sync_playwright", return_value=playwright), \
                patch.object(finder, "search_browser",
                             return_value=(item for item in [{"url": "https://www.tiktok.com/@a/video/1"}])):
            candidates = finder.search_candidates("theme", self.config, "key")
            next(candidates)
            candidates.close()
        context.close.assert_called_once()

    def test_background_browser_only_switches_on_a_challenge(self):
        for visible, challenge, launches in [(False, False, [True]), (False, True, [True, False]),
                                             (True, False, [False])]:
            with self.subTest(visible=visible, challenge=challenge):
                contexts = []

                def launch(*args, **kwargs):
                    if contexts:
                        contexts[-1].close.assert_called_once()
                    context = MagicMock()
                    page = MagicMock()
                    context.pages = [page]
                    blocked = challenge and kwargs["headless"]
                    page.locator.return_value.first.is_visible.return_value = blocked
                    page.locator.return_value.evaluate_all.return_value = ["/@a/video/1"]
                    contexts.append(context)
                    return context

                with patch("playwright.sync_api.sync_playwright") as driver:
                    browser = driver.return_value.__enter__.return_value.chromium
                    browser.launch_persistent_context.side_effect = launch
                    results = list(finder.search_candidates("theme", {**self.config, "visible_browser": visible}, "key"))
                self.assertEqual(len(results), 1)
                self.assertEqual([call.kwargs["headless"] for call in browser.launch_persistent_context.call_args_list],
                                 launches)
                contexts[-1].close.assert_called_once()

    def test_empty_background_search_does_not_open_a_window(self):
        page, show = MagicMock(), MagicMock()
        page.locator.return_value.first.wait_for.side_effect = TimeoutError()
        with self.assertRaisesRegex(FinderError, "Retry with -b"):
            list(finder.search_browser(page, "theme", self.config, "key", TimeoutError, show_browser=show))
        show.assert_not_called()

    def test_expands_search_queries_without_exceeding_budget(self):
        config = {**self.config, "tiktok_search_limit": 8}
        page = MagicMock()
        page.locator.return_value.evaluate_all.return_value = []
        with patch.object(finder, "generate_search_queries",
                             return_value=["theme", "new search", "NEW SEARCH", "another", "extra"]) as generate, \
                contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(list(finder.search_browser(page, "theme", config, "ai-key", TimeoutError)), [])
        self.assertEqual(page.goto.call_count, 8)
        self.assertEqual(parse_qs(urlsplit(page.goto.call_args.args[0]).query)["q"], ["extra"])
        generate.assert_called_once_with(
            "theme", 3, config, "ai-key",
            ("theme", "theme clip", "theme gameplay", "theme highlights", "theme moments"),
        )

    def test_duplicate_generated_queries_do_not_cause_an_infinite_loop(self):
        config = {**self.config, "tiktok_search_limit": 8}
        page = MagicMock()
        page.locator.return_value.evaluate_all.return_value = []
        with patch.object(finder, "generate_search_queries", return_value=["theme"]) as generate, \
                contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(list(finder.search_browser(page, "theme", config, "ai-key", TimeoutError)), [])
        self.assertEqual(page.goto.call_count, 5)
        self.assertEqual(generate.call_count, 2)

    def test_rejects_invalid_generated_queries(self):
        for queries in ([], ["valid", ""], ["bad\nquery"], "not a list"):
            with self.subTest(queries=queries), \
                    patch.object(finder, "ai_request", return_value={"queries": queries}):
                with self.assertRaisesRegex(FinderError, "invalid search phrases"):
                    finder.generate_search_queries("theme", 4, self.config, "key")

    def test_sends_downloaded_video_for_review_and_validates_it(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            video = Path(temp) / "1.mp4"
            video.write_bytes(b"video")
            with patch.object(finder, "ai_request", return_value={
                **ENGLISH, "accepted": True, "reason": "gameplay", "title": "Dark Hallway",
            }) as call:
                result = finder.review_video(video, "roblox", self.config, "test-key")
            self.assertTrue(result["accepted"])
            body = call.call_args.args[0]
            self.assertEqual(body["input"][1], {
                "type": "video", "mime_type": "video/mp4", "data": "dmlkZW8=",
            })
            self.assertIn("full video", body["input"][0]["text"])
            for title in ("", " ", "x" * 81, "two\nlines", "A dark hallway"):
                with patch.object(finder, "ai_request", return_value={
                    **ENGLISH, "accepted": True, "reason": "gameplay", "title": title,
                }) as request, contextlib.redirect_stdout(io.StringIO()):
                    with self.assertRaisesRegex(FinderError, "one- or two-word title"):
                        finder.review_video(video, "roblox", self.config, "test-key")
                    self.assertEqual(request.call_count, 2)

            with patch.object(finder, "ai_request", side_effect=[
                {**ENGLISH, "accepted": True, "reason": "gameplay", "title": "A scary hallway"},
                {**ENGLISH, "accepted": True, "reason": "gameplay", "title": "Scary Hallway"},
            ]) as request, contextlib.redirect_stdout(io.StringIO()):
                self.assertEqual(finder.review_video(video, "roblox", self.config, "test-key")["title"],
                                 "Scary Hallway")
            self.assertEqual(request.call_count, 2)

    def test_rejects_mixed_unknown_and_unsafe_clips_even_when_ai_says_accepted(self):
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "1.mp4"
            path.write_bytes(b"video")
            for change in ({"speech_language": "other", "text_language": "english"},
                           {"speech_language": "mixed"}, {"text_language": "other"},
                           {"text_language": "unknown"}, {"speech_language": "none"},
                           {"kid_safe": False}, {"kid_safe": None}, {"speech_language": None}):
                response = {**ENGLISH, **change, "accepted": True, "reason": "ok", "title": "Nice Jump"}
                with self.subTest(change=change), patch.object(finder, "ai_request", return_value=response):
                    self.assertFalse(finder.review_video(path, "theme", self.config, "key")["accepted"])
        self.assertTrue(finder.suitable_review({**ENGLISH, "speech_language": "none", "text_language": "english"}))
        self.assertFalse(finder.suitable_review({}))

    def test_missing_openai_key_fails_before_creating_output(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            with patch.object(finder, "ROOT", root), \
                    patch.object(finder, "get_api_key", return_value=""):
                with self.assertRaisesRegex(FinderError, "OPENAI_API_KEY"):
                    finder.find_and_download("theme", self.config)
            self.assertFalse((root / "output").exists())

    def test_impossible_duration_target_fails_before_search(self):
        config = {**self.config, "clip_count": 2, "min_video_seconds": 31}
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            with patch.object(finder, "ROOT", root), patch.object(finder, "get_api_key", return_value="key"), \
                    patch.object(finder, "search_candidates") as search:
                with self.assertRaisesRegex(FinderError, "cannot exceed"):
                    finder.find_and_download("theme", config)
            search.assert_not_called()
            self.assertFalse((root / "output").exists())

    def test_large_video_is_compressed_for_review_only(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            video = Path(temp) / "1.mp4"
            video.write_bytes(b"x" * (14 * 1024 * 1024 + 1))

            def compress(command, **kwargs):
                Path(command[-1]).write_bytes(b"proxy")

            with patch.object(finder.subprocess, "run", side_effect=compress), \
                    patch.object(finder, "ai_request", return_value={
                        **ENGLISH, "accepted": True, "reason": "gameplay", "title": "Hallway",
                    }) as request:
                finder.review_video(video, "roblox", self.config, "test-key", ffmpeg="ffmpeg-x")
            self.assertEqual(request.call_args.args[0]["input"][1]["data"], "cHJveHk=")
            self.assertEqual(video.stat().st_size, 14 * 1024 * 1024 + 1)

    def test_video_duration_rejects_invalid_values(self):
        response = MagicMock()
        with patch.object(finder.subprocess, "run", return_value=response):
            for value in ("NaN", "Infinity", "0", "-1", "invalid"):
                response.stdout = json.dumps({"format": {"duration": value}})
                with self.assertRaisesRegex(FinderError, "invalid duration"):
                    finder.video_duration(Path("video.mp4"), "ffprobe")
            response.stdout = json.dumps({"format": {"duration": "8.5"}})
            self.assertEqual(finder.video_duration(Path("video.mp4"), "ffprobe"), 8.5)

    def test_searches_next_query_for_fifth_clip_without_repeating_candidates(self):
        config = {**self.config, "clip_count": 5, "tiktok_search_limit": 2}
        candidates = [
            {"url": f"https://www.tiktok.com/@a{i}/video/{i}"}
            for i in range(1, 6)
        ]
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            page = MagicMock()
            page.locator.return_value.evaluate_all.side_effect = [
                [item["url"] for item in candidates[:4]], [item["url"] for item in candidates]
            ]

            def download(items, output, source, **kwargs):
                output.mkdir()
                (output / "1.mp4").write_bytes(items[0]["url"].encode())

            with patch.object(finder, "ROOT", root), patch.object(finder, "get_api_key", return_value="key"), \
                    patch.object(finder, "search_candidates",
                                 side_effect=lambda theme, cfg, key: finder.search_browser(
                                     page, theme, cfg, key, TimeoutError)), \
                    patch.object(finder, "download_tiktok_videos", side_effect=download) as downloads, \
                    patch.object(finder, "video_duration", return_value=12), \
                    patch.object(finder, "review_video", return_value={
                        "accepted": True, "reason": "gameplay", "title": "Hallway",
                    }) as review, contextlib.redirect_stdout(io.StringIO()):
                output = finder.find_and_download("scary roblox", config)
            self.assertEqual(downloads.call_count, 5)
            self.assertEqual(review.call_count, 5)
            self.assertEqual(page.goto.call_count, 2)
            self.assertEqual((output / "5.mp4").read_bytes(), candidates[4]["url"].encode())
            self.assertEqual(len(json.loads((output / "info.json").read_text(encoding="utf-8"))["videos"]), 5)
            self.assertEqual(list((root / "output").iterdir()), [output])

    def test_repeated_search_excludes_used_ids_and_identical_files(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            old = root / "output" / "tiktok-old"
            old.mkdir(parents=True)
            (old / "1.mp4").write_bytes(b"legacy")
            (old / "info.json").write_text(json.dumps({"videos": [{"filename": "1.mp4"}]}))
            candidates = [{"url": f"https://www.tiktok.com/@a/video/{i}", "channel": "a"}
                          for i in range(4)]
            downloads = []

            def download(items, output, *args, **kwargs):
                index = candidates.index(items[0])
                downloads.append(index)
                output.mkdir()
                (output / "1.mp4").write_bytes([b"legacy", b"first", b"first", b"new"][index])

            with patch.object(finder, "ROOT", root), patch.object(finder, "get_api_key", return_value="key"), \
                    patch.object(finder, "search_candidates", side_effect=lambda *a: (c for c in candidates)), \
                    patch.object(finder, "download_tiktok_videos", side_effect=download), \
                    patch.object(finder, "video_duration", return_value=12), \
                    patch.object(finder, "review_video", return_value={
                        "accepted": True, "reason": "gameplay", "title": "Hallway",
                    }) as review:
                one = finder.find_and_download("theme", self.config)
                self.assertEqual((one / "1.mp4").read_bytes(), b"first")
                shutil.rmtree(one)
                shutil.rmtree(old)
                two = finder.find_and_download("theme", self.config)
            self.assertEqual((two / "1.mp4").read_bytes(), b"new")
            self.assertEqual(downloads, [0, 1, 0, 2, 3])
            self.assertEqual(review.call_count, 2)

    def test_review_limit_stops_before_additional_search(self):
        config = {**self.config, "clip_count": 2, "max_ai_reviews": 1}
        candidate = {"url": "https://www.tiktok.com/@a/video/1", "channel": "a", "views": 20000}
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            page = MagicMock()
            page.locator.return_value.evaluate_all.return_value = [candidate["url"]]
            def download(items, output, source, **kwargs):
                output.mkdir()
                (output / "1.mp4").write_bytes(items[0]["url"].encode())

            with patch.object(finder, "ROOT", root), patch.object(finder, "get_api_key", return_value="key"), \
                    patch.object(finder, "search_candidates",
                                 side_effect=lambda theme, cfg, key: finder.search_browser(
                                     page, theme, cfg, key, TimeoutError)), \
                    patch.object(finder, "download_tiktok_videos", side_effect=download), \
                    patch.object(finder, "video_duration", return_value=12), \
                    patch.object(finder, "review_video", return_value={
                        "accepted": True, "reason": "gameplay", "title": "Hallway",
                    }), contextlib.redirect_stdout(io.StringIO()):
                with self.assertRaisesRegex(FinderError, "AI review limit reached"):
                    finder.find_and_download("theme", config)
            self.assertEqual(page.goto.call_count, 1)
            self.assertEqual(list((root / "output").iterdir()), [])

    def test_visual_duplicate_skips_paid_review_even_if_id_and_bytes_differ(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            candidates = [{"url": f"https://www.tiktok.com/@a/video/{i}", "channel": "a"} for i in (1, 2)]

            def download(items, output, *args, **kwargs):
                output.mkdir()
                (output / "1.mp4").write_bytes(items[0]["url"].encode())

            with patch.object(finder, "ROOT", root), patch.object(finder, "get_api_key", return_value="key"), \
                    patch.object(finder, "search_candidates", side_effect=lambda *a: (c for c in candidates)), \
                    patch.object(finder, "download_tiktok_videos", side_effect=download), \
                    patch.object(finder, "video_duration", return_value=12), \
                    patch.object(finder.similarity, "visual_key", return_value="ae" * 45), \
                    patch.object(finder, "review_video", return_value={
                        "accepted": True, "reason": "gameplay", "title": "Hallway",
                    }) as review:
                config = {**self.config, "visual_dedup": True}
                first = finder.find_and_download("theme", config)
                shutil.rmtree(first)
                with self.assertRaises(finder.NotEnoughClips):
                    finder.find_and_download("theme", config)
            review.assert_called_once()

    def test_replaces_shorter_accepted_clips_until_target_duration_is_met(self):
        config = {**self.config, "clip_count": 2, "min_video_seconds": 30, "tiktok_max_clip_seconds": 20}
        candidates = [
            {"url": f"https://www.tiktok.com/@a{i}/video/{i}", "channel": f"a{i}"}
            for i in range(1, 5)
        ]
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)

            def download(items, output, source, **kwargs):
                output.mkdir()
                (output / "1.mp4").write_bytes(items[0]["url"].encode())

            with patch.object(finder, "ROOT", root), patch.object(finder, "get_api_key", return_value="key"), \
                    patch.object(finder, "search_candidates", return_value=(item for item in candidates)), \
                    patch.object(finder, "download_tiktok_videos", side_effect=download), \
                    patch.object(finder, "video_duration", side_effect=[8, 10, 20, 15]), \
                    patch.object(finder, "review_video", return_value={
                        "accepted": True, "reason": "gameplay", "title": "Hallway",
                    }) as review, contextlib.redirect_stdout(io.StringIO()):
                output = finder.find_and_download("theme", config)
            self.assertEqual(review.call_count, 4)
            self.assertEqual((output / "1.mp4").read_bytes(), candidates[2]["url"].encode())
            self.assertEqual((output / "2.mp4").read_bytes(), candidates[3]["url"].encode())
            self.assertEqual({path.name for path in output.iterdir()}, {"1.mp4", "2.mp4", "info.json"})

    def test_too_short_selection_is_not_published(self):
        config = {**self.config, "clip_count": 2, "min_video_seconds": 30, "tiktok_max_clip_seconds": 20}
        candidates = [
            {"url": f"https://www.tiktok.com/@a{i}/video/{i}", "channel": f"a{i}"}
            for i in range(1, 3)
        ]
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)

            def download(items, output, source, **kwargs):
                output.mkdir()
                (output / "1.mp4").write_bytes(items[0]["url"].encode())

            with patch.object(finder, "ROOT", root), patch.object(finder, "get_api_key", return_value="key"), \
                    patch.object(finder, "search_candidates", return_value=(item for item in candidates)), \
                    patch.object(finder, "download_tiktok_videos", side_effect=download), \
                    patch.object(finder, "video_duration", return_value=10), \
                    patch.object(finder, "review_video", return_value={
                        "accepted": True, "reason": "gameplay", "title": "Hallway",
                    }), contextlib.redirect_stdout(io.StringIO()):
                with self.assertRaisesRegex(FinderError, "Selected duration 20.00s"):
                    finder.find_and_download("theme", config)
            self.assertEqual(list((root / "output").iterdir()), [])

    def test_exact_target_is_retained_when_search_is_exhausted(self):
        config = {**self.config, "clip_count": 2, "min_video_seconds": 30, "tiktok_max_clip_seconds": 20}
        candidates = [
            {"url": f"https://www.tiktok.com/@a{i}/video/{i}", "channel": f"a{i}"}
            for i in range(1, 3)
        ]
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)

            def download(items, output, source, **kwargs):
                output.mkdir()
                (output / "1.mp4").write_bytes(items[0]["url"].encode())

            with patch.object(finder, "ROOT", root), patch.object(finder, "get_api_key", return_value="key"), \
                    patch.object(finder, "search_candidates", return_value=(item for item in candidates)), \
                    patch.object(finder, "download_tiktok_videos", side_effect=download), \
                    patch.object(finder, "video_duration", return_value=15), \
                    patch.object(finder, "review_video", return_value={
                        "accepted": True, "reason": "gameplay", "title": "Hallway",
                    }), contextlib.redirect_stdout(io.StringIO()):
                output = finder.find_and_download("theme", config)
            self.assertTrue((output / "1.mp4").is_file())
            self.assertTrue((output / "2.mp4").is_file())

    def test_replaces_same_channel_without_exceeding_channel_limit(self):
        config = {**self.config, "clip_count": 2, "min_video_seconds": 30, "tiktok_max_clip_seconds": 20}
        candidates = [
            {"url": "https://www.tiktok.com/@a/video/1", "channel": "a"},
            {"url": "https://www.tiktok.com/@b/video/2", "channel": "b"},
            {"url": "https://www.tiktok.com/@a/video/3", "channel": "a"},
        ]
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)

            def download(items, output, source, **kwargs):
                output.mkdir()
                (output / "1.mp4").write_bytes(items[0]["url"].encode())

            with patch.object(finder, "ROOT", root), patch.object(finder, "get_api_key", return_value="key"), \
                    patch.object(finder, "search_candidates", return_value=(item for item in candidates)), \
                    patch.object(finder, "download_tiktok_videos", side_effect=download), \
                    patch.object(finder, "video_duration", side_effect=[10, 12, 19]), \
                    patch.object(finder, "review_video", return_value={
                        "accepted": True, "reason": "gameplay", "title": "Hallway",
                    }), contextlib.redirect_stdout(io.StringIO()):
                output = finder.find_and_download("theme", config)
            self.assertEqual((output / "1.mp4").read_bytes(), candidates[2]["url"].encode())
            self.assertEqual((output / "2.mp4").read_bytes(), candidates[1]["url"].encode())

    def test_only_accepted_videos_saved_and_shortfall_saves_nothing(self):
        candidates = [
            {"url": "https://www.tiktok.com/@a/video/1", "channel": "a", "title": "a", "views": 20000},
            {"url": "https://www.tiktok.com/@b/video/2", "channel": "b", "title": "b", "views": 10000},
        ]
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            path = root / "config.json"
            path.write_text(json.dumps(self.config), encoding="utf-8")
            with patch.object(finder, "ROOT", root), patch.object(finder, "get_api_key", return_value="key"), \
                    patch("builtins.input", return_value="") as prompt, \
                    patch.object(finder, "search_candidates", return_value=(item for item in candidates)), \
                    patch.object(finder, "download_tiktok_videos") as download, \
                    patch.object(finder, "video_duration", return_value=12), \
                    patch.object(finder, "review_video") as review, contextlib.redirect_stdout(io.StringIO()):
                def create_video(candidates, output, source, **kwargs):
                    output.mkdir()
                    (output / "1.mp4").write_bytes(candidates[0]["url"].encode())
                download.side_effect = create_video
                def review_downloaded(video, *args, **kwargs):
                    content = video.read_bytes().decode()
                    if content == candidates[0]["url"]:
                        return {"accepted": False, "reason": "reaction", "title": ""}
                    self.assertEqual(content, candidates[1]["url"])
                    return {"accepted": True, "reason": "gameplay", "title": "Scary Hallway"}
                review.side_effect = review_downloaded
                self.assertEqual(finder.main(["--config", str(path)]), 0)
                prompt.assert_not_called()
            output = list((root / "output").iterdir())
            self.assertEqual(len(output), 1)
            self.assertEqual({file.name for file in output[0].iterdir()}, {"1.mp4", "info.json"})
            details = json.loads((output[0] / "info.json").read_text(encoding="utf-8"))
            self.assertEqual(details, {"search_title": self.config["theme"], "videos": [
                {"filename": "1.mp4", "title": "Scary Hallway", "context": "gameplay", "video_id": "2",
                 "author": "b", "url": candidates[1]["url"], "rights": "unverified",
                 "sha256": finder.fingerprint(output[0] / "1.mp4")},
            ]})
            self.assertEqual(download.call_count, 2)
            self.assertEqual((output[0] / "1.mp4").read_bytes(), candidates[1]["url"].encode())

        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            path = root / "config.json"
            path.write_text(json.dumps(self.config), encoding="utf-8")
            with patch.object(finder, "ROOT", root), patch.object(finder, "get_api_key", return_value="key"), \
                    patch("builtins.input", return_value=""), \
                    patch.object(finder, "search_candidates", return_value=(item for item in candidates)), \
                    patch.object(finder, "download_tiktok_videos") as download, \
                    patch.object(finder, "video_duration", return_value=12), \
                    patch.object(finder, "review_video", return_value={
                        "accepted": False, "reason": "reaction", "title": "",
                    }), \
                    contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
                def create_video(candidates, output, source, **kwargs):
                    output.mkdir()
                    (output / "1.mp4").write_bytes(b"video")
                download.side_effect = create_video
                self.assertEqual(finder.main(["--config", str(path)]), 1)
            self.assertEqual(list((root / "output").iterdir()), [])

    def test_unavailable_and_short_candidates_are_skipped_before_review(self):
        candidates = [
            {"url": f"https://www.tiktok.com/@a{i}/video/{i}", "channel": f"a{i}", "views": 20000}
            for i in range(1, 6)
        ]
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            def download(items, output, source, **kwargs):
                if items[0] == candidates[0]:
                    raise finder.DownloadFailed("unavailable")
                if items[0] == candidates[1]:
                    raise finder.VideoFiltered("view count is unavailable")
                output.mkdir()
                (output / "1.mp4").write_bytes(items[0]["url"].encode())

            with patch.object(finder, "ROOT", root), patch.object(finder, "get_api_key", return_value="key"), \
                    patch.object(finder, "search_candidates", return_value=(item for item in candidates)), \
                    patch.object(finder, "download_tiktok_videos", side_effect=download), \
                    patch.object(finder, "video_duration", side_effect=[7.9, 15.01, 15.0]), \
                    patch.object(finder, "review_video", return_value={
                        "accepted": True, "reason": "gameplay", "title": "Hallway",
                    }) as review, contextlib.redirect_stdout(io.StringIO()), \
                    contextlib.redirect_stderr(io.StringIO()) as errors:
                output = finder.find_and_download("theme", self.config)
            self.assertEqual(errors.getvalue(), "")
            self.assertEqual(review.call_count, 1)
            self.assertEqual((output / "1.mp4").read_bytes(), candidates[4]["url"].encode())
            self.assertEqual(list((root / "output").iterdir()), [output])

    def test_review_failure_cleans_up_previously_accepted_candidates(self):
        config = {**self.config, "clip_count": 2}
        candidates = [
            {"url": f"https://www.tiktok.com/@a{i}/video/{i}", "channel": f"a{i}", "views": 20000}
            for i in range(1, 3)
        ]
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            def download(items, output, source, **kwargs):
                output.mkdir()
                (output / "1.mp4").write_bytes(items[0]["url"].encode())

            with patch.object(finder, "ROOT", root), patch.object(finder, "get_api_key", return_value="key"), \
                    patch.object(finder, "search_candidates", return_value=(item for item in candidates)), \
                    patch.object(finder, "download_tiktok_videos", side_effect=download), \
                    patch.object(finder, "video_duration", return_value=12), \
                    patch.object(finder, "review_video", side_effect=[
                        {"accepted": True, "reason": "gameplay", "title": "Hallway"},
                        FinderError("AI failed"),
                    ]), contextlib.redirect_stdout(io.StringIO()):
                with self.assertRaisesRegex(FinderError, "AI failed"):
                    finder.find_and_download("theme", config)
            self.assertEqual(list((root / "output").iterdir()), [])

    def test_search_failure_cleans_up_previously_accepted_candidates(self):
        config = {**self.config, "clip_count": 2, "tiktok_search_limit": 2}
        candidate = {"url": "https://www.tiktok.com/@a/video/1"}
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)

            def download(items, output, source, **kwargs):
                output.mkdir()
                (output / "1.mp4").write_bytes(items[0]["url"].encode())

            def broken_search(*args):
                yield {**candidate, "channel": "a"}
                raise FinderError("Browser search failed")

            with patch.object(finder, "ROOT", root), patch.object(finder, "get_api_key", return_value="key"), \
                    patch.object(finder, "search_candidates", side_effect=broken_search), \
                    patch.object(finder, "download_tiktok_videos", side_effect=download), \
                    patch.object(finder, "video_duration", return_value=12), \
                    patch.object(finder, "review_video", return_value={
                        "accepted": True, "reason": "gameplay", "title": "Hallway",
                    }), contextlib.redirect_stdout(io.StringIO()):
                with self.assertRaisesRegex(FinderError, "Browser search failed"):
                    finder.find_and_download("theme", config)
            self.assertEqual(list((root / "output").iterdir()), [])

    def test_downloads_valid_videos_and_rejects_other_sites(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            candidates = [{"url": "https://www.tiktok.com/@a/video/123"}]
            output = root / "videos"
            source = root / "source"
            path = source / "123.mp4"
            downloader = MagicMock()
            downloader.__enter__.return_value = downloader

            def download(info):
                path.write_bytes(b"video")

            downloader.extract_info.return_value = {"id": "123", "ext": "mp4", "view_count": 10000}
            downloader.process_info.side_effect = download
            downloader.prepare_filename.return_value = str(path)
            with patch("yt_dlp.YoutubeDL", return_value=downloader) as factory, \
                    patch.object(finder, "save_compatible_video") as save, contextlib.redirect_stdout(io.StringIO()):
                self.assertEqual(finder.download_tiktok_videos(candidates, output, source, min_views=10000), output)
            self.assertFalse(factory.call_args.args[0]["overwrites"])
            downloader.extract_info.assert_called_once_with(candidates[0]["url"], download=False)
            downloader.process_info.assert_called_once_with(downloader.extract_info.return_value)
            save.assert_called_once_with(path, output / "1.mp4", "ffmpeg", "ffprobe")
            self.assertEqual(path.read_bytes(), b"video")
            with self.assertRaisesRegex(FinderError, "Invalid TikTok"):
                finder.download_tiktok_videos([{"url": "https://example.com/@a/video/123"}],
                                               root / "other", root / "other-source")
            self.assertFalse((root / "other").exists())
            with self.assertRaisesRegex(FinderError, "more than once"):
                finder.download_tiktok_videos(candidates * 2, root / "other", root / "other-source")

    def test_missing_and_low_views_are_skipped_before_download(self):
        candidates = [{"url": "https://www.tiktok.com/@a/video/123"}]
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            downloader = MagicMock()
            downloader.__enter__.return_value = downloader
            for views, message in [(None, "unavailable"), (True, "unavailable"), (9999, "below")]:
                downloader.extract_info.return_value = {"id": "123", "view_count": views}
                with patch("yt_dlp.YoutubeDL", return_value=downloader), \
                        contextlib.redirect_stdout(io.StringIO()), \
                        self.assertRaisesRegex(finder.VideoFiltered, message):
                    finder.download_tiktok_videos(candidates, root / "video", root / "source", min_views=10000)
            downloader.process_info.assert_not_called()

    def test_metadata_duration_skips_clearly_ineligible_videos(self):
        candidate = [{"url": "https://www.tiktok.com/@a/video/123"}]
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            downloader = MagicMock()
            downloader.__enter__.return_value = downloader
            with patch("yt_dlp.YoutubeDL", return_value=downloader), contextlib.redirect_stdout(io.StringIO()):
                for duration in (6, 22, 363):
                    downloader.extract_info.return_value = {"id": "123", "duration": duration}
                    with self.assertRaisesRegex(finder.VideoFiltered, "Approximate duration"):
                        finder.download_tiktok_videos(candidate, root / "video", root / "source",
                                                     min_seconds=8, max_seconds=20)
            downloader.process_info.assert_not_called()

    def test_five_video_output_contains_only_files_and_matching_titles(self):
        candidates = [{"url": f"https://www.tiktok.com/@a/video/{i}", "ai_title": f"Title {i}"}
                      for i in range(1, 6)]
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)

            ready = root / "ready"
            ready.mkdir()
            for number, item in enumerate(candidates, 1):
                (ready / f"{number}.mp4").write_bytes(item["ai_title"].encode())
                item["sha256"] = finder.fingerprint(ready / f"{number}.mp4")
            output = finder.create_output(candidates, "scary roblox", ready, root)
            self.assertEqual({path.name for path in root.iterdir()}, {output.name})
            self.assertEqual({path.name for path in output.iterdir()},
                             {"1.mp4", "2.mp4", "3.mp4", "4.mp4", "5.mp4", "info.json"})
            info = json.loads((output / "info.json").read_text(encoding="utf-8"))
            self.assertEqual(info, {"search_title": "scary roblox", "videos": [
                {"filename": f"{i}.mp4", "title": f"Title {i}", "context": "", "video_id": str(i),
                 "author": "a", "url": f"https://www.tiktok.com/@a/video/{i}", "rights": "unverified",
                 "sha256": finder.fingerprint(output / f"{i}.mp4")} for i in range(1, 6)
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
                    patch.object(finder.subprocess, "run") as run:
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
        with patch.object(finder.subprocess, "run", return_value=response):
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
                    patch.object(finder.subprocess, "run", side_effect=convert):
                finder.save_compatible_video(source, destination)
            self.assertEqual(destination.read_bytes(), b"converted")
            self.assertEqual(source.read_bytes(), b"original")
            self.assertEqual({path.name for path in root.iterdir()}, {"source.mp4", "compatible.mp4"})

            destination.unlink()
            with patch.object(finder, "compatible_video", side_effect=[False, False]), \
                    patch.object(finder.subprocess, "run", side_effect=convert):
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
                    finder.download_tiktok_videos([{"url": "https://www.tiktok.com/@a/video/123"}],
                                                  root / "video", root / "source")


if __name__ == "__main__":
    unittest.main()
