import json
import os
import shutil
import subprocess
import time
import uuid
from pathlib import Path


def invoke(command, payload, env):
    result = subprocess.run(command, input=json.dumps(payload), capture_output=True,
                            text=True, env=env, check=True, timeout=8)
    return json.loads(result.stdout)


def verify(root, executable, integration_tests, monitor_tests):
    env = dict(os.environ, LOCALAPPDATA=str(root / "local"))
    env.pop("GROK_HOOK_EVENT", None)
    env.pop("GROK_SHELL", None)
    subprocess.run([str(integration_tests), str(root), str(executable)], env=env, check=True, timeout=8)

    claude = json.loads((root / ".claude" / "settings.json").read_text())["hooks"]
    antigravity = json.loads((root / ".gemini" / "config" / "hooks.json").read_text())["codex-caps-lock"]
    grok = json.loads((root / ".grok" / "hooks" / "codex-caps-lock.json").read_text())["hooks"]
    desktop = json.loads((root / ".cursor" / "hooks.json").read_text())["hooks"]
    directory = root / "local" / "CodexCapsLock" / "Activity"

    def expect(count):
        actual = len(list(directory.glob("*.active")))
        assert actual == count, f"Expected {count} active turns, observed {actual}"

    def claude_event(event, payload, imported=False):
        hook = claude[event][-1]["hooks"][0]
        return powershell_event(hook["command"], payload, imported)

    def antigravity_event(event, payload):
        shell = os.environ["ComSpec"]
        command = antigravity[event][0]["command"]
        return invoke(f'"{shell}" /d /s /c "{command}"', payload, env)

    def grok_event(config, event, payload, imported=False):
        hook = config[event][0]
        command = hook["hooks"][0]["command"] if "hooks" in hook else hook["command"]
        return powershell_event(command, payload, imported)

    def powershell_event(command, payload, imported):
        powershell = Path(os.environ["WINDIR"]) / "System32/WindowsPowerShell/v1.0/powershell.exe"
        environment = dict(env, GROK_HOOK_EVENT="UserPromptSubmit") if imported else env
        return invoke([str(powershell), "-NoProfile", "-NonInteractive", "-Command", command], payload, environment)

    claude_event("UserPromptSubmit", {"session_id": "a", "prompt_id": "first", "prompt": "sample fixture text"})
    expect(1)
    claude_event("UserPromptSubmit", {"session_id": "a", "prompt_id": "next"})
    claude_event("Stop", {"session_id": "a", "prompt_id": "first"})
    expect(1)

    antigravity_event("PreInvocation", {"conversationId": "b"})
    expect(2)
    antigravity_event("Stop", {"conversationId": "b", "fullyIdle": False})
    expect(2)

    grok_event(grok, "UserPromptSubmit", {"sessionId": "c", "promptId": "cli"})
    expect(3)
    assert grok_event(desktop, "beforeSubmitPrompt", {"conversation_id": "d", "generation_id": "desktop"}) == {"continue": True}
    expect(4)
    grok_event(desktop, "beforeSubmitPrompt", {"conversation_id": "duplicate"}, imported=True)
    claude_event("UserPromptSubmit", {"session_id": "duplicate"}, imported=True)
    expect(4)

    result = subprocess.run([str(monitor_tests), "--live", str(root / "sessions"), str(directory)],
                            check=True, capture_output=True, text=True, timeout=8)
    assert "4 active turn(s)" in result.stdout, result.stdout
    assert all("sample fixture text" not in marker.read_text() for marker in directory.glob("*.active"))

    grok_event(grok, "StopCancelled", {"sessionId": "c", "promptId": "cli"})
    expect(3)
    claude_event("Interrupt", {"session_id": "a", "prompt_id": "next"})
    expect(2)
    antigravity_event("Stop", {"conversationId": "b", "fullyIdle": True})
    expect(1)
    grok_event(desktop, "stop", {"conversation_id": "d", "generation_id": "desktop", "status": "completed"})
    expect(0)


if __name__ == "__main__":
    build = Path(__file__).resolve().parents[1] / "obj"
    fixture = build / ("agent-hook-fixture-" + uuid.uuid4().hex)
    fixture.mkdir()
    try:
        binary = fixture / "app with spaces" / "AIAgent-CapslockBlinker.exe"
        binary.parent.mkdir()
        shutil.copyfile(build / "AIAgent-CapslockBlinker.exe", binary)
        verify(fixture, binary, build / "AgentIntegrationTests.exe", build / "MonitorTests.exe")
    finally:
        fixture.resolve().relative_to(build.resolve())
        # The Windows runner can briefly hold the recently launched executable open.
        for attempt in range(10):
            try:
                shutil.rmtree(fixture)
                break
            except PermissionError:
                if attempt == 9:
                    raise
                time.sleep(0.5)
    print("Native Windows hook lifecycle tests passed.")
