"""Refresh the embedded style samples with the real renderer, without footage or API calls."""

import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parents[2]))
from generators.yt_shorts_top_five import yt_maker


if __name__ == "__main__":
    config = yt_maker.load_config(yt_maker.ROOT / "config.json")
    config.update(width=432, height=768, caption="Wild Roblox Escapes", show_clip_names=True)
    clips = [Path(name + ".mp4") for name in ("Close Call", "Wrong Door", "Lucky Jump", "Fast Exit", "Last Second")]
    for style in yt_maker.TEXT_STYLES:
        yt_maker.make_overlay(dict(config, text_style=style), clips, 2, HERE / f"{style}.png")
