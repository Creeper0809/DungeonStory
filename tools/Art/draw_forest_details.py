"""Native 64 px/cell forest art. Reuses the authored tree palette and leaf clusters."""
from pathlib import Path
import importlib.util
import json
from PIL import Image, ImageDraw, ImageFilter
import random

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location('trees', ROOT/'Art/Environment/TerrainDepth/draw_trees.py')
t = importlib.util.module_from_spec(spec); spec.loader.exec_module(t)
t.P.update(outline='#3f3b3c', leaf='#8fc26c', leaf_lit='#8fc26c', leaf_tip='#e3ad60')
OUT = ROOT/'Assets/Art/Environment/ForestDetails'
OUT.mkdir(parents=True, exist_ok=True)

def foliage(im, groups, seed):
    """Joined branch masses; fixed-size angular leaf clusters, never enlarged puffs."""
    rng=random.Random(seed)
    mask=Image.new('L',im.size); md=ImageDraw.Draw(mask)
    for x,y,w,h in groups:
        rim=[(0,53),(7,41),(6,30),(18,26),(23,14),(38,15),(49,4),
             (61,12),(75,10),(80,24),(92,28),(91,41),(100,51),
             (91,61),(94,75),(79,78),(70,91),(55,88),(42,98),
             (30,87),(18,88),(15,75),(4,70),(8,62)]
        pts=[(x+u*w//100,y+v*h//100) for u,v in rim]
        edge=[]
        for a,b in zip(pts,pts[1:]+pts[:1]):
            length=max(abs(a[0]-b[0]),abs(a[1]-b[1])); steps=max(1,length//5)
            for i in range(steps):
                xx=a[0]+(b[0]-a[0])*i//steps; yy=a[1]+(b[1]-a[1])*i//steps
                edge.append((xx+rng.randint(-2,2),yy+rng.randint(-2,2)))
        md.polygon(edge,fill=255)
    outline=mask.filter(ImageFilter.MaxFilter(5))
    im.paste(t.P['outline'],(0,0),outline)
    im.paste(t.P['leaf_shadow'],(0,0),mask)
    ink=Image.new('RGBA',im.size); d=ImageDraw.Draw(ink)
    # Texture size stays constant even on the larger crown. Highlights cover only
    # upper-left-facing tips; lower/right branches retain broad connected shade.
    for x,y,w,h in groups:
        for i in range(max(4,w*h//390)):
            col=rng.randrange(3,w-4); row=rng.randrange(3,h-4)
            xx=x+col; yy=y+row
            cw=rng.randint(20,35); ch=rng.randint(9,16)
            # Broad quiet shade below each branch, sparse broken planes above it.
            if row/h>.55:
                if rng.random()<.45:
                    d.polygon([(xx,yy+3),(xx+5,yy),(xx+cw,yy+4),
                               (xx+cw-5,yy+ch),(xx+7,yy+ch+2)],fill=t.P['outline'])
                continue
            d.polygon([(xx,yy+3),(xx+4,yy+3),(xx+6,yy),(xx+11,yy+1),
                       (xx+cw-3,yy-1),(xx+cw,yy+2),(xx+cw-4,yy+4),
                       (xx+cw-6,yy+ch),(xx+9,yy+ch-2),(xx+3,yy+ch)],fill=t.P['leaf'])
            # A notched underside, not isolated pixel noise.
            d.polygon([(xx+6,yy+ch),(xx+10,yy+ch-4),(xx+15,yy+ch-3),
                       (xx+cw-4,yy+ch+2)],fill=t.P['leaf_shadow'])
    ink.putalpha(Image.composite(ink.getchannel('A'),Image.new('L',im.size),mask))
    im.alpha_composite(ink)

def elder():
    b=t.canvas(320,448); c=t.canvas(320,448)
    # Uneven fork and root flare share the angular, shaded wood planes of furniture.
    t.poly(b,[(119,447),(126,438),(137,428),(143,380),(145,332),(139,288),
              (117,253),(93,226),(98,214),(132,241),(150,268),(155,217),
              (173,171),(187,151),(195,155),(179,198),(173,249),(174,301),
              (181,343),(177,394),(181,428),(196,442),(204,447)],'outline')
    t.poly(b,[(126,444),(143,427),(151,368),(152,319),(146,280),(121,250),
              (102,225),(137,251),(158,286),(163,219),(180,176),(190,158),
              (173,208),(168,262),(169,309),(175,348),(171,397),(177,432),(194,444)],'bark_shadow')
    t.poly(b,[(132,439),(146,418),(151,362),(151,321),(143,275),(119,246),
              (106,228),(139,256),(159,297),(158,346),(157,398),(151,431)],'bark')
    for pts in [[(155,312),(157,345),(153,361)],[(150,374),(147,406),(141,425)],
                [(159,264),(161,230),(170,204)],[(137,260),(124,245),(115,239)]]:
        t.line(b,pts,'bark_lit',3)
    for pts in [[(163,315),(167,344),(165,370)],[(159,388),(163,414),(159,432)],
                [(150,307),(147,325),(150,340)]]:t.line(b,pts,'bark_dark',3)
    for pts,w in [([(147,283),(100,249),(54,236)],13),
                  ([(165,254),(215,217),(269,195)],13),
                  ([(161,223),(125,167),(96,138)],11),
                  ([(170,184),(208,135),(234,109)],9)]:t.limb(b,pts,w)
    foliage(c,[(42,61,148,88),(132,13,123,104),(179,79,128,93),
               (9,125,133,99),(94,110,153,110),(188,159,120,90),
               (28,204,131,83),(119,203,139,78)],819)
    return b,c

def cedar():
    b=t.canvas(224,480); c=t.canvas(224,480); cx=112
    t.trunk(b,cx,480,30,3)
    for i in range(11):
        top=10+i*32; r=13+i*8; bottom=top+66
        t.poly(c,[(cx,top),(cx-r//2,top+30),(cx-r+6,bottom-17),(cx-r,bottom-8),
                   (cx-r+15,bottom-13),(cx-r+10,bottom-4),(cx-5,bottom-13),
                   (cx+r-12,bottom-5),(cx+r-18,bottom-15),(cx+r,bottom-10),(cx+r//2,top+31)],'leaf_dark')
        t.poly(c,[(cx,top+5),(cx-r+12,bottom-19),(cx-5,bottom-23),(cx+r-10,bottom-17),(cx+r//2-4,top+32)],'leaf_shadow')
        for j in range(4):
            yy=top+15+j*10; rr=max(5,r*(j+2)//5)
            t.line(c,[(cx-rr+3,yy+8),(cx-rr//2,yy+4),(cx-1,yy)],'leaf',3)
            if j%2==0:t.line(c,[(cx-rr+5,yy+7),(cx-rr//2,yy+3)],'leaf_lit')
            t.line(c,[(cx+5,yy+4),(cx+rr-3,yy+10)],'leaf',2)
    return b,c

def fern():
    im=t.canvas(64,40)
    for dx,dy in [(-25,-17),(-18,-29),(-7,-35),(9,-30),(23,-20)]:
        pts=[(32,39),(32+dx//3,35+dy//2),(32+dx,39+dy)]
        t.line(im,pts,'leaf_shadow',3)
        for j in range(1,6):
            x=32+dx*j//6;y=39+dy*j//6
            t.line(im,[(x-5,y-2),(x,y),(x+4,y-5)],'leaf',2)
        t.line(im,pts,'leaf_lit')
    return im

def shrub():
    im=t.canvas(72,49)
    foliage(im,[(3,16,41,29),(31,18,36,26),(17,4,37,34)],24)
    return im

def stones():
    im=t.canvas(64,34);d=ImageDraw.Draw(im)
    for x,y,w,h in [(3,18,25,14),(21,5,37,28)]:
        d.polygon([(x,y+h),(x+1,y+9),(x+9,y),(x+w-8,y+2),(x+w,y+h-5),(x+w-3,y+h)],fill='#3f3b3c')
        d.polygon([(x+3,y+9),(x+10,y+2),(x+w-9,y+4),(x+w-5,y+12),(x+11,y+13)],fill='#796c6d')
        d.polygon([(x+4,y+11),(x+12,y+15),(x+w-5,y+14),(x+w-3,y+h-4),(x+5,y+h-2)],fill='#3f3b3c')
        d.line([(x+8,y+4),(x+12,y+3),(x+w-10,y+5)],fill='#a6a3a4')
        d.polygon([(x+5,y+9),(x+12,y+5),(x+18,y+7),(x+16,y+12),(x+8,y+13)],fill=t.P['leaf_shadow'])
        d.line([(x+8,y+8),(x+12,y+6),(x+16,y+8)],fill=t.P['leaf'])
    return im

def reeds():
    im=t.canvas(64,72)
    for x,y in [(18,24),(30,8),(43,18),(51,31)]:
        t.line(im,[(x-3,71),(x,42),(x,y)],'leaf_shadow',3)
        t.line(im,[(x-2,70),(x+1,43),(x+1,y)],'leaf',1)
        t.line(im,[(x,64),(x-11,46),(x-13,36)],'leaf',2)
        t.line(im,[(x,59),(x+8,44),(x+10,37)],'leaf_lit')
        t.line(im,[(x,y+2),(x,y+14)],'bark_dark',5)
        t.line(im,[(x-1,y+3),(x-1,y+12)],'bark_lit',2)
    return im

images={}
for name,parts in [('elder-oak',elder()),('high-cedar',cedar())]:
    images[name+'-trunk'],images[name+'-crown']=parts
for name,im in [('fern',fern()),('low-shrub',shrub()),('moss-stones',stones()),('bank-reeds',reeds())]:images[name]=im
atlas=Image.new('RGBA',(2048,512)); x=0; rows=[]
palette=set(Image.open(ROOT/'Assets/Art/Characters/Aseprite/shared/Palettes/base32.png').convert('RGB').get_flattened_data())
for name,im in images.items():
    assert set(im.getchannel('A').get_flattened_data()) <= {0,255}
    assert all(p[:3] in palette for p in im.get_flattened_data() if p[3]),name
    atlas.paste(im,(x,512-im.height)); rows.append(dict(name=name,x=x,y=0,width=im.width,height=im.height));x+=im.width+4
assert x<=2048
atlas.save(OUT/'forest-details.png')
(OUT/'forest-details.json').write_text(json.dumps(dict(sprites=rows),indent=2)+'\n')
print('PASS native art, base32 palette, binary alpha:',len(images),'sprites')
