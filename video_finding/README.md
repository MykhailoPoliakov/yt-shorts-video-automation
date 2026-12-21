# Clip finder

Find popular, recent candidates for a ranked video. The TikTok finder also
downloads accepted videos; it does not contact creators or check rights.

## TikTok: browser and frame review

1. Use Python 3.10 or later. Install the browser automation package and its
   Chromium browser:

   ```powershell
   py -m pip install -r requirements.txt
   py -m playwright install chromium
   ```

   FFmpeg and ffprobe must also be on PATH for video compatibility checks and
   conversion.

2. Create a [Gemini API key](https://aistudio.google.com/api-keys) and add
   `GEMINI_API_KEY=your-key` to `.env`. TikTok search does not need a YouTube
   API key.
3. Run from this folder:

   ```powershell
   py .\tiktok_finder.py "scary roblox moments"
   ```

   Sign in yourself in the browser if TikTok requests it, then press Enter in
   the terminal. The private `.tiktok-browser-profile` folder stores your login
   locally and is ignored by Git; don't share it. TikTok may require you to
   sign in again. Do not put TikTok credentials in `.env`.

To find and render in one command, see the repository root README.

The script searches TikTok in the browser, ranks visible results by their
displayed view counts and takes two screenshots from the beginning of each
playable source, within `max_clip_seconds` (10 seconds by default). Gemini
reviews those frames and creates a short title for each accepted video. yt-dlp
downloads the full source videos into a new folder under `output`, containing
`1.mp4` through `5.mp4` by default and an `info.json`:

```json
{
  "search_title": "scary roblox moments",
  "videos": [
    {"filename": "1.mp4", "title": "A dark hallway"}
  ]
}
```

The configured `clip_count` determines the number of videos. The finder
prefers H.264 and produces compatible H.264/AAC MP4 files, converting when
needed. It does not save links or screenshots, and it does not trim videos.
If review or download fails, no completed output folder is created; retry the
finder. Existing outputs are not overwritten or removed. TikTok can restrict
downloads; the browser's sign-in is not shared with yt-dlp.

The TikTok finder uses `theme`, `clip_count`, `min_views`, `max_duration_seconds`,
`min_clip_seconds`, `max_clip_seconds`, `search_pages` (scroll batches),
`max_clips_per_channel`, `gemini_model` and `max_ai_reviews` from `config.json`.
TikTok's search results do not reliably expose dates, so `max_age_days` is not
applied. Displayed view counts are approximate and the search may require login.
Browser or TikTok changes can interrupt the search. Gemini requests may cost
money.

**Two frames cannot verify audio, originality, a reaction later in the video,
or whether an 8–10 second segment contains the highlight.** Manually watch
each candidate and choose timestamps; get permission before reuse.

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
- `max_duration_seconds`: maximum source video duration, up to 180 seconds.
- `min_clip_seconds`, `max_clip_seconds`: accepted segment duration. Defaults
  are 8–10 seconds; longer source videos can contain a usable segment.
- `search_pages`: maximum search pages to examine, 1 to 10. Each page is an
  additional API request and consumes quota.
- `max_clips_per_channel`: cap on clips from the same channel.
- `gemini_model`: Gemini model for video review.
- `max_ai_reviews`: maximum candidate videos reviewed per run; each review uses
  a separate API request and may incur costs.

Search requests use YouTube's relevance order, a `#shorts` query and short-video
filter. Eligible results are ranked by estimated views per day, with a small
seven-day age floor, and obvious compilation/ranking titles are removed. Gemini
then reviews the actual public videos and suggests an 8–10 second segment,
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
