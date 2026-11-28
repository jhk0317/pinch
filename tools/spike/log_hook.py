#!/usr/bin/python3
"""Spike-only Claude Code hook: append what a hook actually sees to a local log.

Used once to answer the spec's verification questions (spec §8). It records the
hook payload (large tool fields trimmed), a few environment variables, the
process ancestry, and the transcript's entrypoint/tail. It always exits 0 so it
can never disturb a session.
"""
import json
import os
import subprocess
import sys
import time

LOG = os.path.expanduser("~/Library/Logs/notifier-spike.jsonl")
ENV_KEYS = [
    "TERM_PROGRAM", "ITERM_SESSION_ID", "TERM_SESSION_ID",
    "__CFBundleIdentifier", "CLAUDE_CODE_ENTRYPOINT", "CLAUDE_PROJECT_DIR",
    "CLAUDE_CODE_SESSION_ATTENDED", "CLAUDE_PID",
]


def ancestors(pid, depth=5):
    chain = []
    for _ in range(depth):
        r = subprocess.run(["/bin/ps", "-o", "ppid=,tty=,comm=", "-p", str(pid)],
                           capture_output=True, text=True, timeout=2)
        line = r.stdout.strip()
        if not line:
            break
        ppid, tty, comm = line.split(None, 2)
        chain.append({"pid": pid, "comm": comm, "tty": tty})
        pid = int(ppid)
        if pid <= 1:
            break
    return chain


def transcript_info(path):
    info = {}
    with open(path, "rb") as f:
        for _ in range(30):
            line = f.readline()
            if not line:
                break
            try:
                ep = json.loads(line).get("entrypoint")
            except Exception:
                continue
            if ep:
                info["entrypoint"] = ep
                break
        f.seek(0, 2)
        size = f.tell()
        f.seek(max(0, size - 8000))
        tail = f.read().decode("utf-8", "replace").splitlines()[-3:]
    info["tail"] = [t[:700] for t in tail]
    return info


def main():
    raw = sys.stdin.read()
    try:
        payload = json.loads(raw)
    except Exception:
        payload = {"_raw": raw[:2000]}
    if isinstance(payload, dict):
        for k in ("tool_response", "tool_input", "last_assistant_message"):
            if k in payload:
                payload[k] = str(payload[k])[:300]
    env = {k: os.environ.get(k) for k in ENV_KEYS}
    env["claude_var_names"] = sorted(k for k in os.environ if k.startswith("CLAUDE"))
    rec = {"t": time.time(), "payload": payload, "env": env,
           "ancestors": ancestors(os.getppid())}
    tp = payload.get("transcript_path") if isinstance(payload, dict) else None
    if tp and os.path.exists(tp):
        rec["transcript"] = transcript_info(tp)
    with open(LOG, "a") as f:
        f.write(json.dumps(rec, ensure_ascii=False) + "\n")


if __name__ == "__main__":
    try:
        main()
    except Exception:
        pass
    sys.exit(0)
