from pathlib import Path
import argparse
import os
import sys
import subprocess
import time
args = argparse.ArgumentParser(description="Capture the same Studio window before and during a held wall drag.")
args.add_argument("probe", type=Path)
args.add_argument("output", type=Path)
args.add_argument("--harness", type=Path, required=True, help="Directory containing accept_core.py")
options = args.parse_args()
sys.path.insert(0, str(options.harness.resolve()))
import accept_core

out = options.output.resolve()
out.mkdir(parents=True, exist_ok=True)
proc = subprocess.Popen([options.probe.resolve(), "--firstperson-native-edit", "--native-webgpu"],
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
            proc.stdin.write(phase+"\n")
            proc.stdin.flush()
    sys.exit(proc.wait())
finally:
    if proc.poll() is None:
        proc.terminate()
