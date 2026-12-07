# QuotaRail

[简体中文](README.md) · [Download on GitHub](https://github.com/GGbond553/QuotaRail/releases/latest)

QuotaRail is an open-source Windows 11 widget for AI coding quotas. **See used or remaining percentages directly on the taskbar at a glance, with no click needed.** Click the widget to see quota details, reset times, and countdowns. Available quota windows depend on the selected source.

## Taskbar styles

These screenshots show QuotaRail on the Windows 11 taskbar with demo quota data.

![Usage at 24% and 48% on the left side of the Windows 11 taskbar, with the Start button visible](docs/screenshots/taskbar-en-overview.png)

| Single ring | Double ring |
| --- | --- |
| ![Single ring and 5-hour quota on the Windows 11 taskbar](docs/screenshots/taskbar-en-single-ring.png) | ![Double ring with 5-hour and weekly quotas on the Windows 11 taskbar](docs/screenshots/taskbar-en-double-ring.png) |

| Triple ring | Progress bars |
| --- | --- |
| ![Triple ring with 5-hour, weekly, and monthly quotas on the Windows 11 taskbar](docs/screenshots/taskbar-en-triple-ring.png) | ![Progress bars for 5-hour and weekly quotas on the Windows 11 taskbar](docs/screenshots/taskbar-en-progress-bars.png) |

Extract the **entire** portable ZIP into a writable local folder such as `D:\Apps\QuotaRail` and run `QuotaRail.exe`. Use **Sources** to configure a local or upstream quota source. **Appearance** lets you switch between English and Simplified Chinese, select displays, and customize rings or progress bars. Drag the widget onto a free taskbar slot or the desktop. The right-click menu changes the style and locks the position.

Choose one to three rings or bars. Drag individual elements in the editor and use the controls to bind quota windows and adjust geometry. Bars also support fill and track colors, rounded ends, labels, and values. Click the widget for reset times and countdowns.

## Upstream and scheduled requests

From v0.1.1, open **Sources**, edit an account, and choose **Upstream API**. Select **Test upstream request**, or save and select **Query upstream** on the account card. To schedule requests, turn on **Allow scheduled requests to this upstream**, enter **1–1440 minutes**, and save. Each account has its own schedule, which is off by default. Its card shows the destination, last request, and next scheduled time. When you turn scheduling off, the widget keeps the last reading and you can still query manually.

Upstream quota support covers Codex, OpenCode Go, Zhipu GLM and Z.ai, MiniMax, MiMo, OpenRouter, and custom HTTPS JSON endpoints. Codex uses the local CLI's existing ChatGPT sign-in through App Server. Claude Code uses its official status-line data, which can be collected locally. All sources also support local snapshots. [Codex App Server](https://learn.chatgpt.com/docs/app-server) · [Claude Code status line](https://code.claude.com/docs/en/statusline) · [Example snapshot](examples/quota.json)

## Privacy and local data

**QuotaRail reads local data by default.** It connects when you explicitly query an upstream, enable scheduled quota requests for a source, or manually check for or download a GitHub update. QuotaRail has no telemetry. The Codex CLI is started only for a configured Codex upstream query and handles its own connection.

The app uses Windows DPAPI to encrypt settings, API keys, and caches in `*.qrail` files beside the executable. Use a non-system drive to keep these files, runtime libraries, and downloaded updates there. The original Windows user and machine are usually required for decryption. An existing 5.x settings file may be read once and migrated into the app folder.

## Updates

**Updates → Check for updates** compares stable GitHub releases. A matching ZIP can be downloaded into `updates/` beside the executable and is verified using GitHub's SHA-256 digest. Back up your folder, quit QuotaRail, and extract the new ZIP over the application files. Keep the `*.qrail` files. No installer or update runs automatically.

Maintainers should publish stable `vX.Y.Z` tags with `QuotaRail-vX.Y.Z-win-x64.zip` and its checksum. Build with `.\package.ps1` on Windows with the .NET 10 SDK.

## Known limitations

- Tested on Windows 11 x64 25H2 with two DPI scales and simulated quota data. Other taskbar replacements, remote desktops, and DPI or hot-plug combinations may have placement or rendering issues.
- The widget needs a free verified taskbar slot. It may be hidden while Explorer rearranges the shelf or when the taskbar is unavailable. Desktop placement is available.
- Local quota snapshots may be stale or missing, and upstream APIs can change. QuotaRail displays the periods reported by the source. Failed requests keep the last reading. Authentication errors pause scheduled requests until you fix the connection and retry.
- Mica and transition effects depend on Windows accessibility and visual settings. The portable build is unsigned and may prompt SmartScreen.
- The portable build targets x64. Configuration is tied to the Windows account used to encrypt it.

## License and attribution

[Apache License 2.0](LICENSE). If you build on this project, credit “Based on QuotaRail by GGbond553” and link to [the original repository](https://github.com/GGbond553/QuotaRail). Preserve the license and applicable [NOTICE](NOTICE) attribution in distributions and identify your changes. Interface references include [dsh-opencode-go](https://github.com/Duskriver/dsh-opencode-go) and [QuotaBar](https://quota.bar/).
