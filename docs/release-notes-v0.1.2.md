# QuotaRail v0.1.2

**侧边栏面板、页内来源编辑，以及更顺滑的全局过渡。**
**A sidebar dashboard, in-page source editing, and smoother motion throughout.**

## 中文

![QuotaRail 新版面板](https://raw.githubusercontent.com/GGbond553/QuotaRail/main/docs/screenshots/dashboard-zh.png)

### 本版亮点

- **左侧边栏 + 右侧内容**：概览、服务连接、显示设置、更新四个页面，选中项是一条会滑动的细光条；切换页面时旧页先淡出、新页再滑入，页头和侧栏高亮与内容同步，不再瞬切。
- **服务连接改为页内编辑**：添加服务在页面顶部展开，编辑来源在卡片下方展开；测试、保存、取消、移除都在栏目内完成，不再弹出独立窗口。一次只展开一个编辑器，定时查询不会冲掉草稿。
- **全屏自动让位**：游戏、全屏视频或演示文稿覆盖某块屏幕时，该屏挂件自动隐藏，退出后恢复；其他屏幕继续显示。
- **圆环按比例留白**：随任务栏高度和 DPI 缩放，三环略大；不同缩放比例下的观感保持一致。
- **细节修复**：竖向滚动条固定预留列宽，不再因出现/消失导致页面重排；侧栏 hover 改为单一共享层，快速划过不会残留多个高亮，也不再遮住左侧光条。
- **英文界面**：新面板、来源编辑器、页面说明均已补齐英文。

### 更新方式

1. 备份当前目录及 `*.qrail` 配置。
2. 完全退出 QuotaRail。
3. 将 `QuotaRail-v0.1.2-win-x64.zip` 的全部文件解压覆盖到原目录。
4. 重新启动。配置继续读取；回退时恢复备份的应用文件和对应配置。

便携包无需安装 .NET。发布附件包含 SHA-256 校验文件。

## English

![The new QuotaRail dashboard](https://raw.githubusercontent.com/GGbond553/QuotaRail/main/docs/screenshots/dashboard-en.png)

### Highlights

- **Sidebar dashboard** — Overview, Sources, Appearance and Updates in a left rail with a travelling selection light. The outgoing page fades before the incoming one slides in; the header and rail selection change with the page instead of snapping.
- **Source editing inside the page** — Add expands an editor at the top; Edit expands it below the account card. Test, save, cancel and removal all stay in the pane. No separate connection window, one editor at a time, and scheduled reads no longer rebuild the page over an open draft.
- **Full-screen aware** — Games, full-screen video and presentations hide the widget only on the covered display and restore it when they close. Other displays keep their readings.
- **Proportional ring padding** — Sized from the taskbar height and DPI, with a little more room for three rings, so the widget reads consistently across display scales.
- **Polish fixes** — The scroll column is always reserved, so pages no longer reflow when a scrollbar appears; sidebar hover is one shared layer that cannot stick across fast pointer movement or cover the selection rail.
- **Complete English UI** for the new dashboard, source editor and page descriptions.

### Upgrade

1. Back up the current folder and its `*.qrail` files.
2. Quit QuotaRail completely.
3. Extract every file from `QuotaRail-v0.1.2-win-x64.zip` over the existing folder.
4. Start QuotaRail again. Settings keep working; restore the backup to roll back.

The portable build requires no .NET installation. The release includes a SHA-256 checksum file.
