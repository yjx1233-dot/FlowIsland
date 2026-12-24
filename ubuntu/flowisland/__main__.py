"""FlowIsland: one instance per Linux desktop user."""
import argparse
import os
from pathlib import Path
import sys
import tempfile

from . import state


def parse():
    parser = argparse.ArgumentParser(prog="flowisland", description="FlowIsland 灵动岛")
    commands = parser.add_mutually_exclusive_group()
    for page in ("home", "quota", "hardware", "tools", "downloads"):
        commands.add_argument("--" + page, dest="page", action="store_const", const=page)
    commands.add_argument("--progress", type=int, metavar="PERCENT")
    commands.add_argument("--smoke-test", action="store_true",
                          help="在独立配置下测试界面，不查询账号")
    parser.add_argument("title", nargs="?", default="任务进度")
    args = parser.parse_args()
    if args.progress is not None and not -1 <= args.progress <= 100:
        parser.error("进度范围为 -1 至 100，-1 表示失败")
    return args


def main():
    args = parse()
    if args.progress is not None:
        state.progress(args.progress, args.title)
        return 0
    if args.smoke_test:
        os.environ["QT_QPA_PLATFORM"] = "offscreen"
    elif os.environ.get("DISPLAY"):
        # Compositors are allowed to ignore client-specified absolute positions
        # for native Wayland surfaces. Prefer XWayland if the session offers it.
        os.environ.setdefault("QT_QPA_PLATFORM", "xcb;wayland")
    elif sys.platform.startswith("linux") and not any(os.getenv(k) for k in ("WAYLAND_DISPLAY", "QT_QPA_PLATFORM")):
        print("请在 Ubuntu 图形桌面运行。离屏验证可用 flowisland --smoke-test。", file=sys.stderr)
        return 2

    try:
        from PyQt6.QtCore import QLockFile, QStandardPaths
        from PyQt6.QtGui import QIcon
        from PyQt6.QtNetwork import QLocalServer, QLocalSocket
        from PyQt6.QtWidgets import QApplication
        from .ui import Island
    except ImportError as error:
        print(f"{error}\n请安装依赖 sudo apt install python3-pyqt6 libqt6svg6", file=sys.stderr)
        return 1

    app = QApplication(["FlowIsland"])
    app.setApplicationName("FlowIsland")
    app.setDesktopFileName("flowisland")
    app.setWindowIcon(QIcon(str(Path(__file__).with_name("icon.svg"))))
    app.setQuitOnLastWindowClosed(False)
    if args.smoke_test:
        with tempfile.TemporaryDirectory() as directory:
            widget = Island(state.Settings(directory), offline=True)
            widget.settings.update(codex=False, agy=False, motion=False)
            for page in ("mini", "home", "quota", "hardware", "tools", "downloads"):
                widget.navigate(page)
                app.processEvents()
                if widget.grab().isNull() or not widget.targets:
                    raise RuntimeError(page)
            widget.shutdown()
            widget.close()
        print("PASS FlowIsland Qt offscreen (6 pages)")
        return 0

    runtime = QStandardPaths.writableLocation(QStandardPaths.StandardLocation.RuntimeLocation)
    directory = Path(runtime or state.CACHE) / "flowisland"
    directory.mkdir(parents=True, exist_ok=True, mode=0o700)
    channel = str(directory / "control")
    lock = QLockFile(str(directory / "session.lock"))
    lock.setStaleLockTime(0)
    if not lock.tryLock(0):
        client = QLocalSocket()
        client.connectToServer(channel)
        if not client.waitForConnected(1500):
            print("已有实例正在启动，请稍后重试。", file=sys.stderr)
            return 1
        client.write((args.page or "mini").encode("ascii") + b"\n")
        client.waitForBytesWritten(1000)
        client.disconnectFromServer()
        return 0
    server = QLocalServer()
    server.setSocketOptions(QLocalServer.SocketOption.UserAccessOption)
    QLocalServer.removeServer(channel)
    if not server.listen(channel):
        print("无法建立本机控制通道。", file=sys.stderr)
        return 1
    island = Island(state.Settings())
    clients = set()

    def accept():
        while server.hasPendingConnections():
            client = server.nextPendingConnection()
            clients.add(client)

            def receive(sock=client):
                if sock.canReadLine():
                    command = bytes(sock.readLine(24)).strip().decode("ascii", "ignore")
                    if command in ("mini", "home", "quota", "hardware", "tools", "downloads"):
                        island.reveal(command)
                    sock.disconnectFromServer()

            client.readyRead.connect(receive)
            client.disconnected.connect(lambda sock=client: clients.discard(sock))
            client.disconnected.connect(client.deleteLater)
            receive()
    server.newConnection.connect(accept)
    app.aboutToQuit.connect(island.shutdown)
    island.reveal(args.page or "mini")
    status = app.exec()
    server.close()
    lock.unlock()
    return status


if __name__ == "__main__":
    sys.exit(main())
