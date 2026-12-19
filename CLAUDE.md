# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

Gatesmith: an open-source rewrite of Iron Logic's abandoned Matrix Configurator (v15) (`Matrix_config_v15.exe`,
Delphi), which configures Matrix-II / CP-Z-2 family readers through a Z-397 USB-serial converter.
**F# for the protocol core and device layer, C# for transports, CLI and the Avalonia app.**
Targets `net11.0`, desktop and Android.

The protocol spec, the original's disassembly notes, architecture and hardware test plan live outside this repo in
`C:\Projects\matrix_config_re` (`SPEC.md`, `spec/A..E`, `ARCHITECTURE.md`, `TESTPLAN.md`). Section references
in code comments (`A §4`, `B §3.1`, `00_core §2`) point there.

## Commands

```sh
dotnet build Gatesmith.slnx
dotnet test Gatesmith.slnx
dotnet test tests/Gatesmith.Protocol.Tests --filter "FullyQualifiedName~Capture"   # one class
dotnet run --project src/Gatesmith.Cli -- read                                     # needs a reader on COM
dotnet run --project src/Gatesmith.Desktop                                         # the app
dotnet publish src/Gatesmith.Desktop -c Release -r win-x64                         # native app (Native AOT)
dotnet publish src/Gatesmith.Cli -c Release -r win-x64                             # native CLI, one file
dotnet publish src/Gatesmith.Android -c Release                                    # APK, signed with the debug key
dotnet publish src/Gatesmith.Android -c Release -r android-arm64                   # phones only, half the size
dotnet tool restore && dotnet fantomas src tests                                    # format F#
powershell -File packaging/windows/package.ps1                                     # release files into artifacts/
bash packaging/linux/package.sh                                                    # the same, on Linux
bash packaging/android/package.sh                                                  # the two APKs (Windows or Linux)
```

## Architecture

"F# knows the protocol, C# knows a platform."

1. `Gatesmith.Protocol` (F#, pure, `--reflectionfree`): `Bytes` → `Frame` → `Commands` → `Model` → `Params` →
   `ParamEdits` → `Filters` → `Keys` → `Firmware` → `Boot`. Compile order is the dependency graph. `Rom.read` checks a
   `.rom` (trailer, banner, whole records of its family) and `Rom.fit` matches its banner's product whole against the
   reader: `Fits` only when its banner is made for that model alone (a "cpz2m" image over 16 KB is the CP-Z-2 MF-I's;
   one of 16 KB or less may be a CP-Z-2 MF's or an old Matrix-II MF-I's too, so `Unsure`, which the app and the CLI warn
   about and install), and the 32-bit family and Z-2 desktop readers are `NotYet`, which
   `Capabilities.UpdatesFirmware` tells from the model alone. Diffs name fields by enum
   (`ParamField`, `FilterField`) and hold values, not text; `ParamEdits` allows only the settings the original shows for
   the model and firmware, for the CLI and the app alike. `Boot` is the 8-bit family's bootloader without I/O: old-type
   records as the original sends them (the last one with its stale tail), the 4-byte answers, and `Boot.next`, the order
   of an update.
2. `Gatesmith.Device` (F#): `ILink` (a byte pipe; an `IWatchedLink`, as `SerialLink` and `FtdiLink` are, says at
   once when its device went away), `Session` (one exchange at a time, owns all timeouts, resync, logging, read-only
   retry; `CheckAsync` sends one read once and logs none of it, for the app's idle check), `Reader` (operations that
   hold the session lock: reads, keys, `WriteParamsAsync`, `WriteFiltersAsync`, `AutoSetFiltersAsync`,
   `ArmParametersCardAsync`: a Z-2's parameters card, B §5.5), `IFlasher` (firmware updates; its doc is the contract;
   `OldTypeFlasher` installs the 8-bit family over `Session.BootExchangeAsync`, paced as the original; both heads get
   it; App tests use a fake), `Backup` (versioned JSON restore point, no reflection), `SessionStore` (one folder per
   session: `steps.jsonl`, `traffic.jsonl`, backups; the archive reads it; `ImportLegacy` copies the old
   `logs`/`backups` folders in, once every old file could be read). `SessionRecorder.RecordWriteAsync` records a write
   as sent only once it went out. A session's log is a `RecordedTrafficLog`, so the session sends no write once the
   record or the traffic log stopped (`WriteNotRecordedException`); `JsonlTrafficLog`, once open, and `SessionRecorder`
   keep any failure to make or write a line in their `Failure` (`SaveBackup` throws instead, so no write starts without
   its backup and its record), the record notes why it stopped, whole, in the session's traffic log (as it stops, or at
   once), and `Session` never lets a line it writes throw (a log that threw counts as stopped); `ErrorText` makes an
   error's text without throwing; `RecordedFlash` records a firmware update's start and end for the app and the CLI.
