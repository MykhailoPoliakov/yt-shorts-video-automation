import argparse
import json
import logging
import math
import re
import shutil
import subprocess
import sys
import tempfile
import uuid
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

from PIL import Image, ImageChops, ImageColor, ImageDraw, ImageFont, ImageStat #type: ignore

if __package__:
    from . import commentary, rank_styles
else:  # Standalone script and installed yt-maker entry point.
    import commentary
    import rank_styles


ROOT = Path(__file__).resolve().parent
EXTENSIONS = {".mp4", ".mov", ".mkv", ".webm", ".avi", ".m4v"}
TEXT_STYLES = ("classic", "podium", "rush")
FORMATS = ("ranked", "quick", "story")
OPTIONS = {
    "normalize": "Balance loudness across clips.",
    "dynamic": "Animate the overlay and add an elapsed-time strip.",
    "mute_source": "Drop all audio from the input clips.",
    "narrate": "Read the commentary aloud using a local Windows voice.",
    "subtitles": "Burn timed commentary captions into the video.",
}


class MakerError(Exception):
    pass


def validate_options(config):
    if config.get("format", "ranked") not in FORMATS:
        raise MakerError(f"format must be one of: {', '.join(FORMATS)}.")
    for key in OPTIONS:
        if type(config.get(key, False)) is not bool:
            raise MakerError(f"{key} must be true or false.")
    workers = config.get("workers", 1)
    if type(workers) is not int or not 1 <= workers <= 4:
        raise MakerError("workers must be an integer between 1 and 4.")
    language = config.get("voice_language", "en-US")
    if not isinstance(language, str) or not re.fullmatch(r"[a-zA-Z]{2,3}-[a-zA-Z]{2}", language):
        raise MakerError("voice_language must be a language and region such as en-US.")


def load_config(path, *, text_style=None):
    with path.open(encoding="utf-8") as file:
        config = json.load(file)
    if not isinstance(config, dict):
        raise MakerError("The configuration must be a JSON object.")
    validate_options(config)
    if text_style is not None:
        config["text_style"] = text_style
    if config.get("text_style", "classic") not in TEXT_STYLES:
        raise MakerError(f"text_style must be one of: {', '.join(TEXT_STYLES)}.")
    for key in ("clip_count", "width", "height", "fps"):
        if type(config.get(key)) is not int:
            raise MakerError(f"{key} must be an integer.")
    if not 1 <= config["clip_count"] <= 10:
        raise MakerError("clip_count must be between 1 and 10.")
    if (config["width"] < 128 or config["height"] < 240
            or config["width"] % 2 or config["height"] % 2):
        raise MakerError("width and height must be even and at least 128 x 240.")
    if not 1 <= config["fps"] <= 60:
        raise MakerError("fps must be between 1 and 60.")
    if config.get("fit") not in ("crop", "contain"):
        raise MakerError("fit must be crop or contain.")
    if type(config.get("show_clip_names")) is not bool:
        raise MakerError("show_clip_names must be true or false.")
    for key in ("caption", "ffmpeg", "ffprobe", "video_codec"):
        if not isinstance(config.get(key), str) or not config[key].strip():
            raise MakerError(f"{key} must be a nonempty string.")
    for key in ("ffmpeg", "ffprobe"):
        bundled = ROOT / "tools" / f"{key}.exe"
        if config[key] == key and bundled.is_file():
            config[key] = str(bundled)
    theme = config.get("theme")
    if not isinstance(theme, dict) or not isinstance(theme.get("font"), str) or not theme["font"].strip():
        raise MakerError("theme.font must be a nonempty font name or path.")
    for key in ("title_colors", "rank_colors"):
        colors = theme.get(key)
        if not isinstance(colors, list) or not colors or not all(isinstance(color, str) for color in colors):
            raise MakerError(f"theme.{key} must be a nonempty list of colors.")
        for color in colors:
            try:
                ImageColor.getrgb(color)
            except ValueError as error:
                raise MakerError(f"Invalid color in theme.{key}: {color}") from error
    return config


