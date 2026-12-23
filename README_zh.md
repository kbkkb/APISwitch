[English](README.md) | [简体中文](README_zh.md)

# APISwitch

第三方 API 和谷歌官方订阅切换与管理工具，内置本地协议路由网关（Windows 桌面端，WPF + .NET 10，轻量高效，绿色便携）。

[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Platform](https://img.shields.io/badge/Platform-Windows-0078D6?logo=windows)](https://github.com/kbkkb/APISwitch)
[![License: MITNC-1.0](https://img.shields.io/badge/License-MITNC--1.0-red.svg)](LICENSE)
[![GitHub release](https://img.shields.io/github/v/release/kbkkb/APISwitch)](https://github.com/kbkkb/APISwitch/releases)

---

## 支持的应用与客户端

APISwitch 针对主流 AI 编程助手与客户端提供深度的原生配置管理与本地协议转译：

| 应用 / 客户端 | 管理对象 | 核心配置文件 / 本地存储位置 |
|---|---|---|
| **Google Antigravity** | Google 官方账号订阅（智能区分 `PRO` / `PLUS` / `EXP`）、登录态快照、配额监控、**桌面实时悬浮窗**与本地对话用量统计 | `%APPDATA%\Antigravity IDE\User\globalStorage\state.vscdb` + `~/.gemini/antigravity/` |
| **OpenAI Codex** | API 供应商管理、本地协议桥接与模型热切、用量统计 | `~/.codex/config.toml` + `~/.codex/auth.json` |
| **Anthropic Claude Code CLI** | 终端命令行 API 供应商环境参数、会话用量分析 | `~/.claude/settings.json`（`env` 中 `ANTHROPIC_*`） |
| **Claude Desktop** | 桌面客户端自定义模型映射与路由接管、用量监控 | `%APPDATA%\Claude\claude_desktop_config.json` |
| **OpenCode** | 供应商与模型池配置、一键入库激活、会话用量分析 | `~/.config/opencode/opencode.json` + `opencode.db` |
| **Pi** | Minimal Coding Agent 模型配置、鉴权管理与用量分析 | `~/.pi/agent/models.json` + `auth.json` + `sessions/` |
| **StepCode / zcode / dsh** | 终端与国产 Agent 客户端本地会话扫描与 Token 用量统计 | `~/.stepcode/`、`~/.zcode/`、`~/.dsh/` 本地日志 |
| **Gemini CLI** | Google Gemini 命令行工具会话扫描与用量监控 | `%TEMP%\gemini_chat_*.json` |

---

## 核心特性

### 1. 多工具统一管理与零侵入切换
- **Antigravity 桌面实时悬浮窗（v0.3.8 加固防消失自愈与亚 2 秒联动）**：默认停靠主屏幕右下角的置顶极简胶囊（主窗最小化、按 `Win+D` / `Win+M` 或重开软件均持久记忆并自动保持可见置顶），实时展示 `Gemini` 与 `Claude / GPT` 的 **5h + 周限** 双维额度、**今日单端用量**及**最新生成速率（`tok/s`）**；支持 `.pb` / Hook 实时监听与对话增量即时同步配额；点击即向内展开详情卡，含双池进度条、最近模型与首字 TTFT、可折叠可用模型及一键快捷切号，采用零漂移基准边缘锚定记忆。
- **Antigravity 2.x 账号切换、配额透视与跨设备 JSON 迁移**：支持 Antigravity 2.x（Hub）`gemini:antigravity` 凭据双向同步、CLI 换绑锁防串号、周限耗尽自动封顶 5H、双接口防假满额交叉校验与重置纪元防回退；支持按单账号自身真实消耗独立反推 5H/周限 **等效美元余额与月度账单损耗透视**，并提供 **导出 JSON / 多格式导入** 一键在多台设备间无损迁移账号与 `Antigravity Tools` 备份。
- **按池智能激活与官方 Picker 对齐**：全量对齐 `daily-cloudcode-pa`，精准识别「未开始计时」占位时间与 **`PRO`** / **`Google AI Plus`（`PLUS`）** / **`EXP`** 订阅档位；批量激活自动跳过已在倒计时的配额池与 Free 号已激活周限额，结合 `agy.exe` `-low` 模型与单 Token 指令高效触发；后台定时刷新聚焦活跃账号并动态对齐本机版本号以降低风控。
- **全六端统一卡片 UI 与现代托盘菜单**：全面统一 Antigravity、Codex、Claude Code CLI、Claude Desktop、OpenCode 与 Pi 六端卡片及 Hero 视觉风格，搭配自绘圆角系统托盘菜单（内嵌彩色 `G` / `C` 配额胶囊）。
- **跨端供应商智能互通**：支持在 Claude CLI、Claude Desktop、Codex、OpenCode、Pi 之间一键互相复制供应商配置，智能完成字段自动映射（Auth Token ↔ Bearer Token / API Key），一次录入，全端复用。
- **模型配置池化管理**：针对 OpenCode 与 Pi 提供模型配置池机制，清晰标记「已加入配置 / 未加入配置」状态，支持按需激活与批量维护。
- **默认模型与思考强度**：OpenCode、Pi 支持设置默认模型；Codex、Claude CLI、Claude Desktop、OpenCode、Pi 五端均支持为每个模型单独配置思考强度（reasoning effort / thinking budget）。
- **Codex 模型自动获取**：保存时自动向供应商请求模型列表（`GET /models`）并写入 Codex 模型目录，该供应商提供的全部模型即可在 Codex 的 `/model` 切换器里选择，无需手填。
- **历史数据一键迁移**：内置 cc-switch 数据库迁移向导，直接读取 `~/.cc-switch/cc-switch.db`，支持勾选式导入已有供应商，自动去重与覆盖更新。
- **客户端安全重启**：重启 Codex / Claude 等 MSIX 打包的 Electron 客户端时，先优雅关闭再验证新进程真实出现，失败自动重试一次并返回真实结果，避免"提示已重启但客户端没起来"。

### 2. 内置本地协议路由网关（Local Protocol Router）
- **高性能本地代理**：内置轻量级 HTTP 网关服务（默认监听 `127.0.0.1:15725`，支持在设置中自定义监听主机地址与端口，支持局域网多设备共享）。
- **多协议无缝转译**：
  - Codex 协议桥接：将第三方 Chat Completions / Anthropic 端点智能转译为 Codex 原生 Responses 协议；
  - Claude CLI 协议桥接：自动处理鉴权 Header 与请求结构映射；
  - Claude Desktop 模型映射：拦截并重写 `claude-sonnet` / `opus` / `haiku` 等请求至目标第三方大模型。
- **长文本防护与上下文优化**：自动剥离非必要超长 system prompts，提供巨量上下文截断防护，防止第三方端点报 400 错误或费用异常溢出。
- **零重启热切生效**：客户端只需一次配置指向本地网关，切换供应商时网关即时热重载，无需反复重启客户端。
- **清晰的路由状态反馈**：开启=翠绿高亮、需开启但未开=警示红、关闭=中性灰，路由状态一眼可辨。

### 3. 多语言界面
- 支持简体中文 / English 一键切换（设置 → 常规与系统 → 界面语言），覆盖主界面、设置弹窗、系统托盘、供应商编辑等全部窗口。
- 切换即时生效，无需重启应用；托盘菜单与提示Toast 同步更新。

### 4. 用量监控、定价中心与统计分析（v0.3.7 全面重构 / v0.3.8 归属加固）
- **四维等比美元计费与可视化定价中心**：按 `输入 / 输出 / 缓存读取 / 缓存写入` 四维单价核算全部 10 款客户端的 API 等比美元价值；支持同步 `models.dev` 与 `OpenRouter` 云端目录并融合 Antigravity 官方实测账本，可按供应商配置**折扣倍率**及**自定义模型单价覆盖**；悬停模型名即时弹出无闪烁**富详情悬浮卡片**。
- **Antigravity 分账号明细与轻量离线钩子**：专属 **反重力明细** 视图按每个 Google 账号拆分展示用量与等比美元；内置 `<30ms` 无窗原生 `Stop` 钩子（`APISwitch Usage Tracker`）与 `app_storage.json` 监听，并带 `account_sessions` 与配额扣减矛盾自愈，严防多账号串号。
- **Token 用量总览、客户端筛选与导出**：现代 SaaS 级控制栏整合 5 大视图（供应商明细、反重力明细、客户端汇总、模型汇总、调用明细）、关键字实时搜索、**「全部」+ 10 客户端图标筛选栏**与 **JSON / CSV** 明细导出；SQLite 开启 `WAL` 模式保障零卡顿切换。
- **长周期与 GitHub / Claude 风格方格热力图**：
  - 快捷范围支持 `近一天`、`近一周`、`近30天`、**`半年`（180天）**、**`一年`（365天）**；
  - 长周期下自动呈现仿 GitHub / Claude 风格的**贡献热力方格图（Contribution Heatmap Grid）**：7 行（周一至周日）严谨横纵排布，对数刻度 5 阶优雅靛紫着色，避免突发大流量洗白日常活跃；
  - 智能自适应模式（短周期默认柱状图，长周期默认方格图），并在卡片右上角提供**柱状图 / 方格图一键手动切换**；
  - 鼠标悬停显示精确 Tooltip，点击任意方格下钻锁定当天，全窗口指标与列表即时联动过滤。
- **全生态 10 款 Agent 客户端用量监控支持**：
  - **海外主流 CLI & IDE**：Google Antigravity（实时文件监听 + 原生对话数据库解析真实模型、Token、速度与 TTFT）、OpenAI Codex、Anthropic Claude Code (CLI)、Claude Desktop（经网关拦截）、OpenCode、Pi、Google Gemini CLI；
  - **国产终端优秀 Agent**：StepCode（阶跃星辰，精准提取 `message.model`）、zcode（智谱 GLM）、dsh（DeepSeek）；
  - **智能双轨采集**：即使不启动代理网关，终端 CLI 与本地 IDE 会话记录亦支持增量补扫与大台账签名缓存加速；经过网关或原生记录的请求还可统计毫秒级首字延迟 (TTFT) 与输出速率 (token/s)。
- **性能指标下钻**：实时统计**缓存命中率**（`命中 / (新增输入 + 命中 + 写入)`）、**输出速度**（token/s）与**首字耗时**，覆盖顶部卡片、明细列表与跨供应商模型分组。
- **跨供应商模型归并**：不同供应商对同一模型的命名差异自动归一化合并，清晰展现全局模型用量占比。
- **历史数据回填与 400 天长效留存**：数据持久化于 SQLite，扫描与留存上限扩充至 400 天（完整覆盖 1 年以上）；支持一键自动备份数据库并全量回填历史数据。
- **表盘式日期时间选择**：自绘日历面板 + 时钟表盘选择时/分，支持 24 小时双环直达。

### 5. 数据备份与多设备漫游
- **一键全量导出**：将所有工具的供应商配置与 Antigravity 账号数据一键打包导出为标准 JSON 备份文件。
- **灵活导入恢复**：支持「合并追加」（推荐：保留已有配置，追加新供应商或更新同名项）与「完全覆盖」双模式导入，方便在多台开发机之间无缝漫游。
- **便捷本地管理**：设置中支持一键打开本地物理存储目录，数据完全透明自主可控。

---

## 工作原理

- **Google Antigravity**：适配 Antigravity 2.x（Hub）Windows 凭据管理器 `gemini:antigravity`、`app_storage.json` 与 VS Code globalStorage SQLite（`ItemTable` 中的 Protobuf 字段），实现登录态双向同步、切号前 Token 校验与残留 `language_server` 子进程安全清理。
- **Claude Code CLI**：精准修改 `~/.claude/settings.json` 中 `env` 的 `ANTHROPIC_*` 相关环境变量，对于 `hooks`、`permissions` 等其他系统及业务配置严格原样保留。
- **Claude Desktop**：针对桌面客户端的 Cowork 推理网关参数（`inferenceProvider`、`inferenceGatewayBaseUrl`、`inferenceGatewayApiKey` 等）进行配置写入与维护；切换回「官方」档位时干净移除网关参数，无缝恢复官方原生登录。
- **OpenAI Codex**：配置 `~/.codex/config.toml` 中的 `model_provider` 与 `[model_providers.<id>]` 节点，同时联动 `auth.json` 鉴权信息。支持直接连接第三方端点或经由本地网关进行协议适配。
- **OpenCode & Pi**：严格遵循各自官方规范读写 `opencode.json` 以及 `models.json` / `auth.json`，确保配置变更立即可被命令行或运行环境加载。
- **安全原子写入**：所有涉及物理文件的写操作均执行「写入临时文件 → 校验完整性 → 原子替换」流程，并在写前自动生成 `.bak` 备份文件，杜绝因进程意外中断导致配置损坏。

---

## 下载与安装

进入 [Releases](../../releases) 页面，下载最新版本：
- `APISwitch-v{版本号}-win-x64.zip`：绿色便携版，解压即用（需 .NET 10 运行时）
- `APISwitch-Setup-v{版本号}.exe`：Windows 安装包

---

## 从源码构建

本项目基于 .NET 10 与 WPF 开发。

### 环境要求
- Windows 10 / 11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

### 快速编译
```powershell
# 编译 Release 版本
dotnet build -c Release

# 产物路径：bin\APISwitch.exe
```

### 一键打包发布
```powershell
# 生成便携 ZIP 与 Windows 安装包（自动读取 csproj 版本号）
.\scripts\package.ps1

# 产物目录：Release_Package\
```

### 内置自检与探测工具
```powershell
# 沙箱模式自检读写逻辑（不会影响真实机器的配置文件）
.\APISwitch.exe --selftest   # 诊断报告输出到 %TEMP%\apiswitch-selftest.txt

# 只读探测系统当前各客户端配置状态
.\APISwitch.exe --probe      # 探测信息输出到 %TEMP%\apiswitch-probe.txt
```

---

## 隐私与安全保障

1. **纯本地离线优先**：APISwitch 默认所有配置与快照凭证均保存在用户本地设备（`%APPDATA%\APISwitch\`），绝不上报、存储或外泄任何用户凭据与私有 API Key。
2. **本地协议网关隔离**：内置的路由网关默认仅监听本机 `127.0.0.1` 环回接口，纯本地完成协议重写与长文本优化，不设立任何远程中继服务器。
3. **配置备份护航**：每一次配置切换均有安全校验与自动备份机制，随时保障主环境配置文件不受损。

---

## 后续更新计划 (Roadmap)

- [x] **多语言支持 (i18n)**：已完成简体中文 / English 界面切换，即时生效无需重启。
- [x] **Antigravity 限额激活功能**：通过 Google 官方流式握手激活账号配额周期，支持单个激活与批量激活（可随时取消），激活结果含耗时与失败原因，429 配额用尽时可倒计时至重置。
- [x] **Token 统计与用量分析（v0.3.0）**：独立用量监控窗口，含每日趋势图、供应商/客户端/模型多维汇总、跨供应商模型归并与本地会话扫描。
- [x] **用量性能指标与历史回填（v0.3.1）**：缓存命中率、输出速度、首字耗时，覆盖汇总卡片、调用明细与按模型/供应商下钻；新增历史数据一键回填。
- [x] **更多 Agent 平台支持与方格热力图（v0.3.2）**：扩展 Gemini CLI、StepCode、zcode、dsh 用量监控，智能区分 Google Pro 体验版与订阅版，上线半年/一年长周期方格热力图与 400 天数据留存。
- [x] **Antigravity 原生用量、客户端筛选栏与 Plus 订阅支持（v0.3.3）**：新增 Antigravity 本地对话数据库用量/模型/速度解析（支持共 10 款客户端），新增客户端图标快捷筛选栏，对齐 `daily-cloudcode-pa` 额度同步并支持 `Google AI Plus` 订阅识别。
- [x] **额度计时提示优化、双栏适配与双语更新修复（v0.3.4）**：新增满额未开始计时识别与五态微胶囊、本地预计重置时间悬停提示、单卡刷新旋转反馈、可切换双栏配额面板适配及双语更新日志修复。
- [x] **桌面悬浮窗、模型智能合并与全端 UI 重构（v0.3.5）**：上线右下角默认停靠且零漂移收起的桌面悬浮窗（实时 `5h+周` 额度、今日 Antigravity 单端用量与 `tok/s` 速率及一键切号），可用模型白名单过滤与思考强度合并、全六端与用量监控 UI 统一重构、支持 JSON/CSV 导出、现代化托盘菜单以及全工程分部类拆分。
- [x] **Hub 切号修复、分池快速激活与防风控加固（v0.3.6）**：修复 Antigravity 2.x 切号 `503` 未登录问题（`gemini:antigravity` 双向同步、`auth/aicode` 权限域与 `language_server` 清理），上线按配额池自动跳过与 Free 号周限额防重复触发、极简 `"只回复1"` 激活提速、动态版本号与闲置账号降频防风控及悬浮窗跨重启位置零漂移记忆。
- [x] **四维美元计费引擎、Antigravity 配额透视与分账号统计（v0.3.7）**：上线可视化定价中心与等比美元计费、Antigravity 月度账单损耗与美元配额反推透视、分账号明细与离线 `Stop` 追踪钩子、现代 SaaS 级界面重构、模型四维单价富悬浮卡片、SQLite WAL 零卡顿优化及悬浮窗非模态防锁死修复。
- [x] **配额防闪跳校验、纯单号实测、跨设备迁移与悬浮窗防消失守护（v0.3.8）**：修复 Proto3 `0.0` 与 `null->100%` 假满额漏洞并上线双接口交叉校验与集体重置 30 分钟防回退抑制；升级 `acctAttrVer=4` 防串号与 CLI 换绑锁；周限耗尽自动封顶 5H；改为 100% 纯单号真实消耗反推（自动剔除异地空跌）；新增跨设备 JSON 账号导出与兼容导入；实现桌面悬浮窗状态记忆、亚 2 秒 `.pb` 实时联动与 Win32 置顶防消失 5 秒自愈守护。
- [x] **周限假满额 30 分钟误锁修复与 MITNC-1.0 协议切换（v0.3.9）**：新增不受 `< 90%` 阈值限制的同组 `5H`/周限矛盾拦截、临时快照无闪烁评估与未计划跳满 `850ms` 二次确认轮询、分裂锁首轮秒解与连续 3 次/2 分钟回退逃生通道；项目许可协议切换为 **MIT + NO CLAUDE（`MITNC-1.0`，`LicenseRef-MITNC-1.0`）**。
- [ ] **自动化规则与路由策略**：计划支持基于模型、用量、耗时及供应商健康度的自动化负载均衡与故障转移路由。

---

## 反馈与贡献

如果您在使用过程中遇到任何问题，或对新客户端、新协议支持有任何想法与建议，欢迎提交 [GitHub Issues](../../issues)！

---

## 鸣谢

- [cc-switch](https://github.com/farion99/cc-switch)：感谢其在多工具供应商切换领域的探索与启发。
- **Antigravity Tool**：感谢在 Antigravity 账号与凭证管理方面的思路探索。
- [LINUX DO](https://linux.do/) 社区：感谢社区开发者们的活跃探讨、灵感碰撞与技术支持。

---

## License

本项目采用 **MIT + NO CLAUDE License（`MITNC-1.0`，`SPDX-License-Identifier: LicenseRef-MITNC-1.0`）** source-available 协议：除 Anthropic, PBC 及其关联实体外，其余所有个人、开发者与企业均享有 MIT 同等的自由使用、修改、分发与商用权限；独立用户仍可自由使用本工具配合自己选用的各类客户端。详见 [`LICENSE`](LICENSE)。
