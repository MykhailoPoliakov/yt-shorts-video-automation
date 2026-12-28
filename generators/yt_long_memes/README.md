# Long meme videos

Makes 10–11 minute landscape compilations in the style of meme channels:

- The first meme starts at once (no intro), then hard cuts.
- Vertical memes are centred on black bars; captions on the source stay.
- A ~10 s "Thanks for watching" card with an arrow toward YouTube's end screen.
- An ALL-CAPS title, chapters, source credits, `#funny #instagram #memes`, a
  content disclaimer and category Entertainment.
- A full-frame face thumbnail.

## Make one

In Maker, choose **Format → Long memes** and press **Generate**, or save it as a
channel's format and use **Generate for all channels**. From the command line:

```powershell
.\.venv\Scripts\python.exe .\generators\yt_long_memes\maker.py -c 1
# Reuse downloaded memes, for example after a failed render:
.\.venv\Scripts\python.exe .\generators\yt_long_memes\maker.py --from-folder .\downloaders\instagram\output\reels-EXAMPLE
```

Sign in to Instagram first; see the
[downloader](../../downloaders/instagram/README.md). `--offline --from-folder`
renders without any AI calls.

One video uses two GPT requests: one names the video and chapters from the
post captions, one picks the thumbnail. No GPT watches the clips, so **watch the
video before uploading it**. Downloads and rendering take a while.

## Settings

[config.json](config.json) sets the length, chapter spacing, end-card text,
description lines and hashtags. Set `contact_email` to add a credit/removal
contact, and `logo` to a PNG (relative to this folder) for a corner logo like
the channel watermark.

Reusing other people's posts can lead to copyright claims, and YouTube may not
monetize compilations of reused content. You are responsible for permission.
