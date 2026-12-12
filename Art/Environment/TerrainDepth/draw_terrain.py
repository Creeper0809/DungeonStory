"""Palette-locked terrain and parallax art preview; does not change Unity assets."""
from pathlib import Path
import importlib.util
import json
import math
from PIL import Image, ImageDraw, ImageFont, ImageChops, ImageSequence

ROOT=Path(__file__).resolve().parent
PROJECT=ROOT.parents[2]
spec=importlib.util.spec_from_file_location('facilities',ROOT.parent/'FacilitySet/draw_facilities.py')
f=importlib.util.module_from_spec(spec);spec.loader.exec_module(f)
tree_spec=importlib.util.spec_from_file_location('trees',ROOT/'draw_trees.py')
trees=importlib.util.module_from_spec(tree_spec);tree_spec.loader.exec_module(trees)
W,H=1536,432
GROUND=304
C={'sky':'#90acc7','horizon':'#a0a8ce','cloud':'#a8c9dd','cloud_s':'#7d86b3',
   'far':'#7d86b3','far_l':'#a0a8ce','mid':'#526584','mid_l':'#6e8cac',
   'forest':'#517882','forest_l':'#56847f','near':'#34323d','near_l':'#514e59',
   'grass':'#8ead74','grass_l':'#8fc26c','grass_s':'#406942',
   'soil':'#927c69','soil_l':'#a3816d','soil_s':'#765e59','deep':'#34323d',
   'rock':'#514e59','rock_l':'#74717b','rock_s':'#34323d','edge':'#341c1a'}
def cv(w=W,h=H):return Image.new('RGBA',(w,h))
def color(c):return C.get(c,c)
def poly(im,p,c):ImageDraw.Draw(im).polygon(p,fill=color(c))
def line(im,p,c,width=1):ImageDraw.Draw(im).line(p,fill=color(c),width=width)
def rect(im,b,c):ImageDraw.Draw(im).rectangle(b,fill=color(c))
def ellipse(im,b,c):ImageDraw.Draw(im).ellipse(b,fill=color(c))

def periodic_stamp(im,stamp,x,y):
    for xx in (x-W,x,x+W):im.alpha_composite(stamp,(xx,y))

