"""MCP サーバーが、起動した場所の下のフォルダーを開いて、名前の変更を妨げないことを確かめる。

Windows では、中のフォルダーを誰かが開いている間、その親の名前を変えられない。
サーバーが配下を見張ると、名前が変わるたびに中を全部たどり、次の変更を失敗させる。
"""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import time

TIMES = 30


def rename_failures(area):
    """続けて名前を変え、失敗した回数を返す。最後は元の名前に戻す。"""
    failures, current = 0, area
    for index in range(TIMES):
        target = area.with_name(f"{area.name}-{index}")
        try:
            os.rename(current, target)
            current = target
        except OSError:
            failures += 1
        time.sleep(0.02)
    for _ in range(100):
        try:
            os.rename(current, area)
            return failures
        except OSError:
            time.sleep(0.1)
    raise RuntimeError(f"元の名前に戻せない: {current}")


def main():
    if os.name != "nt":
        sys.exit("この試験は Windows だけで意味がある。何も確かめていない。")
    engine = Path(__file__).resolve().parents[1]
    root = Path(tempfile.mkdtemp(prefix="mcp-watch-"))
    try:
        (root / "Games").mkdir()
        area = root / "area"
        for outer in range(60):
            for inner in range(40):
                (area / str(outer) / str(inner)).mkdir(parents=True)
        # 先にサーバーなしで測り、ほかの処理が置き場をつかんでいないことを確かめる。
        if rename_failures(area):
            sys.exit(f"ほかの処理が {root} をつかんでいるので判定できない。TEMP をエンジンの外にして、やり直す。")
        command = ["dotnet", str(engine / "Studio.Desktop/bin/Debug/Studio.Desktop.dll"), "--mcp",
                   "--engine", str(engine), "--games", "Games"]
        with subprocess.Popen(command, cwd=root, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                              stderr=subprocess.DEVNULL, encoding="utf-8") as child:
            try:
                def request(serial, method, params):
                    child.stdin.write(json.dumps({"jsonrpc": "2.0", "id": serial, "method": method,
                                                  "params": params}) + "\n")
                    child.stdin.flush()
                    return json.loads(child.stdout.readline())["result"]

                request(1, "initialize", {"protocolVersion": "2025-11-25", "capabilities": {},
                                          "clientInfo": {"name": "watch-smoke", "version": "1"}})
                failures = rename_failures(area)
                assert failures == 0, f"{TIMES} 回のうち {failures} 回、サーバーがいる間に名前を変えられなかった"
                assert request(2, "tools/list", {})["tools"], "サーバーが道具の一覧を返さない"
            finally:
                child.stdin.close()
                try:
                    child.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    child.kill()
                    child.wait()
    finally:
        shutil.rmtree(root, ignore_errors=True)
    print(f"名前を {TIMES} 回変え、失敗は 0 回")


if __name__ == "__main__":
    main()
