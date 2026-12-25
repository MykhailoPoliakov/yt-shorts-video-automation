"""Workspace-wide, crash-safe accounting and clip history (stdlib only)."""
from contextlib import closing, contextmanager
from contextvars import ContextVar
from datetime import datetime
from decimal import Decimal
import json
import logging
import shutil
import sqlite3
import time
import uuid


class FinderError(Exception):
    pass


_active = ContextVar("maker_attempt", default=None)


def _micros(value):
    if value is None:
        return None
    amount = Decimal(str(value)) * 1_000_000
    if not amount.is_finite() or not 1 <= amount <= 10**12 or int(amount) != amount:
        raise FinderError("USD settings must be positive, with at most six decimal places.")
    return int(amount)


def validate_budget(config):
    count = config.get("daily_ai_calls", 600)
    if type(count) is not int or not 0 <= count <= 100000:
        raise FinderError("daily_ai_calls must be an integer between 0 and 100000.")
    for field in ("estimated_usd_per_call", "daily_budget_usd"):
        if config.get(field) is not None and type(config[field]) not in (int, float):
            raise FinderError(f"{field} must be a positive number or null.")
        _micros(config.get(field))
    if config.get("daily_budget_usd") and not config.get("estimated_usd_per_call"):
        raise FinderError("daily_budget_usd requires estimated_usd_per_call.")


def _usd(micros):
    return None if micros is None else micros / 1_000_000


class Attempt:
    def __init__(self, root, db, config, stage, channel_id):
        self.root = root
        self.db = db
        self.id = uuid.uuid4().hex
        self.started = time.monotonic()
        self.limit = config.get("daily_ai_calls", 600)
        self.price = _micros(config.get("estimated_usd_per_call"))
        self.budget = _micros(config.get("daily_budget_usd"))
        self.calls = 0
        db.executescript("""
            CREATE TABLE IF NOT EXISTS attempts (
                bundle_id TEXT PRIMARY KEY, channel_id TEXT, stage TEXT, status TEXT,
                started_at TEXT, elapsed_seconds REAL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS charges (bundle_id TEXT, day TEXT, micros INTEGER);
            CREATE INDEX IF NOT EXISTS by_day ON charges(day, bundle_id);
            CREATE TABLE IF NOT EXISTS clips (
                video_id TEXT, sha256 TEXT, visual TEXT, PRIMARY KEY(video_id, sha256));
        """)
        # A separate OS-backed exclusive lock is held for this attempt. Earlier
        # 'running' rows can only belong to an interrupted invocation.
        with db:
            db.execute("UPDATE attempts SET status='failed' WHERE status='running'")
            db.execute("INSERT INTO attempts VALUES (?,?,?,'running',?,0)",
                       (self.id, channel_id, stage, datetime.now().astimezone().isoformat()))
        self.snapshot()

    def reserve(self):
        day = datetime.now().date().isoformat()
        with self.db:
            self.db.execute("BEGIN IMMEDIATE")
            count, spent = self.db.execute(
                "SELECT COUNT(*), COALESCE(SUM(COALESCE(micros,?)),0) FROM charges WHERE day=?",
                (self.price, day)).fetchone()
            if count >= self.limit:
                raise FinderError("Daily Gemini request limit reached (daily_ai_calls).")
            if self.budget is not None and spent + self.price > self.budget:
                raise FinderError("Daily estimated Gemini budget reached (daily_budget_usd).")
            self.db.execute("INSERT INTO charges VALUES (?,?,?)", (self.id, day, self.price))
        # Reserve before network I/O; a timeout or crash is not a free retry.
        self.calls += 1
        self.snapshot()

    def metrics(self):
        return {"ai_calls": self.calls, "cost_usd": _usd(
                    self.calls * self.price if self.price is not None else None),
                "elapsed_seconds": round(time.monotonic() - self.started, 3)}

    def finish(self, status):
        with self.db:
            self.db.execute("UPDATE attempts SET status=?,elapsed_seconds=? WHERE bundle_id=?",
                            (status, self.metrics()["elapsed_seconds"], self.id))
        self.snapshot()

    def snapshot(self):
        """Publish a replace-only dashboard view; SQLite remains authoritative."""
        day = datetime.now().date().isoformat()
        rows = self.db.execute("""
            SELECT a.*, COUNT(c.bundle_id) ai_calls,
              CASE WHEN COUNT(c.micros)=COUNT(c.bundle_id) THEN COALESCE(SUM(c.micros),0) END AS micros
            FROM attempts a LEFT JOIN charges c ON a.bundle_id=c.bundle_id AND c.day=?
            WHERE substr(started_at,1,10)=? OR c.bundle_id IS NOT NULL
            GROUP BY a.bundle_id ORDER BY started_at DESC
        """, (day, day))
        attempts = []
        total = 0 if self.price is not None else None
        for row in rows:
            record = dict(row)
            amount = record.pop("micros")
            if amount is None:
                total = None
            elif total is not None:
                total += amount
            record["cost_usd"] = _usd(amount if record["ai_calls"] or self.price else None)
            if record["status"] == "running":
                record["elapsed_seconds"] = self.metrics()["elapsed_seconds"]
            attempts.append(record)
        summary = {
            "date": day, "daily_ai_calls": self.limit, "daily_budget_usd": _usd(self.budget),
            "ai_calls": sum(item["ai_calls"] for item in attempts), "cost_usd": _usd(total),
            "completed": sum(a["stage"] == "render" and a["status"] == "completed" for a in attempts),
            "failed": sum(a["status"] == "failed" for a in attempts), "attempts": attempts,
        }
        dest = self.root / ".maker" / "usage.json"
        temp = dest.with_suffix(".tmp")
        try:
            temp.write_text(json.dumps(summary, ensure_ascii=False), encoding="utf-8")
            temp.replace(dest)
        except OSError as error:
            logging.warning("Dashboard unavailable; usage saved in SQLite: %s", error)

    def remember(self, records):
        with self.db:
            self.db.executemany("""
                INSERT INTO clips VALUES(?,?,?) ON CONFLICT(video_id,sha256) DO UPDATE SET
                    visual=COALESCE(excluded.visual,clips.visual)
            """, [(r.get("video_id") or "", r.get("sha256") or "", r.get("visual"))
                  for r in records if r.get("video_id") or r.get("sha256")])


