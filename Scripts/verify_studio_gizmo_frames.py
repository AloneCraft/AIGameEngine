from pathlib import Path
import argparse
import os
import sys
import subprocess
import time
import ctypes
args = argparse.ArgumentParser(description="Capture the same Studio window before and during a held wall drag.")
args.add_argument("probe", type=Path)
args.add_argument("output", type=Path)
args.add_argument("--harness", type=Path, required=True, help="Directory containing accept_core.py")
args.add_argument("--asset-course", type=Path, help="Games directory containing an editable FirstPerson Course")
args.add_argument("--asset-source", default="Replacement.gltf", help="Source filename for the course mesh")
options = args.parse_args()
sys.path.insert(0, str(options.harness.resolve()))
import accept_core

out = options.output.resolve()
out.mkdir(parents=True, exist_ok=True)
scenario = "--asset-native-edit="+str(options.asset_course.resolve()) if options.asset_course else "--firstperson-native-edit"
proc = subprocess.Popen([options.probe.resolve(), scenario, "--asset-source="+options.asset_source, "--native-webgpu"],
    env=dict(os.environ, STUDIO_OBSERVE_GIZMO="1"), stdin=subprocess.PIPE, stdout=subprocess.PIPE,
    stderr=subprocess.STDOUT, text=True, encoding="utf-8", errors="replace")
try:
    for line in proc.stdout:
        print(line.rstrip(), flush=True)
        if line.startswith("capture-frame "):
            phase = line.strip().split()[-1]
            time.sleep(.25)
            hwnd, title, width, height, minimized = next(w for w in accept_core.find_windows({proc.pid}) if "Win32 Edit Probe" in w[1])
            if minimized or not accept_core.capture_window(hwnd, width, height, out / ("wall-"+phase+".png")):
                raise RuntimeError("Cannot capture the probe client")
            if phase == "escape":
                # Address only the window owned by this probe, independently of foreground input.
                for message, flags in [(0x100, 0x00010001), (0x101, 0xc0010001)]:
                    if not ctypes.windll.user32.PostMessageW(hwnd, message, 0x1b, flags):
                        raise RuntimeError("Cannot send Escape to the probe window")
            proc.stdin.write(phase+"\n")
            proc.stdin.flush()
    sys.exit(proc.wait())
finally:
    if proc.poll() is None:
        proc.terminate()
