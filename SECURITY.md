# 安全与问题反馈

本项目处于测试阶段。请先查看[隐私说明](PRIVACY.md)，确认自己了解程序会访问哪些本机数据。

## 下载和授权

1. 优先从[项目发布页](https://github.com/magic-molmol/LeiTimeGuard/releases)获取软件，也可按 [README](README.md) 从源码构建。不要运行来历不明的重打包版本。
2. 如果发布页提供了 SHA-256 校验值，可在下载目录使用 PowerShell 执行 `Get-FileHash -Algorithm SHA256 -LiteralPath .\LeiTimeGuard.exe`。仅与同一版本、同一文件的校验值比较。若下载的是 ZIP，请改用 ZIP 文件名和 ZIP 对应的校验值。
3. 校验值只能帮助确认文件是否一致。收到管理员权限提示时，核对程序路径和来源。若不确定，请取消并自行在雷神客户端管理时长。

## 反馈渠道

| 情况 | 如何处理 |
| --- | --- |
| 未识别游戏、暂停失败或误暂停 | 先在雷神中手动确认时长。通过[问题反馈](https://github.com/magic-molmol/LeiTimeGuard/issues/new/choose)提交版本号、脱敏步骤和预期结果。 |
| 程序访问了不应访问的数据、发生越权或疑似泄露 | 先退出程序。如果仓库的 Security 页面提供私下报告入口，请优先使用。若暂未开放，请仅在公开 Issue 中请求私下联系，不要公开复现细节或敏感附件。 |
| 误发了账号凭据或日志 | 立即移除公开内容，并通过对应服务的官方渠道处理可能已泄露的登录凭据。不要继续转发原文。 |

公开内容请移除账号、设备名、用户名、完整路径、IP 地址、令牌和验证码。不要粘贴雷神原始日志，不要上传完整屏幕截图。导出诊断文件后也请先用文本编辑器检查，再自行决定分享哪些字段。

## Security reports

If the repository offers private vulnerability reporting under **Security**, use it. Otherwise, open an issue asking for a private contact channel without publishing sensitive details. Never post raw client logs, credentials, screenshots of account details, or unreviewed diagnostics.
