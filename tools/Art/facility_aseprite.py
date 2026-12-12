"""Convert FacilitySet multi-layer PNGs <-> editable multi-layer .aseprite files.

Usage:
  python tools/Art/facility_aseprite.py build [artKey ...]
      Creates Art/Environment/FacilitySet/aseprite/<artKey>.aseprite from existing
      sprites/<artKey>/*.png layers (does NOT overwrite existing .aseprite unless --force).

  python tools/Art/facility_aseprite.py export [artKey ...] [--publish]
      Exports layers from aseprite/<artKey>.aseprite back to sprites/<artKey>/<layer>.png
      and rebuilds preview PNGs (idle/empty/active). With --publish, also repacks
      Assets/Art/Environment/PixelSet/ atlases via prepare_pixel_environment.py.
"""

from __future__ import annotations

import argparse
import json
import os
import shutil
import subprocess
import tempfile
from pathlib import Path
from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
FACILITY_SET = ROOT / "Art" / "Environment" / "FacilitySet"
SPRITES_DIR = FACILITY_SET / "sprites"
ASE_DIR = FACILITY_SET / "aseprite"

# Render order bottom -> top
LAYER_ORDER = ("body", "contents", "activity", "foreground", "occupiedForeground")

DEFAULT_ASEPRITE_PATHS = (
    Path(r"C:\Program Files (x86)\Steam\steamapps\common\Aseprite\Aseprite.exe"),
    Path(r"C:\Program Files\Aseprite\Aseprite.exe"),
    Path(r"D:\SteamLibrary\steamapps\common\Aseprite\Aseprite.exe"),
)


def find_aseprite() -> Path:
    env = os.environ.get("ASEPRITE_EXE")
    if env and Path(env).is_file():
        return Path(env)
    found = shutil.which("aseprite")
    if found:
        return Path(found)
    for candidate in DEFAULT_ASEPRITE_PATHS:
        if candidate.is_file():
            return candidate
    raise FileNotFoundError(
        "Aseprite.exe not found. Set ASEPRITE_EXE or install Aseprite."
    )


def list_art_keys(requested: list[str]) -> list[str]:
    if requested:
        keys = []
        for k in requested:
            if not (SPRITES_DIR / k).is_dir():
                raise FileNotFoundError(f"Unknown facility artKey: {k}")
            keys.append(k)
        return keys
    return sorted(p.name for p in SPRITES_DIR.iterdir() if p.is_dir())


def run_aseprite_lua(aseprite: Path, lua_code: str, params: dict[str, str]) -> None:
    with tempfile.NamedTemporaryFile(
        mode="w", suffix=".lua", delete=False, encoding="utf-8"
    ) as tf:
        tf.write(lua_code)
        script_path = Path(tf.name)
    try:
        cmd = [str(aseprite), "-b"]
        for k, v in params.items():
            cmd += ["--script-param", f"{k}={v}"]
        cmd += ["--script", str(script_path)]
        res = subprocess.run(cmd, capture_output=True, text=True)
        if res.returncode != 0:
            raise RuntimeError(
                f"Aseprite failed ({res.returncode}):\nSTDOUT:\n{res.stdout}\nSTDERR:\n{res.stderr}"
            )
    finally:
        script_path.unlink(missing_ok=True)


BUILD_LUA = r"""
local outPath = app.params["out"]
local layerSpecs = app.params["layers"]
local width = tonumber(app.params["w"])
local height = tonumber(app.params["h"])

local spr = Sprite(width, height, ColorMode.RGB)
local firstLayer = true

for entry in string.gmatch(layerSpecs, "[^|]+") do
  local sep = string.find(entry, "=", 1, true)
  local lname = string.sub(entry, 1, sep - 1)
  local lpath = string.sub(entry, sep + 1)

  local img = Image{ fromFile = lpath }
  if not img then
    error("Failed to load image: " .. lpath)
  end

  local layer
  if firstLayer then
    layer = spr.layers[1]
    layer.name = lname
    firstLayer = false
  else
    layer = spr:newLayer()
    layer.name = lname
  end

  -- Hide occupiedForeground by default so idle state previews cleanly when opened
  if lname == "occupiedForeground" then
    layer.isVisible = false
  else
    layer.isVisible = true
  end

  local cel = spr:newCel(layer, 1, img, Point(0, 0))
end

spr:saveAs(outPath)
spr:close()
"""

