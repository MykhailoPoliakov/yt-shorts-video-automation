"""Find and download popular meme reels from Instagram accounts.

Sign in once with --login; the dedicated browser profile keeps the session.
API: collect_memes() saves numbered MP4 files plus info.json into a new output folder.
"""
import argparse
from contextlib import contextmanager
import json
import logging
import random
import re
import statistics
import sys
import tempfile
import time
import uuid
from pathlib import Path

if not __package__:  # Run as a script: make the repository packages importable.
    sys.path.insert(0, str(Path(__file__).resolve().parents[2]))

from shared import ledger, similarity
from shared.media import fingerprint, video_duration
from shared.video_finder import FinderError, console_text, enable_debug_log


ROOT = Path(__file__).resolve().parent
PROFILE = ROOT / ".instagram-browser-profile"
SITE = "https://www.instagram.com"
REEL_PATH = re.compile(r"^/(?:[A-Za-z0-9._]+/)?reel/([A-Za-z0-9_-]+)/?$")
ACCOUNT = re.compile(r"^[A-Za-z0-9._]{1,30}$")
LAUGHS = re.compile("💀|😭|😂|🤣|\\b(?:lmao+|lol+|haha+|dead|crying)\\b", re.IGNORECASE)
COMPLAINTS = re.compile(r"\b(?:ad|ads|scam|bot|bots|promo|fake account)\b", re.IGNORECASE)
NOT_SIGNED_IN = "Sign in to Instagram first: Maker → Settings → Instagram → Sign in."
log = logging.getLogger(__name__)
log.addHandler(logging.NullHandler())


def load_config(path=ROOT / "config.json"):
    with path.open(encoding="utf-8-sig") as file:
        config = json.load(file)
    if not isinstance(config, dict):
        raise FinderError("Instagram config must be a JSON object.")
    for key, lower, upper in (("reels_per_account", 1, 200), ("max_accounts_per_run", 1, 100),
                              ("min_likes", 0, 10**9), ("min_duration_seconds", 1, 600),
                              ("max_duration_seconds", 1, 600), ("max_clips_per_account", 1, 100)):
        if type(config.get(key)) is not int or not lower <= config[key] <= upper:
            raise FinderError(f"{key} must be an integer between {lower} and {upper}.")
    if config["min_duration_seconds"] > config["max_duration_seconds"]:
        raise FinderError("min_duration_seconds must not exceed max_duration_seconds.")
    for key in ("min_score", "delay_seconds"):
        if type(config.get(key)) not in (int, float) or not 0 <= config[key] <= 100:
            raise FinderError(f"{key} must be a number between 0 and 100.")
    words = config.get("blocked_words", [])
    if not isinstance(words, list) or not all(isinstance(word, str) and word.strip() for word in words):
        raise FinderError("blocked_words must be a list of words.")
    return config


def load_accounts(path=ROOT / "accounts.txt"):
    accounts = []
    for line in path.read_text(encoding="utf-8-sig").splitlines():
        name = line.strip().lstrip("@").strip("/")
        if not name or name.startswith("#"):
            continue
        if not ACCOUNT.fullmatch(name):
            raise FinderError(f"Invalid Instagram account name in accounts.txt: {name}")
        if name.lower() not in (other.lower() for other in accounts):
            accounts.append(name)
    if not accounts:
        raise FinderError("Add Instagram meme accounts to downloaders\\instagram\\accounts.txt.")
    return accounts


def parse_count(text):
    """Read grid labels such as '1,234', '56K' or '1.2M'."""
    match = re.search(r"(\d+(?:[.,]\d+)*)\s*([KMB])?", text or "", re.IGNORECASE)
    if not match:
        return None
    number, unit = match.groups()
    if unit:
        value = float(number.replace(",", "."))
        return int(value * {"k": 10**3, "m": 10**6, "b": 10**9}[unit.lower()])
    return int(re.sub(r"[.,]", "", number))


def rank(reels):
    """Score each reel against its own account, so big and small pages compete fairly."""
    views = [reel["views"] for reel in reels if reel.get("views")]
    median = statistics.median(views) if views else None
    for reel in reels:
        reel["score"] = reel["views"] / median if median and reel.get("views") else 1.0
    return reels


def rejection(info, config):
    """Cheap checks from post data only: length, popularity, adverts and comment complaints."""
    duration = info.get("duration")
    if (isinstance(duration, (int, float))
            and not config["min_duration_seconds"] - 0.5 <= duration <= config["max_duration_seconds"] + 0.5):
        return f"duration {duration:.0f}s"
    likes = info.get("like_count")
    if isinstance(likes, int) and 0 <= likes < config["min_likes"]:
        return f"only {likes} likes"
    caption = (info.get("description") or "").casefold()
    for word in config.get("blocked_words", []):
        if re.search(rf"(?<!\w){re.escape(word.casefold())}(?!\w)", caption):
            return f"advert or promotion ({word})"
    comments = comment_texts(info)
    if len(comments) >= 5 and sum(bool(COMPLAINTS.search(c)) for c in comments) >= 0.3 * len(comments):
        return "comments call it an advert or bot post"
    return None


