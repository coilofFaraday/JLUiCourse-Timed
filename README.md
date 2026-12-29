# JLUiCourse-Timed

[![Windows build and tests](https://github.com/coilofFaraday/JLUiCourse-Timed/actions/workflows/dotnet.yml/badge.svg)](https://github.com/coilofFaraday/JLUiCourse-Timed/actions/workflows/dotnet.yml)
[![License](https://img.shields.io/badge/license-GPLv3-blue.svg)](LICENSE.txt)

吉林大学选课系统的非官方桌面客户端，基于 [wzyyyyyyy/JLUiCourse](https://github.com/wzyyyyyyy/JLUiCourse) 开发。使用 .NET 10 与 Avalonia，主要验证平台为 Windows x64。

同一个 `JLUiCourse.Timed.exe` 支持[手动和定时选课](#设置一次定时)以及[本机 MCP](#本机-mcp)。只用桌面界面时，直接打开程序即可，MCP 默认关闭。

> 请仅在学校允许的范围内使用本人账号。启用定时会授权客户端在目标时刻对当前批次的收藏课程发起真实选课请求。使用前请逐项核对收藏、批次和时间。不要同时运行多个客户端或外部点击任务。

## 从源码运行

安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)，在 Windows PowerShell 中执行以下命令。

```powershell
git clone https://github.com/coilofFaraday/JLUiCourse-Timed.git
Set-Location JLUiCourse-Timed
$env:AVALONIA_TELEMETRY_OPTOUT = "1"
dotnet run --project iCourse/iCourse.csproj -c Release -p:RuntimeIdentifiers=win-x64
```

如需配置 MCP 或在未安装 .NET 的 Windows x64 电脑上运行，建议在仓库根目录执行以下命令。部署时复制整个 `publish/win-x64` 目录，保留其中的 DLL。最后一行会打印配置 MCP 需要的可执行文件绝对路径。

```powershell
dotnet publish iCourse/iCourse.csproj -c Release -r win-x64 --self-contained true -p:RuntimeIdentifiers=win-x64 -o publish/win-x64
(Resolve-Path .\publish\win-x64\JLUiCourse.Timed.exe).Path.Replace('\', '/')
```

## 设置一次定时

1. 登录并完成验证码，选择选课批次。在学校系统核对收藏，移除不希望提交的课程。
2. 如需检查网络时间源，点击“测试校时”。这一步不启动选课，也不代替定时任务自己的校时。
3. 输入北京时间，格式为 `yyyy-MM-dd HH:mm:ss`。时间框默认留空。按实际开放时间填写，程序不会自动扣减网络延迟。
4. 点击“启用定时”，确认目标时间和倒计时。等待期间可以最小化窗口，请保持电脑唤醒、网络连接和登录有效。退出客户端会丢弃计划。
5. 首发前可点击“取消定时”。启动后可用“停止选课”停止后续尝试，已发出的请求可能仍被处理。请在校方系统核实最终结果。

## 定时设置

在主窗口的「定时选课」区域点击 **定时设置**，修改后点击 **保存设置**。无需登录即可设置。点击「恢复默认」后仍需保存，点击「取消」会丢弃本次编辑。计划等待或执行期间不能修改参数，请先取消计划或停止任务。

| 选项 | 默认值 | 作用 |
| --- | --- | --- |
| 最大迟到容忍时间 | 180 秒 | 可填 1–86400 秒。只限制已启用计划的首次提交，设为 1 秒可恢复旧行为 |
| 提前读取收藏 | 3 秒 | 可填 0–120 秒。填 0 会在目标时刻才开始读取。提前读取不会提前提交 |
| 自动网络校时 | 开启 | 关闭后按本机时间计时，仍可手动测试时间源 |
| 提前校时 | 30 秒 | 可填 4–3600 秒。启用校时时，须比预读收藏至少早 4 秒 |
| 校时所需最短剩余时间 | 12 秒 | 至少 3 秒且小于校时提前量。剩余时间不足或距预读不足 3 秒时跳过网络校时 |

例如目标是 **08:59:58**，容忍时间为 **180 秒**。程序准备好后最早在 08:59:58 提交。若因卡顿到 09:00:02 才准备好，就立即发送。到 09:02:58 仍未首次提交则放弃本轮。**容忍时间不会让程序额外等待 180 秒**，也不会延长单次网络请求超时。登录失效、读取收藏失败或收藏为空仍会中止任务。

桌面与 MCP 使用同一套设置，保存位置为 `%APPDATA%\JLUiCourse-Timed\schedule.json`。重启保留设置，不恢复计划。新建计划的目标必须在未来。

## 本机 MCP

### 1. 打开桌面窗口

在 Windows 上双击 `JLUiCourse.Timed.exe`，在左侧勾选 **启用本机 MCP**。先保持 **允许 MCP 控制** 关闭。每次重启桌面程序后都要重新启用。一个 Windows 用户只在一个窗口启用 MCP。

### 2. 配置 MCP 客户端

在支持本地 stdio 的客户端中添加服务器。若客户端使用 `mcpServers` 格式，将下面的 `jluicourse` 项合并到现有配置，保留其他服务器。把 `command` 换成上一步打开的程序的实际绝对路径。JSON 路径可用正斜杠，路径包含空格也无需额外加引号。

```json
{
  "mcpServers": {
    "jluicourse": {
      "command": "C:/Apps/JLUiCourse-Timed/JLUiCourse.Timed.exe",
      "args": ["--mcp"]
    }
  }
}
```

若客户端提供表单，选择 **stdio**，命令填可执行文件路径，参数单独填 `--mcp`。保存后重新加载服务器。客户端会启动一个无窗口的转发进程，通过同一 Windows 用户的命名管道连接桌面窗口。无需填写 HTTP 地址或端口。

### 3. 验证连接，不提交选课

可以先向助手发送这句话。

> 请只调用 jluicourse 的 get_status，告诉我批次是否就绪、是否允许控制、当前任务状态。不要启动或修改任务。

能列出 15 个工具表明转发进程已启动。**收到 `get_status` 返回的状态字段，才表示已连上桌面窗口。**

| 字段 | 如何判断 |
| --- | --- |
| `batchReady` | 为 `false` 时，先在窗口完成登录、验证码和批次选择，再检查一次 |
| `controlEnabled` | 为 `false` 时可以查询和预览，无法执行控制操作 |
| `scheduleSettings` | 查看本轮生效的迟到容忍时间、预读和校时设置，单位为秒 |
| `state` | `idle` 为空闲，`waiting` 为等待定时，`running` 为正在执行 |

### 4. 查询、定时与停止

下面列的是工具名和参数对象。时间均为北京时间，格式为 `yyyy-MM-dd HH:mm:ss`。`2099-12-30 08:59:40` 仅作格式示例。先预览实际时间，再核对批次和全部收藏。

| 目的 | 工具 | 参数示例 |
| --- | --- | --- |
| 查看批次与收藏 | 依次调用 `list_batches`、`list_favorites` | 各传 `{}` |
| 按关键词查课 | `search_courses` | `{"keyword":"哲学","page":1}` |
| 离线预览，检查时间格式和剩余秒数 | `preview_schedule` | `{"target":"2099-12-30 08:59:40"}` |
| 测试网络校时 | `test_clock` | `{}` |
| 查看进度与逐门结果 | 依次调用 `get_status`、`get_results` | 各传 `{}` |

**仅在准备执行真实操作时**，勾选桌面窗口的 **允许 MCP 控制**，并在 MCP 客户端开启逐次确认。下列调用均会改变客户端状态或校方系统中的数据。请用实际查询结果替换示例中的批次和课程编号。启用计划或立即开始会对当前批次的**全部收藏**发起选课，定时模式按[定时设置](#定时设置)读取收藏，默认提前 3 秒。

| 目的 | 工具 | 参数示例 |
| --- | --- | --- |
| 使用窗口里已填的凭据发起登录，在窗口完成验证码 | `request_login` | `{"confirm":true}` |
| 使用 `list_batches` 返回的可选批次编号 | `select_batch` | `{"batchId":"批次编号","confirm":true}` |
| 收藏 `search_courses` 最近一页中 `id` 对应的课程 | `add_favorite` | `{"courseId":"课程编号","confirm":true}` |
| 切换模式，`rush` 为抢课，`scavenge` 为捡漏 | `set_mode` | `{"mode":"rush","confirm":true}` |
| 启用一次定时 | `arm_schedule` | `{"target":"2099-12-30 08:59:40","confirm":true}` |
| 取消等待中的计划，时间须与原计划一致 | `cancel_schedule` | `{"target":"2099-12-30 08:59:40","confirm":true}` |
| 立即开始选课 | `start_selection` | `{"confirm":true}` |
| 停止后续尝试，已发送的请求仍可能成功 | `stop_selection` | `{"confirm":true}` |

启用定时后，用 `get_status` 核对 `state` 和 `target`。等待期间保持桌面程序运行，**关闭 MCP 不会取消已有计划，退出桌面程序会丢失计划**。遇到超时、断线或结果不明确时，先查状态和校方系统，避免重复提交。参数和权限速查见 [MCP 工具表](MCP.md#工具)。

### 连接排查与隐私

- **没有工具**：确认填写了实际的 EXE 路径和独立参数 `--mcp`，并保留完整发布目录。旧版程序需要更新。
- **可以预览但查不到状态**：预览可离线完成。检查主窗口是否启用 MCP，两个进程是否在同一台 Windows 电脑、同一用户下运行。
- **查询成功但控制被拒绝**：检查控制开关、`confirm` 是否为布尔值 `true`，以及是否已有任务在运行。等待中的计划用 `cancel_schedule`，执行中的任务用 `stop_selection`。
- **保护账号与课程信息**：账号、密码和验证码只在桌面窗口填写。启用后，同一 Windows 用户下的其他程序也能访问管道。确认字段由调用方提供，请只连接可信客户端。详见 [安全说明](SECURITY.md)。

## 从设定到首发

下表使用默认设置。

| 阶段 | 客户端行为 |
| --- | --- |
| 距目标约 30 秒 | 并行向四个 NTP 主机请求时间，整轮预算约 1.8 秒。启用时剩余 12 至 30 秒会立即校时，不足 12 秒直接采用本机时间。 |
| 校时结束 | 把选定的 UTC 时刻与本机单调计时器配对。之后倒计时不再依赖外部时间接口，不改系统时间。 |
| 距目标约 3 秒 | 请求一次收藏列表并准备提交。此时以后修改收藏可能不会反映在本次任务中。 |
| 到达目标 | 准备就绪即发送。未就绪时，允许在目标后不足 180 秒内首次发送。 |
| 首发后 | 沿用上游按课程并发和重试的机制。迟到容忍时间只约束启动，不限制后续重试。 |

**如何看待时间误差？** 客户端记录的是本地发起请求的时刻，首个请求的响应耗时还包括网络、排队和服务端处理。NTP 时间可能与选课服务器不同，系统负载和休眠也会影响调度。无法保证请求到达时刻或选课结果。

校时使用 UDP 123 访问 `ntp.aliyun.com`、`ntp1.aliyun.com`、`ntp.tencent.com`、`ntp.ntsc.ac.cn`。往返超过 300 ms 或偏差超过 5 秒的样本被排除。选用另一主机在 50 ms 内印证的低延迟样本。无可用共识时提示回退到本机时间，请先确认系统时间正确。

## 常见问题

- **校时失败还能运行吗？** 可以。先检查系统时间。若计划时间或本机时间错误，请取消并重新设置。
- **为什么没提交？** 查看界面是否提示登录失效、收藏为空、读取超时或已超过迟到容忍时间。重新确认批次和状态后再决定是否手动操作。
- **一次定时只发一次请求吗？** 一次定时启动一轮选课。定时模式每门课同时最多有一个请求在途，不同课程可以并行，遇到可重试结果还会再次尝试。手动模式保留上游每门课两条通道的行为。请遵守校方限流和使用要求。
- **本地数据在哪里？** Windows 使用 `%APPDATA%\JLUiCourse-Timed`，与原版隔离。用户名、批次和偏好保存在本地。仅勾选自动登录且 Windows 当前用户保护可用时保存受保护的密码。请勿共享该目录。详见 [安全说明](SECURITY.md)。

## 开发与测试

```powershell
dotnet test iCourse.Tests/iCourse.Tests.csproj -c Release -p:RuntimeIdentifiers=win-x64
```

测试使用模拟 HTTP 响应、可控时钟和无界面 UI，不需要学校账号。参见 [贡献指南](CONTRIBUTING.md) 和 [变更记录](CHANGELOG.md)。

| 位置 | 职责 |
| --- | --- |
| [SelectionSchedule.cs](iCourse/Services/SelectionSchedule.cs) | 北京时间解析、等待、取消和首次发送窗口 |
| [NetworkClock.cs](iCourse/Services/NetworkClock.cs) | NTP 报文校验、样本筛选、单调时间基准 |
| [JLUiCourseApi.cs](iCourse/Helpers/JLUiCourseApi.cs) | 会话、批次、收藏读取和任务生命周期 |
| [CourseSelectionEngine.cs](iCourse/Services/CourseSelectionEngine.cs) | 按课程推进状态，处理重试与停止 |
| [iCourse.Tests](iCourse.Tests) | 定时、网络、凭据和界面回归测试 |

## 来源与许可

基于 [上游提交 8f33337](https://github.com/wzyyyyyyy/JLUiCourse/commit/8f333378f844c3142a9ae4105d99d3c1573226e0)。感谢 wzyyyyyyy 和上游贡献者。定时版由 coilofFaraday 维护，修改记录见 [CHANGELOG.md](CHANGELOG.md)。本项目沿用上游 [GNU GPL 第 3 版](LICENSE.txt)，与吉林大学及其选课系统的运营方无隶属或授权关系。
