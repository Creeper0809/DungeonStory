"""Prepare current native character revisions for CurrentSpeciesAuthoring.

Reads originals only. Aseprite exports copies, never source documents. Runtime
images retain full-canvas pixels; slime's neutral RGBA and explicit dye labels
are derived from the latest native, not stale exported masks. No Unity calls.
"""
from __future__ import annotations

import argparse
import json
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

from PIL import Image, ImageChops, ImageDraw, ImageFont

from import_authored_character_revision import (
    DEFAULT_ASEPRITE, DEFAULT_SOURCE, EXPORT_LUA, PROJECT,
    reject_overlapping_roots, verify_visible_composite,
)

DESTINATION = PROJECT / "Assets/Art/Characters/CurrentSpecies"
STYLES = "Assets/Settings/World/CharacterAppearance/"
SLIME = "Assets/Settings/World/Slime/"
EQUIPMENT = "Assets/Settings/World/SandboxContent/Equipment/"
F94 = "94_기본체형_다리모음_발유지"
M96 = "96_남성_어깨와옷윤곽/01_남성_기본"
F95 = "95_슬라임과남성_팔분리_다리모음/01_인간형슬라임"
Y89 = "89_일반슬라임_흑백과피부염색"
F103 = "103_악마뿔_머리윗면_부착정렬"
F104 = "104_고블린_공용바디"
M106 = "106_남성3종_눈수정/01_남성_기본"
S106 = "106_남성3종_눈수정/02_남성_slim"
GRAY_TONES = {208: 0, 147: 1, 118: 2}
GRAY_FIXED = {7, 61, 245}
GARMENTS = {"Top": "Shirt", "Pants": "Trousers", "Shoes": "Shoes", "Ankle_skin": "Shoes"}


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def pixels(image):
    return list(image.get_flattened_data())


def rgba(path):
    return Image.open(path).convert("RGBA")


def luminance(pixel):
    return round(.2126 * pixel[0] + .7152 * pixel[1] + .0722 * pixel[2])


def difference_count(first, second):
    if first.size != second.size:
        raise ValueError("Canvas mismatch")
    return sum(bool(a != b and (a[3] or b[3])) for a, b in zip(pixels(first), pixels(second)))


