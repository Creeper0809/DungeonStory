"""Hand-authored pixel revision. Furniture stays at character pitch; doors occupy partitions."""
from pathlib import Path
import importlib.util
import json
from PIL import Image, ImageDraw, ImageFont

ROOT=Path(__file__).resolve().parent
spec=importlib.util.spec_from_file_location('v1',ROOT.parent/'PixelFacilitiesV1/draw_facilities.py')
v1=importlib.util.module_from_spec(spec);spec.loader.exec_module(v1)
P=v1.P
canvas,rect,poly,line,dot,join=v1.canvas,v1.rect,v1.poly,v1.line,v1.dot,v1.join

def turned_post(im,x,y,end,width):
    poly(im,[(x+3,y),(x+width-4,y),(x+width-1,y+3),(x+width-1,y+8),
             (x+width-3,y+11),(x+width-3,end-9),(x+width-1,end-5),
             (x+width-1,end),(x,end),(x,end-5),(x+2,end-9),(x+2,y+11),(x,y+8),(x,y+3)],'edge')
    poly(im,[(x+3,y+1),(x+width-4,y+1),(x+width-2,y+4),(x+width-2,y+7),
             (x+width-4,y+9),(x+2,y+9),(x+1,y+7),(x+1,y+4)],'wood')
    line(im,[(x+3,y+2),(x+width-5,y+2),(x+width-3,y+4)],'wood_l')
    rect(im,(x+2,y+7,x+width-3,y+9),'wood_s')
    rect(im,(x+3,y+12,x+width-4,end-10),'wood')
    line(im,[(x+3,y+13),(x+3,end-11)],'wood_l')
    line(im,[(x+width-4,y+13),(x+width-4,end-10)],'wood_s')
    for yy in (y+11,y+17,end-13):
        rect(im,(x+1,yy,x+width-2,yy+2),'wood_s')
        line(im,[(x+2,yy),(x+width-4,yy)],'wood_l')
    poly(im,[(x+3,end-9),(x+width-4,end-9),(x+width-2,end-4),(x+width-2,end-1),(x+1,end-1),(x+1,end-4)],'wood_s')
    line(im,[(x+3,end-8),(x+2,end-4),(x+width-4,end-4)],'wood')

