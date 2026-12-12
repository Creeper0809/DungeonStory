"""Native-pixel furniture and cutaway room. Source actor pixels are never repainted."""
from pathlib import Path
import json
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parent
PROJECT = ROOT.parents[2]
CHAR = Path('Z:/01_Project/01_Aseprite/작업물_모음/52_전체의상_공통광원/Previews/current_male_legacy128.png')
P = {
    'edge':'#341c1a','deep':'#1d0b0b','wood_d':'#341c1a','wood_s':'#55291b',
    'wood':'#7c492e','wood_l':'#ae6b42','wood_m':'#ae6b42','wood_h':'#e3ad60','gold':'#e3ad60',
    'iron_s':'#3f3b3c','iron':'#796c6d','iron_l':'#a6a3a4','silver':'#cdd1d2',
    'stone_s':'#3f3b3c','stone_d':'#3f3b3c','stone':'#796c6d',
    'stone_m':'#796c6d','stone_l':'#a6a3a4','stone_h':'#cdd1d2',
    'wall_s':'#3f3b3c','wall':'#796c6d','wall_m':'#796c6d','wall_b':'#a6a3a4',
    'wall_joint':'#514e59',
    'cloth_d':'#406942','cloth_s':'#406942','cloth':'#8fc26c','cloth_l':'#8fc26c',
    'linen_s':'#a6a3a4','linen':'#cdd1d2','linen_l':'#fdf3ed',
    'warm_s':'#796c6d','warm':'#796c6d','warm_l':'#a6a3a4',
}

def canvas(w, h): return Image.new('RGBA', (w, h))
def c(color): return P.get(color, color)
def poly(im, pts, color): ImageDraw.Draw(im).polygon(pts, fill=c(color))
def rect(im, box, color): ImageDraw.Draw(im).rectangle(box, fill=c(color))
def line(im, pts, color, width=1): ImageDraw.Draw(im).line(pts, fill=c(color), width=width)
def ellipse(im, box, color): ImageDraw.Draw(im).ellipse(box, fill=c(color))
def dot(im, x, y, color): rect(im, (x, y, x, y), color)
def join(*layers):
    out = canvas(*layers[0].size)
    for layer in layers: out.alpha_composite(layer)
    return out

def finish_contour(im, points):
    """Clip painted details to the authored silhouette and retain its 1px inner boundary."""
    mask=Image.new('L',im.size)
    ImageDraw.Draw(mask).polygon(points,fill=255)
    border=Image.new('RGBA',(1,1),c('edge')).getpixel((0,0))
    for y in range(im.height):
        for x in range(im.width):
            if not mask.getpixel((x,y)):
                im.putpixel((x,y),(0,0,0,0))
            elif any(nx<0 or ny<0 or nx>=im.width or ny>=im.height or not mask.getpixel((nx,ny))
                     for nx,ny in ((x-1,y),(x+1,y),(x,y-1),(x,y+1))):
                im.putpixel((x,y),border)

def cast_on_wall(scene_image, asset, x, y):
    # Only wall-mounted objects cast this nearby, hard shadow onto the rear plane.
    shadow=Image.new('RGBA',asset.size,c('wall_s'))
    shadow.putalpha(asset.getchannel('A'))
    scene_image.alpha_composite(shadow,(x+4,y+5))

def pin(im, x, y):
    rect(im, (x, y, x+3, y+3), 'wood_d')
    line(im, [(x, y), (x+2, y)], 'wood_l')
    dot(im, x+1, y+1, 'wood'); dot(im, x+2, y+2, 'deep')

def grain(im, points, light=False):
    # Deliberate grain groups follow each plank, rather than pixel noise.
    line(im, points, 'wood_m' if light else 'wood_s')

def knot(im, x, y, vertical=False):
    if vertical:
        line(im, [(x,y-6),(x-2,y-3),(x-2,y+2),(x,y+5)], 'wood_s')
        line(im, [(x+2,y-4),(x+3,y-1),(x+3,y+2),(x+1,y+5)], 'wood_l')
        poly(im, [(x,y-2),(x+1,y-1),(x+1,y+2),(x,y+3),(x-1,y)], 'wood_d')
    else:
        line(im, [(x-7,y),(x-3,y-2),(x+2,y-2),(x+6,y)], 'wood_s')
        line(im, [(x-4,y+2),(x+1,y+3),(x+5,y+1)], 'wood_m')
        line(im, [(x-2,y),(x+1,y-1),(x+3,y)], 'wood_d')

def _paint_turned_post(im, x, top, bottom, w):
    poly(im, [(x+4,top),(x+w-5,top),(x+w-2,top+2),(x+w-1,top+5),
              (x+w-2,top+9),(x+w-4,top+12),(x+w-3,top+17),
              (x+w-4,bottom-9),(x+w-1,bottom-5),(x+w-1,bottom),
              (x,bottom),(x,bottom-5),(x+3,bottom-10),(x+2,top+17),
              (x+3,top+12),(x+1,top+9),(x,top+5),(x+1,top+2)], 'edge')
    poly(im, [(x+4,top+1),(x+w-5,top+1),(x+w-3,top+3),(x+w-3,top+7),
              (x+w-5,top+10),(x+3,top+9),(x+1,top+6),(x+2,top+3)], 'wood')
    poly(im, [(x+4,top+2),(x+w-5,top+2),(x+w-4,top+4),(x+2,top+5),(x+3,top+3)], 'wood_l')
    line(im, [(x+4,top+2),(x+6,top+2)], 'wood_h')
    poly(im, [(x+w-3,top+4),(x+w-2,top+5),(x+w-3,top+9),(x+4,top+10),(x+2,top+8)], 'wood_s')
    rect(im, (x+3,top+12,x+w-4,bottom-9), 'wood')
    rect(im, (x+w-5,top+15,x+w-4,bottom-10), 'wood_s')
    line(im, [(x+4,top+19),(x+4,bottom-13)], 'wood_l')
    grain(im, [(x+6,top+23),(x+7,top+31),(x+6,bottom-17)])
    for y in (top+12,top+17,bottom-12):
        rect(im, (x+2,y,x+w-3,y+2), 'wood_d')
        line(im, [(x+2,y),(x+w-5,y)], 'wood_l')
        line(im, [(x+3,y+1),(x+w-4,y+1)], 'wood')
    poly(im, [(x+4,bottom-9),(x+w-5,bottom-9),(x+w-3,bottom-5),
              (x+w-2,bottom-2),(x+1,bottom-2),(x+2,bottom-5)], 'wood_s')
    line(im, [(x+4,bottom-8),(x+2,bottom-4),(x+w-5,bottom-4)], 'wood_l')
    line(im, [(x+3,bottom-3),(x+w-4,bottom-3)], 'wood')

