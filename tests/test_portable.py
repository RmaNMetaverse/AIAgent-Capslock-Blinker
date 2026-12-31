import fcntl
import json
import os
import queue
import shutil
import sqlite3
import subprocess
import sys
import tempfile
import threading
import time
import uuid
from pathlib import Path


def run_tests(worker, root):
    codex = root / ".codex"
    sessions = codex / "sessions"
    sessions.mkdir(parents=True)
    locks = codex / "thread-writer-locks"
    locks.mkdir()
    local_bin = root / ".local" / "bin"
    local_bin.mkdir(parents=True)
    for name in ("claude", "agy", "grok", "grok-build"):
        command = local_bin / name
        command.write_text("#!/bin/sh\n")
        command.chmod(0o755)
    claude = root / ".claude" / "settings.json"
    claude.parent.mkdir()
    original = {"theme": "dark", "hooks": {"Stop": [{"hooks": [{"command": "user-hook"}]}]}}
    claude.write_text(json.dumps(original))
    env = dict(os.environ, HOME=str(root), XDG_STATE_HOME=str(root / "state"), CODEX_HOME=str(codex))
    for var in ("CLAUDE_CONFIG_DIR", "GROK_HOME", "GROK_HOOK_EVENT"):
        env.pop(var, None)
    # Exercise executable paths containing apostrophes and spaces with the agent's actual shell.
    copied = root / "tester’s ' agent helper"
    shutil.copy2(worker, copied)
    agent_configs = [
        (claude, "hooks", "UserPromptSubmit", "Stop", {"session_id": "claude", "prompt_id": "1"}),
        (root / ".gemini/config/hooks.json", "codex-caps-lock", "PreInvocation", "Stop",
         {"conversationId": "agy"}),
        (root / ".grok/hooks/codex-caps-lock.json", "hooks", "UserPromptSubmit", "StopCancelled",
         {"sessionId": "grok"}),
        (root / ".cursor/hooks.json", "hooks", "beforeSubmitPrompt", "stop", {"conversation_id": "desktop"}),
    ]

    def hook(index, start, payload=None):
        path, group, begin, end, default_payload = agent_configs[index]
        handler = json.loads(path.read_text())[group][begin if start else end][-1]
        if "hooks" in handler:
            handler = handler["hooks"][0]
        reply = subprocess.run(
            ["/bin/sh", "-c", handler["command"]], env=env, input=json.dumps(payload or default_payload),
            capture_output=True, check=True, text=True, timeout=15,
        )
        assert json.loads(reply.stdout) == ({"continue": True} if index == 3 and start else {})

    class Monitor:
        def __enter__(self):
            self.child = subprocess.Popen([copied], env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)
            self.lines = queue.Queue()
            self.reader = threading.Thread(target=self.read, daemon=True)
            self.reader.start()
            return self

        def read(self):
            try:
                for line in self.child.stdout:
                    self.lines.put(json.loads(line))
            finally:
                self.lines.put(None)

        def wait(self, predicate):
            deadline = time.monotonic() + 20
            state = None
            try:
                while True:
                    state = self.lines.get(timeout=max(0, deadline - time.monotonic()))
                    assert state is not None and "error" not in state, state
                    if predicate(state):
                        return state
                    if time.monotonic() > deadline:
                        raise queue.Empty
            except queue.Empty:
                raise AssertionError(f"Expected monitor state did not arrive. Last state: {state}") from None

        def send(self, command):
            self.child.stdin.write(command + "\n")
            self.child.stdin.flush()

        def __exit__(self, *_):
            if self.child.poll() is None:
                self.send("quit")
            try:
                assert self.child.wait(timeout=10) == 0
            except subprocess.TimeoutExpired:
                self.child.kill()
                self.child.wait()
                raise
            finally:
                self.reader.join(timeout=5)
                self.child.stdin.close()
                self.child.stdout.close()

    with Monitor() as monitor:
        monitor.wait(lambda s: s["ready"] and all(label.endswith("Configured") for label in s["agents"]))
        assert json.loads(claude.with_suffix(".json.capslock-backup").read_text()) == original
        duplicate = subprocess.run([copied], env=env, input="", text=True, capture_output=True, timeout=10)
        assert duplicate.returncode == 1 and "already running" in duplicate.stdout
        for index in range(4):
            hook(index, True)
        monitor.wait(lambda s: s["active"] == 4 and s["light"] is True)
        monitor.wait(lambda s: s["light"] is False)
        hook(0, False, {"session_id": "claude", "prompt_id": "stale"})
        monitor.wait(lambda s: s["active"] == 4 and s["light"] is True)
        monitor.send("pause")
        monitor.wait(lambda s: s["paused"] and s["light"] is None)
        monitor.send("speed 500")
        monitor.wait(lambda s: s["cycle"] == 500)
        monitor.send("test")
        monitor.wait(lambda s: s["testing"] and s["light"] is True)
        monitor.send("pause")
        monitor.wait(lambda s: not s["paused"] and not s["testing"])
        for index in range(4):
            hook(index, False)
        monitor.wait(lambda s: s["active"] == 0 and s["light"] is None)

        rollout = sessions / "rollout-cli.jsonl"
        rollout.write_text('{"type":"event_msg","payload":{"type":"task_started"}}\n')
        monitor.wait(lambda s: s["active"] == 1)
        rollout.unlink()
        monitor.wait(lambda s: s["active"] == 0)

        thread = str(uuid.uuid4())
        with sqlite3.connect(codex / "thread_history_1.sqlite", isolation_level=None) as db:
            db.execute("PRAGMA journal_mode=WAL")
            db.execute("CREATE TABLE thread_turns (thread_id TEXT, rollout_ordinal INTEGER, status TEXT, started_at INTEGER)")
            with (locks / f"{thread}.lock").open("w") as writer:
                fcntl.flock(writer, fcntl.LOCK_EX | fcntl.LOCK_NB)
                db.execute("INSERT INTO thread_turns VALUES (?, 0, 'inProgress', ?)", (thread, int(time.time()) - 3600))
                monitor.wait(lambda s: s["active"] == 1)
            monitor.wait(lambda s: s["active"] == 0)
            db.execute("INSERT INTO thread_turns VALUES (?, 0, 'inProgress', ?)", (str(uuid.uuid4()), int(time.time())))
            monitor.wait(lambda s: s["active"] == 1)
            db.execute("UPDATE thread_turns SET status = 'completed'")
            monitor.wait(lambda s: s["active"] == 0)

    with Monitor() as restarted:
        restarted.wait(lambda s: s["cycle"] == 500 and all(label.endswith("Configured") for label in s["agents"]))
    subprocess.run([copied, "--remove-hooks"], env=env, check=True, timeout=10)
    assert json.loads(claude.read_text()) == original
    for path, group, *_ in agent_configs[1:]:
        assert group not in json.loads(path.read_text())


def test_linux_brightness(root):
    sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "linux"))
    from capslock_led import CapsLockLed

    device = root / "input0::capslock"
    device.mkdir()
    level = device / "brightness"
    level.write_text("17\n")
    (device / "max_brightness").write_text("255\n")
    led = CapsLockLed(root)
    assert led.set(True) and level.read_text() == "255\n"
    assert led.set(False) and level.read_text() == "0\n"
    led.restore()
    assert level.read_text() == "17\n"
    assert led.set(True)
    level.write_text("2\n")
    assert led.set(False)
    led.restore()
    assert level.read_text() == "2\n"
    level.unlink()
    assert not led.set(True)


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="capslock-tests-") as temporary:
        root = Path(temporary)
        run_tests(Path(sys.argv[1]).resolve(), root)
        if sys.platform.startswith("linux"):
            test_linux_brightness(root)
    print("Packaged worker passed hook, discovery, monitoring, settings and LED fixture checks.")
