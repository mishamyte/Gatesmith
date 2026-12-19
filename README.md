# <img src="assets/logo.svg" width="36" alt=""> Gatesmith

Open-source configurator for Iron Logic readers (Matrix-II, CP-Z-2 and related models). It replaces the
abandoned Matrix Configurator (v15), "the original" below, which was the source of the initial protocol
knowledge. Not affiliated with Iron Logic.

Status: **early work**. M1 (protocol core), M2 (device layer, serial transport, CLI), H (reference harness) and
parameter and filter writes are done. The core reproduces every frame the original sends in 30 of 31 harness runs across
12 models (a Z-2 parameter write is left out on purpose), and reads a real CP-Z-2, Matrix-II and Z2USB-MF exactly as the
original does. The desktop app reads, changes and backs up a reader's settings and filters, keeps a history of every
session, and installs firmware on the 8-bit family: a CP-Z-2 MF-I update from the app matched the original's frames byte
for byte.

## Install

Download from [Releases](https://github.com/mishamyte/Gatesmith/releases/latest); `SHA256SUMS` there lists each
file's checksum.

| system | file | |
|---|---|---|
| Windows 10/11 x64 | `gatesmith-win-x64-setup.exe` | for you alone, no administrator rights; can put the CLI on PATH |
| | `gatesmith-win-x64.zip` | the same, to run without installing |
| Linux x64, glibc 2.34+ | `gatesmith-linux-x64.deb`, `.rpm` | menu entry, the `gatesmith` command, the udev rule |
| | `gatesmith-linux-x64.tar.gz` | to run without installing: copy `70-gatesmith.rules` to `/etc/udev/rules.d` |
| Android 8+ | `gatesmith-android-arm64.apk` | most phones; `gatesmith-android-arm.apk` for 32-bit ones |
| CLI alone | `gatesmith-cli-win-x64.zip`, `gatesmith-cli-linux-x64.tar.gz` | |

- glibc 2.34+ means Ubuntu 22.04, Debian 12, Fedora 35, RHEL 9 or newer. A phone needs a USB OTG adapter.
- The files are not code-signed yet, so Windows asks before running the setup.
- On Windows, install the converter's USB driver if Windows has not (Iron Logic supplies it). On Linux, the udev rule
  makes the kernel's FTDI driver take Iron Logic's converters and gives you their port; it has not yet been tried
  with a converter.
- Until the project has a release key, each release's APKs are signed with a new debug key: uninstall the app before
  installing a new one, which deletes its sessions, backups and preferences on the phone.
- On Windows and Linux, uninstalling keeps the sessions, backups and preferences (`%LOCALAPPDATA%\Gatesmith`,
  `~/.local/share/Gatesmith`).
- To try a change before it is released, take the same files from the
  [development build](https://github.com/mishamyte/Gatesmith/releases/tag/dev), which each change to `main` replaces.
  Its version says how far it is past the last release: `0.1.1-dev.3` is three commits after 0.1.0. Preferences shows
  the version you run.

## Use

```sh
dotnet build Gatesmith.slnx
dotnet run --project src/Gatesmith.Cli -- ports            # FTDI converters are marked *
dotnet run --project src/Gatesmith.Cli -- read             # model, firmware, parameters, filters
dotnet run --project src/Gatesmith.Cli -- read --technical # plus raw bytes and status codes
dotnet run --project src/Gatesmith.Cli -- read --probe-filters
dotnet run --project src/Gatesmith.Cli -- keys             # 5E key table, masked unless --reveal
dotnet run --project src/Gatesmith.Cli -- write --reverse-code on --dry-run   # the changes, sends nothing
dotnet run --project src/Gatesmith.Cli -- write --reverse-code on             # backup, confirm, write, verify
dotnet run --project src/Gatesmith.Cli -- restore <backup.json>
dotnet run --project src/Gatesmith.Cli -- filters --counter on --dry-run      # Set filter (TLV, models 15/16)
dotnet run --project src/Gatesmith.Cli -- filters --auto                      # automatic setup (CP-Z-2, NFC models)
dotnet run --project src/Gatesmith.Cli -- archive                             # earlier sessions, newest first
dotnet run --project src/Gatesmith.Cli -- archive <session> --technical       # one session's steps, with bytes
dotnet run --project src/Gatesmith.Desktop                                    # the app (English, Ukrainian, Russian)
```

Every command that opens a port is a session: its steps, backups and JSONL traffic log go to one folder under
`%LOCALAPPDATA%/Gatesmith/sessions` (`~/.local/share/Gatesmith/sessions` on Linux), printed at the end. `--log <file>`
sends the traffic log elsewhere; `--no-log` (reads only) writes none. `archive` lists the sessions, shows one, or zips
one with `--export`. Key bytes never reach the log. The `logs` and `backups` folders of earlier versions are copied
in once; the originals stay where they are.

`write` sends exactly the bytes the original sends for the same edits, and only lets you set what the original
offers for the connected model and firmware. Before sending it shows every field the write changes (including what
that write drops without asking), saves a backup in the session folder, and asks for confirmation.
It sends the frame once, never retries it, reads the parameters back and says whether the reader holds what was
written.

`filters` sets filter switches as the original does: one frame with every switch on Matrix3-NFC / CPZ3NFC after a
filter read in protected mode (with the filter interlock applied), automatic setup with `--auto` on CP-Z-2 and the
NFC models, and "not supported" everywhere else, including Matrix-II/III. What automatic setup changes is only
partly known, so `--auto` reads the filter block before and after it. On a Z-2 USB MF desktop reader it makes a
parameters card instead: the switches you set (from the factory settings) go to the Z-2 as codes, each once, and the
Z-2 writes them on the next key card made with its Object card; a reader in protected mode takes that card after its
Object card. Nothing on the Z-2 can be read back, so the reader that takes the card shows the result.

## Layout

| path | what |
|---|---|
| `src/Gatesmith.Protocol` | F#: frames, models, parameters, filters. Pure, no I/O |
| `src/Gatesmith.Device` | F#: link, session (timeouts, resync, logging), reads, writes, backups, session store |
| `src/Gatesmith.Transport.Serial` | C#: serial port link and port discovery (VID/PID) |
| `src/Gatesmith.Cli` | C#: the `gatesmith` command |
| `src/Gatesmith.App` | C#: the Avalonia app shared by the heads: views, view models, theme, strings |
| `src/Gatesmith.Desktop` | C#: the desktop head (Windows, Linux, macOS) |
| `tests/Gatesmith.Protocol.Tests` | golden frames, FsCheck properties, real captures |
| `tests/Gatesmith.Device.Tests` | session and operations over a scripted link on fake time |
| `tests/Gatesmith.Cli.Tests` | C#: option parsing, parameter and filter edits, restore checks, port choice |
| `tests/Gatesmith.App.Tests` | C#: the app on a headless platform, string tables, preferences |
| `tests/fixtures/captures/<reader>` | raw traffic from real readers |
| `tests/fixtures/captures/reference-sim` | the original against a simulated reader, for every model (`tools/reference-harness`) |
| `tests/fixtures/expected/<reader>.json` | expected decoded values; each one says where it was confirmed |
| `tools/reference-harness` | runs the original under Frida against a simulated reader and records its frames |
| `packaging/` | the release files' scripts per system (`package.*`) and their checks (`verify.*`) |
| `.github/workflows` | CI (tests, Android build) and the release |
| `assets/` | the logo (`logo.svg`) and other non-code files |

## Develop

```sh
dotnet test Gatesmith.slnx
dotnet tool restore && dotnet fantomas src tests    # format F#
```

A Husky pre-commit hook formats staged F# files. It installs itself on restore; `HUSKY=0` turns it off.

Each change a user would notice gets a line under `[Unreleased]` in [CHANGELOG.md](CHANGELOG.md).

The version comes from the git tags ([MinVer](https://github.com/adamralph/minver)): a commit tagged `v0.2.0` builds
0.2.0, and the third commit after it 0.2.1-dev.3. A build without git history, from a source archive, is 0.1.0-dev
unless it sets `-p:MinVerVersionOverride=<version>`.

To release, move the `[Unreleased]` lines under the new version, commit, and push the tag `v<version>`: the Release
workflow builds and checks every file and drafts a GitHub release, published by hand, whose notes are that section (a
tag whose version has none is refused). Every push to `main` builds and checks them the same way and replaces the
[development build](https://github.com/mishamyte/Gatesmith/releases/tag/dev), whose notes are the `[Unreleased]` lines.
`packaging/<os>/package.*` builds the files locally, and `verify.*` checks them (on Windows and Linux by installing
them).

Design and protocol notes live in the reverse-engineering workspace for now
(`ARCHITECTURE.md`, `SPEC.md`, `spec/`, `TESTPLAN.md`).

## License

Gatesmith is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License
as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version.
It comes with no warranty. See [`LICENSE`](LICENSE).

The app carries IBM Plex Sans, under the SIL Open Font License 1.1 (`src/Gatesmith.App/Assets/Fonts/OFL.txt`).
