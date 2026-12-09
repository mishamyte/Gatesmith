# Gatesmith

Open-source configurator for Iron Logic readers (Matrix-II, CP-Z-2 and related models). It replaces the
abandoned `Matrix_config_v15` tool. Not affiliated with Iron Logic.

Status: **early work, read-only**. M1 (protocol core), M2 reads (device layer, serial transport, CLI) and H
(V15 harness) are done. The core reproduces every frame V15 sends in 31 harness runs across 13 models, and
reads a real CP-Z-2 and Matrix-II exactly as V15 does.
Nothing here writes to a reader yet.

## Use

```sh
dotnet build Gatesmith.slnx
dotnet run --project src/Gatesmith.Cli -- ports            # FTDI converters are marked *
dotnet run --project src/Gatesmith.Cli -- read             # what V15's "Read param" shows
dotnet run --project src/Gatesmith.Cli -- read --probe-filters
dotnet run --project src/Gatesmith.Cli -- keys             # 5E key table, masked unless --reveal
```

Every run writes a JSONL traffic log (path printed at the end). Key bytes never reach the log.

## Layout

| path | what |
|---|---|
| `src/Gatesmith.Protocol` | F#: frames, models, parameters, filters. Pure, no I/O |
| `src/Gatesmith.Device` | F#: link abstraction, session (timeouts, resync, logging), read operations |
| `src/Gatesmith.Transport.Serial` | C#: serial port link and port discovery (VID/PID) |
| `src/Gatesmith.Cli` | C#: the `gatesmith` command |
| `tests/Gatesmith.Protocol.Tests` | golden frames, FsCheck properties, real captures |
| `tests/Gatesmith.Device.Tests` | session and operations over a scripted link on fake time |
| `tests/fixtures/captures/<reader>` | raw traffic from real readers |
| `tests/fixtures/captures/v15-sim` | V15 itself against a simulated reader, for every model (`tools/v15-harness`) |
| `tests/fixtures/expected/<reader>.json` | expected decoded values; each one says where it was confirmed |
| `tools/v15-harness` | runs V15 under Frida against a simulated reader and records its frames |
| `assets/` | icons and other non-code files |

## Develop

```sh
dotnet test Gatesmith.slnx
dotnet tool restore && dotnet fantomas src tests    # format F#
```

A Husky pre-commit hook formats staged F# files. It installs itself on restore; `HUSKY=0` turns it off.

Design and protocol notes live in the reverse-engineering workspace for now
(`ARCHITECTURE.md`, `SPEC.md`, `spec/`, `TESTPLAN.md`).
