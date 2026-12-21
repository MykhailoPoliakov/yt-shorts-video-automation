import json
import re
import shutil
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

import maker


ROOT = Path(__file__).resolve().parent


class PipelineTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(dir=ROOT)
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        (self.root / "video_creation").mkdir()
        (self.root / "video_finding").mkdir()
        self.finder_config = maker.video_finder.load_config(maker.ROOT / "video_finding" / "config.json")
        self.render_config = maker.yt_maker.load_config(ROOT / "config.json")

    def configure(self, count):
        self.finder_config["clip_count"] = count
        self.render_config.update({"clip_count": 5, "width": 160, "height": 240, "fps": 5,
                                   "average_duration_seconds": count * 8})
        (self.root / "video_finding" / "config.json").write_text(json.dumps(self.finder_config), encoding="utf-8")
        (self.root / "video_creation" / "config.json").write_text(json.dumps(self.render_config), encoding="utf-8")

    def bundle(self, count):
        folder = self.root / "bundle"
        folder.mkdir()
        info = {"search_title": "Scary Roblox Clips", "videos": [
            {"filename": f"{number}.mp4", "title": f"AI title {number}"}
            for number in range(1, count + 1)
        ]}
        (folder / "info.json").write_text(json.dumps(info), encoding="utf-8")
        return folder, info

    def test_pipeline_passes_matching_titles_in_rank_order(self):
        self.configure(2)
        folder, info = self.bundle(2)
        for item in info["videos"]:
            (folder / item["filename"]).touch()
        with patch.object(maker, "ROOT", self.root), \
                patch.object(maker.tiktok_finder, "find_and_download", return_value=folder) as finder, \
                patch.object(maker.yt_maker, "make_video", return_value=Path("result.mp4")) as renderer:
            result = maker.make_short(" Scary Roblox Clips ")
        self.assertEqual(result, Path("result.mp4"))
        self.assertEqual(finder.call_args.args[0], "Scary Roblox Clips")
        self.assertEqual(renderer.call_args.args[0]["clip_count"], 2)
        self.assertEqual(renderer.call_args.args[0]["caption"], "Scary Roblox Clips")
        self.assertEqual([path.name for path in renderer.call_args.kwargs["clips"]], ["2.mp4", "1.mp4"])
        self.assertEqual(renderer.call_args.kwargs["clip_names"], ["AI title 2", "AI title 1"])
        self.assertRegex(renderer.call_args.kwargs["output"].name, r"^Scary_Roblox_Clips_[0-9a-f]{8}\.mp4$")

    def test_rejects_bad_metadata_and_unsafe_paths(self):
        folder, info = self.bundle(1)
        (folder / "1.mp4").touch()
        for item in (
            {"filename": "..\\outside.mp4", "title": "Title"},
            {"filename": "1.mp4", "title": ""},
            {"filename": "missing.mp4", "title": "Title"},
        ):
            info["videos"] = [item]
            (folder / "info.json").write_text(json.dumps(info), encoding="utf-8")
            with self.assertRaises(maker.yt_maker.MakerError):
                maker.load_finder_clips(folder, "Scary Roblox Clips", 1)

    def test_finder_failure_never_renders(self):
        self.configure(5)
        with patch.object(maker, "ROOT", self.root), \
                patch.object(maker.tiktok_finder, "find_and_download",
                             side_effect=maker.video_finder.FinderError("No clips")), \
                patch.object(maker.yt_maker, "make_video") as renderer:
            with self.assertRaisesRegex(maker.video_finder.FinderError, "No clips"):
                maker.make_short("Scary Roblox Clips")
        renderer.assert_not_called()
        self.assertFalse((self.root / "video_creation" / "output").exists())

    def test_five_finder_clips_render_40_second_mp4(self):
        self.configure(5)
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
                patch.object(maker.tiktok_finder, "find_and_download", return_value=folder):
            output = maker.make_short("Scary Roblox Clips")
        self.assertTrue(output.is_file())
        self.assertTrue(re.fullmatch(r"Scary_Roblox_Clips_[0-9a-f]{8}\.mp4", output.name))
        probe = subprocess.run([
            self.render_config["ffprobe"], "-v", "error",
            "-show_entries", "stream=codec_type,width,height:format=duration",
            "-of", "json", str(output),
        ], check=True, text=True, capture_output=True)
        data = json.loads(probe.stdout)
        self.assertAlmostEqual(float(data["format"]["duration"]), 40, delta=0.5)
        video = next(stream for stream in data["streams"] if stream["codec_type"] == "video")
        self.assertEqual((video["width"], video["height"]), (160, 240))
        self.assertTrue(any(stream["codec_type"] == "audio" for stream in data["streams"]))


if __name__ == "__main__":
    unittest.main()
