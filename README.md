# Gatesmith

Open-source configurator for Iron Logic readers (Matrix-II, CP-Z-2 and related models). It replaces the
abandoned `Matrix_config_v15` tool. Not affiliated with Iron Logic.

Status: **early work**. M1 (protocol core), M2 (device layer, serial transport, CLI), H (V15 harness) and
parameter and filter writes are done. The core reproduces every frame V15 sends in 31 harness runs across 13 models, and
reads a real CP-Z-2 and Matrix-II exactly as V15 does. Firmware flashing and the desktop UI are not done yet.

## Use

```sh
dotnet build Gatesmith.slnx
dotnet run --project src/Gatesmith.Cli -- ports            # FTDI converters are marked *
dotnet run --project src/Gatesmith.Cli -- read             # what V15's "Read param" shows
dotnet run --project src/Gatesmith.Cli -- read --probe-filters
dotnet run --project src/Gatesmith.Cli -- keys             # 5E key table, masked unless --reveal
dotnet run --project src/Gatesmith.Cli -- write --reverse-code on --dry-run   # diff + exact frame, sends nothing
dotnet run --project src/Gatesmith.Cli -- write --reverse-code on             # backup, confirm, write, verify
dotnet run --project src/Gatesmith.Cli -- restore <backup.json>
dotnet run --project src/Gatesmith.Cli -- filters --counter on --dry-run      # Set filter (TLV, models 15/16)
dotnet run --project src/Gatesmith.Cli -- filters --auto                      # 2C 00 (CP-Z-2, NFC models)
```

Every run writes a JSONL traffic log (path printed at the end). Key bytes never reach the log.

`write` sends exactly the bytes V15's Write param would send for the same edits, and only lets you set what V15
offers on the connected reader. Before sending it shows every field the write changes (including what V15's
write drops without asking), saves a backup to `%LOCALAPPDATA%/Gatesmith/backups`, and asks for confirmation.
It sends the frame once, never retries it, reads the parameters back and says whether the reader holds what was
written.

`filters` follows V15's Set filter: the 17-tag TLV frame on Matrix3-NFC / CPZ3NFC after a filter read in
protected mode (V15's filter interlock applied), `2C 00` with `--auto` on CP-Z-2 and the NFC models, and
"not supported" everywhere else, including Matrix-II/III. What `2C 00` sets is not known yet, so `--auto` reads
the filter block before and after it.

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
