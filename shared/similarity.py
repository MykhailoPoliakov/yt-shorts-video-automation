"""Coarse visual matching for complete re-encoded clips, not cropped segments."""
import logging
import subprocess


def visual_key(path, duration, ffmpeg):
    """Five evenly spaced 64-bit gradient hashes and mean luminances."""
    try:
        result = subprocess.run(
            [ffmpeg, "-nostdin", "-v", "error", "-protocol_whitelist", "file",
             "-f", "mov", "-i", str(path), "-map", "0:v:0",
             "-vf", f"fps={5 / duration:.9f},scale=9:8:flags=area,format=gray",
             "-frames:v", "5", "-f", "rawvideo", "pipe:1"],
            capture_output=True, check=True, timeout=30)
    except (subprocess.SubprocessError, OSError):
        logging.getLogger(__name__).info("No visual fingerprint for %s", path.name)
        return None
    data = result.stdout
    if len(data) != 360:
        return None
    samples = []
    for offset in range(0, 360, 72):
        frame = data[offset:offset + 72]
        bits = 0
        for i in range(72):
            if i % 9 != 8:
                bits = (bits << 1) | (frame[i] > frame[i + 1])
        samples.append(f"{sum(frame) // 72:02x}{bits:016x}")
    # Flat colour cards should not cause unrelated videos to be blocked.
    if len(set(samples)) < 3 or max(data) - min(data) < 20:
        return None
    return "".join(samples)


def decode(key):
    if not isinstance(key, str) or len(key) != 90:
        return None
    try:
        return [(int(key[i:i + 2], 16), int(key[i + 2:i + 18], 16)) for i in range(0, 90, 18)]
    except ValueError:
        return None


def matches(samples, history):
    if not samples:
        return False
    for other in history:
        similar = sum(abs(a - b) <= 10 and (x ^ y).bit_count() <= 7
                      for (a, x), (b, y) in zip(samples, other))
        if similar >= 4:
            return True
    return False
