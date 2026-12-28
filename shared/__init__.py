"""Code used by both downloaders and generators."""
import os
from pathlib import Path

# A project-local FFmpeg wins over other builds, even in terminals opened before PATH changed.
_tools = Path(__file__).resolve().parents[1] / "tools"
if _tools.is_dir():
    os.environ["PATH"] = str(_tools) + os.pathsep + os.environ.get("PATH", "")
