# YouTube video automation

Download clips, generate videos and review, upload and schedule them with the
Windows Maker application.

```text
downloaders/          content sources, each saving clips plus an info.json
  tiktok/             themed TikTok clips, checked by GPT
  instagram/          popular meme reels from accounts you list
generators/           video formats, each writing to its own output/
  yt_shorts_top_five/ ranked, quick and story Shorts
  yt_long_memes/      10-11 minute landscape meme compilations
maker/                desktop app: sign-ins, generation, review and upload
shared/               GPT access, settings, history and the daily AI budget
```

| Folder | Details |
| --- | --- |
| [downloaders/tiktok](downloaders/tiktok/README.md) | TikTok search and clip review |
| [downloaders/instagram](downloaders/instagram/README.md) | Instagram sign-in and meme accounts |
| [generators/yt_shorts_top_five](generators/yt_shorts_top_five/README.md) | Ranked Shorts |
| [generators/yt_long_memes](generators/yt_long_memes/README.md) | Long meme videos |
| [maker](maker/README.md) | Generate, review and upload videos |

## Quick start

On Windows, install Python 3.10+ and FFmpeg with `libx264`, AAC and `ffprobe`
(or put `ffmpeg.exe` in a `tools\` folder here). From the repository root:

```powershell
py -m venv .venv
.\.venv\Scripts\python.exe -m pip install -e .
.\.venv\Scripts\python.exe -m playwright install chromium
.\maker\Source\Build.ps1
.\maker\Maker.exe
```

All AI features use GPT-6.3 Astra and need an OpenAI API key. Save it in Maker's
**Settings**, or add `OPENAI_API_KEY=your-key` to `maker\.env`; the command line
and Maker share that file. An `OPENAI_API_KEY` environment variable takes
precedence on the command line.

The command-line generators:

```powershell
.\.venv\Scripts\python.exe .\generators\yt_shorts_top_five\maker.py "Scary Roblox Clips"
.\.venv\Scripts\python.exe .\generators\yt_shorts_top_five\maker.py --auto -c 8 -q
.\.venv\Scripts\python.exe .\downloaders\instagram\instagram_finder.py --login
.\.venv\Scripts\python.exe .\generators\yt_long_memes\maker.py
```

Each video gets its own folder in the generator's `output\`, with the MP4,
thumbnail, `metadata.txt` for copying and `metadata.json` for Maker. Nothing is
uploaded automatically: review each video in Maker, confirm you have
permission for its footage and choose audience and visibility yourself.

Run all tests from the repository root:

```powershell
.\.venv\Scripts\python.exe -m unittest discover -p "test_*.py"
.\maker\Source\Build.ps1 -Tests
```
