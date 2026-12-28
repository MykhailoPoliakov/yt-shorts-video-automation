"""Local voice tracks and timed captions. No shell interpolation of script text."""

import json
import os
import re
import subprocess
from dataclasses import dataclass
from pathlib import Path


@dataclass(frozen=True)
class Track:
    audio: Path | None = None
    seconds: float = 0
    speed: float = 1
    captions: Path | None = None


# Use one Windows PowerShell process for the batch. 16 kHz mono keeps the
# SpeechSynthesizer progress-event timebase aligned with the actual PCM.
_SYNTHESIZE = r"""
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Speech
$request = Get-Content -LiteralPath 'lines.json' -Raw -Encoding UTF8 | ConvertFrom-Json
$speech = New-Object System.Speech.Synthesis.SpeechSynthesizer
try {
    $voice = $speech.GetInstalledVoices() | Where-Object {
        $_.Enabled -and $_.VoiceInfo.Culture.Name -eq $request.language
    } | Select-Object -First 1
    if (!$voice) { throw "Install a Windows desktop speech voice for $($request.language)." }
    $speech.SelectVoice($voice.VoiceInfo.Name)
    $format = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(16000,16,1)
    for ($i = 0; $i -lt $request.lines.Count; $i++) {
        $out = [IO.File]::Open((Join-Path $PWD "voice-$i.pcm"), [IO.FileMode]::CreateNew)
        try {
            $speech.SetOutputToAudioStream($out, $format)
            Register-ObjectEvent -InputObject $speech -EventName SpeakProgress -SourceIdentifier "clip-$i"
            $speech.Speak([string]$request.lines[$i])
            $speech.SetOutputToNull()
            Unregister-Event -SourceIdentifier "clip-$i"
            $marks = @(Get-Event -SourceIdentifier "clip-$i" -ErrorAction SilentlyContinue | ForEach-Object {
                @{position=$_.SourceEventArgs.CharacterPosition; seconds=$_.SourceEventArgs.AudioPosition.TotalSeconds}
            })
            ConvertTo-Json -InputObject $marks -Compress | Set-Content -Encoding ASCII "marks-$i.json"
        } finally { $out.Dispose() }
    }
} finally { $speech.Dispose() }
"""


def _synthesize(lines, language, workdir):
    executable = Path(os.environ.get("SystemRoot", "C:/Windows")) / "System32/WindowsPowerShell/v1.0/powershell.exe"
    if not executable.is_file():
        raise ValueError("Narration needs Windows PowerShell and a desktop speech voice.")
    (workdir / "lines.json").write_text(json.dumps({"lines": lines, "language": language}), encoding="utf-8")
    try:
        subprocess.run(
            [str(executable), "-NoProfile", "-NonInteractive", "-Command", _SYNTHESIZE],
            cwd=workdir, check=True, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE,
            timeout=30 + 10 * len(lines),
        )
    except subprocess.TimeoutExpired as error:
        raise ValueError("Windows speech timed out. Check the installed desktop voice.") from error
    except subprocess.CalledProcessError as error:
        message = error.stderr.decode("utf-8", errors="replace").strip()
        raise ValueError(f"Windows speech failed for {language}: {message[:500]}") from error


def _timestamp(seconds):
    minutes, cs = divmod(round(seconds * 100), 6000)
    return f"{minutes // 60}:{minutes % 60:02}:{cs // 100:02}.{cs % 100:02}"


def _captions(text, track, positions, width, height, destination):
    # Keep words grouped into short phrases. Speech offsets are UTF-16 indices
    # on Windows, not Python codepoint indices. Fall back to proportional timing
    # for captions without voice or a voice that provides no word events.
    groups = []
    for match in re.finditer(r"\S+", text):
        if not groups or match.end() - groups[-1][0] > 28 or len(groups[-1][1]) >= 5:
            groups.append((match.start(), []))
        groups[-1][1].append(match.group())
    starts = [0]
    for offset, _ in groups[1:]:
        character = len(text[:offset].encode("utf-16-le")) // 2
        starts.append(positions.get(character, track.seconds * offset / len(text)))
    starts.append(track.seconds)
    if any(b <= a for a, b in zip(starts, starts[1:])):
        starts = [track.seconds * offset / len(text) for offset, _ in groups] + [track.seconds]
    font = max(8, round(min(width * .059, height * .04)))
    margin = round(width * .115)
    body = [
        "[Script Info]", "ScriptType: v4.00+", f"PlayResX: {width}", f"PlayResY: {height}",
        "ScaledBorderAndShadow: yes", "[V4+ Styles]",
        "Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, "
        "Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, "
        "Alignment, MarginL, MarginR, MarginV, Encoding",
        f"Style: Main,Arial,{font},&H00FFFFFF,&H00FFFFFF,&H00000000,&H70000000,"
        f"-1,0,0,0,100,100,0,0,1,{max(1, round(font * .072))},1,2,{margin},{margin},{round(height * .18)},1",
        "[Events]", "Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text",
    ]
    for (_, words), start, end in zip(groups, starts, starts[1:]):
        # Do not let generated text introduce ASS tags, newlines or overrides.
        phrase = " ".join(words).translate(str.maketrans({"{": "(", "}": ")", "\\": "/"}))
        body.append(f"Dialogue: 0,{_timestamp(start)},{_timestamp(end)},Main,,0,0,0,,{phrase}")
    destination.write_text("\n".join(body) + "\n", encoding="utf-8")


def prepare(config, lines, durations, workdir):
    """Create one fully-local track per scene before starting worker threads."""
    if not isinstance(lines, list) or len(lines) != len(durations) or not all(
        isinstance(line, str) and line.strip() and len(line) <= 500 for line in lines
    ):
        raise ValueError("narration needs one nonempty line of up to 500 characters per clip.")
    lines = [" ".join(line.split()) for line in lines]
    if config.get("narrate"):
        _synthesize(lines, config.get("voice_language", "en-US"), workdir)
    tracks = []
    for index, (text, duration) in enumerate(zip(lines, durations)):
        pcm = None
        speed = 1
        seconds = duration
        positions = {}
        if config.get("narrate"):
            pcm = workdir / f"voice-{index}.pcm"
            seconds = pcm.stat().st_size / 32000
            if seconds <= 0:
                raise ValueError(f"Voice returned empty audio for clip {index + 1}.")
            speed = max(1, seconds / (duration * .97))
            if speed > 1.5:
                raise ValueError(f"Shorten narration for clip {index + 1}; speech would be cut off.")
            seconds /= speed
            marks = json.loads((workdir / f"marks-{index}.json").read_text(encoding="ascii"))
            positions = {m["position"]: m["seconds"] / speed for m in marks}
        captions = workdir / f"captions-{index}.ass" if config.get("subtitles") else None
        track = Track(pcm, seconds, speed, captions)
        if captions:
            _captions(text, track, positions, config["width"], config["height"], captions)
        tracks.append(track)
    return tracks
