# QuotaRail

[简体中文](README.md) · [Download v0.1.0](https://github.com/GGbond553/QuotaRail/releases/tag/v0.1.0)

QuotaRail is an open-source Windows 11 widget for AI coding quotas. **See used or remaining percentages directly on the taskbar at a glance, with no click needed.** Click the widget to see quota details, reset times, and countdowns. Available quota windows depend on the local source.

## Taskbar styles

These screenshots show QuotaRail on the Windows 11 taskbar with demo quota data.

![Usage at 24% and 48% on the left side of the Windows 11 taskbar, with the Start button visible](docs/screenshots/taskbar-en-overview.png)

| Single ring | Double ring |
| --- | --- |
| ![Single ring and 5-hour quota on the Windows 11 taskbar](docs/screenshots/taskbar-en-single-ring.png) | ![Double ring with 5-hour and weekly quotas on the Windows 11 taskbar](docs/screenshots/taskbar-en-double-ring.png) |

| Triple ring | Progress bars |
| --- | --- |
| ![Triple ring with 5-hour, weekly, and monthly quotas on the Windows 11 taskbar](docs/screenshots/taskbar-en-triple-ring.png) | ![Progress bars for 5-hour and weekly quotas on the Windows 11 taskbar](docs/screenshots/taskbar-en-progress-bars.png) |

Extract the **entire** portable ZIP into a writable local folder such as `D:\Apps\QuotaRail` and run `QuotaRail.exe`. Open **Sources** to select local quota data. **Appearance** lets you switch between English and Simplified Chinese, select displays, and customize rings or progress bars. Drag the widget onto a free taskbar slot or the desktop. The right-click menu changes the style and locks the position.

Choose one to three rings or bars. Drag individual elements in the editor and use the controls to bind quota windows and adjust geometry. Bars also support fill and track colors, rounded ends, labels, and values. Click the widget for reset times and countdowns.

## Privacy and local data

**QuotaRail has no network activity except when you manually check for or download a GitHub software update.** It does not log into providers, call quota APIs, or send telemetry. Codex is read from recent local session quota events. The Claude Code status-line command reads JSON on stdin and saves the parsed quota only. OpenCode Go, GLM, MiniMax, MiMo, OpenRouter and custom sources use local snapshots. See the [example JSON](examples/quota.json). External clients that create snapshots have their own network behavior.

The app uses Windows DPAPI to encrypt settings and its caches in `*.qrail` files beside the executable. Use a non-system drive to keep these files, runtime libraries, and downloaded updates there. The original Windows user and machine are usually required for decryption. An existing 5.x settings file may be read once and migrated into the app folder.

## Updates

**Updates → Check for updates** compares stable GitHub releases. A matching ZIP can be downloaded into `updates/` beside the executable and is verified using GitHub's SHA-256 digest. Back up your folder, quit QuotaRail, and extract the new ZIP over the application files. Keep the `*.qrail` files. No installer or update runs automatically.

Maintainers should publish stable `vX.Y.Z` tags with `QuotaRail-vX.Y.Z-win-x64.zip` and its checksum. Build with `.\package.ps1` on Windows with the .NET 10 SDK.

## First release limitations

- v0.1.0 was tested on Windows 11 x64 25H2 with two DPI scales and simulated quota data. Other taskbar replacements, remote desktops, and DPI or hot-plug combinations may have placement or rendering issues.
- The widget needs a free verified taskbar slot. It may be hidden while Explorer rearranges the shelf or when the taskbar is unavailable. Desktop placement is available.
- Local quota snapshots may be stale or missing. Codex log schema changes can break the reader. Only the windows reported by the source can be shown.
- Mica and transition effects depend on Windows accessibility and visual settings. The first build is unsigned and may prompt SmartScreen.
- Only the tested x64 build is published for this release. Configuration is tied to the Windows account used to encrypt it.

## License and attribution

[Apache License 2.0](LICENSE). If you build on this project, credit “Based on QuotaRail by GGbond553” and link to [the original repository](https://github.com/GGbond553/QuotaRail). Preserve the license and applicable [NOTICE](NOTICE) attribution in distributions and identify your changes. Interface references include [dsh-opencode-go](https://github.com/Duskriver/dsh-opencode-go) and [QuotaBar](https://quota.bar/).
