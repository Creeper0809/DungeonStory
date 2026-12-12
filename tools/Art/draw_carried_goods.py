"""Hand-placed pixel clusters, using the actual character base32 palette only.
40px canvases; source pixels are displayed at the carrier's own pixel size.
Upper-left light, one-pixel dark outline, no resampling or antialiasing.
"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont
import json

ROOT=Path(__file__).resolve().parents[2]
OUT=ROOT/'Assets/Art/Items/CarriedGoods'
OUT.mkdir(parents=True,exist_ok=True)
PAL=list(Image.open(ROOT/'Assets/Art/Characters/Aseprite/shared/Palettes/base32.png').convert('RGB').get_flattened_data())
def art():
    im=Image.new('RGBA',(40,40));return im,ImageDraw.Draw(im)
def poly(d,xy,c):d.polygon(xy,fill=PAL[c])
def line(d,xy,c,w=1):d.line(xy,fill=PAL[c],width=w)
def rect(d,b,c):d.rectangle(b,fill=PAL[c])

def wood(level):
    im,d=art()
    def log(x,y):
        poly(d,[(x,y+2),(x+19,y),(x+24,y+2),(x+25,y+8),(x+22,y+11),(x+2,y+11),(x,y+8)],2)
        poly(d,[(x+3,y+2),(x+19,y+1),(x+22,y+3),(x+22,y+8),(x+4,y+9)],17)
        line(d,[(x+5,y+2),(x+17,y+1),(x+21,y+2)],19)
        line(d,[(x+7,y+5),(x+13,y+4),(x+18,y+4)],18)
        line(d,[(x+6,y+8),(x+12,y+8),(x+15,y+7),(x+21,y+7)],16)
        poly(d,[(x+1,y+4),(x+3,y+2),(x+6,y+3),(x+8,y+6),(x+7,y+9),(x+4,y+10),(x+1,y+8)],18)
        poly(d,[(x+2,y+4),(x+4,y+3),(x+6,y+4),(x+7,y+6),(x+6,y+8),(x+3,y+8),(x+2,y+7)],19)
        line(d,[(x+3,y+5),(x+5,y+4),(x+6,y+6),(x+5,y+7),(x+4,y+6)],17)
        rect(d,(x+3,y+3,x+4,y+3),21)
    if level==0:log(7,19)
    else:
        log(5,21);log(11,14)
        if level==2:log(4,10)
        # Rope crosses the bundle's volume, with an asymmetric knot.
        poly(d,[(20,12 if level==2 else 16),(23,12 if level==2 else 16),(25,28),(23,32),(20,31)],16)
        line(d,[(21,13 if level==2 else 17),(23,27),(22,30)],19,2)
        line(d,[(20,26),(25,27),(24,29),(20,28),(20,26)],21)
        line(d,[(23,29),(26,32)],17)
    return im

def ore(level):
    im,d=art()
    def rock(x,y,s=1):
        poly(d,[(x,y+5),(x+3,y+1),(x+8,y),(x+12,y+4),(x+13,y+9),(x+9,y+12),(x+3,y+11)],2)
        poly(d,[(x+1,y+5),(x+4,y+2),(x+8,y+1),(x+11,y+4),(x+7,y+6)],5)
        poly(d,[(x+1,y+6),(x+7,y+7),(x+8,y+10),(x+3,y+10)],4)
        poly(d,[(x+8,y+6),(x+11,y+5),(x+12,y+9),(x+9,y+11)],3)
        line(d,[(x+3,y+3),(x+5,y+2),(x+7,y+2)],6)
        poly(d,[(x+5,y+5),(x+7,y+4),(x+9,y+5),(x+7,y+7),(x+7,y+9),(x+5,y+8)],17)
        line(d,[(x+6,y+5),(x+7,y+5),(x+6,y+7)],19)
        rect(d,(x+10,y+8,x+10,y+9),18)
    rock(8,20)
    if level>=1:rock(19,19)
    if level>=2:rock(13,10)
    return im

def food(level):
    im,d=art()
    # Low bowl: visible ellipse, ceramic lip, shaded curved underside.
    poly(d,[(5,22),(8,18),(30,18),(34,22),(31,29),(27,32),(12,32),(8,29)],2)
    poly(d,[(7,23),(32,23),(30,28),(27,30),(12,30),(9,28)],4)
    poly(d,[(8,23),(28,23),(26,28),(12,28),(10,27)],6)
    line(d,[(12,29),(26,29)],5)
    poly(d,[(6,22),(9,19),(29,19),(33,22),(29,25),(10,25)],7)
    poly(d,[(9,21),(12,20),(27,20),(30,22),(27,24),(12,24),(9,23)],17)
    line(d,[(11,21),(27,21)],18)
    if level>=1:
        poly(d,[(11,20),(12,17),(16,16),(19,18),(19,22),(13,22)],16)
        poly(d,[(12,18),(15,17),(18,19),(17,21),(13,20)],19)
        line(d,[(14,18),(16,19)],21)
        poly(d,[(20,20),(22,17),(26,18),(28,21),(26,23),(21,22)],8)
        line(d,[(22,19),(25,19),(26,20)],22,2)
    if level==2:
        poly(d,[(16,17),(17,14),(20,13),(23,15),(23,18),(20,20)],2)
        poly(d,[(17,16),(19,14),(22,15),(22,17),(20,19),(18,18)],18)
        line(d,[(18,15),(20,14),(21,15)],21)
    line(d,[(11,22),(13,21),(15,22)],24)
    rect(d,(12,21,13,21),25)
    line(d,[(25,22),(27,21),(29,22)],24)
    rect(d,(27,21,28,21),25)
    return im

def water(level):
    im,d=art()
    # Iron bail behind the bucket, wooden staves in front. Water is inside the rim.
    line(d,[(9,21),(9,8),(12,5),(27,5),(30,8),(30,21)],2,3)
    line(d,[(9,17),(9,8),(12,5),(27,5),(30,8),(30,17)],5)
    line(d,[(12,5),(26,5)],6)
    rect(d,(16,4,23,6),16);line(d,[(17,4),(22,4)],18)
    poly(d,[(7,17),(11,14),(28,14),(32,17),(29,33),(25,36),(14,36),(10,33)],2)
    poly(d,[(9,19),(30,19),(28,32),(25,34),(14,34),(12,32)],17)
    poly(d,[(10,20),(18,21),(18,33),(14,32),(12,30)],18)
    poly(d,[(25,21),(30,19),(28,32),(25,34)],16)
    for x in [14,20,25]:line(d,[(x,22),(x if x==20 else x+1,32)],16)
    line(d,[(12,23),(13,29)],19)
    poly(d,[(8,17),(11,15),(28,15),(31,17),(29,21),(12,22),(9,20)],19)
    poly(d,[(10,17),(13,16),(27,16),(29,17),(28,20),(13,21),(11,19)],16)
    top=[19,18,17][level]
    poly(d,[(12,top),(16,top-1),(25,top-1),(28,top),(27,20),(14,20)],28)
    poly(d,[(13,top),(18,top-1),(25,top),(27,top),(25,19),(15,19)],26)
    line(d,[(15,top),(20,top)],27)
    if level==2:line(d,[(16,17),(19,17)],6)
    line(d,[(10,21),(14,23),(26,23),(30,21)],3,2)
    line(d,[(11,21),(15,22),(26,22),(29,21)],5)
    line(d,[(12,31),(15,33),(25,33),(28,31)],3,2)
    line(d,[(13,31),(16,32),(25,32),(27,31)],5)
    for p in [(12,22),(27,22),(15,33),(25,33)]:d.point(p,fill=PAL[6])
    return im

atlas=Image.new('RGBA',(120,160));names=['wood','ore','food','water']
for row,draw in enumerate([wood,ore,food,water]):
    for level in range(3):
        im=draw(level);atlas.paste(im,(level*40,row*40))
        im.save(OUT/f'{names[row]}-{level}.png')
atlas.save(OUT/'carried-goods.png')
used={p[:3] for p in atlas.get_flattened_data() if p[3]}
assert used<=set(PAL)
(OUT/'art-direction.json').write_text(json.dumps(dict(palette='Assets/Art/Characters/Aseprite/shared/Palettes/base32.png',canvas=[40,40],atlas=[120,160],light='upper-left',outlinePixels=1,antialias=False,quantityVariants=3,colorsUsed=len(used)),indent=2),encoding='utf-8')
preview=Image.new('RGB',(640,720),(63,59,60));font=ImageFont.truetype('C:/Windows/Fonts/malgun.ttf',18)
for row,name in enumerate(['목재','광석','음식','물통']):
    ImageDraw.Draw(preview).text((10,row*180+6),name,font=font,fill=PAL[7])
    for level in range(3):
        sprite=atlas.crop((level*40,row*40,level*40+40,row*40+40)).resize((160,160),Image.Resampling.NEAREST)
        preview.paste(sprite,(90+level*180,row*180+15),sprite)
qa=ROOT/'Artifacts/QA/Runs/2026-12/CarriedGoods';qa.mkdir(parents=True,exist_ok=True)
preview.save(qa/'sprite-sheet.png')
print(f'12 sprites; {len(used)} colors, all from character base32')
