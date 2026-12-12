"""Native pixel authoring. No generated raster is sampled or resized into these assets."""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont
import json

ROOT = Path(__file__).resolve().parent
PROJECT = ROOT.parents[2]
CHAR = Path('Z:/01_Project/01_Aseprite/작업물_모음/52_전체의상_공통광원/Previews/current_male_legacy128.png')
P = {
 'edge':'#341c1a','deep':'#1d0b0b','wood_d':'#55291b','wood_s':'#7c492e',
 'wood':'#ae6b42','wood_l':'#e4a46c','gold':'#e3ad60',
 'iron_s':'#3f3b3c','iron':'#567d95','silver':'#cdd1d2',
 'stone_s':'#3f3b3c','stone':'#796c6d','stone_l':'#a6a3a4',
 'wall_s':'#34323d','wall':'#514e59','wall_l':'#74717b',
 'cloth_s':'#638267','cloth':'#8ead74','cloth_l':'#b6cb92',
 'linen_s':'#b0a38f','linen':'#d9cbb1','linen_l':'#f2e6cf',
}
def rgba(c): return P.get(c,c)
def canvas(w,h): return Image.new('RGBA',(w,h))
def rect(im,box,c): ImageDraw.Draw(im).rectangle(box,fill=rgba(c))
def poly(im,points,c): ImageDraw.Draw(im).polygon(points,fill=rgba(c))
def line(im,points,c,width=1): ImageDraw.Draw(im).line(points,fill=rgba(c),width=width)
def dot(im,x,y,c): im.putpixel((x,y),tuple(bytes.fromhex(rgba(c)[1:]))+(255,))
def join(*layers):
    result=canvas(*layers[0].size)
    for layer in layers: result.alpha_composite(layer)
    return result

def post(im,x,top,bottom,w=9):
    # Turned cap, left/front light, narrow right plane, square grounded foot.
    poly(im,[(x+2,top),(x+w-3,top),(x+w-1,top+2),(x+w-1,top+6),(x+w-3,top+8),
             (x+w-3,bottom-6),(x+w-1,bottom-3),(x+w-1,bottom),(x,bottom),
             (x,bottom-3),(x+2,bottom-6),(x+2,top+8),(x,top+6),(x,top+2)],'edge')
    rect(im,(x+3,top+8,x+w-4,bottom-5),'wood')
    line(im,[(x+3,top+9),(x+3,bottom-6)],'wood_l')
    rect(im,(x+w-4,top+9,x+w-3,bottom-5),'wood_s')
    poly(im,[(x+2,top+1),(x+w-3,top+1),(x+w-2,top+3),(x+w-2,top+5),(x+1,top+5),(x+1,top+3)],'wood')
    line(im,[(x+2,top+2),(x+w-4,top+2)],'wood_l')
    rect(im,(x+1,bottom-3,x+w-2,bottom-1),'wood_s')
    line(im,[(x+2,bottom-4),(x+w-3,bottom-4)],'wood')

