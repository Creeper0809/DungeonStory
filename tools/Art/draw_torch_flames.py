"""Native 64-PPU flame flipbook using the existing torch's three pigment colours."""
from pathlib import Path
from math import sin, pi, sqrt
from PIL import Image, ImageDraw

ROOT=Path(__file__).resolve().parents[2]
out=ROOT/'Assets/Art/Environment/TorchFlame'
out.mkdir(parents=True,exist_ok=True)
atlas=Image.new('RGBA',(512,64))
outer=(174,107,66,255); mid=(227,173,96,255); core=(247,215,137,255)
for f in range(12):
    p=f*2*pi/12
    im=Image.new('RGBA',(32,32)); d=ImageDraw.Draw(im)
    sway=round(sin(p)*2); tall=round(sin(p+1)*2)
    # Three independently rising tongues, with a constant anchored coal bed.
    d.polygon([(7,30),(5,26),(7,21),(6+sway,15),(11,19),(12+sway,10),
               (16+sway,3+tall),(17,12),(21,17),(24-sway,10-tall),
               (23,22),(26,25),(24,30)],fill=outer)
    d.polygon([(10,30),(8,26),(11,22),(12+sway,16),(15,20),
               (17+sway,9-tall),(19,19),(22,23),(23,28),(21,30)],fill=mid)
    d.polygon([(12,30),(11,27),(14,23),(15+sway,19+tall),(18,24),(20,27),(19,30)],fill=core)
    atlas.alpha_composite(im,(f*32,0))
glow=Image.new('RGBA',(64,64))
for y in range(64):
    for x in range(64):
        r=sqrt(((x-31.5)/31.5)**2+((y-31.5)/31.5)**2)
        a=round(max(0,1-r)**2*12)/12
        glow.putpixel((x,y),(255,255,255,round(a*255)))
atlas.alpha_composite(glow,(448,0))
atlas.save(out/'torch-flame.png')
