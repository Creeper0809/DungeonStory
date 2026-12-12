"""Native-pixel facility set, sharing the reviewed actor/environment art direction.

No Unity state or assets are changed. Body, inventory and activity are separate PNGs.
"""
from pathlib import Path
import importlib.util
import json
import re
from PIL import Image, ImageDraw, ImageFont

ROOT=Path(__file__).resolve().parent
PROJECT=ROOT.parents[2]
spec=importlib.util.spec_from_file_location('style',ROOT.parent/'PixelFacilitiesV3/draw_facilities.py')
style=importlib.util.module_from_spec(spec);spec.loader.exec_module(style)
P=dict(style.P)
P.update(water='#567d95',water_l='#609dcc',water_s='#2c3d6a',
         fire='#e3ad60',fire_l='#f7d789',fire_s='#ae6b42',red='#994d42',red_l='#bf5a4e',
         arcane='#493359',arcane_m='#846aa9',arcane_l='#db93a9')

def cv(w=192,h=160):return Image.new('RGBA',(w,h))
def col(k):return P.get(k,k)
def rect(im,b,k):ImageDraw.Draw(im).rectangle(b,fill=col(k))
def poly(im,pts,k):ImageDraw.Draw(im).polygon(pts,fill=col(k))
def line(im,pts,k,width=1):ImageDraw.Draw(im).line(pts,fill=col(k),width=width)
def ellipse(im,b,k):ImageDraw.Draw(im).ellipse(b,fill=col(k))
def dot(im,x,y,k):rect(im,(x,y,x,y),k)
def layers(base,contents=None,activity=None,front=None):
    return {'body':base,'contents':contents or cv(*base.size),
            'activity':activity or cv(*base.size),'foreground':front or cv(*base.size)}
def merged(parts,active=True,stocked=True):
    out=cv(*parts['body'].size)
    for k in ('body','contents','activity','foreground'):
        if k=='activity' and not active:continue
        if k=='contents' and not stocked:continue
        out.alpha_composite(parts[k])
    return out
def rivet(im,x,y):
    rect(im,(x,y,x+3,y+3),'edge');dot(im,x+1,y+1,'silver');dot(im,x+2,y+2,'stone')
