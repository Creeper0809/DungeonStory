"""Native 128px equipment overlays; source actor pixels are read, never changed.

Uses the existing facility pixel drawing helpers/palette. Upper-left light,
opaque palette clusters and one-pixel contours; no resampling of game assets.
Run from any directory. Unity import/binding belongs to EquipmentHeadwearAppearanceAuthoring.
"""
from pathlib import Path
import json
import re
import runpy
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[2]
DRAW = runpy.run_path(str(ROOT / "Art/Environment/PixelFacilitiesV3/draw_facilities.py"))
canvas, poly, rect, line = (DRAW[k] for k in ("canvas", "poly", "rect", "line"))
OUT = ROOT / "Assets/Art/Characters/EquipmentHeadwear"
QA = ROOT / "Artifacts/QA/Runs/2026-12/HygieneEquipment/headwear"


def draw(kind, sex, species):
    im = canvas(128, 128)
    # Male's authored head is narrower, not a scaled female head.
    x, y, width = (39, 9, 31) if sex == "male" and species != "slime" else (36, 8, 38)
    if species == "slime":
        x, y, width = 38, 7, 36
    right = x + width
    if kind == "cloth-cap":
        poly(im, [(x+2,y+10),(x+3,y+5),(x+7,y+2),(x+15,y),(right-8,y+1),
                  (right-3,y+5),(right-1,y+12),(x+1,y+13)], "edge")
        poly(im, [(x+4,y+9),(x+5,y+5),(x+9,y+3),(x+15,y+2),(right-9,y+3),
                  (right-5,y+6),(right-3,y+11),(x+3,y+11)], "cloth_d")
        poly(im, [(x+6,y+7),(x+10,y+4),(x+16,y+3),(right-11,y+4),
                  (right-8,y+7),(right-8,y+10),(x+5,y+10)], "cloth")
        line(im, [(x+12,y+3),(x+17,y+3),(x+21,y+4)], "linen", 1)
        poly(im, [(x-2,y+11),(right-2,y+11),(right,y+13),(x+1,y+15),(x-3,y+14)], "edge")
        line(im, [(x,y+12),(right-3,y+12)], "cloth_d")
        line(im, [(x+2,y+13),(x+13,y+13)], "cloth")
    elif kind == "iron-helmet":
        poly(im, [(x+1,y+13),(x+2,y+6),(x+6,y+2),(x+14,y),(right-9,y+1),
                  (right-4,y+5),(right-2,y+12),(right,y+16),(right-3,y+19),
                  (right-7,y+17),(right-7,y+14),(x,y+15)], "edge")
        poly(im, [(x+3,y+11),(x+4,y+6),(x+8,y+3),(x+14,y+2),(right-10,y+3),
                  (right-6,y+6),(right-4,y+12),(right-2,y+16),(right-4,y+17),
                  (right-6,y+13),(x+2,y+13)], "iron_s")
        poly(im, [(x+5,y+10),(x+6,y+6),(x+9,y+4),(x+15,y+3),(right-12,y+4),
                  (right-9,y+8),(right-9,y+12),(x+4,y+12)], "iron")
        line(im, [(x+8,y+6),(x+11,y+4),(x+18,y+4)], "silver")
        line(im, [(x+8,y+7),(x+11,y+5),(x+18,y+5)], "iron_l")
        line(im, [(x+2,y+13),(right-6,y+13)], "iron_l")
        rect(im, (right-7,y+10,right-6,y+11), "silver")
    else:
        # Necklace on upper torso, below jaw; it never occupies a facial pixel.
        cx = 55 if sex == "female" or species == "slime" else 54
        top = 38 if sex == "female" or species == "slime" else 35
        line(im, [(cx-5,top),(cx-4,top+4),(cx,top+8),(cx+4,top+4),(cx+5,top)], "edge")
        line(im, [(cx-4,top+1),(cx-3,top+4),(cx,top+7),(cx+3,top+4),(cx+4,top+1)], "gold")
        poly(im, [(cx,top+7),(cx+3,top+10),(cx,top+14),(cx-3,top+10)], "edge")
        poly(im, [(cx,top+8),(cx+2,top+10),(cx,top+12),(cx-2,top+10)], "gold")
        rect(im, (cx,top+9,cx,top+10), "linen_l")
    if species == "beastfolk" and kind != "ember-charm":
        # Authored openings let the two original ears protrude, preserving their pixels.
        ears = [[(32,7),(42,12),(44,20),(34,18)], [(47,2),(59,11),(60,19),(48,18)]]
        if sex == "male":
            ears = [[(39,2),(48,8),(48,17),(39,15)], [(59,2),(67,5),(67,17),(59,16)]]
        for points in ears:
            ImageDraw.Draw(im).polygon(points, fill=(0,0,0,0))
    return im


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    QA.mkdir(parents=True, exist_ok=True)
    # Read original layer bindings only to compose a review sheet, not to rewrite SOs.
    lookup = {}
    for meta in (ROOT / "Assets/Art/Characters").rglob("*.png.meta"):
        match = re.search(r"^guid: (\w+)", meta.read_text(encoding="utf-8-sig"), re.M)
        if match:
            lookup[match[1]] = Path(str(meta)[:-5])
    sheet = Image.new("RGBA", (768, 440), (230,224,213,255))
    labels = ImageDraw.Draw(sheet)
    records = []
    for col, (species, sex) in enumerate((s,t) for s in ("human","beastfolk","slime") for t in ("female","male")):
        key = species + "-" + sex
        path = ROOT / ("Assets/Settings/World/Slime/Style slime_adult-" + sex + ".asset" if species == "slime"
                       else "Assets/Settings/World/CharacterAppearance/" + species + "_" + sex + "_legacy128 style.asset")
        body = path.read_text(encoding="utf-8-sig").split("  body:\n",1)[1].split("  outfits:",1)[0]
        base = canvas(128,128)
        parts = re.findall(r"rgba: \{fileID: \d+, guid: (\w+)", body)
        # Keep the original rear layer behind the unmodified current body/clothes/head.
        for guid in parts[:-1]:
            base.alpha_composite(Image.open(lookup[guid]).convert("RGBA"))
        for part in ("Top","Pants","Shoes"):
            base.alpha_composite(Image.open(ROOT / f"Assets/Art/Characters/CurrentBodies/{sex}-{part}.png").convert("RGBA"))
        base.alpha_composite(Image.open(lookup[parts[-1]]).convert("RGBA"))
        labels.text((col*128+2,0),key,fill="black")
        for row, kind in enumerate(("cloth-cap","iron-helmet","ember-charm")):
            im = draw(kind,sex,species)
            name = key + "-" + kind
            im.save(OUT / (name + ".png"))
            data = canvas(128,128)
            for y in range(128):
                for x in range(128):
                    if im.getpixel((x,y))[3]:
                        data.putpixel((x,y),(255,0,0,255))  # Fixed authored palette; no accidental dye row.
            data.save(OUT / (name + "-data.png"))
            alpha = list(im.getchannel("A").get_flattened_data())
            assert im.size == (128,128) and im.getbbox() and set(alpha) <= {0,255}
            preview = base.copy(); preview.alpha_composite(im)
            sheet.alpha_composite(preview,(col*128,20+row*140))
            labels.text((col*128+2,20+row*140),kind,fill="black")
            records.append(dict(style=key, equipment=kind, bounds=im.getbbox(), pixels=sum(a>0 for a in alpha)))
    sheet.convert("RGB").save(QA / "headwear-contact-sheet.png")
    (QA / "headwear-pixels.json").write_text(json.dumps(records,indent=2)+"\n",encoding="utf-8")
    print(json.dumps({"surfaces":len(records), "pngs":len(records)*2, "canvas":[128,128], "partialAlpha":0,
                      "review":str(QA / "headwear-contact-sheet.png"), "unityApplied":False}))


if __name__ == "__main__":
    main()