def bed():
    frame=canvas(160,96)
    # Headboard arches slightly; small slats follow its curve.
    poly(frame,[(13,35),(16,29),(23,25),(29,27),(34,33),(34,75),(13,75)],'edge')
    poly(frame,[(15,35),(18,31),(23,28),(28,30),(32,35),(32,72),(15,72)],'wood_s')
    line(frame,[(16,35),(19,32),(23,30),(28,32),(30,35)],'wood_l')
    line(frame,[(22,35),(22,71)],'wood_d')
    rect(frame,(16,39,19,66),'wood')
    rect(frame,(13,72,150,84),'edge')
    rect(frame,(14,73,148,80),'wood')
    line(frame,[(16,73),(146,73)],'wood_l')
    rect(frame,(14,81,148,83),'wood_d')
    line(frame,[(28,77),(46,77),(49,78),(61,78)],'wood_s')
    line(frame,[(98,78),(119,78),(122,77),(133,77)],'wood_s')
    for x in (20,140):
        rect(frame,(x,76,x+2,78),'wood_d');dot(frame,x,76,'gold')
    post(frame,5,20,95,11);post(frame,146,49,95,10)
    bedding=canvas(160,96)
    poly(bedding,[(16,55),(21,51),(143,51),(147,55),(147,70),(143,74),(17,74),(14,70),(14,58)],'edge')
    poly(bedding,[(17,55),(22,53),(142,53),(145,55),(145,65),(16,65)],'linen_l')
    rect(bedding,(16,65,145,71),'linen');line(bedding,[(18,72),(143,72)],'linen_s')
    # Pillow is a soft asymmetric contour, not a rectangular icon.
    poly(bedding,[(20,47),(24,42),(32,40),(43,42),(51,47),(49,54),(42,58),(28,56),(22,53)],'linen_s')
    poly(bedding,[(22,47),(26,44),(32,42),(42,44),(48,47),(46,51),(39,54),(29,53),(24,51)],'linen_l')
    poly(bedding,[(24,51),(30,53),(40,54),(46,51),(48,48),(49,52),(42,56),(28,54)],'linen')
    cover=canvas(160,96)
    poly(cover,[(51,51),(143,51),(147,56),(147,78),(142,80),(131,79),(127,81),(118,79),(111,80),
                (102,79),(96,81),(87,80),(78,81),(70,79),(60,80),(49,78),(48,59)],'cloth_s')
    poly(cover,[(52,53),(141,53),(144,56),(142,61),(54,61),(50,59)],'cloth_l')
    poly(cover,[(51,60),(142,60),(145,64),(145,77),(136,77),(132,76),(127,78),(116,76),
                (111,78),(99,77),(94,79),(81,77),(74,78),(61,76),(51,77)],'cloth')
    poly(cover,[(58,59),(62,59),(60,64),(59,73),(57,77),(56,73)],'cloth_s')
    poly(cover,[(88,61),(91,61),(89,66),(90,74),(87,78),(86,77),(88,72)],'cloth_s')
    poly(cover,[(131,60),(134,61),(132,69),(134,75),(130,78),(129,77),(130,71)],'cloth_s')
    line(cover,[(51,55),(67,55),(70,56),(78,56)],'linen_l')
    # Posts are in front of linen; distinct front layer used for future sleepers.
    front=canvas(160,96);post(front,146,49,95,10)
    return {'bed-frame':frame,'bed-linen':bedding,'bed-cover':cover,'bed-front':front},join(frame,bedding,cover,front)

def table():
    frame=canvas(112,64)
    for x in (13,88):
        poly(frame,[(x,19),(x+10,19),(x+8,57),(x+10,62),(x+9,63),(x-1,63),(x-2,61),(x,57)],'edge')
        poly(frame,[(x+1,22),(x+7,22),(x+5,57),(x+6,61),(x+1,61),(x+2,56)],'wood')
        line(frame,[(x+1,23),(x+2,49)],'wood_l')
        line(frame,[(x+7,24),(x+5,57),(x+7,61)],'wood_s')
    rect(frame,(20,47,91,51),'edge');rect(frame,(22,48,89,49),'wood_s')
    rect(frame,(10,20,101,28),'edge');rect(frame,(12,21,99,25),'wood_s')
    line(frame,[(14,21),(97,21)],'wood');line(frame,[(42,24),(65,24)],'wood_d')
    poly(frame,[(3,8),(108,8),(111,11),(110,18),(107,21),(3,21),(0,18),(0,12)],'edge')
    poly(frame,[(4,9),(106,9),(109,11),(108,14),(3,14),(2,12)],'wood_l')
    rect(frame,(2,15,108,18),'wood');line(frame,[(4,19),(106,19)],'wood_s')
    line(frame,[(14,11),(35,11),(38,12),(57,12)],'wood')
    line(frame,[(74,11),(92,11),(96,12),(103,12)],'wood')
    line(frame,[(8,16),(27,16)],'wood_s');line(frame,[(79,17),(97,17)],'wood_s')
    runner=canvas(112,64)
    poly(runner,[(39,9),(70,9),(71,19),(67,23),(55,35),(44,25),(39,22)],'cloth_s')
    poly(runner,[(41,9),(68,9),(69,17),(66,21),(55,31),(46,23),(41,21)],'cloth')
    line(runner,[(42,10),(67,10)],'cloth_l')
    line(runner,[(42,21),(46,24),(55,32),(64,24),(68,20)],'linen')
    return frame,runner

