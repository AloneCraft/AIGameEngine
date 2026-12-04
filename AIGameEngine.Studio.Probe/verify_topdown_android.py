"""Record a signed TopDown APK's Vulkan startup, play checkpoints, and cleanup."""

import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import re
import struct
import subprocess
import time
from urllib.parse import unquote


def run(*args, timeout=15):
    return subprocess.check_output(args, stderr=subprocess.PIPE, timeout=timeout)


def read(*args, timeout=15):
    return run(*args, timeout=timeout).decode("utf-8", errors="replace").replace("\r\n", "\n")


def hold_coordinate(value):
    try:
        if value.endswith("%"):
            percentage = float(value[:-1])
            if 0 <= percentage <= 100:
                return percentage / 100
        else:
            pixels = int(value)
            if pixels >= 0:
                return pixels
    except ValueError:
        pass
    raise argparse.ArgumentTypeError("長押し位置は非負の整数か 0% から 100% の割合で指定してください。")


def resolve_hold(coordinates, width, height):
    point = tuple(round(value * (extent - 1)) if isinstance(value, float) else value
                  for value, extent in zip(coordinates, (width, height), strict=True))
    x, y = point
    if not 0 <= x < width or not 0 <= y < height:
        raise ValueError(f"長押し位置が画面外です。({x}, {y}) / {width}x{height}")
    return point