def pine(height,tone,lit=None):
    width=int(height*.62)|1;im=cv(width,height);cx=width//2
    rect(im,(cx-1,height//3,cx+1,height-1),tone)
    for i in range(5):
        top=int(height*(.03+i*.13));bottom=int(height*(.30+i*.135));r=int(width*(.15+i*.075))
        mid=top+(bottom-top)//2
        poly(im,[(cx,top),(cx-r//2,mid),(cx-r//2+3,mid),(cx-r+3,bottom-7),
                 (cx-r+6,bottom-7),(cx-r,bottom-2),(cx-r+7,bottom-3),
                 (cx-r+4,bottom),(cx-2,bottom-3),(cx+r-2,bottom),
                 (cx+r-7,bottom-6),(cx+r,bottom-4),(cx+r//2-2,mid+2),
                 (cx+r//2+1,mid+2)],tone)
        if lit:
            poly(im,[(cx-1,top+3),(cx-r//2,mid+2),(cx-r//2+4,mid+1),
                     (cx-r+7,bottom-5),(cx-r//2,bottom-8),(cx-3,mid+5)],lit)
            if height>70:
                line(im,[(cx+3,mid+7),(cx+r//2,bottom-5)],lit)
                line(im,[(cx-r//2,bottom-3),(cx-5,bottom-6)],lit)
    return im

def ridge(base,amp,phase,tone,lit=None):
    im=cv();points=[]
    # Periodic authored harmonic profile: endpoints agree when tiled horizontally.
    for x in range(0,W+1,4):
        t=2*math.pi*x/W
        y=round(base+amp*(.68*math.sin(t*3+phase)+.22*math.sin(t*7+phase)+.1*math.sin(t*13)))
        points.append((x,y))
    poly(im,points+[(W,H),(0,H)],tone)
    if lit:
        for start in (38,123,241):
            pts=points[start:start+22]
            poly(im,pts+[(pts[-1][0]-20,pts[-1][1]+24),(pts[0][0]+10,pts[0][1]+8)],lit)
    return im

def scene_layers():
    sky=cv();rect(sky,(0,0,W,H),'sky');rect(sky,(0,172,W,H),'horizon')
    # Cloud silhouettes are stepped clusters, without blur or alpha gradients.
    for x,y,w in ((84,59,155),(492,33,212),(1010,93,178),(1390,50,164)):
        cloud=cv(w,29)
        poly(cloud,[(0,24),(12,24),(12,19),(34,19),(34,13),(52,13),(52,6),
                    (78,6),(78,0),(101,0),(101,8),(w-33,8),(w-33,15),
                    (w-13,15),(w-13,20),(w,20),(w,27),(4,27)],'cloud')
        periodic_stamp(sky,cloud,x,y)
    far=great_cliffs()
    mid=ridge(219,29,1.8,'mid','mid_l')
    mid_surface=ridge_surface(mid)
    for i in range(72):
        x=i*22+(i*13%11);height=22+i*7%23
        tree=pine(height,'mid')
        periodic_stamp(mid,tree,x,mid_surface[(x+tree.width//2)%W]-height+3)
    forest=ancient_woods()
    # Resource trees share the gameplay plane and retain their native color/contrast.
    near=cv()
    variants=trees.catalogue()
    for key,x,baseline in (('oak-tall',-35,308),('sapling',249,308),('oak-short',739,308),
                           ('pine-tall',1039,308),('pine-short',1224,308),('dead-tree',1363,308),
                           ('stump',153,308)):
        tree=trees.merged(variants[key])
        periodic_stamp(near,tree,x,baseline-tree.height)
    result=[('sky',0.03,sky),('far-ridges',.12,far),('middle-woods',.27,mid),
            ('near-forest',.48,forest),('near-meadow',.76,near_meadow()),('edge-trees',1.0,near)]
    for _,_,im in result:
        for y in range(im.height):im.putpixel((W-1,y),im.getpixel((0,y)))
    return result

def ridge_surface(image):
    # Read the ground before planting: neighbouring trees must not become ground.
    alpha=image.getchannel('A')
    return [alpha.crop((x,0,x+1,H)).getbbox()[1] for x in range(W)]

def great_cliffs():
    im=cv(W,768)
    # Two unequal escarpments frame a deep opening. Drawn at native size, not scaled tiles.
    skyline=[(0,151),(58,145),(73,122),(131,117),(156,94),(211,94),
             (226,62),(281,62),(306,84),(356,81),(375,116),(406,120),
             (422,179),(462,187),(471,264),(502,271),(518,339),(555,350),
             (571,427),(615,439),(650,484),(696,480),(741,523),(786,551),
             (828,520),(865,492),(896,494),(926,452),(958,459),(979,398),
             (1012,381),(1026,302),(1063,290),(1080,222),(1115,216),
             (1127,167),(1175,154),(1190,120),(1241,120),(1259,97),
             (1310,100),(1335,138),(1392,141),(1410,164),(1473,157),(1536,151)]
    poly(im,skyline+[(W,768),(0,768)],'far')
    facets=[([(156,97),(208,98),(192,238),(205,287),(181,441),(213,525),(170,610),(125,612),(147,330)],'far_l'),
            ([(281,67),(306,88),(349,88),(331,243),(350,312),(321,371),(352,478),(319,592),(267,625),(290,376)],'mid'),
            ([(419,185),(453,194),(449,294),(479,310),(458,440),(486,470),(455,567),(407,621)],'far_l'),
            ([(1058,302),(1081,231),(1110,225),(1100,367),(1127,422),(1108,575),(1079,629),(1039,624)],'far_l'),
            ([(1242,124),(1259,104),(1282,105),(1265,267),(1290,310),(1269,457),(1290,601),(1243,639),(1227,435)],'mid'),
            ([(1398,166),(1430,165),(1414,283),(1437,347),(1419,471),(1446,512),(1421,644),(1380,634)],'far_l')]
    for points,tone in facets:poly(im,points,tone)
    # Broken ledges and hanging rock faces give the masses a readable vertical structure.
    for x,y,w in ((116,218,72),(241,184,69),(341,284,78),(188,390,93),
                  (432,441,60),(1073,361,73),(1164,247,91),(1271,353,94),(1390,414,80)):
        poly(im,[(x,y),(x+w,y-3),(x+w-7,y+4),(x+w//2,y+7),(x+w//2-4,y+19),(x+8,y+14)],'far')
        line(im,[(x+7,y),(x+w-8,y-2)],'far_l',2)
    texture=cv(W,768)
    for i in range(37):
        x=55+(i*127)%1430; y=168+(i*79)%471; width=28+(i*31)%83
        line(texture,[(x,y),(x+width//3,y-2),(x+width//3+9,y+2),(x+width,y)],'far_l',1+i%2)
        if i%3==0:
            line(texture,[(x+width//3,y+2),(x+width//3-4,y+19),(x+width//3+1,y+32)],'mid',2)
    texture.putalpha(ImageChops.multiply(texture.getchannel('A'),im.getchannel('A')))
    im.alpha_composite(texture)
    return im

def ancient_woods():
    im=cv(W,768)
    points=[(x,round(708+9*math.sin(x*2*math.pi/W*3)+4*math.sin(x*2*math.pi/W*7))) for x in range(0,W+1,4)]
    poly(im,points+[(W,768),(0,768)],'forest')
    # Three trees span several storeys; spacing, lean and branch shapes differ.
    for number,(world_x,lean,root) in enumerate(((124,-52,718),(693,49,709),(1341,-39,719))):
        cx=450
        tree=cv(900,768)
        body=[(cx-155,root+9),(cx-123,root-2),(cx-77,root-28),(cx-51,root-83),
              (cx-45,537),(cx-32,427),(cx-42+lean//2,309),(cx-34+lean,175),
              (cx-60+lean,-12),(cx+48+lean,-12),(cx+30+lean,176),
              (cx+42+lean//2,316),(cx+33,433),(cx+53,565),(cx+63,root-59),
              (cx+101,root-19),(cx+155,root+10)]
        poly(tree,body,'mid')
        # Sweeping branch silhouettes, rooted in the main trunk.
        branches=[([(cx-13,352),(cx-92,303),(cx-156,204),(cx-253,144),(cx-305,103),
                    (cx-243,124),(cx-139,163),(cx-59,250),(cx+19,289)],'mid'),
                  ([(cx+13,267),(cx+86,216),(cx+142,127),(cx+245,72),(cx+300,14),
                    (cx+253,102),(cx+174,161),(cx+113,266),(cx+31,329)],'mid'),
                  ([(cx-12+lean,178),(cx-98,115),(cx-125,44),(cx-190,-15),
                    (cx-105,15),(cx-65,89),(cx+21+lean,130)],'mid')]
        for points,tone in branches:poly(tree,points,tone)
        mask=tree.getchannel('A')
        detail=cv(900,768)
        poly(detail,[(cx-37+lean,-1),(cx-17+lean,-1),(cx-12+lean//2,271),(cx-18,431),
                     (cx-15,548),(cx-40,root-35),(cx-119,root+3),(cx-78,root-35),
                     (cx-32,527),(cx-31,418),(cx-31+lean//2,278)],'forest')
        poly(detail,[(cx+23+lean,0),(cx+48+lean,0),(cx+37+lean//2,319),(cx+26,441),
                     (cx+48,609),(cx+85,root-17),(cx+138,root+9),(cx+63,root-2),
                     (cx+29,609),(cx+10,432)],'near_l')
        for j in range(11):
            y=215+j*43; bend=round(lean*max(0,1-y/520)); x=cx-24+(j*17+number*11)%46+bend
            line(detail,[(x,y),(x-3,y+14),(x+1,y+29),(x-2,y+43)],'near_l',2+j%2)
            if j%3==0:line(detail,[(x-5,y+5),(x-8,y+19),(x-5,y+28)],'forest',2)
        for j in range(5):
            y=304+j*78+(number*29)%53; x=cx-23+(j*19+number*13)%43
            poly(detail,[(x-7,y-13),(x-11,y),(x-8,y+16),(x,y+29),(x+7,y+14),(x+9,y-2),(x+3,y-14)],'near_l')
            line(detail,[(x-7,y-5),(x-8,y+7),(x-1,y+20)],'forest',2)
            line(detail,[(x,y-3),(x+2,y+9),(x-1,y+14)],'mid',3)
        for side in (-1,1):
            for j in range(4):
                x=cx+side*(12+j*7)
                line(detail,[(x,568+j*15),(x+side*7,626+j*8),
                             (x+side*(23+j*8),684+j*5),(x+side*(51+j*12),root+2)],'forest' if side<0 else 'near_l',2+j%2)
        for i in range(8):
            y=252+i*47+number*13; x=cx-28+(i*11)%27
            poly(detail,[(x,y),(x+7,y-3),(x+14,y),(x+10,y+4),(x+17,y+6),
                         (x+11,y+11),(x+3,y+9),(x-2,y+5)],'forest')
        # Texture stays inside woody silhouettes; no detached bark marks.
        detail.putalpha(ImageChops.multiply(detail.getchannel('A'),mask));tree.alpha_composite(detail)
        for bx,by,rx,ry in ((cx-229,114,124,48),(cx-108,53,113,53),(cx+15,17,165,75),
                            (cx+196,67,153,54),(cx+299,2,113,62)):
            crown=[]
            for j in range(64):
                angle=j*math.tau/64
                edge=1+.08*math.sin(j*.55+number)+.035*math.cos(j*.31)
                crown.append((round(bx+math.cos(angle)*rx*edge),round(by+math.sin(angle)*ry*edge)))
            poly(tree,crown,'forest')
            # Broad clusters on the lit upper edge, kept in the same subdued palette.
            for j in range(5):
                x=bx-rx*2//3+j*rx//3; y=by-ry//2+(j*7+number*3)%13
                poly(tree,[(x,y+8),(x+5,y+8),(x+5,y+3),(x+18,y+3),(x+18,y),
                           (x+29,y),(x+29,y+4),(x+40,y+4),(x+40,y+10),(x+23,y+14),(x+8,y+13)],'forest_l')
        # Use the same authored texture at repeated world positions, including edge overlap.
        periodic_stamp(im,tree,world_x-cx,0)
    return im

def near_meadow():
    # A low bank behind the playable ground. Native pixels and the existing palette.
    im=ridge(382,12,.7,'grass_s')
    surface=ridge_surface(im)
    for i in range(19):
        x=(i*83+i*i*7)%W
        width=26+i*13%39; height=14+i*7%15
        bush=cv(width,height+5)
        for j in range(5):
            cx=width*(j+1)//6; cy=height//2+(j*7+i*3)%7
            rx=7+(i+j*3)%6; ry=7+(i*2+j)%5
            ellipse(bush,(max(0,cx-rx),max(0,cy-ry),min(width-1,cx+rx),height+3),'grass_s')
            if j in (0,2,3):
                poly(bush,[(cx-rx+2,cy),(cx-rx+2,cy-3),(cx-3,cy-3),
                           (cx-3,cy-6),(cx+2,cy-6),(cx+2,cy-4),
                           (cx+rx-3,cy-4),(cx+rx-3,cy),(cx+2,cy+2)],'forest_l')
        base=surface[(x+width//2)%W]+7
        # Fill the foot into the slope so no shrub can float above its bank.
        if x+width<W:
            poly(im,[(x+k,surface[x+k]) for k in range(width)] +
                 [(x+width-1,base), (x,base)],'grass_s')
        periodic_stamp(im,bush,x,base-bush.height)
    for x in range(0,W,13):
        y=surface[x]
        if (x//13)%4!=0:
            line(im,[(x,y+1),(min(W-1,x+3+x%5),y+1)],'forest_l')
    for y in range(H):im.putpixel((W-1,y),im.getpixel((0,y)))
    return im

def rock(im,x,y,w,h,variant=0):
    pts=[(x+4,y),(x+w-8,y+2),(x+w-1,y+7),(x+w-3,y+h-5),
         (x+w-10,y+h-1),(x+7,y+h),(x,y+h-8),(x+1,y+6)]
    poly(im,pts,'rock_s')
    poly(im,[(x+5,y+2),(x+w-9,y+4),(x+w-4,y+8),(x+w-6,y+h-7),
             (x+w-11,y+h-3),(x+8,y+h-3),(x+3,y+h-9),(x+4,y+7)],'rock')
    line(im,[(x+5,y+5),(x+10,y+3),(x+w-10,y+5)],'rock_l',2)
    poly(im,[(x+4,y+8),(x+9,y+6),(x+14,y+8),(x+9,y+h-8),(x+5,y+h-10)],'rock_l')
    poly(im,[(x+w-10,y+9),(x+w-5,y+9),(x+w-7,y+h-7),(x+w-12,y+h-4),
             (x+10,y+h-4),(x+13,y+h-7),(x+w-15,y+h-9)],'rock_s')
    line(im,[(x+16,y+7),(x+20,y+10),(x+17,y+13)],'rock_s')
    if variant%2:line(im,[(x+w-9,y+8),(x+w-14,y+12),(x+w-11,y+18)],'rock_s')

def terrain_strip():
    return detailed_soil()

def soil_matrix(*, buried=True):
    # Compressed earth: broad continuous material, interrupted horizontal deposits.
    # This is a native-pixel painting, with upper-left light and no filtered resizing.
    width=128 if buried else 512
    im=cv(width,128);rect(im,(0,0,width-1,127),'#927c69')
    # Buried soil wraps whole painted clusters across both edges. Copying just the
    # last pixel cannot hide an empty strip at the top of each repeated sheet.
    def patch(points,color):
        for dy in (-128,0,128) if buried else (0,):
            for dx in (-width,0,width) if buried else (0,):
                poly(im,[(x+dx,y+dy) for x,y in points],color)
    def stroke(points,color):
        for dy in (-128,0,128) if buried else (0,):
            for dx in (-width,0,width) if buried else (0,):
                line(im,[(x+dx,y+dy) for x,y in points],color)
    # Interlocking, partly eroded clay aggregates. Offset widths and open contours
    # keep the material continuous, without long sediment stripes or outlined balls.
    import random
    rng=random.Random(1924)
    for row in range(8):
        x=-32-rng.randrange(24);y=15+row*16
        while x<(width if buried else 525):
            w=rng.randrange(22,47);h=rng.randrange(16,29);yy=y+rng.randrange(-5,6)
            top=[(x,yy+6),(x+w//5,yy+2),(x+w//3,yy+3),
                 (x+w*3//5,yy),(x+w*4//5,yy+3),(x+w,yy+5)]
            face='#a3816d' if rng.randrange(3) else '#927c69'
            patch(top+[(x+w-4,yy+h-5),(x+w*3//5,yy+h-2),
                         (x+w//3,yy+h),(x+3,yy+h-5)],face)
            # Broken recesses, not a continuous outline around every clod.
            patch([(x+w,yy+5),(x+w-3,yy+h-5),(x+w*3//5,yy+h-2),
                     (x+w//3,yy+h),(x+w//2,yy+h-6),(x+w*4//5,yy+h-8)],'#927c69')
            if rng.randrange(3):
                stroke([(x+3,yy+6),(x+w//5,yy+3),(x+w//3,yy+4)],'#927c69')
            if rng.randrange(4)==0:
                stroke([(x+w*3//5,yy+h-3),(x+w-5,yy+h-6)],'#765e59')
            # Angular granular fractures on the same planes, mostly 2-6px clusters.
            for n in range(rng.randrange(1,3)):
                u=x+rng.randrange(4,max(5,w-5));v=yy+rng.randrange(7,max(8,h-4))
                size=rng.randrange(2,6)
                patch([(u,v+1),(u+2,v),(u+size,v+1),(u+size-1,v+3),(u,v+3)],'#927c69')
                if n==0:stroke([(u,v),(u+2,v-1),(u+size,v)],'#927c69')
            x+=w-rng.randrange(5,11)
    # Roots grow through a few recessed seams; these cracks stop inside the material.
    for pts in ([(43,44),(49,49),(46,55),(55,59)],[(184,80),(190,85),(187,93)],
                [(275,32),(280,38),(275,44)],[(375,91),(381,97),(378,105)],
                [(471,66),(465,72),(469,79)]):
        stroke(pts,'#765e59')
    if buried:
        ramp={(146,124,105):(81,78,89),(163,129,109):(118,94,89),
              (118,94,89):(52,50,61)}
        im.putdata([ramp.get(px[:3],px[:3])+(px[3],) for px in im.get_flattened_data()])
    return im


def detailed_soil():
    im=soil_matrix(buried=False)
    # Dark organic topsoil is only one thin undercut; long roots taper to fibres.
    lip=[]
    for x in range(-4,517,4):
        y=21+round(3*math.sin(x*.07)+2*math.sin(x*.173))
        lip.append((x,y))
    poly(im,[(-4,0),(516,0)]+list(reversed(lip)),'#55291b')
    for x in range(3,512,17):
        y=14+(x*7%6)
        line(im,[(x,y),(x+5,y-1),(x+10,y+1)],'#7c492e')
    roots=[[(86,11),(89,25),(101,35),(106,47),(121,56),(133,73)],
           [(349,12),(346,27),(334,36),(337,47),(325,62),(323,80)]]
    for pts in roots:
        for i,(a,b) in enumerate(zip(pts,pts[1:])):
            width=max(1,5-i)
            line(im,[(a[0]+1,a[1]+1),(b[0]+1,b[1]+1)],'#55291b',width+1)
            line(im,[a,b],'#a3816d',width)
            if width>2:line(im,[(a[0]-1,a[1]),(b[0]-1,b[1])],'#927c69')
    for pts in ([(102,37),(92,42),(87,53),(75,58)],[(119,55),(136,54),(147,59)],
                [(335,45),(352,48),(362,61)],[(327,60),(310,64),(302,73)]):
        line(im,pts,'#a3816d')
    for i,x in enumerate((21,46,143,182,217,257,290,392,440,479)):
        depth=29+i*7%18
        line(im,[(x,16),(x-2,24),(x+1,29),(x-3,depth)],'#a3816d')
        line(im,[(x-1,25),(x+4,30),(x+6,34)],'#7c492e')
    # Palette steps deepen over the first 64 native pixels (the imported surface
    # cell). Irregular material clusters break the transitions; no blended colors.
    ramps=(
        {(146,124,105):(118,94,89),(163,129,109):(146,124,105),(118,94,89):(81,78,89)},
        {(146,124,105):(121,108,109),(163,129,109):(146,124,105),(118,94,89):(81,78,89)},
        {(146,124,105):(81,78,89),(163,129,109):(118,94,89),(118,94,89):(52,50,61)})
    for y in range(im.height):
        for x in range(im.width):
            boundary=round(3*math.sin(x*.07)+2*math.sin(x*.173))
            stage=0 if y<29+boundary else 1 if y<44+boundary else 2
            px=im.getpixel((x,y))
            rgb=ramps[stage].get(px[:3],px[:3])
            # The undercut immediately beneath turf uses cool occlusion colors.
            if rgb==(85,41,27):rgb=(52,50,61)
            elif rgb==(124,73,46):rgb=(81,78,89)
            im.putpixel((x,y),rgb+(px[3],))
    # Grass has a top plane, overlapping leaf clumps and short hanging blades.
    rect(im,(0,0,511,6),'#638267')
    x=-11;i=0
    while x<512:
        w=(24,17,32,21,37,27,19)[i%7];drop=(12,9,16,11,14)[i%5]
        poly(im,[(x,4),(x+5,1),(x+w//2,3),(x+w-5,1),(x+w,5),
                 (x+w-3,10),(x+w-7,drop),(x+w-10,drop-3),(x+w//2,drop+2),
                 (x+7,drop-1),(x+4,10),(x,11)],'#406942')
        poly(im,[(x+1,4),(x+6,2),(x+w//2,4),(x+w-6,2),(x+w-2,5),
                 (x+w-6,8),(x+w-10,7),(x+w//2,10),(x+8,8),(x+4,10),(x+2,7)],'#8ead74')
        line(im,[(x+5,3),(x+9,3),(x+13,5)],'#b6cb92')
        line(im,[(x+w-12,4),(x+w-7,3),(x+w-4,4)],'#8fc26c')
        line(im,[(x+8,8),(x+10,11),(x+13,8)],'#638267')
        if i%3==0:
            line(im,[(x+w-8,8),(x+w-10,drop),(x+w-11,drop+3)],'#8ead74')
        x+=w-3;i+=1
    # The top face spans 24px, matching floor-repeat and WorldSiteArtSO.
    # Keep the old hanging turf/roots at the front edge; paint native pixels in
    # the added rear plane instead of vertically stretching the grass texture.
    face=cv(512,128)
    face.alpha_composite(im.crop((0,0,512,110)),(0,18))
    rect(face,(0,0,511,17),'#638267')
    for i in range(24):
        x=i*23-12; y=2+(i*7)%11
        poly(face,[(x+4,y),(x+15,y),(x+10,y+5),(x,y+5)],'#8ead74' if i%3==0 else '#406942')
        line(face,[(x+4,y),(x+7,y-1),(x+9,y)],'#638267')
        if i%3==0:line(face,[(x+5,y+2),(x+8,y-1)],'#8ead74')
    im=face
    for y in range(128):im.putpixel((511,y),im.getpixel((0,y)))
    return im

def tiles():
    strip=terrain_strip();out={}
    for i in range(4):out[f'grass-soil-{i}']=strip.crop((i*128,0,i*128+128,128))
    stone=cv(128,128);rect(stone,(0,0,127,127),'rock')
    # Continuous bedrock with fractures, rather than a wall of separate brick-shaped rocks.
    for pts in ([(0,0),(33,0),(42,14),(29,30),(0,34)],
                [(57,0),(113,0),(97,24),(63,35),(48,22)],
                [(15,48),(40,38),(72,48),(59,62),(24,69)],
                [(87,48),(127,29),(127,59),(108,76),(79,68)],
                [(0,89),(29,81),(48,95),(29,113),(0,120)],
                [(63,89),(92,84),(119,104),(101,120),(66,114)]):
        poly(stone,pts,'rock_l')
    for pts in ([(0,37),(29,31),(43,14),(53,27),(35,46),(12,53),(0,51)],
                [(59,62),(80,47),(96,35),(90,58),(78,73),(36,80),(24,70)],
                [(28,113),(48,95),(58,87),(51,111),(40,127),(17,127)],
                [(101,120),(119,104),(127,89),(127,118),(116,127),(90,127)]):
        poly(stone,pts,'rock_s')
    for pts in ([(30,0),(43,15),(36,27),(40,37),(24,47),(10,49)],
                [(112,0),(98,24),(102,32),(90,47),(83,58)],
                [(0,79),(19,74),(27,81),(47,77),(62,83),(76,77)],
                [(50,128),(59,113),(54,104),(66,89),(92,85),(110,72),(128,77)]):
        line(stone,pts,'deep',2)
    for pts in ([(6,87),(17,83),(28,85)],[(52,46),(65,49),(69,54)],
                [(74,101),(86,99),(94,104)],[(108,48),(116,45),(120,47)]):
        line(stone,pts,'rock')
    for y in range(128):stone.putpixel((127,y),stone.getpixel((0,y)))
    for x in range(128):stone.putpixel((x,127),stone.getpixel((x,0)))
    out['deep-rock']=stone
    soil=soil_matrix()
    # Underground filler has no turf; preserve periodic top/bottom boundaries.
    for y in range(128):soil.putpixel((127,y),soil.getpixel((0,y)))
    for x in range(128):soil.putpixel((x,127),soil.getpixel((x,0)))
    out['subsoil']=soil
    for side in ('left','right'):
        edge=out['grass-soil-0' if side=='left' else 'grass-soil-3'].copy()
        mask=Image.new('L',edge.size,255);d=ImageDraw.Draw(mask)
        profile=[(0,0),(8,0),(8,18),(5,31),(11,45),(8,61),(14,77),(12,96),(17,113),(15,127),(0,127)]
        d.polygon(profile,fill=0)
        if side=='right':mask=mask.transpose(Image.Transpose.FLIP_LEFT_RIGHT)
        edge.putalpha(mask)
        for y in range(8,128):
            xx=next(x for x in range(128) if mask.getpixel((x,y))) if side=='left' else next(x for x in range(127,-1,-1) if mask.getpixel((x,y)))
            line(edge,[(xx,y),(xx+(2 if side=='left' else -2),y)],'soil_l' if side=='left' else 'deep')
        out[f'cliff-{side}']=edge
    return out

def rear_wall_tile():
    im=f.style.wall()
    remap={(121,108,109):(116,113,123),(81,78,89):(81,78,89),
           (166,163,164):(149,145,152)}
    im.putdata([remap.get(px[:3],px[:3])+(px[3],) for px in im.get_flattened_data()])
    return im

def structure_stone(im,x,y,w,h,variant):
    stone=cv(w,h);f.style.stone(stone,0,0,w,h,variant)
    remap={(63,59,60):(63,59,60),(121,108,109):(149,145,152),
           (166,163,164):(184,180,182)}
    stone.putdata([remap.get(px[:3],px[:3])+(px[3],) for px in stone.get_flattened_data()])
    im.alpha_composite(stone,(x,y))

def room_and_actors(door_open=False, *, actors=True, kitchen_active=True):
    im=cv();x=356;top=135;bottom=GROUND+5
    wall=rear_wall_tile()
    room=cv(344,bottom-top)
    for yy in range(0,room.height,wall.height):
        for xx in range(0,room.width,wall.width):room.alpha_composite(wall,(xx,yy))
    # Two native pixels of contact shading; no broad dark frame around the room.
    rect(room,(0,0,343,1),'#514e59')
    rect(room,(334,2,335,room.height-1),'#514e59')
    rect(room,(23,2,24,room.height-1),'#514e59')
    for xx in range(0,344,160):room.alpha_composite(f.style.floor(),(xx,room.height-24))
    im.alpha_composite(room,(x,top))
    # Roof and side wall share the same outer edge. Mortar joins their bevelled stones.
    roof_left=x-8;roof_right=x+352
    rect(im,(roof_left+2,top-16,roof_right-3,top-1),f.style.P['stone_d'])
    rect(im,(x+338,top-1,x+349,bottom-1),f.style.P['stone_d'])
    count=(roof_right-roof_left)//32
    for i in range(count):
        start=roof_left+i*(roof_right-roof_left)//count
        end=roof_left+(i+1)*(roof_right-roof_left)//count
        structure_stone(im,start,top-18,end-start,18,i)
    for xx in (x+336,):
        for yy in range(top,bottom,32):structure_stone(im,xx,yy,16,min(32,bottom-yy),yy//32)
    assert all(im.getpixel((xx,yy))[3]==255 for xx in range(x+340,x+347) for yy in range(top-5,top+5))
    # The entrance replaces the left structural wall, including wallpaper behind its opening.
    door_x=x-16;door_y=bottom-196
    rect(im,(x-8,top,x+22,bottom-1),'#00000000')
    rear,leaf,front=f.style.partition(door_open)
    # Replace the old door's masonry above the lintel with a complete fitted stone.
    # Cropping its top had removed the bevel and painted over the roof corner.
    rect(rear,(0,0,47,50),'#00000000')
    structure_stone(im,x-8,top,32,door_y+49-top,0)
    # Match only the door's masonry to the structural rim; retain its wood and hardware.
    stone_colors={(63,59,60):(81,78,89),(121,108,109):(149,145,152),(166,163,164):(184,180,182)}
    for layer in (rear,leaf,front):
        for yy in range(61):
            for xx in range(layer.width):
                px=layer.getpixel((xx,yy))
                if px[3] and px[:3] in stone_colors:layer.putpixel((xx,yy),stone_colors[px[:3]]+(px[3],))
        im.alpha_composite(layer,(door_x,door_y))
    # Exposed passage really is transparent in the open pose.
    if door_open:
        assert all(im.getpixel((door_x+24,yy))[3]==0 for yy in range(door_y+70,door_y+190))
    cat=f.catalogue()
    im.alpha_composite(f.merged(cat['bed'][2]),(x+11,bottom-160))
    im.alpha_composite(f.merged(cat['restaurant-kitchen'][2],active=kitchen_active),(x+148,bottom-160))
    if not actors:return im
    actor=Image.open(f.style.CHAR).convert('RGBA')
    # Outdoors and indoors retain exactly the same native actor pixels.
    for ax,ay in ((194,GROUND+6-124),(x+115,bottom-124)):
        # Upper-left light: a short hard-edged cast shadow, plus each sole's contact.
        poly(im,[(ax+36,ay+123),(ax+44,ay+122),(ax+75,ay+122),(ax+88,ay+125),
                 (ax+83,ay+127),(ax+47,ay+127),(ax+34,ay+125)],'#3f3b3c')
        runs=[]
        for xx in range(actor.width):
            if not actor.getpixel((xx,123))[3]:continue
            if not runs or xx>runs[-1][-1]+1:runs.append([xx])
            else:runs[-1].append(xx)
        for run in runs:ellipse(im,(ax+run[0]-2,ay+122,ax+run[-1]+3,ay+125),'edge')
        im.alpha_composite(actor,(ax,ay))
        for yy in range(128):
            for xx in range(128):
                p=actor.getpixel((xx,yy))
                if p[3]:assert im.getpixel((ax+xx,ay+yy))==p
    return im

def scroll(im,offset,width=768):
    shifted=ImageChops.offset(im,-round(offset),0);return shifted.crop((0,im.height-H,width,im.height))

def compose(bg,ground,world,cam):
    im=cv(768,H)
    for _,factor,layer in bg:im.alpha_composite(scroll(layer,cam*factor))
    im.alpha_composite(scroll(ground,cam));im.alpha_composite(scroll(world,cam))
    return im

def main():
    ROOT.mkdir(exist_ok=True);(ROOT/'layers').mkdir(exist_ok=True);(ROOT/'tiles').mkdir(exist_ok=True)
    bg=scene_layers();ts=tiles();ground=cv()
    rear_wall_tile().save(ROOT/'tiles/rear-wall.png')
    wall_section=cv(16,32);structure_stone(wall_section,0,0,16,32,0)
    wall_section.save(ROOT/'tiles/structural-wall.png')
    strip=terrain_strip()
    for x in range(0,W,512):ground.alpha_composite(strip,(x,GROUND))
    for name,im in ts.items():im.save(ROOT/'tiles'/f'{name}.png')
    for name,_,im in bg:im.save(ROOT/'layers'/f'{name}.png')
    ground.save(ROOT/'layers/ground-preview.png')
    world=room_and_actors();preview=compose(bg,ground,world,0);preview.save(ROOT/'preview.png')
    opened=compose(bg,ground,room_and_actors(True),0);opened.save(ROOT/'door-open.png')
    preview.save(ROOT/'door-closed.png')
    door_sheet=Image.new('RGBA',(704,400),'#34323d')
    door_font=ImageFont.truetype('C:/Windows/Fonts/malgun.ttf',16)
    for i,(scene,label) in enumerate(((preview,'닫힘'),(opened,'열림'))):
        crop=scene.crop((272,116,448,304+12)).resize((352,400),Image.Resampling.NEAREST)
        door_sheet.alpha_composite(crop,(i*352,0))
        ImageDraw.Draw(door_sheet).text((i*352+12,12),label,font=door_font,fill='#fdf3ed')
    door_sheet.save(ROOT/'door-comparison-2x.png')
    preview.convert('L').save(ROOT/'preview-gray.png')
    frames=[]
    for i in range(100):
        cam=round(44*(1-math.cos(2*math.pi*i/100)))
        frames.append(compose(bg,ground,world,cam).convert('RGB'))
    # One fixed palette across all frames avoids quantization flicker.
    palette=[];manifest=json.loads((PROJECT/'Assets/Art/Characters/Aseprite/manifest.json').read_text(encoding='utf-8'))
    for key in ('basePath','dyePath'):
        palette.extend(Image.open(PROJECT/'Assets/Art/Characters/Aseprite'/manifest['palettes'][key]).convert('RGB').get_flattened_data())
    pal=Image.new('P',(1,1));flat=[v for rgb in palette for v in rgb];pal.putpalette(flat+[0]*(768-len(flat)))
    gif=[frame.quantize(palette=pal,dither=Image.Dither.NONE) for frame in frames]
    gif[0].save(ROOT/'parallax-preview.gif',save_all=True,append_images=gif[1:],duration=50,loop=0,optimize=False,disposal=2)
    # GIF merges unchanged integer-pixel frames. Check every decoded 50ms sample.
    decoded=Image.open(ROOT/'parallax-preview.gif');sample=0;encoded_count=0;duration=0
    review=Image.new('RGB',(768,H*3))
    for frame in ImageSequence.Iterator(decoded):
        ms=frame.info['duration'];assert ms%50==0
        rgb=frame.convert('RGB');encoded_count+=1;duration+=ms
        for _ in range(ms//50):
            assert rgb.tobytes()==gif[sample].convert('RGB').tobytes(),sample
            if sample in (0,25,50):review.paste(rgb,(0,(0,25,50).index(sample)*H))
            sample+=1
    assert sample==100 and duration==5000
    review.save(ROOT/'motion-check.png')
    font=ImageFont.truetype('C:/Windows/Fonts/malgun.ttf',15)
    sheet=Image.new('RGBA',(512,320),'#34323d')
    for i,(name,im) in enumerate(ts.items()):
        x=i%4*128;y=i//4*160;sheet.alpha_composite(im,(x,y));ImageDraw.Draw(sheet).text((x+3,y+132),name,font=font,fill='#cdd1d2')
    sheet.save(ROOT/'tile-sheet.png')
    layerboard=Image.new('RGBA',(768,len(bg)*236),'#34323d')
    for i,(name,rate,im) in enumerate(bg):
        # Compact thumbnails are explicitly nearest-neighbour half-size layer diagrams.
        thumb=im.crop((0,im.height-H,W,im.height)).resize((768,H//2),Image.Resampling.NEAREST)
        layerboard.alpha_composite(thumb,(0,i*236));ImageDraw.Draw(layerboard).text((8,i*236+217),f'{name}   {rate:g}x',font=font,fill='#fdf3ed')
    layerboard.save(ROOT/'layer-sheet.png')
    allowed=set(palette);checks=[]
    tree_rows=[];tree_dir=ROOT/'trees';tree_dir.mkdir(exist_ok=True)
    tree_sheet=Image.new('RGBA',(768,4*328),'#514e59')
    actor=Image.open(f.style.CHAR).convert('RGBA')
    names=('키 큰 활엽수','낮게 퍼진 활엽수','어린나무','키 큰 침엽수','작은 침엽수','고사목','그루터기')
    for i,(key,parts) in enumerate(trees.catalogue().items()):
        asset=trees.merged(parts);asset.save(tree_dir/f'{key}.png')
        parts[0].save(tree_dir/f'{key}-trunk.png')
        if parts[1].getbbox():parts[1].save(tree_dir/f'{key}-crown.png')
        assert not({p[:3] for p in asset.get_flattened_data() if p[3]}-allowed),key
        assert not(set(asset.getchannel('A').get_flattened_data())-{0,255}),key
        x=i%2*384;y=i//2*328;baseline=y+300
        line(tree_sheet,[(x+8,baseline),(x+376,baseline)],'#74717b')
        tree_sheet.alpha_composite(asset,(x+144,baseline-asset.height))
        tree_sheet.alpha_composite(actor,(x+2,baseline-124))
        ImageDraw.Draw(tree_sheet).text((x+12,baseline+8),f'{names[i]} · {asset.height}px',font=font,fill='#fdf3ed')
        tree_rows.append({'id':key,'pixels':list(asset.size),'groundPivotPixels':[asset.width//2,asset.height],
                          'image':f'trees/{key}.png','trunk':f'trees/{key}-trunk.png',
                          'crown':f'trees/{key}-crown.png' if parts[1].getbbox() else None})
    tree_sheet.save(ROOT/'tree-sheet.png')
    tree_sheet.crop((0,0,768,328)).save(ROOT/'tree-height-comparison.png')
    for name,im in [(n,i) for n,_,i in bg]+list(ts.items())+[
            ('rear-wall',rear_wall_tile()),('structural-wall',wall_section)]:
        unexpected={p[:3] for p in im.get_flattened_data() if p[3]}-allowed
        assert not unexpected,(name,unexpected)
        assert not(set(im.getchannel('A').get_flattened_data())-{0,255}),name
        checks.append(name)
    for name,_,im in bg:
        assert im.crop((0,0,1,H)).tobytes()==im.crop((W-1,0,W,H)).tobytes(),name
    assert strip.crop((0,0,1,128)).tobytes()==strip.crop((511,0,512,128)).tobytes()
    for name in ('deep-rock','subsoil'):
        im=ts[name];assert im.crop((0,0,1,128)).tobytes()==im.crop((127,0,128,128)).tobytes()
        assert im.crop((0,0,128,1)).tobytes()==im.crop((0,127,128,128)).tobytes()
    info={'nativeTile':[128,128],'nativePreview':[768,H],'paletteChecked':checks,'actorPixelsPreserved':True,
          'trees':tree_rows,
          'alpha':'binary','layers':[{'file':f'layers/{n}.png','parallax':r} for n,r,_ in bg],
          'gif':{'sampleFps':20,'sampleCount':100,'encodedFrames':encoded_count,'durationSeconds':5,
                 'decodedSamplesVerified':True,'kind':'Python art composite, not Unity capture'},
          'unityImported':False,'seams':'grass strip 512px repeats; subsoil and deep-rock repeat in both axes'}
    (ROOT/'manifest.json').write_text(json.dumps(info,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    (ROOT/'README.md').write_text('''# 땅과 배경 레이어

실제 캐릭터 원본과 시설을 합성한 원화 미리보기입니다. Unity 실행 캡처가 아닙니다.

- 지면 128×128: 이어지는 잔디/흙 4조각, 좌·우 절벽, 지하 흙, 암반 8개 PNG.
- 2026-12-03: 기존 지면을 수정. 연속 흙바탕 위에 겹친 파단면, 짧은 침식 홈, 가늘어지는 뿌리를 작화. 다른 에셋의 지면/장식 분리와 표면 명암을 참고하되 외부 이미지 픽셀은 사용하지 않음.
- ground-refinement-comparison.png: 수정 전/후 지면 2배 비교. ground-character-detail-3x.png: 실제 캐릭터와 지면 3배 확대.
- 명암 분리: 자원 나무의 원래 명암을 유지. 뒤벽은 밝은 중성 회색으로 조정. 흙의 넓은 음영은 중간색으로 압축. 원본 캐릭터/시설/개별 나무는 유지.
- 지면에 따로 박힌 회색 돌은 제거. 흙면과 뿌리만 유지.
- 팔레트·알파·타일 가장자리 검사는 표현 품질에 대한 사용자 승인을 뜻하지 않음.
- 실내 뒤벽 rear-wall.png와 앞쪽 구조벽 structural-wall.png는 별도 명암으로 분리. 합성에서 구조벽 안쪽에 접촉 그림자 적용.
- 잔디 4조각은 번호순으로 512px 반복. 지하 흙/암반은 양축 반복.
- 배경4층: 하늘/먼 능선/중간 숲/가까운 숲. 자원 나무(edge-trees)는 별도 전경이며 지면과 동일 1.0x 이동. 원본 색과 대비 유지.
- trees/: 활엽수2종/어린나무/침엽수2종/고사목/그루터기 7종. 별도 치수로 작화하며 확대축소하지 않았습니다. 줄기와 수관 PNG 분리.
- 사용자 base32/dyes48 팔레트, 이진 알파, 원본 픽셀 격자. 흐림 효과 없음.
- 광원은 좌측 상단. 원경은 밝고 대비가 낮으며, 전경은 어둡고 선명함.
- GIF는 정수 픽셀 위치에서 거리별 시차 이동을 보여주는 20fps·5초 합성입니다.
- 기존 게임 PPU, 셀 크기, 지형 충돌, 계절/날씨와 연결하지 않았습니다. Unity 적용 시 논리 지형과 표시 정의의 경계를 유지해야 합니다.

![합성](preview.png)
![시차](parallax-preview.gif)
![타일](tile-sheet.png)
![레이어](layer-sheet.png)
![나무](tree-sheet.png)
''',encoding='utf-8')
    print(json.dumps(info,ensure_ascii=False))

if __name__=='__main__':main()
