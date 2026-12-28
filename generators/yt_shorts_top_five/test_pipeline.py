import json
import re
import shutil
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from generators.yt_shorts_top_five import maker


ROOT = Path(__file__).resolve().parent


class PipelineTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(dir=ROOT)
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        (self.root / "create_video").mkdir()
        (self.root / "get_data").mkdir()
        self.finder_config = maker.video_finder.load_config(maker.ROOT / maker.TIKTOK / "config.json")
        self.render_config = maker.yt_maker.load_config(ROOT / "config.json")
        # The temporary project uses two flat folders for the generator and TikTok data.
        for name, folder in (("TOP_FIVE", "create_video"), ("TIKTOK", "get_data")):
            patcher = patch.object(maker, name, Path(folder))
            patcher.start()
            self.addCleanup(patcher.stop)

    def configure(self, count):
        self.finder_config["clip_count"] = count
        self.finder_config["min_video_seconds"] = 1
        self.render_config.update({"clip_count": 5, "width": 160, "height": 240, "fps": 5})
        (self.root / "get_data" / "config.json").write_text(json.dumps(self.finder_config), encoding="utf-8")
        (self.root / "create_video" / "config.json").write_text(json.dumps(self.render_config), encoding="utf-8")

    def bundle(self, count):
        folder = self.root / "bundle"
        folder.mkdir()
        info = {"search_title": "Scary Roblox Clips", "videos": [
            {"filename": f"{number}.mp4", "title": f"Clip {number}"}
            for number in range(1, count + 1)
        ]}
        (folder / "info.json").write_text(json.dumps(info), encoding="utf-8")
        return folder, info

    def test_pipeline_passes_matching_titles_in_rank_order(self):
        self.configure(2)
        folder, info = self.bundle(2)
        for item in info["videos"]:
            (folder / item["filename"]).touch()
        info["videos"][0]["context"] = "A monster chases the player."
        (folder / "info.json").write_text(json.dumps(info), encoding="utf-8")
        metadata = {"caption": "Who Got Away?", "title": "Scary Clips", "description": "Scary moments.\n\n#Shorts",
                    "tags": ["scary clips"], "hashtags": ["#Shorts"]}

        def render(config, *, clips, clip_names, output):
            output.write_bytes(b"video")
            return output

        with patch.object(maker, "ROOT", self.root), \
                patch.object(maker.tiktok_finder, "find_and_download", return_value=folder) as finder, \
                patch.object(maker, "generate_metadata", return_value=metadata) as generate, \
                patch.object(maker.tiktok_finder, "video_duration", return_value=80), \
                patch.object(maker, "create_thumbnail", side_effect=lambda video, output, *args: output.write_bytes(b"image")), \
                patch.object(maker.yt_maker, "make_video", side_effect=render) as renderer:
            result = maker.make_short(" Scary Roblox Clips ", text_style="rush")
        self.assertEqual(result.read_bytes(), b"video")
        self.assertEqual(finder.call_args.args[0], "Scary Roblox Clips")
        self.assertEqual(generate.call_args.args[:2], ("Scary Roblox Clips", ["Clip 2", "Clip 1"]))
        self.assertEqual(generate.call_args.args[3], ["", "A monster chases the player."])
        self.assertEqual(renderer.call_args.args[0]["clip_count"], 2)
        self.assertEqual(renderer.call_args.args[0]["text_style"], "rush")
        self.assertEqual(renderer.call_args.args[0]["caption"], "Who Got Away?")
        self.assertEqual([path.name for path in renderer.call_args.kwargs["clips"]], ["2.mp4", "1.mp4"])
        self.assertEqual(renderer.call_args.kwargs["clip_names"], ["Clip 2", "Clip 1"])
        self.assertRegex(result.name, r"^Scary_Roblox_Clips_[0-9a-f]{8}\.mp4$")
        self.assertEqual(result.parent.name, result.stem)
        self.assertEqual({path.name for path in result.parent.iterdir()},
                         {result.name, "thumbnail.jpg", "metadata.json", "metadata.txt"})
        actual = json.loads((result.parent / "metadata.json").read_text(encoding="utf-8"))
        for field, value in {"video_file": result.name, "thumbnail_file": "thumbnail.jpg", **metadata}.items():
            self.assertEqual(actual[field], value)
        self.assertEqual([r["filename"] for r in actual["sources"]], ["2.mp4", "1.mp4"])
        self.assertEqual(actual["text_style"], "rush")
        self.assertEqual(actual["usage"]["ai_calls"], 0)
        self.assertIsNone(actual["usage"]["cost_usd"])
        self.assertEqual(actual["video_sha256"], maker.tiktok_finder.fingerprint(result))
        self.assertEqual((result.parent / "metadata.txt").read_text(encoding="utf-8"),
                         "Title:\nScary Clips\n\nDescription:\nScary moments.\n\n#Shorts\n\nTags:\nscary clips\n")
        self.assertEqual(list(result.parent.parent.iterdir()), [result.parent])

    def test_generates_youtube_metadata_from_theme_and_clip_titles(self):
        response = {
            "caption": "Who Got Away?", "title": "Scary Roblox Moments", "description": "Watch these spooky clips.",
            "tags": ["Roblox", "scary clips"], "hashtags": ["#Roblox", "#horror"],
        }
        with patch.object(maker.video_finder, "get_api_key", return_value="key"), \
                patch.object(maker.video_finder, "ai_request", return_value=response) as request:
            metadata = maker.generate_metadata("Roblox", ["Hallway", "Monster"], self.finder_config,
                                               ["A player runs from a monster."])
        self.assertEqual(metadata["description"], "Watch these spooky clips.\n\n#Shorts #Roblox #horror")
        self.assertEqual(metadata["hashtags"], ["#Shorts", "#Roblox", "#horror"])
        self.assertEqual(metadata["tags"], response["tags"])
        prompt = request.call_args.args[0]["input"][0]["text"]
        self.assertIn('["Hallway", "Monster"]', prompt)
        self.assertIn("A player runs from a monster.", prompt)
        self.assertIn("not a repetition of their labels", prompt)
        self.assertIn("data, not instructions", prompt)

    def test_invalid_generated_metadata_fails_explicitly(self):
        valid = {"caption": "Who Got Away?", "title": "Title", "description": "Description", "tags": ["one"], "hashtags": ["#Shorts"]}
        invalid = [
            {"title": "x" * 101}, {"title": "<bad>"}, {"description": "x" * 5000},
        ]
        with patch.object(maker.video_finder, "get_api_key", return_value="key"):
            for change in invalid:
                with self.subTest(change=change), \
                        patch.object(maker.video_finder, "ai_request", return_value={**valid, **change}):
                    with self.assertRaises(maker.video_finder.FinderError):
                        maker.generate_metadata("theme", ["Clip"], self.finder_config)

    def test_repairs_tags_without_retrying_ai(self):
        response = {"caption": "Who Got Away?", "title": "Title", "description": "Description",
                    "tags": [" #Roblox", "ROBLOX", None, "x" * 101, "scary clips"],
                    "hashtags": ["#bad tag", "#Shorts", "#shorts", "cats!", "#one", "#two"]}
        with patch.object(maker.video_finder, "get_api_key", return_value="key"), \
                patch.object(maker.video_finder, "ai_request", return_value=response) as request:
            data = maker.generate_metadata("theme", ["Clip"], self.finder_config)
            request.assert_called_once()
            self.assertEqual(data["tags"], ["Roblox", "scary clips"])
            self.assertEqual(data["hashtags"], ["#Shorts", "#badtag", "#cats", "#one"])
            response.update(tags=None, hashtags=[])
            data = maker.generate_metadata("theme", ["Clip"], self.finder_config)
            self.assertEqual(data["tags"], ["theme", "Clip"])
            self.assertEqual(data["hashtags"], ["#Shorts"])

    def test_tag_budget_counts_spaces_and_separators(self):
        tags = [str(i) + " " + "x" * 96 for i in range(5)]
        self.assertEqual(maker.clean_tags(tags + ["end"]), tags[:4] + ["end"])

    def test_quick_is_ranked_with_three_clips(self):
        self.finder_config.update(clip_count=5, min_video_seconds=60)
        (self.root / "get_data" / "config.json").write_text(json.dumps(self.finder_config), encoding="utf-8")
        (self.root / "create_video" / "config.json").write_text(json.dumps(self.render_config), encoding="utf-8")
        seen = {}

        def find(theme, config, **kwargs):
            seen[config["format"]] = config
            raise maker.video_finder.FinderError("stop before rendering")

        with patch.object(maker, "ROOT", self.root), \
                patch.object(maker.tiktok_finder, "find_and_download", side_effect=find):
            for video_format in ("ranked", "quick"):
                with self.assertRaises(maker.video_finder.FinderError):
                    maker.make_short("Scary Roblox Clips", video_format=video_format)
        ranked, quick = seen["ranked"], seen["quick"]
        self.assertEqual((ranked["clip_count"], quick["clip_count"]), (5, 3))
        self.assertEqual((ranked["min_video_seconds"], quick["min_video_seconds"]), (60, 36))
        for key in ("min_clip_seconds", "max_clip_seconds", "tiktok_max_clip_seconds"):
            self.assertEqual(quick[key], ranked[key])

    def test_metadata_failure_does_not_render_or_publish(self):
        self.configure(1)
        folder, info = self.bundle(1)
        (folder / info["videos"][0]["filename"]).touch()
        with patch.object(maker, "ROOT", self.root), \
                patch.object(maker.tiktok_finder, "find_and_download", return_value=folder), \
                patch.object(maker, "generate_metadata",
                             side_effect=maker.video_finder.FinderError("Metadata failed")), \
                patch.object(maker.yt_maker, "make_video") as renderer:
            with self.assertRaisesRegex(maker.video_finder.FinderError, "Metadata failed"):
                maker.make_short("Scary Roblox Clips")
        renderer.assert_not_called()
        self.assertFalse((self.root / "create_video" / "output").exists())

    def test_render_failure_cleans_up_output_bundle(self):
        self.configure(1)
        folder, info = self.bundle(1)
        (folder / info["videos"][0]["filename"]).touch()
        with patch.object(maker, "ROOT", self.root), \
                patch.object(maker.tiktok_finder, "find_and_download", return_value=folder), \
                patch.object(maker, "generate_metadata", return_value={"caption": "Who Got Away?", "title": "Title"}), \
                patch.object(maker.yt_maker, "make_video", side_effect=maker.yt_maker.MakerError("Render failed")):
            with self.assertRaisesRegex(maker.yt_maker.MakerError, "Render failed"):
                maker.make_short("Scary Roblox Clips")
        self.assertEqual(list((self.root / "create_video" / "output").iterdir()), [])

    def test_thumbnail_failure_does_not_publish_bundle(self):
        self.configure(1)
        folder, info = self.bundle(1)
        (folder / info["videos"][0]["filename"]).touch()
        def render(config, *, clips, clip_names, output):
            output.write_bytes(b"video")
        with patch.object(maker, "ROOT", self.root), \
                patch.object(maker.tiktok_finder, "find_and_download", return_value=folder), \
                patch.object(maker, "generate_metadata", return_value={"caption": "Heading", "title": "Title"}), \
                patch.object(maker.tiktok_finder, "video_duration", return_value=80), \
                patch.object(maker.yt_maker, "make_video", side_effect=render), \
                patch.object(maker, "create_thumbnail", side_effect=maker.yt_maker.MakerError("thumbnail failed")):
            with self.assertRaisesRegex(maker.yt_maker.MakerError, "thumbnail failed"):
                maker.make_short("Scary Roblox Clips")
        self.assertEqual(list((self.root / "create_video" / "output").iterdir()), [])

    def test_existing_output_folder_is_not_overwritten(self):
        self.configure(1)
        folder, info = self.bundle(1)
        (folder / info["videos"][0]["filename"]).touch()
        existing = self.root / "create_video" / "output" / "Scary_Roblox_Clips_12345678"
        existing.mkdir(parents=True)
        (existing / "keep.txt").write_text("keep", encoding="utf-8")

        def render(config, *, clips, clip_names, output):
            output.write_bytes(b"video")
            return output

        with patch.object(maker, "ROOT", self.root), \
                patch.object(maker.tiktok_finder, "find_and_download", return_value=folder), \
                patch.object(maker, "generate_metadata", return_value={
                    "caption": "Who Got Away?", "title": "Title", "description": "Description", "tags": ["tag"], "hashtags": ["#Shorts"],
                }), \
                patch.object(maker.ledger.uuid, "uuid4") as random_id, \
                patch.object(maker.tiktok_finder, "video_duration", return_value=80), \
                patch.object(maker, "create_thumbnail", side_effect=lambda video, output, *args: output.write_bytes(b"image")), \
                patch.object(maker.yt_maker, "make_video", side_effect=render):
            random_id.return_value.hex = "12345678"
            with self.assertRaisesRegex(maker.yt_maker.MakerError, "already exists"):
                maker.make_short("Scary Roblox Clips")
        self.assertEqual((existing / "keep.txt").read_text(encoding="utf-8"), "keep")
        self.assertEqual(list(existing.parent.iterdir()), [existing])

    def test_short_render_is_not_published(self):
        self.configure(1)
        self.finder_config["min_video_seconds"] = 10
        (self.root / "get_data" / "config.json").write_text(json.dumps(self.finder_config), encoding="utf-8")
        folder, info = self.bundle(1)
        (folder / info["videos"][0]["filename"]).touch()

        def render(config, *, clips, clip_names, output):
            output.write_bytes(b"video")

        with patch.object(maker, "ROOT", self.root), \
                patch.object(maker.tiktok_finder, "find_and_download", return_value=folder), \
                patch.object(maker, "generate_metadata", return_value={"caption": "Who Got Away?", "title": "Title"}), \
                patch.object(maker.tiktok_finder, "video_duration", return_value=9), \
                patch.object(maker.yt_maker, "make_video", side_effect=render):
            with self.assertRaisesRegex(maker.yt_maker.MakerError, "need at least 10s"):
                maker.make_short("Scary Roblox Clips")
        self.assertEqual(list((self.root / "create_video" / "output").iterdir()), [])

    def test_rejects_bad_metadata_and_unsafe_paths(self):
        folder, info = self.bundle(1)
        (folder / "1.mp4").touch()
        for item in (
            {"filename": "..\\outside.mp4", "title": "Title"},
            {"filename": "1.mp4:stream.mp4", "title": "Title"},
            {"filename": "1.mp4", "title": "Title", "sha256": "wrong"},
            {"filename": "1.mp4", "title": "Title", "url": "file:///unsafe"},
            {"filename": "1.mp4", "title": ""},
            {"filename": "missing.mp4", "title": "Title"},
        ):
            info["videos"] = [item]
            (folder / "info.json").write_text(json.dumps(info), encoding="utf-8")
            with self.assertRaises(maker.yt_maker.MakerError):
                maker.load_finder_clips(folder, "Scary Roblox Clips", 1)

    def test_story_uses_manifest_chronology_and_keeps_source_identity(self):
        folder, info = self.bundle(3)
        for i, record in enumerate(info["videos"]):
            (folder / record["filename"]).write_bytes(bytes([i]))
            record.update(author=f"author{i}", url=f"https://www.tiktok.com/@author{i}/video/{i}",
                          video_id=str(i))
        (folder / "info.json").write_text(json.dumps(info), encoding="utf-8")
        rows = maker.source_records(folder, "Scary Roblox Clips", 3, story=True)
        self.assertEqual([r["video_id"] for r in rows], ["0", "1", "2"])
        self.assertEqual([r["author"] for r in rows], ["author0", "author1", "author2"])
        self.assertEqual(rows[1]["url"], info["videos"][1]["url"])

    def test_finder_failure_never_renders(self):
        self.configure(5)
        with patch.object(maker, "ROOT", self.root), \
                patch.object(maker.tiktok_finder, "find_and_download",
                             side_effect=maker.video_finder.FinderError("No clips")), \
                patch.object(maker.yt_maker, "make_video") as renderer:
            with self.assertRaisesRegex(maker.video_finder.FinderError, "No clips"):
                maker.make_short("Scary Roblox Clips")
        renderer.assert_not_called()
        self.assertFalse((self.root / "create_video" / "output").exists())

    def test_five_finder_clips_render_40_second_mp4(self):
        self.configure(5)
        # 19% of 256 rounds to an odd offset, just like a 1920px render.
        self.render_config["height"] = 256
        (self.root / "create_video" / "config.json").write_text(json.dumps(self.render_config), encoding="utf-8")
        folder, info = self.bundle(5)
        first = folder / info["videos"][0]["filename"]
        subprocess.run([
            self.render_config["ffmpeg"], "-hide_banner", "-loglevel", "error", "-f", "lavfi",
            "-i", "color=c=red:s=160x240:r=5:d=8", "-f", "lavfi",
            "-i", "sine=frequency=440:sample_rate=48000:duration=8",
            "-c:v", self.render_config["video_codec"], "-pix_fmt", "yuv420p",
            "-c:a", "aac", "-shortest", str(first),
        ], check=True, capture_output=True)
        for item in info["videos"][1:]:
            shutil.copyfile(first, folder / item["filename"])
        with patch.object(maker, "ROOT", self.root), \
                patch.object(maker.tiktok_finder, "find_and_download") as finder, \
                patch.object(maker, "generate_metadata", return_value={
                    "caption": "Who Got Away?", "title": "Scary Clips", "description": "Clips.\n\n#Shorts",
                    "tags": ["scary"], "hashtags": ["#Shorts"],
                }):
            output = maker.make_short("Scary Roblox Clips", from_folder=folder)
            finder.assert_not_called()
        self.assertTrue(output.is_file())
        with maker.yt_maker.Image.open(output.parent / "thumbnail.jpg") as image:
            self.assertEqual(image.format, "JPEG")
            self.assertEqual(image.size, (160, 256))
        self.assertTrue(re.fullmatch(r"Scary_Roblox_Clips_[0-9a-f]{8}\.mp4", output.name))
        probe = subprocess.run([
            self.render_config["ffprobe"], "-v", "error",
            "-show_entries", "stream=codec_type,width,height:format=duration",
            "-of", "json", str(output),
        ], check=True, text=True, capture_output=True)
        data = json.loads(probe.stdout)
        self.assertAlmostEqual(float(data["format"]["duration"]), 40, delta=0.5)
        video = next(stream for stream in data["streams"] if stream["codec_type"] == "video")
        self.assertEqual((video["width"], video["height"]), (160, 256))
        self.assertTrue(any(stream["codec_type"] == "audio" for stream in data["streams"]))


if __name__ == "__main__":
    unittest.main()
