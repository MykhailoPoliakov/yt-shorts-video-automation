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

    def test_story_displays_only_the_current_chapter(self):
        labels = ["Jump", "Landing"]
        clips = [Path(f"{i}.mp4") for i in range(2)]
        for style in yt_maker.TEXT_STYLES:
            config = dict(self.config, format="story", text_style=style)
            path = self.root / "story.png"
            yt_maker.make_overlay(config, clips, 1, path, labels)
            chapter = path.read_bytes()
            yt_maker.make_overlay(config, clips, 1, path, ["Hidden", "Landing"])
            self.assertEqual(chapter, path.read_bytes())
            yt_maker.make_overlay(config, clips, 0, path, labels)
            self.assertNotEqual(chapter, path.read_bytes())
            with yt_maker.Image.open(path) as image:
                # The story format leaves the entire action area free of rankings.
                self.assertIsNone(image.getchannel("A").crop((0, 120, 320, 568)).getbbox())

    def test_bad_options_and_malformed_script_fail_before_encoding(self):
        for key, value in [("workers", True), ("workers", 5), ("normalize", 1), ("format", "other"),
                           ("mute_source", "false"), ("voice_language", "en-US\n")]:
            with self.subTest(key=key, value=value), self.assertRaisesRegex(yt_maker.MakerError, key):
                yt_maker.make_video(dict(self.config, **{key: value}))
        with patch.object(yt_maker, "media_info", return_value=(8, True)), \
                patch.object(yt_maker, "render_segment") as encode:
            with self.assertRaisesRegex(yt_maker.MakerError, "narration"):
                yt_maker.make_video(dict(self.config, subtitles=True, narration=["Only one"]),
                                    clips=["one.mp4", "two.mp4"], output=self.root / "bad.mp4")
            with self.assertRaisesRegex(yt_maker.MakerError, "Quick"):
                yt_maker.make_video(dict(self.config, format="quick", clip_count=3),
                                    clips=["1.mp4", "2.mp4", "3.mp4"], output=self.root / "bad.mp4")
            encode.assert_not_called()
        self.assertFalse((self.root / "bad.mp4").exists())
        self.assertEqual(list(self.root.glob("render-*")), [])

    def test_voice_timings_caption_sanitizing_and_overlong_speech(self):
        def fake_voice(lines, language, workdir):
            (workdir / "voice-0.pcm").write_bytes(b"\0" * (32000 * 6))
            (workdir / "marks-0.json").write_text('[{"position": 24, "seconds": 2.4}]', encoding="ascii")

        config = dict(self.config, narrate=True, subtitles=True)
        line = r"One two three four five {\pos(0,0)}"
        with patch.object(yt_maker.commentary, "_synthesize", side_effect=fake_voice):
            track, = yt_maker.commentary.prepare(config, [line], [8], self.root)
            text = track.captions.read_text(encoding="utf-8")
            self.assertNotIn(r"\pos", text)
            self.assertIn("0:00:02.40", text)
            self.assertIn("0:00:06.00", text)
            with self.assertRaisesRegex(ValueError, "Shorten narration"):
                yt_maker.commentary.prepare(config, [line], [2], self.root)

    def _sample(self, name, source, seconds=9):
        path = self.root / "content" / name
        subprocess.run([
            FFMPEG, "-hide_banner", "-loglevel", "error", "-f", "lavfi",
            "-i", f"{source}:s=240x240:r=15:d={seconds}", "-f", "lavfi", "-i",
            f"sine=frequency=440:sample_rate=48000:duration={seconds}",
            "-c:v", CODEC, "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest", str(path),
        ], check=True, capture_output=True)
        return path

    def _sample_level(self, path, timestamp):
        pcm = subprocess.run([
            FFMPEG, "-nostdin", "-v", "error", "-ss", str(timestamp), "-i", str(path),
            "-t", "0.5", "-ac", "1", "-f", "s16le", "pipe:1",
        ], check=True, capture_output=True).stdout
        samples = array("h", pcm)
        return math.sqrt(sum(x * x for x in samples) / len(samples))

    def test_parallel_quick_silent_captions_motion_order_and_duration(self):
        moving = self._sample("01-Moving.mp4", "testsrc2=duration=9")
        red = self._sample("02-Red.mp4", "color=c=red")
        blue = self._sample("03-Blue.mp4", "color=c=blue")
        clips = [moving, red, blue]
        self.assertEqual(yt_maker.best_order(self.config, clips), [1, 2, 0])
        config = dict(self.config, format="quick", clip_count=3, workers=3, mute_source=True, dynamic=True,
                      subtitles=True, narration=["Only the action", "A red screen", "A blue screen"])
        output = yt_maker.make_video(config, clips=clips, output=self.root / "quick.mp4")
        self.assertAlmostEqual(yt_maker.media_info(config, output)[0], 27, delta=.25)
        self.assertLess(self._sample_level(output, 3), 5)
        for seconds, channel in [(11, 0), (20, 2)]:
            frame = self.root / f"{seconds}.png"
            yt_maker.run([FFMPEG, "-v", "error", "-ss", str(seconds), "-i", str(output),
                          "-frames:v", "1", str(frame)])
            with yt_maker.Image.open(frame) as image:
                self.assertGreater(image.getpixel((250, 300))[channel], 200)
                self.assertGreater(image.getpixel((10, yt_maker.header_height(568) - 1))[1], 120)
                self.assertLess(image.getpixel((300, yt_maker.header_height(568) - 1))[1], 70)
                # White commentary glyphs below the rank list.
                self.assertGreater(image.crop((25, 420, 290, 480)).getextrema()[1][1], 200)
        self.assertFalse(list(self.root.glob("render-*")))

    @unittest.skipUnless(os.environ.get("TEST_VOICE_LANGUAGE"), "Set TEST_VOICE_LANGUAGE for Windows TTS.")
    def test_local_voice_and_normalization_on_muted_and_mixed_audio(self):
        clip = self._sample("01-Scene.mp4", "color=c=yellow", 6)
        for muted in (False, True):
            config = dict(self.config, format="story", clip_count=1, normalize=True, mute_source=muted,
                          voice_language=os.environ["TEST_VOICE_LANGUAGE"], narrate=True, subtitles=True,
                          narration=["The jump worked!"])
            output = yt_maker.make_video(config, clips=[clip], output=self.root / f"voice-{muted}.mp4")
            self.assertAlmostEqual(yt_maker.media_info(config, output)[0], 6, delta=.15)
            self.assertGreater(self._sample_level(output, .2), 100)
            tail = self._sample_level(output, 5)
            if muted:
                self.assertLess(tail, 5)
            else:
                self.assertGreater(tail, 1000)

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
