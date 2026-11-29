#!/usr/bin/env bash
# Installs the native tools needed by the Bonsai integration tests: graphviz (dot) and ffmpeg (ffmpeg, ffprobe).
# Linux (apt-get) or macOS (Homebrew). Docker (for the PostgreSQL tests) must be installed separately.
set -euo pipefail

if command -v dot >/dev/null 2>&1 && command -v ffmpeg >/dev/null 2>&1 && command -v ffprobe >/dev/null 2>&1; then
    echo "graphviz and ffmpeg are already available."
    exit 0
fi

if command -v apt-get >/dev/null 2>&1; then
    SUDO=""
    if [ "$(id -u)" -ne 0 ]; then SUDO="sudo"; fi
    $SUDO apt-get update
    $SUDO apt-get install -y graphviz ffmpeg
elif command -v brew >/dev/null 2>&1; then
    brew install graphviz ffmpeg
else
    echo "Neither apt-get nor brew found. Install graphviz and ffmpeg with your package manager so that dot, ffmpeg and ffprobe are on PATH." >&2
    exit 1
fi

echo "Done."
