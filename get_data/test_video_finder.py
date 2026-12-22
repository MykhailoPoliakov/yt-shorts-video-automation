import contextlib
import io
import json
import tempfile
import unittest
from datetime import datetime, timedelta, timezone
from pathlib import Path
from urllib.parse import parse_qs, urlparse
from unittest.mock import patch

import video_finder as finder


NOW = datetime(2026, 12, 21, tzinfo=timezone.utc)


def video(number, *, views=100000, days=10, title="Roblox horror jumpscare", channel=None, duration="PT25S"):
    return {
        "id": f"{number:011d}",
        "snippet": {
            "title": title, "channelId": channel or f"channel{number}",
            "channelTitle": f"creator{number}", "liveBroadcastContent": "none",
            "publishedAt": (NOW - timedelta(days=days)).isoformat(),
        },
        "contentDetails": {"duration": duration}, "statistics": {"viewCount": str(views)},
        "status": {"privacyStatus": "public"},
    }


class FinderTests(unittest.TestCase):
    def setUp(self):
        self.config = finder.load_config(Path(__file__).with_name("config.json"))
        self.config.update({"clip_count": 2, "search_pages": 2})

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

    def test_paginates_filters_and_ranks_unique_channels(self):
        videos = [
            video(1, views=100000, days=100),
            video(2, views=120000, days=10, channel="same"),
            video(3, views=150000, days=10, channel="same"),
            video(4, views=900000, title="Top 5 Roblox jumpscare compilation"),
            video(5, views=99),
            video(6, duration="PT3M1S"),
        ]
        responses = [
            {"items": [{"id": {"videoId": v["id"]}} for v in videos[:3]], "nextPageToken": "next"},
            {"items": videos[:3]},
            {"items": [{"id": {"videoId": v["id"]}} for v in videos[2:]]},
            {"items": videos[2:]},
        ]
        with patch.object(finder, "youtube_request", side_effect=responses) as request:
            found = finder.find_candidates("scary roblox", self.config, "secret", NOW)
        self.assertEqual([v["id"] for v in found], [videos[2]["id"], videos[1]["id"], videos[0]["id"]])
        self.assertEqual(request.call_count, 4)
        self.assertEqual(request.call_args_list[2].args[1]["pageToken"], "next")
        self.assertEqual(request.call_args_list[0].args[1]["q"], "scary roblox #shorts")

    def test_main_writes_exact_link_count(self):
        candidates = [finder.eligible(video(1), self.config, NOW), finder.eligible(video(2), self.config, NOW)]
        for candidate in candidates:
            candidate["review"] = {"accepted": True, "start_seconds": 2, "end_seconds": 10, "reason": "Gameplay"}
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            path = root / "config.json"
            path.write_text(json.dumps(self.config), encoding="utf-8")
            with patch.object(finder, "ROOT", root), patch.dict("os.environ", {"YOUTUBE_API_KEY": "key", "GEMINI_API_KEY": "gkey"}), \
                    patch.object(finder, "find_candidates", return_value=candidates), \
                    patch.object(finder, "select_reviewed_candidates", return_value=candidates), contextlib.redirect_stdout(io.StringIO()):
                self.assertEqual(finder.main(["override", "--config", str(path)]), 0)
            files = list((root / "output").glob("*.txt"))
            self.assertEqual(len(files), 1)
            self.assertEqual(files[0].read_text(encoding="utf-8").splitlines(), [
                f"https://www.youtube.com/watch?v={video(1)['id']}&t=2s",
                f"https://www.youtube.com/watch?v={video(2)['id']}&t=2s",
            ])
            details = json.loads(files[0].with_suffix(".json").read_text(encoding="utf-8"))
            self.assertEqual([(item["start_seconds"], item["end_seconds"]) for item in details], [(2, 10), (2, 10)])

    def test_shortfall_creates_no_file(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            path = root / "config.json"
            path.write_text(json.dumps(self.config), encoding="utf-8")
            with patch.object(finder, "ROOT", root), patch.dict("os.environ", {"YOUTUBE_API_KEY": "key", "GEMINI_API_KEY": "gkey"}), \
                    patch.object(finder, "find_candidates", return_value=[]), contextlib.redirect_stderr(io.StringIO()) as errors:
                self.assertEqual(finder.main(["--config", str(path)]), 1)
            self.assertIn("No links file was created", errors.getvalue())
            self.assertFalse((root / "output").exists())

    def test_review_failure_creates_no_file(self):
        candidate = finder.eligible(video(1), self.config, NOW)
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            path = root / "config.json"
            path.write_text(json.dumps(self.config), encoding="utf-8")
            with patch.object(finder, "ROOT", root), \
                    patch.dict("os.environ", {"YOUTUBE_API_KEY": "key", "GEMINI_API_KEY": "gkey"}), \
                    patch.object(finder, "find_candidates", return_value=[candidate]), \
                    patch.object(finder, "review_candidate", side_effect=finder.FinderError("Gemini failed")), \
                    contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()) as errors:
                self.assertEqual(finder.main(["--config", str(path)]), 1)
            self.assertIn("Gemini failed", errors.getvalue())
            self.assertFalse((root / "output").exists())

    def test_bad_metadata_and_missing_public_views_are_rejected(self):
        for item in (video(1, days=400), video(2, views=9999), video(3, duration="PT181S"),
                     video(4, duration="PT7S")):
            self.assertIsNone(finder.eligible(item, self.config, NOW))
        item = video(4)
        item["statistics"] = {}
        self.assertIsNone(finder.eligible(item, self.config, NOW))

    def test_requires_api_key(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            with patch.object(finder, "ROOT", Path(temp)), patch.dict("os.environ", {}, clear=True), \
                    contextlib.redirect_stderr(io.StringIO()) as errors:
                self.assertEqual(finder.main(["--config", str(Path(__file__).with_name("config.json"))]), 1)
            self.assertIn("YOUTUBE_API_KEY", errors.getvalue())

    def test_reads_env_file_and_environment_takes_precedence(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            (root / ".env").write_text('# key\nYOUTUBE_API_KEY="file-key"\n', encoding="utf-8")
            with patch.object(finder, "ROOT", root), patch.dict("os.environ", {}, clear=True):
                self.assertEqual(finder.get_api_key(), "file-key")
                with patch.dict("os.environ", {"YOUTUBE_API_KEY": "env-key"}):
                    self.assertEqual(finder.get_api_key(), "env-key")

    def test_main_uses_env_file(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            (root / ".env").write_text("YOUTUBE_API_KEY=file-key\nGEMINI_API_KEY=gem-key\n", encoding="utf-8")
            config = root / "config.json"
            config.write_text(json.dumps(self.config), encoding="utf-8")
            with patch.object(finder, "ROOT", root), patch.dict("os.environ", {}, clear=True), \
                    patch.object(finder, "find_candidates", return_value=[]) as search, \
                    contextlib.redirect_stderr(io.StringIO()):
                self.assertEqual(finder.main(["--config", str(config)]), 1)
            self.assertEqual(search.call_args.args[2], "file-key")

    def test_selects_accepted_reviews_and_skips_reactions(self):
        candidates = [finder.eligible(video(i), self.config, NOW) for i in range(1, 4)]
        responses = [
            {"accepted": False, "reason": "Reaction overlay", "start_seconds": 0, "end_seconds": 0},
            {"accepted": True, "reason": "Gameplay", "start_seconds": 4, "end_seconds": 12},
            {"accepted": True, "reason": "Gameplay", "start_seconds": 5, "end_seconds": 15},
        ]
        with patch.object(finder, "review_candidate", side_effect=responses), contextlib.redirect_stdout(io.StringIO()):
            result = finder.select_reviewed_candidates(candidates, "roblox", self.config, "gkey")
        self.assertEqual([item["id"] for item in result], [video(2)["id"], video(3)["id"]])

    def test_review_limit_and_channel_limit_apply_after_acceptance(self):
        candidates = [finder.eligible(video(i, channel="same" if i < 4 else None), self.config, NOW)
                      for i in range(1, 5)]
        self.config["max_ai_reviews"] = 2
        rejected = {"accepted": False, "reason": "Reaction", "start_seconds": 0, "end_seconds": 0}
        accepted = {"accepted": True, "reason": "Gameplay", "start_seconds": 0, "end_seconds": 8}
        with patch.object(finder, "review_candidate", side_effect=[rejected, accepted]) as review, \
                contextlib.redirect_stdout(io.StringIO()):
            result = finder.select_reviewed_candidates(candidates, "roblox", self.config, "gkey")
        self.assertEqual([item["id"] for item in result], [video(2)["id"]])
        self.assertEqual(review.call_count, 2)
        self.config["max_ai_reviews"] = 4
        with patch.object(finder, "review_candidate", return_value=accepted) as review, \
                contextlib.redirect_stdout(io.StringIO()):
            result = finder.select_reviewed_candidates(candidates, "roblox", self.config, "gkey")
        self.assertEqual([item["id"] for item in result], [video(1)["id"], video(4)["id"]])
        self.assertEqual(review.call_count, 2)

    def test_gemini_request_and_segment_validation(self):
        candidate = finder.eligible(video(1), self.config, NOW)
        review = {"accepted": True, "reason": "Gameplay", "start_seconds": 5, "end_seconds": 13}
        def response(value):
            return io.BytesIO(json.dumps({
                "status": "completed", "steps": [{"type": "model_output", "content": [
                    {"type": "text", "text": json.dumps(value)}
                ]}],
            }).encode())
        with patch.object(finder, "urlopen", return_value=response(review)) as call:
            result = finder.review_candidate(candidate, "roblox", self.config, "secret")
        self.assertEqual(result, review)
        request = call.call_args.args[0]
        body = json.loads(request.data)
        self.assertEqual(request.get_header("X-goog-api-key"), "secret")
        self.assertEqual(body["input"][1]["uri"], f"https://www.youtube.com/watch?v={candidate['id']}")
        for start, end in [(5, 15), (17, 25)]:
            review.update(start_seconds=start, end_seconds=end)
            with patch.object(finder, "urlopen", return_value=response(review)):
                self.assertEqual(finder.review_candidate(candidate, "roblox", self.config, "secret"), review)
        for start, end in [(0, 7), (0, 16), (-1, 8), (18, 26)]:
            review.update(start_seconds=start, end_seconds=end)
            with patch.object(finder, "urlopen", return_value=response(review)):
                with self.assertRaisesRegex(finder.FinderError, "invalid segment"):
                    finder.review_candidate(candidate, "roblox", self.config, "secret")

    def test_malformed_gemini_output_fails_explicitly(self):
        candidate = finder.eligible(video(1), self.config, NOW)
        response = io.BytesIO(b'{"status":"completed","steps":[{"type":"model_output","content":null}]}')
        with patch.object(finder, "urlopen", return_value=response):
            with self.assertRaisesRegex(finder.FinderError, "invalid review"):
                finder.review_candidate(candidate, "roblox", self.config, "secret")

    def test_requires_gemini_key(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            with patch.object(finder, "ROOT", Path(temp)), \
                    patch.dict("os.environ", {"YOUTUBE_API_KEY": "key"}, clear=True), \
                    contextlib.redirect_stderr(io.StringIO()) as errors:
                self.assertEqual(finder.main(["--config", str(Path(__file__).with_name("config.json"))]), 1)
            self.assertIn("GEMINI_API_KEY", errors.getvalue())

    def test_reads_gemini_key_without_exposing_other_key(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            (root / ".env").write_text("YOUTUBE_API_KEY=youtube-key\nGEMINI_API_KEY=gem-key\n", encoding="utf-8")
            with patch.object(finder, "ROOT", root), patch.dict("os.environ", {}, clear=True):
                self.assertEqual(finder.get_api_key("GEMINI_API_KEY"), "gem-key")

    def test_rejects_malformed_env_file(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            (root / ".env").write_text('YOUTUBE_API_KEY="unclosed\n', encoding="utf-8")
            with patch.object(finder, "ROOT", root), patch.dict("os.environ", {}, clear=True):
                with self.assertRaises(finder.FinderError):
                    finder.get_api_key()

    def test_api_transport_sends_key_as_header(self):
        body = io.BytesIO(b'{"items": []}')
        with patch.object(finder, "urlopen", return_value=body) as open_url:
            response = finder.youtube_request("search", {"q": "scary roblox #shorts"}, "test-key")
        request = open_url.call_args.args[0]
        self.assertEqual(response, {"items": []})
        self.assertEqual(request.get_header("X-goog-api-key"), "test-key")
        self.assertNotIn("test-key", request.full_url)
        self.assertEqual(parse_qs(urlparse(request.full_url).query)["q"], ["scary roblox #shorts"])

    def test_candidate_output_handles_unrepresentable_characters(self):
        candidates = [finder.eligible(video(1, title="Roblox 😱 jumpscare"), self.config, NOW),
                      finder.eligible(video(2), self.config, NOW)]
        for candidate in candidates:
            candidate["review"] = {"accepted": True, "start_seconds": 2, "end_seconds": 10, "reason": "Gameplay"}
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as temp:
            root = Path(temp)
            path = root / "config.json"
            path.write_text(json.dumps(self.config), encoding="utf-8")
            output = io.BytesIO()
            with io.TextIOWrapper(output, encoding="cp1252") as stream:
                with patch.object(finder, "ROOT", root), patch.dict("os.environ", {"YOUTUBE_API_KEY": "key", "GEMINI_API_KEY": "gkey"}), \
                        patch.object(finder, "find_candidates", return_value=candidates), \
                        patch.object(finder, "select_reviewed_candidates", return_value=candidates), \
                        contextlib.redirect_stdout(stream):
                    self.assertEqual(finder.main(["--config", str(path)]), 0)
                stream.flush()
                self.assertIn(b"\\U0001f631", output.getvalue())


if __name__ == "__main__":
    unittest.main()
