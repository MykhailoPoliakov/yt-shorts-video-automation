# Instagram meme downloader

Collects popular meme reels from the accounts in [accounts.txt](accounts.txt).
The [long meme generator](../../generators/yt_long_memes/README.md) uses it.

## Sign in once

In Maker, open **Settings → Instagram → Sign in to Instagram**, or run from the
repository root:

```powershell
.\.venv\Scripts\python.exe .\downloaders\instagram\instagram_finder.py --login
```

The session is kept in `.instagram-browser-profile` here. Do not share or commit
it. Instagram restricts accounts that automate, so use a spare account.

## How memes are chosen

No AI is used here, so this costs nothing:

- Up to `max_accounts_per_run` accounts are picked at random each run.
- Each reel is scored by its views against that account's median, and only
  above-median reels are considered (`min_score`).
- Adverts and promotions (`blocked_words`), posts under `min_likes`, clips
  outside the length range, and posts whose comments call them ads are skipped.
- Laughing comments (💀 😭 😂, "lmao") raise a reel's score.
- Footage already used in an earlier video is skipped, by ID, file and picture.

Settings are in [config.json](config.json). Accounts that cannot be read are
reported in the log; replace them in `accounts.txt`.

## API

```python
from downloaders.instagram import instagram_finder
folder = instagram_finder.collect_memes(config, accounts, seconds_needed, job)
```

`folder` contains `1.mp4`, `2.mp4`… and `info.json` with each clip's account,
link, caption, likes and score.