EXPORT_LUA = r"""
local inPath = app.params["in"]
local outDir = app.params["outdir"]

local spr = app.open(inPath)
if not spr then
  error("Failed to open aseprite file: " .. inPath)
end

local savedNames = {}
for _, layer in ipairs(spr.layers) do
  if layer.isImage then
    local outImg = Image(spr.width, spr.height, spr.colorMode)
    local cel = layer:cel(1)
    if cel and cel.image then
      outImg:drawImage(cel.image, cel.position)
    end
    local outFile = outDir .. "/" .. layer.name .. ".png"
    outImg:saveAs(outFile)
    table.insert(savedNames, layer.name)
  end
end

spr:close()
"""


def build_aseprite(keys: list[str], force: bool) -> int:
    aseprite = find_aseprite()
    ASE_DIR.mkdir(parents=True, exist_ok=True)
    created = 0
    for key in keys:
        out_path = ASE_DIR / f"{key}.aseprite"
        if out_path.exists() and not force:
            continue
        folder = SPRITES_DIR / key
        pairs = []
        w, h = 192, 160
        for lname in LAYER_ORDER:
            p = folder / f"{lname}.png"
            if p.is_file():
                with Image.open(p) as im:
                    w, h = im.size
                pairs.append(f"{lname}={p.as_posix()}")
        if not pairs:
            continue
        run_aseprite_lua(
            aseprite,
            BUILD_LUA,
            {
                "out": out_path.as_posix(),
                "layers": "|".join(pairs),
                "w": str(w),
                "h": str(h),
            },
        )
        created += 1
    return created


def rebuild_previews(folder: Path) -> None:
    def load_opt(name: str) -> Image.Image | None:
        p = folder / f"{name}.png"
        return Image.open(p).convert("RGBA") if p.is_file() else None

    body = load_opt("body")
    if body is None:
        return
    contents = load_opt("contents")
    activity = load_opt("activity")
    foreground = load_opt("foreground")

    def compose(*imgs: Image.Image | None) -> Image.Image:
        canvas = Image.new("RGBA", body.size, (0, 0, 0, 0))
        for im in imgs:
            if im is not None:
                canvas.alpha_composite(im)
        return canvas

    compose(body, foreground).save(folder / "empty.png")
    compose(body, contents, foreground).save(folder / "idle.png")
    compose(body, contents, activity, foreground).save(folder / "active.png")


def export_aseprite(keys: list[str], publish: bool) -> int:
    aseprite = find_aseprite()
    exported = 0
    for key in keys:
        in_path = ASE_DIR / f"{key}.aseprite"
        if not in_path.is_file():
            continue
        folder = SPRITES_DIR / key
        folder.mkdir(parents=True, exist_ok=True)
        run_aseprite_lua(
            aseprite,
            EXPORT_LUA,
            {"in": in_path.as_posix(), "outdir": folder.as_posix()},
        )
        rebuild_previews(folder)
        exported += 1

    if publish and exported > 0:
        prep = ROOT / "tools" / "Art" / "prepare_pixel_environment.py"
        subprocess.run(["python", str(prep)], check=True)
        # Keep occupied-bed-covers atlas in sync when any bed is exported
        if any(k in ("bed", "double-bed", "medical-bed") for k in keys):
            sync_occupied_bed_atlas()
    return exported


def sync_occupied_bed_atlas() -> None:
    out_dir = ROOT / "Assets" / "Art" / "Environment" / "PixelSet"
    atlas = Image.new("RGBA", (192 * 3, 160), (0, 0, 0, 0))
    for i, key in enumerate(("bed", "double-bed", "medical-bed")):
        p = SPRITES_DIR / key / "occupiedForeground.png"
        if p.is_file():
            atlas.paste(Image.open(p).convert("RGBA"), (i * 192, 0))
    atlas.save(out_dir / "occupied-bed-covers.png")


def main() -> None:
    parser = argparse.ArgumentParser(description="FacilitySet <-> Aseprite converter")
    sub = parser.add_subparsers(dest="cmd", required=True)

    p_build = sub.add_parser("build", help="Create multi-layer .aseprite files")
    p_build.add_argument("keys", nargs="*", help="Facility artKeys (empty = all)")
    p_build.add_argument("--force", action="store_true", help="Overwrite existing .aseprite")

    p_export = sub.add_parser("export", help="Export .aseprite layers back to sprites/*.png")
    p_export.add_argument("keys", nargs="*", help="Facility artKeys (empty = all)")
    p_export.add_argument("--publish", action="store_true", help="Also repack Unity PixelSet atlases")

    args = parser.parse_args()
    keys = list_art_keys(args.keys)
    if args.cmd == "build":
        n = build_aseprite(keys, force=args.force)
        print(f"Built {n} .aseprite files in {ASE_DIR}")
    else:
        n = export_aseprite(keys, publish=args.publish)
        print(f"Exported {n} .aseprite files back to {SPRITES_DIR}")


if __name__ == "__main__":
    main()
