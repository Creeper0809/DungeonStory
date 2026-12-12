"""Native 64 px/cell grain art, base32 palette, binary alpha, upper-left light.
Run from any directory. All shapes are authored integer pixel clusters.
"""
from pathlib import Path
from PIL import Image, ImageDraw
import json
ROOT=Path(__file__).resolve().parents[2]
PAL=list(Image.open(ROOT/'Assets/Art/Characters/Aseprite/shared/Palettes/base32.png').convert('RGB').get_flattened_data())
OUT=ROOT/'Assets/Art/Plants/Crops'
OUT.mkdir(parents=True,exist_ok=True)
W,H=64,80

def grain(stage):
 im=Image.new('RGBA',(W,H));d=ImageDraw.Draw(im)
 def line(points,c,w=1):d.line(points,fill=PAL[c],width=w)
 def poly(points,c):d.polygon(points,fill=PAL[c])
 # Roots emerge from one small soil contact, no floating glyph.
 poly([(24,76),(28,74),(36,74),(41,76),(38,78),(26,78)],16)
 line([(28,75),(35,75)],17)
 if stage==0:
  for x,y,side in [(28,63,-1),(35,58,1),(40,67,1)]:
   line([(32,76),(x,70),(x,y+5)],3,3)
   line([(32,75),(x,70),(x,y+4)],24,2)
   poly([(x,y+7),(x+side*8,y+2),(x+side*10,y),(x+side*4,y),(x,y+3)],24)
   line([(x+side*2,y+3),(x+side*7,y+1)],25)
   poly([(x,y+5),(x-side*6,y+2),(x-side*9,y-2),(x-side*3,y-1),(x,y+1)],24)
   line([(x-side*2,y+1),(x-side*6,y-1)],25)
  return im
 ripe=stage==3
 stem=19 if ripe else 24
 lit=21 if ripe else 25
 heads=[(18,28,-1),(33,13,0),(47,24,1)] if stage>1 else [(23,39,-1),(33,29,0),(42,40,1)]
 for x,y,lean in heads:
  line([(32,76),(x,58),(x-lean*2,y+17)],16 if ripe else 3,3)
  line([(31,75),(x-1,58),(x-lean*2-1,y+17)],stem,2)
  # Two asymmetrical spear leaves; highlights follow their upper face only.
  for y0,side,length in [(61,-1,14),(52,1,12)]:
   sx=x if y0==61 else x-lean
   poly([(sx,y0+4),(sx+side*(length-4),y0-1),(sx+side*length,y0-9),(sx+side*(length-5),y0-7),(sx+side*3,y0-3)],16 if ripe else 3)
   poly([(sx,y0+2),(sx+side*(length-5),y0-2),(sx+side*(length-1),y0-8),(sx+side*4,y0-4)],stem)
   line([(sx+side*3,y0-3),(sx+side*(length-5),y0-6)],lit)
  if stage==1:
   poly([(x,y+21),(x-4,y+9),(x-1,y),(x+2,y+8),(x+1,y+20)],3)
   poly([(x,y+19),(x-2,y+9),(x-1,y+3),(x+1,y+10)],24)
   line([(x-1,y+5),(x-1,y+13)],25)
   continue
  # Paired overlapping grains around a bent rachis. Distinct kernels, tapered tip.
  line([(x-lean*2,y+22),(x,y+4),(x+lean,y)],16 if ripe else 24,2)
  for row in range(5):
   yy=y+4+row*4; xx=x-round(lean*row/3)
   for side in [-1,1]:
    bright=21 if ripe or row<2 else 25
    mid=19 if ripe or row<2 else 24
    shadow=18 if ripe else 24
    poly([(xx,yy+4),(xx+side*5,yy+2),(xx+side*5,yy-1),(xx+side*3,yy-3),(xx,yy)],16 if ripe else 3)
    poly([(xx+side,yy+2),(xx+side*4,yy+1),(xx+side*4,yy-1),(xx+side*3,yy-2),(xx+side,yy)],mid)
    line([(xx+side*2,yy),(xx+side*3,yy-1)],bright)
    line([(xx+side*2,yy+2),(xx+side*4,yy+1)],shadow)
    if row<4:line([(xx+side*5,yy-1),(xx+side*8,yy-6)],19 if ripe else 25)
  line([(x+lean,y-5),(x+lean,y)],21 if ripe else 25)
 return im

images=[grain(i) for i in range(4)]
atlas=Image.new('RGBA',(W*4,H))
for i,im in enumerate(images):atlas.paste(im,(i*W,0))
atlas.save(OUT/'grain-stages.png')
colors=set(atlas.get_flattened_data());allowed={tuple(c)+(255,) for c in PAL}|{(0,0,0,0)}
assert colors<=allowed,colors-allowed
assert {c[3] for c in colors}=={0,255}
(OUT/'grain-stages.json').write_text(json.dumps({'pixelsPerCell':64,'canvas':[64,80],'pivotPixels':[32,4],'stages':['sprout','growing','ripening','ripe'],'palette':'Assets/Art/Characters/Aseprite/shared/Palettes/base32.png','opaqueColors':len(colors)-1},indent=2)+'\n')
preview=Image.new('RGBA',atlas.size,(63,59,60,255));preview.alpha_composite(atlas)
qa=ROOT/'Artifacts/QA/Runs/2026-12/CropStageArt';qa.mkdir(parents=True,exist_ok=True)
preview.convert('RGB').resize((W*4*4,H*4),Image.Resampling.NEAREST).save(qa/'grain-stages-preview.png')
print('PASS palette subset, binary alpha, 4 native 64x80 stages')
