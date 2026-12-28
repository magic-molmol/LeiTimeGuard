# 隐私说明

适用版本为 LeiTimeGuard v0.1.0-beta。程序在本机识别游戏、读取雷神界面并尝试暂停。无需向本工具提供账号、密码、验证码或访问令牌。

## 程序读取什么

| 用途 | 数据与处理方式 |
| --- | --- |
| 寻找雷神 | 当前 Windows 会话的进程信息和已安装应用的注册表记录。 |
| 判断哪个游戏正在加速 | 雷神安装目录中的游戏目录数据、`main` 和 `socket` 日志。原始行可能带有账号、网络或会话数据，程序在本机解析相关事件。请勿公开这些日志。 |
| 匹配游戏与进程 | Steam 库和安装清单、Epic 安装清单、游戏编号、启动记录、运行状态、进程名称与程序路径。 |
| 识别暂停及确认按钮 | 在内存中取得雷神窗口画面，再用 Windows 的本地文字识别组件读取按钮和确认提示。屏幕采样时，覆盖同一区域的其他内容也可能进入内存。工具不把这些画面保存为截图文件。 |

## 保存在哪里

在文件资源管理器地址栏输入 `%LOCALAPPDATA%\LeiTimeGuard` 可查看当前用户的数据。实际文件取决于使用过的功能。

| 文件 | 内容 |
| --- | --- |
| `settings.ini` | 等待时间、语言、自动跟随及面板显示偏好 |
| `learned.tsv` | 自动匹配过的游戏编号与本机安装标识，可能反映游戏使用情况 |
| `guard.log` | 近期运行状态、时间和可能出现的游戏名称 |
| `stats.txt` | 界面核实的暂停次数。计数不能换算为节省的时长或费用 |

首次手动运行默认启用自动跟随，启用时，程序在当前用户的 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 下写入名为 `LeiTimeGuard` 的启动项，其中含程序路径及 --auto 参数。关闭自动跟随会移除此项并停止监听。

## 何时联网

游戏识别和窗口操作在本地进行。仅在点击「检查更新」时，工具会向 [GitHub Releases API](https://api.github.com/repos/magic-molmol/LeiTimeGuard/releases) 请求版本信息。GitHub 可收到 IP 地址、请求时间及客户端请求头等网络信息。工具不随更新请求上传游戏库、日志、账号或截图，也不会自动安装新版。

点击「去 GitHub 点星」、打开下载链接或提交 Issue 时，你的浏览器会与相应网站通信。点星按钮只打开项目主页，是否点 Star 由你决定。雷神客户端和游戏自身的联网及数据处理由各自的服务方负责。

## 导出与清除

诊断导出由你发起，内容限于版本、环境是否就绪、数量和等待时间等摘要。它不会自动提交到 GitHub。即使已经脱敏，也请先检查文件内容，再决定是否分享。

在「设置」关闭自动跟随，然后选择「更多设置 → 删除本工具的数据并退出」。普通「退出保护」不会删除本机数据。自行导出的文件需在保存位置另行删除。旧版本的启动快捷方式、其他软件的日志和已公开到网站上的材料不会随之清除。

## English summary

Detection uses local client logs, installed-game metadata, process information, and in-memory window images. Local settings, matching data, status history and statistics live under `%LOCALAPPDATA%\LeiTimeGuard`. Update checks contact GitHub only on request. Diagnostics are saved locally for your review. Do not post raw logs or account details. Turn off auto-follow and choose Delete app data and quit in More settings and remove any separately exported files yourself.