def turned_post(im, x, top, bottom, w=13):
    # Paint each post separately: the old long diagonal silhouette and unmasked
    # highlight rectangles left 1px ledges and exposed strips outside its shaft.
    height=bottom-top+1
    post=canvas(w,height)
    _paint_turned_post(post,0,0,height-1,w)
    end=height-1
    shape=[(4,0),(w-5,0),(w-2,2),(w-1,5),(w-2,9),(w-4,12),
           (w-3,17),(w-3,end-10),(w-1,end-5),(w-1,end),
           (0,end),(0,end-5),(2,end-10),(2,17),(3,12),(1,9),(0,5),(1,2)]
    # Fill the newly straightened shaft before final contour ownership.
    rect(post,(2,18,w-3,end-10),'wood_s')
    rect(post,(3,18,w-5,end-13),'wood')
    # A readable lit front plane, with the darker side left intact.
    if end-14>=19:
        rect(post,(3,19,4,end-14),'wood_l')
    grain(post,[(5,24),(6,32),(5,end-18)])
    rect(post,(2,end-12,w-3,end-10),'wood_s')
    line(post,[(3,end-12),(w-5,end-12)],'wood_l')
    finish_contour(post,shape)
    im.alpha_composite(post,(x,top))

def bed():
    back = canvas(166,106)
    # Back feet end 7 pixels behind the nearer feet on the visible floor plane.
    rect(back, (20,76,25,98), 'wood_d'); rect(back, (147,78,153,98), 'wood_d')
    line(back, [(21,80),(21,96)], 'wood_s')
    poly(back, [(12,46),(16,30),(23,22),(29,19),(36,22),(43,29),
                (47,40),(47,82),(12,82)], 'edge')
    poly(back, [(15,45),(19,32),(25,25),(30,23),(35,26),(40,32),(43,43),
                (43,78),(16,78)], 'wood_s')
    line(back, [(16,43),(20,32),(26,26),(30,25),(35,28),(40,35)], 'wood_l')
    line(back, [(17,43),(22,33),(28,28),(31,28),(37,34)], 'wood')
    poly(back, [(21,44),(25,35),(30,32),(34,35),(38,44),(38,75),(21,75)], 'wood_d')
    poly(back, [(23,44),(26,37),(30,35),(33,38),(35,45),(35,72),(23,72)], 'wood')
    line(back, [(24,45),(27,39),(30,38)], 'wood_m')
    line(back, [(34,44),(34,71)], 'wood_s')
    knot(back,29,56,True)
    poly(back, [(30,36),(31,39),(34,41),(31,43),(30,47),(28,43),(25,41),(28,40)], 'wood_l')
    dot(back,29,41,'gold')
    # The side rail has a carved inset, bevel and a visible right end face.
    poly(back, [(14,82),(150,82),(158,79),(158,92),(150,96),(14,96)], 'edge')
    poly(back, [(15,83),(149,83),(155,81),(155,84),(149,87),(15,87)], 'wood_l')
    rect(back,(15,87,149,93),'wood_s')
    rect(back,(24,88,140,92),'wood_d')
    line(back,[(26,89),(138,89)],'wood')
    line(back,[(26,92),(138,92)],'wood_m')
    poly(back,[(150,87),(156,84),(156,91),(150,94)],'wood_d')
    for x in (18,143):pin(back,x,88)
    grain(back,[(42,85),(56,85),(61,84),(74,84)])
    grain(back,[(94,85),(110,85),(113,84),(130,84)])
    turned_post(back,4,15,105,14)
    turned_post(back,151,55,105,13)

    linen=canvas(166,106)
    poly(linen,[(17,61),(24,54),(144,54),(154,61),(154,76),(149,82),
                (21,82),(16,77)],'edge')
    poly(linen,[(19,61),(25,56),(143,56),(150,61),(147,65),(21,65)],'linen_l')
    poly(linen,[(18,65),(148,65),(151,62),(151,75),(146,79),(21,79),(18,76)],'linen_s')
    poly(linen,[(19,65),(146,65),(146,74),(143,76),(22,76),(19,74)],'linen')
    line(linen,[(21,67),(145,67)],'linen_l')
    line(linen,[(23,78),(143,78)],'warm_s')
    for x in range(25,143,13):
        line(linen,[(x,70),(x+2,71),(x+2,73)],'linen_s')
        line(linen,[(x+3,70),(x+4,70)],'linen_l')
    pillow=canvas(166,106)
    pillow_shape=[(20,49),(21,45),(24,41),(28,38),(32,37),(37,37),(42,39),
                  (48,42),(53,46),(55,49),(56,52),(55,55),(52,58),(48,60),
                  (43,61),(37,60),(31,58),(26,56),(22,53)]
    poly(pillow,pillow_shape,'linen_s')
    poly(pillow,[(22,49),(23,45),(27,41),(32,39),(37,39),(43,41),(49,45),
                 (53,49),(54,52),(52,55),(48,57),(43,58),(37,57),(31,55),(26,53)],'linen')
    poly(pillow,[(24,48),(26,44),(30,41),(35,40),(40,42),(46,45),(50,49),
                 (50,52),(47,54),(42,55),(36,54),(30,52),(26,51)],'linen_l')
    line(pillow,[(26,43),(28,46),(31,47)],'linen_s')
    line(pillow,[(50,49),(48,52),(46,53)],'linen_s')
    finish_contour(pillow,pillow_shape)
    linen.alpha_composite(pillow)

    cover=canvas(166,106)
    cover_shape=[(56,55),(62,54),(70,53),(137,53),(142,54),(146,56),(149,59),
                 (151,63),(151,85),(150,88),(148,90),(144,91),(129,91),(121,90),
                 (113,90),(105,91),(86,91),(78,90),(70,90),(63,91),(54,91),
                 (51,90),(49,88),(48,85),(48,65),(49,61),(51,58)]
    poly(cover,cover_shape,'cloth_s')
    poly(cover,[(57,56),(72,55),(94,56),(116,55),(140,57),(147,61),
                (143,65),(57,66),(52,63)],'cloth_l')
    poly(cover,[(54,64),(73,63),(92,65),(112,63),(135,65),(148,62),
                (148,83),(144,88),(135,86),(125,89),(113,86),(102,88),
                (88,86),(77,88),(64,86),(54,87),(51,84)],'cloth')
    # Folds have 1px accents nested into 2–6px planes, matching the actor's clothing.
    folds=[([(58,64),(62,63),(59,70),(59,79),(55,86),(52,85),(55,77)],
            [(63,64),(65,64),(61,72),(61,78),(58,84),(59,76),(59,71)]),
           ([(77,65),(81,64),(79,69),(78,73),(80,77),(84,80),(82,81),(77,78),(75,73)],
            [(81,66),(83,66),(81,70),(80,73),(82,77),(85,79),(82,78),(78,73)]),
           ([(113,64),(117,64),(113,70),(111,74),(113,78),(122,86),(117,86),(110,81),(107,76),(109,70)],
            [(118,65),(120,65),(116,71),(114,74),(115,78),(122,84),(119,83),(112,77),(112,73)]),
           ([(137,64),(141,63),(139,71),(141,80),(138,87),(134,87),(136,80),(135,72)],
            [(142,65),(143,67),(141,73),(143,79),(141,84),(140,79),(139,72)])]
    for shadow,light in folds: poly(cover,shadow,'cloth_s');poly(cover,light,'cloth_l')
    poly(cover,[(91,83),(97,80),(103,80),(108,84),(111,87),(105,85),(100,83),(95,84)],'cloth_s')
    line(cover,[(92,82),(97,79),(102,79),(106,81)],'cloth_l')
    line(cover,[(54,65),(56,67),(55,71)],'linen_s')
    # Hem remains inside a calm silhouette; bright zigzags no longer replace its edge.
    poly(cover,[(52,84),(62,86),(76,85),(89,87),(104,87),(115,86),(128,87),
                (141,87),(147,83),(147,88),(143,89),(130,89),(121,88),(112,88),
                (104,89),(87,89),(78,88),(69,88),(62,89),(55,89),(52,87)],'cloth_s')
    for start,end in ((56,62),(67,73),(88,94),(99,105),(116,122),(132,138)):
        line(cover,[(start,86),(end,86)],'linen_s')
    # A stitched diamond motif establishes scale without all-over noise.
    for x,y in ((95,72),(95,78),(92,75),(98,75)):
        poly(cover,[(x,y-1),(x+1,y),(x,y+1),(x-1,y)],'linen_s')
    line(cover,[(55,58),(70,57),(81,58),(94,58)],'linen_l')
    line(cover,[(57,60),(72,59),(87,60),(97,60)],'linen_s')
    # Folded top sheet follows the mattress depth.
    poly(cover,[(53,58),(56,56),(59,56),(57,64),(54,69),(51,69),(52,64)],'linen')
    line(cover,[(55,58),(54,64),(52,67)],'linen_l')
    finish_contour(cover,cover_shape)
    front=canvas(166,106);turned_post(front,151,55,105,13)
    return {'bed-frame':back,'bed-linen':linen,'bed-cover':cover,'bed-front':front},join(back,linen,cover,front)

