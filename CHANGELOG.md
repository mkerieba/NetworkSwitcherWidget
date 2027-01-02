# Changelog

All notable changes to Network Switcher Widget are documented here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and
versions follow [Semantic Versioning](https://semver.org/).

## [1.13.0] - 2027-01-02

### Added

- **Device colour**: the device **Edit** dialog now lets you pick one of **5
  colours** (blue, green, amber, purple, red) for a device — or the default —
  and the device's row in the devices panel is tinted / named in that colour
  (the PC running the widget and the gateway keep their special highlight).
- **Device notifications in the system tray**: the Edit dialog has two
  independent options — notify when the device **comes back online** and
  notify when it **goes offline**. Online and offline alerts are distinct:
  different tray title/body, icon (info vs warning), sound and status-bar
  indicator. Notifications fire only on real state changes for the active
  network profile (not on the first scan).

### Changed

- **Main widget fits its content**: removed the internal scroll viewer and the
  window now sizes itself to its content (`SizeToContent="Height"`), so all
  sections are visible at once without any scrollbar (including the update
  banner).
- **Devices panel scrollbar** restyled as a slim dark scrollbar matching the
  widget theme (rounded accent thumb, highlighted on hover/drag).
- **Side drawer handles**: more rounded outer corners (radius 12), slightly
  larger (20×80) with a subtle border matching the card.

## [1.12.0] - 2027-01-02

### Added

- **Network profiles redesign**: the device registry is now a set of profiles,
  one per network, identified by the **gateway's MAC address** or — when the
  MAC cannot be read — a **gateway fingerprint** (HTTP/TLS/name signals). A
  gateway never registered before creates a new profile and the app **asks for
  the network name**; reconnecting to a known gateway recalls only its profile.
  `devices.json` is now version 3 (v1/v2 registries migrate automatically).
- **Devices panel highlighting**: the PC running the widget is highlighted and
  labelled **(You)**; the gateway device is highlighted and labelled
  **(Your Gateway)**; devices that also exist in other saved profiles show those
  **network names** beside them; the panel header shows the active profile name.
- **Switch button per device**: adds/removes that device's IP in the gateway
  list used by the main window's gateway dropdown (replaces the removed
  gateway-settings dialog, whose gateway editor is gone).
- **Per-profile activity history**: download/upload history is stored in
  `history_<profile>.json` per network and restored when reconnecting; the
  legacy `history.json` migrates into the first profile.