def chair():
    im=canvas(40,64)
    for x in (3,29): post(im,x,3,63,8)
    poly(im,[(10,8),(15,5),(24,5),(30,8),(30,24),(10,24)],'edge')
    poly(im,[(11,9),(16,7),(24,7),(28,9),(28,21),(11,21)],'wood_s')
    line(im,[(12,10),(17,8),(24,8)],'wood_l')
    for x in (14,20,26):line(im,[(x,12),(x,21)],'wood')
    rect(im,(3,35,36,40),'edge');rect(im,(4,36,35,38),'wood')
    poly(im,[(6,30),(32,30),(35,33),(35,35),(4,35),(4,33)],'cloth_s')
    rect(im,(7,31,31,32),'cloth_l');rect(im,(5,33,33,34),'cloth')
    line(im,[(10,51),(29,51)],'wood_d',3)
    return im

def door():
    frame=canvas(80,144)
    for x in (4,67):
        rect(frame,(x,10,x+9,143),'edge');rect(frame,(x+1,11,x+7,141),'wood_s')
        line(frame,[(x+1,12),(x+1,138)],'wood_l');line(frame,[(x+7,14),(x+7,138)],'wood_d')
        rect(frame,(x-2,133,x+11,143),'edge');rect(frame,(x-1,134,x+10,141),'stone')
        line(frame,[(x,134),(x+9,134)],'stone_l')
    poly(frame,[(1,3),(4,0),(75,0),(78,3),(78,12),(74,15),(5,15),(1,12)],'edge')
    rect(frame,(3,4,76,10),'wood');line(frame,[(5,2),(73,2),(75,3)],'wood_l')
    line(frame,[(4,11),(75,11)],'wood_s',2);line(frame,[(14,7),(31,7),(34,8),(51,8)],'wood_s')
    leaf=canvas(80,144)
    rect(leaf,(14,16,65,143),'edge')
    for i,(x,width) in enumerate(((15,12),(28,12),(41,12),(54,11))):
        rect(leaf,(x,17,x+width-1,141),'wood' if i<3 else 'wood_s')
        line(leaf,[(x,18),(x,139)],'wood_l' if i<3 else 'wood')
        line(leaf,[(x+width-1,18),(x+width-1,141)],'wood_d')
        line(leaf,[(x+4,29+i*7),(x+4,42+i*5),(x+6,48+i*5),(x+5,59+i*5)],'wood_s')
        line(leaf,[(x+5,94),(x+3,101),(x+3,121)],'wood_s')
    for y in (37,110):
        poly(leaf,[(14,y),(52,y),(56,y+3),(52,y+6),(14,y+6)],'edge')
        rect(leaf,(15,y+1,50,y+4),'iron_s');line(leaf,[(16,y+1),(50,y+1)],'iron')
        for x in (18,44):rect(leaf,(x,y+2,x+1,y+3),'silver')
    rect(leaf,(55,76,61,87),'edge');rect(leaf,(56,77,60,85),'iron_s')
    ImageDraw.Draw(leaf).ellipse((54,81,62,91),outline=P['deep'])
    ImageDraw.Draw(leaf).ellipse((55,81,61,89),outline=P['iron'])
    line(leaf,[(55,83),(56,82),(59,82)],'silver')
    return frame,leaf

