"""40px workpiece frames on the existing base32 palette, 64 pixels/cell. No resampling."""
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / 'Assets/Art/Items/Workpieces'
OUT.mkdir(parents=True, exist_ok=True)
pal = list(dict.fromkeys(Image.open(ROOT / 'Assets/Art/Characters/Aseprite/shared/Palettes/base32.png').convert('RGBA').get_flattened_data()))
edge, shade, gray, silver, white = pal[2], pal[3], pal[4], pal[6], pal[7]
wood, warm, gold = pal[17], pal[18], pal[19]
atlas = Image.new('RGBA', (160, 160))
for row, kind in enumerate(('sword', 'vase', 'cloth')):
    for stage in range(4):
        im = Image.new('RGBA', (40, 40)); d = ImageDraw.Draw(im)
        if kind == 'sword':
            if stage == 0:
                d.polygon([(7,24),(12,20),(28,20),(32,23),(28,29),(8,29)], fill=edge)
                d.polygon([(9,24),(13,21),(28,21),(30,23),(26,25)], fill=silver)
                d.polygon([(9,25),(26,26),(28,28),(9,28)], fill=gray)
                d.line((7,32,27,32), fill=wood,width=3)
            else:
                end = 29 if stage == 1 else 35
                d.polygon([(9,22),(end-5,19),(end,22),(end-5,26),(9,26)],fill=edge)
                d.polygon([(11,22),(end-5,20),(end-2,22),(11,24)],fill=silver)
                d.polygon([(11,24),(end-2,23),(end-5,25),(11,25)],fill=gray)
                if stage >= 2:
                    d.rectangle((7,19,9,28),fill=edge);d.line((8,20,8,27),fill=gold)
                    d.rectangle((2,23,6,26),fill=edge);d.line((3,24,6,24),fill=wood)
                if stage == 3:
                    d.point((34,22),fill=white);d.line((13,22,28,21),fill=white)
                    d.rectangle((1,23,2,26),fill=gold)
        elif kind == 'vase':
            if stage == 0:
                d.polygon([(9,29),(11,23),(18,19),(25,21),(30,29),(25,32),(14,32)],fill=edge)
                d.polygon([(11,28),(13,24),(19,21),(25,23),(27,28),(22,30),(14,30)],fill=gray)
                d.line((14,24,19,22,23,23),fill=silver,width=1)
            else:
                neck = 20 if stage == 1 else 13
                d.polygon([(15,neck),(25,neck),(24,21),(29,26),(28,31),(24,34),(16,34),(12,31),(11,26),(16,21)],fill=edge)
                d.polygon([(17,neck+2),(23,neck+2),(22,22),(26,26),(26,30),(23,32),(17,32),(14,30),(14,26),(18,22)],fill=silver if stage>=2 else gray)
                d.polygon([(23,22),(26,26),(26,30),(23,32),(22,31),(24,27)],fill=gray)
                d.line((16,26,16,29),fill=white)
                if stage>=2:d.line((16,neck+1,24,neck+1),fill=gray)
                if stage==3:d.arc((14,24,26,30),0,180,fill=pal[26],width=2)
        else:
            if stage==0:
                d.rectangle((8,23,30,31),fill=edge);d.rectangle((10,24,29,29),fill=pal[8])
                d.ellipse((6,23,13,31),fill=edge);d.ellipse((8,25,11,29),fill=pal[10])
                d.line((15,24,28,24),fill=pal[11])
            else:
                d.polygon([(5,20),(30,19),(35,28),(31,33),(8,33),(4,29)],fill=edge)
                d.polygon([(7,21),(29,20),(33,28),(30,31),(9,31),(6,28)],fill=pal[9])
                d.polygon([(7,22),(10,29),(31,29),(30,31),(9,31),(6,28)],fill=pal[8])
                d.line((8,21,28,21,31,26),fill=pal[11])
                if stage>=2:
                    for x in range(10,30,3):d.point((x,28),fill=gold)
                if stage==3:
                    d.polygon([(18,23),(20,21),(22,23),(20,25)],fill=gold)
        # Every stage rests on the same baseline, regardless of its silhouette.
        bounds = im.getbbox()
        aligned = Image.new('RGBA', im.size)
        aligned.paste(im, (0, 35-bounds[3]))
        atlas.paste(aligned,(stage*40,row*40))
