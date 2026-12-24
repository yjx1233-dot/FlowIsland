# 在 FlowIsland 中显示浏览器下载百分比

这项功能可选。只使用主程序时，FlowIsland 通过 Windows 下载文件夹观察文件大小和写入速度。浏览器提供可靠总量后，主程序才能显示正在下载的百分比。

## 为当前用户安装

1. 在项目根目录打开 **Windows PowerShell 5.1**，按浏览器执行下面的一条命令。脚本使用随 Windows 安装的 .NET Framework x64 编译器，复制扩展并为当前用户注册 Native Messaging 主机。无需管理员权限。

   `.\browser\Setup.ps1 -Action Install -Browser Edge`

   `.\browser\Setup.ps1 -Action Install -Browser Chrome`

2. 打开对应的 Edge 或 Chrome 扩展管理页，启用开发人员模式，选择“加载解压缩的扩展”，指向脚本输出的文件夹。核对扩展 ID 为 `oonbkkhoilgajenobkleepnakhclonlg`。组织策略若禁止加载本地扩展，可以继续使用文件夹监测。
3. 在 FlowIsland 的“实时信息”中启用下载文件夹活动。使用普通浏览窗口下载一个大小已知且持续数秒的文件，查看小岛或总览的下载行。刚开始还没有总量，或者下载过快时，可能只看到已收字节或完成提示。

## 显示和隐私边界

- 扩展使用 [浏览器下载 API](https://developer.chrome.com/docs/extensions/reference/api/downloads) 查询当前活动任务及刚刚结束的任务。每约 750 毫秒读取一次。没有活动下载时停止轮询并关闭连接。扩展不处理隐身下载。独立的文件夹监测仍可能看到下载目录中的临时文件。
- 传递给主机的内容限于本次会话中的任务标识、文件基名、已收字节、总字节、活动数和状态。不传递目录、网址、请求头或文件内容。扩展没有网页访问权限。主机使用[标准输入](https://developer.chrome.com/docs/extensions/develop/concepts/native-messaging)和当前用户、当前会话的共享内存，不开网络端口，不记录下载历史。
- 同一浏览器配置中优先显示最近开始的活动任务及本配置活动数。多个配置或浏览器同时上报时，以最新一条快照为准，数量不跨来源相加。名称、总量、已收字节和速度来自同一任务。
- 仅当浏览器提供大于零且不小于已收量的总量时才计算进度。传输中向下取整，最高 99%，确认完成后为 100%。超过 5 秒没有新报告会退回文件夹监测。暂停、取消、下载到其他目录及浏览器未提供总量时，文件夹回退可能短时显示旧数据或不显示。
- 关闭应用中的监测会释放共享内存。要停止浏览器侧的活动查询，请在扩展管理页停用或移除该扩展。

## 移除

先在对应浏览器中移除扩展，再从项目根目录执行相应命令。脚本只移除本用户对应的主机注册和安装文件。

`.\browser\Setup.ps1 -Action Remove -Browser Edge`

`.\browser\Setup.ps1 -Action Remove -Browser Chrome`

## 独立验收

从项目根目录运行 `.\tests\BrowserDownloadProgress.ps1`。脚本用隔离的无头 Edge 配置下载本地生成的数据，捕获真实 API 消息，再通过专用测试通道将消息回放给独立主机。该测试不修改注册表，也不覆盖手动安装后浏览器直接启动主机的步骤。
