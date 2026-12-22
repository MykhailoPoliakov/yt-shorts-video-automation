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

2. Create a [Gemini API key](https://aistudio.google.com/api-keys). Add it
   to `.env`:

   ```text
   GEMINI_API_KEY=your-gemini-key
   ```

   Keep this file private. Environment variables with the same names also
   work and take precedence. TikTok search does not need a YouTube API key.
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
asks Gemini for additional relevant search phrases, without re-reviewing
duplicates. yt-dlp checks each candidate's view count and approximate duration
before downloading. Videos outside the configured 8–20-second range are
skipped after their precise durations are checked with ffprobe. Gemini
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
    {"filename": "1.mp4", "title": "Quick Escape", "context": "A player escapes a monster.", "video_id": "123456789", "sha256": "..."}
  ]
}
```

The configured `clip_count` determines the number of videos. The finder
continues after selecting five if their combined length is below the
`min_video_seconds` target; longer accepted clips replace shorter ones as
needed. It checks the rendered video's duration before publishing the bundle.
The finder
prefers H.264 and produces compatible H.264/AAC MP4 files, converting when
needed. It does not save links or screenshots, and it does not trim videos.
The finder reads previous bundles to skip used video IDs before downloading
and byte-identical copies before Gemini review. For legacy bundles it computes
hashes from the saved MP4s. Keep these bundles to preserve the exclusion history.
Individual unavailable downloads are skipped (use `-v` for details). If too few clips
pass or review fails, no completed output folder is created. Existing outputs
are not overwritten or removed. TikTok can restrict downloads. The search
theme is searched on TikTok, and the downloaded video and theme are sent to
Gemini; larger videos are compressed for the review request, while the saved
source remains unchanged.

The TikTok finder uses `theme`, `clip_count`, `min_views`, `max_duration_seconds`,
`min_clip_seconds`, `tiktok_max_clip_seconds`, `min_video_seconds`,
`tiktok_search_limit`, `max_tiktok_scrolls`,
`max_clips_per_channel`, `gemini_model` and `max_ai_reviews` from `config.json`.
TikTok's search results do not reliably expose dates, so `max_age_days` is not
applied. TikTok may not show every video and may block downloads. Gemini
requests may cost money. The default allows up to 50 search queries, 40
scrolls per query and 60 candidate reviews; generating additional queries and
retrying invalid clip titles also use Gemini requests. The finder stops early
when the count and duration goals are met. It reports an error if search
results are exhausted or the search or review limits are reached.

AI can miss reactions or misunderstand the footage and cannot establish
ownership or permission. Manually watch the videos and get permission before reuse.

## YouTube: setup

1. Use Python 3.10 or later; no packages need to be installed.
2. Create a Google Cloud project, enable the
   [YouTube Data API v3](https://console.cloud.google.com/apis/library/youtube.googleapis.com),
   and [create an API key](https://developers.google.com/youtube/registering_an_application).
   Restrict the key to the YouTube Data API.
3. Create a [Gemini API key](https://aistudio.google.com/api-keys). In `.env`,
   add it alongside your existing YouTube key:

   ```text
   YOUTUBE_API_KEY=your-key
   GEMINI_API_KEY=your-gemini-key
   ```

   Keep this file private; it is ignored by Git. Alternatively, set the
   `YOUTUBE_API_KEY` and `GEMINI_API_KEY` environment variables in your
   terminal, which take precedence over `.env`.

4. From this folder, run:

   ```powershell
   py .\video_finder.py
   py .\video_finder.py "scary roblox moments"
   ```

The optional argument overrides `theme` for that run. Successful runs create a
new text file in `output` with exactly `clip_count` links, one per line, each
starting at the chosen moment. A companion JSON file with the same name stores
the start and end seconds, source information and AI reasoning. If too few
candidates qualify, the command fails without creating a links file.

## Configuration

Edit `config.json`:

- `theme`: search phrase, overridden by the optional command-line argument.
- `clip_count`: number of videos (TikTok) or links (YouTube), from 1 to 50.
- `min_views`: minimum public view count.
- `max_age_days`: search only videos published within this many days.
- `max_duration_seconds`: maximum YouTube source video duration, up to 180 seconds.
- `min_clip_seconds`: minimum TikTok source duration or YouTube segment duration.
- `max_clip_seconds`: maximum YouTube segment duration, default 15 seconds.
- `tiktok_max_clip_seconds`: maximum complete TikTok video duration, default 20 seconds.
- `min_video_seconds`: minimum total duration of the finished video, default 60 seconds.
- `search_pages`: maximum YouTube search pages, 1 to 10.
- `tiktok_search_limit`: maximum TikTok browser searches per run, default 50.
- `max_tiktok_scrolls`: maximum additional scrolls per TikTok search, default 40.
- `max_clips_per_channel`: cap on clips from the same channel.
- `gemini_model`: Gemini model for video review.
- `max_ai_reviews`: maximum candidate videos reviewed per run; each review uses
  a separate API request and may incur costs.

Search requests use YouTube's relevance order, a `#shorts` query and short-video
filter. Eligible results are ranked by estimated views per day, with a small
seven-day age floor, and obvious compilation/ranking titles are removed. Gemini
then reviews the actual public videos and suggests an 8–15 second segment,
rejecting reactions, compilations and unrelated videos when it detects them.
Public YouTube video URLs and the search theme are sent to Gemini. Gemini's
YouTube URL feature is in preview, may have limits or costs, and can fail for
unavailable videos or accounts.
Because the API's short-video filter is not a Shorts classification, a result
can still be a regular video; links use the regular watch URL rather than
pretending every result is a Short. Neither popularity nor metadata proves that
a video is original, a single unedited clip, relevant, or currently trending.
AI reviews and timestamps can be wrong. Check each segment manually and ask
the actual rights holders before reuse.
Changing thresholds or increasing search pages may help if too few are found.
