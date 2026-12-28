"""Video file helpers shared by the downloaders and generators."""
import hashlib
import json
import subprocess

from shared.ledger import FinderError


def fingerprint(path):
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def video_duration(path, ffprobe):
    try:
        result = subprocess.run(
            [ffprobe, "-v", "error", "-protocol_whitelist", "file", "-f", "mov", "-show_entries", "format=duration",
             "-of", "json", str(path)],
            capture_output=True, text=True, encoding="utf-8", errors="replace", check=True,
        )
    except FileNotFoundError as error:
        raise FinderError("ffprobe not found. Install FFmpeg and add it to PATH.") from error
    except subprocess.CalledProcessError as error:
        raise FinderError(f"Could not inspect video {path}: {error.stderr.strip()}") from error
    try:
        duration = float(json.loads(result.stdout)["format"]["duration"])
    except (ValueError, KeyError, TypeError) as error:
        raise FinderError(f"ffprobe returned an invalid duration for {path}.") from error
    if not 0 < duration < float("inf"):
        raise FinderError(f"ffprobe returned an invalid duration for {path}.")
    return duration