def run(command, *, cwd=None, capture=False, binary=False, timeout=None):
    try:
        return subprocess.run(
            command, cwd=cwd, check=True, text=not binary, errors=None if binary else "replace",
            stdout=subprocess.PIPE if capture else subprocess.DEVNULL,
            stderr=subprocess.PIPE, timeout=timeout,
        )
    except subprocess.TimeoutExpired as error:
        raise MakerError(f"{Path(command[0]).name} timed out after {timeout} seconds.") from error
    except FileNotFoundError as error:
        raise MakerError(f"Executable not found: {command[0]}") from error
    except subprocess.CalledProcessError as error:
        message = error.stderr.decode(errors="replace") if binary else error.stderr
        raise MakerError(f"{Path(command[0]).name} failed:\n{message.strip()}") from error


def moment_score(config, clip):
    """Estimate sustained action using tiny 4 fps frames, not a single flash."""
    data = run([
        config["ffmpeg"], "-nostdin", "-v", "error", "-protocol_whitelist", "file",
        "-i", str(clip), "-t", "180",
        "-vf", "fps=4,scale=48:32,format=gray", "-an", "-f", "rawvideo", "pipe:1",
    ], capture=True, binary=True, timeout=180).stdout
    previous = None
    scores = []
    for offset in range(0, len(data), 48 * 32):
        frame = Image.frombytes("L", (48, 32), data[offset:offset + 48 * 32])
        if previous is not None:
            difference = ImageChops.difference(frame, previous)
            # Cap abrupt cuts and favour visible detail over fades to white.
            motion = min(45, ImageStat.Stat(difference).mean[0])
            scores.append(motion * min(1, ImageStat.Stat(frame).stddev[0] / 36))
        previous = frame
    if not scores:
        return 0, 0
    window = min(4, len(scores))
    best = max(range(len(scores) - window + 1), key=lambda i: sum(scores[i:i + window]))
    return sum(scores[best:best + window]) / window, (best + window / 2) / 4


def best_order(config, clips):
    scores = [moment_score(config, clip)[0] for clip in clips]
    return sorted(range(len(clips)), key=scores.__getitem__)


def find_clips(directory, count):
    clips = sorted(
        (path for path in directory.iterdir() if path.is_file() and path.suffix.lower() in EXTENSIONS),
        key=lambda path: path.name.casefold(),
    )
    if len(clips) < count:
        raise MakerError(f"Need {count} clips in {directory}; found {len(clips)}.")
    return clips[:count]


def clip_name(path):
    name = re.sub(r"^\d+[\s._-]*", "", path.stem)
    return name.replace("_", " ").strip() or path.stem


def wrap_title(draw, text, font, max_width):
    lines = []
    current = []
    for word in text.split():
        if draw.textlength(word, font=font) > max_width:
            return None
        proposed = current + [word]
        if current and draw.textlength(" ".join(proposed), font=font) > max_width:
            lines.append(current)
            current = [word]
        else:
            current = proposed
    if current:
        lines.append(current)
    return lines