def verify(args, receipt):
    with args.apk.open("rb") as apk:
        receipt["apkSha256"] = hashlib.file_digest(apk, "sha256").hexdigest()
    devices = read(args.adb, "devices", "-l")
    args.evidence.joinpath("adb-devices.log").write_text(devices, encoding="utf-8")
    ready = re.findall(r"^(\S+)\s+device(?:[ \t].*)?$", devices, re.MULTILINE)
    targets = [serial for serial in ready if args.serial is None or serial == args.serial]
    if len(targets) != 1:
        receipt["status"] = "Unavailable"
        raise RuntimeError("接続済みの端末を1台選べません。ADB 接続と --serial を確認してください。")
    serial, = targets
    receipt["serial"] = serial
    prefix = (args.adb, "-s", serial)

    def device(*command, timeout=15):
        return read(*prefix, *command, timeout=timeout)

    def unlocked():
        return ("Display Power: state=ON" in device("shell", "dumpsys", "power")
                and re.search(r"^\s*mIsShowing=false\s*$",
                              device("shell", "dumpsys", "window", "policy"), re.MULTILINE))

    if not unlocked():
        receipt["status"] = "Unavailable"
        raise RuntimeError("画面が点灯し、ロックが解除されていることを確認できません。")
    badging = read(args.aapt2, "dump", "badging", str(args.apk))
    package_match = re.search(r"^package: name='([\w.]+)'", badging, re.MULTILINE)
    activity_match = re.search(r"^launchable-activity: name='([\w.$]+)'", badging, re.MULTILINE)
    if not package_match or not activity_match:
        raise RuntimeError("APK のパッケージ名または起動 Activity を特定できません。")
    package, activity = package_match[1], activity_match[1]
    receipt["package"] = package

    def installed(*options):
        output = device("shell", "pm", "list", "packages", *options, package)
        if any(not line.startswith("package:") for line in output.splitlines() if line):
            raise RuntimeError(f"パッケージ一覧を確認できません。{output.strip()}")
        return f"package:{package}" in output.splitlines()

    def require_foreground():
        window = device("shell", "dumpsys", "window")
        if not unlocked() or not any(f" {package}/" in line for line in window.splitlines()
                                     if "mCurrentFocus=" in line):
            raise RuntimeError("ゲームを操作できる画面状態を確認できません。")

    def capture(name):
        require_foreground()
        png = run(*prefix, "exec-out", "screencap", "-p")
        if len(png) < 24 or png[:8] != b"\x89PNG\r\n\x1a\n" or png[12:16] != b"IHDR":
            raise RuntimeError("画面を PNG として取得できません。")
        args.evidence.joinpath(f"{name}.png").write_bytes(png)
        return struct.unpack(">II", png[16:24])

    def vulkan_log(pid):
        return device("logcat", "-d", f"--pid={pid}", "-s", "AigeVulkanProbe:I", "AigeVulkanLive:I")

    def wait_for_vulkan(name, pid, prior_presentations=0):
        log_path = args.evidence / f"{name}-vulkan.log"
        if not pid.isdecimal():
            raise RuntimeError("検証アプリのプロセスを特定できません。")
        deadline = time.monotonic() + 45
        while time.monotonic() < deadline:
            log = vulkan_log(pid)
            log_path.write_text(log, encoding="utf-8")
            if "stage=failed" in log:
                raise RuntimeError(f"Vulkan のエラーを検出しました。{log_path}")
            sessions = log.split("api=vulkan stage=presented")
            presented = (int(count) for count in re.findall(r"\bpresented=(\d+)\b", sessions[-1]))
            if len(sessions) - 1 > prior_presentations and any(count >= 2 for count in presented):
                return pid
            time.sleep(0.5)
        raise RuntimeError(f"Vulkan の連続描画を確認できません。{log_path}")

    def launch(name):
        if not unlocked():
            raise RuntimeError("起動前に端末がロックされました。")
        audio_option = ("--ez", "aige-audio-report", "true") if args.pickup_sound or args.firstperson_course else ()
        start = device("shell", "am", "start", "-W", "-n", f"{package}/{activity}", *audio_option, timeout=45)
        if "Status: ok" not in start:
            raise RuntimeError(f"起動に失敗しました。{start.strip()}")
        return wait_for_vulkan(name, device("shell", "pidof", package).strip())

    if installed("-u"):
        raise RuntimeError("同じパッケージが端末に存在します。上書きせず終了します。")
    install_confirmed = False
    receipt["cleanup"] = "UnconfirmedInstall"
    try:
        install = device("install", str(args.apk), timeout=120)
        if install.strip().splitlines()[-1:] != ["Success"]:
            raise RuntimeError(f"インストールに失敗しました。{install.strip()}")
        install_confirmed = True
        receipt["cleanup"] = "Pending"
        first_pid = launch("first")
        width, height = capture("before-play")
        receipt["vulkanStartup"] = "Passed"
        if args.firstperson_course:
            scene = json.loads(args.firstperson_course.read_text(encoding="utf-8-sig"))
            def markers(entity):
                for component in entity.get("components", []):
                    if component["type"].endswith(".Checkpoint"):
                        yield component["members"]["SoundPath"]
                for child in entity.get("children", []):
                    yield from markers(child)
            expected_sounds = Counter(markers(scene["root"]))
            if sum(expected_sounds.values()) != 2:
                raise RuntimeError("コースの2地点から取得音を特定できません。")
            course_pid = first_pid
            audio_lines = {}

            def capture_course_audio(pid):
                if not pid.isdecimal():
                    raise RuntimeError("復帰後のゲームプロセスを識別できません。")
                # 操作直後のログを残す。端末のリングバッファは後続の描画・GC ログで上書きされることがある。
                log = device("logcat", "-d", f"--pid={pid}", "-v", "threadtime", "-v", "usec",
                             "-s", "AigeAudioReport:I")
                lines = audio_lines.setdefault(pid, {})
                lines.update(dict.fromkeys(line for line in log.splitlines() if "AigeAudioReport:" in line))
                args.evidence.joinpath(f"course-audio-{pid}.log").write_text(
                    "\n".join(lines) + "\n", encoding="utf-8")
            # 左半分の仮想スティックを前へ倒す。各操作後の実画面で進捗を照合する。
            for index in range(1, 9):
                require_foreground()
                device("shell", "input", "swipe", str(width // 4), str(height * 3 // 4),
                       str(width // 4), str(height // 4), "500")
                capture_course_audio(course_pid)
                capture(f"course-forward-{index}")
                if index == 3:
                    presentations = vulkan_log(course_pid).count("api=vulkan stage=presented")
                    device("shell", "input", "keyevent", "KEYCODE_HOME")
                    window = device("shell", "dumpsys", "window")
                    if any(f" {package}/" in line for line in window.splitlines() if "mCurrentFocus=" in line):
                        raise RuntimeError("ゲームがバックグラウンドに移行しませんでした。")
                    resumed = device("shell", "am", "start", "-W", "-n", f"{package}/{activity}")
                    if "Status: ok" not in resumed:
                        raise RuntimeError("ゲームの復帰に失敗しました。")
                    capture("course-after-resume")
                    resumed_pid = device("shell", "pidof", package).strip()
                    if resumed_pid != course_pid:
                        raise RuntimeError("復帰時にゲームのプロセスが入れ替わりました。")
                    wait_for_vulkan("resumed", resumed_pid, presentations)
                    capture("course-after-resume-presented")
                    if args.resume_look:
                        capture("resume-look-still")
                        y = height // 2
                        start_x, end_x = width * 7 // 10, width * 85 // 100
                        for label, left, right in (("turned", start_x, end_x), ("returned", end_x, start_x)):
                            require_foreground()
                            device("shell", "input", "swipe", str(left), str(y), str(right), str(y), "400")
                            capture(f"resume-look-{label}")
                        receipt["resumeLook"] = {"startX": start_x, "endX": end_x, "y": y,
                                                 "durationMs": 400, "screenshots": "NeedsReview"}
                    capture_course_audio(course_pid)
            receipt["courseScreenshots"] = "NeedsReview"
            capture_course_audio(course_pid)
            heard = Counter(path for lines in audio_lines.values() for line in lines
                            for value in re.findall(r"\bstage=started asset=(\S+)", line)
                            if (path := unquote(value)) in expected_sounds)
            receipt["courseAudio"] = dict(heard)
            if heard != expected_sounds:
                raise RuntimeError(f"各チェックポイントの取得音が1回ずつ鳴りませんでした。{heard}")
        checkpoints = [resolve_hold(coordinates, width, height) for coordinates in args.hold]
        if args.hold:
            receipt["playInput"] = {"width": width, "height": height, "holds": []}
            require_foreground()
            start = (width // 2, height // 2)
            device("shell", "input", "tap", str(start[0]), str(start[1]))
            receipt["playInput"]["startTap"] = start
        for index, (x, y) in enumerate(checkpoints, start=1):
            require_foreground()
            device("shell", "input", "swipe", str(x), str(y), str(x), str(y), "2000")
            receipt["playInput"]["holds"].append({"x": x, "y": y, "durationMs": 2000})
            if capture(f"after-input-{index}") != (width, height):
                raise RuntimeError("画面サイズが変わったため、残りの入力を中止しました。")
        def pickup_starts(pid, name):
            log = device("logcat", "-d", f"--pid={pid}", "-s", "AigeAudioReport:I")
            args.evidence.joinpath(f"{name}-audio.log").write_text(log, encoding="utf-8")
            return sum(unquote(path) == args.pickup_sound for path in re.findall(r"\bstage=started asset=(\S+)", log))

        def require_progress(pid, name, expected):
            deadline = time.monotonic() + 12
            while True:
                log = device("logcat", "-d", "-v", "raw", f"--pid={pid}", "-s", "AigePickupReport:I")
                args.evidence.joinpath(f"{name}-progress.log").write_text(log, encoding="utf-8")
                events = [line.removeprefix("TopDownPickup ") for line in log.splitlines()
                          if line.startswith("TopDownPickup ")]
                if expected(events):
                    return
                if time.monotonic() >= deadline:
                    receipt["pickupHudAndSave"] = "Failed"
                    raise RuntimeError(f"{name} の得点・保存状態が期待値に達しませんでした。")
                time.sleep(0.25)

        if args.pickup_progress:
            def acquired(events):
                awards = [event for event in events if event.startswith("points=")]
                return (any(re.fullmatch(r"view=Title tick=\d+ score=0 muted=False", event) for event in events)
                        and awards == ["points=10 total=10", "points=25 total=35"]
                        and any(re.fullmatch(r"view=Results tick=\d+ score=35 muted=False", event) for event in events))

            require_progress(first_pid, "first", acquired)
            capture("results")
        play_starts = pickup_starts(first_pid, "first") if args.pickup_sound else None
        device("shell", "am", "force-stop", package)
        restarted_pid = launch("restarted")
        if args.pickup_progress:
            def restored(events):
                return ("restored=35 mask=3 muted=False" in events
                        and any(re.fullmatch(r"view=Title tick=\d+ score=35 muted=False", event) for event in events)
                        and not any(event.startswith("points=") for event in events))

            require_progress(restarted_pid, "restarted", restored)
            receipt["pickupHudAndSave"] = "Passed"
        capture("after-restart")
        if args.inspect_spawn:
            # スポーン地点にある素材を、ゲーム内で後退して正面から撮影する。
            for index in range(1, 4):
                require_foreground()
                x = str(width // 4)
                device("shell", "input", "swipe", x, str(height // 2), x, str(height * 3 // 4), "500")
                capture(f"spawn-from-behind-{index}")
        receipt["checkpointCapture"] = "Passed"
        if args.pickup_sound:
            restart_starts = pickup_starts(restarted_pid, "restarted")
            receipt["pickupAudio"] = {"asset": args.pickup_sound, "playStarts": play_starts, "restartStarts": restart_starts}
            receipt["audio"] = "Passed" if play_starts == 2 and restart_starts == 0 else "Failed"
            if receipt["audio"] == "Failed":
                raise RuntimeError("取得音の再生開始がプレイ中に 2 回、再起動後に 0 回になりませんでした。")
    finally:
        try:
            if install_confirmed or installed("-u"):
                if not install_confirmed:
                    # 応答が切れた場合だけ、端末にある APK が今回の入力と一致することを照合する。
                    location = re.fullmatch(r"package:(/data/app/[\w./=~+@-]+/base\.apk)",
                                            device("shell", "pm", "path", package).strip(), re.ASCII)
                    digest = (device("shell", "sha256sum", location[1]).split() if location else [])
                    if not digest or digest[0] != receipt["apkSha256"]:
                        raise RuntimeError("端末上の APK が今回の検証用 APK と一致することを確認できません。")
                removal = device("uninstall", package, timeout=45)
                if removal.strip() != "Success" or installed("-u"):
                    raise RuntimeError(f"検証アプリの削除を確認できません。{removal.strip()}")
                receipt["cleanup"] = "Passed"
            else:
                receipt["cleanup"] = "NotFoundAfterInstallError"
        except (OSError, RuntimeError, subprocess.SubprocessError) as error:
            receipt["cleanup"] = "Failed"
            receipt["cleanupError"] = str(error)
    if receipt["cleanup"] != "Passed":
        raise RuntimeError("検証アプリのアンインストールを確認できません。")
    if args.firstperson_course:
        receipt["status"] = "CourseScreenshotsAndCleanupPassed"
    elif not args.hold:
        receipt["status"] = "StartupAndCleanupPassed"
    elif args.pickup_progress:
        receipt["status"] = "PickupProgressAndCleanupPassed"
    else:
        receipt["status"] = "NeedsReview"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--apk", required=True, type=Path)
    parser.add_argument("--evidence", required=True, type=Path)
    parser.add_argument("--adb", default="adb")
    parser.add_argument("--aapt2", default="aapt2")
    parser.add_argument("--serial")
    parser.add_argument("--pickup-sound", help="取得音を 2 回、再起動後は 0 回と照合するプロジェクト相対 WAV パス")
    parser.add_argument("--pickup-progress", action="store_true",
                        help="診断用 TopDown の結果画面、得点 35 と再起動後の取得済み状態を照合")
    parser.add_argument("--firstperson-course", type=Path, metavar="SCENE",
                        help="一人称コースを前進し、指定シーンの取得音と復帰時の実画面を確認")
    parser.add_argument("--resume-look", action="store_true",
                        help="一人称コースのホーム復帰後、右側のスワイプ前後と戻した視界を撮影")
    parser.add_argument("--inspect-spawn", action="store_true",
                        help="一人称コースの再起動後に後退し、スポーン地点の配置をゲーム画面で確認")
    parser.add_argument("--hold", metavar=("X", "Y"), nargs=2, type=hold_coordinate,
                        action="append", default=[], help="長押しするピクセルまたは画面内の割合 (例: 27%% 54%%)")
    args = parser.parse_args()
    if (args.resume_look or args.inspect_spawn) and not args.firstperson_course:
        parser.error("--resume-look と --inspect-spawn には --firstperson-course が必要です。")
    if args.firstperson_course and (args.hold or args.pickup_sound or args.pickup_progress):
        parser.error("一人称コースには TopDown 専用の取得操作を指定できません。")
    if (args.pickup_sound or args.pickup_progress) and not args.hold:
        parser.error("--pickup-sound と --pickup-progress には --hold が必要です。")
    args.evidence.mkdir(parents=True)
    receipt = {"status": "Failed", "cleanup": "NotRequired",
               "pickupHudAndSave": "Unverified", "audio": "Unverified"}
    try:
        verify(args, receipt)
    except (OSError, RuntimeError, ValueError, subprocess.SubprocessError) as error:
        receipt["error"] = str(error)
        print(error)
        return 1
    finally:
        args.evidence.joinpath("receipt.json").write_text(
            json.dumps(receipt, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
