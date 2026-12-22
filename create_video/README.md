# Create video

## Find clips and render

After [setup](../README.md#quick-start), run from this folder:

```powershell
py .\maker.py "Scary Roblox Clips"
```

Or, from the repository root, run `py .\create_video\maker.py "Scary Roblox Clips"`.
To reuse downloaded clips, run this from the repository root with the original
theme and the folder containing info.json (replace the example ID). This skips
TikTok search and clip review, but still generates fresh metadata with Gemini.

```powershell
py .\create_video\maker.py "Scary Roblox Clips" --from-folder .\get_data\output\tiktok-EXAMPLE
```

The result is saved in `output\Scary_Roblox_Clips_<random>\`:

```text
Scary_Roblox_Clips_<random>\
  Scary_Roblox_Clips_<random>.mp4
  metadata.txt
  metadata.json
```

`metadata.txt` contains a copyable Gemini-generated YouTube title, description,
keyword tags, and hashtags. The hashtags are already included in the description.
`metadata.json` contains the same information in structured form and names the
video file. Gemini receives the
theme and clip labels to generate this metadata; it may incur an additional API
charge. Review the metadata and video, obtain reuse permission, and select the
audience and visibility yourself before publishing. The separate uploader does
not automatically import the metadata.

The finder stores its source clips separately in `get_data\output`. It selects
8–20-second videos and generates one- or two-word titles. It searches until
five accepted clips reach at least 60 seconds, replacing shorter choices if
needed. The renderer uses each complete clip. Search opens a dedicated TikTok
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
- `theme.title_colors` and `theme.rank_colors`: lists of hex RGB colors.

The combined command takes `clip_count` from `get_data\config.json` and uses
the requested search theme for the caption. Other video settings come from this
folder's `config.json`. When present, bundled `tools\ffmpeg.exe` and
`tools\ffprobe.exe` are used for their default command names; set an explicit
path to choose another executable.

The tool keeps original audio where present and inserts silence for clips
without an audio stream. It does not guarantee that clips contain speech.
Review the finished video and rights before publishing.
