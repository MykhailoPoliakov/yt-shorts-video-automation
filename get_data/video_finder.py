"""Settings and GPT access shared by the TikTok finder and the video maker."""
import json
import logging
import os
import sys
from pathlib import Path

if __package__:
    from . import astra, ledger
else:
    import astra
    import ledger

FinderError = ledger.FinderError
# Maker passes its key here. Do not pass it to ffmpeg or browser children.
MAKER_KEY = os.environ.pop("MAKER_OPENAI_KEY", "").strip()


ROOT = Path(__file__).resolve().parent
# The command line shares the file that Maker's Settings writes the key to.
ENV_FILE = ROOT.parent / "maker_app" / ".env"
MISSING_KEY = "Set OPENAI_API_KEY in maker_app\\.env or the environment; see README.md."


def get_api_key(name="OPENAI_API_KEY"):
    if name in os.environ:
        return os.environ[name].strip()
    if not ENV_FILE.exists():
        return ""
    key = None
    with ENV_FILE.open(encoding="utf-8-sig") as file:
        for line in file:
            line = line.strip()
            if not line or line.startswith("#"):
                continue
            variable, separator, value = line.partition("=")
            if variable.strip() != name:
                continue
            if not separator or key is not None:
                raise FinderError(f"Invalid or duplicate {name} in .env.")
            value = value.strip()
            if value.startswith(("'", '"')):
                if len(value) < 2 or value[-1] != value[0]:
                    raise FinderError("Unclosed quotation in .env.")
                value = value[1:-1]
            key = value.strip()
    return key or ""


def load_config(path):
    with path.open(encoding="utf-8-sig") as file:
        config = json.load(file)
    if not isinstance(config, dict):
        raise FinderError("Config must be a JSON object.")
    if not isinstance(config.get("theme"), str) or not config["theme"].strip():
        raise FinderError("theme must be a non-empty string.")
    for key, lower, upper in (
        ("clip_count", 1, 50),
        ("min_views", 0, 10**12),
        ("max_duration_seconds", 1, 180),
        ("min_clip_seconds", 1, 180),
        ("max_clip_seconds", 1, 180),
        ("max_clips_per_channel", 1, 50),
        ("max_ai_reviews", 1, 150),
    ):
        value = config.get(key)
        if type(value) is not int or not lower <= value <= upper:
            raise FinderError(f"{key} must be an integer between {lower} and {upper}.")
    if not config["min_clip_seconds"] <= config["max_clip_seconds"] <= config["max_duration_seconds"]:
        raise FinderError("Require min_clip_seconds <= max_clip_seconds <= max_duration_seconds.")
    for key, upper in (("min_video_seconds", 180), ("tiktok_search_limit", 100),
                       ("tiktok_max_clip_seconds", 180)):
        if key in config and (type(config[key]) is not int or not 1 <= config[key] <= upper):
            raise FinderError(f"{key} must be an integer between 1 and {upper}.")
    if "tiktok_max_clip_seconds" in config and config["tiktok_max_clip_seconds"] < config["min_clip_seconds"]:
        raise FinderError("tiktok_max_clip_seconds must be at least min_clip_seconds.")
    if "max_tiktok_scrolls" in config and (
        type(config["max_tiktok_scrolls"]) is not int or not 0 <= config["max_tiktok_scrolls"] <= 200
    ):
        raise FinderError("max_tiktok_scrolls must be an integer between 0 and 200.")
    ledger.validate_budget(config)
    if type(config.get("visual_dedup", True)) is not bool:
        raise FinderError("visual_dedup must be true or false.")
    return config


def ai_request(body, api_key):
    return astra.request(body, api_key)


def console_text(text):
    encoding = sys.stdout.encoding or "utf-8"
    return text.encode(encoding, errors="backslashreplace").decode(encoding)


class DebugFormatter(logging.Formatter):
    def format(self, record):
        text = console_text(super().format(record))
        # Root warnings are meant for the user, so they stay in Maker's short log.
        if record.name == "root" and record.levelno >= logging.WARNING:
            return text
        return "\n".join("[debug] " + line for line in text.splitlines())


def enable_debug_log():
    """Print debugging details, marking each line so Maker can hide it."""
    handler = logging.StreamHandler(sys.stdout)
    handler.setFormatter(DebugFormatter("%(module)s: %(message)s"))
    logging.basicConfig(level=logging.INFO, handlers=[handler])
    for package in ("get_data", "create_video"):
        logging.getLogger(package).setLevel(logging.DEBUG)