def comment_texts(info):
    comments = info.get("comments")
    if not isinstance(comments, list):
        return []
    return [c["text"] for c in comments if isinstance(c, dict) and isinstance(c.get("text"), str)]


def laugh_share(info):
    comments = comment_texts(info)
    return sum(bool(LAUGHS.search(c)) for c in comments) / len(comments) if comments else 0.0


@contextmanager
def browser(*, headless):
    try:
        from playwright.sync_api import Error as BrowserError, sync_playwright
    except ImportError as error:
        raise FinderError("Install dependencies with: py -m pip install -e . (from the repository root)") from error
    try:
        with sync_playwright() as playwright:
            context = playwright.chromium.launch_persistent_context(
                str(PROFILE), headless=headless, viewport={"width": 1280, "height": 900}, locale="en-US")
            try:
                yield context
            finally:
                context.close()
    except BrowserError as error:
        raise FinderError(f"Instagram browser failed: {str(error).splitlines()[0]}") from error


def signed_in(context):
    return any(cookie["name"] == "sessionid" and cookie["value"] for cookie in context.cookies(SITE))


def login(timeout=600):
    with browser(headless=False) as context:
        if signed_in(context):
            return
        page = context.pages[0] if context.pages else context.new_page()
        page.goto(SITE + "/accounts/login/", wait_until="domcontentloaded", timeout=60000)
        print("Sign in to Instagram in the browser window. It closes by itself afterwards.", flush=True)
        deadline = time.monotonic() + timeout
        while not signed_in(context):
            if time.monotonic() > deadline or not context.pages:
                raise FinderError("Instagram sign-in was not completed.")
            context.pages[0].wait_for_timeout(1000)
        context.pages[0].wait_for_timeout(5000)  # Let Instagram finish saving the session.


def is_signed_in():
    if not PROFILE.exists():
        return False
    with browser(headless=True) as context:
        return signed_in(context)


def write_cookies(context, path):
    """Netscape format for yt-dlp. The file lives only inside the temporary download folder."""
    lines = ["# Netscape HTTP Cookie File"]
    for cookie in context.cookies(SITE):
        domain = cookie["domain"]
        lines.append("\t".join([domain, "TRUE" if domain.startswith(".") else "FALSE", cookie["path"],
                                "TRUE" if cookie["secure"] else "FALSE",
                                str(int(max(cookie.get("expires", 0), 0))), cookie["name"], cookie["value"]]))
    path.write_text("\n".join(lines) + "\n", encoding="utf-8")


def list_reels(page, account, limit):
    page.goto(f"{SITE}/{account}/reels/", wait_until="domcontentloaded", timeout=45000)
    if re.search(r"/(?:accounts/login|challenge)", page.url):
        raise FinderError(NOT_SIGNED_IN + " Instagram may also be asking you to confirm the account.")
    try:
        page.locator('a[href*="/reel/"]').first.wait_for(state="attached", timeout=15000)
    except Exception:
        log.info("No reels visible for @%s", account)
        return []
    found = {}
    stale = 0
    while len(found) < limit and stale < 3:
        before = len(found)
        anchors = page.locator('a[href*="/reel/"]').evaluate_all(
            "links => links.map(a => [a.getAttribute('href'), a.innerText])")
        for href, text in anchors:
            match = REEL_PATH.fullmatch((href or "").split("?")[0])
            if match and match[1] not in found:
                found[match[1]] = {"code": match[1], "url": f"{SITE}/reel/{match[1]}/",
                                   "account": account, "views": parse_count(text)}
        stale = stale + 1 if len(found) == before else 0
        page.mouse.wheel(0, 2500)
        page.wait_for_timeout(1500)
    return list(found.values())[:limit]


def fetch(downloader, reel, config):
    """Return post data for an acceptable reel, or None with the reason logged."""
    info = downloader.extract_info(reel["url"], download=False)
    if not isinstance(info, dict):
        return None
    reason = rejection(info, config)
    if reason:
        log.info("Skipped %s: %s", reel["code"], reason)
        return None
    return info


