#!/usr/bin/env bash
set -euo pipefail

export PATH="$HOME/.dotnet:$PATH"
export DOTNET_ROOT="$HOME/.dotnet"

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

echo "=== 1. AuthoringTests (DCC core & I/O) ==="
dotnet test tests/AuthoringTests/AuthoringTests.csproj --nologo -m:4 -nodeReuse:false

echo "=== 2. StudioDesktopProbe build ==="
dotnet build tests/StudioDesktopProbe/StudioDesktopProbe.csproj --nologo -m:4 -nodeReuse:false

echo "=== 3. UI exploratory probe (1280x800) ==="
dotnet run --no-build --project tests/StudioDesktopProbe/StudioDesktopProbe.csproj -- --ui-exploratory

echo "=== 4. UI exploratory probe (960x640 narrow) ==="
dotnet run --no-build --project tests/StudioDesktopProbe/StudioDesktopProbe.csproj -- --ui-exploratory --narrow

echo "=== 5. BrowserWasm build check ==="
if dotnet workload list | grep -q "wasm-tools"; then
  dotnet build Studio.Desktop/Studio.Desktop.csproj -p:StudioBrowser=true -f net10.0-browserwasm --nologo -m:4 -nodeReuse:false
else
  echo "SKIP: wasm-tools workload not installed."
fi

echo "=== 6. ffmpeg availability ==="
if command -v ffmpeg >/dev/null 2>&1; then
  echo "OK: $(ffmpeg -version | head -n 1)"
else
  echo "INFO: ffmpeg not installed (timeline export falls back to PNG sequence + WAV + manifest)."
fi

echo "=== ALL CHECKS DONE ==="
