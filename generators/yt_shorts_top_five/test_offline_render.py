"""Exercise the actual CLI, ledger, encoders and bundle format without network access."""

import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

from PIL import Image


ROOT = Path(__file__).resolve().parents[2]
FFMPEG = os.getenv("TEST_FFMPEG", "ffmpeg")
FFPROBE = os.getenv("TEST_FFPROBE", "ffprobe")
VOICE = os.getenv("TEST_VOICE_LANGUAGE")


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8"))


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


@unittest.skipUnless(shutil.which(FFMPEG) and shutil.which(FFPROBE), "Requires FFmpeg and ffprobe.")
class OfflineRender(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory(prefix="maker offline ")
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.create = self.root / "generators" / "yt_shorts_top_five"
        self.tiktok = self.root / "downloaders" / "tiktok"
        # Stage source code only: no user inputs, outputs, keys, ledger or browser state.
        for component in ("shared", "downloaders", "downloaders/tiktok", "generators",
                          "generators/yt_shorts_top_five"):
            target = self.root / component
            target.mkdir(exist_ok=True)
            for path in (ROOT / component).glob("*.py"):
                if not path.name.startswith("test_"):
                    shutil.copyfile(path, target / path.name)
        for component in (self.create, self.tiktok):
            settings = read_json(ROOT / component.relative_to(self.root) / "config.json")
            if component == self.create:
                settings.update(width=320, height=568, fps=15, ffmpeg=FFMPEG, ffprobe=FFPROBE,
                                voice_language=VOICE or "en-US", video_codec=os.getenv("TEST_VIDEO_CODEC", "libx264"))
                if os.name != "nt":
                    settings["theme"]["font"] = "DejaVuSans-Bold.ttf"
            else:
                # Zero external calls permitted, even if a real API key is configured elsewhere.
                settings.update(clip_count=5, min_video_seconds=60, daily_ai_calls=0,
                                estimated_usd_per_call=0.01, daily_budget_usd=1)
            (component / "config.json").write_text(json.dumps(settings), encoding="utf-8")
        self.env = {key: value for key, value in os.environ.items()
                    if key.upper() not in ("OPENAI_API_KEY", "MAKER_OPENAI_KEY")}

    def _invoke(self, *args, expected=0):
        result = subprocess.run([sys.executable, "-I", "-X", "utf8", str(self.create / "maker.py"), *args],
                                cwd=self.root, env=self.env, capture_output=True, timeout=180,
                                encoding="utf-8", errors="replace")
        self.assertEqual(result.returncode, expected, result.stdout + result.stderr)
        return result.stdout + result.stderr

    def _recordings(self, folder, count, seconds):
        folder.mkdir()
        recordings = {}
        for i, label in enumerate(["Jump", "Landing", "Detour", "Turn", "Finish"][:count]):
            path = folder / f"{i+1:02d}-{label}.mp4"
            source = "testsrc2" if i == 0 else f"color=c={['', 'red', 'blue', 'green', 'yellow'][i]}"
            source += ("=" if i == 0 else ":") + f"s=240x240:r=15:d={seconds}"
            args = [FFMPEG, "-nostdin", "-v", "error", "-f", "lavfi", "-i", source]
            if i != 1:
                args += ["-f", "lavfi", "-i", f"sine=frequency={330 + i * 50}:duration={seconds}"]
            subprocess.run([*args, "-pix_fmt", "yuv420p", "-c:v", os.getenv("TEST_VIDEO_CODEC", "libx264"),
                            "-c:a", "aac", str(path)], check=True, timeout=30)
            recordings[path.name] = digest(path)
        return recordings

    def test_render_and_recover_all_formats(self):
        for number, (mode, style) in enumerate([("ranked", "classic"), ("quick", "rush"), ("story", "podium")], 1):
            with self.subTest(mode=mode):
                folder = self.root / f"{mode} recordings"
                count, seconds = {"ranked": (5, 12), "quick": (3, 12), "story": (3, 9)}[mode]
                originals = self._recordings(folder, count, seconds)
                channel, plan = "UC" + str(number) * 22, str(number) * 32
                args = ["--offline", "--from-folder", str(folder), "--channel-id", channel, "--plan-id", plan,
                        "--format", mode, "--text-style", style, "--workers", "3", "--normalize", "--dynamic",
                        "--subtitles", f"Testing {mode} clips"]
                if VOICE:
                    args += ["--narrate"]
                if mode == "quick":
                    args += ["--smart-order", "--mute-source"]
                result = self._invoke(*args)
                self.assertIn("Completed: 1/1", result)
                outputs = list((self.create / "output").glob("*/metadata.json"))
                self.assertEqual(len(outputs), number)
                manifest, = [p for p in outputs if read_json(p)["plan_id"] == plan]
                meta = read_json(manifest)
                folder_out = manifest.parent
                video = folder_out / meta["video_file"]
                self.assertEqual(meta["channel_id"], channel)
                self.assertEqual(meta["text_style"], style)
                self.assertEqual(meta["format"], mode)
                self.assertEqual(meta["narrate"], bool(VOICE))
                self.assertTrue(meta["offline"] and meta["normalize"] and meta["dynamic"] and meta["subtitles"])
                self.assertEqual(meta["smart_order"], mode == "quick")
                self.assertEqual(meta["mute_source"], mode == "quick")
                self.assertEqual(meta["video_sha256"], digest(video))
                self.assertAlmostEqual(meta["duration_seconds"], count * seconds, delta=.5)
                self.assertEqual(meta["usage"]["ai_calls"], 0)
                self.assertEqual(meta["usage"]["cost_usd"], 0)
                self.assertEqual({s["filename"]: s["sha256"] for s in meta["sources"]}, originals)
                self.assertTrue(all(s["rights"] == "unverified" for s in meta["sources"]))
                self.assertEqual(meta["narration"], [s["title"] for s in meta["sources"]])
                self.assertEqual(meta["sources"][-1 if mode == "quick" else 0]["title"], "Jump")
                self.assertIn(meta["title"], (folder_out / "metadata.txt").read_text(encoding="utf-8"))
                with Image.open(folder_out / meta["thumbnail_file"]) as frame:
                    self.assertEqual(frame.size, (320, 568))
                    frame.verify()
                probe = subprocess.run([FFPROBE, "-v", "error", "-show_entries",
                                        "stream=codec_type,width,height:format=duration", "-of", "json", str(video)],
                                       check=True, capture_output=True, timeout=15)
                info = json.loads(probe.stdout)
                self.assertEqual([s["codec_type"] for s in info["streams"]], ["video", "audio"])
                self.assertAlmostEqual(float(info["format"]["duration"]), meta["duration_seconds"], delta=.2)
                self.assertEqual({p.name: digest(p) for p in folder.glob("*.mp4")}, originals)
                # A restarted process honours the slot, never making or replacing a second copy.
                self.assertIn("already exists", self._invoke(*args, expected=1))
                self.assertEqual(digest(video), meta["video_sha256"])
                self.assertEqual(len(list((self.create / "output").iterdir())), number)
        usage = read_json(self.root / ".maker" / "usage.json")
        self.assertEqual(usage["ai_calls"], 0)
        self.assertEqual(usage["completed"], 3)


if __name__ == "__main__":
    unittest.main()