def wall():
    im=Image.new('RGBA',(32,32),P['wall_s'])
    # Periodic coordinates give seamless brick staggering at both tile boundaries.
    for row in range(-1,3):
        y=row*16;shift=16 if row%2 else 0
        for col in range(-2,3):
            x=col*32+shift
            poly(im,[(x+2,y+1),(x+28,y+1),(x+30,y+3),(x+30,y+13),(x+28,y+14),
                     (x+2,y+14),(x+1,y+12),(x+1,y+3)],'wall')
            line(im,[(x+4,y+2),(x+14,y+2)],'wall_l')
            line(im,[(x+22,y+13),(x+27,y+13),(x+29,y+11)],'wall_s')
    return im

def floor():
    im=canvas(32,16)
    rect(im,(0,0,31,15),'stone_s');rect(im,(0,1,31,11),'stone')
    line(im,[(0,1),(13,1)],'stone_l');line(im,[(17,1),(31,1)],'stone_l')
    line(im,[(15,1),(16,3),(16,11)],'stone_s')
    line(im,[(1,3),(11,3)],'stone_l')
    line(im,[(2,10),(9,10),(11,9)],'stone_s')
    return im

def pillar():
    im=canvas(16,176)
    for row in range(11):
        y=row*16
        poly(im,[(2,y),(13,y),(15,y+2),(15,y+13),(13,y+15),(1,y+15),(0,y+13),(0,y+2)],'stone_s')
        poly(im,[(2,y+1),(12,y+1),(14,y+3),(14,y+12),(12,y+13),(2,y+13),(1,y+11),(1,y+3)],'stone')
        line(im,[(2,y+2),(11,y+2)],'stone_l');line(im,[(1,y+4),(1,y+9)],'stone_l')
    return im

def ceiling():
    im=floor()
    rect(im,(0,10,31,15),'edge')
    rect(im,(0,11,31,13),'wood_s')
    line(im,[(0,11),(31,11)],'wood')
    line(im,[(5,13),(15,13)],'wood_d')
    return im