for quantity in range(1, 4):
    im = Image.new('RGBA', (40, 40)); d = ImageDraw.Draw(im)
    stones = [(13, 26, 14, 9)] if quantity == 1 else [(4, 27, 15, 9), (20, 27, 15, 9)]
    if quantity == 3: stones += [(11, 18, 17, 11)]
    for x, y, w, h in stones:
        d.polygon([(x,y+3),(x+4,y),(x+w-4,y),(x+w,y+4),(x+w-2,y+h),(x+2,y+h)], fill=edge)
        d.polygon([(x+2,y+3),(x+5,y+1),(x+w-4,y+1),(x+w-2,y+4),(x+w-3,y+h-2),(x+3,y+h-2)], fill=gray)
        d.line([(x+3,y+3),(x+5,y+2),(x+w-5,y+2)], fill=pal[5])
        d.line([(x+w-3,y+5),(x+w-4,y+h-2),(x+4,y+h-2)], fill=shade)
    atlas.paste(im, ((quantity-1)*40, 120))
# Generic wrapped building material for items without their own carried sprite.
im = Image.new('RGBA', (40, 40)); d = ImageDraw.Draw(im)
d.polygon([(6,21),(12,17),(30,18),(34,23),(32,34),(8,34)], fill=edge)
d.polygon([(8,22),(13,19),(29,20),(32,24),(30,32),(10,32)], fill=wood)
d.polygon([(9,22),(13,19),(28,20),(31,23),(11,24)], fill=warm)
d.line((19,20,20,32),fill=gold,width=2); d.line((10,27,31,27),fill=gold)
atlas.paste(im, (120,120))
atlas.save(OUT/'workpieces.png')
print(OUT/'workpieces.png')

# Grounded site furniture, on the same 64 pixels/cell grid as finished facilities.
frames = Image.new('RGBA', (192, 96))
im = Image.new('RGBA', (96, 96)); d = ImageDraw.Draw(im)
# Independently tiled post (8x48), beam (64x6), platform (64x8), and foot (16x6).
d.rectangle((0,48,7,95),fill=edge); d.rectangle((1,48,5,95),fill=wood)
d.line((1,49,1,94),fill=warm);d.line((5,58,5,72),fill=pal[16])
d.rectangle((16,88,79,93),fill=edge);d.rectangle((16,89,79,91),fill=wood)
d.line((16,89,79,89),fill=warm);d.line((34,91,47,91),fill=pal[16])
d.rectangle((16,72,79,79),fill=edge);d.rectangle((16,73,79,76),fill=wood)
d.line((16,73,79,73),fill=warm);d.line((28,76,39,76),fill=pal[16])
for x in (20,74): d.point((x,75),fill=pal[3]);d.point((x,74),fill=pal[5])
d.polygon([(3,82),(11,82),(15,87),(0,87)],fill=edge)
d.polygon([(4,83),(10,83),(12,85),(2,85)],fill=wood)
d.line((4,83,10,83),fill=warm)
frames.paste(im,(0,0))

im = Image.new('RGBA', (96,96));d = ImageDraw.Draw(im)
for x in (24,64):
    d.rectangle((x,85,x+8,95),fill=edge);d.rectangle((x+1,86,x+6,93),fill=pal[16])
for y in (76,81,86):
    d.polygon([(23,y),(68,y),(77,y+4),(20,y+4)],fill=edge)
    d.polygon([(24,y+1),(67,y+1),(73,y+3),(23,y+3)],fill=wood)
    d.line((25,y+1,66,y+1),fill=warm)
    d.line((35,y+3,48,y+3),fill=pal[16])
d.rectangle((20,90,77,93),fill=edge);d.line((22,90,75,90),fill=wood)
for x in (26,67):d.point((x,87),fill=pal[5])
frames.paste(im,(96,0))
frames.save(OUT/'worksite-frames.png')
print(OUT/'worksite-frames.png')