def bed():
    back=canvas(160,96)
    poly(back,[(12,36),(16,26),(22,21),(27,20),(34,23),(39,30),(39,77),(12,77)],'edge')
    poly(back,[(15,36),(18,28),(23,24),(27,23),(32,26),(36,32),(36,72),(15,72)],'wood')
    poly(back,[(19,37),(22,31),(27,29),(32,33),(33,68),(19,68)],'wood_d')
    poly(back,[(21,38),(24,34),(27,32),(30,35),(30,65),(21,65)],'wood_s')
    line(back,[(16,35),(20,28),(26,25),(32,28)],'wood_l')
    line(back,[(24,38),(23,48),(25,55),(24,61)],'wood')
    poly(back,[(13,73),(148,73),(150,77),(149,85),(14,85),(12,82)],'edge')
    rect(back,(14,74,147,77),'wood_l');rect(back,(14,78,148,82),'wood')
    line(back,[(15,83),(147,83)],'wood_d')
    for x in (24,132):
        rect(back,(x,77,x+6,82),'wood_s');rect(back,(x+1,78,x+4,80),'wood_d');dot(back,x+1,78,'gold')
    line(back,[(40,79),(51,79),(55,80),(72,80)],'wood_s')
    line(back,[(91,79),(105,79),(109,78),(118,78)],'wood_s')
    turned_post(back,3,14,95,13);turned_post(back,144,48,95,12)
    linen=canvas(160,96)
    poly(linen,[(16,55),(21,50),(140,50),(146,54),(147,69),(143,74),(19,74),(15,71)],'edge')
    poly(linen,[(18,55),(23,52),(139,52),(144,55),(144,61),(18,61)],'linen_l')
    poly(linen,[(17,61),(144,61),(144,69),(141,71),(20,71),(17,69)],'linen')
    line(linen,[(20,70),(140,70)],'linen_s')
    for x in range(22,141,12):line(linen,[(x,67),(x+3,67)],'linen_s')
    # Pillow corners pull inward; highlight occupies a broad lit plane.
    poly(linen,[(19,47),(23,39),(31,35),(42,37),(53,44),(52,50),(44,58),(30,57),(22,53)],'linen_s')
    poly(linen,[(21,46),(25,41),(32,38),(41,40),(49,45),(48,49),(42,54),(31,53),(24,50)],'linen_l')
    poly(linen,[(24,50),(32,53),(42,54),(49,47),(50,50),(43,56),(30,55)],'linen')
    line(linen,[(23,42),(25,45),(28,46)],'linen');line(linen,[(44,48),(47,48),(49,46)],'linen_s')
    cover=canvas(160,96)
    poly(cover,[(53,51),(68,49),(92,50),(113,49),(140,51),(146,56),(146,79),(142,82),
                (132,81),(124,83),(113,81),(103,82),(91,80),(80,82),(69,80),(57,82),(49,78),(49,58)],'cloth_s')
    poly(cover,[(54,53),(69,51),(91,52),(113,51),(138,53),(143,56),(141,60),(55,61),(51,58)],'cloth_l')
    poly(cover,[(52,61),(64,60),(84,61),(104,60),(126,61),(141,60),(144,65),(143,77),
                (132,78),(124,80),(113,78),(103,79),(92,77),(80,79),(68,77),(57,79),(51,77)],'cloth')
    # Non-repeating folds: tension at the mattress edge opens into hanging planes.
    poly(cover,[(61,60),(66,60),(62,66),(61,74),(57,79),(55,78),(58,70)],'cloth_s')
    poly(cover,[(66,61),(69,61),(65,67),(63,75),(62,76),(63,67)],'cloth_l')
    poly(cover,[(93,61),(98,61),(96,67),(99,74),(103,79),(98,78),(93,73),(92,67)],'cloth_s')
    poly(cover,[(125,61),(130,61),(128,68),(130,75),(126,80),(123,79),(125,73)],'cloth_s')
    line(cover,[(53,54),(66,53),(79,54),(91,54)],'linen')
    line(cover,[(52,75),(57,77),(67,76),(79,78),(91,76),(102,78),(113,77),(124,79),(133,77),(141,77)],'linen_s')
    front=canvas(160,96);turned_post(front,144,48,95,12)
    return {'bed-frame':back,'bed-linen':linen,'bed-cover':cover,'bed-front':front},join(back,linen,cover,front)

def table():
    im=canvas(112,64)
    for x in (12,87):
        poly(im,[(x,18),(x+13,18),(x+11,28),(x+8,34),(x+8,53),(x+12,59),(x+11,63),
                 (x-3,63),(x-4,59),(x,53),(x+1,35),(x-1,28)],'edge')
        poly(im,[(x+1,22),(x+10,22),(x+8,29),(x+5,35),(x+5,54),(x+9,60),(x-1,60),(x+2,53),(x+3,34)],'wood')
        line(im,[(x+1,23),(x+2,29),(x+4,34),(x+3,53),(x,58)],'wood_l')
        line(im,[(x+9,24),(x+7,30),(x+6,35),(x+6,54),(x+9,59)],'wood_s')
        rect(im,(x-1,27,x+10,29),'wood_s');line(im,[(x,27),(x+8,27)],'wood_l')
        rect(im,(x-2,60,x+10,61),'wood_s');line(im,[(x,59),(x+7,59)],'wood_l')
    rect(im,(21,48,91,53),'edge');rect(im,(23,49,89,51),'wood_s');line(im,[(24,49),(87,49)],'wood')
    poly(im,[(9,18),(103,18),(101,29),(83,29),(79,26),(32,26),(28,29),(11,29)],'edge')
    rect(im,(11,20,100,23),'wood');line(im,[(13,21),(97,21)],'wood_l')
    line(im,[(15,25),(27,25),(30,23)],'wood_s');line(im,[(83,24),(96,24)],'wood_s')
    poly(im,[(3,7),(106,7),(111,11),(110,17),(106,20),(3,20),(0,17),(0,11)],'edge')
    poly(im,[(4,8),(104,8),(108,10),(107,12),(4,12),(2,11)],'wood_l')
    rect(im,(2,13,108,16),'wood');line(im,[(5,17),(105,17)],'wood_s');line(im,[(4,18),(106,18)],'wood_d')
    line(im,[(10,10),(24,10),(27,11),(39,11)],'wood')
    line(im,[(77,10),(91,10),(95,11),(101,11)],'wood')
    line(im,[(15,15),(28,15),(31,14),(39,14)],'wood_s')
    line(im,[(80,15),(91,15)],'wood_s')
    runner=canvas(112,64)
    poly(runner,[(43,8),(70,8),(71,15),(69,20),(65,24),(57,37),(49,31),(41,23),(40,15)],'cloth_s')
    poly(runner,[(44,9),(68,9),(69,13),(67,16),(43,16),(42,13)],'cloth_l')
    poly(runner,[(42,16),(67,16),(68,19),(64,23),(57,33),(50,28),(43,22)],'cloth')
    poly(runner,[(46,17),(49,17),(48,23),(53,30),(48,27),(45,22)],'cloth_s')
    line(runner,[(43,22),(49,28),(57,35),(64,24),(68,20)],'linen')
    dot(runner,57,36,'gold')
    return im,runner

