"""Native-pixel authored tree silhouettes. Sizes are geometry, never resized sprites."""
from PIL import Image, ImageDraw

P={'outline':'#34323d','bark_dark':'#341c1a','bark_shadow':'#55291b','bark':'#7c492e',
   'bark_lit':'#ae6b42','cut':'#e3ad60','leaf_dark':'#341c1a','leaf_shadow':'#406942',
   'leaf':'#8ead74','leaf_lit':'#8fc26c','leaf_tip':'#b6cb92'}
def canvas(w,h):return Image.new('RGBA',(w,h))
def poly(im,p,c):ImageDraw.Draw(im).polygon(p,fill=P.get(c,c))
def line(im,p,c,width=1):ImageDraw.Draw(im).line(p,fill=P.get(c,c),width=width)
def ellipse(im,b,c):ImageDraw.Draw(im).ellipse(b,fill=P.get(c,c))

def limb(im,points,width):
    line(im,points,'bark_dark',width+3)
    line(im,[(x-1,y) for x,y in points],'bark_shadow',width)
    line(im,[(x-width//4,y-1) for x,y in points],'bark',max(1,width//3))
    if width>8:line(im,[(x-width//3,y-1) for x,y in points],'bark_lit',2)

def trunk(im,cx,height,width,lean=0):
    bottom=height-1;top=height//3
    shape=[(cx-width//2-12,bottom),(cx-width//2-10,bottom-4),(cx-width//2-2,bottom-11),
           (cx-width//2+2,height*3//4),(cx-width//3+lean,top+10),
           (cx+width//4+lean,top),(cx+width//3,top+52),(cx+width//2,height*4//5),
           (cx+width//2+2,bottom-9),(cx+width//2+14,bottom-2),(cx+width//2+13,bottom)]
    poly(im,shape,'bark_dark')
    poly(im,[(cx-width//2-7,bottom-3),(cx-width//2+2,bottom-12),
             (cx-width//3+3,height*3//4),(cx-width//4+lean,top+12),
             (cx+width//5+lean,top+4),(cx+width//4,top+60),
             (cx+width//3,bottom-11),(cx+width//2+5,bottom-4)],'bark_shadow')
    poly(im,[(cx-width//2+1,bottom-6),(cx-width//3,bottom-14),(cx-width//4,height*3//4),
             (cx-width//4+lean,top+15),(cx+lean,top+10),(cx-2,height*3//4),
             (cx+3,bottom-20),(cx+width//5,bottom-8),(cx,bottom-7)],'bark')
    for i,y in enumerate(range(top+32,bottom-19,24)):
        x=cx-width//4+(i%3)*3
        line(im,[(x,y),(x-2,y+8),(x,y+15),(x-1,y+19)],'bark_lit')
        line(im,[(x+7,y+3),(x+6,y+10),(x+9,y+16)],'bark_dark')
    if width>=20:
        y=height*3//4
        poly(im,[(cx+1,y-7),(cx+6,y-11),(cx+11,y-5),(cx+10,y+4),(cx+5,y+8),(cx,y+2)],'bark_dark')
        line(im,[(cx+2,y-6),(cx+6,y-8),(cx+9,y-4),(cx+8,y+3),(cx+5,y+5)],'bark_lit')
    for dx in (-width//2-7,width//2+6):
        line(im,[(cx+dx,bottom-2),(cx+dx//2,bottom-11)],'bark')

def canopy_cluster(im,x,y,w,h,variant):
    # Broken leaf silhouettes, shaded as an overlapping volume rather than one round blob.
    rim=[(0,44),(6,39),(5,28),(14,23),(16,14),(27,16),(33,7),(43,9),
         (50,0),(60,6),(69,4),(74,14),(87,16),(86,25),(96,29),(94,40),
         (100,49),(94,57),(97,69),(86,73),(81,86),(68,85),(61,95),
         (51,90),(43,100),(32,91),(21,92),(17,81),(7,77),(9,66),(0,59)]
    if variant%2:rim=[(100-u,v) for u,v in reversed(rim)]
    pts=[(x+u*w//100,y+v*h//100) for u,v in rim]
    poly(im,pts,'leaf_shadow')
    line(im,pts+[pts[0]],'leaf_dark')
    poly(im,[(x+4,y+h//2),(x+w//7,y+h//4),(x+w//3,y+h//8),
             (x+w//2,y+4),(x+w*3//4,y+h//6),(x+w-8,y+h//3),
             (x+w-5,y+h*2//3),(x+w*4//5,y+h*4//5),(x+w//2,y+h-5),
             (x+w//4,y+h*4//5),(x+7,y+h*3//4)],'leaf_shadow')
    # Deliberate leaf clumps share the crown's top-left light direction.
    for u,v,ww,hh in ((14,28,31,26),(30,14,34,31),(56,18,28,24),(7,47,28,22),
                      (33,40,31,25),(61,42,23,20),(25,64,25,18)):
        xx=x+w*u//100;yy=y+h*v//100;cw=max(7,w*ww//100);ch=max(6,h*hh//100)
        poly(im,[(xx,yy+ch//2),(xx+3,yy+2),(xx+cw//3,yy+3),(xx+cw//2,yy),
                 (xx+cw-4,yy+3),(xx+cw,yy+ch//2),(xx+cw-5,yy+ch-2),
                 (xx+cw//2,yy+ch-4),(xx+cw//3,yy+ch),(xx+3,yy+ch-2)],'leaf')
        if v<48:
            line(im,[(xx+3,yy+ch//2),(xx+5,yy+3),(xx+cw//3,yy+4),
                     (xx+cw//2,yy+2),(xx+cw-5,yy+4)],'leaf_lit',2)
        if v<30:line(im,[(xx+cw//3,yy+2),(xx+cw//2-1,yy+1)],'leaf_tip')
        # Two small interior notches suggest leaf edges; no uniform stippling.
        line(im,[(xx+cw//2,yy+ch//2),(xx+cw//2+3,yy+ch//2-2)],'leaf_shadow')

def broadleaf(kind):
    config={'tall':(224,292,30,-4),'short':(188,202,25,5),'sapling':(110,133,10,-2)}
    w,h,tw,lean=config[kind];b=canvas(w,h);c=canvas(w,h);cx=w//2
    trunk(b,cx,h,tw,lean)
    for pts,ww in (([(cx,h*3//4),(cx-20,h//2),(cx-51,h//3)],tw//3),
                   ([(cx,h*3//5),(cx+24,h*2//5),(cx+42,h//4)],tw//3)):
        if kind=='sapling':pts=[(cx+(x-cx)//2,y) for x,y in pts]
        limb(b,pts,max(3,ww))
    groups={'tall':[(12,68,102,91,0),(104,58,106,101,1),(40,20,125,112,2),
                    (31,112,100,81,1),(113,105,93,82,2),(76,77,106,99,0)],
            'short':[(5,49,88,77,0),(91,41,90,83,1),(42,13,104,88,2),
                     (43,73,99,78,1)],
            'sapling':[(12,30,52,49,0),(56,32,48,48,1),(34,9,55,51,2)]}
    for args in groups[kind]:canopy_cluster(c,*args)
    return b,c

def conifer(tall):
    w,h=(182,286) if tall else (128,179);b=canvas(w,h);c=canvas(w,h);cx=w//2
    trunk(b,cx,h,22 if tall else 15)
    tiers=8 if tall else 6
    for i in range(tiers):
        top=9+i*(23 if tall else 20);bottom=top+48+(i*3 if tall else i)
        r=13+i*(9 if tall else 8)
        poly(c,[(cx,top),(cx-r//2,top+25),(cx-r//2+3,top+25),(cx-r,bottom-8),
                 (cx-r+7,bottom-8),(cx-r+3,bottom-2),(cx-r+15,bottom-5),(cx-r+11,bottom),
                 (cx-3,bottom-9),(cx+r-10,bottom-2),(cx+r-14,bottom-9),
                 (cx+r,bottom-6),(cx+r//2-2,top+24),(cx+r//2+2,top+24)],'leaf_dark')
        poly(c,[(cx,top+4),(cx-r+10,bottom-10),(cx-r+21,bottom-12),(cx-4,bottom-16),
                 (cx+r-9,bottom-10),(cx+r//2-5,top+26)],'leaf_shadow')
        for j in range(3):
            yy=top+16+j*9;rr=max(5,r*(j+2)//4)
            line(c,[(cx-rr+4,yy+9),(cx-rr//2,yy+4),(cx-2,yy)],'leaf',3)
            if j!=1:line(c,[(cx-rr+6,yy+8),(cx-rr//2,yy+4)],'leaf_lit')
            line(c,[(cx+4,yy+3),(cx+rr-3,yy+10)],'leaf',2)
    return b,c

def dead_tree():
    w,h=148,224;b=canvas(w,h);c=canvas(w,h);cx=75
    trunk(b,cx,h,24,6)
    for pts,width in (([(74,173),(52,141),(39,96),(22,79)],12),
                      ([(46,117),(15,110),(7,92)],6),
                      ([(79,139),(108,100),(116,58),(128,39)],10),
                      ([(112,82),(138,70),(144,52)],5),
                      ([(78,95),(66,64),(71,30),(60,13)],12),
                      ([(68,52),(43,43),(36,25)],5)):
        limb(b,pts,width)
    return b,c

def stump():
    b=canvas(82,52);c=canvas(82,52)
    poly(b,[(16,15),(26,10),(59,13),(65,20),(65,37),(78,47),(74,51),
             (51,48),(38,51),(20,49),(4,51),(6,46),(16,37)],'bark_dark')
    poly(b,[(19,20),(58,21),(59,39),(68,47),(48,44),(36,48),(20,44),(11,47),(21,34)],'bark_shadow')
    poly(b,[(21,23),(35,25),(31,40),(23,45),(16,46),(24,33)],'bark')
    for x in (23,34,49,56):line(b,[(x,25),(x-2,35),(x+1,41)],'bark_lit')
    ellipse(b,(15,6,65,28),'bark_dark');ellipse(b,(18,8,62,25),'bark_lit')
    ellipse(b,(23,11,57,22),'cut');ellipse(b,(28,13,52,21),'bark')
    ellipse(b,(31,14,49,19),'bark_lit');line(b,[(40,16),(44,17)],'bark_dark')
    line(b,[(58,10),(52,14),(53,18)],'bark_shadow')
    return b,c

def catalogue():
    return {'oak-tall':broadleaf('tall'),'oak-short':broadleaf('short'),
            'sapling':broadleaf('sapling'),'pine-tall':conifer(True),
            'pine-short':conifer(False),'dead-tree':dead_tree(),'stump':stump()}

def merged(parts):
    out=parts[0].copy();out.alpha_composite(parts[1]);return out
