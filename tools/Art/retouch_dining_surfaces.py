"""Retouch the existing dining sources and their current atlas slices, without resampling."""
import json
from pathlib import Path
from PIL import Image
from facility_aseprite import rebuild_previews

ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / 'Art/Environment/FacilitySet/sprites'


def retouch():
    for key in ('commons-table', 'decorated-table'):
        table = Image.open(SOURCE / key / 'body.png').convert('RGBA')
        # Preserve the end joints and legs; extend only the central plank/brace.
        if table.getbbox()[0] == 34:
            result = Image.new('RGBA', table.size)
            result.paste(table.crop((0, 0, 96, 160)), (-26, 0))
            for x in range(70, 122):
                result.paste(table.crop((90 + (x - 70) % 6, 0, 91 + (x - 70) % 6, 160)), (x, 0))
            result.paste(table.crop((96, 0, 192, 160)), (122, 0))
            result.save(SOURCE / key / 'body.png')
    Image.new('RGBA', (192, 160)).save(SOURCE / 'decorated-table/contents.png')
    for key in ('buffet-counter', 'unattended-buffet'):
        image = Image.open(SOURCE / key / 'body.png').convert('RGBA')
        old_cover = SOURCE / key / 'foreground.png'
        if old_cover.exists():
            cover = Image.open(old_cover).convert('RGBA')
            bounds = cover.getbbox()
            if bounds and bounds[1] >= 96: image.alpha_composite(cover)
        for y in range(87, 96):
            for x in range(31, 162): image.putpixel((x, y), image.getpixel((x, 84)))
        for y in range(96, 100):
            color = image.getpixel((75, y))
            for x in range(31, 162): image.putpixel((x, y), color)
        panel = Image.new('RGBA', image.size)
        panel.paste(image.crop((0, 96, 192, 160)), (0, 96))
        panel.save(SOURCE / key / 'foreground.png')
        image.paste((0, 0, 0, 0), (0, 96, 192, 160))
        image.save(SOURCE / key / 'body.png')
        Image.new('RGBA', image.size).save(SOURCE / key / 'contents.png')
    panel.save(ROOT / 'Assets/Art/Items/WorldProps/buffet-front.png')
    for key in ('commons-table', 'decorated-table', 'buffet-counter', 'unattended-buffet'): rebuild_previews(SOURCE / key)

    folder = ROOT / 'Assets/Art/Environment/FacilityGrid'
    manifest = json.loads((folder / 'manifest.json').read_text(encoding='utf-8-sig'))
    atlas = Image.open(folder / 'facilities.png').convert('RGBA')
    slices = {s['name']: s for s in manifest['sprites']}
    for row in manifest['facilities']:
        keys = {'commons-table': 'commons-table', 'demo-commons-table': 'commons-table',
                'quest:dining-table': 'decorated-table', 'buffet-counter': 'buffet-counter', 'unattended-buffet': 'unattended-buffet'}
        if row['id'] not in keys: continue
        key = keys[row['id']]
        for layer in row['layers']:
            if layer['field'] not in ('body', 'contents', 'foreground'): continue
            rect = slices[layer['sprite']]
            im = Image.open(SOURCE / key / (layer['field'] + '.png')).convert('RGBA')
            # Existing atlas has bottom-aligned 192x128 slices of the 192x160 sources.
            im = im.crop((0, im.height - rect['height'], rect['width'], im.height))
            atlas.paste(im, (rect['x'], atlas.height - rect['y'] - rect['height']))
    atlas.save(folder / 'facilities.png')


if __name__ == '__main__':
    retouch()
    print('Dining sources and current atlas retouched at native pixels; no sprite IDs changed.')