class Builder:
    def __init__(self, source, destination, aseprite):
        reject_overlapping_roots(source, destination)
        self.source, self.destination, self.aseprite = source, destination, aseprite
        self.manifest = dict(schemaVersion=1, pixelsPerUnit=128, entries=[])
        self.report = dict(nativeExports=[], sourcePartDifferences=[], checks=[], notes=[])
        self.natives, self.guid_paths = {}, None

    def relative(self, path):
        return path.relative_to(self.destination).as_posix()

    def save_json(self, path, value):
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(json.dumps(value, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    def export(self, key, folder, filename):
        if key in self.natives:
            return self.natives[key]
        origin = self.source / folder / filename
        before = origin.read_bytes()
        target = self.destination / "SourceCopies" / key
        target.mkdir(parents=True, exist_ok=True)
        copied = target / filename
        shutil.copy2(origin, copied)
        with tempfile.TemporaryDirectory(prefix="current-species-") as temporary:
            lua = Path(temporary) / "export.lua"
            lua.write_text(EXPORT_LUA, encoding="utf-8")
            result = subprocess.run([str(self.aseprite), "--batch", "--script-param",
                "source=" + copied.as_posix(), "--script-param", "out=" + target.as_posix(),
                "--script", str(lua)], capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=90)
        if result.returncode:
            raise RuntimeError(f"Aseprite export failed: {origin}\n{result.stdout}\n{result.stderr}")
        if origin.read_bytes() != before or copied.read_bytes() != before:
            raise ValueError(f"Native changed during read-only export: {origin}")
        data = read_json(target / "export.json")
        if data["frames"] != 1:
            raise ValueError(f"Expected one authored frame: {origin}")
        verification = dict(data, id=key, previewPath="preview.png")
        verify_visible_composite(verification, target)
        layers = {}
        for layer in data["layers"]:
            if layer["name"] in layers:
                raise ValueError(f"Ambiguous native layer: {key}/{layer['name']}")
            if layer["opacity"] != 255 or layer["celOpacity"] != 255:
                raise ValueError(f"Unsupported layer opacity: {key}/{layer['name']}")
            layers[layer["name"]] = rgba(target / layer["path"])
            exported_part = self.source / folder / "Parts" / (layer["name"] + ".png")
            if exported_part.exists():
                count = difference_count(layers[layer["name"]], rgba(exported_part))
                if count:
                    self.report["sourcePartDifferences"].append(dict(native=key, layer=layer["name"], changedPixels=count))
        record = dict(path=self.relative(copied), folder=folder, target=target, data=data, layers=layers)
        self.natives[key] = record
        self.report["nativeExports"].append(dict(id=key, original=origin.as_posix(), copy=self.relative(copied),
            canvas=[data["canvasWidth"], data["canvasHeight"]], nativeCompositeVerified=True))
        return record

    def copy_contract(self, folder):
        origin = self.source / folder
        target = self.destination / "SourceContracts" / folder
        for child in ("Shared", "Species", "Dye", "Palettes"):
            if not (origin / child).exists():
                continue
            for path in (origin / child).rglob("*"):
                if path.is_file() and path.suffix.lower() in (".png", ".json", ".gpl", ".csv"):
                    output = target / path.relative_to(origin)
                    output.parent.mkdir(parents=True, exist_ok=True)
                    shutil.copy2(path, output)
        for filename in ("character.json", "character_catalog.json", "먼저읽기.md"):
            if (origin / filename).exists():
                target.mkdir(parents=True, exist_ok=True)
                shutil.copy2(origin / filename, target / filename)
        # Keep every relative image dependency of the archived JSON usable.
        if (origin / "Species").exists():
            for contract in (origin / "Species").glob("*.json"):
                for layer in read_json(contract).get("layers", []):
                    path = origin / layer["rgba"]
                    output = target / layer["rgba"]
                    output.parent.mkdir(parents=True, exist_ok=True)
                    shutil.copy2(path, output)

    def entry(self, species, sex, native, young=False):
        if species == "slime":
            age = "young" if young else "adult"
            form = f"slime/{age}-{sex}"
            style = SLIME + f"Style slime_{age}-{sex}.asset"
            species_path = SLIME + "Slime species.asset"
        else:
            form = f"{species}/{sex}_legacy128" if species in ("human", "beastfolk") else f"{species}/{sex}"
            style = STYLES + (f"{species}_{sex}_legacy128 style.asset" if species in ("human", "beastfolk") else f"{species}_{sex} current style.asset")
            species_path = STYLES + species + " species.asset"
        template = style if species in ("human", "beastfolk", "slime") else STYLES + f"human_{sex}_legacy128 style.asset"
        entry = dict(id=species + "-" + ("young-" if young else "") + sex, species=species, sex=sex,
            form=form, templateStyle=template, stylePath=style, speciesPath=species_path,
            speciesLabel={"human":"인간", "beastfolk":"수인", "slime":"슬라임", "demon":"악마", "goblin":"고블린"}[species],
            sourcePath=native["path"], pivotX=(62.5 if young else 55.5)/128, pivotY=4/128,
            layers=[], outfits=[])
        self.manifest["entries"].append(entry)
        return entry

    def data(self, image, material=0, gray=False, palette_tones=None):
        """Three-tone LUT order is LIGHT, BASE, SHADOW (not brightness ascending)."""
        result, colors = [], pixels(image)
        fills = sorted({luminance(p) for p in colors if p[3] and luminance(p) > 55}, reverse=True)
        for p in colors:
            g, tone = 0, 0
            if p[3]:
                if gray:
                    if p[0] != p[1] or p[0] != p[2] or p[0] not in GRAY_TONES.keys() | GRAY_FIXED:
                        raise ValueError(f"Unknown native grayscale value: {p}")
                    if p[0] in GRAY_TONES:
                        g, tone = 4, GRAY_TONES[p[0]]
                elif palette_tones is not None:
                    if p[:3] in palette_tones:
                        g, tone = material, palette_tones[p[:3]]
                elif material and luminance(p) > 55:
                    g = material
                    tone = min(2, fills.index(luminance(p)) * 3 // max(1, len(fills)))
            result.append((255, g, tone, p[3]))
        data = Image.new("RGBA", image.size)
        data.putdata(result)
        return data

    def layer(self, entry, name, image, stage, group="", slot="", material=0, gray=False,
              data=None, effects=None, garment=None):
        if image.size != (128,128):
            raise ValueError(f"Runtime canvas must be 128x128: {entry['id']}/{name}")
        path = self.destination / "Runtime" / entry["id"]
        path.mkdir(parents=True, exist_ok=True)
        image.save(path / (name + ".png"))
        data = data if data is not None else self.data(image, material, gray)
        data.save(path / (name + "-data.png"))
        effect_path = ""
        if effects is not None:
            effect_path = self.relative(path / (name + "-effects.png"))
            if isinstance(effects, tuple):
                effect_image = Image.new("RGBA", image.size)
                effect_image.putdata([(*effects, 255) if p[3] else (0,0,0,0) for p in pixels(image)])
            else:
                effect_image = effects
            effect_image.save(self.destination / effect_path)
        row = dict(rgbaPath=self.relative(path / (name + ".png")), dataPath=self.relative(path / (name + "-data.png")),
            stage=stage, group=group, slot=slot, effects=effect_path)
        if garment:
            equipment_path = EQUIPMENT + garment + ".asset"
            outfit = next((o for o in entry["outfits"] if o["equipmentPath"] == equipment_path), None)
            if outfit is None:
                outfit = dict(equipmentPath=equipment_path,
                    equipmentOrder={"Shoes":20,"Trousers":21,"Shirt":22}[garment],layers=[])
                entry["outfits"].append(outfit)
            outfit["layers"].append(row)
        else:
            entry["layers"].append(row)
        return row

    def garments(self, entry, native):
        for layer in native["data"]["layers"]:
            name = layer["name"]
            if name in ("Top", "Pants", "Shoes"):
                self.layer(entry, name, native["layers"][name], 4,
                    material=3 if name == "Shoes" else 1, garment=GARMENTS[name])

    def style_layers(self, style):
        """Read existing texture references without editing Unity YAML."""
        if self.guid_paths is None:
            self.guid_paths = {}
            for path in (PROJECT / "Assets/Art/Characters").rglob("*.png.meta"):
                match = re.search(r"^guid: (\w+)$", path.read_text(), re.M)
                if match:
                    self.guid_paths[match[1]] = Path(str(path)[:-5])
        text = (PROJECT / style).read_text(encoding="utf-8-sig")
        block = text.split("  body:\n", 1)[1].split("  outfits:", 1)[0]
        result = {}
        for section in block.split("  - rgba:")[1:]:
            stage = int(re.search(r"stage: (\d+)", section)[1])
            guid = re.search(r"guid: (\w+)", section)[1]
            data_guid = re.search(r"data:.*guid: (\w+)", section)[1]
            effect = re.search(r"effects:.*guid: (\w+)", section)
            result[stage] = (rgba(self.guid_paths[guid]), rgba(self.guid_paths[data_guid]),
                rgba(self.guid_paths[effect[1]]) if effect else None)
        return result

    def existing_head_data(self, image, old):
        """Relocate existing unambiguous RGB labels with the latest native head."""
        mapping = {}
        for color, label in zip(pixels(old[0]), pixels(old[1])):
            if not color[3]:
                continue
            if color[:3] in mapping and mapping[color[:3]] != label[:3]:
                raise ValueError("Ambiguous old head RGB dye labels")
            mapping[color[:3]] = label[:3]
        result = Image.new("RGBA", image.size)
        result.putdata([(*mapping[p[:3]],p[3]) if p[3] else (255,0,0,0) for p in pixels(image)])
        return result

    def hair_effects(self, data):
        result = Image.new("RGBA", data.size)
        result.putdata([(255,255,255,255) if p[1]==4 and p[3] else (0,0,0,255) for p in pixels(data)])
        return result

    def species(self, species, sex, folder, filename):
        native = self.export(species + "-" + sex, folder, filename)
        source = self.source / folder
        contract = read_json(source / "Species" / (species + ".json"))
        palette = {c["index"]: tuple(c["rgb"]) for c in read_json(source / "Palettes/shared32.json")["colors"]}
        inverse = {v:k for k,v in palette.items()}
        entry = self.entry(species, sex, native)
        for item in contract["layers"]:
            name, mode = item["name"], item["palette_mode"]
            image = rgba(source / item["rgba"])
            if mode != "fixed":
                lookup = contract[mode + "_palette_lookup"]
                mapped = Image.new("RGBA", image.size)
                mapped.putdata([(*palette[lookup[inverse[p[:3]]]],p[3]) if p[3] else (0,0,0,0) for p in pixels(image)])
                image = mapped
            actual = native["layers"][name]
            if difference_count(image, actual):
                raise ValueError(f"Species contract differs from latest native: {species}/{sex}/{name}")
            # Hidden hands remain preserved in SourceCopies, not forced into runtime.
            if not item["default_visible"]:
                continue
            is_clothes = name in GARMENTS
            is_head = name in ("Face", "Hair", "Eyes", "Horns_near", "Horns_far", "Ear_near", "Fang", "Head_glints")
            stage = 1 if name == "Tail" else 4 if is_clothes else 3 if name in ("Face", "Body", "Body_glints") else 6
            if name == "Horns_far":
                stage = 3 if sex == "male" else 5
            group = "" if is_clothes else "Back" if name == "Tail" else "Head" if is_head else "Body"
            slot = "" if is_clothes else ("core" if is_head else "envelope") if species == "slime" else "head" if is_head else "torso" if name == "Tail" else ""
            data = None
            if species == "slime" and mode in ("skin", "hair"):
                # 106 uses a colored lookup, unlike 95. Preserve its original
                # shade boundaries and map its fill colors to the same 3 tones.
                # Deep contour28 stays fixed; blue27=base, blue26=shadow.
                # Source light6 is the dyeable light step.
                converted, labels = [], []
                for p in pixels(image):
                    if not p[3]:
                        converted.append((0,0,0,0)); labels.append((255,0,0,0)); continue
                    index = inverse[p[:3]]
                    tone = {6:0,27:1,26:2}.get(index)
                    gray_value = {0:7,1:7,2:7,3:61,6:208,7:245,26:118,27:147,28:61}.get(index)
                    if gray_value is None:
                        raise ValueError(f"Unmapped slime palette label: {name}/{index}")
                    converted.append((gray_value,gray_value,gray_value,p[3]))
                    labels.append((255,4 if tone is not None else 0,tone if tone is not None else 0,p[3]))
                image = Image.new("RGBA", image.size); image.putdata(converted)
                data = Image.new("RGBA", image.size); data.putdata(labels)
            elif species == "slime" and name.endswith("_glints"):
                # Reflection layers remain independent, fixed and neutral.
                neutral = Image.new("RGBA", image.size)
                neutral.putdata([(luminance(p),)*3+(p[3],) if p[3] else (0,0,0,0) for p in pixels(image)])
                image = neutral
            material = (3 if name == "Shoes" else 1) if name in ("Top","Pants","Shoes") else 4 if mode == "hair" else 0
            if data is None:
                data = self.data(image,material)
            self.layer(entry, name, image, stage, group, slot, material=material, data=data,
                effects=(255,255,0) if species == "slime" and not is_clothes else self.hair_effects(data) if mode=="hair" else None,
                garment=GARMENTS.get(name))
        self.copy_contract(folder)
        return entry

    def build(self):
        female = self.export("human-female94", F94, "01_다리모음_발유지_기본체형.aseprite")
        female_outfit = self.export("human-female94-outfit", F94, "02_다리모음_티셔츠코디.aseprite")
        male = self.export("beastfolk-male96-basic", M96, "01_기본체형.aseprite")
        male_outfit = self.export("beastfolk-male96-basic-outfit", M96, "02_코디.aseprite")
        for sex, native, outfit in (("female",female,female_outfit),("male",male,male_outfit)):
            for species in ("human", "beastfolk"):
                entry = self.entry(species, sex, native)
                prior = self.style_layers(entry["templateStyle"])
                if species == "beastfolk":
                    tail = native["layers"]["Back"] if sex == "male" else prior[1][0]
                    tail_data = self.existing_head_data(tail, prior[1])
                    self.layer(entry,"Back",tail,1,"Back","torso",data=tail_data,effects=self.hair_effects(tail_data))
                if sex == "female" and species == "human":
                    self.layer(entry,"Face",native["layers"]["Face"],3,"Head","head")
                self.layer(entry,"Body",native["layers"]["Body"],3,"Body")
                if sex == "male" and species == "human":
                    # 106 Shared carries the same 96 head with fox ears removed,
                    # plus the corrected whites/iris/pupils, before species color.
                    for name in ("Face","Hair","Eyes"):
                        image=rgba(self.source/M106/"Shared/Base"/(name+".png"))
                        data=self.data(image,4 if name=="Hair" else 0)
                        self.layer(entry,name,image,3 if name=="Face" else 6,"Head","head",data=data,
                            effects=self.hair_effects(data) if name=="Hair" else None)
                else:
                    head = native["layers"]["HumanHead"] if species == "human" else native["layers"]["Head"] if sex == "male" else prior[6][0]
                    head_data = self.existing_head_data(head, prior[6])
                    self.layer(entry,"Head",head,6,"Head","head",data=head_data,effects=self.hair_effects(head_data))
                self.garments(entry,outfit)
        self.species("demon","female",F103,"02_악마_공용코디.aseprite")
        self.species("goblin","female",F104,"01_고블린_공용코디.aseprite")
        for species, filename in (("demon","01_악마_코디.aseprite"),("goblin","02_고블린_코디.aseprite"),("slime","03_슬라임_코디.aseprite")):
            self.species(species,"male",M106,filename)
            self.export(species+"-male-slim106",S106,filename)
        slime = self.export("slime-female95",F95,"01_기본체형.aseprite")
        slime_outfit = self.export("slime-female95-outfit",F95,"02_코디.aseprite")
        entry = self.entry("slime","female",slime)
        for name in ("Body","Head"):
            self.layer(entry,name,slime["layers"][name],3 if name=="Body" else 6,
                "Body" if name=="Body" else "Head","envelope" if name=="Body" else "core",gray=True,effects=(255,255,0))
        self.garments(entry,slime_outfit)
        young = self.export("slime-blob89",Y89,"01_일반슬라임_흑백.aseprite")
        for sex in ("female","male"):
            entry = self.entry("slime",sex,young,young=True)
            self.layer(entry,"Body",young["layers"]["Body"],3,"Body","envelope",gray=True,effects=(255,255,0))
            self.layer(entry,"Eyes_fixed",young["layers"]["Eyes_fixed"],6,"Head","core",effects=(255,255,0))
        for folder in (F94,M96,F95,Y89,S106):
            self.copy_contract(folder)
        self.report["notes"] = [
            "Native documents were copied byte-for-byte and exported without source writes.",
            "Slime -1 selects neutral grayscale RGBA; material4 uses one Hair dye row for body/head.",
            "95/89 native grayscale208/147/118 -> tone0/1/2; ink7,contour61,gloss245 remain fixed.",
            "106 slime shared32 labels6/27/26 -> tone0/1/2; other contours/glints remain fixed, Eyes retain RGB.",
            "Female beastfolk head/tail retain existing authored textures; latest94 torso/clothes replace old revisions.",
            "Male human uses 106 Shared uncolored human head; male beastfolk uses latest96 native head/back.",
            "Hidden independent hands remain in SourceCopies and are not forced visible.",
            "106 slim native and contracts are preserved only; runtime uses128x128 basic.",
            "Unchanged garments including underwear are inherited by the Unity importer; this manifest replaces only Shirt/Trousers/Shoes.",
            "Clothing layer data order is Shoes20/Trousers21/Shirt22, matching authored clothing overlap; armor/outerwear remain above these layers.",
            "Female95 native Body contains the visible gel floor at y120..123,x31..82; no reference or hidden layer was composited.",
            "106 slime neutrality is an intentional generated color conversion, not byte-identical color preservation; original colored native and Shared/Species contracts remain archived.",
        ]
        self.validate()
        self.save_json(self.destination / "manifest.json",self.manifest)
        self.save_json(self.destination / "validation.json",self.report)
        self.board()

    def validate(self):
        for entry in self.manifest["entries"]:
            rows = entry["layers"] + [layer for outfit in entry["outfits"] for layer in outfit["layers"]]
            for row in rows:
                image, data = rgba(self.destination/row["rgbaPath"]), rgba(self.destination/row["dataPath"])
                if image.size != (128,128) or data.size != image.size:
                    raise ValueError("Runtime canvas mismatch")
                for p,d in zip(pixels(image),pixels(data)):
                    if p[3] not in (0,255) or d[0] not in (*range(32),255) or d[1]>4 or d[2]>2 or p[3]!=d[3]:
                        raise ValueError(f"Invalid runtime pixel contract: {row['rgbaPath']}")
                if row["effects"] and rgba(self.destination/row["effects"]).size != image.size:
                    raise ValueError("Effect canvas mismatch")
                if entry["species"]=="slime" and row in entry["layers"]:
                    name=Path(row["rgbaPath"]).stem
                    if name not in ("Eyes","Eyes_fixed") and any(p[3] and not p[0]==p[1]==p[2] for p in pixels(image)):
                        raise ValueError(f"Slime neutral body is colored: {row['rgbaPath']}")
                    if any(d[0]!=255 or d[1] not in (0,4) for d in pixels(data)):
                        raise ValueError("Slime must select original grayscale or shared skin dye")
                    if name in ("Eyes","Eyes_fixed") and any(d[1] for d in pixels(data)):
                        raise ValueError("Fixed slime eyes cannot be dyed")
                    lut=pixels(rgba(self.source/F95/"Palettes/dyes48x1.png"))
                    for dye in range(16):
                        # The complete row contract is checked even where only
                        # four representative rows are included on the board.
                        if any(d[1]==4 and dye*3+d[2]>=len(lut) for d in pixels(data)):
                            raise ValueError("Invalid slime dye row")
            self.report["checks"].append(dict(id=entry["id"], layers=len(entry["layers"]), outfits=len(entry["outfits"]),
                fullCanvas=True,binaryAlpha=True,paletteDataValid=True))
        matches={"human-female":"human-female94-outfit","beastfolk-male":"beastfolk-male96-basic-outfit",
            "demon-female":"demon-female","goblin-female":"goblin-female","demon-male":"demon-male","goblin-male":"goblin-male"}
        for entry in self.manifest["entries"]:
            if entry["id"] in matches:
                count=difference_count(self.compose(entry),rgba(self.destination/"SourceCopies"/matches[entry["id"]]/"preview.png"))
                if count:
                    raise ValueError(f"Runtime composition changed native: {entry['id']}/{count}px")
                self.report["checks"].append(dict(id=entry["id"],originalNativeCompositeDifferencePixels=count))

    def compose(self, entry, dye=-1, worn=True):
        palette = pixels(rgba(self.source/F95/"Palettes/base32.png"))
        dyes = pixels(rgba(self.source/F95/"Palettes/dyes48x1.png"))
        result = Image.new("RGBA",(128,128))
        rows = list(entry["layers"])
        if worn:
            rows += [r for outfit in sorted(entry["outfits"],key=lambda o:o["equipmentOrder"]) for r in outfit["layers"]]
        for row in sorted(rows,key=lambda r:r["stage"]):
            image,data = rgba(self.destination/row["rgbaPath"]),rgba(self.destination/row["dataPath"])
            mapped=[]
            for p,d in zip(pixels(image),pixels(data)):
                color = dyes[dye*3+d[2]] if dye>=0 and d[1]==4 else palette[d[0]] if d[0]<32 else p
                mapped.append((*color[:3],p[3]))
            image.putdata(mapped)
            result=Image.alpha_composite(result,image)
        return result

    def board(self):
        font = ImageFont.truetype("C:/Windows/Fonts/malgun.ttf",14)
        entries = self.manifest["entries"]
        board = Image.new("RGB",(4*300,((len(entries)+3)//4)*340),"#30313a")
        draw = ImageDraw.Draw(board)
        for i,entry in enumerate(entries):
            preview=self.compose(entry)
            preview.save(self.destination/"Runtime"/entry["id"]/"preview.png")
            x,y=(i%4)*300,(i//4)*340
            board.paste(preview,(x+10,y+8),preview)
            large=preview.resize((256,256),Image.Resampling.NEAREST)
            board.paste(large,(x+22,y+60),large)
            draw.text((x+8,y+320),entry["id"],font=font,fill="white")
        board.save(self.destination/"preview.png")
        slimes=[e for e in entries if e["species"]=="slime"]
        board=Image.new("RGB",(5*256,len(slimes)*280),"#eeeeee")
        draw=ImageDraw.Draw(board)
        for y,entry in enumerate(slimes):
            for x,dye in enumerate((-1,0,4,8,12)):
                preview=self.compose(entry,dye).resize((256,256),Image.Resampling.NEAREST)
                board.paste(preview,(x*256,y*280),preview)
                draw.text((x*256+5,y*280+258),entry["id"]+" dye="+str(dye),font=font,fill="black")
        board.save(self.destination/"slime-dyes.png")


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source",type=Path,default=DEFAULT_SOURCE)
    parser.add_argument("--destination",type=Path,default=DESTINATION)
    parser.add_argument("--aseprite",type=Path,default=DEFAULT_ASEPRITE)
    args=parser.parse_args()
    builder=Builder(args.source.resolve(),args.destination.resolve(),args.aseprite.resolve())
    builder.build()
    print(json.dumps(dict(manifest=str(builder.destination/"manifest.json"),entries=len(builder.manifest["entries"]),
        nativeExports=len(builder.report["nativeExports"]),changedSourceParts=builder.report["sourcePartDifferences"]),ensure_ascii=False))


if __name__=="__main__":
    main()