def table():
    wood=canvas(124,80)
    # Rear legs have a shorter projection onto the floor.
    for x in (25,108):
        rect(wood,(x,28,x+5,71),'edge');rect(wood,(x+1,30,x+3,69),'wood_d')
    for x in (12,96): turned_post(wood,x,28,79,12)
    rect(wood,(23,64,103,69),'edge');rect(wood,(24,65,102,67),'wood_s')
    line(wood,[(25,65),(99,65)],'wood_l')
    grain(wood,[(36,67),(52,67),(56,66),(67,66)])
    poly(wood,[(8,28),(114,28),(112,42),(98,42),(92,38),(34,38),(28,42),(10,42)],'edge')
    poly(wood,[(10,29),(111,29),(109,36),(97,38),(92,35),(33,35),(27,39),(12,39)],'wood')
    line(wood,[(13,36),(27,36),(33,34),(91,34),(98,36),(108,34)],'wood_s')
    line(wood,[(12,30),(109,30)],'wood_l')
    line(wood,[(13,32),(30,32),(33,33),(90,33),(94,32),(106,32)],'wood')
    for x in (16,102):pin(wood,x,34)
    # Top plane is 9px deep; front bevel is a separate 5px plane.
    poly(wood,[(8,13),(115,13),(123,22),(121,28),(116,31),(4,31),(0,27),(0,23)],'edge')
    poly(wood,[(9,14),(114,14),(120,21),(115,23),(5,23),(2,23)],'wood_l')
    line(wood,[(11,15),(35,15)],'wood_h')
    line(wood,[(7,20),(117,20)],'wood')
    line(wood,[(8,21),(116,21)],'wood_m')
    poly(wood,[(2,24),(115,24),(120,22),(120,26),(115,28),(4,28),(2,27)],'wood_l')
    line(wood,[(6,25),(113,25)],'wood_h')
    rect(wood,(5,27,114,29),'wood_s');line(wood,[(7,27),(111,27)],'wood')
    poly(wood,[(116,24),(120,22),(119,27),(116,29)],'wood_d')
    grain(wood,[(15,16),(26,16),(30,17),(40,17)])
    grain(wood,[(82,17),(92,17),(96,16),(108,16)])
    grain(wood,[(9,22),(22,22),(25,21),(33,21)])
    knot(wood,36,18)
    runner=canvas(124,80)
    poly(runner,[(47,14),(77,14),(83,23),(81,31),(73,40),(64,52),(54,44),(44,34),(42,24)],'cloth_d')
    poly(runner,[(48,15),(76,15),(80,21),(79,24),(46,24),(44,23)],'cloth_l')
    poly(runner,[(45,25),(79,25),(79,30),(71,38),(64,48),(56,42),(47,33)],'cloth')
    poly(runner,[(49,25),(52,25),(51,31),(54,38),(61,46),(56,43),(49,36),(47,31)],'cloth_s')
    poly(runner,[(71,25),(74,25),(72,32),(69,37),(67,41),(68,34)],'cloth_s')
    line(runner,[(54,26),(53,31),(56,37)],'cloth_l')
    line(runner,[(45,31),(51,38),(64,50),(74,37),(80,30)],'linen')
    line(runner,[(47,31),(54,39),(64,47),(73,36),(78,30)],'linen_s')
    for x,y in ((56,40),(59,43),(67,44),(70,40)):dot(runner,x,y,'linen_l')
    line(runner,[(64,51),(64,54)],'gold');dot(runner,63,54,'wood_l')
    return wood,runner

