# 机器人一键检查

Windows 桌面工具，通过 SSH 只读检查宇树 G1 和西湖 O1。分别显示头部、左右腕摄像头和左右灵巧手状态，支持识别本机 Axis Studio 动捕接收器 IP。G1 可读取电池、29 个关节和左右 BrainCo 灵巧手的实时反馈。手指保持静止也能检查通信。点击机体示意图可定位部件，也可复制本次检查报告。程序不会打开相机画面或驱动关节。

[下载最新版 WLRobot.exe](https://github.com/Fish-and-chips/WLRobot-releases/releases/latest/download/WLRobot.exe) · [版本记录](https://github.com/Fish-and-chips/WLRobot-releases/releases) · [使用说明](使用说明.md)

![WLRobot 主窗口](源码/preview.png)

## 在其他电脑使用

1. 把程序放在当前 Windows 用户可写入的文件夹中。本地构建可直接使用「机器人一键检查.exe」，GitHub 下载版请保留 WLRobot.exe 原名。需要 .NET Framework 4.8 和 Windows OpenSSH 客户端。
2. 输入机器人地址、SSH 用户名和密码，点击「查询」。也可留空密码使用默认 SSH 密钥。首次使用请按实际接线核对左右腕摄像头插口。
3. 在能访问 GitHub 时，点右上角「检查更新」。有新版本时会显示更新说明，确认后校验文件、保留旧版并重启。本机连接设置和端口绑定独立于 EXE。

## 开发与发布

桌面版[源码](https://github.com/Fish-and-chips/WLRobot)和[安装包下载页](https://github.com/Fish-and-chips/WLRobot-releases/releases/latest)均可免登录访问。程序从 WLRobot-releases 获取更新，发布附件为 WLRobot.exe。请勿将现场凭据、配置或设备标识提交到公开仓库。

在 Windows 上用 PowerShell 7 运行。开发测试另需 Python 和 Paramiko。

```powershell
./源码/build.ps1
./源码/test.ps1
```

发布新版本时，先调整 `源码/Version.cs` 中的两个版本号，末位保留 0，构建并测试。将本次改动提交并推送到源码仓库 main 分支。关闭本机正在运行的 WLRobot 后，从项目根目录调用发布脚本，例如

```powershell
./源码/release.ps1 -Notes '改进摄像头插口识别。'
```

脚本使用 Git Credential Manager 中已登录的 GitHub 账号。它检查源码仓库提交、编译应用、创建版本标签，在下载仓库先建草稿，上传唯一的 EXE，核对 GitHub 返回的 SHA-256，最后发布正式版本。推送源码不会自动发布 EXE。若上传中断，请检查下载仓库的草稿和源码仓库的标签，勿覆盖已有正式版本。
