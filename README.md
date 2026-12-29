# JLUiCourse-Timed

[![Windows build and tests](https://github.com/coilofFaraday/JLUiCourse-Timed/actions/workflows/dotnet.yml/badge.svg)](https://github.com/coilofFaraday/JLUiCourse-Timed/actions/workflows/dotnet.yml)
[![License](https://img.shields.io/badge/license-GPLv3-blue.svg)](LICENSE.txt)

吉林大学选课系统的非官方桌面客户端。基于 [wzyyyyyyy/JLUiCourse](https://github.com/wzyyyyyyy/JLUiCourse) 开发，保留手动选课，增加按北京时间定时启动、网络校时、倒计时和首发耗时记录。使用 .NET 10 与 Avalonia，主要验证平台为 Windows x64。

> 请仅在学校允许的范围内使用本人账号。启用定时会授权客户端在目标时刻对当前批次的收藏课程发起真实选课请求。使用前请逐项核对收藏、批次和时间。不要同时运行多个客户端或外部点击任务。

## 本机 MCP

Windows 版可选启用 [MCP 接口](MCP.md)，在已打开的主窗口中查课、收藏、切换批次、定时或立即选课并跟踪结果。接口默认关闭，控制权限需单独开启。使用时请保持主窗口运行。

## 从源码运行

安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)，在 Windows PowerShell 中执行以下命令。

```powershell
git clone --branch feat/local-mcp https://github.com/coilofFaraday/JLUiCourse-Timed.git
Set-Location JLUiCourse-Timed
$env:AVALONIA_TELEMETRY_OPTOUT = "1"
dotnet run --project iCourse/iCourse.csproj -c Release -p:RuntimeIdentifiers=win-x64
```

如需在未安装 .NET 的 Windows x64 电脑上运行，执行以下命令。复制整个 `publish/win-x64` 目录，启动其中的 `JLUiCourse.Timed.exe`。

```powershell
dotnet publish iCourse/iCourse.csproj -c Release -r win-x64 --self-contained true -p:RuntimeIdentifiers=win-x64 -o publish/win-x64
```

## 设置一次定时

1. 登录并完成验证码，选择选课批次。在学校系统核对收藏，移除不希望提交的课程。
2. 如需检查网络时间源，点击“测试校时”。这一步不启动选课，也不代替定时任务自己的校时。
3. 输入北京时间，格式为 `yyyy-MM-dd HH:mm:ss`。时间框默认留空。按实际开放时间填写，程序不会自动扣减网络延迟。
4. 点击“启用定时”，确认目标时间和倒计时。等待期间可以最小化窗口，请保持电脑唤醒、网络连接和登录有效。退出客户端会丢弃计划。
5. 首发前可点击“取消定时”。启动后可用“停止选课”停止后续尝试，已发出的请求可能仍被处理。请在校方系统核实最终结果。

## 从设定到首发

| 阶段 | 客户端行为 |
| --- | --- |
| 距目标约 30 秒 | 并行向四个 NTP 主机请求时间，整轮预算约 1.8 秒。启用时剩余 12 至 30 秒会立即校时，不足 12 秒直接采用本机时间。 |
| 校时结束 | 把选定的 UTC 时刻与本机单调计时器配对。之后倒计时不再依赖外部时间接口，不改系统时间。 |
| 距目标约 3 秒 | 请求一次收藏列表并准备提交。此时以后修改收藏可能不会反映在本次任务中。 |
| 到达目标 | 检查本次任务的首次发送时间。若首次放行已经错过目标秒，跳过本次启动。 |
| 首发后 | 沿用上游按课程并发和重试的机制。目标秒只约束启动，不限制后续重试。 |

**如何看待时间误差？** 客户端记录的是本地发起请求的时刻，首个请求的响应耗时还包括网络、排队和服务端处理。NTP 时间可能与选课服务器不同，系统负载和休眠也会影响调度。无法保证请求到达时刻或选课结果。

校时使用 UDP 123 访问 `ntp.aliyun.com`、`ntp1.aliyun.com`、`ntp.tencent.com`、`ntp.ntsc.ac.cn`。往返超过 300 ms 或偏差超过 5 秒的样本被排除。选用另一主机在 50 ms 内印证的低延迟样本。无可用共识时提示回退到本机时间，请先确认系统时间正确。

## 常见问题

- **校时失败还能运行吗？** 可以。先检查系统时间。若计划时间或本机时间错误，请取消并重新设置。
- **为什么没提交？** 查看界面是否提示登录失效、收藏为空、读取超时或错过目标秒。重新确认批次和状态后再决定是否手动操作。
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