def woodgrain(im,x,y,w,h):
    # Grain follows the board. Clip details to its existing wood colour so contours survive.
    if w<8 or h<8:return
    detail=cv(*im.size)
    if h>w:
        for i,xx in enumerate(range(x+4,x+w-3,7)):
            yy=y+5+(i*7)%max(1,h//3)
            line(detail,[(xx,yy),(xx,yy+7),(xx+1,yy+10),(xx+1,min(y+h-4,yy+h//2))],'wood_s')
            line(detail,[(xx-1,yy+1),(xx-1,min(yy+8,y+h-3))],'wood_l')
    else:
        for i,yy in enumerate(range(y+4,y+h-2,7)):
            xx=x+5+(i*13)%max(1,w//3)
            line(detail,[(xx,yy),(xx+9,yy),(xx+12,yy+1),(min(x+w-4,xx+w//2),yy+1)],'wood_s')
            line(detail,[(xx+2,yy-1),(min(x+w-4,xx+18),yy-1)],'wood_l')
    target=tuple(bytes.fromhex(P['wood'][1:]))
    for yy in range(max(0,y),min(im.height,y+h)):
        for xx in range(max(0,x),min(im.width,x+w)):
            px=detail.getpixel((xx,yy))
            if px[3] and im.getpixel((xx,yy))[:3]==target:im.putpixel((xx,yy),px)
def beam(im,x,y,w,h):
    rect(im,(x,y,x+w-1,y+h-1),'edge');rect(im,(x+1,y+1,x+w-2,y+h-2),'wood')
    line(im,[(x+2,y+1),(x+w-4,y+1)],'wood_l')
    line(im,[(x+2,y+h-2),(x+w-2,y+h-2)],'wood_s')
    woodgrain(im,x+1,y+2,w-2,h-3)
def metal(im,x,y,w,h):
    rect(im,(x,y,x+w-1,y+h-1),'edge');rect(im,(x+1,y+1,x+w-2,y+h-2),'iron_s')
    poly(im,[(x+2,y+2),(x+w-4,y+2),(x+w-4,y+5),(x+4,y+5),(x+4,y+h-4),(x+2,y+h-4)],'stone')
    line(im,[(x+3,y+2),(x+w-5,y+2)],'iron_l')
    if w>26 and h>24:
        poly(im,[(x+w-7,y+7),(x+w-3,y+5),(x+w-3,y+h-3),(x+5,y+h-3),(x+8,y+h-7),(x+w-7,y+h-7)],'deep')
        line(im,[(x+9,y+9),(x+18,y+9),(x+20,y+8)],'stone')
        line(im,[(x+w-21,y+h-12),(x+w-13,y+h-12)],'stone')
    if w>20 and h>18:
        for xx,yy in ((x+4,y+5),(x+w-8,y+5),(x+4,y+h-9),(x+w-8,y+h-9)):rivet(im,xx,yy)
def pipe(im,pts,width=9):
    line(im,pts,'edge',width)
    line(im,pts,'iron_s',max(1,width-2))
    line(im,[(x-1,y-1) for x,y in pts],'stone',max(1,width-5))
    if width>=8:line(im,[(x-2,y-2) for x,y in pts],'iron_l',1)
def valve(im,x,y,r=9):
    ellipse(im,(x-r,y-r,x+r,y+r),'edge');ellipse(im,(x-r+2,y-r+2,x+r-2,y+r-2),'wood_l')
    ellipse(im,(x-r+4,y-r+4,x+r-4,y+r-4),'iron_s')
    line(im,[(x-r+3,y),(x+r-3,y)],'wood');line(im,[(x,y-r+3),(x,y+r-3)],'wood')
    ellipse(im,(x-2,y-2,x+2,y+2),'iron_l')
def gear(im,x,y,r=17):
    for dx,dy in ((-r,0),(r,0),(0,-r),(0,r),(-r+5,-r+5),(r-5,-r+5),(-r+5,r-5),(r-5,r-5)):
        metal(im,x+dx-3,y+dy-3,7,7)
    ellipse(im,(x-r,y-r,x+r,y+r),'edge');ellipse(im,(x-r+3,y-r+3,x+r-3,y+r-3),'stone')
    ellipse(im,(x-r+6,y-r+6,x+r-6,y+r-6),'iron_s')
    for dx,dy in ((-1,0),(1,0),(0,-1),(0,1)):line(im,[(x,y),(x+dx*(r-5),y+dy*(r-5))],'stone',3)
    ellipse(im,(x-5,y-5,x+5,y+5),'edge');ellipse(im,(x-3,y-3,x+3,y+3),'iron_l')
def crate(im,x,y,w=42,h=34):
    poly(im,[(x+4,y),(x+w-5,y),(x+w-1,y+5),(x+w-1,y+h-1),(x,y+h-1),(x,y+5)],'edge')
    rect(im,(x+2,y+6,x+w-3,y+h-3),'wood_s')
    poly(im,[(x+5,y+1),(x+w-6,y+1),(x+w-3,y+4),(x+2,y+4)],'wood_l')
    for xx in range(x+5,x+w-4,10):
        line(im,[(xx,y+7),(xx,y+h-5)],'wood');line(im,[(xx+1,y+9),(xx+1,y+h-8)],'wood_l')
    beam(im,x+2,y+6,w-4,5);beam(im,x+2,y+h-8,w-4,5)
    line(im,[(x+6,y+h-9),(x+w-8,y+11)],'edge',6)
    line(im,[(x+6,y+h-10),(x+w-8,y+10)],'wood',3)
    for xx,yy in ((x+5,y+8),(x+w-8,y+h-6)):dot(im,xx,yy,'gold')
def barrel(im,x,y,w=48,h=68):
    pts=[(x+8,y),(x+w-9,y),(x+w-3,y+8),(x+w-1,y+h//2),(x+w-4,y+h-8),
         (x+w-10,y+h-1),(x+9,y+h-1),(x+3,y+h-8),(x,y+h//2),(x+2,y+9)]
    poly(im,pts,'edge')
    poly(im,[(x+9,y+3),(x+w-10,y+3),(x+w-6,y+11),(x+w-4,y+h//2),
             (x+w-7,y+h-9),(x+w-11,y+h-4),(x+10,y+h-4),(x+6,y+h-10),(x+3,y+h//2),(x+5,y+11)],'wood')
    for xx in range(x+10,x+w-8,9):line(im,[(xx,y+6),(xx-2,y+h//2),(xx,y+h-5)],'wood_s')
    line(im,[(x+9,y+9),(x+6,y+h//2),(x+9,y+h-11)],'wood_l',2)
    for yy in (y+10,y+h-16):
        poly(im,[(x+3,yy),(x+w-4,yy),(x+w-3,yy+5),(x+2,yy+5)],'edge')
        line(im,[(x+4,yy+1),(x+w-5,yy+1)],'iron_l');line(im,[(x+4,yy+3),(x+w-5,yy+3)],'iron_s',2)
        rivet(im,x+9,yy+1)
    ellipse(im,(x+8,y+1,x+w-9,y+7),'wood_s');line(im,[(x+12,y+2),(x+w-14,y+2)],'wood_l')
def fire(im,x,y,w=30,h=34):
    poly(im,[(x,y+h),(x+2,y+h//2),(x+w//4,y+h//2+3),(x+w//3,y+5),
             (x+w//2,y+13),(x+w*2//3,y),(x+w*2//3+3,y+h//2),(x+w-4,y+h//3),
             (x+w,y+h),(x+w//2,y+h+2)],'fire_s')
    poly(im,[(x+5,y+h),(x+w//3,y+h//2),(x+w//2,y+h//2+5),
             (x+w*2//3,y+10),(x+w-6,y+h)],'fire')
    poly(im,[(x+w//3,y+h),(x+w//2,y+h//2+6),(x+w*2//3,y+h)],'fire_l')
def pot(im,x,y,w=30,h=23):
    ellipse(im,(x-5,y+3,x+7,y+12),'edge');ellipse(im,(x+w-7,y+3,x+w+5,y+12),'edge')
    poly(im,[(x,y+2),(x+w,y+2),(x+w-2,y+h-6),(x+w-7,y+h),(x+7,y+h),(x+2,y+h-6)],'edge')
    poly(im,[(x+2,y+4),(x+w-2,y+4),(x+w-4,y+h-7),(x+w-8,y+h-2),(x+8,y+h-2),(x+4,y+h-7)],'wood_l')
    poly(im,[(x+w-8,y+6),(x+w-3,y+5),(x+w-5,y+h-7),(x+w-9,y+h-3),(x+9,y+h-3),(x+7,y+h-5)],'wood')
    line(im,[(x+5,y+6),(x+5,y+h-8)],'gold')
    ellipse(im,(x,y,x+w,y+6),'edge');ellipse(im,(x+3,y+1,x+w-3,y+4),'iron_s')
def basin(im,x,y,w=58,h=24):
    poly(im,[(x,y+5),(x+7,y),(x+w-8,y),(x+w,y+5),(x+w-5,y+h-6),
             (x+w-13,y+h),(x+13,y+h),(x+5,y+h-6)],'edge')
    poly(im,[(x+2,y+6),(x+w-2,y+6),(x+w-7,y+h-7),(x+w-13,y+h-3),
             (x+14,y+h-3),(x+7,y+h-8)],'linen_s')
    poly(im,[(x+4,y+7),(x+w-7,y+7),(x+w-10,y+h-9),(x+15,y+h-6),(x+8,y+h-10)],'linen')
    ellipse(im,(x+3,y+1,x+w-3,y+10),'linen_l');ellipse(im,(x+9,y+3,x+w-9,y+8),'iron_s')
def book(im,x,y,w=30):
    poly(im,[(x,y+3),(x+w//2,y+5),(x+w,y),(x+w,y+15),(x+w//2,y+20),(x,y+16)],'edge')
    poly(im,[(x+2,y+2),(x+w//2,y+4),(x+w-2,y),(x+w-2,y+13),(x+w//2,y+17),(x+2,y+14)],'linen')
    line(im,[(x+w//2,y+5),(x+w//2,y+16)],'linen_s')
    for yy in (6,10):
        line(im,[(x+5,y+yy),(x+w//2-3,y+yy+1)],'stone');line(im,[(x+w//2+3,y+yy),(x+w-5,y+yy-2)],'stone')
def worktop():
    im=cv();t,_=style.table();im.alpha_composite(t,(34,80));return im
def counter_base(w=152,h=69):
    im=cv();x=(192-w)//2;y=160-h
    for xx in (x+5,x+w-14):beam(im,xx,148,9,12)
    rect(im,(x+3,y+10,x+w-4,150),'edge');rect(im,(x+5,y+12,x+w-6,148),'wood_s')
    # Fit complete panels inside both frame posts, including the final panel.
    inner=w-20;count=max(1,round(inner/24));gap=4
    available=inner-gap*(count-1)
    for i in range(count):
        xx=x+10+i*gap+i*available//count
        end=x+10+i*gap+(i+1)*available//count-1
        rect(im,(xx,y+15,end,144),'wood');line(im,[(xx+1,y+16),(end-2,y+16)],'wood_l')
        line(im,[(end-1,y+18),(end-1,142)],'wood_d')
        woodgrain(im,xx+2,y+19,end-xx-4,122-y)
        line(im,[(xx+3,141),(end-3,141)],'wood_s')
    poly(im,[(x+5,y),(x+w-6,y),(x+w-1,y+6),(x+w-2,y+11),(x+1,y+11),(x,y+6)],'edge')
    poly(im,[(x+6,y+1),(x+w-7,y+1),(x+w-4,y+5),(x+3,y+5)],'wood_l')
    line(im,[(x+3,y+6),(x+w-4,y+6)],'gold');rect(im,(x+2,y+8,x+w-3,y+9),'wood')
    return im

def raised_bed_cover(front, kind):
    """A supported chest/shoulder mound. The hanging hem and wooden feet stay fixed."""
    if kind == 'double':
        return double_bed()['occupiedForeground']
    im=front.copy(); dx=4 if kind=='double' else 0
    main='linen' if kind=='medical' else 'cloth'
    shade='stone' if kind=='medical' else 'cloth_s'
    middle='linen_s' if kind=='medical' else 'cloth_s'
    parts,_=style.bed()
    mask=Image.new('L',im.size)
    mask.paste(parts['bed-cover'].getchannel('A'),(13+dx,54))
    # Remove ALL old cloth marks before shading the raised cloth as one surface.
    im.paste((0,0,0,0),(0,0),mask)
    ImageDraw.Draw(mask).rectangle((61+dx,94,86+dx,118),fill=0)
    contour=[(61,119),(60,113),(64,107),(68,100),(74,96),(84,94),
             (91,97),(104,103),(115,105),(127,104),(138,106),(153,110),(162,114),(166,120)]
    ImageDraw.Draw(mask).polygon([(x+dx,y) for x,y in contour],fill=255)
    cloth=Image.new('RGBA',im.size,col(main));cloth.putalpha(mask)
    def shape(points,color):poly(cloth,[(x+dx,y) for x,y in points],color)
    def stroke(points,color,width=1):line(cloth,[(x+dx,y) for x,y in points],color,width)
    # A hanging lower plane, with three continuous, tapered folds. Each crease
    # starts at a support point and runs down into the hem; none float mid-cloth.
    shape([(61,128),(78,131),(96,134),(116,135),(140,133),(164,128),
           (168,141),(158,146),(62,146)],middle)
    shape([(83,102),(88,110),(87,121),(88,130),(95,142),(88,141),
           (82,130),(81,120),(84,111)],middle)
    shape([(85,111),(84,121),(85,131),(92,141),(89,142),(83,132),
           (82,120)],shade)
    stroke([(82,106),(83,112),(81,121),(82,130),(87,138)],main)
    shape([(119,110),(121,114),(119,122),(120,132),(128,141),
           (121,141),(116,132),(115,122)],middle)
    shape([(119,116),(118,123),(119,132),(125,140),(123,142),
           (117,133),(116,123)],shade)
    shape([(156,115),(160,121),(159,131),(164,140),(158,141),
           (154,133),(154,123)],middle)
    stroke([(157,120),(156,127),(157,133),(160,139)],shade)
    # Keep the silhouette and hem continuous, with a uniform one-pixel boundary.
    edge=Image.new('RGBA',(1,1),col(shade)).getpixel((0,0))
    for y in range(1,im.height-1):
        for x in range(1,im.width-1):
            if mask.getpixel((x,y)) and any(not mask.getpixel(q) for q in ((x-1,y),(x+1,y),(x,y-1),(x,y+1))):
                cloth.putpixel((x,y),edge)
    stroke([(63,139),(70,142),(88,142),(114,141),(143,141),(160,140)],shade)
    stroke([(61,118),(60,113),(64,107),(68,100),(74,96)],'stone_s')
    stroke([(63,116),(67,109),(72,102),(78,100),(84,98),(90,101),(102,107)],'linen_l')
    stroke([(104,108),(115,110),(128,108),(138,110),(150,114)],'linen_s')
    if kind=='medical':
        # Paint the insignia after the raised cloth, so its upper stem is not erased.
        rect(cloth,(132,120,146,124),'red')
        rect(cloth,(137,115,141,129),'red')
    cloth.putalpha(mask)
    im.alpha_composite(cloth)
    im.alpha_composite(parts['bed-front'],(13+dx,54))
    return im

def bed_kind(kind):
    if kind == 'double':
        return double_bed()
    base=cv();contents=cv();front=cv()
    parts,b=style.bed()
    if kind!='double':
        if kind=='medical':
            # Neutral linen treatment is an authored material variant, no geometry scaling.
            repl={tuple(bytes.fromhex('8fc26c')):(205,209,210),tuple(bytes.fromhex('406942')):(121,108,109)}
            b=b.copy()
            b.putdata([repl.get(px[:3],px[:3])+(px[3],) for px in b.get_flattened_data()])
        base.alpha_composite(b,(13,54))
        if kind=='medical':
            pipe(base,[(181,155),(181,45),(167,45)],5)
            poly(base,[(162,49),(172,49),(174,54),(173,69),(169,74),(165,72),(162,65)],'edge')
            rect(base,(164,52,171,65),'linen');rect(base,(165,58,170,65),'water')
            line(base,[(168,74),(168,86),(147,97)],'linen_s')
            rect(base,(132,120,146,124),'red');rect(base,(137,115,141,129),'red')
    # Separate the near blanket/frame for a sleeping character to be drawn between them.
    x,y=(17,54) if kind=='double' else (13,54)
    near=style.join(parts['bed-cover'],parts['bed-front'])
    if kind=='medical':
        near.putdata([repl.get(px[:3],px[:3])+(px[3],) for px in near.get_flattened_data()])
        rect(near,(119,66,133,70),'red');rect(near,(124,61,128,75),'red')
    front.alpha_composite(near,(x,y))
    # Rebuild only the near mattress underneath the separate foreground.
    rear=style.join(parts['bed-frame'],parts['bed-linen'])
    if kind=='medical':rear.putdata([repl.get(px[:3],px[:3])+(px[3],) for px in rear.get_flattened_data()])
    for yy in range(near.height):
        for xx in range(near.width):
            if near.getpixel((xx,yy))[3]:base.putpixel((x+xx,y+yy),rear.getpixel((xx,yy)))
    result=layers(base,contents,front=front)
    result['occupiedForeground']=raised_bed_cover(front,kind)
    return result

def double_bed():
    """A side cutaway with one depth vector: far-to-near is (+20, +28)."""
    base=cv(); front=cv(); contents=cv(); head=cv()
    # One rectangular headboard spans the two posts. All depth edges use the
    # same projection as the mattress, rather than a triangular single-bed arch.
    poly(head,[(24,68),(44,96),(49,96),(49,140),(44,143),(24,115)],'edge')
    poly(head,[(26,73),(44,98),(46,99),(46,136),(43,138),(26,114)],'wood_s')
    poly(head,[(29,83),(42,101),(42,129),(29,111)],'wood')
    line(head,[(27,76),(44,100)],'wood_l')
    line(head,[(30,88),(39,101),(39,121)],'wood_d')
    line(head,[(31,90),(40,103)],'wood_m')
    style.turned_post(head,18,58,131,12)
    style.turned_post(base,150,86,131,11)
    beam(base,30,116,130,11)
    # Single mattress: top parallelogram, joined near side and narrow head side.
    poly(base,[(32,93),(152,93),(172,121),(172,135),(52,135),(32,108)],'edge')
    poly(base,[(33,94),(151,94),(171,121),(53,121)],'linen')
    poly(base,[(33,96),(52,122),(52,134),(33,108)],'linen_s')
    # One dark contour pixel around the near face; avoid the previous stacked
    # top/bottom outline bands making this soft mattress look like a wood box.
    poly(base,[(53,122),(171,122),(171,134),(53,134)],'linen_s')
    line(base,[(54,123),(170,123)],'linen_l')
    line(base,[(54,134),(169,134)],'warm_s')
    # Each pillow is drawn on the same mattress plane. No cropped linen from a
    # single bed: the entire exposed sheet below these shapes stays continuous.
    def pillow(x,y):
        outline=[(x+3,y),(x+24,y),(x+28,y+3),(x+35,y+12),
                 (x+34,y+16),(x+30,y+18),(x+8,y+18),(x+3,y+14),(x,y+7)]
        poly(base,outline,'linen_s')
        poly(base,[(x+4,y+2),(x+23,y+2),(x+27,y+5),(x+32,y+12),
                   (x+30,y+15),(x+9,y+15),(x+5,y+12),(x+2,y+7)],'linen')
        poly(base,[(x+6,y+3),(x+21,y+3),(x+26,y+6),(x+29,y+11),
                   (x+12,y+12),(x+7,y+9),(x+4,y+6)],'linen_l')
        line(base,[(x+6,y+5),(x+7,y+8),(x+10,y+9)],'linen_s')
        line(base,[(x+28,y+11),(x+26,y+14),(x+22,y+15)],'linen_s')
    pillow(34,82);pillow(45,101)
    beam(base,45,138,129,14)
    line(base,[(49,142),(167,142)],'wood_d')
    line(base,[(51,146),(165,146)],'wood_m')
    # Both posts and their connecting panel share the foreground layer.
    # Their overlap consistently occludes the mattress, pillows and occupant.
    style.turned_post(head,38,86,159,12)
    # One blanket, one near hem. There is no second folded bed surface inside it.
    def blanket(occupied):
        im=cv()
        top=[(66,94),(151,94),(171,122)]
        poly(im,top+[(171,141),(168,145),(87,145),(84,141),(84,123),(64,99)],'cloth_s')
        poly(im,[(68,96),(150,96),(168,122),(168,139),(87,139),(87,122)],'cloth')
        line(im,[(69,96),(149,96),(165,118)],'cloth_l')
        if occupied:
            # Raise the near shoulder over the continuous far blanket plane.
            # Replacing the far edge with the mound would expose a white wedge.
            poly(im,[(66,101),(72,96),(79,94),(86,96),(94,101),(102,107),(116,111),
                     (139,111),(153,115),(168,124),(167,139),(87,139),(87,122)],'cloth')
            line(im,[(67,100),(72,96),(79,94),(86,96),(94,101),(102,107),(116,111),(139,111),(153,115)],'linen_s')
        # Creases cross the top then taper down the single hanging front plane.
        for x,y in ((86,100),(112,101),(139,104)):
            poly(im,[(x,y),(x+3,y),(x+7,y+8),(x+10,122),(x+8,132),
                     (x+12,141),(x+8,141),(x+5,133),(x+7,122),(x+4,y+9)],'cloth_s')
            line(im,[(x+4,y+2),(x+8,y+10),(x+11,122),(x+9,132)],'cloth_l')
        poly(im,[(87,138),(103,140),(119,139),(137,140),(154,138),(168,138),
                 (168,143),(154,143),(137,144),(119,143),(103,144),(88,143)],'cloth_s')
        for x in (94,112,132,152):line(im,[(x,141),(x+6,141)],'linen_s')
        for x,y in ((124,125),(124,131),(121,128),(127,128)):
            poly(im,[(x,y-1),(x+1,y),(x,y+1),(x-1,y)],'linen_s')
        # A slim turned sheet follows the head edge from far to near.
        poly(im,[(65,96),(68,96),(88,123),(87,131),(85,130),(85,123)],'linen_s')
        line(im,[(66,97),(86,123),(86,128)],'linen_l')
        style.turned_post(im,166,114,159,12)
        im.alpha_composite(head)
        return im
    front=blanket(False)
    result=layers(base,contents,front=front)
    result['occupiedForeground']=blanket(True)
    return result

def dining_table(decorated=False):
    base=worktop();stock=cv()
    if decorated:
        _,runner=style.table();base.alpha_composite(runner,(34,80))
        pot(stock,100,79,18,15)
        for x in (57,136):ellipse(stock,(x,87,x+18,93),'linen');line(stock,[(x+2,88),(x+15,88)],'linen_l')
    return layers(base,stock)
def living(kind):
    b=cv();s=cv();a=cv()
    if kind=='basin':
        for x in (49,132):style.turned_post(b,x,103,159,11)
        beam(b,52,145,88,5);basin(b,40,87,112,29)
        pipe(b,[(115,89),(115,66),(99,66),(99,77)],6);valve(b,126,82,5)
        line(a,[(99,77),(99,91)],'water',2);line(a,[(98,79),(98,89)],'water_l')
    elif kind=='toilet':
        beam(b,54,122,83,38);rect(b,(65,132,126,154),'wood_s')
        poly(b,[(63,104),(132,104),(140,111),(137,125),(58,125),(55,114)],'edge')
        ellipse(b,(57,105,138,126),'wood_l');ellipse(b,(71,109,124,121),'edge')
        rect(b,(110,42,135,106),'edge');rect(b,(112,44,132,103),'wood')
        rect(b,(115,47,129,97),'wood_s');line(b,[(116,48),(128,48)],'wood_l')
        line(b,[(146,63),(146,107)],'iron_s');ellipse(b,(143,104,149,111),'wood_l')
    elif kind=='drinking':
        for x in (54,123):beam(b,x,136,13,24)
        beam(b,49,130,93,10);barrel(b,61,53,66,78)
        pipe(b,[(111,113),(141,113),(141,121)],7);valve(b,133,109,6)
        basin(b,121,145,31,11);line(a,[(141,121),(141,148)],'water',2)
    elif kind=='medicine':
        for x in (57,124):beam(b,x,29,11,131)
        for y in (28,62,104,144):beam(b,56,y,80,9)
        rect(b,(68,114,123,143),'wood_s');beam(b,69,115,53,5)
        for x in (81,109):rivet(b,x,129)
        # Supplies are a separately replaceable layer.
        for x,y in ((73,83),(88,83),(105,83)):
            rect(s,(x,y,x+9,y+17),'edge');rect(s,(x+1,y+3,x+8,y+15),'linen')
            rect(s,(x+2,y+6,x+7,y+9),'red');rect(s,(x+4,y+4,x+5,y+12),'red')
            rect(s,(x,y,x+9,y+2),'wood_l')
    return layers(b,s,a)

def shop(kind):
    b=cv();s=cv();a=cv();f=cv()
    if kind=='shelf':
        for x in (30,151):beam(b,x,26,11,134)
        beam(b,27,21,139,10)
        for y in (57,98,141):
            beam(b,30,y,132,8)
            for x in (39,143):poly(b,[(x,y+8),(x+10,y+8),(x,y+19)],'wood_s')
        for x in (43,68,94):
            rect(s,(x,73,x+16,97),'edge');rect(s,(x+2,76,x+14,95),'linen_s');beam(s,x,72,17,4)
        for x in (44,80,115):crate(s,x,111,30,30)
        for x in (48,82,116):pot(s,x,37,21,19)
    elif kind=='checkout':
        b=counter_base();metal(b,111,68,46,27)
        for x in (118,126,134,142):rect(b,(x,74,x+4,78),'linen_s')
        rect(b,(117,83,150,90),'edge');line(b,[(119,84),(148,84)],'stone')
        ellipse(b,(53,79,73,89),'wood_l');rect(b,(62,76,65,81),'wood_s')
        book(s,78,78,24)
    elif kind in ('buffet','unattended'):
        b=counter_base(168,64)
        for x in (22,159):pipe(b,[(x,97),(x,56)],5)
        beam(b,17,52,149,7)
        for x in (33,77,121):
            basin(b,x,87,35,12)
            ellipse(s,(x+6,90,x+28,96),'wood_l');line(s,[(x+9,91),(x+20,91)],'gold')
        if kind=='unattended':
            for x in (37,81,125):
                ellipse(f,(x,79,x+27,92),'iron_s');line(f,[(x+6,81),(x+18,81)],'iron_l');rect(f,(x+12,76,x+15,79),'wood')
    elif kind=='kitchen':
        b=counter_base(168,64)
        # A stove and prep surface form one working counter.
        metal(b,20,106,63,44);rect(b,(29,116,74,140),'edge')
        fire(a,34,119,32,20)
        for x in range(31,73,8):line(f,[(x,116),(x,140)],'iron_s',2)
        pot(b,36,72,34,25)
        # Board rests on the counter; knife and ingredients share its top plane.
        poly(b,[(96,88),(155,88),(161,94),(159,98),(93,98),(91,94)],'edge')
        poly(b,[(97,89),(154,89),(158,93),(94,93)],'wood_l')
        rect(b,(94,94,158,96),'wood');line(b,[(96,94),(156,94)],'gold')
        line(b,[(102,91),(119,91)],'wood_s')
        # Connected handle, bolster and broad blade, lying flat rather than raised.
        poly(b,[(99,89),(110,89),(114,90),(134,90),(132,93),(112,93),(108,92),(99,92)],'edge')
        rect(b,(100,90,109,91),'wood_s');dot(b,102,90,'gold')
        rect(b,(111,90,113,92),'iron_l')
        poly(b,[(114,91),(132,91),(130,92),(114,92)],'silver')
        # A short cucumber and separate cut slices are replaceable stock.
        poly(s,[(139,87),(148,87),(152,89),(151,92),(139,92),(136,90)],'edge')
        poly(s,[(140,88),(148,88),(150,90),(140,91),(138,90)],'cloth_s')
        line(s,[(140,88),(147,88)],'cloth')
        for xx in (139,147,155):
            ellipse(s,(xx-2,92,xx+3,95),'cloth_s')
            line(s,[(xx-1,93),(xx+1,93)],'cloth')
    return layers(b,s,a,f)

def planter(kind):
    b=cv();s=cv();a=cv()
    beam(b,16,125,160,34)
    for xx in (24,162):beam(b,xx,131,6,27)
    poly(b,[(22,116),(169,116),(175,125),(16,125)],'edge')
    poly(b,[(24,118),(166,118),(170,123),(21,123)],'wood_s')
    if kind=='irrigated':
        pipe(b,[(11,152),(11,112),(181,112),(181,152)],5)
        for xx in (42,80,118,156):line(a,[(xx,112),(xx,119)],'water_l')
    if kind=='mushroom':
        for x,y,r in ((43,98,18),(81,93,22),(126,99,19),(153,107,13)):
            poly(s,[(x-3,y),(x+4,y),(x+6,121),(x-5,121)],'linen_s')
            ellipse(s,(x-r,y-r//2,x+r,y+9),'edge');ellipse(s,(x-r+2,y-r//2+2,x+r-2,y+6),'red')
            line(s,[(x-r+6,y-3),(x-4,y-5)],'red_l')
            for xx,yy in ((x-7,y),(x+6,y+1)):rect(s,(xx,yy,xx+3,yy+2),'linen')
    else:
        for x,y in ((39,89),(74,83),(111,91),(149,86)):
            line(s,[(x,121),(x,y+8)],'cloth_d',3)
            for dx,dy in ((-13,0),(3,-7),(-11,15),(3,12)):
                poly(s,[(x,y+dy+12),(x+dx,y+dy+3),(x+dx+3,y+dy-4),
                        (x+dx+10,y+dy-1),(x+3,y+dy+8)],'cloth_d')
                line(s,[(x+dx+3,y+dy),(x+dx+7,y+dy+2),(x+2,y+dy+10)],'cloth',2)
    return layers(b,s,a)

def disposal():
    b=cv();a=cv();s=cv()
    for x in (48,130):beam(b,x,143,12,17)
    metal(b,42,89,104,57)
    poly(b,[(30,57),(157,57),(141,88),(52,88)],'edge')
    poly(b,[(34,59),(153,59),(141,64),(47,64)],'stone')
    poly(b,[(47,65),(141,65),(132,82),(58,82)],'iron_s')
    gear(b,94,115,23);pipe(b,[(146,119),(167,119),(167,145)],10)
    crate(b,146,141,34,19)
    for xx in (65,89,116):poly(s,[(xx,69),(xx+9,66),(xx+14,73),(xx+6,78)],'cloth_s')
    line(a,[(79,115),(94,101),(108,115),(94,128),(79,115)],'wood_l')
    return layers(b,s,a)

def smelting_furnace(staffed):
    """Two native-pixel silhouettes: open forge or enclosed driven kiln."""
    b=cv();s=cv();a=cv();f=cv()
    if staffed:
        # Low open hearth leaves the front accessible to a resident's tools.
        pipe(b,[(119,67),(119,23),(141,23)],12)
        poly(b,[(58,64),(70,52),(121,52),(140,69),(145,85),
                (145,153),(139,159),(49,159),(43,151),(43,86)],'edge')
        for j,y in enumerate(range(70,157,18)):
            for i,x in enumerate((47,80,113)):style.stone(b,x,y,32,18,i+j)
        poly(b,[(59,68),(72,56),(119,56),(133,68)],'stone')
        line(b,[(74,57),(118,57)],'stone_l')
        # Broad arch, uninterrupted by the automatic kiln's closed iron grille.
        poly(b,[(58,111),(61,94),(72,80),(86,75),(110,75),
                (125,85),(134,101),(134,141),(58,141)],'edge')
        poly(b,[(64,112),(67,97),(77,85),(88,81),(108,81),
                (120,90),(128,103),(128,137),(64,137)],'deep')
        line(b,[(63,105),(66,94),(76,82),(87,78)],'stone_l',2)
        fire(a,76,98,40,36)
        # The shallow hearth lip and work shelf remain separate foreground.
        metal(f,56,139,81,13)
        for x in (14,55):beam(b,x,125,7,35)
        beam(b,10,117,57,10);beam(b,14,143,46,5)
        # Tongs on the shelf: paired handles meet at a visible pivot and jaws.
        line(b,[(20,114),(35,106),(49,107),(58,100)],'edge',4)
        line(b,[(20,114),(35,107),(49,108),(57,101)],'iron_l',2)
        line(b,[(23,104),(35,109),(47,112),(57,108)],'edge',4)
        line(b,[(23,104),(35,109),(47,111),(56,108)],'stone',2)
        rivet(b,33,106)
        crate(s,150,133,31,27)
        for x,y in ((152,130),(164,125)):
            poly(s,[(x,y),(x+6,y-5),(x+12,y-2),(x+11,y+5),(x+2,y+5)],'stone')
            line(s,[(x+3,y),(x+6,y-3),(x+10,y-1)],'stone_l')
    else:
        # A high feed hopper and enclosed metal shaft read as a powered machine.
        pipe(b,[(113,57),(113,19),(137,19)],11)
        poly(b,[(51,27),(106,27),(106,39),(93,63),(67,63),(51,39)],'edge')
        poly(b,[(54,31),(103,31),(91,58),(69,58)],'iron_s')
        poly(b,[(54,31),(103,31),(100,37),(57,37)],'stone')
        line(b,[(56,31),(101,31)],'iron_l')
        rect(b,(71,57,90,71),'edge');rect(b,(74,59,87,71),'stone')
        metal(b,48,67,89,83)
        for x in (52,128):metal(b,x,144,10,16)
        metal(b,56,76,51,54)
        rect(b,(63,83,100,122),'deep')
        fire(a,67,91,28,28)
        for x in (68,78,88,98):line(f,[(x,85),(x,121)],'iron_s',3)
        metal(f,60,122,44,7)
        # Large exposed drive and a smaller meshing pinion on the right.
        gear(b,132,99,22);gear(b,153,124,11)
        pipe(b,[(151,136),(151,151)],7)
        metal(b,109,140,63,10)
        # Output chute has a dark trough, a front rim and supported receiving tray.
        poly(b,[(109,130),(124,130),(146,144),(171,144),(177,150),
                (176,158),(139,158),(109,140)],'edge')
        poly(b,[(112,132),(123,133),(145,147),(171,147),(174,151),
                (140,152),(112,137)],'iron_s')
        line(f,[(111,138),(140,155),(174,155)],'stone',2)
        for x,y in ((141,147),(156,149)):
            poly(s,[(x,y),(x+4,y-4),(x+12,y-4),(x+15,y),(x+11,y+3),(x,y+3)],'stone')
            line(s,[(x+4,y-3),(x+11,y-3)],'silver')
        # Ore belongs to inventory, so empty keeps a readable open hopper.
        poly(s,[(57,31),(61,24),(68,22),(74,27),(79,21),(88,24),
                (94,29),(100,31)],'stone')
        line(s,[(62,26),(68,24),(72,28)],'stone_l')
    return layers(b,s,a,f)


def furnace(staffed=False,boiling=False):
    # The boiling stove retains its existing authored body and layer coordinates.
    if not boiling:return smelting_furnace(staffed)
    b=cv();a=cv();s=cv();f=cv()
    pipe(b,[(126,72),(126,22),(148,22)],14)
    poly(b,[(47,77),(53,62),(67,51),(119,51),(136,66),(145,88),
            (145,154),(139,159),(46,159),(39,151),(39,96)],'edge')
    for j,y in enumerate(range(67,156,18)):
        for i,x in enumerate((43,78,113)):style.stone(b,x,y,34,18,i+j)
    poly(b,[(53,67),(63,56),(118,56),(131,67)],'stone')
    line(b,[(66,57),(116,57)],'stone_l')
    poly(b,[(60,108),(65,96),(77,87),(103,87),(116,98),(122,110),(122,143),(60,143)],'edge')
    poly(b,[(65,111),(70,100),(80,94),(101,94),(113,104),(117,113),(117,138),(65,138)],'deep')
    fire(a,75,102,33,33)
    for x in range(66,117,9):line(f,[(x,117),(x,138)],'iron_s',2)
    metal(b,58,145,66,10)
    if boiling:pot(b,68,29,50,28)
    else:
        metal(b,60,44,68,12)
        crate(s,144,129,36,31)
        for xx in (149,161):poly(s,[(xx,125),(xx+7,121),(xx+12,125),(xx+10,130),(xx,130)],'stone')
    if staffed:
        beam(b,21,101,29,8);beam(b,24,109,7,51)
        line(b,[(27,93),(44,87)],'iron_l',2);beam(b,17,94,12,5)
    return layers(b,s,a,f)

def workbench(kind):
    b=worktop();s=cv();a=cv()
    if kind=='tailor':
        metal(b,74,86,60,8)
        poly(b,[(82,84),(82,53),(89,47),(124,47),(130,53),(130,78),(124,78),
                (124,60),(99,60),(99,81)],'edge')
        poly(b,[(85,80),(85,55),(91,50),(121,50),(126,54),(126,57),(96,57),(96,80)],'iron_s')
        line(b,[(87,54),(93,51),(119,51)],'iron_l')
        gear(b,131,58,10);line(b,[(125,78),(125,88)],'silver')
        rect(b,(102,37,105,48),'iron_s');beam(b,98,36,12,6)
        poly(s,[(46,94),(69,94),(75,105),(72,132),(58,125),(49,117)],'cloth_s')
        poly(s,[(48,95),(66,95),(69,103),(66,119),(58,116),(52,111)],'cloth')
        for xx in (137,147):beam(s,xx,79,6,15)
    elif kind=='blacksmith':
        poly(b,[(68,66),(130,66),(143,73),(127,78),(116,78),(111,87),(116,95),
                (77,95),(82,87),(79,78),(59,76),(47,70)],'edge')
        poly(b,[(64,68),(128,68),(135,72),(119,74),(73,74),(55,71)],'stone_l')
        poly(b,[(80,76),(116,76),(108,86),(111,92),(82,92),(86,85)],'iron_s')
        line(b,[(84,78),(86,83),(85,89)],'stone')
        line(s,[(51,86),(72,98)],'wood_l',4);metal(s,45,79,18,12)
        poly(s,[(130,89),(146,86),(153,90),(151,95),(132,97)],'stone')
        for x,y in ((108,60),(114,55),(122,62)):line(a,[(x,y),(x+2,y-4)],'gold')
    elif kind=='research':
        book(s,61,77,47)
        beam(b,126,91,34,5);pipe(b,[(144,88),(149,66),(140,58)],7)
        ellipse(b,(126,45,151,65),'edge');ellipse(b,(129,48,148,62),'water_s')
        line(b,[(132,50),(143,50)],'silver');line(b,[(133,51),(130,55)],'water_l')
        rect(s,(41,79,51,93),'linen');rect(s,(43,76,49,79),'wood_s')
        ellipse(a,(133,50,143,59),'arcane_m')
    elif kind=='furnishing':
        beam(b,41,46,112,7)
        for x in (45,143):beam(b,x,53,7,43)
        for x in (63,88,115):
            line(b,[(x,53),(x,72)],'wood_l',3);metal(b,x-4,67,9,12)
        beam(s,64,81,66,10)
        line(s,[(58,81),(105,94)],'iron_l',3);beam(s,48,77,13,7)
    elif kind=='prison':
        beam(b,43,47,108,9)
        for x in (48,138):
            pipe(b,[(x,56),(x,83)],4);ellipse(b,(x-6,80,x+6,92),'edge');ellipse(b,(x-3,83,x+3,89),'iron_l')
        metal(b,112,79,36,17);line(b,[(127,75),(142,75)],'iron_l',3)
        crate(s,44,83,34,16)
        for x in (73,84,95):line(s,[(x,87),(x+12,91)],'wood_l',3)
    return layers(b,s,a)

def extractor():
    b=cv();a=cv();s=cv();f=cv()
    metal(b,35,146,122,14)
    for x in (44,136):
        beam(b,x,32,12,115);metal(b,x-2,39,16,7);metal(b,x-2,128,16,8)
    metal(b,39,25,113,14);gear(b,91,59,25)
    pipe(b,[(91,82),(91,121)],13)
    poly(b,[(80,118),(103,118),(108,124),(96,143),(90,143),(76,124)],'edge')
    for y in (121,126,131):
        poly(b,[(81+(y-121)//2,y),(102-(y-121)//2,y),(98-(y-121)//2,y+3),(84+(y-121)//2,y+3)],'stone')
    crate(s,150,135,33,25)
    for x,y in ((70,142),(112,144),(80,149)):poly(a,[(x,y),(x+4,y-5),(x+7,y)],'stone_l')
    return layers(b,s,a,f)

def cooler():
    b=cv();a=cv()
    metal(b,49,34,94,126)
    metal(b,58,43,76,68)
    ellipse(b,(67,51,125,105),'edge');ellipse(b,(70,54,122,102),'stone')
    for pts in ([(95,79),(88,57),(98,56),(105,72)],[(95,79),(119,74),(120,85),(102,88)],
                [(95,79),(98,101),(87,98),(86,86)]):poly(b,pts,'iron_s')
    ellipse(b,(90,74,102,86),'iron_l')
    for y in range(118,149,6):line(b,[(60,y),(131,y)],'edge',2);line(b,[(61,y+2),(130,y+2)],'stone')
    for x,y in ((35,70),(148,86),(30,102)):line(a,[(x,y),(x+8,y),(x+12,y-3)],'water_l')
    return layers(b,activity=a)

def water_machine(kind):
    b=cv();a=cv();s=cv();f=cv()
    if kind in ('pump','drain'):
        metal(b,46,145,99,15)
        if kind=='pump':
            pipe(b,[(63,148),(63,101),(89,101)],12)
            metal(b,75,65,52,78);gear(b,100,94,21)
            pipe(b,[(121,78),(153,78),(153,111)],11)
            valve(b,143,75,8)
            line(a,[(153,111),(153,137)],'water',4);line(a,[(152,114),(152,135)],'water_l')
        else:
            pipe(b,[(28,155),(28,120),(77,120)],13)
            ellipse(b,(66,74,134,142),'edge');ellipse(b,(69,77,131,139),'stone')
            gear(b,99,108,23);pipe(b,[(126,93),(153,93),(153,48)],12)
            metal(b,18,149,27,11)
            for x in range(22,42,5):line(b,[(x,152),(x,158)],'edge')
            line(a,[(39,124),(53,124),(59,121)],'water_l',2)
        for x,y in ((91,50),(109,51)):
            pipe(b,[(x,y+17),(x,y)],5)
        line(a,[(90,53),(104,53)],'gold')
    elif kind=='purifier':
        metal(b,37,146,119,14)
        for x in (50,97):
            metal(b,x,61,36,81)
            ellipse(b,(x,53,x+35,69),'edge');ellipse(b,(x+3,56,x+32,65),'stone')
            rect(b,(x+10,74,x+25,123),'edge');rect(b,(x+12,76,x+23,121),'water_s')
            for y in range(80,120,9):line(b,[(x+13,y),(x+22,y)],'stone')
        pipe(b,[(39,127),(20,127),(20,145)],8);pipe(b,[(131,87),(162,87),(162,112)],8)
        pipe(b,[(85,68),(97,68)],8);valve(b,144,85,8)
        line(a,[(162,113),(162,139)],'water_l',2)
        rect(a,(109,86,119,110),'water');line(a,[(111,87),(111,108)],'water_l')
    elif kind=='outlet':
        metal(b,66,125,61,35)
        pipe(b,[(96,128),(96,86),(138,86),(138,113)],17)
        ellipse(b,(129,106,147,116),'edge');ellipse(b,(133,108,143,114),'deep')
        poly(a,[(134,114),(143,114),(147,149),(140,154),(132,151)],'water')
        line(a,[(136,116),(136,145)],'water_l',2)
        ellipse(a,(121,150,160,157),'water_s');line(a,[(128,152),(151,152)],'water_l')
    elif kind=='collector':
        for x in (37,139):beam(b,x,119,12,41)
        beam(b,30,111,126,12)
        for x in (44,91):barrel(b,x,65,38,47)
        line(b,[(42,90),(35,76),(42,61),(62,61),(70,77),(64,90)],'iron_s',2)
        line(a,[(60,69),(60,94)],'water_l')
    elif kind=='sprinkler':
        pipe(b,[(48,16),(144,16)],10);pipe(b,[(96,17),(96,48)],8)
        metal(b,81,45,31,8);poly(b,[(88,53),(104,53),(113,60),(79,60)],'iron_s')
        line(b,[(82,58),(108,58)],'iron_l')
        for dx,dy in ((-31,30),(-16,41),(0,45),(17,40),(32,29)):
            line(a,[(96+dx//3,64),(96+dx,64+dy)],'water',1)
            line(a,[(96+dx,68+dy),(96+dx,71+dy)],'water_l')
    return layers(b,s,a,f)

def power(kind):
    b=cv();a=cv();s=cv()
    if kind=='generator':
        metal(b,25,145,144,15)
        barrel(b,59,68,63,77)
        gear(b,133,118,26);pipe(b,[(70,75),(70,31),(45,31)],11)
        metal(b,40,105,41,38);rect(b,(47,112,74,137),'deep');fire(a,49,115,22,20)
        for x in (50,59,68):line(b,[(x,113),(x,136)],'iron_s',2)
        crate(s,14,123,31,36)
        pipe(b,[(151,107),(172,107),(172,76)],6);ellipse(b,(165,66,179,79),'stone')
    elif kind=='core':
        for j,y in enumerate((127,143)):
            for i,x in enumerate((44,78,112)):style.stone(b,x,y,34,17,i+j)
        poly(b,[(75,127),(64,97),(69,91),(84,114),(104,114),(121,91),(128,96),(114,127)],'edge')
        poly(b,[(76,125),(69,101),(73,100),(86,117),(103,117),(121,99),(123,101),(113,125)],'iron_s')
        poly(b,[(95,28),(119,52),(128,83),(113,110),(93,123),(72,106),(63,78),(74,49)],'edge')
        poly(b,[(95,31),(109,58),(103,98),(93,118),(77,103),(67,78),(77,51)],'arcane')
        poly(b,[(95,33),(99,58),(91,91),(75,101),(68,78),(78,52)],'arcane_m')
        poly(b,[(96,32),(117,54),(124,82),(111,108),(103,99),(109,59)],'arcane')
        line(a,[(94,37),(80,55),(73,77),(78,91)],'arcane_l',2)
        poly(a,[(95,61),(103,78),(96,99),(89,81)],'arcane_l')
    elif kind in ('lamp','worklight'):
        b.alpha_composite(style.lamp(),(76,22))
        # Body contains the housing; emission is separate.
        rect(b,(91,58,100,65),'iron_s')
        rect(a,(92,59,98,64),'fire_l');line(a,[(93,59),(93,62)],'linen_l')
        if kind=='worklight':
            pipe(b,[(96,26),(96,9),(157,9)],4)
            for x in (111,132):rect(b,(x,7,x+3,11),'wood_s')
    elif kind=='storage':
        for x in (25,157):beam(b,x,36,10,124)
        for y in (32,87,143):beam(b,22,y,148,10)
        for x,y,w,h in ((35,52,43,35),(88,47,61,40),(35,107,43,36),(87,105,61,38)):crate(s,x,y,w,h)
    elif kind=='woodcabinet':
        b=counter_base(140,104)
        rect(b,(42,75,146,142),'edge');rect(b,(45,78,143,139),'wood_s')
        for x,y in ((51,129),(75,129),(100,129),(122,129),(63,108),(89,108),(113,108),(76,87),(100,87)):
            ellipse(s,(x,y,x+16,y+15),'edge');ellipse(s,(x+2,y+2,x+14,y+13),'wood_l')
            ellipse(s,(x+5,y+4,x+11,y+10),'wood');dot(s,x+7,y+6,'wood_s')
    return layers(b,s,a)

def turret(kind):
    b=cv();a=cv();f=cv()
    if kind=='guard':
        pipe(b,[(96,18),(96,44)],10)
        poly(b,[(63,44),(129,44),(140,57),(128,80),(64,80),(52,57)],'edge')
        poly(b,[(66,47),(125,47),(135,58),(124,75),(67,75),(57,58)],'iron_s')
        line(b,[(67,48),(123,48)],'stone_l')
        ellipse(b,(82,50,110,77),'edge');ellipse(b,(85,53,107,74),'arcane')
        ellipse(a,(90,56,103,70),'arcane_m');line(a,[(94,57),(94,64)],'arcane_l')
        return layers(b,activity=a)
    for i,x in enumerate((45,78,111)):style.stone(b,x,142,33,18,i)
    metal(b,76,99,42,44);gear(b,96,108,17)
    metal(b,56,69,83,36)
    if kind=='burst':
        for y in (72,83,94):
            metal(b,113,y,61,8);rect(b,(169,y+1,175,y+6),'deep')
        poly(a,[(177,77),(187,74),(182,79),(190,84),(180,86),(187,92),(177,90)],'fire')
        line(a,[(179,83),(186,83)],'fire_l')
    else:
        beam(b,50,76,114,10)
        poly(b,[(141,55),(154,56),(161,79),(154,105),(141,106),(148,98),(153,79),(147,62)],'edge')
        line(b,[(145,58),(152,60),(158,79),(151,100),(145,103)],'wood_l',2)
        line(b,[(143,57),(143,104)],'linen_s')
        line(b,[(78,79),(175,79)],'iron_l',2);poly(b,[(174,76),(181,79),(174,82)],'silver')
        line(a,[(176,79),(189,79)],'fire_l')
    return layers(b,activity=a,front=f)


def catalogue():
    entries={}
    def add(ids,group,key,parts,mount='floor'):
        for identity in ids.split('|'):entries[identity]=(group,key,parts,mount)
    add('bed','living','bed',bed_kind('single'))
    add('double-bed','living','double-bed',bed_kind('double'))
    add('medical-bed','living','medical-bed',bed_kind('medical'))
    add('commons-table|demo-commons-table','living','commons-table',dining_table())
    add('quest:dining-table','living','decorated-table',dining_table(True))
    for identity,kind in [('washbasin','basin'),('toilet','toilet'),('drinking-tank','drinking'),('medicine-cabinet','medicine')]:
        add(identity,'living',identity,living(kind))
    for identity,kind in [('shop-shelf','shelf'),('shop-checkout','checkout'),('buffet-counter','buffet'),('unattended-buffet','unattended'),('restaurant-kitchen','kitchen')]:
        add(identity,'shops',identity,shop(kind))
    for identity,kind in [('soil-planter','soil'),('irrigated-planter','irrigated'),('mushroom-bed','mushroom')]:
        add(identity,'shops',identity,planter(kind))
    add('food-disposal','shops','food-disposal',disposal())
    add('smelting-kiln','production','smelting-kiln',furnace())
    add('staffed-smelting-kiln','production','staffed-smelting-kiln',furnace(staffed=True))
    add('water-boiling-stove','production','water-boiling-stove',furnace(boiling=True))
    add('demo-site-extractor','production','ore-extractor',extractor())
    for identity,kind in [('tailoring-workbench','tailor'),('blacksmith-workbench','blacksmith'),('research-bench','research'),('quest:furnishing-bench','furnishing'),('prison-workshop','prison')]:
        add(identity,'production',identity.replace(':','-'),workbench(kind))
    for identity,kind in [('demo-terrain-pump','pump'),('drainage-pump','drain'),('water-purifier','purifier'),('drainage-outlet','outlet'),('shore-water-collector','collector'),('water-sprinkler','sprinkler')]:
        add(identity,'water',identity,water_machine(kind),'ceiling' if kind=='sprinkler' else 'floor')
    for identity,kind in [('wood-generator','generator'),('dungeon-core','core'),('area-lamp','lamp'),('wired-worklight','worklight'),('demo-start-storage','storage'),('wooden-fire-cabinet','woodcabinet')]:
        add(identity,'utilities',identity,power(kind),'ceiling' if kind in ('lamp','worklight') else 'floor')
    add('room-cooler','utilities','room-cooler',cooler())
    for identity,kind in [('watch-turret','watch'),('burst-turret','burst'),('room-guard','guard')]:
        add(identity,'defense',identity,turret(kind),'ceiling' if kind=='guard' else 'floor')
    for identity,kind in [('entry-trap','entry'),('burst-entry-trap','burst'),('shock-plate','shock'),('room-discharge-trap','discharge'),('trap:thermal-spray','thermal'),('trap:stone-frame','stone')]:
        add(identity,'defense',identity.replace(':','-'),trap(kind))
    return entries


def gray(im):
    out=im.convert('L').convert('RGBA');out.putalpha(im.getchannel('A'));return out


def room_back(w=344,h=184):
    im=Image.new('RGBA',(w,h),'#22272b')
    wall=style.wall();floor=style.floor()
    for y in (-96,32):
        for x in range(0,w,wall.width):im.alpha_composite(wall,(x,y))
    for x in range(0,w,floor.width):im.alpha_composite(floor,(x,136))
    return im


def main():
    inventory=json.loads((ROOT.parent/'CharacterMatchedV1/facility-inventory.json').read_text(encoding='utf-8'))
    cat=catalogue();assert set(cat)=={r['id'] for r in inventory}
    actor=Image.open(style.CHAR).convert('RGBA')
    font=ImageFont.truetype('C:/Windows/Fonts/malgun.ttf',14)
    small=ImageFont.truetype('C:/Windows/Fonts/malgun.ttf',11)
    unique={};rows=[];errors=[];groups={}
    palette=set()
    palette_manifest=json.loads((PROJECT/'Assets/Art/Characters/Aseprite/manifest.json').read_text(encoding='utf-8'))
    for path in (palette_manifest['palettes']['basePath'],palette_manifest['palettes']['dyePath']):
        palette.update(px[:3] for px in Image.open(PROJECT/'Assets/Art/Characters/Aseprite'/path).convert('RGBA').get_flattened_data() if px[3])
    for source in inventory:
        identity=source['id'];group,key,parts,mount=cat[identity]
        asset=(PROJECT/source['asset']).read_text(encoding='utf-8-sig')
        assert re.search(r'^  id: '+re.escape(identity)+r'\s*$',asset,re.M),identity
        footprint=re.findall(r'^  - \{x: (-?\d+), y: (-?\d+)\}',asset,re.M)
        row={'id':identity,'name':source['name'],'sourceAsset':source['asset'],'artKey':key,'group':group,
             'canvasPixels':list(parts['body'].size),'floorBaselinePixelY':160 if mount=='floor' else None,
             'mount':mount,'sourceCellOffsets':[[int(x),int(y)] for x,y in footprint],
             'legacyDefinition':identity=='shore-water-collector','unityImported':False,'layers':{}}
        for name,im in parts.items():
            if not im.getbbox():continue
            rel=f'sprites/{key}/{name}.png';row['layers'][name]=rel
            if key not in unique:
                target=ROOT/rel;target.parent.mkdir(parents=True,exist_ok=True);im.save(target)
                colors={px[:3] for px in im.get_flattened_data() if px[3]}
                if colors-palette:errors.append(f'{key}/{name}: palette {colors-palette}')
                if set(im.getchannel('A').get_flattened_data())-{0,255}:errors.append(f'{key}/{name}: soft alpha')
        row['preview']=f'sprites/{key}/active.png'
        if key not in unique:
            assert parts['body'].getbbox(),key
            merged(parts).save(ROOT/row['preview'])
            merged(parts,False).save(ROOT/f'sprites/{key}/idle.png')
            merged(parts,False,False).save(ROOT/f'sprites/{key}/empty.png')
            unique[key]=row;groups.setdefault(group,[]).append(row)
        rows.append(row)
    assert not errors,errors
    sheetdir=ROOT/'sheets';sheetdir.mkdir(exist_ok=True)
    for group,items in groups.items():
        sheet=Image.new('RGBA',(688,38+216*((len(items)+1)//2)),'#22272b')
        ImageDraw.Draw(sheet).text((12,9),group+' / native pixels',font=font,fill='#cdd1d2')
        for i,row in enumerate(items):
            x=(i%2)*344;y=38+(i//2)*216
            card=room_back();parts=cat[row['id']][2]
            card.alpha_composite(merged(parts),(128,0));card.alpha_composite(actor,(0,36))
            # Actual source actor is pasted unchanged; no individual sprite scaling.
            for yy in range(128):
                for xx in range(128):
                    px=actor.getpixel((xx,yy))
                    if px[3]:assert card.getpixel((xx,yy+36))==px
            sheet.alpha_composite(card,(x,y))
            draw=ImageDraw.Draw(sheet);label=row['name']+(' [이전 정의]' if row['legacyDefinition'] else '')
            draw.text((x+10,y+181),label,font=font,fill='#fdf3ed')
            draw.text((x+10,y+201),row['id'],font=small,fill='#a6a3a4')
        sheet.save(sheetdir/f'{group}.png');gray(sheet).save(sheetdir/f'{group}-gray.png')
    # Review a few readable close-ups without stretching pixel pitch.
    for identity in ('restaurant-kitchen','smelting-kiln','double-bed','demo-terrain-pump'):
        card=room_back();card.alpha_composite(merged(cat[identity][2]),(128,0));card.alpha_composite(actor,(0,36))
        card.resize((card.width*2,card.height*2),Image.Resampling.NEAREST).save(sheetdir/f'{identity}-2x.png')
    featured=Image.new('RGBA',(688,612),'#22272b')
    for i,identity in enumerate(('bed','restaurant-kitchen','smelting-kiln','shop-shelf','demo-terrain-pump','watch-turret')):
        x=i%2*344;y=i//2*204
        card=room_back();card.alpha_composite(merged(cat[identity][2]),(128,0));card.alpha_composite(actor,(0,36))
        featured.alpha_composite(card,(x,y))
        name=next(row['name'] for row in rows if row['id']==identity)
        ImageDraw.Draw(featured).text((x+12,y+182),name,font=font,fill='#fdf3ed')
    featured.save(sheetdir/'featured.png');gray(featured).save(sheetdir/'featured-gray.png')
    report={'definitions':len(rows),'uniqueArtSets':len(unique),'paletteViolations':errors,'alpha':'binary 0/255',
            'sourceActorPixelsPreserved':True,'nativeCanvas':[192,160],
            'integration':'Art only; placement footprint, pivots and runtime layer binding require Unity integration.',
            'facilities':rows}
    (ROOT/'manifest.json').write_text(json.dumps(report,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    lines=['# 시설 픽셀 원화 세트','','50개 시설 정의의 대응 원화. Unity 연결 전 작화 자료입니다.',
           '','- 캐릭터 원본 128×128, 시설 기본 캔버스 192×160. 투명 여백을 포함한 캔버스 크기입니다.',
           '- 원본 픽셀 밀도와 팔레트를 공유하며, 확대 미리보기는 정수배 최근접 보간입니다.',
           '- body / contents / activity / foreground는 존재하는 레이어만 내보냅니다.',
           '- active, idle, empty는 합성 확인용입니다. 이 그림만으로 작동 애니메이션이 구현되지는 않습니다.',
           '- 물 채집대는 이전 정의의 작화만 보존하며 게임에 다시 등록하지 않습니다.',
           '- 실제 셀 점유, 피벗, 사용자 상호작용 위치는 기존 게임 정의를 보존했습니다. Unity 배치 검증은 남아 있습니다.','']
    for group in groups:lines.extend([f'## {group}',f'![컬러](sheets/{group}.png)',f'[흑백](sheets/{group}-gray.png)',''])
    lines.extend(['## 시설 대응','| 정의 | 표시명 | 원화 |','|---|---|---|'])
    for r in rows:lines.append(f"| `{r['id']}` | {r['name']} | [{r['artKey']}]({r['preview']}) |")
    (ROOT/'README.md').write_text('\n'.join(lines)+'\n',encoding='utf-8')
    print(json.dumps({k:v for k,v in report.items() if k!='facilities'},ensure_ascii=False))


def trap(kind):
    b=cv();a=cv();f=cv()
    if kind in ('entry','burst','shock'):
        metal(b,24,143,145,17)
        poly(b,[(31,135),(159,135),(168,143),(24,143)],'iron_s')
        line(b,[(33,136),(157,136)],'stone')
        for x in range(36,159,21):
            rect(b,(x,140,x+9,144),'deep')
            if kind!='shock':
                poly(a,[(x,141),(x+4,109 if kind=='entry' else 99),(x+9,141)],'edge')
                poly(a,[(x+2,138),(x+4,113 if kind=='entry' else 104),(x+5,138)],'silver')
            else:
                ellipse(b,(x,132,x+10,143),'wood_s');line(b,[(x+3,134),(x+7,134)],'gold')
                line(a,[(x+5,132),(x+12,117),(x+4,121),(x+11,104)],'water_l',2)
        if kind=='burst':
            for x in range(45,150,21):poly(a,[(x,140),(x+3,118),(x+6,140)],'stone')
    elif kind=='discharge':
        pipe(b,[(43,145),(43,79),(137,79),(137,145)],10)
        metal(b,32,137,118,23)
        for x in (54,80,106,132):
            ellipse(b,(x-5,67,x+6,84),'edge');ellipse(b,(x-3,69,x+4,80),'arcane')
            line(a,[(x,67),(x-6,47),(x+3,52),(x-3,30)],'arcane_l',2)
    elif kind=='thermal':
        barrel(b,34,77,58,82)
        pipe(b,[(90,127),(127,127),(127,96),(157,96)],12)
        poly(b,[(151,87),(170,81),(170,111),(151,104)],'edge')
        poly(b,[(153,89),(167,85),(167,107),(153,102)],'iron_s')
        valve(b,120,125,10)
        poly(a,[(171,88),(189,78),(184,91),(191,96),(181,100),(190,115),(171,105)],'fire_s')
        poly(a,[(171,92),(185,89),(180,96),(187,103),(171,101)],'fire')
    elif kind=='stone':
        for x in (35,144):
            for j,y in enumerate(range(32,160,16)):style.stone(b,x,y,16,16,j)
        for i,x in enumerate((33,65,97,129)):style.stone(b,x,18,32,16,i)
        for x in (67,123):line(b,[(x,33),(x,66)],'iron_s',2)
        poly(b,[(60,67),(73,55),(125,58),(139,72),(134,96),(65,94)],'edge')
        poly(b,[(63,69),(75,59),(123,61),(135,74),(130,91),(68,89)],'stone')
        line(b,[(76,61),(120,63)],'stone_l',2)
        for x in (79,109):line(a,[(x,104),(x,126)],'stone_l')
        metal(b,50,148,95,12)
    return layers(b,activity=a,front=f)


if __name__=='__main__':main()
