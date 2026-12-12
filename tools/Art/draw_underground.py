"""Original cave artwork, drawn on the existing native 64 px/cell grid.

Shared stone/wood/leaf palette from PixelFacilitiesV3, no filtered transforms.
The atlas contains decoration only; harvestable items keep their own identity.
"""
import json
import random
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / 'Assets/Art/Environment/Underground'
SOURCE = ROOT / 'Art/Environment/Underground'
P = {'deep':'#3f3b3c', 'shadow':'#514e59', 'rock':'#796c6d',
     'edge':'#a6a3a4', 'light':'#cdd1d2', 'wood':'#7c492e',
     'bark':'#55291b', 'root':'#ae6b42', 'moss':'#406942',
     'leaf':'#8fc26c', 'gold':'#e3ad60'}

def canvas(w,h): return Image.new('RGBA',(w,h))
def poly(d,points,c): d.polygon(points,fill=P[c])
def line(d,points,c,width=1): d.line(points,fill=P[c],width=width)

def wall():
    # One continuous 4x2-cell rock drawing: interlocking large fracture planes.
    im=Image.new('RGBA',(256,128),P['deep']); d=ImageDraw.Draw(im)
    forms=[(-18,-16,84,67),(60,-25,99,64),(154,-6,94,54),
           (5,47,74,62),(80,34,95,81),(179,51,91,65),
           (44,100,67,60),(112,107,89,54),(229,103,64,57)]
    for index,(bx,by,w,h) in enumerate(forms):
        rng=random.Random(702+index)
        points=[(0,19),(w//4,2),(w*3//5,0),(w-6,h//5),(w,h//2),
                (w-17,h-8),(w//2,h),(10,h-9)]
        for ox in (-256,0,256):
            for oy in (-128,0,128):
                x=bx+ox;y=by+oy
                poly(d,[(x+a,y+b) for a,b in points],'shadow')
                # Interrupted lit facet, with the broad dark side left intact.
                poly(d,[(x+4,y+20),(x+w//4,y+4),(x+w*3//5,y+2),
                        (x+w-11,y+h//5),(x+w-22,y+h//3),
                        (x+w//2,y+h//3-3),(x+18,y+h//2),(x+7,y+h//2+2)],'rock')
                poly(d,[(x+w-7,y+h//5+3),(x+w-2,y+h//2),
                        (x+w-20,y+h-9),(x+w//2,y+h-4),(x+w*2//3,y+h//2)],'deep')
                if index%3==0:
                    line(d,[(x+13,y+16),(x+23,y+9),(x+30,y+8)],'edge')
                line(d,[(x+18,y+h-17),(x+24,y+h-20),(x+39,y+h-22)],'deep')
                line(d,[(x+21,y+h-18),(x+29,y+h-20)],'rock')
                # Small chipped edges stay clustered on the face, not scattered noise.
                for dx,dy in [(w//2,7),(w//2+12,11),(17,h//2+9)]:
                    line(d,[(x+dx,y+dy),(x+dx+5,y+dy-1),(x+dx+8,y+dy+1)],'shadow')
    # Thin mineral seams follow cracks; no bright ore nuggets implying harvest nodes.
    for points in [[(28,0),(25,12),(31,17),(28,24),(35,31),(34,42)],
                   [(163,63),(157,72),(160,81),(153,87),(155,99)],
                   [(223,109),(217,114),(219,122),(216,127)]]:
        line(d,points,'deep',3);line(d,points,'rock')
    return im

def floor():
    im=canvas(256,28);d=ImageDraw.Draw(im);rng=random.Random(91)
    d.rectangle((0,0,255,23),fill=P['rock'])
    poly(d,[(0,23),(255,23),(255,27),(240,27),(235,25),(217,26),(201,27),
            (180,25),(157,27),(129,26),(111,27),(90,25),(70,27),(50,26),(30,27),(0,26)],'deep')
    line(d,[(0,1),(255,1)],'edge')
    # Perspective cracks run diagonally across the walking plane into the front face.
    for x in [-20,31,87,144,201,259]:
        end=x-15;line(d,[(x,2),(x-3,9),(x-11,15),(end,23),(end,26)],'deep')
        line(d,[(x+2,3),(x-1,9),(x-9,15),(end+2,21)],'edge')
        poly(d,[(end+3,22),(end+24,22),(end+28,24),(end+9,25)],'shadow')
    for x in range(7,250,24):
        y=rng.randint(6,17)
        line(d,[(x,y),(x+8,y),(x+11,y-2)],'shadow')
        line(d,[(x+2,y-1),(x+7,y-1)],'edge')
    return im

def crags(seed):
    im=canvas(56,25);d=ImageDraw.Draw(im);rng=random.Random(seed)
    for x,y,w,h in [(3,24,21,13),(22,24,25,23),(42,24,13,9)]:
        t=rng.randint(-2,2)
        poly(d,[(x,y),(x+2,y-h+6),(x+8,y-h),(x+w-6,y-h+t),(x+w,y-3),(x+w-3,y)],'deep')
        poly(d,[(x+2,y-2),(x+4,y-h+7),(x+9,y-h+2),(x+w-7,y-h+2),(x+w-4,y-5)],'rock')
        poly(d,[(x+4,y-h+7),(x+9,y-h+2),(x+w-7,y-h+2),(x+w-9,y-h+6),(x+10,y-h+8)],'edge')
        poly(d,[(x+w-7,y-h+3),(x+w-4,y-5),(x+9,y-2),(x+14,y-h+10)],'shadow')
        line(d,[(x+8,y-3),(x+15,y-5)],'deep')
    return im

def hanging(seed):
    im=canvas(64,57);d=ImageDraw.Draw(im);rng=random.Random(seed)
    for x,w,h in [(0,23,31),(17,28,56),(42,22,38)]:
        h-=rng.randint(0,8);tip=x+w//2+rng.randint(-3,3)
        poly(d,[(x,0),(x+w-1,0),(x+w-4,13),(tip+3,h-9),(tip,h),(tip-2,h-4),(x+4,16)],'deep')
        poly(d,[(x+2,0),(x+w-4,0),(x+w-6,13),(tip+1,h-8),(tip,h-3),(x+6,15)],'rock')
        poly(d,[(x+5,0),(x+10,0),(x+9,17),(tip,h-5),(tip-3,h-14),(x+5,12)],'edge')
        poly(d,[(x+w-6,0),(x+w-4,0),(x+w-6,13),(tip+1,h-8),(tip+2,15)],'shadow')
        line(d,[(x+12,5),(x+11,12),(x+14,18)],'shadow')
    return im

def roots(seed):
    im=canvas(64,55);d=ImageDraw.Draw(im)
    paths=[[(7,0),(9,9),(22,16),(24,28),(18,39),(19,48)],
           [(34,0),(31,10),(39,21),(37,32),(45,40),(44,54)],
           [(55,0),(49,9),(50,19),(43,26),(46,35)]]
    if seed%2: paths=[[(63-x,y) for x,y in p] for p in paths]
    for p in paths:
        line(d,p,'deep',5);line(d,p,'bark',3)
        line(d,[(x-1,y) for x,y in p[:-1]],'wood')
        x,y=p[2];line(d,[(x,y),(x+8,y+5),(x+12,y+14)],'bark',2)
        line(d,[(x,y),(x-7,y+4),(x-9,y+12)],'wood')
    return im

def moss(seed,wet=False):
    im=canvas(52,16);d=ImageDraw.Draw(im);rng=random.Random(seed)
    for x in range(2,45,8):
        y=rng.randint(6,11)
        poly(d,[(x-2,15),(x,y+2),(x+3,y),(x+7,y),(x+11,y+5),(x+10,15)],'deep')
        poly(d,[(x,13),(x+1,y+2),(x+4,y+1),(x+7,y+2),(x+9,y+5),(x+7,13)],'moss')
        line(d,[(x+2,y+3),(x+5,y+2),(x+7,y+3)],'leaf' if wet else 'rock')
    return im

def shelves():
    # Non-harvestable shelf fungus, distinct from the existing edible cap mushrooms.
    im=canvas(47,28);d=ImageDraw.Draw(im)
    for x,y,w in [(13,22,22),(4,14,24),(24,9,20)]:
        poly(d,[(x,y),(x+3,y-5),(x+10,y-7),(x+w-3,y-4),(x+w,y),(x+w-4,y+3),(x+4,y+3)],'deep')
        poly(d,[(x+1,y),(x+4,y-4),(x+10,y-5),(x+w-4,y-3),(x+w-1,y)],'wood')
        line(d,[(x+2,y),(x+6,y+1),(x+w-6,y+1),(x+w-2,y-1)],'rock')
        line(d,[(x+7,y-3),(x+12,y-4),(x+17,y-2)],'root')
    return im

def main():
    OUT.mkdir(parents=True,exist_ok=True);SOURCE.mkdir(parents=True,exist_ok=True)
    wall_im=wall();floor_im=floor();items=[]
    wall_im.save(SOURCE/'cave-wall.png');floor_im.save(SOURCE/'cave-floor.png')
    for y in range(2):
        for x in range(4):items.append((f'wall-{y*4+x}',wall_im.crop((x*64,y*64,x*64+64,y*64+64))))
    for x in range(4): items.append((f'floor-{x}',floor_im.crop((x*64,0,x*64+64,28))))
    for i in range(3):items.extend([(f'crag-{i}',crags(30+i)),(f'stalactite-{i}',hanging(10+i))])
    for i in range(2):items.extend([(f'root-{i}',roots(i)),(f'moss-{i}',moss(i)),(f'wet-moss-{i}',moss(i+2,True))])
    items.append(('shelf-fungus',shelves()))
    atlas=canvas(512,512);manifest=[];x=y=2;row=0
    for name,im in items:
        if x+im.width+2>512:x=2;y+=row+4;row=0
        atlas.alpha_composite(im,(x,y))
        manifest.append(dict(name=name,x=x,y=512-y-im.height,width=im.width,height=im.height))
        im.save(SOURCE/(name+'.png'));x+=im.width+4;row=max(row,im.height)
    atlas.save(OUT/'underground.png')
    (OUT/'underground.json').write_text(json.dumps({'sprites':manifest},indent=2))
    # Separate review board, never imported as game art.
    board=Image.new('RGBA',(512,256),P['deep'])
    board.alpha_composite(wall_im,(0,0));board.alpha_composite(wall_im,(256,0))
    for i in range(8):board.alpha_composite(hanging(i+10),(i*64,0))
    for i in range(2):board.alpha_composite(floor_im,(i*256,128))
    for i in range(7):board.alpha_composite(crags(i+30),(i*73,104))
    board.alpha_composite(roots(0),(70,0));board.alpha_composite(shelves(),(180,103))
    for i,(name,im) in enumerate(items[12:]):board.alpha_composite(im,((i%7)*70,167+(i//7)*58))
    board.convert('RGB').resize((1536,768),Image.Resampling.NEAREST).save(SOURCE/'review.png')
    colors={p[:3] for p in atlas.get_flattened_data() if p[3]}
    allowed={tuple(bytes.fromhex(v[1:])) for v in P.values()}
    assert colors<=allowed and all(p[3] in (0,255) for p in atlas.get_flattened_data())
    print(json.dumps({'sprites':len(items),'nativePixelsPerCell':64,'colors':len(colors),'offPalette':len(colors-allowed),'partialAlpha':0}))

if __name__=='__main__':main()
