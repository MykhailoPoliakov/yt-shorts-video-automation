# yt-maker

For the combined TikTok search and rendering workflow, run
`py maker.py "Scary Roblox Clips"` from the repository root. See the root
README for setup.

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
- `average_duration_seconds`: target maximum duration of the entire video.
  Each clip is cut from its beginning to at most this value divided by
  `clip_count`. Short clips are not extended, so the video can be shorter.
- `width`, `height`, `fps`: output resolution and frame rate. Dimensions must
  be even. Portrait sizes are recommended.
- `fit`: `crop` fills the video area, while `contain` shows the entire frame
  with black bars.
- `show_clip_names`: reveal names from filenames as each clip plays; set to
  `false` for numbers only. The numeric prefix and separator are removed.
- `ffmpeg`, `ffprobe`: executable names or absolute paths.
- `video_codec`: FFmpeg H.264 encoder, normally `libx264`.
- `theme.font`: font name or path accessible to Pillow; the default is Arial
  Bold on Windows. Set this to a bold TrueType/OpenType font if unavailable.
- `theme.title_colors` and `theme.rank_colors`: lists of hex RGB colors.

The tool keeps original audio where present and inserts silence for clips
without an audio stream. It does not guarantee that clips contain speech.
Review the finished video and rights before publishing.
