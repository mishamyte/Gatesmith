# V15 harness

Runs Iron Logic's `Matrix_config_v15.exe` against a simulated reader and records what V15 sends and shows.
It gives V15's exact frames for every model without owning the readers, and nothing can reach hardware.

## How it works

1. `harness.py` starts V15 under Frida with `agent.js` and configures the simulated reader for one scenario
   (model, firmware, `2A` parameters, `2B` filter block).
2. `agent.js` hides every real COM port (V15 lists ports by opening `\\.\COM1`…`COM128`), opens `NUL` for the
   simulated port, and answers V15's frames from the scenario. It only attaches to calls, never replaces them:
   Frida's own messaging also calls `WriteFile`.
3. `ui.ps1` selects the port, runs the scenario's steps (`click:`, `check:`, `uncheck:`, `select:`, `text:`,
   `wait:`, `snap`), opens every tab, dumps every control and V15's log memo, and closes V15.

The simulator was checked against hardware: with the CP-Z-2 1.7.28 replies, V15's traffic, log memo and all
23 controls matched the real run (scenario `m4-1.7.28-twin-read`).

## Run

```sh
pip install frida frida-tools          # Frida 17
python -I tools/v15-harness/harness.py --exe <path>/Matrix_config_v15.exe [--only NAME ...]
```

`--exe` can also come from `GATESMITH_V15_EXE`. The V15 binary is never copied into this repo. Close any
running V15 first. Output goes to `tests/fixtures/captures/v15-sim/<scenario>{.jsonl,-ui.json,-log.txt}`, and
`V15SimTests` checks every run against the protocol core. A full run of `scenarios.json` takes about 4 minutes.

## Adding a scenario

Add an entry to `scenarios.json`: `version` is the `28` reply data (build minor major model), `params` the
`2A` data (d0 = mode), `filters` the 32-byte `2B` block or null for a refusal. Then run it with `--only`, and
check `V15SimTests.predict` covers its steps.

What the harness proves: what V15 sends and shows. It does not prove what a reader accepts; that needs
hardware (TESTPLAN).
