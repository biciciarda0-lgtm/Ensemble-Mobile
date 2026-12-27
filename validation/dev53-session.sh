#!/usr/bin/env bash
# Run after Godot import. Keep the original project and build outputs untouched.
set -euo pipefail
editor="$(realpath "$(command -v "${1:-godot}")")"
root="$(cd "$(dirname "$0")/.." && pwd)"
dest="$(mkdir -p "${2:-$PWD/session-results}" && cd "${2:-$PWD/session-results}" && pwd)"
tmp="$(mktemp -d)"
cleanup() {
    for file in host.log client.log; do
        if test -f "$tmp/$file"; then cp "$tmp/$file" "$dest/"; fi
    done
    rm -rf -- "$tmp"
}
trap cleanup EXIT
test -d "$root/.godot/imported" || { echo "Run Godot Mono --headless --import first" >&2; exit 1; }
(cd "$root" && tar --exclude='./.git' --exclude='./.godot/mono' --exclude='./bin' --exclude='*/obj' --exclude='./Tests/bin' --exclude='./Core/bin' --exclude='./Estragonia/bin' --exclude='./AutoloadGenerator/bin' -cf - .) | tar -xf - -C "$tmp"
cd "$tmp"
dotnet build EnsembleGame.csproj -c Debug -m:1 --disable-build-servers --no-incremental >"$dest/session-build.log" 2>&1
dll=.godot/mono/temp/bin/Debug
check_deps() {
    for name in Konscious.Security.Cryptography.Argon2 Konscious.Security.Cryptography.Blake2 Serilog.Sinks.File.Header; do
        test -s "$dll/$name.dll" || { echo "Missing $name.dll" >&2; return 1; }
    done
}
check_deps
find "$dll" -name '*.dll' | sort >"$dest/before.txt"
rc=0
bash .github/scripts/session-smoke.sh "$editor" "$editor" >"$dest/session.log" 2>&1 || rc=$?
find "$dll" -name '*.dll' | sort >"$dest/after.txt"
echo "SESSION_EXIT=$rc" | tee -a "$dest/session.log"
check_deps
diff -u "$dest/before.txt" "$dest/after.txt" >"$dest/dll.diff" || exit 2
exit "$rc"
