# Maker

Maker connects the existing Windows uploader to the Python video pipeline.

## Run

First complete the [Python and browser setup](../README.md#quick-start). On
Windows 10/11 with .NET Framework 4.8, build from the repository root and run:

```powershell
.\maker_app\Source\Build.ps1
.\maker_app\Maker.exe
```

In the Shorts tab, enter a video count and an optional topic, then select
**Generate**. Videos are generated sequentially. Leave the topic empty for
automatically selected Roblox topics; a supplied topic is used for each video.
The log shows progress and the dedicated browser opens visibly; complete any
TikTok sign-in or verification yourself.
Generation can incur Gemini charges and can fail when TikTok restricts search
or downloads. The stop button terminates the generation process and its
children; an interrupted run may leave temporary files in the output folders.

Finished videos appear in the queue, including after stopping a batch or
restarting Maker. Select **Review & upload** on a video, choose a channel and
review the generated title, description, tags and video-frame thumbnail.
No extra AI call is used for the thumbnail. The video and metadata remain in `create_video\output`,
and source clips remain in `get_data\output`. Review the video and reuse rights.
Nothing is uploaded automatically. To publish, enable
YouTube Data API v3 in Google Cloud, create a desktop OAuth client and sign in
through the app. Review the result, select the audience and visibility, and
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
Legacy media tests require the optional `InstallMedia.ps1` tools.
`Source` contains the code and build scripts; keep it if you want to rebuild.