def collect_memes(config, accounts, seconds_needed, job, *, ffmpeg="ffmpeg", ffprobe="ffprobe",
                  output_root=ROOT / "output"):
    """Download the strongest reels until they total seconds_needed. Returns the new folder."""
    try:
        from yt_dlp import YoutubeDL
        from yt_dlp.utils import DownloadError
    except ImportError as error:
        raise FinderError("Install dependencies with: py -m pip install -e . (from the repository root)") from error
    used_ids, used_hashes, visuals = set(), set(), []
    for video_id, digest, key in job.db.execute("SELECT video_id,sha256,visual FROM clips"):
        used_ids.add(video_id)
        used_hashes.add(digest)
        if samples := similarity.decode(key):
            visuals.append(samples)
    output_root.mkdir(parents=True, exist_ok=True)
    with ledger.staging(output_root, job) as staging, browser(headless=True) as context:
        if not signed_in(context):
            raise FinderError(NOT_SIGNED_IN)
        page = context.pages[0] if context.pages else context.new_page()
        chosen = random.sample(accounts, min(len(accounts), config["max_accounts_per_run"]))
        candidates = []
        for account in chosen:
            print(console_text(f"  Reading @{account}..."), flush=True)
            reels = list_reels(page, account, config["reels_per_account"])
            if not reels:
                print(console_text(f"  No reels found for @{account}; check the name in accounts.txt."), flush=True)
            candidates.extend(r for r in rank(reels)
                              if f"ig:{r['code']}" not in used_ids and r["score"] >= config["min_score"])
            page.wait_for_timeout(round(config["delay_seconds"] * 1000))
        candidates.sort(key=lambda r: r["score"], reverse=True)
        log.info("%d candidate reels from %d accounts", len(candidates), len(chosen))

        cookies = staging / "cookies.txt"
        write_cookies(context, cookies)
        sources = staging / "source"
        sources.mkdir()
        ready = staging / "ready"
        ready.mkdir()
        videos, total, per_account, failures = [], 0.0, {}, 0
        options = {
            "format": "bv*[vcodec^=avc1]+ba/b[ext=mp4]/bv*+ba/b", "merge_output_format": "mp4",
            "outtmpl": str(sources / "%(id)s.%(ext)s"), "noplaylist": True, "noprogress": True,
            "quiet": True, "logger": log, "socket_timeout": 30, "cookiefile": str(cookies),
            "getcomments": True,
        }
        with YoutubeDL(options) as downloader:
            for reel in candidates:
                if total >= seconds_needed:
                    break
                if per_account.get(reel["account"], 0) >= config["max_clips_per_account"]:
                    continue
                time.sleep(config["delay_seconds"])
                try:
                    info = fetch(downloader, reel, config)
                    if info is None:
                        continue
                    downloader.process_info(info)
                    path = Path(downloader.prepare_filename(info)).with_suffix(".mp4")
                    failures = 0
                except DownloadError as error:
                    failures += 1
                    log.info("Could not download %s: %s", reel["code"], error)
                    if failures >= 8:
                        raise FinderError("Instagram keeps refusing downloads. Sign in again or try later.") from error
                    continue
                if not path.is_file():
                    log.info("Skipped %s: no video file", reel["code"])
                    continue
                duration = video_duration(path, ffprobe)
                if not config["min_duration_seconds"] <= duration <= config["max_duration_seconds"]:
                    continue
                digest = fingerprint(path)
                key = similarity.visual_key(path, duration, ffmpeg)
                if digest in used_hashes or similarity.matches(similarity.decode(key), visuals):
                    log.info("Skipped %s: already used footage", reel["code"])
                    continue
                used_hashes.add(digest)
                if samples := similarity.decode(key):
                    visuals.append(samples)
                name = f"{len(videos) + 1}.mp4"
                path.rename(ready / name)
                per_account[reel["account"]] = per_account.get(reel["account"], 0) + 1
                total += duration
                caption = " ".join((info.get("description") or "").split())
                videos.append({
                    "filename": name, "title": caption[:100] or "Meme", "author": reel["account"],
                    "url": reel["url"], "video_id": f"ig:{reel['code']}", "sha256": digest, "visual": key,
                    "duration": round(duration, 3), "likes": info.get("like_count"),
                    "score": round(reel["score"] * (1 + laugh_share(info)), 3), "rights": "unverified",
                })
                if len(videos) % 5 == 0:
                    print(f"  Memes: {len(videos)} | {total:.0f}/{seconds_needed:.0f}s", flush=True)
        if total < seconds_needed:
            raise FinderError(f"Found {total:.0f}s of memes; need {seconds_needed:.0f}s. Add accounts to "
                              "downloaders\\instagram\\accounts.txt or lower min_likes in its config.json.")
        with (ready / "info.json").open("x", encoding="utf-8", newline="\n") as file:
            json.dump({"source": "instagram", "videos": videos}, file, ensure_ascii=False, indent=2)
        output = output_root / f"reels-{uuid.uuid4().hex}"
        ready.rename(output)
    return output


def main(argv=None):
    parser = argparse.ArgumentParser(description="Instagram meme reels downloader.")
    action = parser.add_mutually_exclusive_group(required=True)
    action.add_argument("--login", action="store_true", help="Open a browser and sign in once.")
    action.add_argument("--status", action="store_true", help="Report whether the saved session is signed in.")
    action.add_argument("--seconds", type=int, help="Download about this many seconds of memes.")
    parser.add_argument("-v", "--verbose", action="store_true", help="Show search and download details.")
    args = parser.parse_args(argv)
    if args.verbose:
        enable_debug_log()
    try:
        if args.login:
            login()
            print("Signed in to Instagram.")
        elif args.status:
            if not is_signed_in():
                print("Not signed in.")
                return 1
            print("Signed in.")
        else:
            config = load_config()
            with tempfile.TemporaryDirectory() as temp, \
                    ledger.attempt(Path(temp), {}, "search") as job:
                print(console_text(f"Saved: {collect_memes(config, load_accounts(), args.seconds, job)}"))
    except (FinderError, OSError, ValueError) as error:
        print(console_text(f"Error: {error}"), file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
