#!/usr/bin/python3
"""Temporarily add the spike logging hook to a Claude Code settings file, and take it out again.

  spike_settings.py preview   [FILE]  print the hooks that would be added (changes nothing)
  spike_settings.py install   [FILE]  back up FILE to FILE.spike-bak (if it exists), then add the hooks
  spike_settings.py uninstall [FILE]  remove them; if nothing else changed, restore the backup byte-for-byte

FILE defaults to this repo's .claude/settings.local.json, so only sessions opened in
this folder log anything and ~/.claude/settings.json is never touched.
Existing hooks are never modified: entries are appended. Symlinks are followed.
"""
import json
import os
import shutil
import sys
import tempfile

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DEFAULT_SETTINGS = os.path.join(REPO, ".claude", "settings.local.json")
HOOK = os.path.join(os.path.dirname(os.path.abspath(__file__)), "log_hook.py")
EVENTS = ["SessionStart", "UserPromptSubmit", "PreToolUse", "PostToolUse",
          "PostToolUseFailure", "PermissionRequest", "Notification", "Stop",
          "SessionEnd", "SubagentStop"]
MATCHER_EVENTS = {"PreToolUse", "PostToolUse", "PostToolUseFailure",
                  "PermissionRequest", "Notification"}


def our_group(event):
    group = {"hooks": [{"type": "command", "command": json.dumps(HOOK),
                        "async": True, "timeout": 10}]}
    return {"matcher": "*", **group} if event in MATCHER_EVENTS else group


def is_ours(group):
    return any("log_hook.py" in h.get("command", "") for h in group.get("hooks", []))


def load(path):
    with open(path) as f:
        return json.load(f)


def write(path, data):
    mode = os.stat(path).st_mode & 0o777
    fd, tmp = tempfile.mkstemp(dir=os.path.dirname(path), prefix=".settings-")
    with os.fdopen(fd, "w") as f:
        json.dump(data, f, indent=2, ensure_ascii=False)
        f.write("\n")
    os.chmod(tmp, mode)
    os.replace(tmp, path)


def strip_ours(data):
    hooks = data.get("hooks", {})
    for event in list(hooks):
        hooks[event] = [g for g in hooks[event] if not is_ours(g)]
        if not hooks[event]:
            del hooks[event]
    if "hooks" in data and not data["hooks"]:
        del data["hooks"]
    return data


def main(cmd, settings):
    real = os.path.realpath(settings)
    backup = settings + ".spike-bak"
    if cmd == "preview":
        print(json.dumps({e: [our_group(e)] for e in EVENTS}, indent=2))
    elif cmd == "install":
        if os.path.exists(backup):
            sys.exit("backup already exists; run uninstall first")
        if os.path.exists(real):
            shutil.copy2(real, backup)
            data = load(real)
        else:
            os.makedirs(os.path.dirname(real), exist_ok=True)
            with open(real, "w") as f:
                f.write("{}\n")
            data = {}
        hooks = data.setdefault("hooks", {})
        for event in EVENTS:
            hooks.setdefault(event, []).append(our_group(event))
        write(real, data)
        print(f"installed into {real}" + (f"; backup at {backup}" if os.path.exists(backup) else " (new file)"))
    elif cmd == "uninstall":
        current = strip_ours(load(real))
        if os.path.exists(backup) and current == load(backup):
            shutil.copy2(backup, real)
            os.remove(backup)
            print("removed; settings restored byte-for-byte from backup")
        elif not os.path.exists(backup) and current == {}:
            os.remove(real)
            print("removed; the file did not exist before, so it was deleted")
        else:
            write(real, current)
            print("removed; settings changed since install, so only our entries were taken out")
    else:
        sys.exit(__doc__)


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "",
         sys.argv[2] if len(sys.argv) > 2 else DEFAULT_SETTINGS)
