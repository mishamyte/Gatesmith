# Reference harness

Runs the original configurator, Matrix Configurator (v15) (`Matrix_config_v15.exe`), against a simulated
reader and records what it sends and shows.
It gives the original's exact frames for every model without owning the readers, and nothing can reach hardware.

## How it works

1. `harness.py` starts the original under Frida with `agent.js` and configures the simulated reader for one scenario
   (model, firmware, `2A` parameters, `2B` filter block).
2. `agent.js` hides every real COM port (the original lists ports by opening `\\.\COM1`…`COM128`), opens `NUL` for the
   simulated port, and answers the original's frames from the scenario. It only attaches to calls, never replaces them:
   Frida's own messaging also calls `WriteFile`.
3. `ui.ps1` selects the port, runs the scenario's steps (`click:`, `check:`, `uncheck:`, `select:`, `text:`,
   `wait:`, `tabs`, `snap`), opens every tab, dumps every control and the original's log memo, and closes the original.

The simulator was checked against hardware: with the CP-Z-2 1.7.28 replies, the original's traffic, log memo and all
23 controls matched the real run (scenario `m4-1.7.28-twin-read`).

## Run

```sh
pip install frida frida-tools          # Frida 17
python -I tools/reference-harness/harness.py --exe <path>/Matrix_config_v15.exe [--only NAME ...]
```

`--exe` can also come from `GATESMITH_REFERENCE_EXE`. The original's binary is never copied into this repo. Close any
any running copy of the original first. Output goes to `tests/fixtures/captures/reference-sim/<scenario>{.jsonl,-ui.json,-log.txt}`, and
`ReferenceSimTests` checks every run against the protocol core. A full run of `scenarios.json` takes about 4 minutes.

## Adding a scenario

Add an entry to `scenarios.json`: `version` is the `28` reply data (build minor major model), `params` the
`2A` data (d0 = mode), `filters` the 32-byte `2B` block or null for a refusal. Then run it with `--only`, and
check `ReferenceSimTests.predict` covers its steps.

What the harness proves: what the original sends and shows. It does not prove what a reader accepts; that needs
hardware (TESTPLAN).
