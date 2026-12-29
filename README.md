# FlowIsland

Windows 和 Ubuntu 上的桌面灵动岛。把 **Codex 和 Antigravity 剩余额度**、正在播放的音乐、硬件占用和时钟放在一条浮窗里。单击展开总览，随时查看详情或切歌。

**[下载最新版](https://github.com/yjx1233-dot/FlowIsland/releases/latest)** · [一页产品简介（PDF）](docs/FlowIsland-产品简介.pdf) · [Windows 使用说明](使用说明.md) · [Ubuntu 使用说明](ubuntu/README.md)

<p align="center">
  <img src="docs/images/mini.png" alt="FlowIsland 收起栏" width="440">
</p>
<p align="center">
  <img src="docs/images/home.png" alt="总览中的音乐、额度和硬件状态" width="46%">
  <img src="docs/images/settings.png" alt="自选收起栏内容和额度周期" width="46%">
</p>
<p align="center"><sub>Ubuntu 版界面示例 · 总览与收起栏设置</sub></p>

## 开始使用

在[发布页](https://github.com/yjx1233-dot/FlowIsland/releases/latest)的 **Assets** 中选择对应系统的文件。

| 系统 | 下载文件 | 如何启动 |
| --- | --- | --- |
| Windows 10 22H2 / 11 x64，.NET Framework 4.8 或更高版本 | `FlowIsland-*-windows-x64.zip` | 解压后双击 `FlowIsland.exe` |
| Ubuntu 24.04 / 26.04 桌面版 | `flowisland_*_all.deb` | 在下载目录按下方命令安装，再从应用菜单打开 FlowIsland |
| Ubuntu 便携版 | `FlowIsland-*-ubuntu.tar.gz` | 按[便携版说明](ubuntu/README.md#安装和启动)安装依赖，解压后运行 `./FlowIsland/flowisland` |

```bash
sudo apt install ./flowisland_*_all.deb
```

Ubuntu 版使用 Python 3 和 Qt 6，推荐 X11 或带 XWayland 的桌面会话。纯 Wayland 环境可能限制窗口置顶、拖动定位和全屏自动隐藏。

## 把常看的信息放在一起

1. **单击小岛进入总览**，点额度卡片打开「剩余额度」。Codex 和 Antigravity 可分别开启检测，约每 5 分钟刷新一次。
2. **点「收起时显示」**，勾选想看的内容。例如把「Codex 每周」「Gemini 5 小时」和 CPU 占用放在一起。每个来源可指定一个周期或模型组，暂时没有读数时显示「—」。
3. **滚动切换详情**。混搭时最多五项同屏，六到七项分两页。滚轮在组合和单项之间切换，保留原来的勾选。
4. **右键选择「顶部位置 → 浮动」**，拖动小岛到顺手的位置。右键菜单还可切换显示器和外观。
5. **右键勾选「萌宠」**，小蜘蛛侠会沿收起栏活动。贴顶时走下沿和两侧，贴底时走上沿和两侧。切换长短栏时，角色随边框调整位置和间距。
6. **打开「萌宠设置」**，切换单人或双人，调整大小、移动速度、动作频率、全屏隐藏和低功耗模式。所有皮肤都能使用，双人模式还可右键选择「来场对打」。

只想看本机信息？关闭两项额度检测后，可直接在额度页组合音乐、CPU、内存、GPU 和时钟。两套选择分别保存。

## 数据来源与隐私

- **额度**　自动更新需要本机有兼容的 Codex 或 Antigravity 命令行工具（CLI），并已登录对应账号。可在「组件管理」指定程序或按需安装 Antigravity CLI。仅安装桌面客户端时，能否查询取决于随附工具和账号状态。
- **音乐**　在总览查看曲名、播放或暂停、切换上下首。Windows 优先使用系统媒体会话，也支持网易云音乐和 QQ 音乐的兼容模式。Ubuntu 通过 `playerctl` 控制支持 MPRIS 的播放器。
- **硬件**　温度与显卡读数取决于传感器和驱动。Windows 在「组件管理」点「内置测温」，单独授权测温进程即可直接读取支持的 CPU，无需运行 Core Temp。首次使用需要安装 [PawnIO 官方签名版驱动](https://pawnio.eu/)。Ubuntu 直接读取内核公开的温度数据。
- **隐私**　额度查询沿用本机工具的登录状态，FlowIsland 不直接读取密码、令牌或聊天记录。隐藏某项额度只改变显示，关闭该来源的自动检测才会停止查询。偏好保存在本机。

## 从源码构建与测试

在 Windows 上准备 64 位 .NET Framework 4.8 编译工具、Python 3.10 或更高版本及 PyQt6。首次编译会下载 [LibreHardwareMonitor 0.9.6](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases/tag/v0.9.6) 的 .NET Framework 包，校验 SHA-256 后嵌入 CPU 监控库和依赖，详见[开源许可](docs/thermal-licenses.txt)。在仓库根目录运行以下命令，测试两个平台并生成同版本的安装包、便携包、源码包和 SHA-256 校验清单。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\release.ps1 -RequireQt
```

从 GitHub 下载的源码默认只在本地打包。新增或删除源码文件时，请同步更新 `tools/public-files.txt`，以便源码包包含构建所需的全部文件。

已配置 GitHub 发布的维护者可加 `-LocalOnly` 进行本地试打包。若上传中断，用 `-RetryPublish -Version 原版本号` 从原输出目录继续，避免重复构建。发布配置只保存在维护者本机。

只测试 Windows 版可运行 `./build.ps1 -Test`。在 Ubuntu 上安装 PyQt6 后，可从仓库根目录运行离屏测试。

```bash
PYTHONPATH=ubuntu QT_QPA_PLATFORM=offscreen python3 -B -m unittest discover -s ubuntu/tests
```
