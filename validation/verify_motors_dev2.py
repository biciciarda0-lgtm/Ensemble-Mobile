#!/usr/bin/env python3
"""Verify original motor scene identity and consistency of Dev2 metadata.
No Godot dependency. Mass is nominal collider volume times density, not measured mass."""
import hashlib
import math
import re
import sys
from pathlib import Path

ROOT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(".")
HINGES = ROOT / "build_assets/Mechanics/Hinges"
CATALOG = (ROOT / "Scripts/Assets/MotorProfiles.cs").read_text()
# Git blob SHA-1 values independently fetched from REV3 66d12b16.
EXPECTED = {
    "": (13, "f313e993b80bcf428fc310fa7f9f3b6c0106723c"),
    "HeavyDiesel": (224, "ff87c960cb036e680a24ebb5d88f91e2bd13b4e4"),
    "Industrial": (225, "d7bbb4e4e582ee016a8e6b5b940734a163a9a10e"),
    "Mini": (220, "b68cb417052b302456aaf78a0077596b2c894a02"),
    "Offroad": (223, "b52b990c60efb65051d629da26389fb165566873"),
    "Sport": (222, "e903fe3cec4965a55d6633dd442d6b7c711e7931"),
    "Standard": (221, "9d8c3212659db494213cfd84c64df52719a834b1"),
}

def match(pattern, text):
    return re.search(pattern, text, re.S)

last = None
for name, (asset_id, sha) in sorted(EXPECTED.items(), key=lambda row: row[1][0]):
    path = HINGES / f"Motor{name}.tscn"
    data = path.read_bytes()
    actual = hashlib.sha1(f"blob {len(data)}\0".encode() + data).hexdigest()
    assert actual == sha, f"{path}: physical asset changed ({actual})"
    scene = data.decode()
    assert int(match(r"AssetId = (\d+)", scene)[1]) == asset_id
    if not name:
        print(f"PASS {asset_id}: legacy scene exact")
        continue
    block = match(rf"new\(\s*{name}MotorId,(.*?)(?=\n\s*new\(|\n\s*\];)", CATALOG)[1]
    w, h, depth = map(float, match(r'id="BaseShape"\]\s*size = Vector3\(([^)]+)\)', scene)[1].split(","))
    hh, r = map(float, match(r'id="HeadShape"\]\s*height = ([\d.]+)\s*radius = ([\d.]+)', scene).groups())
    density = float(match(r"Density = ([\d.]+)", scene)[1])
    rpm = float(match(r'&"speed": ([\d.]+)', scene)[1])
    torque = float(match(r'&"torque": ([\d.]+)', scene)[1])
    params = list(map(float, match(r'Nm",\s*([\d.]+),\s*([\d.]+),\s*([\d.]+)f,', block).groups()))
    assert params == [rpm, torque, density], (asset_id, params)
    assert w == depth
    for key, value in {"BaseWidthM": w, "BaseHeightM": h, "HeadRadiusM": r, "HeadHeightM": hh, "PortSpanM": .50}.items():
        assert math.isclose(float(match(rf'{key}: ([\d.]+)f', block)[1]), value)
    vol = w * h * depth + math.pi * r * r * hh
    mass = vol * density
    if last is not None:
        assert all(x > y for x, y in zip((w,h,r,vol,mass), last))
    last = (w,h,r,vol,mass)
    print(f"PASS {asset_id}: exact scene + catalog; base={w:.3f}m, nominal mass={mass:.2f}kg")
print("PASS 7/7 exact REV3 assets; 6/6 catalog geometry, torque, RPM, density; monotonic nominal mass")
