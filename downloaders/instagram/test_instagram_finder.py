import contextlib
import io
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest.mock import MagicMock, patch

from downloaders.instagram import instagram_finder as finder
from shared import ledger
from shared.video_finder import FinderError


class InstagramFinderTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.config = {**finder.load_config(), "delay_seconds": 0, "min_likes": 100}

    def test_accounts_file_ignores_comments_duplicates_and_rejects_urls(self):
        path = self.root / "accounts.txt"
        path.write_text("# meme pages\n@one\nOne\ntwo/\n", encoding="utf-8")
        self.assertEqual(finder.load_accounts(path), ["one", "two"])
        path.write_text("https://www.instagram.com/one\n", encoding="utf-8")
        with self.assertRaises(FinderError):
            finder.load_accounts(path)

    def test_view_labels_and_per_account_scores(self):
        self.assertEqual([finder.parse_count(t) for t in ("1,234", "56K", "1.2M", "", None)],
                         [1234, 56000, 1200000, None, None])
        reels = finder.rank([{"views": 100}, {"views": 1000}, {"views": 400}, {"views": None}])
        self.assertEqual([r["score"] for r in reels], [0.25, 2.5, 1.0, 1.0])

    def test_cheap_filters_reject_adverts_unpopular_and_flagged_posts(self):
        good = {"duration": 12, "like_count": 500, "description": "bro was not ready 💀",
                "comments": [{"text": "LMAO 😂"}, {"text": "i'm dead"}]}
        self.assertIsNone(finder.rejection(good, self.config))
        self.assertGreater(finder.laugh_share(good), 0.9)
        for change in ({"duration": 90}, {"like_count": 50}, {"description": "Giveaway! link in bio"},
                       {"comments": [{"text": "another ad"}] * 3 + [{"text": "lol"}] * 2}):
            with self.subTest(change=change):
                self.assertIsNotNone(finder.rejection({**good, **change}, self.config))
        self.assertIsNone(finder.rejection({**good, "description": "my dad's reaction"}, self.config))

    def test_collects_best_new_reels_until_long_enough(self):
        clip = self.root / "clip.mp4"
        subprocess.run(["ffmpeg", "-v", "error", "-f", "lavfi", "-i", "testsrc2=s=90x160:r=10:d=6",
                        "-c:v", "libx264", "-pix_fmt", "yuv420p", str(clip)], check=True)
        reels = [{"code": code, "url": f"https://www.instagram.com/reel/{code}/", "account": "memes",
                  "views": views} for code, views in (("low", 10), ("low2", 20), ("low3", 30), ("low4", 40),
                                                      ("ad", 900), ("used", 800), ("first", 700), ("copy", 600),
                                                      ("second", 500))]
        downloader = MagicMock()
        downloader.__enter__.return_value = downloader
        downloader.extract_info.side_effect = lambda url, download: {
            "id": url.rsplit("/", 2)[1], "like_count": 1000, "duration": 6,
            "description": "link in bio" if "/ad/" in url else "funny"}

        def save(info):
            data = clip.read_bytes()
            if info["id"] == "second":
                data += b"\0"  # Different bytes, so only the fingerprint can tell it apart.
            (self.root / f"{info['id']}.mp4").write_bytes(data)

        downloader.process_info.side_effect = save
        downloader.prepare_filename.side_effect = lambda info: str(self.root / f"{info['id']}.mp4")
        context = MagicMock()
        context.cookies.return_value = [{"name": "sessionid", "value": "s", "domain": ".instagram.com",
                                         "path": "/", "secure": True, "expires": -1}]
        with ledger.attempt(self.root, {}, "render") as job, \
                patch.object(finder, "browser", return_value=contextlib.nullcontext(context)), \
                patch.object(finder, "list_reels", return_value=reels), \
                patch("yt_dlp.YoutubeDL", return_value=downloader), \
                patch.object(finder.similarity, "visual_key", return_value=None), \
                contextlib.redirect_stdout(io.StringIO()):
            job.remember([{"video_id": "ig:used", "sha256": "x"}])
            folder = finder.collect_memes(self.config, ["memes"], 11, job, output_root=self.root / "out")
        videos = finder.json.loads((folder / "info.json").read_text(encoding="utf-8"))["videos"]
        self.assertEqual([v["video_id"] for v in videos], ["ig:first", "ig:second"])
        self.assertEqual(sorted(p.name for p in folder.iterdir()), ["1.mp4", "2.mp4", "info.json"])
        self.assertNotIn("low", str(downloader.extract_info.call_args_list))
        self.assertEqual([p.name for p in (self.root / "out").iterdir()], [folder.name])

    def test_requires_sign_in(self):
        context = MagicMock()
        context.cookies.return_value = []
        with ledger.attempt(self.root, {}, "render") as job, \
                patch.object(finder, "browser", return_value=contextlib.nullcontext(context)):
            with self.assertRaisesRegex(FinderError, "Sign in to Instagram"):
                finder.collect_memes(self.config, ["memes"], 60, job, output_root=self.root / "out")
        self.assertEqual(list((self.root / "out").iterdir()), [])


if __name__ == "__main__":
    unittest.main()