def make_overlay(config, clips, playing, destination, clip_names=None):
    width, height = config["width"], config["height"]
    header = header_height(height)
    if config.get("text_style", "classic") != "classic" or config.get("format") == "story":
        names = clip_names if clip_names is not None else [clip_name(clip) for clip in clips]
        try:
            overlay = rank_styles.draw_overlay(config, header, names, playing)
        except (OSError, ValueError) as error:
            raise MakerError(f"Could not draw {config.get('text_style', 'classic')} text: {error}") from error
        overlay.save(destination)
        return
    image = Image.new("RGBA", (width, height))
    draw = ImageDraw.Draw(image)
    draw.rectangle((0, 0, width, header), fill="black")
    font_path = config["theme"]["font"]
    try:
        for size in range(round(header * 0.38), 9, -1):
            font = ImageFont.truetype(font_path, size)
            lines = wrap_title(draw, config["caption"], font, width * 0.94)
            if lines and len(lines) * size * 1.15 <= header * 0.9:
                break
        else:
            raise MakerError("The title is too long to fit. Shorten caption or increase the resolution.")
        rank_font = ImageFont.truetype(font_path, max(12, round(width * 0.07)))
        name_font = ImageFont.truetype(font_path, max(10, round(width * 0.043)))
    except OSError as error:
        raise MakerError(f"Could not load font {font_path!r}: {error}") from error
    colors = config["theme"]["title_colors"]
    top = (header - len(lines) * size * 1.15) / 2
    color_index = 0
    for line in lines:
        line_text = " ".join(line)
        x = (width - draw.textlength(line_text, font=font)) / 2
        for word in line:
            draw.text((x, top), word, font=font, fill=colors[color_index % len(colors)],
                      stroke_width=max(1, size // 40), stroke_fill="black")
            x += draw.textlength(word + " ", font=font)
            color_index += 1
        top += size * 1.15

    rank_colors = config["theme"]["rank_colors"]
    start_y = header + height * 0.14
    end_y = header + height * 0.48
    gap = (end_y - start_y) / max(1, len(clips) - 1)
    for rank in range(1, len(clips) + 1):
        y = start_y + (rank - 1) * gap
        x = width * 0.08
        number = f"{rank}."
        stroke = max(1, width // 270)
        draw.text((x, y), number, font=rank_font, fill=rank_colors[(rank - 1) % len(rank_colors)],
                  stroke_width=stroke, stroke_fill="black")
        clip_index = len(clips) - rank
        if config["show_clip_names"] and clip_index <= playing:
            name = clip_name(clips[clip_index]) if clip_names is None else clip_names[clip_index]
            name_x = x + draw.textlength(number, font=rank_font) + width * 0.012
            while name and draw.textlength(name, font=name_font) > width - name_x - width * 0.04:
                name = name[:-1]
            draw.text((name_x, y + width * 0.025), name, font=name_font, fill="white",
                      stroke_width=stroke, stroke_fill="black")
    image.save(destination)


def media_info(config, clip):
    result = run([
        config["ffprobe"], "-v", "error", "-protocol_whitelist", "file",
        "-show_entries", "stream=codec_type,duration:format=duration",
        "-of", "json", str(clip),
    ], capture=True, timeout=30)
    info = json.loads(result.stdout)
    streams = info.get("streams", [])
    video = next((s for s in streams if s["codec_type"] == "video"), None)
    if video is None:
        raise MakerError(f"No video stream in {clip.name}.")
    for source in (video, info.get("format", {})):
        try:
            duration = float(source.get("duration", 0))
        except (ValueError, TypeError):
            continue
        if math.isfinite(duration) and duration > 0:
            return duration, any(s["codec_type"] == "audio" for s in streams)
    raise MakerError(f"Unknown duration for {clip.name}.")


def header_height(height):
    # Keep both the header offset and the video area even for YUV 4:2:0.
    return 2 * round(height * 0.19 / 2)


def audio_filter(config, command, audio, track):
    source = audio and not config.get("mute_source")
    normalize = "loudnorm=I=-16:LRA=7:TP=-1.5," if config.get("normalize") else ""
    if not source and not track.audio:
        return "anullsrc=r=48000:cl=stereo[a]"
    if source and not track.audio:
        return f"[0:a:0]asetpts=PTS-STARTPTS,{normalize}aresample=48000,apad[a]"
    command += ["-f", "s16le", "-ar", "16000", "-ac", "1", "-i", str(track.audio)]
    voice = f"[2:a:0]atempo={track.speed:.6f},{normalize}aresample=48000"
    if not source:
        return voice + ",apad[a]"
    # Duck only while speaking. Ease the source back up over the next 300 ms.
    gain = f"volume='0.16+0.84*clip((t-{track.seconds:.4f})/0.3,0,1)':eval=frame"
    return (
        f"[0:a:0]asetpts=PTS-STARTPTS,{normalize}aresample=48000,{gain},apad[bg];"
        f"{voice}[voice];[bg][voice]amix=inputs=2:duration=first:normalize=0,"
        "alimiter=limit=0.93:level=0:latency=1[a]"
    )


def render_segment(config, clip, overlay, output, workdir, media, track):
    duration, audio = media
    width, height, fps = config["width"], config["height"], config["fps"]
    header = header_height(height)
    video_height = height - header
    aspect = "increase" if config["fit"] == "crop" else "decrease"
    scale = f"scale={width}:{video_height}:force_original_aspect_ratio={aspect}:force_divisible_by=2"
    if config["fit"] == "crop":
        scale += f",crop={width}:{video_height}"
    else:
        scale += f",pad={width}:{video_height}:(ow-iw)/2:(oh-ih)/2:black"
    # Animate graphics only. Never zoom into gameplay or remove source frames.
    x = "'-W*0.05*pow(max(0,1-t/0.2),3)'" if config.get("dynamic") else "0"
    filters = (
        f"[0:v:0]setpts=PTS-STARTPTS,fps={fps},{scale},setsar=1,"
        f"pad={width}:{height}:0:{header}:black[base];"
        f"[base][1:v:0]overlay=x={x}:y=0:shortest=1"
    )
    if config.get("dynamic"):
        strip = 2 * max(1, round(height / 480))
        accent = {"podium": "38E9FF", "rush": "FFE52A"}.get(config.get("text_style"), "50E5A4")
        filters += (
            f"[graphic];color=c=0x{accent}:s={width}x{strip}:r={fps}[strip];"
            f"[graphic][strip]overlay=x='W*(min(t/{duration:.6f},1)-1)':y={header-strip}:shortest=1"
        )
    if track.captions:
        filters += f",ass={track.captions.name}"
    filters += ",format=yuv420p[v];"
    command = [
        config["ffmpeg"], "-hide_banner", "-loglevel", "error", "-nostdin", "-n",
        "-protocol_whitelist", "file", "-i", str(clip),
        "-loop", "1", "-framerate", str(fps), "-i", str(overlay),
    ]
    filters += audio_filter(config, command, audio, track)
    if config.get("workers", 1) > 1:
        command += ["-filter_complex_threads", "2", "-threads:v", "2"]
    command += [
        "-filter_complex", filters, "-map", "[v]", "-map", "[a]",
        "-shortest", "-c:v", config["video_codec"], "-pix_fmt", "yuv420p",
        "-c:a", "aac", "-ar", "48000", "-ac", "2", str(output),
    ]
    run(command, cwd=workdir)


def make_video(config, *, clips=None, clip_names=None, output=None):
    validate_options(config)
    if clips is None:
        clips = find_clips(ROOT / "content", config["clip_count"])
    if len(clips) != config["clip_count"]:
        raise MakerError(f"Need exactly {config['clip_count']} clips; found {len(clips)}.")
    if clip_names is not None and (
        len(clip_names) != len(clips)
        or not all(isinstance(name, str) and name.strip() for name in clip_names)
    ):
        raise MakerError("Each clip must have a nonempty name.")
    clips = [Path(clip).resolve() for clip in clips]
    output = Path(output) if output is not None else ROOT / "output" / f"short-{uuid.uuid4().hex[:12]}.mp4"
    output_dir = output.parent.resolve()
    output_dir.mkdir(parents=True, exist_ok=True)
    if output.exists():
        raise MakerError(f"Output already exists: {output}")
    media = [media_info(config, clip) for clip in clips]
    durations = [item[0] for item in media]
    quick = config.get("format") == "quick"
    if quick and (len(clips) != 3 or not all(8 <= d <= 18 for d in durations) or sum(durations) < 25):
        raise MakerError("Quick needs 3 complete 8-18 second clips totaling at least 25 seconds.")
    with tempfile.TemporaryDirectory(prefix="render-", dir=output_dir) as temporary:
        workdir = Path(temporary)
        tracks = [commentary.Track()] * len(clips)
        if config.get("narrate") or config.get("subtitles"):
            lines = config.get("narration", clip_names if clip_names is not None else [clip_name(c) for c in clips])
            try:
                tracks = commentary.prepare(config, lines, durations, workdir)
            except ValueError as error:
                raise MakerError(str(error)) from error

        def render(index):
            clip = clips[index]
            logging.getLogger(__name__).info("Rendering clip %d: %s", index + 1, clip.name)
            overlay = workdir / f"overlay-{index}.png"
            segment = workdir / f"segment-{index}.mp4"
            make_overlay(config, clips, index, overlay, clip_names)
            render_segment(config, clip, overlay, segment, workdir, media[index], tracks[index])
            return segment

        workers = min(config.get("workers", 1), len(clips))
        if workers == 1:
            segments = [render(index) for index in range(len(clips))]
        else:
            # map returns results in input order even if the last clip finishes first.
            with ThreadPoolExecutor(max_workers=workers) as pool:
                segments = list(pool.map(render, range(len(clips))))
        listing = workdir / "segments.txt"
        listing.write_text("".join(f"file '{segment.name}'\n" for segment in segments), encoding="utf-8")
        rendered = workdir / "short.mp4"
        run([
            config["ffmpeg"], "-hide_banner", "-loglevel", "error", "-nostdin", "-n",
            "-f", "concat", "-safe", "1", "-i", str(listing), "-c", "copy",
            "-movflags", "+faststart", str(rendered),
        ], cwd=workdir)
        if quick and not 25 <= media_info(config, rendered)[0] <= 55:
            raise MakerError("Rendered Quick video must be between 25 and 55 seconds.")
        created = False
        try:
            with rendered.open("rb") as source, output.open("xb") as destination:
                created = True
                shutil.copyfileobj(source, destination)
        except OSError:
            if created:
                output.unlink()
            raise
    return output


def main():
    parser = argparse.ArgumentParser(description="Make a vertical video from local clips.")
    parser.add_argument("caption", nargs="?", help="Override the title in config.json.")
    parser.add_argument("--text-style", choices=TEXT_STYLES, help="Override the heading and ranking style.")
    parser.add_argument("--config", type=Path, default=ROOT / "config.json", help="Path to a JSON configuration.")
    parser.add_argument("--format", choices=FORMATS, help="Ranked, three-clip Quick or chronological Story.")
    parser.add_argument("--workers", type=int, choices=range(1, 5), help="Concurrent segment renders.")
    parser.add_argument("--smart-order", action="store_true", help="Rank by estimated sustained motion.")
    for option, description in OPTIONS.items():
        parser.add_argument("--" + option.replace("_", "-"), action="store_true", default=None, help=description)
    args = parser.parse_args()
    try:
        config = load_config(args.config, text_style=args.text_style)
        if args.caption is not None:
            if not args.caption.strip():
                raise MakerError("The title cannot be empty.")
            config["caption"] = args.caption
        for key in ("format", "workers", *OPTIONS):
            if getattr(args, key) is not None:
                config[key] = getattr(args, key)
        if config.get("format") == "quick":
            config["clip_count"] = 3
        clips = find_clips(ROOT / "content", config["clip_count"])
        if args.smart_order:
            if config.get("format") == "story":
                raise MakerError("Smart order would change story chronology.")
            order = best_order(config, clips)
            clips = [clips[i] for i in order]
            if "narration" in config:
                if not isinstance(config["narration"], list) or len(config["narration"]) != len(clips):
                    raise MakerError("narration must contain one line per clip.")
                config["narration"] = [config["narration"][i] for i in order]
        output = make_video(config, clips=clips)
    except (MakerError, OSError, json.JSONDecodeError) as error:
        print(f"Error: {error}", file=sys.stderr)
        return 1
    print(f"Created: {output}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
