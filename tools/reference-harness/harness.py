"""Reference harness: runs Matrix_config_v15.exe against a simulated reader and records what the original sends.

Each scenario claims a model, firmware and parameter block, then drives the original's UI (ui.ps1). Every real COM
port is hidden from the original (agent.js), so nothing reaches hardware. Output per scenario, in --out:
  <name>.jsonl     meta line + every serial event (tx/rx/purge/dcb/timeouts), the frida_v15.py capture shape
  <name>-ui.json   steps, dialogs, every control's state after the steps
  <name>-log.txt   the original's log memo

Usage:
  python -I harness.py --exe <path to Matrix_config_v15.exe> [--only NAME ...] [--out DIR]
The exe path can also come from GATESMITH_REFERENCE_EXE. The original's binary is never copied into the repo.
"""

import argparse
import hashlib
import json
import os
import subprocess
import sys
import threading
import time

import frida

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
DEFAULT_OUT = os.path.join(ROOT, "tests", "fixtures", "captures", "reference-sim")


def sha256(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 16), b""):
            h.update(chunk)
    return h.hexdigest()


def reference_running():
    out = subprocess.run(["tasklist", "/FI", "IMAGENAME eq Matrix_config_v15.exe", "/NH"],
                         capture_output=True, text=True).stdout
    return "Matrix_config_v15.exe" in out


def run(exe, exe_hash, scenario, port, out_dir, agent_source):
    name = scenario["name"]
    prefix = os.path.join(out_dir, name)
    events = []
    lock = threading.Lock()

    def on_message(message, data):
        with lock:
            if message["type"] == "send":
                events.append(dict(t=round(time.time(), 3), **message["payload"]))
            else:
                events.append(dict(t=round(time.time(), 3), ev="agent-error", text=message.get("description", "")))

    device = frida.get_local_device()
    pid = device.spawn([exe], cwd=os.path.dirname(exe))
    try:
        return _drive(device, pid, exe_hash, scenario, port, prefix, agent_source, events, lock, on_message)
    finally:
        try:
            device.kill(pid)
        except (frida.ProcessNotFoundError, frida.InvalidArgumentError):
            pass


def _drive(device, pid, exe_hash, scenario, port, prefix, agent_source, events, lock, on_message):
    name = scenario["name"]
    session = device.attach(pid)
    script = session.create_script(agent_source)
    script.on("message", on_message)
    script.load()
    script.exports_sync.configure(dict(
        port=port,
        version=scenario["version"],
        params=scenario.get("params"),
        filters=scenario.get("filters"),
        mode=scenario.get("mode", "00"),
        status=scenario.get("status", {}),
        silent=scenario.get("silent", []),
    ))
    device.resume(pid)

    ui = subprocess.run(
        ["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", os.path.join(HERE, "ui.ps1"),
         "-ProcessId", str(pid), "-Port", port, "-OutPrefix", prefix, "-Steps", "|".join(scenario["steps"])],
        capture_output=True, text=True, timeout=180)
    ui_out = (ui.stdout + ui.stderr).strip()

    deadline = time.time() + 15
    while time.time() < deadline and any(p.pid == pid for p in device.enumerate_processes()):
        time.sleep(0.3)

    meta = dict(
        tool="gatesmith reference-harness",
        scenario=name,
        note=scenario.get("note", ""),
        reader=dict(version=scenario["version"], params=scenario.get("params"), filters=scenario.get("filters")),
        steps=scenario["steps"],
        reference_exe=dict(sha256=exe_hash),
        frida=frida.__version__,
        ui=ui_out,
    )
    with open(prefix + ".jsonl", "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(dict(meta=meta), ensure_ascii=False) + "\n")
        with lock:
            for e in events:
                f.write(json.dumps(e, ensure_ascii=False) + "\n")

    sent = [e["hex"] for e in events if e.get("ev") == "tx"]
    ok = ui.returncode == 0 and not any(e.get("ev") == "agent-error" for e in events)
    return ok, sent, ui_out


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--exe", default=os.environ.get("GATESMITH_REFERENCE_EXE"))
    ap.add_argument("--scenarios", default=os.path.join(HERE, "scenarios.json"))
    ap.add_argument("--only", nargs="*", help="scenario names to run (default: all)")
    ap.add_argument("--out", default=DEFAULT_OUT)
    ap.add_argument("--port", default="COM99", help="name of the simulated port")
    a = ap.parse_args()

    if not a.exe or not os.path.isfile(a.exe):
        sys.exit("give --exe <Matrix_config_v15.exe> or set GATESMITH_REFERENCE_EXE")
    if reference_running():
        sys.exit("close the running Matrix_config_v15.exe first: the UI driver must find exactly one")

    with open(a.scenarios, encoding="utf-8") as f:
        scenarios = json.load(f)["scenarios"]
    if a.only:
        scenarios = [s for s in scenarios if s["name"] in a.only]
        if not scenarios:
            sys.exit("no scenario matches --only")

    os.makedirs(a.out, exist_ok=True)
    with open(os.path.join(HERE, "agent.js"), encoding="utf-8") as f:
        agent = f.read()
    exe_hash = sha256(a.exe)

    failed = 0
    for s in scenarios:
        ok, sent, ui_out = run(a.exe, exe_hash, s, a.port.upper(), a.out, agent)
        failed += not ok
        print(f"{'ok  ' if ok else 'FAIL'} {s['name']}")
        for h in sent:
            print(f"       tx {h}")
        if not ok:
            print(f"       ui: {ui_out}")
    print(f"{len(scenarios) - failed}/{len(scenarios)} scenarios ran; captures in {a.out}")
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
