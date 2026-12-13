# Changelog

All notable changes to the application are recorded here. Versions follow [semantic versioning](https://semver.org/).

## v0.1.2.1 — 2026-12-13

### Fixed

- Sidebar hover spans the full rail width again and is drawn underneath the rail and the travelling selection light, instead of being narrowed to avoid them.
- Sidebar hover now follows the pointer immediately. Moving from one row to another no longer slides the old hover away or leaves it fading out at the new row; a hide that is still running is cancelled when the pointer re-enters.
- Update checks understand four-part hotfix tags such as `v0.1.2.1` and no longer offer a three-part release as an upgrade over the matching hotfix.

## v0.1.2 — 2026-12-13

### Added

- Sidebar dashboard: Overview, Sources, Appearance and Updates now live in a left navigation rail with a travelling selection light and a right-hand content pane.
- Inline source editing: adding and editing a source expands inside the Sources page; testing, saving, cancel and removal all happen in place. The separate connection window was removed.
- Page, sidebar, inline-editor, window, hover and status transitions, centralized in a shared motion layer. Reduced-motion and high-contrast settings are respected.
- Per-display full-screen detection: a game, full-screen video or presentation hides the widget only on the covered display and restores it when the app closes.
- English coverage for the new dashboard, source editor and page descriptions.

### Changed

- Ring padding now scales with taskbar height and DPI instead of using fixed physical pixels; three-ring layouts get slightly more room.
- The main scroll area always reserves its scrollbar column. Its scrollbar is transparent when there is nothing to scroll, so a page crossing the viewport height no longer reflows cards or text.
- The sidebar now uses one shared hover layer rather than one animated background per row. Hover cannot stick across rapid pointer movement and never covers the selection rail or light.

### Fixed

- Vertical scrollbar appearance causing content width changes and layout jumps.
- Stuck or multiple sidebar hover states, and hover covering the rail.
- Page transitions showing two layouts at once; the header and sidebar selection now change with the incoming page.

## v0.1.1 — 2026-12-07

- Restored opt-in upstream quota queries, with a per-source schedule from 1 to 1440 minutes.
- Added Codex, OpenCode Go, Zhipu GLM / Z.ai, MiniMax, MiMo, OpenRouter and custom HTTPS JSON upstreams.
- Kept API keys and cached readings encrypted beside the executable.

## v0.1.0 — 2026-12-07

- First public release for Windows 11 x64: taskbar rings and progress bars, multi-display placement, Mica flyout, local quota sources, DPAPI settings and GitHub update verification.
