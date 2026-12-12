"""Export chosen current Aseprite documents without changing their source files.

Requires Aseprite CLI and Pillow. Native files are copied first; all exports use
those copies. Full-canvas coordinates, authored visibility and RGB are retained.
No equipment fitting, palette conversion or animation generation is performed.
"""
from __future__ import annotations

import argparse
import json
from pathlib import Path
import shutil
import subprocess
import tempfile

from PIL import Image, ImageChops, ImageDraw, ImageFont


DEFAULT_SOURCE = Path("Z:/01_Project/01_Aseprite/작업물_모음")
DEFAULT_ASEPRITE = Path("C:/Program Files (x86)/Steam/steamapps/common/Aseprite/Aseprite.exe")
PROJECT = Path(__file__).resolve().parents[2]
DEFAULT_DESTINATION = PROJECT / "Assets/Art/Characters/AuthoredRevisions"


def authored_entries():
    entries = []

    def add(identifier, label, folder, native, revision, anchor, sex, species, notes="", outfit=False):
        entries.append(dict(id=identifier, label=label, folder=folder, native=native,
                            sourceRevision=revision, anchor=anchor, sex=sex,
                            species=species, notes=notes, isOutfit=outfit))

    female = "94_기본체형_다리모음_발유지"
    add("human-female94", "인간 여성 기본 94", female, "01_다리모음_발유지_기본체형.aseprite", 94, [55.5, 124], "female", "human", "Dye data has not been updated for revision94.")
    add("human-female94-outfit", "인간 여성 티셔츠 94", female, "02_다리모음_티셔츠코디.aseprite", 94, [55.5, 124], "female", "human", "One authored outfit only; no general equipment fitting.", True)
    for kind, subfolder, anchor in (("basic", "01_남성_기본", [55.5, 124]), ("slim", "02_남성_slim", [66, 92])):
        folder = "96_남성_어깨와옷윤곽/" + subfolder
        for outfit, native in ((False, "01_기본체형.aseprite"), (True, "02_코디.aseprite")):
            add("beastfolk-male96-" + kind + ("-outfit" if outfit else ""), "수인 남성 " + kind + (" 코디" if outfit else " 기본") + " 96", folder, native, 96, anchor, "male", "beastfolk", "No separate human alternative native exists in revision96. Skin dye data is not updated.", outfit)
    slime = "95_슬라임과남성_팔분리_다리모음/01_인간형슬라임"
    for outfit, native in ((False, "01_기본체형.aseprite"), (True, "02_코디.aseprite")):
        add("slime-female95" + ("-outfit" if outfit else ""), "인간형 슬라임 여성" + (" 코디" if outfit else " 기본") + " 95", slime, native, 95, [55.5, 124], "female", "slime", "Body, Head and both hands share skin_dye_row; grayscale is an editing representation.", outfit)
    add("demon97", "악마 97", "97_악마_붉은피부_팔분리_다리모음", "01_악마_팔분리_다리모음.aseprite", 97, [54.5, 124], "unspecified", "demon", "Only skin uses shared32; hair, eyes and tail retain original RGB. No opposite-sex native or equipment fitting supplied.")
    add("slime-blob89", "일반 슬라임 89", "89_일반슬라임_흑백과피부염색", "01_일반슬라임_흑백.aseprite", 89, [62.5, 124], "unspecified", "slime", "Independent blob form; no humanoid clothes. Grayscale editing composite; skin contract supplies runtime colors.")
    for sex, korean in (("female", "여성"), ("male", "남성")):
        add("angel-" + sex + "55-outfit", "인간형 천사 " + korean + " 깃털 성의 55", "55_천사_깃털성의", korean + "_기본_천사깃털성의.aseprite", 55, [55.5, 124], sex, "angel", "Authored complete outfit; original pre-armless body. Independent layers remain available; do not fit this costume to revision94/96 automatically.", True)
    for identifier, native, label in (("ophanim", "오파님_눈박힌겹바퀴.aseprite", "오파님"), ("seraph", "스랍_여섯날개.aseprite", "스랍")):
        add(identifier + "56", label + " 56", "56_성경기반_인외천사", native, 56, [64, 124], "unspecified", "angel", "Independent nonhuman unit; virtual ground hover pivot; no human body or clothing slots.")
    return entries


