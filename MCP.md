# Windows 本机 MCP

## 连接

1. 使用带 MCP 的版本。打开 `JLUiCourse.Timed.exe`，在左侧勾选“启用本机 MCP”。每次打开窗口都要重新启用，同一 Windows 用户只启用一个窗口。
2. 在支持 stdio 的 MCP 客户端配置中加入下面的服务器，将路径替换成同一个程序的实际绝对路径。由 MCP 客户端管理带 `--mcp` 的进程。这个进程只负责转发请求，不会打开第二个登录窗口。
3. 先调用 `get_status` 查看连接。只有 `preview_schedule` 可以在未打开主窗口时离线使用。看到工具列表只表示 stdio 服务可用。
4. 需要执行操作时，核对当前批次及收藏，在主窗口勾选“允许 MCP 控制”，在 MCP 客户端保留逐次确认。每个写操作还必须传入 `"confirm": true`。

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

## 工具

所有时间均按北京时间 `yyyy-MM-dd HH:mm:ss` 输入。表中“控制”表示需同时启用控制并传入确认参数。可在客户端手动完成登录和选批次。

| 工具 | 其他参数 | 控制 | 用途 |
|---|---|---|---|
| `get_status` | 无 | 否 | 查看批次就绪、控制权限、模式、状态、计划时间与进度计数 |
| `preview_schedule` | `target` | 否 | 离线检查未来时间，换算 UTC 和剩余秒数 |
| `test_clock` | 无 | 否 | 测试网络时间源，不修改系统时钟 |
| `request_login` | 无 | 是 | 用窗口内已填凭据发起登录，验证码和登录弹窗由本人处理 |
| `list_batches` | 无 | 否 | 列出登录时取得的批次及选择状态 |
| `select_batch` | `batchId` | 是 | 切换到列表中的可选批次 |
| `search_courses` | `keyword`、可选 `page` | 否 | 查询课程，页码 1 至 1000，每页 15 条 |
| `add_favorite` | `courseId` | 是 | 收藏最近查询页中的一门课，使用返回的 `id` |
| `list_favorites` | 无 | 否 | 读取当前批次的收藏 |
| `set_mode` | `mode` | 是 | `rush` 抢课或 `scavenge` 捡漏 |
| `arm_schedule` | `target` | 是 | 启用一次定时，按桌面设置预读全部收藏（默认提前 3 秒） |
| `cancel_schedule` | 原 `target` | 是 | 取消目标时间匹配的待执行计划 |
| `start_selection` | 无 | 是 | 立即对当前批次的全部收藏发起真实选课 |
| `stop_selection` | 无 | 是 | 请求停止后续尝试，已发请求仍可能成功，不会退课 |
| `get_results` | 无 | 否 | 返回最近一轮各门课的状态、尝试数与耗时 |

例如调用 `preview_schedule` 时传入 `{"target":"2099-12-30 08:59:40"}`。该例仅预览，不会设置定时。查询时可向 `search_courses` 传入 `{"keyword":"哲学","page":1}`。拒绝未声明的参数，切勿在对话中填写密码或令牌。

## 定时参数

在桌面窗口选择「定时设置」并保存。调用 `get_status` 可读取 `scheduleSettings`，包括迟到容忍秒数 `lateToleranceSeconds`（默认 180）、预读提前秒数 `prefetchSeconds`（默认 3）、自动校时开关 `networkSync`、校时提前秒数 `syncLeadSeconds` 和校时所需最短剩余秒数 `minSyncSeconds`。

`arm_schedule` 采用已保存的参数，只接受未来的目标时间。计划到点后若尚未首次发送，且仍在容忍时段内，准备好后立即发送。等待时仍可用原目标时间调用 `cancel_schedule`。详见[定时设置](README.md#定时设置)。

## 运行与断开

- 主窗口需要保持运行，电脑需要保持唤醒和联网。关闭接口或 MCP 客户端不会取消已经启用的计划。退出桌面程序后，计划和校时均结束，重新启动不会恢复计划。
- 计划等待或执行中，先查状态和结果，不能重复开始。取消或停止后再次确认状态。请求超时或断线时，先核对客户端和教务系统，避免重复提交。开始、排队和请求停止都不能证明选课结果。
- 服务仅通过标准输入输出和当前 Windows 用户的命名管道连接，不监听 TCP 端口。同一用户下的其他程序也可访问已启用的管道。返回的课程和批次可能被 MCP 客户端转发给模型，详见 [安全说明](SECURITY.md)。
