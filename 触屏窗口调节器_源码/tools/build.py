# -*- coding: utf-8 -*-
"""编译「触屏窗口调节器」并写入图标。

用法：
    python tools/build.py                 # 编译并覆盖 ..\\触屏窗口调节器.exe
    python tools/build.py --out xxx.exe   # 编译到指定路径（用于测试）
    python tools/build.py --no-install    # 只编译到 构建产物/，不覆盖正式 exe

依赖：Windows 自带的 .NET Framework 4.x csc.exe（无需安装 SDK）。
"""
import argparse
import os
import shutil
import subprocess
import sys
import tempfile

SRC_DIR = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
WORKSPACE = os.path.dirname(SRC_DIR)
SOURCE = os.path.join(SRC_DIR, "Program.cs")
ICON = os.path.join(SRC_DIR, "app.ico")
CSC_CANDIDATES = [
    r"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe",
    r"C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe",
]


def find_csc():
    for path in CSC_CANDIDATES:
        if os.path.isfile(path):
            return path
    sys.exit("未找到 .NET Framework 4.x 的 csc.exe，请确认系统已安装 .NET Framework 4.8。")


def main():
    parser = argparse.ArgumentParser(description="编译触屏窗口调节器")
    parser.add_argument("--out", help="输出 exe 路径（默认覆盖工作区的 触屏窗口调节器.exe）")
    parser.add_argument("--no-install", action="store_true", help="只编译到 构建产物/，不覆盖正式 exe")
    args = parser.parse_args()

    csc = find_csc()
    for required in (SOURCE, ICON):
        if not os.path.isfile(required):
            sys.exit("缺少文件：" + required)

    # csc.exe 处理中文路径不可靠，统一复制到系统临时目录（纯英文路径）中编译。
    temp = tempfile.mkdtemp(prefix="twr_build_")
    try:
        shutil.copyfile(SOURCE, os.path.join(temp, "Program.cs"))
        shutil.copyfile(ICON, os.path.join(temp, "app.ico"))
        out_exe = os.path.join(temp, "TouchWindowResizer.exe")
        cmd = [
            csc,
            "/nologo",
            "/codepage:65001",
            "/target:winexe",
            "/platform:anycpu",
            "/optimize+",
            "/win32icon:app.ico",
            "/resource:app.ico,TouchWindowResizer.app.ico",
            "/out:" + out_exe,
            "Program.cs",
            "/r:System.Windows.Forms.dll",
            "/r:System.Drawing.dll",
        ]
        print("编译中…")
        proc = subprocess.run(cmd, cwd=temp, capture_output=True)
        stdout = proc.stdout.decode("mbcs", errors="replace")
        stderr = proc.stderr.decode("mbcs", errors="replace")
        if stdout.strip():
            print(stdout.strip())
        if stderr.strip():
            print(stderr.strip(), file=sys.stderr)
        if proc.returncode != 0 or not os.path.isfile(out_exe):
            sys.exit("编译失败（退出码 %s）。" % proc.returncode)

        if args.out:
            target = os.path.abspath(args.out)
        elif args.no_install:
            target = os.path.join(SRC_DIR, "构建产物", "触屏窗口调节器.exe")
        else:
            target = os.path.join(WORKSPACE, "触屏窗口调节器.exe")
        os.makedirs(os.path.dirname(target), exist_ok=True)
        try:
            shutil.copyfile(out_exe, target)
        except PermissionError:
            sys.exit("无法写入 %s：程序可能正在运行，请先从托盘退出后重试。" % target)
        print("完成：%s（%d 字节）" % (target, os.path.getsize(target)))
    finally:
        shutil.rmtree(temp, ignore_errors=True)


if __name__ == "__main__":
    main()
