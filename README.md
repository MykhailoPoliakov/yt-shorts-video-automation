# Video maker

From the repository root, run:

```powershell
py maker.py "Scary Roblox Clips"
```

The finder searches TikTok, reviews two frames per candidate with Gemini,
downloads the accepted clips, and renders a ranked video. The result is saved
as `video_creation\output\Scary_Roblox_Clips_<random>.mp4`. The finder also
keeps its downloaded clips and `info.json` in `video_finding\output`.

## Setup

Use Python 3.10+ and FFmpeg with `libx264` and AAC, including `ffprobe`. Create
and activate a virtual environment, then install the dependencies:

```powershell
py -m venv video_creation\.venv
.\video_creation\.venv\Scripts\Activate.ps1
py -m pip install -e .\video_creation -r .\video_finding\requirements.txt
py -m playwright install chromium
```

Add `GEMINI_API_KEY=your-key` to `video_finding\.env`. On first use, sign in
to TikTok or complete any challenge in the browser if prompted, then press
Enter in the terminal. The browser profile is stored locally in
`video_finding\.tiktok-browser-profile` and ignored by Git; it contains your
login session and should not be shared. TikTok can ask you to sign in again.

Set the number of clips in `video_finding\config.json` (default: 5; maximum
for the renderer: 10). Set output duration, resolution, fonts and FFmpeg paths
in `video_creation\config.json`. The integrated command uses the finder clip
count and the requested theme as the video caption.

Gemini sees only two frames per candidate; it can miss reactions or select
unsuitable clips. Videos are cut from their beginnings, so check the result and
obtain permission before publishing. See the finder and renderer READMEs for
more details.