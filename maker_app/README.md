# Maker

Maker connects the existing Windows uploader to the Python video pipeline.

## Run

First complete the [Python and browser setup](../README.md#quick-start). On
Windows 10/11 with .NET Framework 4.8, build from the repository root and run:

```powershell
.\maker_app\Source\Build.ps1
.\maker_app\Maker.exe
```

In **Settings → GPT-6.3 Astra**, paste an OpenAI API key and click **Save key**.
Maker reads and writes `OPENAI_API_KEY` in the local `.env` beside `Maker.exe`.
This is a plain-text file: do not share or commit it. The YouTube key is separate.
Desktop online generation uses Astra for topics, search queries, clip reviews,
metadata and scripts. It does not need a Gemini key. Local offline rendering
still works without an API key.

In **Shorts → Create**, enter a video count and an optional topic. Under
**Text style**, choose **Classic** (the original default), **Podium** (blue
heading and medals) or **Rush** (slanted type and a live rank counter).
The empty video pane previews the selected style with sample text. Select
**Generate** to use it for the entire batch. Existing videos are unchanged.
Videos are generated sequentially. Leave the topic empty for
automatically selected Roblox topics; a supplied topic is used for each video.
The log shows progress and the dedicated browser opens visibly; complete any
TikTok sign-in or verification yourself.
Generation incurs OpenAI API usage and can fail when TikTok restricts search
or downloads. The stop button terminates the generation process and its
children; an interrupted run may leave temporary files in the output folders.
Online review sends source clips to OpenAI. Maker requests deletion after each
review and sets a one-hour file expiry. The generation dashboard counts model
requests in the Python pipeline, not separate channel design or editor calls.

Finished videos appear in the queue, including after stopping a batch or
restarting Maker. Select **Review & upload** on a video, choose a channel and
review the generated title, description, tags and video-frame thumbnail.
No extra AI call is used for the thumbnail. The video and metadata remain in `create_video\output`,
and source clips remain in `get_data\output`. Review the video and reuse rights.
Nothing is uploaded automatically.

## Channels

Enter a topic such as **Roblox moments**, select the audience language and
click **Generate kit**. GPT-6.3 Astra drafts the name, handle, description,
keywords and visual direction. With **Avatar + banner** checked, Maker also
requests two images from GPT Image Flare using the same API key. Image access
and usage are billed separately from text. You can generate either image again.

Edit the draft and use **Copy** or **Save kit** (choose a new folder name)
to keep the text and JPEG files. Drafts are in memory until you save them.
Use **Studio** to set your name, handle and avatar manually; a proposed handle
is not a guarantee of availability.

Select a signed-in channel and choose **Review & apply** to confirm the checked
description, keywords, banner and optional video watermark. Optional language,
country and trailer ID are left alone when blank. The watermark uses the avatar
from the beginning of playback; it does not change the profile picture. Each
YouTube write is separate. If a later write fails, check Studio before retrying.

For public YouTube data, paste a YouTube Data API v3 key in **Channels** and
select **Save key**. Maker automatically reads `YOUTUBE_API_V3` from the
`.env` beside `Maker.exe`. The file stores the key in plain text; keep it private.
**Check key** requests public video categories without signing in. **Replace key**
and **Remove** change only this setting.

An API key cannot identify or authorize a channel. To publish, expand
**Connect a channel for editing and uploads**, enable YouTube Data API v3 in Google Cloud,
select a desktop OAuth client JSON and sign in with Google. No API key is
required for this flow. Review the result, select the audience and visibility, and
confirm publication. YouTube may restrict custom thumbnails for Shorts;
errors are shown in the queue.

Existing channel and queue data remains under `%LOCALAPPDATA%\KadrPublisher`;
the name is retained for compatibility.

## Scheduling

Scheduled
uploads require the PC and Maker to remain running until YouTube confirms the
schedule. Closing Maker stops its local timer.

The calendar and history show local records, not a live guarantee that a video
became public. Verify the actual status in YouTube Studio; removing a local
record does not cancel a YouTube schedule. Real uploads and publishing have
not been verified by the local tests.

Earlier development plans and outstanding publication-safety concerns are
preserved in [docs](docs/plan.txt). These historical files may refer to the
old application name or paths.

## Build and test

In PowerShell, from `Source`:

```powershell
.\Build.ps1 -Tests
```

The automatic Python pipeline uses the FFmpeg configured in `create_video`.
The style previews are embedded in the executable. After changing a design,
run `..\..\create_video\.venv\Scripts\python.exe .\Styles\render.py` from
`Source` to refresh the samples before rebuilding.
Legacy media tests require the optional `InstallMedia.ps1` tools.
`Source` contains the code and build scripts; keep it if you want to rebuild.
