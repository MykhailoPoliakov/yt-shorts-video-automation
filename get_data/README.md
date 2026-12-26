# Get data · clip finder

Find candidates for a ranked video. The TikTok finder also
downloads accepted videos; it does not contact creators or check rights.

## TikTok: download and video review

1. Use Python 3.10 or later. Install the downloader and browser:

   ```powershell
   py -m pip install -r requirements.txt
   py -m playwright install chromium
   ```

   FFmpeg and ffprobe must also be on PATH for video compatibility checks and
   conversion.

2. Create an [OpenAI API key](https://platform.openai.com/api-keys). Add it
   to `..\maker_app\.env`, the file Maker's **Settings** saves it to:

   ```text
   OPENAI_API_KEY=your-openai-key
   ```

   Keep this file private. An `OPENAI_API_KEY` environment variable also works
   and takes precedence.
3. Run from this folder:

   ```powershell
   py .\tiktok_finder.py "scary roblox moments"
   ```

   Search starts in the background with a dedicated local profile. Use
   `-b` for a visible window from the start or `-v` for detailed logs.
   The browser becomes visible if a login or verification prompt is detected. If TikTok
   requests sign-in or verification, complete it yourself in that browser;
   the finder waits up to three minutes for initial results. The ignored
   `.tiktok-browser-profile` may contain your login session: do not share it.
   TikTok can still block individual downloads.

To find and render in one command, see the [quick start](../README.md#quick-start).

The script searches TikTok in the browser and scrolls through results. If there
are not enough accepted clips, it tries broader variations of the theme and
asks GPT for additional relevant search phrases, without re-reviewing
duplicates. yt-dlp checks each candidate's view count and approximate duration
before downloading. Videos outside the configured 8–20-second range are
skipped after their precise durations are checked with ffprobe. GPT
reviews the complete downloaded video and audio. It classifies speech (including
lyrics) and meaningful screen text separately. At least one must be English;
the other must be English or absent. Mixed, non-English, uncertain and unsafe
clips are rejected. Each accepted video gets a playful one- or two-word English
label. Rejected downloads are discarded.
Accepted full source videos are saved
into a new folder under `output`, containing
`1.mp4` through `5.mp4` by default and an `info.json`:

```json
{
  "search_title": "scary roblox moments",
  "videos": [
    {"filename": "1.mp4", "title": "Quick Escape", "context": "A player escapes a monster.", "video_id": "123456789", "sha256": "...", "author": "example", "url": "https://www.tiktok.com/@example/video/123456789", "rights": "unverified"}
  ]
}
```

The configured `clip_count` determines the number of videos. The finder
continues after selecting five if their combined length is below the
`min_video_seconds` target; longer accepted clips replace shorter ones as
needed. It checks the rendered video's duration before publishing the bundle.
The finder
prefers H.264 and produces compatible H.264/AAC MP4 files, converting when
needed. Canonical source URLs and creator handles are stored for manual
review and attribution, not proof of permission. It does not trim videos.
The finder skips used video IDs before downloading, then checks byte hashes and
sampled visual similarity before AI review. See the shared ledger below.
Individual unavailable downloads are skipped (use `-v` for details). If too few clips
pass or review fails, no completed output folder is created. Existing outputs
are not overwritten or removed. TikTok can restrict downloads. The search
theme is searched on TikTok, and the downloaded video and theme are sent to
OpenAI; larger videos are compressed for the review request, while the saved
source remains unchanged.

The TikTok finder uses `theme`, `clip_count`, `min_views`, `max_duration_seconds`,
`min_clip_seconds`, `tiktok_max_clip_seconds`, `min_video_seconds`,
`tiktok_search_limit`, `max_tiktok_scrolls`,
`max_clips_per_channel` and `max_ai_reviews` from `config.json`.
TikTok may not show every video and may block downloads. OpenAI
requests cost money. The default allows up to 50 search queries, 40
scrolls per query and 60 candidate reviews; generating additional queries and
retrying invalid clip titles also use AI requests. The finder stops early
when the count and duration goals are met. It reports an error if search
results are exhausted or the search or review limits are reached.

AI can miss reactions or misunderstand the footage and cannot establish
ownership or permission. Manually watch the videos and get permission before reuse.

## Local history and daily budget

The finder and the combined Maker share `get_data/.maker/` in this
checkout. Keep this ignored folder private and backed up. One generator at a
time may access the persistent browser, ledger and staging area. A stopped
process releases its lock; the next attempt marks interrupted work as failed.
When staging the next output, only marked, abandoned temporary folders of failed
attempts are removed. Completed source and render bundles are never purged.

- `ledger.sqlite` holds attempt outcomes, request reservations, source IDs, SHA-256
  and sampled visual fingerprints across all channels. On the first search after
  upgrading, existing TikTok manifests and legacy clips are indexed. Keep old
  source folders until this has happened. Explicit local recovery may reuse a clip.
- `visual_dedup` (default `true`) compares gradients and brightness of five
  evenly spaced frames. This helps detect transcodes; it can miss edits, offsets
  or near-static clips, or mistakenly skip similar gameplay. If visual sampling
  fails, exact ID and byte checks still apply. Set to `false` for exact checks only.
- `daily_ai_calls` defaults to 600 requests per computer-local calendar day.
  Set it to 0 to deny AI requests. This is separate from the per-search
  `max_ai_reviews`. Planning, labels, retries, reviews, metadata and failed
  requests all count. Reservations are recorded before sending; timeouts count.
- `estimated_usd_per_call` and `daily_budget_usd` default to `null`. Set a
  positive estimate from your own billing data before enabling the USD cap.
  Example: `0.02` per request and `2.00` per day allows up to 100 such requests,
  subject to the call limit. These are sample estimates, **not OpenAI prices**
  or a provider-enforced billing ceiling. Actual usage varies by media and model.
  Earlier unpriced calls today use the current rate for cap checks only.
- `usage.json` is an atomic dashboard snapshot for the current local day as
  of the last attempt. `cost_usd` is null when price information is missing.
  Batch planning is a separate attempt. The individual render's `metadata.json`
  excludes costs of other attempts; include failed and planning calls when
  measuring total spend per approved video.

## Configuration

Edit `config.json`:

- `theme`: search phrase, overridden by the optional command-line argument.
- `clip_count`: number of clips per video, from 1 to 50.
- `min_views`: minimum public view count.
- `max_duration_seconds`: upper bound for `max_clip_seconds`, up to 180 seconds.
- `min_clip_seconds`: minimum source duration.
- `max_clip_seconds`: maximum source duration if `tiktok_max_clip_seconds` is not set.
- `tiktok_max_clip_seconds`: maximum complete TikTok video duration, default 20 seconds.
- `min_video_seconds`: minimum total duration of the finished video, default 60 seconds.
- `tiktok_search_limit`: maximum TikTok browser searches per run, default 50.
- `max_tiktok_scrolls`: maximum additional scrolls per TikTok search, default 40.
- `max_clips_per_channel`: cap on clips from the same channel.
- `max_ai_reviews`: maximum candidate videos reviewed per run; each review uses
  a separate API request and may incur costs.

Changing thresholds may help if too few clips are found.
