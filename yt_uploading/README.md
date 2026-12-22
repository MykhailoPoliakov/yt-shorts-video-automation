# YouTube uploading · Kadr

This folder contains the existing **Kadr** Windows application. It is separate
from the Python maker; creating a video does not automatically upload it.

## Run

Open `Kadr_2.exe` on Windows 10/11 with .NET Framework 4.8. To publish, enable
YouTube Data API v3 in Google Cloud, create a desktop OAuth client and sign in
through the app. Review the selected channel, title, audience and visibility
before confirming a publication.

For detailed Russian instructions, see [Kadr_2_RU.txt](Kadr_2_RU.txt). Local
profile data is stored under `%LOCALAPPDATA%\KadrPublisher`.

## Build and media tools

In PowerShell, from `Source`:

```powershell
.\InstallMedia.ps1
.\Build.ps1 -Tests -MediaTests
```

The installer downloads FFmpeg and whisper.cpp into this folder's `Tools`
directory. The existing app also includes editing features; keep the tools
beside the executable when using those features.
