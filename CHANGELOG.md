# Changelog

All notable changes to Network Switcher Widget are documented here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and
versions follow [Semantic Versioning](https://semver.org/).

## [1.2.0] - 2026-12-13

### Added

- **About window** (ⓘ in the title bar): installed version, author, project
  repository link and a **Check for updates** button with inline status.
- Single-instance guard, so the widget cannot run twice in the same session.

### Fixed

- **Automatic restart after an update.** The widget now closes itself after
  starting the installer, and the installer relaunches the upgraded app with
  administrator rights when it finishes — no manual restart, no UAC prompt.
  This also works when upgrading from older builds that use the previous
  restart mechanism.
- Dialog buttons (Settings/About) no longer lose their label on hover.

### Changed

- Repository description, README and topics are now bilingual (English +
  العربية).

## [1.1.0] - 2026-12-13

### Added

- Public (WAN) IP address for the active gateway, with a warning beep and
  status alert when it changes.
- Built-in updater driven by GitHub Releases: update banner, silent download
  and one-click installation.
- **Run at Windows startup** option (elevated scheduled task).
- Installer: desktop shortcut option checked by default.

### Changed

- Activity counters now match the chart colours.
- Redesigned credit line.
- Arabic, French and German translations for all new text.

## [1.0.0] - 2026-12-13

### Added

- First production release: floating always-on-top widget, adapter selector,
  gateway switching (DHCP + configurable lines), PC IP changer, live speed
  charts, settings, four languages, logo and installer.
