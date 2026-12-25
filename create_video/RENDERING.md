# Local rendering and narration

The default is unchanged: a countdown using full clips in filename order, the
original soundtrack (or silence if missing), no speech synthesis, no subtitles
and one encoder. The first clip is the lowest rank; the last is number one.
The `yt-maker` entry point does not search online, contact Gemini or upload.

After upgrading an existing editable install, refresh it once from the repository
root so the new local commentary module is included:

```powershell
.\create_video\.venv\Scripts\python.exe -m pip install -e .\create_video
.\create_video\.venv\Scripts\yt-maker.exe --help
```

Put your own or licensed files into [content](./content/). Use names like
`01-First_jump.mp4`, `02-Detour.mp4`, `03-Finish.mp4`. For example:

```powershell
.\create_video\.venv\Scripts\yt-maker.exe "Three Obby Saves" --format quick --text-style rush --smart-order --dynamic --normalize --workers 2
```

| Option | Effect |
| --- | --- |
| `--format ranked` | Default countdown. The standalone command takes `clip_count` from the configuration. |
| `--format quick` | Three whole clips of 8–18 seconds each, at least 25 seconds in total. The output must be 25–55 seconds; files are never cut to fit. |
| `--format story` | A chronological chapter header, current scene title and progress instead of a leaderboard. Standalone: set `clip_count` to the number of scenes. Combined Maker: three scenes. |
| `--smart-order` | Estimate motion and contrast over a rolling one-second window, sampling 4 fps for up to 180 seconds per clip; place the strongest action last. Ties keep their input order. This heuristic does not judge the story, quality or rights. Incompatible with Story. |
| `--dynamic` | Slide the graphics into place at each cut and animate a time strip. Gameplay itself is neither zoomed nor sped up. |
| `--normalize` | Apply FFmpeg loudness normalization (target −16 LUFS, −1.5 dBTP) to individual audio sources before mixing. This is not a two-pass master. |
| `--mute-source` | Discard all original audio, including speech. Without narration the audio track is silent. Muting does not establish video rights. |
| `--narrate` | Speak each commentary line locally using Windows System.Speech. Reduce the source level while speaking and restore it afterwards. |
| `--subtitles` | Burn in short commentary phrases using FFmpeg with libass. With narration, use speech progress events where available; otherwise distribute the text over the scene. Not transcription of the original audio. |
| `--workers 1` to `--workers 4` | Encode segments of one video concurrently. Concatenation stays in playback order. Batch videos still run sequentially. Start with one on low-memory machines. |

## Write your own commentary

Copy [config.json](./config.json) to a local configuration file, change
`clip_count` to 3, and add a `narration` array with one short line per input file
in filename order. For example, these **fields** go inside your existing JSON
object:

```json
{
  "clip_count": 3,
  "voice_language": "en-US",
  "narration": [
    "The first jump looks easy until the platform moves.",
    "Taking the side route buys an extra second.",
    "That last landing wins it by a step."
  ]
}
```

```powershell
.\create_video\.venv\Scripts\yt-maker.exe "The Moving Platform" --config .\create_video\local.json --format story --narrate --subtitles --mute-source
```

Without a script, the standalone renderer uses clip names. Smart ordering also
moves the corresponding lines. The [combined maker](./README.md) supplies
commentary from metadata or offline source labels and context. Review each
line against the action before publishing. The same render switches work with
the combined command; use its CLI or Maker controls for per-run overrides.

Windows PowerShell and a matching **desktop** voice are needed only for
narration. The default is `en-US`; set `voice_language` to an installed culture
such as `ru-RU` for your own Russian script. Speech is never sent to an online
TTS service. If a line cannot fit without going faster than 1.5×, the render
stops and identifies the line to shorten. Existing outputs are not overwritten.

To run the renderer tests including a real local voice:

```powershell
Set-Location .\create_video
$env:TEST_VOICE_LANGUAGE = 'en-US'
.\.venv\Scripts\python.exe -m unittest -v test_yt_maker test_offline_render
```

The offline integration test stages a temporary project, generates synthetic
clips and invokes the real Maker CLI for all three formats. It checks hashes,
thumbnail dimensions, media streams, usage and planner replay protection.
It never uses your channels, inputs, saved credentials, history or output folders.