EXPORT_LUA = r'''
local s=assert(app.open(app.params.source))
local out=assert(app.params.out)
local preview=Image(s.spec)
preview:drawSprite(s,1)
preview:saveAs(out..'/preview.png')
local records={}
local order=0
local function walk(layers, parentVisible, parentPath, parentsSupported)
 for _,l in ipairs(layers) do
  local visible=parentVisible and l.isVisible
  local path=parentPath=='' and l.name or parentPath..'/'..l.name
  local supported=parentsSupported and l.blendMode==BlendMode.NORMAL
  if l.isGroup then walk(l.layers,visible,path,supported and l.opacity==255)
  else
   order=order+1
   local c=l:cel(1)
   if c then
    local filename=string.format('layer-%03d.png',order)
    local im=Image(s.spec)
    im:drawImage(c.image,c.position)
    im:saveAs(out..'/'..filename)
    records[#records+1]={name=l.name,layerPath=path,path=filename,
      visible=visible and not l.isReference,order=order,
      reference=l.isReference,opacity=l.opacity,celOpacity=c.opacity,
      normalBlend=l.blendMode==BlendMode.NORMAL,
      parentCompositionSupported=parentsSupported,
      blendMode=tostring(l.blendMode)}
   end
  end
 end
end
walk(s.layers,true,'',true)
local f=assert(io.open(out..'/export.json','wb'))
f:write(json.encode{canvasWidth=s.width,canvasHeight=s.height,
 frames=#s.frames,layers=records});f:close()
s:close()
'''


def copy_support(source, destination):
    """Preserve contract-relative paths; exclude generation/review/auxiliary natives."""
    for folder in ("Parts", "Hands", "Dye", "Palettes", "Catalog", "Bodies", "Items", "Creatures"):
        origin = source / folder
        if not origin.is_dir():
            continue
        for path in origin.rglob("*"):
            if path.is_file() and path.suffix.lower() in (".png", ".json", ".csv", ".gpl"):
                target = destination / path.relative_to(source)
                target.parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(path, target)
    for name in ("character.json", "hands.json", "registration.json", "anchor.json", "package.json", "팔레트32.json", "피부색_공통32색.json"):
        path = source / name
        if path.is_file():
            shutil.copy2(path, destination / name)


def reject_overlapping_roots(source_root, destination):
    source_root, destination = source_root.resolve(), destination.resolve()
    if source_root.is_relative_to(destination) or destination.is_relative_to(source_root):
        raise ValueError(f"Source and destination must not overlap: {source_root}, {destination}")


def verify_visible_composite(entry, destination):
    """Validate representability and normal-alpha reconstruction of current native."""
    result = Image.new("RGBA", (entry["canvasWidth"], entry["canvasHeight"]))
    for layer in sorted(entry["layers"], key=lambda layer: layer["order"]):
        if not layer["visible"]:
            continue
        if not layer.get("normalBlend", layer.get("blendMode") == "3"):
            raise ValueError(f"Unsupported visible blend mode: {entry['id']}/{layer['name']}")
        if not layer.get("parentCompositionSupported", True):
            raise ValueError(f"Unsupported group opacity/blend: {entry['id']}/{layer['name']}")
        image = Image.open(destination / layer["path"]).convert("RGBA")
        opacity = layer.get("opacity", 255) * layer.get("celOpacity", 255) / (255 * 255)
        if opacity != 1:
            image.putalpha(image.getchannel("A").point(lambda value: round(value * opacity)))
        result = Image.alpha_composite(result, image)
    expected = Image.open(destination / entry["previewPath"]).convert("RGBA")
    # Transparent RGB carries no visual information. Compare premultiplied RGB
    # and alpha, so differences hidden entirely outside the silhouette are ignored.
    def premultiplied(image):
        red, green, blue, alpha = image.split()
        return Image.merge("RGBA", tuple(ImageChops.multiply(channel, alpha) for channel in (red, green, blue)) + (alpha,))
    difference = ImageChops.difference(premultiplied(result), premultiplied(expected))
    maximum = max(pair[1] for pair in difference.getextrema())
    if maximum > 1:
        raise ValueError(f"Visible layer reconstruction differs from native preview: {entry['id']}, maximum channel error {maximum}")
    return maximum


