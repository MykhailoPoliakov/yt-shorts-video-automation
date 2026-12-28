# Maker

Maker connects the existing Windows uploader to the Python video pipeline.

## Run

First complete the [Python and browser setup](../README.md#quick-start). On
Windows 10/11 with .NET Framework 4.8, build from the repository root and run:

```powershell
.\maker\Source\Build.ps1
.\maker\Maker.exe
```

## Settings: keys and sign-ins

**Settings** holds every key and sign-in. Each shows a status: green means the
service accepted it, red explains why not. Maker checks them when you open the
page; **Check all** checks again.

| Item | Needed for | Where it is stored |
| --- | --- | --- |
| OpenAI API key | Making Shorts and channel design | `.env` beside `Maker.exe` (plain text) |
| Google OAuth client JSON | Signing in and uploading | Encrypted for your Windows user |
| YouTube channels | Uploading and editing | Encrypted for your Windows user |
| YouTube Data API key (optional) | Public data only; it cannot upload | `.env` beside `Maker.exe` (plain text) |
| Cloud Translation key (optional) | Translated titles and descriptions | Encrypted for your Windows user |
| Instagram sign-in | Long meme videos | `downloaders\instagram\.instagram-browser-profile` |

Do not share or commit `.env`. The command-line tools read the same OpenAI key.
The OpenAI check confirms the key and model access, not your account balance.

The OAuth client JSON identifies the app to Google; your sign-in identifies you.
Add it once: enable YouTube Data API v3 in Google Cloud, create a **Desktop app**
client, download its JSON and drop it on the card. Or paste the whole JSON on one
line into `.env` as `GOOGLE_OAUTH_CLIENT_JSON={"installed":...}`; that line takes precedence.
Then **Sign in with Google** for each channel. Maker takes the channel name from
YouTube.

Desktop online generation uses Astra for topics, search queries, clip reviews,
metadata and scripts. Local offline rendering still works without an API key.

In **Shorts → Create**, enter a video count and an optional topic. Under
**Text style**, choose **Classic** (the original default), **Podium** (blue
heading and medals) or **Rush** (slanted type and a live rank counter).
The empty video pane previews the selected style with sample text. Select
**Generate** to use it for the entire batch. Existing videos are unchanged.
Videos are generated sequentially. Leave the topic empty for
automatically selected Roblox topics; a supplied topic is used for each video.
The log shows progress and the dedicated browser opens visibly; complete any
TikTok sign-in or verification yourself. The log starts in its short form. Turn
on **Detailed log** to see searches, clip decisions, AI requests and replies,
FFmpeg commands and error traces, with timestamps. You can switch at any time,
including during or after a run, and Maker remembers your choice. The log is
cleared when you start a new batch or close Maker. It can contain your topics
and local file paths, so check it before sharing.
Generation incurs OpenAI API usage and can fail when TikTok restricts search
or downloads. The stop button terminates the generation process and its
children; an interrupted run may leave temporary files in the output folders.
Online review sends source clips to OpenAI. Maker requests deletion after each
review and sets a one-hour file expiry. The generation dashboard counts model
requests in the Python pipeline, not separate channel design or editor calls.

Finished videos from every generator appear in the queue, including after stopping a batch or
restarting Maker. Select **Review & upload** on a video, choose a channel and
review the generated title, description, tags and video-frame thumbnail.
No extra AI call is used for the Shorts thumbnail. Videos and metadata remain in each
generator's `output\`, and source clips remain in each downloader's `output\`.
Review the video and reuse rights. Nothing is uploaded automatically.

## Long meme videos

Choose **Format → Long memes · 10–11 min** to make a landscape compilation from
[Instagram meme accounts](../downloaders/instagram/README.md). Sign in once on
**Settings → Instagram**; **Edit meme accounts** opens the account list. The
topic is optional. Review shows the description with chapters and preselects the
Entertainment category. See the [generator](../generators/yt_long_memes/README.md)
for the format and settings.

## Videos per channel theme

On **Channels**, give each channel a theme such as *Roblox obby* and a format,
then **Save theme**. A channel set to **Long memes** needs no theme. In **Shorts → Create**, **Generate for all channels** makes
the chosen number of videos for every channel that has a theme, after you
confirm. AI picks different topics within each theme, and each video is assigned
to its channel. Other settings come from the channel's saved profile. Channels
are processed one after another; if one falls short, the rest still run. All of
them share the daily AI limit and your Google project's YouTube quota.

**Quick** is the ranked format with three clips instead of five.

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

Review the result, select the audience and visibility, and confirm publication.
YouTube may restrict custom thumbnails for Shorts; errors are shown in the queue.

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

The automatic Python pipeline uses the FFmpeg in the repository's `tools\`
folder, or the one on PATH. The style previews are embedded in the executable.
After changing a design, run `..\..\.venv\Scripts\python.exe .\Styles\render.py`
from `Source` to refresh the samples before rebuilding.
Legacy media tests require the optional `InstallMedia.ps1` tools.
`Source` contains the code and build scripts; keep it if you want to rebuild.
