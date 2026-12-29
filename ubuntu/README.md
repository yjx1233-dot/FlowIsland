# FlowIsland · Ubuntu 桌面版

目标系统为 Ubuntu 24.04 或 26.04 桌面版。界面使用系统 Python 和 Qt 6。安装包使用 Ubuntu 提供的 [python3-pyqt6](https://packages.ubuntu.com/python3-pyqt6) 和 [playerctl](https://packages.ubuntu.com/noble/playerctl)。支持 X11，在带有 XWayland 的 Wayland 会话里优先使用 XWayland。

## 安装和启动

把下载的 `.deb` 单独放在一个目录，在这个目录打开终端运行

```sh
sudo apt install ./flowisland_*_all.deb
flowisland
```

也可在应用菜单搜索 FlowIsland。若缺少依赖，检查系统的软件源是否开启 Universe 和联网。更新用同样的安装命令，先退出原实例。卸载用 `sudo apt remove flowisland`。偏好文件和自行安装的组件保留在个人目录。

使用便携包时，在下载目录运行以下命令。已具备依赖的电脑可跳过第一行。无需用管理员身份运行小岛。

```sh
sudo apt install python3-pyqt6 libqt6svg6 playerctl fonts-noto-cjk pulseaudio-utils x11-utils pciutils xwayland
tar xzf FlowIsland-*-ubuntu.tar.gz
./FlowIsland/flowisland
```

## 使用

- 单击收起的小岛打开总览。点击额度或硬件卡片查看详情。滚轮切页，在长列表内滚动查看。右上角箭头收起。
- 右键勾选「萌宠」可让小蜘蛛侠沿收起栏移动。开关默认关闭，重启后保留选择。所有皮肤均可搭配。贴顶时沿下方和两侧活动，贴底时沿上方和两侧活动，留白充足时可绕整圈。角色大小和间距会适应栏宽。展开和隐藏时暂停。建议在 X11 或 XWayland 下使用，原生 Wayland 可能限制透明窗口跟随定位。
- 右键打开「萌宠设置」，切换单人或双人。双人还可右键选择「来场对打」。大小、移动速度、动作频率分别提供 60%、80%、100%、120%、140% 五档。低功耗模式将刷新目标从每秒 30 帧降到约 12 帧，并将动作频率减半。「全屏自动隐藏」可以单独隐藏挂件，主岛隐藏时挂件始终一起隐藏。
- 在「剩余额度」顶部开关 Codex 和 Antigravity 的自动检测。点底部「收起时显示」可多选已开启的额度、音乐、CPU、内存、GPU 和时钟。再次点击取消，至少保留一项。隐藏额度只影响收起栏，不影响检测和明细。
- 在每个来源右侧的下拉菜单中选一个模型组或周期，例如 Codex 每周、Gemini 5 小时。选定后会勾选该来源。读数暂缺时显示「—」，选「自动」恢复显示该来源的第一项。
- 收起栏最多同屏显示五项。六到七项分两页显示，先看额度和音乐，再看硬件和时钟。混搭时滚轮循环切换组合和各个已选单项。两项检测都关闭时，额度页直接显示五个本地选项，另存一套组合。此时若只选一项，滚轮会切换并保存单选。升级保留原有选择。
- 右键可以切换外观、显示器、媒体、下载监测、全屏隐藏和登录自启。选择「顶部位置 → 浮动」，按住胶囊或面板空白处拖动。登录自启仅为当前用户创建带 FlowIsland 标识的桌面启动项，默认关闭。便携版设置自启后请勿移动目录。
- 媒体通过 MPRIS 和 playerctl 读取，优先显示播放中的会话。点击上首、播放或暂停、下首时控制相应播放器。需要播放器在 Linux 桌面发布 MPRIS 会话，未接入的播放器无法通过通用接口控制。
- CPU 和内存来自 /proc，CPU 温度来自 Linux 内核公开的 hwmon 或合适的 thermal_zone，无需 Core Temp。GPU 按驱动支持读取 sysfs 或 nvidia-smi。CPU 百分比需要两次采样。没有硬件读数时显示「—」。不写入传感器配置。
- 下载活动识别最近五分钟内有更新的浏览器临时下载文件。可用 `flowisland --progress 40 "编译项目"` 向小岛报告本机任务。完成时传入 100，失败时传入 -1。超过五分钟没有更新的任务会过期。
- 直接入口包括 `flowisland --home`、`--quota`、`--hardware`、`--tools`、`--downloads`。已运行时会通知原实例切页。托盘显示和覆盖其他窗口的能力取决于桌面环境。

## 额度和组件

Codex 使用本机 codex app-server 的 account/rateLimits/read。Antigravity 使用 agy usage --json。只有启用的来源才会定时查询，间隔约五分钟。可在「组件管理」指定已信任的可执行程序。登录及网络通信交给各自的 CLI，小岛不读取登录令牌。请先用对应账号完成登录，安装桌面客户端不代表一定具备 CLI 或可用的登录状态。

Antigravity 缺失时，可在「组件管理」点击「安装 AG CLI」。仅在点击后下载。支持 Linux x86-64 和 ARM64。安装器从 Google 的 [x64 清单](https://antigravity-cli-auto-updater-974169037036.us-central1.run.app/manifests/linux_amd64.json) 或 [ARM64 清单](https://antigravity-cli-auto-updater-974169037036.us-central1.run.app/manifests/linux_arm64.json) 读取下载地址和 SHA-512，校验后放入 `~/.local/share/flowisland/tools/agy`。不执行远端脚本，不覆盖已有 CLI，不修改 PATH。预留约 600 MiB 空间。若需登录，可在终端运行这个程序，参考 [Google 官方说明](https://antigravity.google/docs/getting-started/?app=antigravity&tab=cli)。

默认配置文件位于 `~/.config/flowisland/settings.json`。移动或移除文件前先从菜单退出。任务进度位于 `~/.cache/flowisland/progress.json`。两者遵循 XDG 目录约定。

## 验证与边界

- `flowisland --smoke-test` 用临时配置离屏绘制六个页面，不查询账号。使用便携版时把命令名换成 ./FlowIsland/flowisland。
- 实机可依次检查单击总览、双关后的五种显示、浮动拖动、重启恢复位置、实际额度和媒体控制。遇到纯 Wayland 无法置顶、绝对定位、跨屏或检测其他原生 Wayland 窗口全屏状态时，可改用带 XWayland 的会话。
- Ubuntu 的内核测温无需 PawnIO 或 Windows 授权。Windows 的通知读取、浏览器原生消息扩展、Core Temp 驱动和未接入系统媒体的专用快捷键没有移植到 Ubuntu。Windows 和 Ubuntu 的偏好、账号、组件互相独立，发布包使用同一版本号。
