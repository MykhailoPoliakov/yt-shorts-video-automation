# Create video

## Find clips and render

After [setup](../README.md#quick-start), run from this folder:

```powershell
py .\maker.py "Scary Roblox Clips"
```

From the repository root, use the project's Python:

```powershell
.\create_video\.venv\Scripts\python.exe .\create_video\maker.py --auto -c 8 -q
.\create_video\.venv\Scripts\python.exe .\create_video\maker.py --auto "Minecraft" -c 3
.\create_video\.venv\Scripts\python.exe .\create_video\maker.py "Roblox obby saves" -c 2 -b
```

- `--auto` asks Gemini for distinct topics (Roblox gameplay by default; supply a niche to change it).
- `-c N` requests N finished videos, one by default. Without `--auto`, repeat the same
  topic with different footage. The number of clips *per video* is still `clip_count`.
- `-q` shows the plan before opening TikTok. Type `y` to start, `n` to cancel,
  or `2 New topic` to edit line 2. In auto mode use `r` for a new list or `r 2` to replace line 2.
- `-b` opens a visible browser. Otherwise search starts in the background and
  opens a window when a login or verification challenge is detected.
- `-v` shows detailed search, download and rendering logs.
- `--text-style classic|podium|rush` overrides the on-screen text style for the
  whole batch. The same option works with `yt-maker` for local clips.

Each video uses its own search and Gemini budget. If a topic runs out of
eligible clips, the batch continues. Auto mode tries one round of replacement
topics for shortfalls (also subject to `-q`). API calls may incur charges.
Completed videos remain on disk if a later job fails. Check the final count;
incomplete batches exit with a nonzero status.

New downloads are screened for child suitability and English speech or text.
Keep the finder output folders to avoid reusing TikTok IDs and identical video
files across runs. Re-encoded reposts can still slip through. The maker uses
completed metadata files to avoid repeating titles, headings and auto topics.

To reuse downloaded clips, run this from the repository root with the original
theme and the folder containing info.json (replace the example ID). This skips
TikTok search, deduplication and clip review, but still generates fresh metadata
with Gemini. Check older folders manually for language and suitability.

```powershell
py .\create_video\maker.py "Scary Roblox Clips" --from-folder .\get_data\output\tiktok-EXAMPLE
```

The result is saved in `output\Scary_Roblox_Clips_<random>\`:

```text
Scary_Roblox_Clips_<random>\
  Scary_Roblox_Clips_<random>.mp4
  thumbnail.jpg
  metadata.txt
  metadata.json
```

`metadata.txt` contains a copyable Gemini-generated YouTube title, description,
keyword tags, and hashtags. The hashtags are already included in the description.
`metadata.json` also includes the search theme, on-screen heading, video filename
and thumbnail filename. The thumbnail is extracted locally from the rendered video.
Gemini receives the theme, clip labels, short review context and recent titles, headings and themes
to generate this metadata; it may incur an additional API
charge. Review the metadata and video, obtain reuse permission, and select the
audience and visibility yourself before publishing. Maker lists finished videos
in its queue; selecting one imports its video, thumbnail and metadata for review.

The finder stores its source clips separately in `get_data\output`. It selects
8–20-second videos and generates one- or two-word titles. It searches until
five accepted clips reach at least 60 seconds, replacing shorter choices if
needed. The renderer uses each complete clip. Search uses a dedicated TikTok
browser; sign in or complete verification yourself if requested. TikTok may
still block individual downloads. If search results or review limits are
exhausted, the command reports the shortfall instead of producing an
incomplete video.
If metadata generation or rendering fails, no completed output folder is
created; already downloaded source clips remain in `get_data\output`.

## Render local clips

Make a vertical, ranked video from your own clips. The result uses the original
clip audio, a colorful title, and a ranking down the left. It does not download
clips, generate narration, transcribe speech, or upload videos. Use only clips
you have permission to publish.

## Setup (Windows)

Install Python 3.10 or later and FFmpeg with `libx264` and AAC, and put both
`ffmpeg` and `ffprobe` on your PATH. From this folder, run:

```powershell
py -m venv .venv
.\.venv\Scripts\python -m pip install -e .
```

Place video files in `content`. Name them in playback order, for example
`01-Speed.mp4`, `02-Scare.mp4`, etc. The first file is the lowest rank, so the
last clip is number 1. Supported formats are MP4, MOV, MKV, WebM, AVI and M4V.
If there are more files than `clip_count`, only the first files are used; if
there are fewer, the command stops instead of making an incomplete ranking.

Run:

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

The combined command takes `clip_count` from `get_data\config.json` and uses
a short English heading based on the chosen clips for the caption. Other video settings come from this
folder's `config.json`. When present, bundled `tools\ffmpeg.exe` and
`tools\ffprobe.exe` are used for their default command names; set an explicit
path to choose another executable.

The tool keeps original audio where present and inserts silence for clips
without an audio stream. It does not guarantee that clips contain speech.
Review the finished video and rights before publishing.
