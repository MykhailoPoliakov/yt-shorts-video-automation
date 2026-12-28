# Ranked Shorts generator

## Find clips and render

After [setup](../../README.md#quick-start), run from the repository root:

```powershell
.\.venv\Scripts\python.exe .\generators\yt_shorts_top_five\maker.py "Scary Roblox Clips"
.\.venv\Scripts\python.exe .\generators\yt_shorts_top_five\maker.py --auto -c 8 -q
.\.venv\Scripts\python.exe .\generators\yt_shorts_top_five\maker.py --auto "Minecraft" -c 3
.\.venv\Scripts\python.exe .\generators\yt_shorts_top_five\maker.py "Roblox obby saves" -c 2 -b
```

- `--auto` asks GPT for distinct topics (Roblox gameplay by default; supply a niche to change it).
- `-c N` requests N finished videos, one by default. Without `--auto`, repeat the same
  topic with different footage. The number of clips *per video* is still `clip_count`.
- `-q` shows the plan before opening TikTok. Type `y` to start, `n` to cancel,
  or `2 New topic` to edit line 2. In auto mode use `r` for a new list or `r 2` to replace line 2.
- `-b` opens a visible browser. Otherwise search starts in the background and
  opens a window when a login or verification challenge is detected.
- `-v` shows detailed search, AI, download and rendering logs, each line marked
  `[debug]`. Maker always collects these and shows them with its **Detailed log** switch.
- `--text-style classic|podium|rush` overrides the on-screen text style for the
  whole batch. The same option works with `yt-maker` for local clips.

Each video uses its own search and review limit, plus a shared
[daily AI budget](../../downloaders/tiktok/README.md#local-history-and-daily-budget). If a topic runs out of
eligible clips, the batch continues. Auto mode tries one round of replacement
topics for shortfalls (also subject to `-q`). API calls may incur charges.
Completed videos remain on disk if a later job fails. Check the final count;
incomplete batches exit with a nonzero status.

New downloads are screened for child suitability and English speech or text.
The finder stores IDs, hashes and sampled visual fingerprints in a local
registry shared by channel profiles. Re-encoded reposts can still slip through. The maker uses
completed metadata files to avoid repeating titles, headings and auto topics.

### Pilot profiles and formats

The combined command defaults to a ranked video, complete clips, one segment
encoder, original audio and no commentary. Its per-run options are:

- `--channel-id ID` records the intended YouTube channel (not the display name).
  Maker checks the assignment at review. Omit for an unassigned draft.
  `--plan-id ID` links one video to a planner slot (32 letters or digits);
  an existing finished bundle for that slot prevents a second generation.
- `--format ranked` uses the configured count and duration (default five full
  8–20 s clips, at least 60 s). `--format quick` is the same with three clips,
  so the minimum length scales to 36 s. `--format story` uses three 8–20 s
  scenes in order with no ranking. Choose footage that actually forms a
  coherent story.
- `--smart-order` sorts ranked/quick clips by estimated action and selects an
  active thumbnail frame. This heuristic does not remove any footage.
- `--dynamic` animates graphics. `--workers 1` through `--workers 4` change
  the number of simultaneous segment encoders, not the sequential video queue.
- `--normalize` balances sound, `--mute-source` omits source audio.
  `--narrate` uses a local Windows voice; `--subtitles` shows timed commentary,
  not a transcription. Online commentary is requested in the metadata call.
  Review text and timing: AI neither guarantees accuracy nor verifies permissions.

Example from the repository root (replace the destination with your actual channel ID):

```powershell
.\.venv\Scripts\python.exe .\generators\yt_shorts_top_five\maker.py --channel-id CHANNEL_ID --format quick --normalize --smart-order --workers 2 -- "Roblox obby saves"
```

### Recover a download or use local recordings

To reuse downloaded clips, run this from the repository root with the original
theme and the folder containing info.json (replace the example ID). This skips
TikTok search and AI clip review, but still generates fresh metadata with GPT.
An explicit import permits reuse for editing and recovery. Recorded SHA-256 values
must still match the files. Check language, source overlap and rights manually.

```powershell
.\.venv\Scripts\python.exe .\generators\yt_shorts_top_five\maker.py "Scary Roblox Clips" --from-folder .\downloaders\tiktok\output\tiktok-EXAMPLE
```

For a completely local draft with no OpenAI or TikTok calls:

```powershell
.\.venv\Scripts\python.exe .\generators\yt_shorts_top_five\maker.py --offline --from-folder .\recordings --format story --subtitles -- "Roblox last-second saves"
```

Supply exactly the required number of MP4 files. Without `info.json`, files play
in alphabetical order; use names such as `01-Start.mp4` and `02-Shortcut.mp4`.
With a finder manifest, match its original topic exactly. Its first entry
plays last in a countdown and first in a story, unless smart ordering is on.
Offline metadata uses the topic; optional commentary uses clip context or
the label. Check and edit the publication text before confirming in Maker.
Always put a user-provided topic after a standalone two-dash separator.

The result is saved in a unique output folder, e.g.:

```text
Scary_Roblox_Clips_<random>\
  Scary_Roblox_Clips_<random>.mp4
  thumbnail.jpg
  metadata.txt
  metadata.json
```

`metadata.txt` contains a copyable YouTube title, description,
keyword tags, and hashtags. The hashtags are already included in the description.
`metadata.json` also includes the search theme, on-screen heading, video filename
and thumbnail filename. It records a bundle ID, destination, recipe, final SHA-256,
source directory and per-clip IDs/hashes/attribution, initial unverified rights,
elapsed time and request usage. Keep this file local; it can contain absolute
paths. Source IDs for unidentified local files are derived from SHA-256.
The thumbnail is extracted locally from the rendered video.
Except in offline mode, OpenAI receives the theme, clip labels, short review context and recent titles, headings and themes
to generate this metadata; it may incur an additional API
charge. Review the metadata and video, obtain reuse permission, and select the
audience and visibility yourself before publishing. Maker lists finished videos
in its queue; selecting one imports its video, thumbnail and metadata for review.

The finder stores its source clips separately in `downloaders\tiktok\output`. By default it selects
8–20-second videos and generates one- or two-word titles. It searches until
five accepted clips reach at least 60 seconds, replacing shorter choices if
needed. The renderer uses each complete clip. Search uses a dedicated TikTok
browser; sign in or complete verification yourself if requested. TikTok may
still block individual downloads. If search results or review limits are
exhausted, the command reports the shortfall instead of producing an
incomplete video.
If metadata generation or rendering fails, no completed output folder is
created; already downloaded source clips remain in `downloaders\tiktok\output`.

## Render local clips

Make a vertical, ranked video from your own clips. The result uses the original
clip audio, a colorful title, and a ranking down the left by default. See
[local rendering options](RENDERING.md) for narration, captions and formats.
It does not download clips, transcribe speech, or upload videos. Use only clips
you have permission to publish.

## Setup (Windows)

Follow the [quick start](../../README.md#quick-start), which installs everything
into one `.venv` at the repository root.

Place video files in this folder's `content`. Name them in playback order, for
example `01-Speed.mp4`, `02-Scare.mp4`, etc. The first file is the lowest rank,
so the last clip is number 1. Supported formats are MP4, MOV, MKV, WebM, AVI
and M4V. If there are more files than `clip_count`, only the first files are
used; if there are fewer, the command stops instead of making an incomplete
ranking.

Run from the repository root:

```powershell
.\.venv\Scripts\yt-maker "Ranking Funniest Roblox Jumpscares"
```

The optional argument overrides `caption` in `config.json`. Without it, run
`.\.venv\Scripts\yt-maker` to use the configured title. Videos are saved with
unique names in `output` and existing renders are not overwritten.

## Configuration

Edit `config.json`:

- `caption`: title shown at the top. It is not speech transcription.
- `text_style`: `classic` (default) keeps the original title and colored numbers;
  `podium` adds a blue two-line heading, medals and a highlighted current label;
  `rush` uses slanted type, a yellow rank counter and a progress strip.
  The styles change only the overlay, not the footage, audio or YouTube metadata.
- `clip_count`: number of clips and ranks (1–10).
- `width`, `height`, `fps`: output resolution and frame rate. Dimensions must
  be even. Portrait sizes are recommended.
- `fit`: `contain` (default) shows the entire frame with black bars; `crop`
  fills the video area but cuts off part of the picture.
- `show_clip_names`: reveal names from filenames as each clip plays; set to
  `false` for numbers only. The numeric prefix and separator are removed.
- `ffmpeg`, `ffprobe`: executable names or absolute paths.
- `video_codec`: FFmpeg H.264 encoder, normally `libx264`.
- `theme.font`: font name or path accessible to Pillow; the default is Arial
  Bold on Windows. Set this to a bold TrueType/OpenType font if unavailable.
- `theme.title_colors` and `theme.rank_colors`: lists of hex RGB colors for Classic.
  Podium and Rush use their own palettes and Windows fonts, falling back to
  `theme.font` if a font is unavailable.

The combined command in ranked mode takes `clip_count` from `downloaders\tiktok\config.json` and uses
a short English heading based on the chosen clips for the caption. Other video settings come from this
folder's `config.json`. When present, FFmpeg in the repository's `tools\`
folder is used for the default command names; set an explicit path to choose
another executable.

The tool keeps original audio where present and inserts silence for clips
without an audio stream. It does not guarantee that clips contain speech.
Review the finished video and rights before publishing.