def chair():
    im=canvas(46,76)
    for x in (13,38):
        rect(im,(x,44,x+4,68),'edge');line(im,[(x+1,48),(x+1,66)],'wood_s')
    for x in (4,33): turned_post(im,x,43,75,9)
    rect(im,(11,65,36,68),'edge');line(im,[(12,66),(34,66)],'wood')
    for x in (4,35):turned_post(im,x,2,48,9)
    poly(im,[(11,9),(18,5),(27,5),(35,9),(35,15),(11,15)],'edge')
    poly(im,[(12,10),(18,7),(26,7),(33,10),(33,12),(12,12)],'wood')
    line(im,[(14,10),(19,8),(25,8),(30,10)],'wood_l')
    for x in (15,23,30):
        rect(im,(x,14,x+4,39),'edge');rect(im,(x+1,15,x+2,37),'wood')
        line(im,[(x+1,17),(x+1,35)],'wood_l')
    poly(im,[(8,43),(15,38),(37,38),(43,43),(42,50),(8,50)],'edge')
    poly(im,[(10,43),(16,39),(36,39),(40,42),(38,45),(11,45)],'cloth_s')
    poly(im,[(14,42),(18,40),(34,40),(37,42),(34,43),(14,43)],'cloth_l')
    line(im,[(11,46),(38,46)],'cloth_d')
    rect(im,(9,48,40,50),'wood_s');line(im,[(10,48),(38,48)],'wood_l')
    return im