- **Per-profile SNMP history**: SNMP readings are stored in
  `snmp_<profile>.json` per network (SNMP settings were already part of the
  profile's devices); the legacy `snmp.json` migrates into the first profile.
- **Language and Windows-startup options** moved into the About dialog.

### Changed

- **Automatic updates**: the Update button is replaced by an update
  notification with an automatic download and a completion progress line.
  When the download finishes, a restart confirmation window appears with a
  **10-second countdown**; if the user does not decline, the widget restarts
  and installs automatically.
- **Larger ISP logo** in the main widget.
- Virtual/VPN adapters (e.g. Radmin VPN) are ignored when detecting the network
  through which the PC reaches the internet.

### Removed

- **Gateway settings button and dialog** (gateway list is managed from the
  devices panel's Switch buttons; language/startup moved to About).

## [1.11.0] - 2027-01-01

### Added

- **Reset button in the network devices panel**: deletes the saved record of
  the **currently connected network** only (its devices, custom names/types and
  SNMP settings) and immediately rescans so the devices on that network are
  registered again from scratch. Other saved networks are left untouched. A
  confirmation prompt is shown before deleting.

## [1.10.0] - 2027-01-01

### Added

- **Network identity (per-network device registry)**: the devices registry is
  now kept per network, identified by the gateway's **MAC address** (fallback:
  gateway IP or subnet). Connecting through a gateway that was never seen
  before creates a new record for that network and collects the devices on it;
  reconnecting to a known gateway recalls that network and **only its devices**
  (with online/offline status refreshed by the current scan). `devices.json`
  is now version 2, and the old v1 flat registry is migrated automatically into
  the first detected network.

### Fixed

- **Duplicated device shown online and offline at the same time**: devices are
  keyed by normalized MAC inside their network and only the current network's
  devices are listed. The PC running the widget is kept as a single entry per
  network even when it is connected through several adapters (for example
  Ethernet and Wi-Fi); its custom name, type and SNMP settings are carried over
  to the active entry. Each device is now either online (green light) or
  offline, never both.

## [1.9.0] - 2027-01-01

### Added

- **TV and Mini PC device types**: added to the device type dropdown in the
  Edit dialog and to automatic detection (names, casting ports such as Roku/
  webOS/Chromecast/AirPlay, TV and mini-PC vendors, and common mini-PC names).

### Changed

- **Network devices panel**: the **Connection** column has been removed; each
  row now shows the device name with MAC and type beneath it, the IP address,
  and the Edit and SNMP buttons (the panel is narrower to match).

## [1.8.0] - 2026-12-31

### Added

- **Network devices panel upgrades**:
  - The status light is **green only while the device is currently visible on
    the network** and turns off while it is absent; offline devices stay in the
    list with their light off.
  - The **MAC address and device type** are shown under the device name.
  - An **Edit** button per device opens a dialog to rename the device, choose
    its type (Desktop, Laptop, Tablet, Mobile, Router, Switch, Wireless Access
    Point, Network printer) and configure **SNMP reading** (version v1/v2c,
    community, port).
  - An **SNMP** button per device (enabled only when SNMP data exists) opens a
    window with the latest SNMP reading (system group and interface table) and
    the **history of previous readings**.
- **SNMP monitoring** (v1/v2c GET/GETNEXT over UDP): polls configured online
  devices and keeps reading history in `snmp.json`.
- **Unified activity panel**: the separate History view has been merged into the
  side panel — a range dropdown (**Live / Last 30 minutes / Last hour /
  Last 24 hours / Last week**) switches the same interface between live and
  historical activity (total graph + top 5 apps download/upload).
- **Gateway line names from discovered devices**: when a configured gateway
  line's IP matches a discovered device, the widget displays the device's name
  instead of the configured line name.

### Changed

- Device types are now Desktop, Laptop, Tablet, Mobile, Router, Switch,
  Wireless AP, Network printer and Other.

## [1.7.0] - 2026-12-31

### Added

- **Network devices slide-out panel**: a second handle on the opposite edge of
  the widget opens (on mouse hover or click) a panel that scans the local subnet
  automatically every ~10 seconds and lists every device with its **name**,
  **type** (Computer / Laptop, Mobile, Router, Switch, Wireless AP, Other),
  **IP address** and **connection medium**.
- Discovery combines a parallel ping sweep + ARP table read, NetBIOS, mDNS and
  LLMNR name queries, private DNS PTR lookups, cached MAC-vendor lookup and
  port/TTL fingerprinting for device-type detection.
- Persistent registry (`devices.json`) keyed by **MAC address**: devices are
  recognised even after a name or IP change, and a **green light** marks devices
  that came back to the network after being offline (including across app
  restarts).

## [1.6.0] - 2026-12-30

### Added

- The **History view now uses the same three-section layout as the slide-out
  side panel**: total activity chart plus **TOP 5 APPS · DOWNLOAD** and
  **TOP 5 APPS · UPLOAD** charts (with app icons, application names and average
  speeds) for each time range — last 30 minutes, last hour, last 24 hours and
  last week.
- **Per-application history** is recorded and saved at three resolutions
  (5-second buckets for the last hour, 1-minute buckets for 24 hours,
  10-minute buckets for 7 days) and restored after a restart.

### Changed

- Top-5 lists in both the live view and the history combine all processes of the
  same application into a single entry.
- Small speeds are now shown with one decimal (e.g. `0.4 Kbps`), and transient
  processes whose executable could not be resolved appear as
  `Unknown application`.

## [1.5.0] - 2026-12-29

### Added

- **ISP provider logo** next to the ISP name under the public IP address (the
  provider's website domain comes from `ipwho.is` and its logo/favicon is loaded
  from public icon services), replacing the "ISP:" text label.
- Top-5 application rows now show the **installed Windows application name**
  (from the executable's version information, e.g. `Google Chrome`,
  `Windows Explorer`, `Host Process for Windows Services`) together with the
  app/company **logo** (the icon embedded in the executable).
- Components that ship with Windows setup / Windows updates are detected as
  system apps and displayed with the **Microsoft logo**.

### Changed

- The executable file that performs the network activity is now shown in the
  app row **tooltip** instead of in the row label.

## [1.4.0] - 2026-12-29

### Added

- **Activity history** in the side panel: a **History** button opens a history
  view with a popup range menu — last 30 minutes, last hour, last 24 hours and
  last week — drawing Download/Upload curves for the selected window with peak
  speeds and time axis.
- History is stored locally in `%APPDATA%\NetworkSwitcherWidget\history.json` at
  three resolutions (1 s for the last hour, 1 min for the last 24 hours, 10 min
  for the last 7 days) and restored automatically after a restart.
- Top-5 application lists now show the executable file next to the application
  name, e.g. `chrome (chrome.exe)` (the full path is in the row tooltip).

### Changed

- Top-5 download/upload applications are now ranked and displayed by their
  **10-second average speed** instead of a single one-second sample.

### Fixed

- Per-process ETW monitoring no longer stays silent after the app was force-closed:
  a stale real-time ETW session left behind by a killed instance is stopped before
  starting the monitor.

## [1.3.0] - 2026-12-29

### Added

- **ISP name** shown under the public IP address (resolved with the public IP
  through `ipwho.is` and `ip-api.com`).
- **Connection quality test**: measures idle latency, download speed, upload
  speed and latency under load, then shows a quality grade (Excellent / Good /
  Fair / Poor) and the likely bottleneck (download, upload, congestion /
  bufferbloat, or latency). The last result is remembered across restarts.
- **Slide-out side panel** opened by approaching the handle on the widget's edge:
  total network activity chart plus **top 5 applications by download and by
  upload** with live per-app curves. Per-process traffic is captured with an ETW
  session on `Microsoft-Windows-Kernel-Network`.
- **What's New** window listing the changes of the new version, shown once after
  an update and available any time from **About → What's new**.

### Changed

- The widget now opens on the network card that actually carries the internet
  connection (best-route interface towards the internet) instead of preferring
  Wi-Fi.
- Network activity moved from the main widget body into the side panel.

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