3. `Gatesmith.Transport.Serial` (C#): `SerialLink` (one reader thread per port feeding a `ReceiveQueue`, because
   SerialStream ignores cancellation on Windows), `SerialPorts` (VID/PID from the registry or sysfs).
   `Gatesmith.Usb.Ftdi` (C#, no platform code): `FtdiLink` drives a single-port FTDI chip over an `IUsbConnection`
   (Android's USB host gives one): set up as the serial port is, 2 status bytes dropped from each bulk-in packet, and
   a bulk-in transfer that times out on its reader thread polls the chip, since a chip that is still there sends its
   status every few milliseconds.
   Links share `ReceiveQueue` (Device), which keeps a read's timeout whatever the platform's read does.
   `Gatesmith.Transport.Android` (net11.0-android): `UsbConverters` lists FTDI devices on the USB host and opens one
   (Android's permission dialog first; a refusal is `PortDenied`) as an `FtdiLink`.
4. `Gatesmith.Cli` (C#): `ports`, `read`, `keys`, `write`, `restore`, `filters`, `flash`, `archive`. Each run that opens
   a port is one session (`Run.Steps`, also `Commands.Journal`): reads, refusals (`Commands.Refuse`, or
   `Journal.Refused` where the report prints apart), writes and the exit are recorded as its steps; no write starts once
   the record or the traffic log has stopped. Refuses non-FTDI ports unless `--any-port`. `ParamOptions` turns the
   `write` options into `ParamEdits`; `FilterPlan.decide` is the original's Set filter decision table (checked against
   every harness run).
5. `Gatesmith.App` (C#, Avalonia 12 + CommunityToolkit.Mvvm): the shell (navigation, Preferences, Reader, Settings,
   Filters, Firmware, History), shared by the heads; `Gatesmith.Desktop` is the desktop head (on a crash it writes
   `crash-*.txt` next to `sessions`, or in a `Gatesmith` folder in the temp folder (`CrashFile`); warnings and errors
   logged through Avalonia's logger go to `sessions/app.log`). A head gives the shell an `IReaderPorts` (the desktop
   lists FTDI ports only); the shell's `IPlatform` is `TopLevelPlatform` on both heads, which tells Android apart
   itself. `Gatesmith.Android` is the Android head (`AndroidReaderPorts` over `UsbConverters`; plugging in a converter
   in `Resources/xml/device_filter.xml` offers to open the app). `MainView` turns `compact` below
   `MainView.CompactWidth` (1000 px: a phone either way up, or a narrowed desktop window): a top bar (its gear opens
   Preferences; there a cross in its place goes back to the page shown before) and five tabs (`TabStrip`) instead of the
   sidebar, the controls laid out for it stack (the inherited `NarrowLayout.Stacked`: `PairPanel` cards, the faceplate,
   setting and hold rows, the pending bar, the `ActionRow`s, a `beside` notice's action), and History's lists turn into
   cards; `ShellTests` checks every page on both sides of it in every language for squeezed cards and cut-off text. The
   buttons that end a step stand in an `ActionRow`: back or cancel first, the action last at the row's right end.
   `GatesmithApp.CreateMain` loads and applies the preferences (`preferences.json` next to `sessions`). `AutoConnect`
   connects to the only Z-397 or Z-2 USB reader plugged in (`ReaderPort.Kind`, from the USB ID), while nothing is
   connected, once per plug-in (`PortWatch` looks every 2 s, the listing off the UI thread, and stops while the Android
   app is in the background; a Preferences switch turns it off). A connect that finds its port in use by another
   program (`ReaderService.BusyPort`) goes through by itself once the port is free (each watch opens and closes it,
   without a session): the user's whatever the switch says, the automatic one while it is on. With two or more
   converters plugged in, the sidebar's status (compact: a port chip in the top bar) opens the port menu
   (`PortMenuView`, `MainViewModel.PortChoices`: each port with the reader read there this run), and picking one
   connects to it. With no converter found where one needs a driver (`IPlatform.NeedsDriver`: Windows), the Reader
   page opens Iron Logic's driver page (`IPlatform.OpenPageAsync`). A link that says its device went away
   (unplugged, or its port failed) closes the connection at once while no operation runs (`Error_LostIdle`: no change
   was cut off), as a port gone from the listing does. `PortWatch` also asks the connected reader for its version every
   5 s while idle (`ReaderService.CheckAsync`, one 28, not
   logged): the traffic log notes only when it stops answering (two checks in a row) or starts again; meanwhile its
   state is `ReaderState.NotAnswering` (a hollow light, a notice on the Reader, Settings, Filters and Firmware pages; no
   change or update starts, and `ReaderService` refuses one under review), and once it answers it is read again. A
   reader that did not answer the connect (no power yet) is read at its first answer. An answer from another reader
   marks the read stale and reads it. `ReaderService` holds the connection (one session per connection,
   as a CLI run) and the last read, runs one operation at a time (a check's 28 holds the session as an exchange does)
   and turns `DeviceException` into a `Problem`. Its writes (`ApplyParamsAsync`, `ApplyFiltersAsync`,
   `AutoSetFiltersAsync`) share one path: each takes the reviewed reader and what it holds, refuses unless the last read
   still matches, then backup, one send, read-back and a fresh read (a failed one after a send marks the last read
   stale, as a firmware update does until a read works); `ChangeApply` is the result, `ChangeResult` shows it. The
   Settings page offers what `ParamEdits` allows, reviews every field the write sets (`ReaderService.Plan`, the plan
   `ApplyParamsAsync` sends), drops its edits and result when another reader is read (a refused change keeps its
   result), and its undo stages the reverse change for a new review. The Filters page follows
   `Capabilities.FilterWrite`: switches one by one (models 15/16, reviewed as settings are; presets set them all to the
   factory settings or off, what the filter mode lets change, `ChoiceList.presets` of `PresetButton`s, as on a
   parameters card), automatic setup in master mode (Start, or Enter), a parameters card on a Z-2
   (`ParametersCardViewModel`: from the factory settings, reviewed, sent by `ReaderService.MakeCardAsync` down the same
   path with no backup or read-back), or the filters as read (on and off badges); when none came, a note says why on
   models 1, 2, 15 and 16 (protected mode, or reading again; refused, they come only in master mode, and Wait for
   master mode waits for it: `FiltersPageViewModel.WaitTickAsync`, every second from `PortWatch`, reads every 3 s for
   30 s while the page shows, and stops on Stop waiting, once they come, or when the reader is not the one, or not up
   to date and answering), and a card on a CP-Z-2 MF-I asked in
   protected mode: read again, with automatic setup still offered, or, where the firmware refused them
   (`ReadResult.FirmwareRefusesFilters`), newer firmware and no automatic setup. The Firmware page checks a file against
   the reader read last (a reader Gatesmith does not update, `Capabilities.UpdatesFirmware`, is told so at once, and
   the Reader page offers no update) and installs it through `ReaderService.FlashAsync` (refused, and recorded,
   unless the read is up to date and the file is for the reader or may be (`Unsure`); after an unfinished update the
   same reader may start
   again, as it may wait in update mode (`ReaderService.State`, which the Reader, Settings, Filters and Firmware pages
   show); a lost link closes the connection; `FlashRun` is the result). Closing the window during an update asks first
   (`MainViewModel.MayClose`, on `ReaderService.IsFlashing`); its Stop and close stops the update
   (`ReaderService.StopFlashAsync`), waits for its end, at most `MainViewModel.StopLimit`, then closes. While an update
   runs the app tells the platform how far it is (`FirmwarePageViewModel` calls `IPlatform.ShowUpdate`, an
   `UpdateNotice`): on Android the screen stays on and `UpdateService`, a foreground service of type `connectedDevice`
   with a partial wake lock, shows it as a notification and keeps the app running and the phone awake off screen
   (started with `StartService` from the tap; when it cannot start, Android refuses the foreground or the wake lock, or
   Android ends it mid-update, that is logged and the Firmware page says to stay on screen); the back button goes back
   to the update (`MainViewModel.Back`, which on Preferences, at any time, goes back to the page shown before). History
   copies in the folders an older Gatesmith kept (`ImportLegacy`, as the CLI does) and reads the session store each time
   it is shown; the Reader page lists this run's last changes (`HistoryRow.ThisRun`). History shows: this run's writes
   (`ReaderService.Sessions`), and the archive, a session opened as a timeline (`HistoryRow.Of`: reads in a row that
   found the same reader and bytes share one line, which says how many; `steps.jsonl` keeps each) and exported as a
   zip; the record keeps English text, which `RecordTexts` reads back into the app's words. Its restore stages the
   change back to a backup on the Settings page (`StageRestore`), only for a reader of the backup's model and
   firmware, checked again on Go on, and asks first unless the change's recorded read-back matches what the reader
   holds now. A change refuses while the last read is stale. Colours are `Gs.*` tokens in `Themes/Tokens.axaml` (light
   and dark, always `DynamicResource`). The Fluent palettes in `GatesmithApp.axaml` copy `Gs.Accent`, `Gs.Bg`, `Gs.Text`
   and `Gs.OnAccent` (`ChromeWhite`: what Fluent draws on the accent); `Styles.axaml` gives selected text `Gs.OnAccent`
   too, and a drop-down's picked option an accent button's colours (`Gs.Accent`, `Gs.OnAccent`); on the faceplate a
   selection is `Gs.PlateText` with `Gs.Plate` text. Every keyboard focus ring is `FocusRingTemplate`
   (`Templates.axaml`, `Gs.Accent` outside `Gs.OnAccent`), a drop-down's too; a text box has none, its accent border
   marks focus. Text is `{l:Tr Key}` in views and `Localizer.Instance[Key]` in view models (a `PageViewModel` re-raises
   its properties when the language changes), from `Localization/Strings.resx` (+ `.uk`, `.ru`): the language changes
   live, on the UI thread, so no string but the name "Gatesmith" goes into a view as a literal. Who owns a selection
   holds its state: `NavItem` and `Choice` ask their owner and tell it when picked. Whatever a view calls synchronously
   only posts its work: a two-way binding's setter calls `FromView.Apply`, and a command is async. Avalonia drops what a
   binding's setter or getter throws, and UI Automation what its call throws, while an error in a dispatcher job or an
   async command reaches the crash handler (`ViewModelTests` checks setters and commands). Getters must not throw.
6. `tools/reference-harness` (Python + Frida + PowerShell, Windows): runs the original against a simulated reader and
   records its frames and screen into `tests/fixtures/captures/reference-sim`. `ReferenceSimTests.predict` must
   model every scenario except those in `notModelled`; add a scenario before changing write logic. See its README.

## Safety rules (do not relax without the user)

- **Never send 5F** (key-table write). It has no builder on purpose.
- **Writes are byte-identical to the original by default.** `WritePolicy.Compatible` is the default; each `Keep…`
  flag is a deliberate deviation that needs a capture proving it safe.
- **Key bytes (5E replies) never reach a log**: `Redaction.forLog` and `Session` mask them, including in
  partial or broken frames. `--reveal` shows keys on screen only.
- **Never retry a write.** Only `Risk.Read` requests are retried on NoReply. No reply to a write is
  `WriteUnconfirmed`: read again, never resend. Bootloader records are the exception the protocol makes: `Boot.next`
  sends again a record the reader refused or did not answer (C §4.3), within `Boot.MaxRefusals` and `Boot.Tries`.
- **Every write: re-read and refuse if the reader changed, backup, diff, confirmation, read-back.** `ParamWrite`
  computes the diff and the checks; `WriteParamsAsync` holds one lock from the re-read to the read-back. A firmware
  update has no diff and reads again instead of a read-back; resumed after an unfinished one (`flash --resume`), it
  relies on the backup saved before that one.
- **Hardware write tests run behind the TX allowlist** (`frida_v15.py --allow` for the original) and only with
  the user's OK for that test.
- Z-2 desktop readers (models 10–12) take no parameter writes or updates in v1. Models 10 and 11 take only a
  parameters card's `1F` codes (`Reader.ArmParametersCardAsync`, the user's OK of 2026-12-12): each code once, in the
  original's order, stopping at the first refusal; model 12 takes none, as in the original. At the default switches the
  codes are the original's; the five switches it hides on a Z-2 (codes `03 07 0A 0B 11`) are a deliberate deviation,
  each proven by a card on a CP-Z-2 1.7.20 (B §2.1). `2C 00` after a flash and filter writes on models the original
  does not support stay out until a capture proves them.
- Never commit vendor binaries, `.rom` images, the original's exe or USB serial numbers. Fixtures redact the
  converter's serial number.

## Tests and fixtures

- xUnit + **Unquote** (`test <@ … @>`, `raises<…>`), FsCheck for invariants. The C# test projects (App, Cli, Usb.Ftdi)
  assert with **Shouldly** (`x.ShouldBe(y)`, `Should.Throw<…>`, which also takes a derived exception). Its string
  `ShouldContain`, `ShouldStartWith` and `ShouldEndWith` ignore case, so `tests/Shared/CaseSensitiveStrings.cs`
  (compiled into each C# test project by `Directory.Build.props`, which also adds Shouldly and its global using) makes
  the calls given only the expected text case-sensitive. It sits in the `Gatesmith` namespace, searched before the
  global using; a test file's own `using Shouldly;`, inside its namespace, would be searched first, so none may add one
  (`TestSourceTests` checks); keep `?.` out of a receiver (`(a?.B).ShouldBe(c)`, or the assertion is skipped when `a` is
  null); `ShouldBeAssignableTo` passes on null, so chain `ShouldNotBeNull()` first. `Gatesmith.Cli.Tests` reaches
  `internal` helpers (`Run.PickPort`, `SerialPorts.RealPath`) through `InternalsVisibleTo`.
- Unquote cannot evaluate `Nullable` members or struct locals (`JsonElement`) inside a quotation, and
  quotations lose F# `| null` annotations: bind such values outside the quotation first.
- `tests/fixtures/captures/<reader>/` holds raw bytes only. `tests/fixtures/expected/<reader>.json` holds
  decoded values, each tagged with its source: `reference-screen`, `reference-traffic`, `hardware` or `spec-only`.
  Do not promote a `spec-only` value without a capture. Harness captures (`reference-sim`) count as
  `reference-traffic` / `reference-screen`: they show what the original does, not what a reader accepts.
- Device tests use `FakeLink` on `FakeTimeProvider`: silence advances the clock, so timeouts run instantly.
- `Gatesmith.App.Tests` (C#) runs the shell on Avalonia's headless platform with Skia, driven by mouse and keyboard. UI
  tests derive from `UiTest` and share one session in the `Ui` collection, but each test gets a new app: only the static
  `Localizer` carries over, so `UiTest.Run` resets it. `SimReader` is a reader that answers at once (no waits, so an
  operation finishes inside a click); `FakeReaderPorts` lists it. `StringTableTests` require the same keys and
  placeholders in all three languages, every key used and defined (a key in C# is a `Word_Word` literal), and no literal
  text in views. Set `GATESMITH_SNAPSHOTS` to a folder to get PNGs of every page in both themes, in English and
  Ukrainian.

## Android

The Android projects need the `android` workload and JDK 21: `Directory.Build.props` uses
`%LOCALAPPDATA%\Android\openjdk` (where `dotnet build -t:InstallAndroidDependencies` puts it) unless the build names
a `JavaSdkDirectory`. Nothing tests `Gatesmith.Transport.Android` off a device; `FtdiLink` is tested with a fake
`IUsbConnection`. A smoke test runs the APK on an emulator (`adb install`, `adb exec-out screencap`), which has no
USB; a converter is tried on a phone.

## Packaging and releases

`CHANGELOG.md` (Keep a Changelog): a change a user would notice adds a line under `[Unreleased]`, in the same commit,
starting with `App:`, `CLI:` or `App & CLI:` and saying what changed for the user. A release moves them under
`## [x.y.z] - date`, opening with `### Summary` (three at most) and then `### Details`. It is the release notes:
`.github/scripts/changelog-section.sh` prints a section (wrapped bullets joined into one line) for the release a tag
drafts, which the release workflow refuses to build without, and `[Unreleased]` for the dev build.

`packaging/<windows|linux|android>/package.*` build the release files into `artifacts/`, named without a version so
a `releases/latest/download/<file>` link keeps working; `verify.*` checks them: Windows by installing in a temporary
folder (it refuses where Gatesmith is installed, where the artifacts' or the temporary folder's path has `[` or `]`,
or while `%TMP%\gatesmith-check-path.xml`, the PATH a check saved and has not removed, is there; `-StartApp` starts
the app too, which, with Auto-connect on, connects
to the only Z-397 plugged in and records that session in the user's history), Linux in a clean container (`docker run
--rm -v "$PWD:/src" -w /src debian:12 bash packaging/linux/verify.sh`), Android with the SDK's aapt2 and apksigner;
given the version (`-Version`, `VERSION`; required in CI), each checks the files have it. The PATH task adds or
removes only `cli\`, keeping the rest of the user's PATH text (written back as REG_EXPAND_SZ); Setup, not the
uninstaller, exits with 20 when it could not change PATH. `gatesmith.iss` needs Inno Setup 6.7 or newer.
The Windows and Linux package scripts list the files a publish ships and stop on any other, so a new native library is
noticed. The CLI sits in `cli/` beside the app (Windows cannot hold `Gatesmith.exe` and `gatesmith.exe` in one folder);
on Linux each binary needs `libSystem.IO.Ports.Native.so` beside it (no static form). Linux builds on Ubuntu 22.04, a
container in CI: the binaries then need glibc 2.34, and a newer host raises that. The udev rule hands Iron Logic's
converters (0403:1237, 0403:1234) to `ftdi_sio`, whose table lacks them. `.github/workflows/release.yml` runs on a tag
`v<version>` and drafts a GitHub release, published by hand, and on every push to `main` (but one changing only
Markdown, or a commit with its own release tag), which replaces the prerelease `dev` (its tag moved to the commit,
never the latest release; its notes the changelog's `[Unreleased]` lines) with the same checked files; the APKs get
the release key only from the `ANDROID_KEY*` secrets, else a new debug key each run (the variable
`ANDROID_SIGNER_SHA256`, required with the key, pins it). `ci.yml` tests each test project on its own (the solution
holds the Android projects).

## Build telemetry

Avalonia's build (`Avalonia.BuildServices`) sends anonymous telemetry unless the build's environment has
`AVALONIA_TELEMETRY_OPTOUT=1`. Nothing in the repo can set it (the build task reads only environment variables): set
it in the shell or the user environment before `dotnet build` or `dotnet test`.

## Naming the original

- Code, CLI output and the UI never say "V15". Names say what a thing does (`WritePolicy.Compatible`,
  `WithInterlocks`, `ReadsFilters`). A comment says "the original configurator" only where a choice exists for
  compatibility; otherwise it cites the spec (`A §4`).
- `reference-*` names (`tools/reference-harness`, `reference-sim`, `reference-traffic`, `reference-screen`) mark
  recordings of the original. Its exe name and UI captions appear only where the harness must find or click them.
- Never copy the original's typos into names, output or options: "Avto" is "Auto".
- CLI output: raw bytes, frames and status codes go behind `--technical` (`Commands.TechRow` / `TechField`),
  except where the user asked for raw data (`--probe-params`, `keys`) and in error messages, which name the command
  and status.

## Conventions

- Central Package Management (`Directory.Packages.props`, labelled groups): no `Version=` on references.
- `TreatWarningsAsErrors`, F# `WarnLevel 5`, nullness on (`<Nullable>enable</Nullable>`).
- C#: StyleCop.Analyzers.Unstable, rules in `.editorconfig`; one type per file.
- F#: Fantomas (aligned brackets, 120 columns), formatted by the Husky pre-commit hook.
- LF line endings (`.gitattributes`), 4-space indent, BOM-less UTF-8.
- The desktop app and the CLI are published with Native AOT, so every Gatesmith library they ship is
  `IsAotCompatible` and every trim warning fails the publish: no reflection, bindings compiled (`{l:Tr}` too), no
  `Seq.init` or `Seq.initInfinite`. A change that might use reflection is checked in a published build too: tests run
  on the JIT.
- The version comes from the git tags through MinVer (Semantic Versioning, tags `v1.2.3`, no FAKE):
  `Directory.Build.props` says what bumps what, and a commit past a release tag builds the next patch's `dev`
  pre-release (`0.1.1-dev.3` three commits after `v0.1.0`; `0.1.0-dev.N` before any tag). MinVer sets it as the build
  runs, so a script reads it with `dotnet msbuild <project> -restore -t:MinVer -getProperty:Version` (the APK's name
  and code: `-t:AndroidVersion`), and a checkout that builds release files needs its tags (`fetch-depth: 0`). The app
  shows it on Preferences (`AppVersion`, with the commit).
