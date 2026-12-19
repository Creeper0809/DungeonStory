"""Original native-pixel surface props. 64 px/cell, upper-left light, base32 palette.

Run from any directory. Geometry is drawn at final size; no enlarged source art.
The atlas uses transparent gutters and bottom-origin Unity slicing coordinates.
"""
from pathlib import Path
import json
import math
import random
from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / 'Assets/Art/Environment/SurfaceLife'
P = dict(edge='#3f3b3c', dark='#341c1a', woodshade='#55291b', wood='#7c492e',
         woodlight='#ae6b42', gold='#e3ad60', cream='#f7d789', leafshade='#406942',
         leaf='#8fc26c', rock='#796c6d', rocklight='#a6a3a4', silver='#cdd1d2',
         red='#bf5a4e', redshade='#762b24', blue='#609dcc', teal='#567d95')


def canvas(w, h): return Image.new('RGBA', (w, h))
def poly(im, points, c): ImageDraw.Draw(im).polygon(points, fill=P.get(c, c))
def line(im, points, c, w=1): ImageDraw.Draw(im).line(points, fill=P.get(c, c), width=w)
def oval(im, box, c): ImageDraw.Draw(im).ellipse(box, fill=P.get(c, c))


def branch(im, pts, w):
    line(im, pts, 'dark', w+4)
    line(im, [(x-1,y-1) for x,y in pts], 'woodshade', w)
    line(im, [(x-w//5,y-2) for x,y in pts], 'wood', max(2,w//2))
    line(im, [(x-w//3,y-2) for x,y in pts], 'woodlight', max(1,w//9))


def lobe(im, x, y, w, h, rng, lit=True):
    """Notched, overlapping foliage volumes with quiet shade and small leaf clusters."""
    rim=[(0,48),(5,39),(4,30),(14,25),(18,14),(29,17),(36,7),(47,8),
         (55,0),(65,9),(75,7),(80,20),(91,23),(90,36),(100,46),
         (94,59),(97,68),(86,76),(83,87),(69,86),(60,96),(48,91),
         (37,100),(27,91),(17,91),(14,79),(4,73),(8,61)]
    shape=[(x+u*w//100,y+v*h//100) for u,v in rim]
    mask=Image.new('L',im.size);ImageDraw.Draw(mask).polygon(shape,fill=255)
    im.paste(P['edge'],(0,0),mask.filter(ImageFilter.MaxFilter(3)))
    im.paste(P['leafshade'],(0,0),mask)
    ink=canvas(*im.size)
    # Large connected sunward planes establish volume before the fine clusters.
    if lit:
        poly(ink,[(x+w//10,y+h//3),(x+w//4,y+h//8),(x+w//2,y+3),
                  (x+w*3//4,y+h//7),(x+w*4//5,y+h//3),
                  (x+w*2//3,y+h//3+6),(x+w*3//5,y+h//2),
                  (x+w*2//5,y+h//2-5),(x+w//3,y+h*2//3),
                  (x+w//8,y+h*3//5)],'leaf')
    # Broad shadow pockets precede irregular leaf shelves. No uniform stippling.
    for i in range(max(10,w*h//230)):
        xx=x+rng.randrange(max(1,w-14)); yy=y+rng.randrange(max(1,h-8))
        cw=rng.randint(9,21);ch=rng.randint(4,8)
        v=(yy-y)/h
        col='leaf' if v < .67 and lit else 'edge'
        if v<.43 and rng.random()<.45:col='leafshade'
        if .45<v<.72 and rng.random()<.6: continue
        poly(ink,[(xx,yy+3),(xx+3,yy+3),(xx+5,yy),(xx+cw-4,yy+1),
                  (xx+cw,yy+4),(xx+cw-3,yy+ch),(xx+7,yy+ch-1),
                  (xx+4,yy+ch+2),(xx+2,yy+ch-1)],col)
        if col=='leaf' and v<.42 and rng.random()<.4:
            line(ink,[(xx+5,yy+1),(xx+cw-5,yy+2)],'cream' if rng.random()<.08 else 'leaf',2)
    ink.putalpha(Image.composite(ink.getchannel('A'),Image.new('L',im.size),mask))
    im.alpha_composite(ink)


def grass(im,x,y,rng,n=6):
    for i in range(n):
        dx=rng.randint(-12,12);dy=rng.randint(4,14)
        line(im,[(x+rng.randint(-5,5),y),(x+dx,y-dy)],'leafshade',2)
        line(im,[(x+dx//2,y-dy//2),(x+dx,y-dy)],'leaf')


def stone(im,x,y,w,h,rng):
    pts=[(x,y+h-6),(x+3,y+h//3),(x+w//4,y),(x+w*3//4,y+2),
         (x+w-3,y+h//3),(x+w,y+h-9),(x+w-9,y+h),(x+9,y+h)]
    poly(im,pts,'edge')
    poly(im,[(x+4,y+h//3),(x+w//4,y+3),(x+w*3//4-2,y+5),
             (x+w-8,y+h//3+2),(x+w*2//3,y+h//2),(x+10,y+h//2)],'rocklight')
    poly(im,[(x+5,y+h//3+3),(x+11,y+h//2+3),(x+w*2//3,y+h//2+2),
             (x+w-9,y+h-8),(x+9,y+h-4)],'rock')
    line(im,[(x+w//4+1,y+4),(x+w//2,y+4)],'silver',2)
    line(im,[(x+w//2,y+h//2),(x+w//2-4,y+h*3//4),(x+w//2+3,y+h-5)],'edge',2)
    for i in range(max(2,w*h//180) if w>=20 and h>=18 else 0):
        xx=rng.randint(x+9,x+w-10); yy=rng.randint(y+h//2+3,y+h-5)
        line(im,[(xx,yy),(xx+rng.randint(2,5),yy-1)],rng.choice(['edge','rocklight']))


def oak():
    im=canvas(430,600);r=random.Random(915)
    # Old twisted trunk, open fork, buttress roots and exposed knots.
    poly(im,[(122,598),(145,580),(167,559),(178,493),(173,433),(156,381),
             (120,345),(116,327),(140,337),(180,371),(198,404),(207,342),
             (200,286),(215,244),(234,246),(226,302),(236,363),(229,432),
             (244,485),(250,548),(269,576),(302,599)],'dark')
    poly(im,[(137,594),(175,558),(187,487),(180,425),(166,380),(130,342),
             (182,383),(206,429),(217,355),(209,290),(223,251),(220,307),
             (228,368),(221,437),(236,491),(240,554),(282,594)],'woodshade')
    poly(im,[(146,590),(181,551),(193,486),(186,426),(172,382),(190,402),
             (213,449),(211,494),(204,549),(215,581),(198,593)],'wood')
    for pts,w in [([(191,420),(130,336),(59,298)],23),
                  ([(218,386),(282,303),(364,263)],24),
                  ([(212,344),(176,250),(131,192)],18),
                  ([(223,303),(275,207),(317,156)],18)]:branch(im,pts,w)
    for xx,yy in [(188,450),(195,493),(184,532),(223,458),(231,520),(215,562)]:
        line(im,[(xx,yy),(xx-3,yy+14),(xx,yy+24)],'woodlight',2)
        line(im,[(xx+7,yy+5),(xx+5,yy+17),(xx+8,yy+29)],'dark',3)
    oval(im,(200,471,220,500),'dark');line(im,[(202,478),(208,473),(216,479)],'woodlight',2)
    for pts in [[(151,589),(180,568),(192,541)],[(224,552),(239,578),(267,592)],
                [(196,562),(184,589),(173,597)]]:line(im,pts,'woodlight',3)
    # Shape is wide and asymmetric, with distinct lit upper crowns and hanging boughs.
    for args in [(22,176,164,145),(216,145,192,167),(93,50,183,160),
                 (196,8,151,147),(293,105,124,127),(4,266,163,129),
                 (113,194,187,167),(236,284,171,127),(83,320,182,103),
                 (67,121,162,130),(225,210,166,132)]:lobe(im,*args,r)
    grass(im,163,593,r);grass(im,264,598,r)
    return im


def pine():
    im=canvas(322,550);r=random.Random(71);cx=161
    branch(im,[(161,549),(157,471),(164,341),(160,163)],25)
    branch(im,[(160,180),(163,35)],7)
    for dx in [-29,26]:branch(im,[(cx,525),(cx+dx,548)],8)
    # Uneven branch whorls; narrow taper and sagging needle fingers.
    for i in range(12):
        top=5+i*34;rad=12+i*12;bottom=top+71+(i//3)*4;xx=cx+r.randint(-6,6)
        poly(im,[(xx,top),(xx-rad//3,top+27),(xx-rad//2,top+37),
                 (xx-rad+6,bottom-14),(xx-rad,bottom-5),(xx-rad+14,bottom-10),
                 (xx-rad+10,bottom),(xx-rad//2,bottom-11),(xx-7,bottom-5),
                 (xx+10,bottom-13),(xx+rad-12,bottom),(xx+rad-17,bottom-12),
                 (xx+rad,bottom-6),(xx+rad//2,top+39)],'edge')
        poly(im,[(xx,top+5),(xx-rad+13,bottom-16),(xx-rad//2,bottom-22),
                 (xx+2,bottom-17),(xx+rad-10,bottom-13),(xx+rad//2-3,top+40)],'leafshade')
        poly(im,[(xx-1,top+10),(xx-rad//3,top+35),(xx-rad+17,bottom-19),
                 (xx-rad//2,bottom-26),(xx-7,bottom-24),(xx+rad//3,top+47)],'leafshade')
        for j in range(6):
            yy=top+19+j*8;rr=max(3,int(rad*(j+1)/7))
            for side in [-1,1]:
                # Needle fingers break the long geometric diagonals into natural shelves.
                for bx in range(3,max(4,rr),9):
                    by=yy+bx*10//max(1,rr)+r.randint(-2,2)
                    length=r.randint(9,17);sx=xx+side*bx
                    col='leaf' if side<0 and r.random()<.65 else 'leafshade'
                    poly(im,[(sx,by-3),(sx+side*length,by+3),
                             (sx+side*(length-3),by+4),(sx+side*(length+2),by+7),
                             (sx+side*3,by+4),(sx-side*3,by+2)],col)
    grass(im,133,549,r);grass(im,190,549,r)
    return im


def fallen_log():
    im=canvas(128,62);r=random.Random(4)
    branch(im,[(20,47),(104,28)],27)
    branch(im,[(72,34),(75,16),(90,8)],8)
    oval(im,(5,32,36,60),'dark');oval(im,(8,34,33,57),'gold')
    oval(im,(12,37,29,54),'woodlight');oval(im,(16,40,25,52),'gold')
    line(im,[(20,43),(18,46),(21,49)],'woodshade',2)
    for xx in range(42,112,13):line(im,[(xx,36),(xx+5,32),(xx+10,33)],'dark',2)
    for args in [(38,23,29,16),(87,17,30,16)]:lobe(im,*args,r)
    grass(im,103,57,r);return im


def boulder():
    im=canvas(110,95);r=random.Random(33);stone(im,11,5,91,86,r)
    lobe(im,5,63,43,27,r);lobe(im,63,9,29,17,r)
    grass(im,91,94,r);return im


def fishing():
    im=canvas(100,48);d=ImageDraw.Draw(im)
    for box,start,end,col in [((5,26,92,46),9,163,'teal'),((17,30,82,42),10,170,'blue'),
                              ((25,31,69,39),185,345,'silver')]:
        d.arc(box,start,end,fill=P[col],width=2)
    # Silver trout turning over the surface, tail and dorsal fin readable at 1:1.
    poly(im,[(41,22),(35,22),(32,14),(42,16),(48,8),(59,6),(69,11),
             (71,17),(63,22),(53,23),(48,29)],'teal')
    poly(im,[(43,17),(49,10),(58,8),(66,11),(67,15),(58,18),(49,19)],'silver')
    line(im,[(46,13),(54,10),(61,10)],'cream',2)
    poly(im,[(51,9),(54,2),(60,6)],'blue');line(im,[(64,13),(65,13)],'dark',2)
    for pts in [[(29,29),(24,19),(20,17)],[(73,30),(78,22),(82,22)],
                [(39,34),(35,29)],[(67,32),(70,27)]]:line(im,pts,'blue',2)
    for x,y in [(17,13),(82,17),(27,9)]:oval(im,(x,y,x+2,y+3),'silver')
    return im


def ruins():
    im=canvas(210,192);r=random.Random(117)
    # Each voussoir is a separate chipped stone; the portal remains transparent.
    for x,y,w,h in [(34,132,37,40),(39,98,33,37),(43,65,33,35),
                     (52,38,37,32),(77,18,38,31),(108,15,38,30),
                     (137,33,35,34),(150,63,33,38),(154,99,34,37),
                     (157,132,37,44)]:stone(im,x,y,w,h,r)
    stone(im,17,170,47,17,r);stone(im,138,174,57,17,r)
    stone(im,74,173,26,15,r)
    for args in [(27,134,33,20),(148,69,38,23),(67,15,44,18),(141,163,53,24)]:lobe(im,*args,r)
    for pts in [[(65,40),(60,71),(65,91),(59,116)],[(163,91),(168,119),(161,143)]]:
        line(im,pts,'leafshade',3)
        for x,y in pts:poly(im,[(x,y),(x-7,y+2),(x-8,y+7),(x-2,y+6)],'leaf')
    # Small half-buried chest fragment beneath arch, restrained gold clue.
    poly(im,[(92,145),(125,141),(139,151),(137,180),(95,183)],'dark')
    poly(im,[(95,148),(124,145),(134,152),(133,177),(98,179)],'wood')
    poly(im,[(96,148),(124,145),(134,152),(98,156)],'woodlight')
    line(im,[(104,147),(108,179)],'gold',3);line(im,[(124,146),(127,177)],'gold',3)
    line(im,[(97,158),(134,154)],'dark',2);poly(im,[(116,155),(122,155),(122,163),(116,164)],'gold')
    grass(im,37,191,r);grass(im,176,191,r);return im


def camp():
    im=canvas(158,100);r=random.Random(87)
    line(im,[(14,94),(43,14),(124,84)],'woodshade',3)
    poly(im,[(42,13),(108,20),(144,81),(91,86),(80,72),(72,84),(43,33),(20,85)],'edge')
    poly(im,[(43,17),(104,24),(136,77),(95,81),(82,67),(75,77),(52,31)],'teal')
    poly(im,[(43,17),(56,28),(75,77),(62,76),(42,35),(24,80)],'rocklight')
    line(im,[(55,29),(100,30),(123,69)],'blue',2)
    poly(im,[(84,35),(97,48),(90,49),(95,60),(82,51),(87,47)],'edge')
    line(im,[(13,94),(27,94)],'woodlight',3)
    for x,y,w,h in [(63,86,15,8),(82,88,16,8),(77,79,12,8)]:stone(im,x,y,w+8,h+3,r)
    line(im,[(72,91),(91,85)],'dark',4);line(im,[(74,84),(88,93)],'woodshade',3)
    oval(im,(111,80,135,97),'dark');oval(im,(114,81,132,94),'woodlight')
    line(im,[(120,82),(119,89),(126,91)],'gold',2)
    grass(im,29,99,r);grass(im,140,98,r);return im


def berries():
    im=canvas(88,68);r=random.Random(71)
    branch(im,[(44,67),(44,38)],7)
    for args in [(3,29,43,32),(41,26,43,36),(21,6,50,41)]:lobe(im,*args,r)
    for x,y in [(17,40),(30,22),(40,35),(59,26),(66,44),(46,50),(24,53)]:
        oval(im,(x-1,y-1,x+6,y+7),'redshade');oval(im,(x,y,x+4,y+4),'red')
        line(im,[(x+1,y),(x+2,y)],'#efaf9e')
    return im


def herb():
    im=canvas(60,52)
    for dx,dy in [(-23,-13),(-16,-29),(-4,-37),(13,-29),(23,-17)]:
        x,y=30+dx,49+dy
        poly(im,[(30,51),(x-4,y+8),(x,y),(x+6,y+5),(x+5,y+12)],'teal')
        line(im,[(30,49),(x+1,y+5)],'blue',2)
    for x,y in [(19,13),(36,5),(45,19)]:
        line(im,[(30,50),(x,y)],'leafshade',2)
        for dx,dy in [(-4,0),(0,-3),(4,0),(0,4)]:oval(im,(x+dx-2,y+dy-2,x+dx+2,y+dy+2),'gold')
        oval(im,(x-1,y-1,x+1,y+1),'cream')
    return im


def hive():
    im=canvas(76,80)
    branch(im,[(27,78),(31,51),(26,25),(32,3)],12)
    branch(im,[(28,31),(51,22),(66,28)],8)
    oval(im,(38,26,66,66),'dark');oval(im,(39,27,64,63),'woodlight')
    for yy,xx,ww in [(30,44,16),(37,40,24),(45,39,26),(53,41,22),(60,46,12)]:
        line(im,[(xx,yy),(xx+ww,yy)],'gold',3)
        line(im,[(xx+ww-4,yy+2),(xx+ww,yy+2)],'wood',2)
    oval(im,(50,48,58,55),'dark')
    grass(im,21,79,random.Random(3));return im


def hollow():
    im=canvas(108,64);r=random.Random(42)
    poly(im,[(4,59),(8,43),(24,20),(43,11),(70,17),(90,34),(103,60)],'woodshade')
    poly(im,[(8,53),(22,27),(44,15),(68,20),(80,33),(57,30),(33,38),(24,55)],'wood')
    oval(im,(35,31,75,61),'dark');oval(im,(40,34,72,61),'#1d0b0b')
    lobe(im,15,9,53,22,r);lobe(im,73,32,30,22,r)
    grass(im,22,63,r);grass(im,88,63,r);return im


def reed():
    im=canvas(72,76)
    for x,y in [(18,20),(31,3),(45,12),(56,26)]:
        line(im,[(34,75),(x,45),(x,y)],'leafshade',3)
        line(im,[(34,74),(x+1,44),(x+1,y)],'leaf')
        line(im,[(x,62),(x-10,46),(x-13,35)],'leaf',2)
        line(im,[(x,65),(x+10,46),(x+11,40)],'leaf',2)
        line(im,[(x,y+3),(x,y+16)],'woodshade',6)
        line(im,[(x-1,y+3),(x-1,y+14)],'woodlight',2)
    return im


def mushroom():
    im=canvas(60,45);r=random.Random(62)
    for x,y,w,h in [(10,22,20,12),(28,6,28,18)]:
        poly(im,[(x+w//2-3,y+h),(x+w//2+3,y+h),(x+w//2+5,42),(x+w//2-5,42)],'rocklight')
        line(im,[(x+w//2-2,y+h),(x+w//2-2,40)],'cream',2)
        poly(im,[(x,y+h),(x+2,y+7),(x+w//3,y),(x+w*2//3,y+1),(x+w-2,y+8),(x+w,y+h)],'redshade')
        poly(im,[(x+2,y+h-3),(x+4,y+7),(x+w//3,y+2),(x+w*2//3,y+3),(x+w-4,y+8)],'red')
        for dx,dy in [(7,7),(15,5)]:line(im,[(x+dx,y+dy),(x+dx+2,y+dy)],'cream',2)
    grass(im,23,44,r,4);return im


def main():
    images={'fallen-log':fallen_log(), 'boulder':boulder(), 'fishing':fishing(),
            'ruins':ruins(), 'old-camp':camp(), 'berry-bush':berries(), 'herb':herb(),
            'hive':hive(), 'hollow':hollow(), 'reed':reed(), 'mushroom':mushroom(),
            'ancient-oak':oak(), 'ancient-pine':pine()}
    atlas=canvas(2048,640);rows=[];x=4
    palette=set(Image.open(ROOT/'Assets/Art/Characters/Aseprite/shared/Palettes/base32.png').convert('RGB').get_flattened_data())
    for name,im in images.items():
        assert set(im.getchannel('A').get_flattened_data()) <= {0,255}, name
        assert all(p[:3] in palette for p in im.get_flattened_data() if p[3]), name
        assert im.getbbox(), name
        atlas.paste(im,(x,640-im.height-4))
        rows.append(dict(name=name,x=x,y=4,width=im.width,height=im.height));x+=im.width+4
    assert x<=2048
    OUT.mkdir(parents=True,exist_ok=True)
    atlas.save(OUT/'surface-life.png')
    (OUT/'surface-life.json').write_text(json.dumps(dict(sprites=rows),indent=2)+'\n',encoding='utf-8')
    print('PASS:',atlas.size,len(images),'sprites; base32; binary alpha; four-pixel gutters')


if __name__=='__main__':main()
