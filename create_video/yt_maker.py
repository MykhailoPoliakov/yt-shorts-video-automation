import argparse
import json
import logging
import re
import shutil
import subprocess
import sys
import tempfile
import uuid
from pathlib import Path

from PIL import Image, ImageColor, ImageDraw, ImageFont #type: ignore

if __package__:
    from . import rank_styles
else:  # Standalone script and installed yt-maker entry point.
    import rank_styles


ROOT = Path(__file__).resolve().parent
EXTENSIONS = {".mp4", ".mov", ".mkv", ".webm", ".avi", ".m4v"}
TEXT_STYLES = ("classic", "podium", "rush")


class MakerError(Exception):
    pass


def load_config(path, *, text_style=None):
    with path.open(encoding="utf-8") as file:
        config = json.load(file)
    if not isinstance(config, dict):
        raise MakerError("The configuration must be a JSON object.")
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


def run(command, *, cwd=None, capture=False):
    try:
        return subprocess.run(
            command, cwd=cwd, check=True, text=True,
            stdout=subprocess.PIPE if capture else subprocess.DEVNULL,
            stderr=subprocess.PIPE,
        )
    except FileNotFoundError as error:
        raise MakerError(f"Executable not found: {command[0]}") from error
    except subprocess.CalledProcessError as error:
        raise MakerError(f"{Path(command[0]).name} failed:\n{error.stderr.strip()}") from error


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
    if config.get("text_style", "classic") != "classic":
        names = clip_names if clip_names is not None else [clip_name(clip) for clip in clips]
        try:
            overlay = rank_styles.draw_overlay(config, header, names, playing)
        except (OSError, ValueError) as error:
            raise MakerError(f"Could not draw {config['text_style']} text: {error}") from error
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


def has_audio(config, clip):
    result = run([
        config["ffprobe"], "-v", "error", "-select_streams", "a:0",
        "-show_entries", "stream=index", "-of", "json", str(clip),
    ], capture=True)
    return bool(json.loads(result.stdout).get("streams"))


def header_height(height):
    # Keep both the header offset and the video area even for YUV 4:2:0.
    return 2 * round(height * 0.19 / 2)


def render_segment(config, clip, overlay, output, workdir):
    width, height, fps = config["width"], config["height"], config["fps"]
    header = header_height(height)
    video_height = height - header
    aspect = "increase" if config["fit"] == "crop" else "decrease"
    scale = f"scale={width}:{video_height}:force_original_aspect_ratio={aspect}:force_divisible_by=2"
    if config["fit"] == "crop":
        scale += f",crop={width}:{video_height}"
    else:
        scale += f",pad={width}:{video_height}:(ow-iw)/2:(oh-ih)/2:black"
    filters = (
        f"[0:v:0]setpts=PTS-STARTPTS,fps={fps},{scale},setsar=1,"
        f"pad={width}:{height}:0:{header}:black[base];"
        "[base][1:v:0]overlay=0:0:shortest=1,format=yuv420p[v];"
    )
    audio = has_audio(config, clip)
    command = [
        config["ffmpeg"], "-hide_banner", "-loglevel", "error", "-nostdin", "-n",
        "-i", str(clip), "-loop", "1", "-framerate", str(fps), "-i", str(overlay),
    ]
    if not audio:
        logging.getLogger(__name__).info("Using silence for %s", clip.name)
        command += ["-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo"]
    audio_input = "0:a:0" if audio else "2:a:0"
    filters += f"[{audio_input}]asetpts=PTS-STARTPTS,aresample=48000,apad[a]"
    command += [
        "-filter_complex", filters, "-map", "[v]", "-map", "[a]",
        "-shortest", "-c:v", config["video_codec"], "-pix_fmt", "yuv420p",
        "-c:a", "aac", "-ar", "48000", "-ac", "2", str(output),
    ]
    run(command, cwd=workdir)


def make_video(config, *, clips=None, clip_names=None, output=None):
    if clips is None:
        clips = find_clips(ROOT / "content", config["clip_count"])
    if len(clips) != config["clip_count"]:
        raise MakerError(f"Need exactly {config['clip_count']} clips; found {len(clips)}.")
    if clip_names is not None and (
        len(clip_names) != len(clips)
        or not all(isinstance(name, str) and name.strip() for name in clip_names)
    ):
        raise MakerError("Each clip must have a nonempty name.")
    output = Path(output) if output is not None else ROOT / "output" / f"short-{uuid.uuid4().hex[:12]}.mp4"
    output_dir = output.parent
    output_dir.mkdir(parents=True, exist_ok=True)
    if output.exists():
        raise MakerError(f"Output already exists: {output}")
    with tempfile.TemporaryDirectory(prefix="render-", dir=output_dir) as temporary:
        workdir = Path(temporary)
        segments = []
        for index, clip in enumerate(clips):
            logging.getLogger(__name__).info("Rendering rank %d: %s", len(clips) - index, clip.name)
            overlay = workdir / f"overlay-{index}.png"
            segment = workdir / f"segment-{index}.mp4"
            make_overlay(config, clips, index, overlay, clip_names)
            render_segment(config, clip, overlay, segment, workdir)
            segments.append(segment)
        listing = workdir / "segments.txt"
        listing.write_text("".join(f"file '{segment.name}'\n" for segment in segments), encoding="utf-8")
        rendered = workdir / "short.mp4"
        run([
            config["ffmpeg"], "-hide_banner", "-loglevel", "error", "-nostdin", "-n",
            "-f", "concat", "-safe", "1", "-i", str(listing), "-c", "copy",
            "-movflags", "+faststart", str(rendered),
        ], cwd=workdir)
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
    parser = argparse.ArgumentParser(description="Make a ranked video from local clips.")
    parser.add_argument("caption", nargs="?", help="Override the title in config.json.")
    parser.add_argument("--text-style", choices=TEXT_STYLES, help="Override the heading and ranking style.")
    parser.add_argument("--config", type=Path, default=ROOT / "config.json", help="Path to a JSON configuration.")
    args = parser.parse_args()
    try:
        config = load_config(args.config, text_style=args.text_style)
        if args.caption is not None:
            if not args.caption.strip():
                raise MakerError("The title cannot be empty.")
            config["caption"] = args.caption
        output = make_video(config)
    except (MakerError, OSError, json.JSONDecodeError) as error:
        print(f"Error: {error}", file=sys.stderr)
        return 1
    print(f"Created: {output}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
