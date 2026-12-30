import msvcrt
import shutil
import sqlite3
import subprocess
import time
import uuid
from pathlib import Path


def expect_count(monitor, sessions, count):
    result = subprocess.run(
        [str(monitor), "--live", str(sessions)], check=True, text=True, capture_output=True
    )
    expected = f"Live dashboard read {count} active turn(s)"
    if result.stdout.strip() != expected:
        raise AssertionError(f"Expected {expected!r}, got {result.stdout.strip()!r}")


def run(monitor, root):
    sessions = root / "sessions"
    locks = root / "thread-writer-locks"
    locks.mkdir()
    sessions.mkdir()
    thread = str(uuid.uuid4())
    older_thread = str(uuid.uuid4())
    now = int(time.time())
    with sqlite3.connect(root / "thread_history_1.sqlite", autocommit=True) as connection:
        connection.execute("PRAGMA journal_mode = WAL")
        connection.execute("""
            CREATE TABLE thread_turns (
                thread_id TEXT, rollout_ordinal INTEGER, status TEXT, started_at INTEGER
            )
        """)
        connection.executemany("INSERT INTO thread_turns VALUES (?, ?, ?, ?)", [
            (thread, 0, "inProgress", now),
            (older_thread, 0, "inProgress", now - 3600),
        ])
        expect_count(monitor, sessions, 1)

        legacy = sessions / f"rollout-{thread}.jsonl"
        legacy.write_text('{"type":"event_msg","payload":{"type":"task_started"}}\n')
        expect_count(monitor, sessions, 1)
        with (sessions / "rollout-legacy.jsonl").open("w") as separate:
            separate.write('{"type":"event_msg","payload":{"type":"task_started"}}\n')
        expect_count(monitor, sessions, 2)
        legacy.unlink()
        (sessions / "rollout-legacy.jsonl").unlink()

        connection.execute("INSERT INTO thread_turns VALUES (?, 1, 'completed', ?)", (thread, now))
        expect_count(monitor, sessions, 0)
        with (locks / (older_thread + ".lock")).open("w+b") as writer:
            msvcrt.locking(writer.fileno(), msvcrt.LK_NBLCK, 1)
            expect_count(monitor, sessions, 1)
        expect_count(monitor, sessions, 0)
    connection.close()


if __name__ == "__main__":
    build_dir = Path(__file__).resolve().parents[1] / "obj"
    monitor = build_dir / "MonitorTests.exe"
    fixture = build_dir / ("history-fixture-" + uuid.uuid4().hex)
    fixture.mkdir()
    try:
        run(monitor, fixture)
    finally:
        fixture.resolve().relative_to(build_dir.resolve())
        shutil.rmtree(fixture)
    print("History index tests passed.")
