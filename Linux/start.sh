#!/bin/sh
set -eu
for tool in pactl parec pacat; do
    if ! command -v "$tool" >/dev/null 2>&1; then
        printf 'Brakuje %s. Zainstaluj pulseaudio-utils (Fedora: sudo dnf install pulseaudio-utils).\n' "$tool" >&2
        exit 1
    fi
done
cd "$(dirname "$0")"
exec ./MikrofonatorLinux "$@"
