import argparse
import json
import re
import shutil
import sys
import uuid
from pathlib import Path


ROOT = Path(__file__).resolve().parent

try:
    from video_finding import tiktok_finder, video_finder
    from video_creation import yt_maker
except ModuleNotFoundError as error:
    if error.name != "PIL":
        raise
    print("Error: Install dependencies with: py -m pip install -e video_creation", file=sys.stderr)
    sys.exit(1)


def load_finder_clips(folder, theme, count):
    with (folder / "info.json").open(encoding="utf-8") as file:
        info = json.load(file)
    if (not isinstance(info, dict) or info.get("search_title") != theme
            or not isinstance(info.get("videos"), list) or len(info["videos"]) != count):
        raise yt_maker.MakerError("Finder output does not match the requested theme and clip count.")
    clips = []
    titles = []
    seen = set()
    for item in info["videos"]:
        if not isinstance(item, dict):
            raise yt_maker.MakerError("Finder output contains invalid video information.")
        name, title = item.get("filename"), item.get("title")
        if (not isinstance(name, str) or "/" in name or "\\" in name or Path(name).name != name
                or Path(name).suffix.lower() != ".mp4"
                or not isinstance(title, str) or not title.strip() or name.casefold() in seen):
            raise yt_maker.MakerError("Finder output contains an invalid filename or title.")
        clip = folder / name
        if not clip.is_file() or clip.resolve().parent != folder.resolve():
            raise yt_maker.MakerError(f"Finder video is missing or outside its folder: {name}")
        clips.append(clip.resolve())
        titles.append(title.strip())
        seen.add(name.casefold())
    return list(reversed(clips)), list(reversed(titles))


def make_short(theme):
    theme = theme.strip()
    slug = re.sub(r"[^\w]+", "_", theme, flags=re.UNICODE).strip("_")[:100].rstrip("_")
    if not slug:
        raise yt_maker.MakerError("The theme must contain at least one letter or number.")
    finder_config = video_finder.load_config(ROOT / "video_finding" / "config.json")
    render_config = yt_maker.load_config(ROOT / "video_creation" / "config.json")
    count = finder_config["clip_count"]
    if count > 10:
        raise yt_maker.MakerError("The renderer supports at most 10 clips; reduce the finder clip_count.")
    render_config["clip_count"] = count
    render_config["caption"] = theme
    for key in ("ffmpeg", "ffprobe"):
        if not shutil.which(render_config[key]):
            raise yt_maker.MakerError(f"Executable not found: {render_config[key]}")
    folder = tiktok_finder.find_and_download(
        theme, finder_config, ffmpeg=render_config["ffmpeg"], ffprobe=render_config["ffprobe"],
    )
    clips, titles = load_finder_clips(folder, theme, count)
    output = ROOT / "video_creation" / "output" / f"{slug}_{uuid.uuid4().hex[:8]}.mp4"
    return yt_maker.make_video(render_config, clips=clips, clip_names=titles, output=output)


def main(argv=None):
    parser = argparse.ArgumentParser(description="Find TikTok clips and make a ranked video.")
    parser.add_argument("theme", help="Theme to search and show on the video.")
    args = parser.parse_args(argv)
    try:
        output = make_short(args.theme)
    except (video_finder.FinderError, yt_maker.MakerError, OSError, json.JSONDecodeError, EOFError) as error:
        print(f"Error: {error}", file=sys.stderr)
        return 1
    print(f"Created: {output}")
    print("Review the clips and obtain permission before publishing.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
