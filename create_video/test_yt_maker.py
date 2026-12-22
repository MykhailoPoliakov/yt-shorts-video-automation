import json
import math
import os
import subprocess
import tempfile
import unittest
import wave
from array import array
from pathlib import Path
from unittest.mock import MagicMock, patch

import yt_maker


ROOT = Path(__file__).resolve().parent
FFMPEG = os.environ.get("TEST_FFMPEG", "ffmpeg")
FFPROBE = os.environ.get("TEST_FFPROBE", "ffprobe")
CODEC = os.environ.get("TEST_VIDEO_CODEC", "libx264")


class MakerTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(dir=ROOT)
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        (self.root / "content").mkdir()
        self.config = yt_maker.load_config(ROOT / "config.json")
        self.config.update({
            "clip_count": 2,
            "width": 320, "height": 568, "fps": 15,
            "ffmpeg": FFMPEG, "ffprobe": FFPROBE, "video_codec": CODEC,
        })

    def test_requires_enough_clips(self):
        (self.root / "content" / "01-one.mp4").touch()
        with self.assertRaisesRegex(yt_maker.MakerError, "Need 2 clips"):
            yt_maker.find_clips(self.root / "content", 2)

    def test_rejects_bad_config(self):
        self.config["width"] = 319
        path = self.root / "config.json"
        path.write_text(json.dumps(self.config), encoding="utf-8")
        with self.assertRaisesRegex(yt_maker.MakerError, "even"):
            yt_maker.load_config(path)

    def test_prefers_bundled_tools_but_preserves_explicit_paths(self):
        tools = self.root / "tools"
        tools.mkdir()
        (tools / "ffmpeg.exe").touch()
        self.config["ffmpeg"] = "ffmpeg"
        self.config["ffprobe"] = "custom-probe"
        path = self.root / "config.json"
        path.write_text(json.dumps(self.config), encoding="utf-8")
        with patch.object(yt_maker, "ROOT", self.root):
            config = yt_maker.load_config(path)
        self.assertEqual(config["ffmpeg"], str(tools / "ffmpeg.exe"))
        self.assertEqual(config["ffprobe"], "custom-probe")

    def test_overlay_uses_supplied_ai_titles(self):
        draws = []
        draw_factory = yt_maker.ImageDraw.Draw

        def capture_draw(image):
            draw = MagicMock(wraps=draw_factory(image))
            draws.append(draw)
            return draw

        with patch.object(yt_maker.ImageDraw, "Draw", side_effect=capture_draw):
            yt_maker.make_overlay(self.config, [Path("1.mp4"), Path("2.mp4")], 1,
                                  self.root / "overlay.png", ["Hallway", "Monster"])
        rendered_text = [call.args[1] for call in draws[0].text.call_args_list]
        self.assertIn("Hallway", rendered_text)
        self.assertIn("Monster", rendered_text)

    def test_text_style_defaults_to_classic_and_can_be_overridden(self):
        path = self.root / "config.json"
        self.config.pop("text_style", None)
        path.write_text(json.dumps(self.config), encoding="utf-8")
        legacy = yt_maker.load_config(path)
        classic = yt_maker.load_config(path, text_style="classic")
        clips = [Path("1-One.mp4"), Path("2-Two.mp4")]
        for config, name in ((legacy, "legacy"), (classic, "classic")):
            yt_maker.make_overlay(config, clips, 1, self.root / f"{name}.png")
        self.assertEqual((self.root / "legacy.png").read_bytes(), (self.root / "classic.png").read_bytes())
        path.write_text(json.dumps(dict(self.config, text_style="podium")), encoding="utf-8")
        self.assertEqual(yt_maker.load_config(path, text_style="rush")["text_style"], "rush")
        self.assertEqual(yt_maker.load_config(path)["text_style"], "podium")
        path.write_text(json.dumps(dict(self.config, text_style="unknown")), encoding="utf-8")
        with self.assertRaisesRegex(yt_maker.MakerError, "text_style"):
            yt_maker.load_config(path)

    def test_text_styles_reveal_only_played_clips_and_respect_hidden_names(self):
        clips = [Path("1-One.mp4"), Path("2-Two.mp4")]
        output = self.root / "overlay.png"

        def overlay(playing, names=None):
            yt_maker.make_overlay(self.config, clips, playing, output, names)
            with yt_maker.Image.open(output) as image:
                self.assertEqual(image.size, (320, 568))
                self.assertEqual(image.getpixel((310, 300))[3], 0)
                return image.tobytes()

        styles = set()
        for style in yt_maker.TEXT_STYLES:
            with self.subTest(style=style):
                self.config.update(text_style=style, show_clip_names=True)
                first = overlay(0)
                styles.add(first)
                self.assertEqual(first, overlay(0, ["One", "Still hidden"]))
                self.assertNotEqual(first, overlay(0, ["Changed", "Two"]))
                self.assertNotEqual(overlay(1), overlay(1, ["One", "New winner"]))
                self.assertNotEqual(overlay(1), overlay(1, ["Old label", "Two"]))
                self.config["show_clip_names"] = False
                self.assertEqual(overlay(1), overlay(1, ["Other", "Names"]))
                if style != "classic":
                    self.assertNotEqual(overlay(0), overlay(1))  # current rank still advances
        self.assertEqual(len(styles), len(yt_maker.TEXT_STYLES))

    def test_new_styles_fit_ten_places_and_long_labels(self):
        clips = [Path(f"{i}.mp4") for i in range(10)]
        for style in ("podium", "rush"):
            with self.subTest(style=style):
                self.config.update(text_style=style, clip_count=10, width=128, height=240)
                path = self.root / "ten.png"
                yt_maker.make_overlay(self.config, clips, 9, path, ["Long label " * 12] * 10)
                with yt_maker.Image.open(path) as image:
                    ranks = image.getchannel("A").crop((0, 60, 128, 200))
                    self.assertLess(ranks.getbbox()[2], 110)

    def test_renders_order_audio_dimensions_and_duration(self):
        first = self.root / "content" / "01-First.mp4"
        second = self.root / "content" / "02-Second.mp4"
        subprocess.run([
            FFMPEG, "-hide_banner", "-loglevel", "error", "-f", "lavfi",
            "-i", "color=c=red:s=320x240:r=15:d=2,drawbox=x=80:y=0:w=160:h=240:color=blue:t=fill",
            "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=2",
            "-c:v", CODEC, "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest", str(first),
        ], check=True, capture_output=True)
        subprocess.run([
            FFMPEG, "-hide_banner", "-loglevel", "error", "-f", "lavfi",
            "-i", "color=c=blue:s=320x240:r=15:d=1.2",
            "-c:v", CODEC, "-pix_fmt", "yuv420p", str(second),
        ], check=True, capture_output=True)
        with patch.object(yt_maker, "ROOT", self.root):
            output = yt_maker.make_video(self.config)
        probe = subprocess.run([
            FFPROBE, "-v", "error", "-show_entries",
            "stream=codec_type,width,height:format=duration", "-of", "json", str(output),
        ], check=True, capture_output=True, text=True)
        info = json.loads(probe.stdout)
        video = next(stream for stream in info["streams"] if stream["codec_type"] == "video")
        self.assertEqual((video["width"], video["height"]), (320, 568))
        self.assertTrue(any(stream["codec_type"] == "audio" for stream in info["streams"]))
        self.assertAlmostEqual(float(info["format"]["duration"]), 3.2, delta=0.25)

        for timestamp, expected_color in ((1.7, "red"), (2.5, "blue")):
            frame = self.root / f"{expected_color}.png"
            subprocess.run([
                FFMPEG, "-hide_banner", "-loglevel", "error", "-ss", str(timestamp),
                "-i", str(output), "-frames:v", "1", str(frame),
            ], check=True, capture_output=True)
            with yt_maker.Image.open(frame) as image:
                red, _, blue = image.convert("RGB").getpixel((250, 300))
                self.assertGreater(red, blue) if expected_color == "red" else self.assertGreater(blue, red)
                if expected_color == "red":
                    for x in (4, 315):
                        red, _, blue = image.convert("RGB").getpixel((x, 440))
                        self.assertGreater(red, blue)
                    red, _, blue = image.convert("RGB").getpixel((160, 440))
                    self.assertGreater(blue, red)

        samples = []
        for timestamp in (0.3, 2.5):
            audio = self.root / f"audio-{timestamp}.wav"
            subprocess.run([
                FFMPEG, "-hide_banner", "-loglevel", "error", "-ss", str(timestamp),
                "-i", str(output), "-t", "0.2", "-ac", "1", "-c:a", "pcm_s16le", str(audio),
            ], check=True, capture_output=True)
            with wave.open(str(audio), "rb") as wav:
                pcm = array("h", wav.readframes(wav.getnframes()))
                samples.append(math.sqrt(sum(sample * sample for sample in pcm) / len(pcm)))
        self.assertGreater(samples[0], 100)
        self.assertLess(samples[1], 10)


if __name__ == "__main__":
    unittest.main()
