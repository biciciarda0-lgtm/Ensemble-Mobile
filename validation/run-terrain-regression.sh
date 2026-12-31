#!/usr/bin/env bash
set -euo pipefail
# Run from any directory: bash run-terrain-regression.sh /path/to/patched/repository [godot]
repo="$(cd "${1:?Provide path to patched repository}" && pwd)"
godot_bin="${2:-godot}"
script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
mkdir -p "$tmp/scenes/world"
cp "$repo/scenes/world/"{open_world,world_data,grove,districts}.gd "$tmp/scenes/world/"
cp "$script_dir/terrain_regression.gd" "$tmp/regression.gd"
printf '[application]\nconfig/name="Dev1Regression"\n[rendering]\nrenderer/rendering_method="gl_compatibility"\n' > "$tmp/project.godot"
"$godot_bin" --headless --path "$tmp" --import
"$godot_bin" --headless --path "$tmp" --script scenes/world/open_world.gd --check-only
"$godot_bin" --headless --path "$tmp" --script regression.gd