def main():
    (ROOT/'sprites').mkdir(parents=True,exist_ok=True)
    (ROOT/'layers').mkdir(exist_ok=True)
    layers,b=bed();t,runner=table();f,leaf=door()
    layers.update({'table-frame':t,'table-runner':runner,'door-frame':f,'door-leaf-closed':leaf})
    sprites={'bed':b,'table':t,'table-dressed':join(t,runner),'chair':chair(),
             'door-closed':join(leaf,f),'door-open-frame':f,'wall-repeat':wall(),'floor-repeat':floor(),'ceiling-repeat':ceiling(),'wall-pillar':pillar()}
    for name,im in layers.items(): im.save(ROOT/'layers'/f'{name}.png')
    for name,im in sprites.items(): im.save(ROOT/'sprites'/f'{name}.png')
    source_bytes=CHAR.read_bytes();character=Image.open(CHAR).convert('RGBA')
    assert character.size==(128,128) and character.getbbox()==(31,4,107,124)
    # All pixels including the character are composed at 1x before the entire plate is enlarged.
    scene=Image.new('RGBA',(800,240),P['wall_s'])
    for y in range(32,208,32):
        for x in range(16,784,32):scene.alpha_composite(sprites['wall-repeat'],(x,y))
    for x in range(0,800,32):
        scene.alpha_composite(sprites['floor-repeat'],(x,208))
        scene.alpha_composite(sprites['ceiling-repeat'],(x,16))
    scene.alpha_composite(sprites['wall-pillar'],(0,32));scene.alpha_composite(sprites['wall-pillar'],(784,32))
    scene.alpha_composite(b,(30,112));scene.alpha_composite(sprites['table-dressed'],(320,144))
    scene.alpha_composite(sprites['chair'],(276,144));scene.alpha_composite(sprites['door-closed'],(560,64))
    checks=[]
    for x in (172,405,662):
        scene.alpha_composite(character,(x,84))
        n=0
        for sy in range(128):
            for sx in range(128):
                c=character.getpixel((sx,sy))
                if c[3]==255:
                    assert scene.getpixel((x+sx,84+sy))==c;n+=1
        checks.append({'x':x,'y':84,'unchanged_opaque_pixels':n})
    scene.save(ROOT/'room-native.png')
    scene.resize((1600,480),Image.Resampling.NEAREST).save(ROOT/'room-2x.png')
    font=ImageFont.truetype('C:/Windows/Fonts/malgun.ttf',22)
    small=ImageFont.truetype('C:/Windows/Fonts/malgun.ttf',17)
    board=Image.new('RGBA',(1600,570),'#22272b');board.alpha_composite(scene.resize((1600,480),Image.Resampling.NEAREST),(0,50))
    d=ImageDraw.Draw(board);d.text((24,12),'Python 직접 작화 · 실제 캐릭터 원본 · 전체 동일 2배 확대',font=font,fill='#fdf3ed')
    d.text((24,542),'침대 안쪽 132px   ·   식탁 56px 높이   ·   문 내부 128px   |   합성 비교판 / Unity 미적용',font=small,fill='#cdd1d2')
    board.save(ROOT/'preview.png')
    atlas=Image.new('RGBA',(1152,720),'#22272b');ad=ImageDraw.Draw(atlas)
    for index,(key,label) in enumerate([('bed','침대'),('table-dressed','식탁'),('door-closed','문'),('chair','의자'),('wall-repeat','벽지 반복'),('floor-repeat','바닥 반복')]):
        x=(index%3)*384;y=(index//3)*360;im=sprites[key]
        if key=='wall-repeat':
            patch=canvas(128,128)
            for py in range(0,128,32):
                for px in range(0,128,32):patch.alpha_composite(im,(px,py))
            im=patch
        elif key=='floor-repeat':
            patch=canvas(128,16)
            for px in range(0,128,32):patch.alpha_composite(im,(px,0))
            im=patch
        atlas.alpha_composite(im.resize((im.width*2,im.height*2),Image.Resampling.NEAREST),(x+(384-im.width*2)//2,y+60+(280-im.height*2)//2))
        ad.text((x+24,y+14),label,font=font,fill='#fdf3ed')
    atlas.save(ROOT/'asset-sheet-2x.png')
    imported=PROJECT/'Assets/Art/Characters/Aseprite'
    manifest=json.loads((imported/'manifest.json').read_text(encoding='utf-8-sig'))
    allowed=set()
    for key in ('basePath','dyePath'):
        allowed.update(Image.open(imported/manifest['palettes'][key]).convert('RGB').get_flattened_data())
    results=[]
    for group in ('sprites','layers'):
        for path in sorted((ROOT/group).glob('*.png')):
            im=Image.open(path).convert('RGBA');colors=im.getcolors(im.width*im.height)
            bad=sum(n for n,c in colors if c[3] and c[:3] not in allowed)
            partial=sum(n for n,c in colors if c[3] not in (0,255))
            assert bad==partial==0,(path,bad,partial)
            results.append(dict(file=str(path.relative_to(ROOT)),size=list(im.size),colors=len({c[:3] for n,c in colors if c[3]}),off_palette=bad,partial_alpha=partial))
    assert CHAR.read_bytes()==source_bytes
    # Seam checks use the repeating source, no transformed tile or shader padding.
    tile=sprites['wall-repeat']
    assert all(tile.getpixel((0,y))==tile.getpixel((31,y)) for y in range(32))
    assert all(tile.getpixel((x,0))==tile.getpixel((x,31)) for x in range(32))
    report=dict(source=str(CHAR),source_size=list(character.size),character_bbox=list(character.getbbox()),
                character_placements=checks,palette_size=len(allowed),assets=results,wall_edges_equal=True,
                image_generation_used=False,unity_applied=False)
    (ROOT/'checks.json').write_text(json.dumps(report,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    print(json.dumps({'assets':len(results),'off_palette':0,'partial_alpha':0,'character_copies':checks,'wall_edges_equal':True}))

if __name__=='__main__':main()
