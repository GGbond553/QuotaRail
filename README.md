# QuotaRail

[English](README.en.md) · [下载 v0.1.0](https://github.com/GGbond553/QuotaRail/releases/tag/v0.1.0)

QuotaRail 是一款面向 Windows 11 的开源 AI 编码额度挂件。**所选周期的已用或剩余百分比直接显示在任务栏上，无需点击。** 点击挂件可展开查看额度详情、重置时间和倒计时。可用周期由本地数据决定。

## 任务栏样式

以下截图拍自 Windows 11 的任务栏，使用模拟额度。

![Windows 11 任务栏左侧直接显示 24% 和 48% 的用量，右侧可见开始按钮](docs/screenshots/taskbar-zh-overview.png)

| 单环 | 双环 |
| --- | --- |
| ![Windows 11 任务栏上的单环和 5 小时额度](docs/screenshots/taskbar-zh-single-ring.png) | ![Windows 11 任务栏上的双环和 5 小时、周额度](docs/screenshots/taskbar-zh-double-ring.png) |

| 三环 | 进度条 |
| --- | --- |
| ![Windows 11 任务栏上的三环和 5 小时、周、月额度](docs/screenshots/taskbar-zh-triple-ring.png) | ![Windows 11 任务栏上的 5 小时和周额度进度条](docs/screenshots/taskbar-zh-progress-bars.png) |

## 开始使用

1. 下载便携 ZIP，将**全部文件**解压到可写的本地目录，例如 `D:\Apps\QuotaRail`，运行 `QuotaRail.exe`。无需安装 .NET。
2. 在「服务连接」设置额度来源。Codex 默认读取本机已有会话额度记录。也可添加 Claude Code 或选择本地 JSON。
3. 在「显示设置」选择中文或 English、圆环或进度条，并勾选要显示的屏幕。右键挂件或托盘图标可快速切换样式。
4. 拖动挂件可在任务栏空位和桌面之间移动，放好后可锁定。右键托盘退出。通过概览或「立即刷新」重新读取本地快照。

圆环支持单环、双环和三环。进度条支持一至三条，默认是标签和百分比在上、细条在下。每条可绑定不同周期，单独调整位置、长度、粗细和前景／轨道颜色，还可切换圆润端点、标签和百分比。两种样式分别保存布局，显示位置按屏幕保存。详情卡片和快速菜单使用连续曲线圆角和系统云母。

## 本地额度来源

| 来源 | 使用方式 |
| --- | --- |
| OpenAI Codex | 默认从 `CODEX_HOME` 或 `%USERPROFILE%\.codex` 下的近期会话日志提取额度和时间戳。也可以选择 Codex JSON 快照。 |
| Claude Code | 在「服务连接」复制状态栏采集命令，接入已有的 Claude Code 状态栏脚本。命令从标准输入接收状态栏 JSON，并只保存解析出的额度数据。也可以选择本地 JSON 快照。 |
| OpenCode Go、GLM、MiniMax、MiMo、OpenRouter | 选择已有的本地响应快照，或使用统一 JSON 格式。应用本身不会索取 API Key。 |
| 自定义 JSON | 读取标准 `windows` 数组，或按字段映射从另一种 JSON 结构提取。 |

可从 [示例快照](examples/quota.json) 开始。时间支持 ISO 8601、Unix 秒或毫秒。使用 `period` 绑定 `5h`、`weekly` 或 `monthly`，百分比可用 `usedPercent`、`remainingPercent` 或 `used` 与 `total` 表示。由外部工具写快照时，建议使用临时文件加原子替换。相对路径以 EXE 同级目录为基准，网络路径不被接受。

字段映射示例每行写一个周期，最后一列省略时按已用百分比解释。

```text
5 小时 | $.limits[0].used | $.limits[0].resetsAt | used
每周 | $.limits[1].remaining | $.limits[1].next | remaining
```

## 隐私与加密配置

**除手动检查或下载 GitHub 软件更新外，QuotaRail 完全不联网。** 程序没有遥测、账号登录、后台更新请求或服务商 API 调用。Codex、Claude Code 或其他负责生成快照的外部工具独立运行，其联网行为由各自负责。

`QuotaRail.settings.qrail`、`QuotaRail.cache.qrail` 和可选的 `QuotaRail.claude.qrail` 与 EXE 同级，使用 Windows DPAPI 当前用户加密并在本地写入。把整个目录放在 D 盘等非系统盘，应用新建的数据和更新下载就会放在那里。运行时库随 ZIP 提供，无需在系统临时目录解包。Windows 可选的登录自启使用当前用户注册表，DPAPI 仍依赖 Windows 自身的用户密钥。

旧版 `%LOCALAPPDATA%\QuotaRail\Data\settings.json` 会在新配置不存在时读取一次并加密写入新目录。旧目录和 Windows 凭据管理器中的历史记录由旧版留下，本版不会清理它们。加密文件一般只能由原电脑上的原 Windows 用户解密。迁移电脑前记录需要重建的布局与数据源。

## 更新与回退

- 「更新 → 检查更新」查询本仓库最新的正式 GitHub Release。选择「下载并校验」后，应用将匹配当前架构的 ZIP 保存到同级 `updates\`，按 GitHub Release 的 SHA-256 校验。
- 更新前备份当前文件夹及 `*.qrail`。完全退出旧进程，把新版 ZIP 全部解压覆盖应用文件，然后重启。ZIP 不含用户配置，因此原配置可继续读取。回退时将备份的应用文件与对应配置一起恢复。
- 维护者递增 `src/QuotaRail.csproj` 的版本号和 `src/app.manifest` 的程序集版本，构建并测试，发布 `vX.Y.Z` 正式版及 `QuotaRail-vX.Y.Z-win-x64.zip`。附件必须带有 GitHub 的 SHA-256 摘要。预发行版不会触发正式版更新。

## v0.1.0 已知限制

- 这是首个公开版。测试覆盖 Windows 11 x64 25H2、不同 DPI 的双屏，以及模拟额度。其他缩放比例、远程桌面、第三方任务栏、自动隐藏与热插拔组合可能存在错位或暂时不显示。
- Windows 任务栏没有为挂件预留空间。任务栏变化后应用重新找空位，空间不足时挂件可能隐藏。可以把挂件拖到桌面，或在显示设置中更改位置。
- 本地日志和快照可能滞后。Codex 可能变更日志格式，Claude Code 未产生状态栏数据时没有新读数。OpenCode Go 等服务依赖用户提供或更新快照。没有月额度的服务不会生成月额度。
- 系统云母和动画受 Windows 版本、透明效果、高对比度和动画设置影响。活跃任务栏布局变化时，Windows 可能重建悬浮窗口。
- 首版便携包没有 Authenticode 签名，Windows SmartScreen 可能提示。发布页提供 SHA-256 校验值。本版只发布已验证的 x64 包。

报告问题时，请提供 Windows 版本、显示器排列、缩放比例和复现步骤。提交前请移除快照中的账户或工作区信息。

## 构建

需要 Windows 和 .NET 10 SDK。执行 `.\build.ps1 -BuildOnly` 编译，或执行 `.\package.ps1` 生成带校验值的便携 ZIP。解压后可用 `--demo` 试用模拟数据，`--self-test report.txt` 跑本地自检，`--verify-windows report.txt` 检查任务栏交互。构建工具恢复 .NET 运行时组件时可能联网，运行中的 QuotaRail 使用上文的联网规则。

## 许可证与引用

项目使用 [Apache License 2.0](LICENSE)。二次开发请在 README 或关于页注明「Based on QuotaRail by GGbond553」，并链接原项目。分发时请随附许可证和适用的 [NOTICE](NOTICE)，标明修改。界面设计参考了 [dsh-opencode-go](https://github.com/Duskriver/dsh-opencode-go) 与 [QuotaBar](https://quota.bar/)。便携包附带 .NET 运行时的第三方许可文件。