def build(source_root, destination, aseprite, qa_output):
    reject_overlapping_roots(source_root, destination)
    destination.mkdir(parents=True, exist_ok=True)
    manifest = dict(schemaVersion=1, pixelsPerUnit=128, entries=[], textures=[])
    copied_folders = set()
    with tempfile.TemporaryDirectory(prefix="authored-art-") as temporary:
        lua = Path(temporary) / "export.lua"
        lua.write_text(EXPORT_LUA, encoding="utf-8")
        for config in authored_entries():
            source_folder = source_root / config["folder"]
            native = source_folder / config["native"]
            if not native.is_file():
                raise FileNotFoundError(native)
            original_bytes = native.read_bytes()
            entry_root = destination / config["id"]
            exported = entry_root / "Export"
            exported.mkdir(parents=True, exist_ok=True)
            native_copy = entry_root / native.name
            shutil.copy2(native, native_copy)
            support_key = config["folder"]
            support = destination / "SourceContracts" / config["folder"]
            if support_key not in copied_folders:
                support.mkdir(parents=True, exist_ok=True)
                copy_support(source_folder, support)
                copied_folders.add(support_key)
            result = subprocess.run([str(aseprite), "--batch", "--script-param", "source=" + native_copy.as_posix(), "--script-param", "out=" + exported.as_posix(), "--script", str(lua)], capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=90)
            if result.returncode:
                raise RuntimeError(f"Aseprite failed for {native}: {result.stdout}\n{result.stderr}")
            if native.read_bytes() != original_bytes:
                raise RuntimeError(f"Source native changed during export: {native}")
            if native_copy.read_bytes() != original_bytes:
                raise RuntimeError(f"Export changed copied native: {native_copy}")
            data = json.loads((exported / "export.json").read_text(encoding="utf-8"))
            if data["frames"] != 1:
                raise ValueError(f"Expected authored single frame: {native}")
            def relative(path):
                return path.relative_to(destination).as_posix()
            for layer in data["layers"]:
                layer["path"] = relative(exported / layer["path"])
            width, height = data["canvasWidth"], data["canvasHeight"]
            manifest["entries"].append(dict(id=config["id"], label=config["label"], sourceRevision=config["sourceRevision"], canvasWidth=width, canvasHeight=height, pivotX=config["anchor"][0]/width, pivotY=(height-config["anchor"][1])/height, previewPath=relative(exported/"preview.png"), sourcePath=relative(native_copy), originalSourcePath=native.as_posix(), sourceContractsPath=relative(support), layers=data["layers"], notes=config["notes"], sex=config["sex"], species=config["species"], isOutfit=config["isOutfit"]))
            error = verify_visible_composite(manifest["entries"][-1], destination)
            if error:
                manifest["entries"][-1]["notes"] += f" Native/layer alpha rounding discrepancy: maximum channel error {error}/255."
    for path in sorted(destination.rglob("*.png")):
        name = path.name.lower()
        data_texture = name == "data.png" or any(token in name for token in ("mask", "tone_index", "-data", "_data", "occlusion"))
        manifest["textures"].append(dict(path=path.relative_to(destination).as_posix(), isData=data_texture, sRGB=not data_texture))
    manifest_path = destination / "manifest.json"
    manifest_path.write_text(json.dumps(manifest, ensure_ascii=False, indent=2)+"\n", encoding="utf-8")
    make_board(manifest, destination, qa_output)
    return manifest_path, len(manifest["entries"])


def make_board(manifest, destination, output):
    font_path = Path("C:/Windows/Fonts/malgun.ttf")
    font = ImageFont.truetype(str(font_path), 17) if font_path.exists() else ImageFont.load_default()
    columns, cell_width, cell_height = 4, 300, 326
    rows = (len(manifest["entries"])+columns-1)//columns
    board = Image.new("RGB", (columns*cell_width, rows*cell_height), "#30313a")
    draw = ImageDraw.Draw(board)
    for i, entry in enumerate(manifest["entries"]):
        x,y=(i%columns)*cell_width,(i//columns)*cell_height
        image=Image.open(destination/entry["previewPath"]).convert("RGBA")
        image=image.resize((image.width*2,image.height*2), Image.Resampling.NEAREST)
        board.paste(image,(x+(cell_width-image.width)//2,y+12),image)
        draw.text((x+10,y+274),entry["label"],font=font,fill="white")
        draw.text((x+10,y+300),entry["id"],font=font,fill="#bbbbcc")
    output.parent.mkdir(parents=True,exist_ok=True)
    board.save(output)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source",type=Path,default=DEFAULT_SOURCE)
    parser.add_argument("--destination",type=Path,default=DEFAULT_DESTINATION)
    parser.add_argument("--aseprite",type=Path,default=DEFAULT_ASEPRITE)
    parser.add_argument("--qa-output",type=Path,default=PROJECT/"Artifacts/QA/Runs/2026-12/authored-character-import/authored-revisions.png")
    args=parser.parse_args()
    path,count=build(args.source.resolve(),args.destination.resolve(),args.aseprite.resolve(),args.qa_output.resolve())
    print(json.dumps(dict(manifest=str(path),entries=count,preview=str(args.qa_output)),ensure_ascii=False))


if __name__ == "__main__":
    main()