def stone_block(im,x,y,w,h,variant=0):
    poly(im,[(x+2,y),(x+w-3,y),(x+w-1,y+2),(x+w-1,y+h-3),(x+w-3,y+h-1),
             (x+1,y+h-1),(x,y+h-3),(x,y+2)],'stone_s')
    poly(im,[(x+2,y+1),(x+w-4,y+1),(x+w-2,y+3),(x+w-2,y+h-4),
             (x+w-4,y+h-3),(x+2,y+h-3),(x+1,y+h-5),(x+1,y+3)],'stone')
    line(im,[(x+3,y+2),(x+w-6,y+2)],'stone_l')
    line(im,[(x+1,y+4),(x+1,y+max(5,h//2))],'stone_l')
    line(im,[(x+w-6,y+h-4),(x+w-3,y+h-6)],'stone_s')
    if variant%3==0 and w>15:line(im,[(x+8,y+1),(x+9,y+3),(x+12,y+4)],'stone_s')

def wall():
    im=Image.new('RGBA',(128,64),P['wall_s'])
    rows=[(-16,[34,46,48]),(0,[42,36,50]),(-22,[52,40,36]),(-6,[38,50,40])]
    for row,(offset,widths) in enumerate(rows):
        for cycle in (-1,0,1):
            x=offset+128*cycle;y=row*16
            for j,w in enumerate(widths):
                poly(im,[(x+2,y+1),(x+w-4,y+1),(x+w-2,y+3),(x+w-2,y+12),
                         (x+w-5,y+14),(x+3,y+14),(x+1,y+12),(x+1,y+4)],'wall')
                # Short disconnected edge highlights, never the same stamp on every stone.
                if (row+j)%2==0:line(im,[(x+4,y+2),(x+min(w-8,18),y+2)],'wall_l')
                else:line(im,[(x+w-16,y+2),(x+w-6,y+2)],'wall_l')
                line(im,[(x+w-9,y+13),(x+w-5,y+13),(x+w-3,y+11)],'wall_s')
                if j==row%3:line(im,[(x+13,y+2),(x+14,y+4),(x+18,y+5)],'wall_s')
                x+=w
    return im

def floor():
    im=canvas(64,16)
    stone_block(im,-1,0,31,16,1);stone_block(im,29,0,36,16,2)
    return im

def pillar():
    im=canvas(20,176)
    for j in range(11):stone_block(im,0,j*16,20,16,j)
    return im

def partition(opened):
    # The wall runs vertically in the cutaway. A horizontal walker crosses its thickness.
    # x 8..39 = 32 px wall depth; opening y 40..175 = 136 px clear height.
    rear=canvas(48,176);front=canvas(48,176);leaf=canvas(48,176)
    for yy in (0,16):stone_block(rear,7,yy,34,16,yy//16)
    stone_block(front,2,30,44,10,1)
    # Recess/hinge housing are narrow side faces, not a frontal doorway pasted on wallpaper.
    rect(rear,(8,40,12,173),'edge');rect(rear,(9,41,11,171),'wood_s')
    line(rear,[(9,42),(9,169)],'wood')
    rect(front,(37,40,40,173),'edge');rect(front,(38,41,39,171),'wood_d')
    if not opened:
        rect(leaf,(13,40,36,174),'edge')
        rect(leaf,(14,41,31,172),'wood_s');rect(leaf,(15,42,20,171),'wood')
        line(leaf,[(15,43),(15,170)],'wood_l')
        line(leaf,[(23,43),(23,169)],'wood_d')
        rect(leaf,(32,42,35,172),'wood_d')
        for y in (61,145):
            rect(leaf,(13,y,36,y+5),'edge');rect(leaf,(14,y+1,34,y+3),'iron_s')
            line(leaf,[(15,y+1),(29,y+1)],'iron');dot(leaf,17,y+2,'silver')
        rect(leaf,(29,103,37,107),'iron_s');line(leaf,[(29,103),(36,103)],'silver')
        line(leaf,[(18,79),(18,91),(20,94)],'wood_d')
    else:
        # Open leaf is turned into the room depth; only its thin edge remains.
        rect(leaf,(40,42,44,172),'edge');rect(leaf,(41,43,43,170),'wood_s')
        line(leaf,[(41,44),(41,168)],'wood')
        for y in (61,145):rect(leaf,(40,y,44,y+3),'iron_s')
    rect(front,(7,174,40,175),'stone_s');line(front,[(8,174),(38,174)],'stone_l')
    return rear,leaf,front

def build_scene(opened=False):
    room=canvas(800,240)
    # Wallpaper is restricted to the two room interiors. No wallpaper under the wall section.
    w=wall()
    for left,right in ((20,552),(600,780)):
        patch=canvas(right-left,176)
        for y in range(0,176,64):
            for x in range(0,patch.width,128):patch.alpha_composite(w,(x,y))
        room.alpha_composite(patch,(left,32))
    for x in range(0,800,64):
        room.alpha_composite(floor(),(x,208));room.alpha_composite(floor(),(x,16))
    # Supporting timber below ceiling, stones at corners and at partition head.
    rect(room,(20,29,779,32),'edge');line(room,[(21,30),(778,30)],'wood')
    room.alpha_composite(pillar(),(0,32));room.alpha_composite(pillar(),(780,32))
    layers,b=bed();t,runner=table()
    room.alpha_composite(b,(30,112));room.alpha_composite(join(t,runner),(320,144))
    room.alpha_composite(v1.chair(),(276,144))
    rear,leaf,front=partition(opened)
    room.alpha_composite(join(rear,leaf,front),(552,32))
    source=Image.open(v1.CHAR).convert('RGBA');checks=[]
    for x in (172,405,662):
        room.alpha_composite(source,(x,84));n=0
        for sy in range(128):
            for sx in range(128):
                c=source.getpixel((sx,sy))
                if c[3]==255:assert room.getpixel((x+sx,84+sy))==c;n+=1
        checks.append(n)
    return room,checks

def main():
    for folder in ('sprites','layers'): (ROOT/folder).mkdir(parents=True,exist_ok=True)
    layers,b=bed();t,runner=table()
    sprites={'bed':b,'table':t,'table-dressed':join(t,runner),'chair':v1.chair(),
             'wall-repeat':wall(),'floor-repeat':floor(),'wall-pillar':pillar()}
    layers.update({'table-frame':t,'table-runner':runner})
    for opened,name in ((False,'closed'),(True,'open')):
        rear,leaf,front=partition(opened)
        layers.update({f'partition-{name}-rear':rear,f'partition-{name}-leaf':leaf,f'partition-{name}-front':front})
        sprites[f'partition-door-{name}']=join(rear,leaf,front)
    for folder,assets in (('sprites',sprites),('layers',layers)):
        for name,im in assets.items():im.save(ROOT/folder/f'{name}.png')
    closed,checks=build_scene();opened,_=build_scene(True)
    closed.save(ROOT/'room-native.png');opened.save(ROOT/'room-open-native.png')
    font=ImageFont.truetype('C:/Windows/Fonts/malgun.ttf',22)
    small=ImageFont.truetype('C:/Windows/Fonts/malgun.ttf',17)
    def panel(scene,title):
        bg=Image.new('RGBA',(1600,550),'#22272b')
        bg.alpha_composite(scene.resize((1600,480),Image.Resampling.NEAREST),(0,46))
        ImageDraw.Draw(bg).text((22,10),title,font=font,fill='#fdf3ed')
        return bg
    panel(closed,'수정: 실제 칸막이 벽체 안에 설치된 문 / Python 직접 작화 · 원본 캐릭터').save(ROOT/'preview.png')
    compare=Image.new('RGBA',(1600,1020),'#22272b')
    old=Image.open(ROOT.parent/'PixelFacilitiesV1/room-native.png').convert('RGBA')
    for y,im,title in ((0,old,'이전: 벽지 앞의 정면 문 · 단순한 가구 명암'),(510,closed,'수정: 방 사이 벽체의 측면 문 · 목재 결합부와 천의 면 보완')):
        compare.alpha_composite(im.resize((1600,480),Image.Resampling.NEAREST),(0,y+30))
        ImageDraw.Draw(compare).text((18,y+3),title,font=small,fill='#fdf3ed')
    compare.save(ROOT/'before-after.png')
    details=Image.new('RGBA',(1200,680),'#22272b');d=ImageDraw.Draw(details)
    # Same exact side-view partition shown in both states; horizontal path is explicit.
    for x,im,title in ((20,closed,'닫힘: 벽 두께 안의 문짝'),(620,opened,'열림: 좌우 통로 개방')):
        crop=im.crop((490,16,630,224)).resize((560,624),Image.Resampling.NEAREST)
        details.alpha_composite(crop,(x,45));d.text((x,10),title,font=font,fill='#fdf3ed')
        if im is opened:
            d.line((x+45,585,x+510,585),fill='#b6cb92',width=3)
            d.polygon([(x+510,585),(x+495,576),(x+495,594)],fill='#b6cb92')
    details.save(ROOT/'door-states.png')
    art= v1.PROJECT/'Assets/Art/Characters/Aseprite'
    manifest=json.loads((art/'manifest.json').read_text(encoding='utf-8-sig'));allowed=set()
    for key in ('basePath','dyePath'):allowed.update(Image.open(art/manifest['palettes'][key]).convert('RGB').get_flattened_data())
    reports=[]
    for group in ('sprites','layers'):
        for path in sorted((ROOT/group).glob('*.png')):
            im=Image.open(path).convert('RGBA');colors=im.getcolors(im.width*im.height)
            bad=sum(n for n,c in colors if c[3] and c[:3] not in allowed)
            partial=sum(n for n,c in colors if c[3] not in (0,255))
            assert bad==partial==0,(path,bad,partial)
            reports.append({'file':str(path.relative_to(ROOT)),'off_palette':bad,'partial_alpha':partial})
    # The open cutaway shows empty space across the wall depth, not background wallpaper.
    assert all(opened.getpixel((x,y))[3]==0 for x in range(565,589) for y in range(74,204))
    assert all(closed.getpixel((x,y))[3]==255 for x in range(565,589) for y in range(74,204))
    report={'assets':reports,'character_opaque_pixels_preserved_per_copy':checks,'door_is_partition':True,
            'open_passage_has_no_wallpaper':True,'opening_height_px':136,'imagegen_used':False,'unity_applied':False}
    (ROOT/'checks.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
    print(json.dumps({'asset_count':len(reports),'off_palette':0,'partial_alpha':0,'character_copies':checks,'open_passage_clear':True}))

if __name__=='__main__':main()
