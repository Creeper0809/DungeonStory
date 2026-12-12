"""Build native-density grove cutouts from the existing forest's pixels and palette.

No resampling/blur: shorter trees crop the upper trunk; new crown boundaries use
overlapping pixel clusters sampled from the authored canopy. Output stays RGBA8.
"""
from pathlib import Path
import random
import math
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[2]
source = Image.open(ROOT / 'Assets/Art/Environment/PixelSet/TerrainDepth__layers__near-forest.png').convert('RGBA')
OUT = ROOT / 'Assets/Art/Environment/ForestDetails/Groves'
OUT.mkdir(parents=True, exist_ok=True)
palette = set(source.getdata())

for index, (centre, height, crown_width) in enumerate([(100, 768, 560), (700, 680, 512), (1310, 592, 448),
                                                     (700, 752, 576), (1310, 648, 520), (100, 560, 432)]):
    rng = random.Random(6207 + index)
    width = 640
    top = 768 - height
    tree = Image.new('RGBA', (width, height))
    # Preserve the authored trunk/branches at their original pixel size.
    for y in range(height):
        sy = y + top
        for x in range(width):
            sx = centre + x - width // 2
            if 0 <= sx < source.width and sy < 726:
                tree.putpixel((x, y), source.getpixel((sx, sy)))
    # Trim crossing branches outside a tree's own envelope, with roots buried by terrain.
    mask = Image.new('L', tree.size)
    draw = ImageDraw.Draw(mask)
    draw.polygon([(320-crown_width//2,0), (320+crown_width//2,0), (390,height-65),
                  (410,height-1), (230,height-1), (250,height-65)], fill=255)
    alpha = tree.getchannel('A')
    from PIL import ImageChops
    tree.putalpha(ImageChops.multiply(alpha, mask))
    # An irregular crown, not a cropped horizontal strip. All colors come from
    # opaque leaf pixels in the source canopy; the patch texture is unchanged.
    crown = Image.new('L', tree.size)
    d = ImageDraw.Draw(crown)
    cw = crown_width
    lobes = [(320,155,cw*.34,108)]
    # Asymmetric tiers with small stepped leaf clusters on their perimeter.
    # Avoid a single broad ellipse: it reads like a mushroom at gameplay zoom.
    for count, spread, row in [(3,.20,67), (5,.37,139), (4,.30,208)]:
        for n in range(count):
            cx = 320 - cw*spread + n*2*cw*spread/(count-1)
            lobes.append((int(cx)+rng.randint(-15,15), row+rng.randint(-21,21),
                          rng.randint(57,84), rng.randint(39,60)))
    for cx,cy,rx,ry in lobes:
        points=[]
        for n in range(40):
            angle=n*math.tau/40
            radius=rng.uniform(.88,1.08)
            points.append((int(cx+math.cos(angle)*rx*radius)//2*2,
                           max(2,int(cy+math.sin(angle)*ry*radius)//2*2)))
        d.polygon(points,fill=255)
    for y in range(290):
        for x in range(width):
            if not crown.getpixel((x,y)):
                if y < 105: tree.putpixel((x,y),(0,0,0,0))
                continue
            sx = (x + index*211) % source.width
            sy = (y + index*7) % 67
            color = source.getpixel((sx,sy))
            if color[3] == 0: color = source.getpixel((sx,0))
            if color[3] == 0: color = (81,120,130,255)
            tree.putpixel((x,y),color)
    # Opaque source base ends before its flat ground band. Keep the root naturally
    # hidden by foreground clipping rather than copying the original horizontal hill.
    assert {c for c in tree.getdata() if c[3]} <= palette
    tree.save(OUT / f'grove-{index+1}.png')
print('wrote 6 native pixel grove variants')
