from pathlib import Path
from PIL import Image,ImageDraw
root=Path(__file__).resolve().parents[2]
pal=list(Image.open(root/'Assets/Art/Characters/Aseprite/shared/Palettes/base32.png').convert('RGB').get_flattened_data())
im=Image.new('RGBA',(32,48));d=ImageDraw.Draw(im)
# Seat height 44 source pixels: two thirds of the table's 67-pixel top.
for x in (7,22):
 d.polygon([(x,9),(x+3,9),(x+3,45),(x-1,45)],fill=pal[2])
 d.rectangle((x,11,x+1,43),fill=pal[18]);d.line([(x,12),(x,42)],fill=pal[19])
d.rectangle((8,31,24,34),fill=pal[16]);d.line([(10,31),(23,31)],fill=pal[19])
d.polygon([(3,6),(6,3),(24,3),(28,6),(28,10),(25,13),(6,13),(3,10)],fill=pal[2])
d.polygon([(4,8),(27,8),(27,10),(24,12),(7,12),(4,10)],fill=pal[16])
d.polygon([(4,6),(7,4),(23,4),(27,6),(24,9),(7,9)],fill=pal[19])
d.line([(7,5),(22,5)],fill=pal[21]);d.line([(8,8),(23,8)],fill=pal[18]);d.line([(11,6),(17,6)],fill=pal[17])
assert {p[:3] for p in im.get_flattened_data() if p[3]}<=set(pal)
path=root/'Assets/Art/Items/WorldProps/dining-stool.png';im.save(path)
print('stool:',im.size,'existing base32 palette, binary alpha')