@contextmanager
def attempt(root, config, stage, channel_id=""):
    """Only one generator may use the persistent TikTok profile and stage files."""
    if _active.get() is not None:
        yield _active.get()  # Finder called by the combined maker.
        return
    validate_budget(config)
    folder = root / ".maker"
    folder.mkdir(parents=True, exist_ok=True)
    try:
        with closing(sqlite3.connect(folder / "runner.sqlite", timeout=0)) as lock:
            try:
                lock.execute("BEGIN EXCLUSIVE")
            except sqlite3.OperationalError as error:
                raise FinderError("Cannot lock Maker; check for another running generator.") from error
            with closing(sqlite3.connect(folder / "ledger.sqlite")) as db:
                db.row_factory = sqlite3.Row
                current = Attempt(root, db, config, stage, channel_id)
                token = _active.set(current)
                status = "failed"
                try:
                    yield current
                    status = "completed"
                finally:
                    _active.reset(token)
                    current.finish(status)
    except sqlite3.Error as error:
        raise FinderError(f"Cannot access local Maker history: {error}") from error


def reserve_call():
    if _active.get() is not None:
        _active.get().reserve()


@contextmanager
def staging(output, job):
    """Remove only our marked, interrupted workspaces; never finished bundles."""
    output = output.resolve()
    for stale in output.glob(".maker-tmp-*"):
        marker = stale / ".owner"
        try:
            if (stale.resolve().parent == output and stale.resolve() == stale
                    and not marker.is_symlink() and marker.is_file()
                    and job.db.execute("SELECT 1 FROM attempts WHERE bundle_id=? AND status='failed'",
                                       (stale.name.removeprefix(".maker-tmp-"),)).fetchone()
                    and marker.read_bytes() == stale.name.encode("ascii")):
                shutil.rmtree(stale)
        except OSError as error:
            logging.warning("Could not clean interrupted workspace: %s", error)
    path = output / (".maker-tmp-" + job.id)
    path.mkdir()
    try:
        (path / ".owner").write_text(path.name, encoding="ascii")
        yield path
    finally:
        shutil.rmtree(path)
