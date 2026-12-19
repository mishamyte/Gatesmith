# Changelog

The changes someone using Gatesmith would notice, newest first. This is not the git log. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/spec/v2.0.0.html) (see the note on the version in `Directory.Build.props`).

Each line starts with the part it changes: `App:` (desktop and Android), `CLI:`, or `App & CLI:`. A change lands
under `[Unreleased]`. At a release that section becomes `## [x.y.z] - date`, which starts with `### Summary` (its most
important changes, three at most) and then `### Details` (the full list). This file is the release notes: a release
on GitHub shows its version's section, and the development build the `[Unreleased]` lines.

## [Unreleased]

## [0.2.0] - 2026-12-20

### Summary
- App: **Wait for master mode** - a reader that gives its filters only in master mode no longer needs Read again
  within its 15 seconds: the Filters page waits for them and shows them as soon as they come
- App: **A clearer first run** - a hint when the converter's driver is missing, readers Gatesmith can't update named
  at once, and Settings explains Lock, Open time and the other settings that need it
- App: **Easier to read** - the Reader page sums up the filters, and History shows reads in a row that found the same
  as one line

### Details
- App: on Windows, with no converter found, the Reader page says the converter needs Iron Logic's driver and opens its
  page.
- App: for a reader Gatesmith can't update yet (Matrix-III NFC, CP-Z-2 NFC, CP-Z-3 NFC, Matrix-II MF-K and the Z-2
  desktop readers), the Reader page says so and offers no Update, and the Firmware page says so at once, before any
  file is chosen.
- App: Settings explains Lock, Lock polarity, Open time, Reverse code and Convert for Z5000, as Iron Logic's manuals
  describe them, and shows the open time in ms. The header gives just the mode; the Reader page explains it.
- App: the Reader page sums up the filters as Factory settings, All off, or how many are on, as the Filters presets
  name them. A Z-2 parameters card lists its switches in the Filters page's order.
- App: a reader that gives its filters only in master mode (Matrix-II and Matrix-III MF-I, Matrix-III NFC, CP-Z-3
  NFC) no longer needs Read again within its 15 seconds: press Wait for master mode, show the reader its Object card,
  and the Filters page reads it every few seconds for 30 seconds and shows the filters as soon as they come.
- App: in a session's timeline in History, reads in a row that found the same are one line that says how many, so a
  wait for master mode or repeated Read again no longer fills it.

## [0.1.0] - 2026-12-19

The first release.

### Summary
- App & CLI: **Reader settings and filters** - read, change and back up the settings and filters of Matrix-II, CP-Z-2
  and related readers through a Z-397 converter, each change reviewed, backed up and read back
- App & CLI: **Firmware** - install firmware on the 8-bit family from a `.rom` file checked against the reader
- App: **Windows, Linux and Android** - in English, Ukrainian and Russian, with a history of every session

### Details
- App: with two or more converters plugged in, the reader status in the sidebar (on a phone, the port chip in the top
  bar) opens a list of them, each with the reader last read there. Picking one connects to it, with no Disconnect
  first.
- App: the Filters page has two presets, Factory settings and All off. They set every filter that the filter mode lets
  change.
- App: a converter unplugged while nothing is being changed closes the connection at once and says so, rather than
  the next action failing.
- App: while idle, the app checks every 5 seconds that the connected reader still answers. A reader that stops
  answering (its power or its wires to a Z-397 cut) shows as not answering, and no change starts. Once it answers
  again, it is read again. The log notes only when it stops and starts answering.
- App: a reader that had no power when it was connected is read as soon as it answers.
- App: a Z-2 USB desktop reader connects by itself, as a Z-397 does, when it is the only one plugged in and nothing
  is connected.
- App: in each row of buttons, the action now comes last, on the right, after Back or Cancel.
- App: Preferences shows the app's version and the commit it was built from, to give in a problem report.
- App & CLI: every change to `main` is published as a
  [development build](https://github.com/mishamyte/Gatesmith/releases/tag/dev), with the same files as a release and
  a version such as 0.1.1-dev.3 (three commits after 0.1.0).

[Unreleased]: https://github.com/mishamyte/Gatesmith/compare/v0.2.0...HEAD
[0.2.0]: https://github.com/mishamyte/Gatesmith/compare/v0.1.0...v0.2.0
[0.1.0]: https://github.com/mishamyte/Gatesmith/releases/tag/v0.1.0
