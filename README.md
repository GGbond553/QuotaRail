# QuotaRail

[English](README.en.md) · [下载最新发行版](https://github.com/GGbond553/QuotaRail/releases/latest)

[![Release](https://img.shields.io/github/v/release/GGbond553/QuotaRail?label=release)](https://github.com/GGbond553/QuotaRail/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows%2011-0078D4?logo=windows11&logoColor=white)](https://github.com/GGbond553/QuotaRail)
[![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![License](https://img.shields.io/badge/license-Apache--2.0-4C8C4A)](LICENSE)

**AI 编码额度，一眼可见。** QuotaRail 是一款面向 Windows 11 的开源任务栏挂件：Codex、Claude Code、OpenCode Go、智谱 GLM、MiniMax、MiMo、OpenRouter 等来源的已用或剩余百分比直接显示在任务栏上，无需打开任何网页。点击挂件即可查看重置时间和倒计时。

![QuotaRail 面板：左侧导航，右侧额度概览](docs/screenshots/dashboard-zh.png)

## 为什么用它

- **一眼看到剩余额度**：不用在多个用量后台之间来回切换，任务栏直接显示选择周期的百分比。
- **每个屏幕各管各的**：多显示器分别选择显示和位置；游戏、全屏视频或演示文稿占满某块屏幕时，该屏挂件自动让出，其他屏继续显示。
- **来源在同一页面管理**：左侧边栏切换概览、服务连接、显示设置和更新；新增或编辑服务在右侧页面内展开，不再弹出独立窗口。
- **本地优先、默认私密**：额度默认从本地日志或快照读取，只有你主动查询上游或检查更新时才联网；配置和密钥用 Windows DPAPI 加密，无遥测。
- **原生 Windows 11 手感**：云母、连续圆角、平滑页面切换和行内展开动画，并遵循系统的“动画效果”与高对比度设置。

## 任务栏样式

以下截图拍自 Windows 11 的任务栏，使用模拟额度。

![Windows 11 任务栏左侧直接显示 24% 和 48% 的用量，右侧可见开始按钮](docs/screenshots/taskbar-zh-overview.png)

| 单环 | 双环 |
| --- | --- |
| ![Windows 11 任务栏上的单环和 5 小时额度](docs/screenshots/taskbar-zh-single-ring.png) | ![Windows 11 任务栏上的双环和 5 小时、周额度](docs/screenshots/taskbar-zh-double-ring.png) |

| 三环 | 进度条 |
| --- | --- |
| ![Windows 11 任务栏上的三环和 5 小时、周、月额度](docs/screenshots/taskbar-zh-triple-ring.png) | ![Windows 11 任务栏上的 5 小时和周额度进度条](docs/screenshots/taskbar-zh-progress-bars.png) |

## 面板与来源管理

v0.1.2 将面板改为左侧导航 + 右侧内容。选中项是一条会滑动的细光条，页面切换时旧页先淡出、新页再滑入，不会出现两页重叠的瞬切。数据刷新使用短交叉淡化，并保留滚动位置。

![服务连接页：来源列表和页内编辑入口](docs/screenshots/sources-zh.png)

「添加服务」在页面顶部展开；每个来源卡片下的「编辑」会在卡片下方展开同一套表单，可测试、保存、取消或移除。一次只展开一个编辑器，编辑期间定时查询返回也不会重建页面、冲掉草稿。移除使用行内确认，不弹 MessageBox。文件选择仍使用 Windows 自带的文件选择器。

<img src="docs/screenshots/source-editor-zh.png" width="360" alt="服务连接的行内编辑器">

圆环支持单环、双环和三环。进度条支持一至三条，默认是标签和百分比在上、细条在下。每条可绑定不同周期，单独调整位置、长度、粗细和前景／轨道颜色，还可切换圆润端点、标签和百分比。两种样式分别保存布局，显示位置按屏幕保存。详情卡片和快速菜单使用连续曲线圆角和系统云母。

圆环按任务栏高度和 DPI 等比留白，三环会略大一些；全屏视频、游戏或演示文稿覆盖某块屏幕时，该屏挂件自动隐藏，退出全屏后恢复。判断依据是真正覆盖屏幕的最上层窗口，全屏应用前面摆着普通窗口时挂件保持显示。

## 开始使用

1. 下载便携 ZIP，将**全部文件**解压到可写的本地目录，例如 `D:\Apps\QuotaRail`，运行 `QuotaRail.exe`。无需安装 .NET。
2. 在「服务连接」选择本地数据或上游额度接口。上游支持手动查询，也可以按服务指定定时间隔。
3. 在「显示设置」选择中文或 English、圆环或进度条，并勾选要显示的屏幕。右键挂件或托盘图标可快速切换样式。
4. 拖动挂件可在任务栏空位和桌面之间移动，放好后可锁定。概览和托盘的「刷新本地额度」会重新读取本地数据。

## 额度来源与定时刷新

v0.1.1 起，在「服务连接」编辑对应服务，将「额度来源」选为「上游接口」。可先点击「测试查询上游」，或保存后在服务卡片上点「查询上游」。勾选「允许定时查询此上游」并输入 **1–1440 分钟**，保存后开始计时。每个服务独立配置，默认关闭。服务卡片显示请求目标、上次查询和下次计划时间。关闭定时后仍可手动查询，挂件保留最近的额度读数。

| 服务 | 上游查询 | 本地读取 |
| --- | --- | --- |
| OpenAI Codex | 通过 `codex app-server` 查询。复用 Codex CLI 的 ChatGPT 登录，可选择本机的 `codex.exe`。 [App Server](https://learn.chatgpt.com/docs/app-server) | 默认读取 `CODEX_HOME` 或 `%USERPROFILE%\.codex` 下近期会话日志，也可选择 JSON 快照。 |
| Claude Code | 个人订阅额度使用本地状态栏数据。 [Claude Code 状态栏](https://code.claude.com/docs/en/statusline) | 在「服务连接」复制采集命令，接入 Claude Code 的状态栏脚本，或选本地 JSON 文件。 |
| OpenCode Go | 使用 Go API Key，读取上游提供的 5 小时、周、月额度。 [OpenCode Go](https://opencode.ai/docs/console/go/#usage) | JSON 快照。 |
| 智谱 GLM / Z.ai | 分别查询国内站和国际站，使用对应套餐的密钥。 [用量查询](https://docs.z.ai/devpack/extension/usage-query-plugin) | JSON 快照。 |
| MiniMax M Plan | 选择中国站或国际站，使用对应的订阅 Key。 [MiniMax FAQ](https://platform.minimax.io/docs/m-plan/faq) | JSON 快照。 |
| 小米 MiMo / OpenRouter | 使用 MiMo 套餐 Key 或要监控的 OpenRouter API Key。 [MiMo](https://mimo.mi.com/docs/zh-CN/api/asset/credits-get) · [OpenRouter](https://openrouter.ai/docs/api/api-reference/api-keys/get-current-api-key) | JSON 快照。 |
| 自定义 JSON | 输入提供额度 JSON 的 HTTPS GET 地址，密钥可选。 | 读取标准 `windows` 数组，或从另一种 JSON 结构提取字段。 |

可从 [示例快照](examples/quota.json) 开始。时间支持 ISO 8601、Unix 秒或毫秒。使用 `period` 绑定 `5h`、`weekly` 或 `monthly`，百分比可用 `usedPercent`、`remainingPercent` 或 `used` 与 `total` 表示。由外部工具写快照时，建议使用临时文件加原子替换。相对路径以 EXE 同级目录为基准，网络路径不被接受。

字段映射示例每行写一个周期，最后一列省略时按已用百分比解释。

```text
5 小时 | $.limits[0].used | $.limits[0].resetsAt | used
每周 | $.limits[1].remaining | $.limits[1].next | remaining
```

## 隐私与加密配置

**额度来源默认从本地读取。** 只有你手动查询上游、为某个服务启用定时查询，或手动检查及下载 GitHub 更新时，QuotaRail 才会发起网络请求。程序不上传遥测。选择 Codex 上游会在查询时启动本机 Codex CLI，由它用当前登录获取额度。其他生成本地快照的工具各自独立运行。

`QuotaRail.settings.qrail`、`QuotaRail.cache.qrail` 和可选的 `QuotaRail.claude.qrail` 与 EXE 同级，使用 Windows DPAPI 当前用户加密并在本地写入。上游 API Key 随设置加密保存。把整个目录放在 D 盘等非系统盘，应用新建的数据和更新下载就会放在那里。运行时库随 ZIP 提供，无需在系统临时目录解包。Windows 可选的登录自启使用当前用户注册表，DPAPI 仍依赖 Windows 自身的用户密钥。

旧版 `%LOCALAPPDATA%\QuotaRail\Data\settings.json` 会在新配置不存在时读取一次并加密写入新目录。旧目录和 Windows 凭据管理器中的历史记录由旧版留下，本版不会清理它们。加密文件一般只能由原电脑上的原 Windows 用户解密。迁移电脑前记录需要重建的布局与数据源。

## 更新与回退

- 「更新 → 检查更新」查询本仓库最新的正式 GitHub Release。选择「下载并校验」后，应用将匹配当前架构的 ZIP 保存到同级 `updates\`，按 GitHub Release 的 SHA-256 校验。
- 更新前备份当前文件夹及 `*.qrail`。完全退出旧进程，把新版 ZIP 全部解压覆盖应用文件，然后重启。ZIP 不含用户配置，因此原配置可继续读取。回退时将备份的应用文件与对应配置一起恢复。
- 维护者递增 `src/QuotaRail.csproj` 的版本号和 `src/app.manifest` 的程序集版本，构建并测试，发布 `vX.Y.Z` 正式版及 `QuotaRail-vX.Y.Z-win-x64.zip`。附件必须带有 GitHub 的 SHA-256 摘要。预发行版不会触发正式版更新。

## 已知限制

- 测试覆盖 Windows 11 x64 25H2、不同 DPI 的双屏，以及模拟额度。其他缩放比例、远程桌面、第三方任务栏、自动隐藏与热插拔组合可能存在错位或暂时不显示。
- Windows 任务栏没有为挂件预留空间。任务栏变化后应用重新找空位，空间不足时挂件可能隐藏。可以把挂件拖到桌面，或在显示设置中更改位置。
- 全屏检测依据窗口位置、叠放次序和 DWM 可见边框。把画面画在子窗口里的播放器、驱动行为特殊的独占全屏、远程桌面会话，以及会隐藏自身窗口的第三方外壳可能检测不到；这种情况下可用托盘菜单手动隐藏挂件。
- 本地日志和快照可能滞后，部分套餐只提供部分周期。上游接口可能随服务或套餐变化。连接失败时保留最近读数，认证失败会暂停该服务的定时查询，检查配置后可手动重试。
- 系统云母和动画受 Windows 版本、透明效果、高对比度和动画设置影响。活跃任务栏布局变化时，Windows 可能重建悬浮窗口。
- 便携包没有 Authenticode 签名，Windows SmartScreen 可能提示。发布页提供 SHA-256 校验值。便携发行包提供 x64 版本。

报告问题时，请提供 Windows 版本、显示器排列、缩放比例和复现步骤。提交前请移除快照中的账户或工作区信息。

## 构建与验证

需要 Windows 和 .NET 10 SDK。执行 `.\build.ps1 -BuildOnly` 编译，或执行 `.\package.ps1` 生成带校验值的便携 ZIP。解压后可用 `--demo` 试用模拟数据，`--self-test report.txt` 跑本地自检，`--verify-windows report.txt` 检查任务栏交互。构建工具恢复 .NET 运行时组件时可能联网，运行中的 QuotaRail 使用上文的联网规则。

## 参与贡献

欢迎通过 [Issues](https://github.com/GGbond553/QuotaRail/issues) 报告问题或提出建议。提交前请先搜索已有 Issue，附上 Windows 版本、显示器排列、缩放比例和复现步骤。

如果 QuotaRail 帮你少开了几个用量后台，**给个 Star** 能让更多被额度面板困扰的人找到它。

## 许可证与引用

项目使用 [Apache License 2.0](LICENSE)。二次开发请在 README 或关于页注明「Based on QuotaRail by GGbond553」，并链接原项目。分发时请随附许可证和适用的 [NOTICE](NOTICE)，标明修改。界面设计参考了 [dsh-opencode-go](https://github.com/Duskriver/dsh-opencode-go)、[QuotaBar](https://quota.bar/) 和 [QuotaBar 的 macOS 设置窗口设计](https://github.com/QuotaBar/QuotaBar/blob/main/ARCHITECTURE.md)。便携包附带 .NET 运行时的第三方许可文件。