def stone(im,x,y,w,h,variant=0,structural=True):
    if not structural:
        # Seven authored stone faces. Bevels and fractures explain volume; no noise fill.
        v=variant%7
        tl=(2,3,4,2,3,2,4)[v];tr=(3,2,4,3,2,5,3)[v]
        br=(3,4,2,5,3,2,4)[v];bl=(2,3,4,2,5,3,2)[v]
        shape=[(x+tl,y+1),(x+w-tr-1,y+1),(x+w-2,y+tr),
               (x+w-2,y+h-br-1),(x+w-br-1,y+h-2),
               (x+bl,y+h-2),(x+1,y+h-bl-1),(x+1,y+tl)]
        poly(im,shape,'wall')
        # Reserve bright accents for a few exposed chips; the rear wall stays quiet.
        if v in (1,4):
            line(im,[(x+tl+2,y+2),(x+tl+5,y+2)],'wall_b')
        # The lower/right surface turns away from the common upper-left light.
        poly(im,[(x+w-3,y+h-br-4),(x+w-3,y+h-br-1),
                 (x+w-br-2,y+h-3),(x+w-13,y+h-3),
                 (x+w-10,y+h-5),(x+w-6,y+h-5)],'wall_joint')
        if v==0:
            # A chipped upper edge exposes a light, slanting inner face.
            poly(im,[(x+14,y+1),(x+21,y+1),(x+19,y+4),(x+17,y+5)],'wall_joint')
            line(im,[(x+7,y+h-5),(x+12,y+h-6),(x+18,y+h-6)],'wall_joint')
        elif v==1:
            line(im,[(x+w-15,y+h-8),(x+w-11,y+h-9),(x+w-7,y+h-9)],'wall_joint')
        elif v==2:
            # One connected hairline fracture, not disconnected speckling.
            line(im,[(x+w//2,y+h-2),(x+w//2-2,y+h-5),
                     (x+w//2-1,y+h-8),(x+w//2-4,y+h-10)],'wall_joint')
        elif v==3:
            poly(im,[(x+2,y+h-9),(x+6,y+h-8),(x+8,y+h-5),(x+5,y+h-3),
                     (x+3,y+h-3),(x+1,y+h-5)],'wall_joint')
        elif v==4:
            line(im,[(x+8,y+h-7),(x+13,y+h-8),(x+20,y+h-8)],'wall_joint')
        elif v==5:
            poly(im,[(x+w-2,y+6),(x+w-7,y+7),(x+w-9,y+10),
                     (x+w-6,y+12),(x+w-2,y+11)],'wall_joint')
            line(im,[(x+7,y+h-4),(x+12,y+h-4)],'wall_joint')
        else:
            line(im,[(x+9,y+3),(x+10,y+6),(x+13,y+7)],'wall_joint')
        return
    s,base,mid,hi='stone_d','stone','stone_l','stone_l'
    poly(im,[(x+2,y),(x+w-5,y),(x+w-2,y+2),(x+w-1,y+h-4),(x+w-4,y+h-1),
             (x+3,y+h-1),(x,y+h-4),(x,y+3)],s)
    poly(im,[(x+3,y+1),(x+w-6,y+1),(x+w-3,y+3),(x+w-3,y+h-6),
             (x+w-6,y+h-4),(x+3,y+h-3),(x+1,y+h-6),(x+1,y+4)],base)
    # Asymmetric chips and planar patches are authored; no repeated dot noise.
    line(im,[(x+4,y+2),(x+w-8,y+2),(x+w-5,y+3)],hi)
    line(im,[(x+2,y+4),(x+2,y+7)],hi)
    if variant%3==0:
        poly(im,[(x+4,y+4),(x+12,y+4),(x+9,y+7),(x+5,y+8),(x+3,y+11)],mid)
        poly(im,[(x+w-12,y+h-6),(x+w-8,y+h-10),(x+w-4,y+h-9),(x+w-4,y+h-6)],s)
        line(im,[(x+w-11,y+h-7),(x+w-8,y+h-11),(x+w-5,y+h-10)],mid)
    elif variant%3==1:
        poly(im,[(x+8,y+2),(x+15,y+2),(x+14,y+4),(x+12,y+6),(x+10,y+6)],mid)
        line(im,[(x+7,y+h-4),(x+11,y+h-6),(x+17,y+h-6)],s)
    else:
        poly(im,[(x+w-15,y+4),(x+w-6,y+4),(x+w-4,y+6),(x+w-11,y+7)],mid)
        line(im,[(x+4,y+h-5),(x+8,y+h-5),(x+10,y+h-7)],s)
    if structural:
        line(im,[(x+4,y+2),(x+9,y+2)],'stone_h')
        line(im,[(x+w-5,y+5),(x+w-4,y+h-7)],'warm_s')

def wall():
    im=Image.new('RGBA',(320,128),c('wall_joint'))
    rows=[(-12,22,[44,37,47,32,53,40,36,31]),
          (-33,18,[39,48,34,39,46,35,42,37]),
          (-5,24,[35,45,43,37,52,38,39,31]),
          (-24,20,[42,35,46,37,39,43,36,42]),
          (-8,22,[48,39,34,41,45,32,38,43]),
          (-29,22,[37,46,40,36,43,35,45,38])]
    y=0
    for row,(off,height,widths) in enumerate(rows):
        assert sum(widths)==im.width
        for cycle in (-1,0,1):
            x=off+cycle*im.width
            for j,w in enumerate(widths):
                stone(im,x,y,w,height,row*5+j*3,False);x+=w
        y+=height
    assert y==im.height
    return im

def floor():
    im=canvas(160,36)
    # Surface recedes 24px to the rear wall; front fascia starts at y24.
    rect(im,(0,0,159,23),'warm_s')
    for i,(x,w) in enumerate(((-12,47),(35,43),(78,52),(130,42))):
        poly(im,[(x+9,1),(x+w+7,1),(x+w-2,23),(x-2,23)],'stone')
        line(im,[(x+10,2),(x+w+5,2)],'stone_m')
        line(im,[(x+8,4),(x+1,20)],'stone_l')
        line(im,[(x+1,22),(x+w-4,22)],'stone_l')
        poly(im,[(x+13,9),(x+19,8),(x+23,10),(x+19,11)],'stone_m')
        if i%2:line(im,[(x+w-12,15),(x+w-17,16),(x+w-19,19)],'stone_d')
    for i,x in enumerate((-13,27,67,107,147)):stone(im,x,24,40,12,i)
    line(im,[(0,24),(159,24)],'stone_l')
    return im

def timber_column():
    im=canvas(26,196)
    rect(im,(2,0,23,182),'edge')
    rect(im,(4,0,19,179),'wood_s');rect(im,(5,1,12,179),'wood')
    poly(im,[(5,4),(7,2),(7,25),(6,32),(6,40),(5,41)],'wood_l')
    poly(im,[(5,52),(6,50),(6,77),(5,84)],'wood_l')
    poly(im,[(6,101),(7,108),(7,122),(6,128),(6,151),(5,157),(5,135)],'wood_l')
    rect(im,(20,3,22,180),'wood_d')
    for y in (11,88,141):
        grain(im,[(13,y),(12,y+10),(14,y+16),(13,y+24)])
        grain(im,[(16,y+4),(17,y+12),(16,y+21)],True)
    knot(im,12,61,True);knot(im,16,129,True)
    for y in (42,174):
        rect(im,(0,y,25,y+7),'edge');rect(im,(2,y+1,23,y+5),'wood')
        line(im,[(3,y+1),(21,y+1)],'wood_l');line(im,[(3,y+6),(22,y+6)],'wood_d')
    stone(im,0,182,26,14,0)
    return im

def brace(left=True):
    im=canvas(64,48)
    poly(im,[(0,0),(64,0),(62,6),(45,12),(31,22),(19,35),(13,47),(0,47)],'edge')
    poly(im,[(2,2),(59,2),(48,7),(36,13),(25,23),(15,37),(11,44),(3,44)],'wood_s')
    poly(im,[(3,3),(53,3),(41,9),(30,17),(20,28),(12,42),(4,42)],'wood')
    line(im,[(4,4),(45,4),(32,12),(22,22),(14,35),(11,41)],'wood_l')
    line(im,[(6,17),(17,8),(23,5)],'wood_m')
    line(im,[(6,30),(14,17),(22,10)],'wood_s')
    pin(im,5,7)
    return im if left else im.transpose(Image.Transpose.FLIP_LEFT_RIGHT)

def partition(opened=False):
    """Side-view door, fixed jambs and hinge axis; a 90-degree open leaf shows
    its full face. Extra transparent canvas is not a change in world scale.
    All dimensions below are native pixels; the wall axis remains at x=64.
    """
    rear=canvas(128,196);leaf=canvas(128,196);front=canvas(128,196)
    # Reuse the actual 16x32 structural masonry, without scaling or redrawing.
    # Sprite bottom is 24px below the logical floor; align the repeating courses
    # to that floor so the cropped wall above continues at the identical phase.
    masonry=Image.open(ROOT.parent/'TerrainDepth/tiles/structural-wall.png').convert('RGBA')
    top_phase=(-(rear.height-24)) % masonry.height
    wall_x=(rear.width-masonry.width)//2
    for y in range(63):
        row=(top_phase+y)%masonry.height
        rear.alpha_composite(masonry.crop((0,row,masonry.width,row+1)),(wall_x,y))
    # Jamb, head and sill all fit inside the same structural wall section.
    left=wall_x; right=wall_x+masonry.width-1
    hinge=right-3
    # Hide vertical casing in the open cutaway; retain only the closed side edge.
    for x in (() if opened else (left,right-2)):
        rect(rear,(x,64,x+2,193),'edge')
        line(rear,[(x+1,66),(x+1,191)],'wood')
        line(rear,[(x+1,72),(x+1,184)],'wood_l')
    rect(front,(left,61,right,71),'edge')
    rect(front,(left+1,62,right-1,68),'wood')
    line(front,[(left+1,62),(right-1,62)],'wood_l')
    rect(front,(left+1,69,right-1,70),'wood_s')
    for x in (left+2,right-2):dot(front,x,66,'wood_d')
    line(front,[(left+1,70),(right-1,70)],'deep')
    if opened:
        # The face rotates into the room. Parallel verticals and horizontal
        # rails use the same orthographic projection as furniture and walls.
        rect(leaf,(72,72,121,191),'edge')
        rect(leaf,(73,73,118,189),'wood')
        rect(leaf,(119,74,120,190),'wood_s')
        line(leaf,[(74,73),(117,73)],'wood_l')
        line(leaf,[(73,74),(73,187)],'wood_l')
        # Structural rails surround two recessed solid timber panels.
        for top,bottom in ((79,123),(135,183)):
            rect(leaf,(79,top,112,bottom),'wood_d')
            rect(leaf,(80,top+2,111,bottom-1),'wood_s')
            rect(leaf,(82,top+4,109,bottom-3),'wood')
            line(leaf,[(80,top+2),(80,bottom-2)],'wood_l')
            line(leaf,[(82,bottom-1),(110,bottom-1)],'wood_l')
            for x,shift in ((87,0),(101,3)):
                line(leaf,[(x,top+9+shift),(x,top+18+shift),(x+1,top+22+shift),(x+1,bottom-7)],'wood_s')
            line(leaf,[(96,top+6),(96,bottom-5)],'wood_s')
        line(leaf,[(75,127),(116,127)],'wood_l')
        rect(leaf,(110,126,114,133),'edge')
        rect(leaf,(111,127,113,132),'iron_s')
        line(leaf,[(107,129),(113,129)],'iron_l')
        dot(leaf,107,130,'iron')
        # Translate the opened face with its hinge; never scale its pixels.
        moved=canvas(*leaf.size)
        moved.alpha_composite(leaf,(hinge-72,0))
        leaf=moved
    else:
        # Side face only: one closing seam, no compressed front-facing panels.
        rect(leaf,(left+3,72,hinge,191),'edge')
        rect(leaf,(left+4,73,hinge-1,189),'wood_s')
        line(leaf,[(left+4,74),(left+4,187)],'wood')
        line(leaf,[(left+5,74),(left+5,187)],'wood_l')
        line(leaf,[(hinge-2,75),(hinge-2,188)],'wood_d')
        # Two short opposing handles on the slab side; stay inside wall width.
        for x0,x1 in ((left+2,left+4),(hinge-1,hinge+1)):
            line(leaf,[(x0,128),(x1,128)],'iron_l')
            line(leaf,[(x0,129),(x1,129)],'iron_s')
    # Tiny hinge pins on the jamb edge. Broad hinge faces belong to the open leaf.
    for y in (88,169):
        if opened:
            rect(front,(hinge,y,hinge+3,y+6),'edge')
            rect(front,(hinge+1,y+1,hinge+2,y+5),'iron_s')
            line(front,[(hinge+1,y+1),(hinge+1,y+4)],'iron')
        else:
            line(front,[(hinge+1,y+1),(hinge+1,y+5)],'iron')
            dot(front,hinge+1,y+1,'iron_l')
    # Threshold stays at the doorway; trim its exterior half off the grass.
    sill_left=rear.width//2
    rect(front,(sill_left,193,right,195),'stone_d')
    line(front,[(sill_left+1,193),(right-1,193)],'stone')
    line(front,[(sill_left+1,193),(hinge,193)],'stone_l')
    return rear,leaf,front


def cabinet():
    im=canvas(78,132)
    # Back of the room: inset shelf cavities and a visible right side panel.
    poly(im,[(4,5),(66,5),(75,10),(75,126),(67,131),(5,131)],'edge')
    rect(im,(7,10,65,123),'wood_d')
    poly(im,[(66,10),(73,13),(73,124),(66,128)],'wood_s')
    line(im,[(68,15),(68,121)],'wood_m')
    for y in (6,55,83,124):
        rect(im,(3,y,67,y+5),'edge');rect(im,(4,y+1,66,y+3),'wood')
        line(im,[(5,y+1),(64,y+1)],'wood_l')
        line(im,[(6,y+4),(64,y+4)],'wood_s')
    for x in (7,60):
        rect(im,(x,12,x+4,122),'wood');line(im,[(x,13),(x,120)],'wood_l')
    rect(im,(14,14,57,54),'deep');rect(im,(16,16,55,52),'wood_d')
    rect(im,(14,61,57,81),'deep');rect(im,(16,63,55,79),'wood_d')
    for x in (15,37):
        rect(im,(x,90,x+20,120),'wood_s')
        rect(im,(x+2,92,x+17,117),'wood_d')
        rect(im,(x+3,93,x+15,115),'wood')
        line(im,[(x+4,94),(x+13,94)],'wood_l')
        line(im,[(x+15,95),(x+15,114)],'wood_s')
        grain(im,[(x+7,98),(x+8,106),(x+7,112)])
    for x in (31,39):rect(im,(x,102,x+2,105),'edge');dot(im,x,102,'gold')
    # Earthenware pitcher and stacked bowls.
    ellipse(im,(24,28,38,44),'warm_s');ellipse(im,(27,30,36,41),'wood_d')
    poly(im,[(19,23),(28,23),(27,29),(30,35),(29,46),(25,50),(16,49),(13,45),(14,36),(20,29)],'linen_s')
    poly(im,[(20,25),(25,25),(23,31),(26,38),(25,47),(19,47),(16,44),(17,36),(21,29)],'linen')
    line(im,[(20,26),(21,26),(20,31),(18,35),(18,43)],'linen_l')
    line(im,[(18,24),(27,24)],'linen_l')
    for y in (43,48):
        poly(im,[(37,y),(55,y),(53,y+4),(49,y+6),(42,y+6),(39,y+4)],'linen_s')
        line(im,[(38,y),(54,y)],'linen_l');line(im,[(40,y+2),(52,y+2)],'linen')
    for x,h,col in ((18,10,'gold'),(31,15,'iron'),(44,12,'cloth_s')):
        rect(im,(x,79-h,x+8,78),'edge');rect(im,(x+1,80-h,x+7,77),col)
        line(im,[(x+2,81-h),(x+2,75)],'linen_s');rect(im,(x,78-h,x+8,80-h),'wood_s')
    return im

def lamp():
    im=canvas(40,54)
    for y in range(0,18,5):
        rect(im,(19,y,22,y+4),'wood_d');line(im,[(20,y),(20,y+2)],'gold')
    poly(im,[(19,17),(24,18),(27,22),(34,26),(37,31),(37,34),(3,34),(3,31),(7,26),(15,22)],'edge')
    poly(im,[(19,20),(23,20),(25,24),(32,28),(34,31),(6,31),(9,28),(16,24)],'wood')
    poly(im,[(17,22),(21,21),(21,24),(13,28),(9,30),(8,29)],'gold')
    line(im,[(6,32),(34,32)],'wood_l')
    rect(im,(13,35,27,47),'edge');poly(im,[(15,35),(25,35),(25,44),(22,47),(17,46),(15,43)],'gold')
    rect(im,(16,36,22,43),'wood_h');line(im,[(17,37),(17,41)],'linen_l')
    return im

def shelf():
    im=canvas(108,48)
    for x in (10,84):
        poly(im,[(x,34),(x+10,34),(x+2,47),(x,47)],'edge')
        line(im,[(x+1,36),(x+6,36),(x+1,43)],'wood')
    poly(im,[(4,29),(101,29),(107,33),(105,37),(1,37),(0,34)],'edge')
    poly(im,[(5,30),(100,30),(103,32),(3,32)],'wood_l')
    rect(im,(2,33,104,35),'wood');line(im,[(4,35),(101,35)],'wood_s')
    for x,h,col in ((11,21,'iron'),(19,19,'linen_s'),(26,24,'wood_s'),(34,22,'cloth_s'),(42,18,'gold')):
        rect(im,(x,30-h,x+6,29),'edge');rect(im,(x+1,31-h,x+5,28),col)
        line(im,[(x+2,32-h),(x+2,27)],'linen_s');line(im,[(x+1,34-h),(x+5,34-h)],'linen')
    # Plant masses are shaped clusters with lit upper-left planes.
    poly(im,[(70,20),(93,20),(90,29),(74,29)],'wood_d')
    rect(im,(71,20,92,22),'wood_l');poly(im,[(73,23),(90,23),(87,28),(75,28)],'wood')
    for x,y,flip in ((76,12,0),(86,7,1),(71,4,0),(92,15,1),(81,1,0),(65,15,0)):
        poly(im,[(x,y+3),(x+3,y),(x+8,y+1),(x+10,y+4),(x+7,y+8),(x+2,y+7)],'cloth_d')
        poly(im,[(x+1,y+3),(x+4,y+1),(x+7,y+2),(x+7,y+4),(x+3,y+6)],'cloth_s')
        line(im,[(x+2,y+3),(x+4,y+2),(x+6,y+2)],'cloth')
    return im

def scene(opened=False, actors=True):
    im=canvas(768,272)
    wt=wall()
    for left,right in ((20,558),(606,748)):
        patch=canvas(right-left,172)
        for y in range(0,172,wt.height):
            for x in range(0,patch.width,wt.width):patch.alpha_composite(wt,(x,y))
        im.alpha_composite(patch,(left,36))
        # Contact shadows under ceiling / at rear wall-floor joint.
        rect(im,(left,36,right-1,42),'wall_s')
        rect(im,(left,203,right-1,207),'wall_s')
        line(im,[(left,202),(right-1,202)],'wall')
    for x in range(0,768,160):im.alpha_composite(floor(),(x,208))
    for j,x in enumerate(range(-12,768,38)):stone(im,x,14,38,22,j)
    # Structural outer frame, outside kept transparent.
    for x in (0,748):
        for j,y in enumerate(range(36,232,22)):stone(im,x,y,20,22,j)
    beam=canvas(728,14)
    rect(beam,(0,0,727,13),'edge');rect(beam,(0,2,727,9),'wood_s')
    line(beam,[(1,2),(726,2)],'wood');line(beam,[(1,10),(726,10)],'wood_d')
    for x in range(30,720,93):
        grain(beam,[(x,5),(x+20,5),(x+26,4),(x+43,4)],True)
        grain(beam,[(x+12,8),(x+35,8),(x+39,7),(x+57,7)])
    im.alpha_composite(beam,(20,32))
    im.alpha_composite(brace(),(20,36));im.alpha_composite(brace(False),(494,36))
    im.alpha_composite(brace(),(606,36));im.alpha_composite(brace(False),(684,36))
    # Cast shadows stay on the receiving floor and behind each object.
    poly(im,[(43,216),(177,216),(201,230),(69,231)],'stone_d')
    for x in (34,181):ellipse(im,(x,229,x+17,234),'wall_s')
    poly(im,[(337,221),(430,221),(447,230),(348,231)],'stone_d')
    for x in (335,419):ellipse(im,(x,229,x+16,234),'wall_s')
    ellipse(im,(287,227,330,233),'stone_d');ellipse(im,(649,219,730,229),'stone_d')
    cast_on_wall(im,shelf(),50,77)
    cast_on_wall(im,cabinet().crop((0,0,78,111)),646,92)
    im.alpha_composite(shelf(),(50,77))
    im.alpha_composite(lamp(),(364,40))
    im.alpha_composite(cabinet(),(646,92))
    layers,b=bed();t,r=table()
    im.alpha_composite(b,(30,126))
    im.alpha_composite(chair(),(282,156))
    im.alpha_composite(join(t,r),(323,152))
    rear,leaf,front=partition(opened)
    im.alpha_composite(join(rear,leaf,front),(518,36))
    # Posts overlap the rear wall and floor, supporting the braces in the foreground.
    for x in (4,534,726):im.alpha_composite(timber_column(),(x,36))
    checks=[]
    if actors:
        source=Image.open(CHAR).convert('RGBA')
        for x in (178,425):
            ellipse(im,(x+34,228,x+99,234),'wall_s')
            im.alpha_composite(source,(x,108))
            n=0
            for sy in range(128):
                for sx in range(128):
                    col=source.getpixel((sx,sy))
                    if col[3]==255:
                        assert im.getpixel((x+sx,108+sy))==col
                        n+=1
            checks.append(n)
    return im,checks

def main():
    for name in ('sprites','layers'): (ROOT/name).mkdir(parents=True,exist_ok=True)
    layers,b=bed();t,r=table()
    sprites={'bed':b,'table':t,'table-dressed':join(t,r),'chair':chair(),'wall-repeat':wall(),
             'floor-repeat':floor(),'timber-column':timber_column(),'brace-left':brace(),
             'brace-right':brace(False),'cabinet':cabinet(),'lamp':lamp(),'shelf':shelf()}
    layers.update({'table-frame':t,'table-runner':r})
    for opened,key in ((False,'closed'),(True,'open')):
        rear,leaf,front=partition(opened)
        layers.update({f'door-{key}-rear':rear,f'door-{key}-leaf':leaf,f'door-{key}-front':front})
        sprites[f'partition-door-{key}']=join(rear,leaf,front)
    for folder,items in (('sprites',sprites),('layers',layers)):
        for name,im in items.items():im.save(ROOT/folder/f'{name}.png')
    closed,checks=scene();opened,_=scene(True)
    closed.save(ROOT/'room-native.png');opened.save(ROOT/'room-open-native.png')
    # Keep this preview narrow enough to avoid automatic downscaling in the chat viewer.
    bed_detail=closed.crop((26,122,202,240))
    bed_detail.resize((528,354),Image.Resampling.NEAREST).save(ROOT/'bed-outline-3x.png')
    closed.crop((31,151,58,240)).resize((162,534),Image.Resampling.NEAREST).save(ROOT/'post-outline-6x.png')
    font=ImageFont.truetype('C:/Windows/Fonts/malgun.ttf',21)
    small=ImageFont.truetype('C:/Windows/Fonts/malgun.ttf',17)
    def board(w,h):return Image.new('RGBA',(w,h),'#22272b')
    preview=board(1536,590)
    preview.alpha_composite(closed.resize((1536,544),Image.Resampling.NEAREST),(0,34))
    ImageDraw.Draw(preview).text((20,8),'원본 캐릭터 · 시설 원배율 작화 / 전체 2배 확대',font=font,fill='#f2e6cf')
    preview.save(ROOT/'preview.png')
    wall_detail=board(640,294)
    wall_detail.alpha_composite(wall().resize((640,256),Image.Resampling.NEAREST),(0,34))
    ImageDraw.Draw(wall_detail).text((16,6),'벽돌 원본 320×128 · 가로/세로 2배',font=small,fill='#f2e6cf')
    wall_detail.save(ROOT/'wall-detail-2x.png')
    closed.crop((138,48,458,248)).resize((640,400),Image.Resampling.NEAREST).save(ROOT/'wall-character-2x.png')
    # Crops are whole-scene nearest-neighbour enlargement, never per-object scale changes.
    detail=board(1440,720)
    crop=closed.crop((24,110,384,270))
    detail.alpha_composite(crop.resize((1440,640),Image.Resampling.NEAREST),(0,50))
    ImageDraw.Draw(detail).text((20,12),'침대 · 캐릭터 · 의자 — 같은 픽셀 격자, 4배 확대',font=font,fill='#f2e6cf')
    detail.save(ROOT/'bed-character-detail.png')
    doors=board(692,700)
    for x,im,label in ((20,closed,'닫힘'),(354,opened,'열림')):
        crop=im.crop((533,30,639,246))
        enlarged=crop.resize((crop.width*3,crop.height*3),Image.Resampling.NEAREST)
        doors.alpha_composite(enlarged,(x,40))
        ImageDraw.Draw(doors).text((x,8),label,font=font,fill='#f2e6cf')
    doors.save(ROOT/'door-states.png')
    previous=Image.open(ROOT.parent/'PixelFacilitiesV2/room-native.png').convert('RGBA')
    comparison=board(1600,1100)
    comparison.alpha_composite(previous.resize((1600,480),Image.Resampling.NEAREST),(0,30))
    comparison.alpha_composite(closed.resize((1536,544),Image.Resampling.NEAREST),(32,550))
    d=ImageDraw.Draw(comparison)
    d.text((20,5),'이전',font=small,fill='#f2e6cf');d.text((20,524),'수정',font=small,fill='#f2e6cf')
    comparison.save(ROOT/'before-after.png')
    # Full palettes are read from their source PNGs, not approximated from reference art.
    art=PROJECT/'Assets/Art/Characters/Aseprite'
    manifest=json.loads((art/'manifest.json').read_text(encoding='utf-8-sig'));allowed=set()
    for key in ('basePath','dyePath'):
        allowed.update(Image.open(art/manifest['palettes'][key]).convert('RGB').get_flattened_data())
    actor_colors={px[:3] for px in Image.open(CHAR).convert('RGBA').get_flattened_data() if px[3]}
    records=[]
    for folder in ('sprites','layers'):
        for path in sorted((ROOT/folder).glob('*.png')):
            im=Image.open(path).convert('RGBA');colors=im.getcolors(im.width*im.height)
            bad=sum(n for n,col in colors if col[3] and col[:3] not in allowed)
            partial=sum(n for n,col in colors if col[3] not in (0,255))
            outside_actor=sum(n for n,col in colors if col[3] and col[:3] not in actor_colors)
            assert bad==0 and partial==0,(path,bad,partial)
            # The rear wall uses one neutral from the user's shared palette to
            # reduce value contrast without introducing brown mortar. Props retain source colors.
            wall_only=folder=='sprites' and path.stem=='wall-repeat'
            shared_joint=Image.new('RGB',(1,1),c('wall_joint')).getpixel((0,0))
            masonry_colors={px[:3] for px in Image.open(ROOT.parent/'TerrainDepth/tiles/structural-wall.png').convert('RGBA').get_flattened_data() if px[3]} if 'door-' in path.stem else set()
            unexpected=sum(n for n,col in colors if col[3] and col[:3] not in actor_colors and col[:3] not in masonry_colors
                           and not (wall_only and col[:3]==shared_joint))
            assert unexpected==0,(path,'unexpected non-source color',unexpected)
            records.append({'file':str(path.relative_to(ROOT)),'size':im.size,
                            'off_palette':bad,'partial_alpha':partial,'outside_source_actor_colors':outside_actor})
    open_door=join(*partition(True));closed_door=join(*partition(False))
    assert all(open_door.getpixel((x,y))[3]==0 for x in range(59,67) for y in range(73,185))
    assert all(closed_door.getpixel((x,y))[3]==255 for x in range(59,67) for y in range(73,185))
    frame=join(partition(True)[0],partition(True)[2])
    assert all(frame.getpixel((x,65))[3]==255 for x in range(56,72))
    assert all(frame.getpixel((x,194))[3]==255 for x in range(64,72))
    assert all(frame.getpixel((x,y))[3]==0 for x in range(56,68) for y in range(72,193))
    for im in (closed,opened):
        assert all(im.getpixel((x,0))[3]==0 for x in range(im.width))
    data={'assets':records,'source_actor_opaque_pixels_preserved':checks,'native_actor_scale':1,
          'preview_scale':2,'detail_scale':4,'resampling':'nearest','open_passage_clear':True,
          'door_comparison_scale_xy':[3,3],
          'floor_surface_depth_px':24,'imagegen_used':False,'unity_applied':False,
          'color_reference':'source actor colors for props; shared-palette #514e59 for rear-wall joints'}
    (ROOT/'checks.json').write_text(json.dumps(data,indent=2)+'\n',encoding='utf-8')
    print(json.dumps({'assets':len(records),'off_palette':0,'partial_alpha':0,'actor_pixels':checks,'passage_clear':True}))

if __name__=='__main__':main()
