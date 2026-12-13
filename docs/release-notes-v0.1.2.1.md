# QuotaRail v0.1.2.1

**0.1.2 的侧栏 hover 修复。**
**A sidebar hover hotfix for 0.1.2.**

## 中文

### 修复内容

- **hover 覆盖整行**：hover 高亮恢复为侧栏栏位的完整宽度，不再为了避开左侧光条而缩窄；它绘制在光条下方，光条和选中亮条始终显示在 hover 之上。
- **hover 紧跟指针**：从一个标签滑到另一个时，高亮立即落到指针所在的行，不再先滑动、再在鼠标停下的位置消失。
- **快速移入移出不再丢失高亮**：上一条 hover 的淡出尚未结束时重新进入，淡出会被取消，不会在新行上继续把高亮淡没。
- **更新检查兼容 hotfix 版本号**：`v0.1.2.1` 这类四段版本号可以正常识别、显示和比较。

### 更新方式

1. 备份当前目录及 `*.qrail` 配置。
2. 完全退出 QuotaRail。
3. 将 `QuotaRail-v0.1.2.1-win-x64.zip` 的全部文件解压覆盖到原目录。
4. 重新启动。配置继续读取；回退时恢复备份的应用文件和对应配置。

便携包无需安装 .NET。发布附件包含 SHA-256 校验文件。

## English

### Fixed

- **Full-width hover** — the hover highlight covers the whole sidebar row again instead of being narrowed to make room for the selection rail. It is drawn underneath the rail and the travelling light, which stay visible on top.
- **Hover follows the pointer** — moving between rows places the highlight on the row under the cursor immediately; it no longer slides away and fades out where the pointer stops.
- **No lost highlight on quick re-entry** — if the pointer leaves and comes back while the previous fade-out is still running, the fade is cancelled instead of completing at the new row.
- **Hotfix-aware updates** — four-part release tags such as `v0.1.2.1` are parsed, displayed and compared correctly.

### Upgrade

1. Back up the current folder and its `*.qrail` files.
2. Quit QuotaRail completely.
3. Extract every file from `QuotaRail-v0.1.2.1-win-x64.zip` over the existing folder.
4. Start QuotaRail again. Settings keep working; restore the backup to roll back.

The portable build requires no .NET installation. The release includes a SHA-256 checksum file.
