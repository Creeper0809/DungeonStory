"""Native64 bathroom furniture. Footprints are authored separately in Unity."""
from pathlib import Path
import json
import runpy
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[2]
DRAW = runpy.run_path(str(ROOT/'Art/Environment/PixelFacilitiesV3/draw_facilities.py'))
canvas, rect, poly, line = (DRAW[k] for k in ('canvas','rect','poly','line'))
OUT = ROOT/'Assets/Art/Environment/CompactHygiene'
QA = ROOT/'Artifacts/QA/Runs/2026-12/CompactHygiene'


def washbasin():
    im = canvas(64,64)
    # Shallow ceramic bowl on a compact wooden washstand; two-pixel outer edges.
    rect(im,(10,29,15,63),'edge'); rect(im,(12,31,13,60),'wood_l')
    rect(im,(48,29,53,63),'edge'); rect(im,(49,32,50,60),'wood')
    rect(im,(13,52,50,57),'edge'); rect(im,(15,53,48,54),'wood_l')
    rect(im,(13,56,48,57),'wood_s')
    poly(im,[(5,20),(10,17),(53,17),(58,20),(54,31),(49,36),(14,36),(9,31)],'edge')
    poly(im,[(8,21),(13,20),(51,20),(55,22),(51,30),(47,33),(16,33),(12,29)],'linen_s')
    poly(im,[(10,21),(15,19),(49,19),(53,21),(47,26),(17,26)],'iron_s')
    line(im,[(9,21),(15,18),(49,18),(55,21)],'linen_l',2)
    line(im,[(15,29),(19,31),(46,31)],'linen',2)
    rect(im,(34,3,39,18),'edge'); rect(im,(36,5,37,16),'iron_l')
    rect(im,(36,3,46,7),'edge'); rect(im,(38,4,44,5),'silver')
    rect(im,(42,5,47,11),'edge'); rect(im,(44,6,45,10),'iron')
    rect(im,(16,12,22,17),'edge'); rect(im,(18,13,20,15),'wood_h')
    return im


def toilet():
    im=canvas(64,64)
    # Wooden cistern and white bowl, with the seat about one third of actor height.
    rect(im,(14,4,47,30),'edge'); rect(im,(16,6,45,27),'wood_s')
    rect(im,(18,7,43,9),'wood_l'); rect(im,(18,11,42,25),'wood')
    line(im,[(23,12),(23,21)],'wood_s',2); line(im,[(38,12),(38,23)],'wood_l')
    rect(im,(14,3,47,7),'edge'); rect(im,(16,4,45,5),'wood_l')
    rect(im,(37,16,43,20),'edge'); rect(im,(39,17,43,18),'iron_l')
    poly(im,[(20,40),(43,40),(40,53),(43,60),(39,63),(22,63),(18,60),(22,53)],'edge')
    poly(im,[(23,42),(40,42),(37,54),(40,60),(22,60),(25,53)],'linen_s')
    poly(im,[(24,44),(30,44),(28,55),(24,58)],'linen')
    poly(im,[(9,30),(15,25),(48,25),(55,30),(53,39),(46,45),(18,45),(11,39)],'edge')
    poly(im,[(12,30),(18,27),(46,27),(52,31),(49,38),(44,41),(20,41),(15,37)],'linen_s')
    poly(im,[(17,30),(21,28),(44,28),(49,31),(43,36),(22,36)],'edge')
    poly(im,[(22,30),(42,30),(45,32),(41,34),(24,34),(20,32)],'iron_s')
    line(im,[(13,30),(19,27),(45,27),(51,30)],'linen_l',2)
    line(im,[(20,39),(24,40),(43,40)],'linen',2)
    return im


def shower():
    im=canvas(64,128)
    # Narrow rear pipe. Height is visual clearance; the floor tray occupies one cell.
    rect(im,(13,10,20,119),'edge'); rect(im,(15,12,17,116),'wood')
    line(im,[(15,16),(15,114)],'wood_l')
    rect(im,(22,8,28,111),'iron_s'); rect(im,(24,10,25,109),'iron_l')
    poly(im,[(23,7),(27,3),(46,3),(50,7),(50,16),(44,16),(44,10),(28,10)],'edge')
    line(im,[(25,8),(28,5),(45,5),(47,8),(47,14)],'iron_l',2)
    poly(im,[(37,14),(51,14),(56,21),(54,25),(34,25),(32,21)],'edge')
    poly(im,[(38,16),(49,16),(53,21),(35,21)],'iron')
    line(im,[(36,17),(39,15),(48,15)],'silver')
    line(im,[(36,23),(52,23)],'iron_s',2)
    for x in (38,42,46,50): rect(im,(x,23,x,24),'deep')
    rect(im,(20,73,32,78),'edge'); rect(im,(22,74,30,75),'iron_l')
    rect(im,(29,70,35,82),'edge'); rect(im,(31,72,33,80),'wood_h')
    for y in (43,99):
        rect(im,(19,y,30,y+4),'edge'); rect(im,(21,y+1,28,y+2),'iron')
    poly(im,[(3,117),(11,112),(54,112),(61,117),(58,127),(7,127)],'edge')
    poly(im,[(6,118),(13,114),(52,114),(58,118),(55,123),(9,123)],'stone')
    line(im,[(7,117),(13,114),(52,114),(57,117)],'stone_l',2)
    poly(im,[(13,117),(51,117),(53,119),(49,121),(15,121),(11,119)],'iron_s')
    rect(im,(35,118,40,119),'deep')
    return im


def main():
    OUT.mkdir(parents=True,exist_ok=True); QA.mkdir(parents=True,exist_ok=True)
    images=[('washbasin',washbasin()),('toilet',toilet()),('shower',shower())]
    palette={Image.new('RGBA',(1,1),c).getpixel((0,0)) for c in DRAW['P'].values()}
    rows=[]
    board=Image.new('RGB',(480,240),(34,35,40)); label=ImageDraw.Draw(board)
    for i,(name,im) in enumerate(images):
        colors={p for p in im.get_flattened_data() if p[3]}
        assert colors<=palette and set(im.getchannel('A').get_flattened_data())<={0,255}
        assert im.width==64 and im.height%64==0
        im.save(OUT/(name+'.png'))
        board.paste(im,(i*160+48,208-im.height),im)
        label.text((i*160+12,218),name+' / 1x1',fill=(221,219,207))
        rows.append(dict(id=name,canvas=list(im.size),alpha=list(im.getbbox()),colors=len(colors),offPalette=0,partialAlpha=0))
    board.save(QA/'authoring-size.png')
    (QA/'pixels.json').write_text(json.dumps(rows,indent=2),encoding='utf-8')
    print('Native64 three fixtures; binary alpha, existing palette; no resampling.')


if __name__=='__main__': main()
