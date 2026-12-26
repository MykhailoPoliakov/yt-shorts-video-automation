# Shorts automation

Find clips, render a ranked Short, and review it for publication with the
Windows Maker application or the command line.

| Folder | Purpose |
| --- | --- |
| [get_data](get_data/README.md) | Search TikTok, review clips with GPT, and download them |
| [create_video](create_video/README.md) | Run the combined maker or render local clips |
| [maker_app](maker_app/README.md) | Generate, review and upload videos with Maker |

## Quick start

On Windows, install Python 3.10+ and FFmpeg with `libx264`, AAC and `ffprobe`.
From the repository root:

```powershell
py -m venv .\create_video\.venv
.\create_video\.venv\Scripts\Activate.ps1
py -m pip install -e .\create_video -r .\get_data\requirements.txt
py -m playwright install chromium
py .\create_video\maker.py "Scary Roblox Clips"
# Or plan 8 videos and confirm/edit the topics before searching:
py .\create_video\maker.py --auto -c 8 -q
```

All AI features use GPT-6.3 Astra and need an OpenAI API key. Save it in Maker's
**Settings**, or add `OPENAI_API_KEY=your-key` to `maker_app\.env`; the command
line and Maker share that file. An `OPENAI_API_KEY` environment variable takes
precedence on the command line.
The finder
starts a dedicated TikTok browser in the background. Use `-b` for a visible
window and `-v` for detailed logs. See [batch options](create_video/README.md#find-clips-and-render).
If TikTok asks, sign in or complete its
verification yourself. TikTok may still restrict individual downloads.
Each run creates a uniquely named folder in `create_video\output`
containing the finished MP4, `metadata.txt` for copying, and structured
`metadata.json` (title, description, tags and hashtags). Clip count is
configured in `get_data\config.json`; video settings are in
`create_video\config.json`.

If upgrading from the previous folder layout, restart terminals to pick up the
updated FFmpeg PATH. In VS Code, select `create_video\.venv\Scripts\python.exe`
as the Python interpreter if the old interpreter is still selected.

To use the desktop interface, build and run `maker_app\Maker.exe`
as described in [Maker setup](maker_app/README.md). Generate one or more
videos, then open a finished video from the queue to review and publish it.
Maker never uploads without your confirmation.

The command-line maker does **not** upload automatically. The
finder selects 8–20-second videos until five clips reach at least 60 seconds;
GPT checks English speech and screen text, screens for child suitability,
and generates short labels, an on-screen heading and a distinct YouTube title.
The renderer uses each complete video and
keeps the entire picture visible. Review the result and obtain permission
before publishing. Select the audience and visibility yourself.
