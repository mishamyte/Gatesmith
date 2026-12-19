# Changelog

The changes someone using Gatesmith would notice, newest first. This is not the git log. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/spec/v2.0.0.html) (see the note on `<Version>` in `Directory.Build.props`).

Each line starts with the part it changes: `App:` (desktop and Android), `CLI:`, or `App & CLI:`. A change lands
under `[Unreleased]`. At a release that section becomes `## [x.y.z] - date`, which starts with `### Summary` (its most
important changes, three at most) and then `### Details` (the full list).

## [Unreleased]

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

[Unreleased]: https://github.com/mishamyte/Gatesmith/commits/main
