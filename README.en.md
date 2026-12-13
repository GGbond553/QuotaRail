# QuotaRail

[简体中文](README.md) · [Download the latest release](https://github.com/GGbond553/QuotaRail/releases/latest)

[![Release](https://img.shields.io/github/v/release/GGbond553/QuotaRail?label=release)](https://github.com/GGbond553/QuotaRail/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows%2011-0078D4?logo=windows11&logoColor=white)](https://github.com/GGbond553/QuotaRail)
[![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![License](https://img.shields.io/badge/license-Apache--2.0-4C8C4A)](LICENSE)

**Every AI coding quota, one glance away.** QuotaRail is an open-source Windows 11 taskbar widget that shows used or remaining percentages for Codex, Claude Code, OpenCode Go, Zhipu GLM, MiniMax, MiMo and OpenRouter without opening another dashboard. Click the widget for reset times and countdowns.

![The QuotaRail dashboard: navigation on the left, quota overview on the right](docs/screenshots/dashboard-en.png)

## Why QuotaRail

- **Read quotas at a glance** — no tab-hopping between usage consoles; the taskbar shows the percentage for the windows you choose.
- **Per-display behaviour** — pick which screens show the widget and where. When a game, full-screen video or presentation covers a display, that display's widget steps aside while the others keep working.
- **Sources managed in one place** — a left sidebar switches between Overview, Sources, Appearance and Updates. Adding or editing a source expands in the page instead of opening a separate window.
- **Local-first and private by default** — quotas are read from local logs or snapshots. Network access happens only when you query an upstream or check for updates. Settings and keys are encrypted with Windows DPAPI; there is no telemetry.
- **Native Windows 11 feel** — Mica, continuous corners, layered page transitions and inline reveals, all respecting the system animation and high-contrast settings.

## Taskbar styles

These screenshots were taken on the Windows 11 taskbar with demo quota data.

![Usage at 24% and 48% on the left side of the Windows 11 taskbar, with the Start button visible](docs/screenshots/taskbar-en-overview.png)

| Single ring | Double ring |
| --- | --- |
| ![Single ring and 5-hour quota on the Windows 11 taskbar](docs/screenshots/taskbar-en-single-ring.png) | ![Double ring with 5-hour and weekly quotas on the Windows 11 taskbar](docs/screenshots/taskbar-en-double-ring.png) |

| Triple ring | Progress bars |
| --- | --- |
| ![Triple ring with 5-hour, weekly, and monthly quotas on the Windows 11 taskbar](docs/screenshots/taskbar-en-triple-ring.png) | ![Progress bars for 5-hour and weekly quotas on the Windows 11 taskbar](docs/screenshots/taskbar-en-progress-bars.png) |

## Dashboard and source management

v0.1.2 replaces the tab strip with a left sidebar and a right-hand page. The selection is a travelling hairline light; on navigation the outgoing page fades away before the incoming page slides in, so two layouts never ghost through each other. Data refreshes use a short cross-fade and keep the scroll position.

![The Sources page with its inline edit entry points](docs/screenshots/sources-en.png)

**Add source** expands an editor at the top of the page. **Edit** on a source card expands the same form directly below that card. You can test, save, cancel or remove from there. Only one editor is open at a time, and a scheduled upstream read cannot rebuild the page and throw away the draft while you are editing. Removal uses an inline confirmation instead of a message box. The file picker is still the Windows system dialog.

<img src="docs/screenshots/source-editor-en.png" width="360" alt="The inline source editor">

Rings support one, two or three bands; progress bars support one to three. Each band binds to a quota window and has independent position, length, thickness, fill and track colours, plus rounded ends, labels and values. Rings and bars keep separate layouts and positions are saved per display. The details card and quick menu use continuous-corner geometry and the system Mica backdrop.

Ring padding scales with the taskbar height and DPI, with three rings getting a little more room. Full-screen video, games and presentations hide the widget on the covered display and bring it back when they close. The topmost window that actually covers the screen decides, so a normal window in front of a full-screen app keeps the widget visible.

## Getting started

1. Download the portable ZIP and extract **all files** into a writable local folder such as `D:\Apps\QuotaRail`, then run `QuotaRail.exe`. No .NET installation is required.
2. In **Sources**, choose a local source or an upstream quota endpoint. Upstreams support manual queries and an optional per-source schedule.
3. In **Appearance**, choose Chinese or English, rings or bars, and select the displays to use. Right-click the widget or tray icon to switch styles quickly.
4. Drag the widget between a free taskbar slot and the desktop, then lock it when done. Refresh local quotas from the overview or the tray menu.

## Upstreams and scheduled requests

From v0.1.1, open **Sources**, edit an account and choose **Upstream API**. Use **Test upstream request** first, or save and select **Query upstream** on the account card. Turn on **Allow scheduled requests to this upstream**, enter **1–1440 minutes**, and save. Each account has its own schedule, off by default. The card shows the destination, the last request and the next scheduled time. When scheduling is off, the widget keeps the last reading and you can still query manually.

| Service | Upstream query | Local reading |
| --- | --- | --- |
| OpenAI Codex | Queries through `codex app-server` and reuses the Codex CLI's ChatGPT sign-in. You can choose a local `codex.exe`. [App Server](https://learn.chatgpt.com/docs/app-server) | Reads recent session logs under `CODEX_HOME` or `%USERPROFILE%\.codex` by default, or a JSON snapshot. |
| Claude Code | Personal subscription quotas use local status-line data. [Claude Code status line](https://code.claude.com/docs/en/statusline) | Copy the collection command from **Sources** into Claude Code's status-line script, or choose a local JSON file. |
| OpenCode Go | Uses the Go API key and reads the 5-hour, weekly and monthly windows from the upstream. [OpenCode Go](https://opencode.ai/docs/console/go/#usage) | JSON snapshot. |
| Zhipu GLM / Z.ai | Queries the China and international sites separately with the matching plan key. [Usage query](https://docs.z.ai/devpack/extension/usage-query-plugin) | JSON snapshot. |
| MiniMax M Plan | Choose the China or international site and use the matching subscription key. [MiniMax FAQ](https://platform.minimax.io/docs/m-plan/faq) | JSON snapshot. |
| Xiaomi MiMo / OpenRouter | Use a MiMo plan key or the OpenRouter API key you want to monitor. [MiMo](https://mimo.mi.com/docs/zh-CN/api/asset/credits-get) · [OpenRouter](https://openrouter.ai/docs/api/api-reference/api-keys/get-current-api-key) | JSON snapshot. |
| Custom JSON | Enter an HTTPS GET endpoint that returns quota JSON; the key is optional. | Reads a standard `windows` array, or extracts fields from another JSON shape. |

Start from the [example snapshot](examples/quota.json). Times may be ISO 8601, Unix seconds or milliseconds. Use `period` to bind `5h`, `weekly` or `monthly`; percentages may be `usedPercent`, `remainingPercent`, or `used` and `total`. When another tool writes a snapshot, prefer a temporary file plus an atomic replace. Relative paths are resolved against the executable folder; network paths are rejected.

Field mapping examples use one line per window; an omitted final column means used percentage.

```text
5 hours | $.limits[0].used | $.limits[0].resetsAt | used
Weekly  | $.limits[1].remaining | $.limits[1].next | remaining
```

## Privacy and encrypted settings

**QuotaRail reads local data by default.** It makes a network request only when you manually query an upstream, enable scheduled requests for a source, or manually check for or download a GitHub update. It has no telemetry. A Codex upstream starts the local Codex CLI, which uses its existing sign-in. Tools that produce local snapshots run independently.

`QuotaRail.settings.qrail`, `QuotaRail.cache.qrail` and the optional `QuotaRail.claude.qrail` live beside the executable and are encrypted with Windows DPAPI for the current user. Upstream API keys are stored inside the encrypted settings. Keeping the folder on a non-system drive puts new data and update downloads there. The runtime ships in the ZIP, so nothing is unpacked into the system temp folder. The optional sign-in startup entry uses the current-user registry; DPAPI still depends on the Windows user key.

Legacy `%LOCALAPPDATA%\QuotaRail\Data\settings.json` is read once when no new settings exist, then written encrypted into the app folder. The old folder and any Windows Credential Manager history are left by the old version and are not cleaned up. Encrypted files generally only decrypt on the original machine under the original Windows user. Record layouts and sources to recreate before moving to another PC.

## Updates and rollback

- **Updates → Check for updates** queries the latest stable GitHub release of this repository. **Download and verify** saves the matching architecture ZIP into `updates\` beside the executable and verifies GitHub's SHA-256 digest.
- Back up the current folder and `*.qrail` first. Quit the old process, extract the new ZIP over the application files, then restart. The ZIP contains no user configuration, so existing settings keep working. Restore the backup and its matching configuration to roll back.
- Maintainers bump the version in `src/QuotaRail.csproj` and the assembly version in `src/app.manifest`, build and test, then publish a stable `vX.Y.Z` tag with `QuotaRail-vX.Y.Z-win-x64.zip`. The asset must carry GitHub's SHA-256 digest. Pre-releases do not trigger stable updates.

## Known limitations

- Tested on Windows 11 x64 25H2 with dual displays at different DPI scales and simulated quotas. Other DPI settings, remote desktops, third-party taskbars, auto-hide and hot-plug combinations may have placement or temporary rendering issues.
- Windows does not reserve taskbar space for third-party widgets. The app finds a free slot after taskbar changes and may hide the widget when there is no room. You can drag it to the desktop or change its position in Appearance.
- Full-screen detection uses window geometry, z-order and the DWM extended frame. Players that draw into a child window, unusual exclusive full-screen drivers, remote sessions, and shells that hide their own window stack may escape it. Use the tray menu to hide the widget in those cases.
- Local logs and snapshots can be stale, and some plans expose only some windows. Upstream APIs can change with the service or plan. Failed requests keep the last reading; authentication errors pause scheduled requests for that source until you fix the configuration and retry.
- Mica and animations depend on the Windows version, transparency effects, high contrast and animation settings. Windows may recreate floating windows when the active taskbar layout changes.
- The portable build has no Authenticode signature, so SmartScreen may warn. The release page publishes SHA-256 checksums. The portable release is available for x64.

When reporting a problem, include the Windows version, display arrangement, DPI scale and reproduction steps. Remove account or workspace details from snapshots before posting.

## Build and verify

Requires Windows and the .NET 10 SDK. Run `.\build.ps1 -BuildOnly` to compile, or `.\package.ps1` to produce a portable ZIP with a checksum. The built app supports `--demo` for simulated data, `--self-test report.txt` for local checks and `--verify-windows report.txt` for taskbar interaction checks. Build-time runtime restore can use the network; the running app follows the network rules above.

## Contributing

Report problems or suggest improvements through [Issues](https://github.com/GGbond553/QuotaRail/issues). Search existing issues first and include the Windows version, display arrangement, DPI scale and reproduction steps.

If QuotaRail saves you a few dashboard tabs, **a star** helps other people with the same quota sprawl find it.

## License and attribution

[Apache License 2.0](LICENSE). If you build on this project, credit "Based on QuotaRail by GGbond553" and link to [the original repository](https://github.com/GGbond553/QuotaRail). Preserve the license and applicable [NOTICE](NOTICE) attribution in distributions and identify your changes. Interface references include [dsh-opencode-go](https://github.com/Duskriver/dsh-opencode-go), [QuotaBar](https://quota.bar/) and [QuotaBar's macOS settings-window design](https://github.com/QuotaBar/QuotaBar/blob/main/ARCHITECTURE.md). The portable package includes third-party notices for the .NET runtime.
