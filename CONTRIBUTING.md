# 贡献指南

请从 `main` 创建分支。一次提交解决一个问题，描述触发条件、预期行为和验证方法。涉及时间或网络的改动，请同时提交回归测试。

## 本地验证

使用 .NET 10 SDK。在仓库根目录运行以下命令。

```powershell
dotnet test iCourse.Tests/iCourse.Tests.csproj -c Release -p:RuntimeIdentifiers=win-x64
dotnet publish iCourse/iCourse.csproj -c Release -r win-x64 --self-contained true -p:RuntimeIdentifiers=win-x64 -o publish/win-x64
git diff --check
```

- 在测试中注入模拟的 HTTP 处理器和时钟。禁止用真实账号或生产选课系统做压力测试。
- 修改定时逻辑时覆盖目标之前、目标时刻、容忍期限前后、迟到唤醒和取消路径。保持读收藏与提交的时序分离。
- 本地延迟测试记录模拟处理器收到请求的时间。报告测量条件，避免把这些数据描述为校方服务端的延迟。
- 提交前检查暂存文件。移除账号、学号、令牌、课程明细、日志、生成文件和个人路径。界面截图也需脱敏。
- 提交的代码沿用本项目的 GPLv3 许可。第三方代码须说明来源并保留其许可声明。
