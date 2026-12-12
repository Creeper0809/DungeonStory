"""Publish grid-aligned facility art, preserving every opaque source pixel.

Definitions/import metadata are applied by FacilityGridAuthoring in Unity.
Runtime never infers occupancy from a texture.
"""
import json
import math
from pathlib import Path
from PIL import Image, ImageDraw
from facility_grid_sources import ROOT, Sources, read, LAYERS

OUT = ROOT / 'Assets/Art/Environment/FacilityGrid'
EVIDENCE = ROOT / 'Artifacts/QA/Runs/2026-12/FacilityGrid'
PPC, SIDE_CLEARANCE = 64, 8


def main():
    entries = read(ROOT/'Assets/Resources/FacilityArtCatalog.asset')['MonoBehaviour']['entries']
    sources = Sources()
    sources.find([e['definition']['guid'] for e in entries] +
        [e[k]['guid'] for e in entries for k in LAYERS if e.get(k, {}).get('fileID')])
    rows, images, slices, reused = [], [], [], {}
    for entry in entries:
        definition = sources.paths[entry['definition']['guid']]
        data = read(definition)['MonoBehaviour']
        cells = data['cells']
        assert entry['pixelsPerCell'] == PPC
        width = max(c['x'] for c in cells) + 1
        height = max(c['y'] for c in cells) + 1
        assert len(cells) == width*height and min(c['x'] for c in cells) == min(c['y'] for c in cells) == 0
        parts = {k:sources.sprite(entry[k])[0] for k in LAYERS if entry.get(k, {}).get('fileID')}
        bounds = [im.getchannel('A').getbbox() for k,im in parts.items() if k != 'activity']
        bounds = [b for b in bounds if b]
        # Solid furniture determines occupancy; flames/drips may extend beyond it.
        floor = entry['floorPixel']
        radius = max(floor['x']-min(b[0] for b in bounds), max(b[2] for b in bounds)-floor['x'])
        target_width = max(width, math.ceil(2*(radius+SIDE_CLEARANCE)/PPC))
        # Keep authored attachments relative to the same floor, with integer pixels.
        # Fractional alpha centres are corrected by at most half a source pixel.
        shift_x = round(target_width*PPC/2 - floor['x'])
        base_y = round(floor['y'])
        solid_top=max(im.height-im.getchannel('A').getbbox()[1]-base_y
            for key,im in parts.items() if key!='activity' and im.getchannel('A').getbbox())
        target_height=max(height,math.ceil((solid_top+entry['mountOffset']['y']*PPC)/PPC))
        low, high = 0, 0
        for im in parts.values():
            b=im.getchannel('A').getbbox()
            if b:
                low=min(low, im.height-b[3]-base_y)
                high=max(high, im.height-b[1]-base_y)
        bottom_padding=max(0, math.ceil(-low/PPC)*PPC)
        canvas_height=max(PPC, math.ceil((high+bottom_padding)/PPC)*PPC)
        canvas_width=target_width*PPC
        all_bounds=[im.getchannel('A').getbbox() for im in parts.values()]
        left=min(b[0]+shift_x for b in all_bounds if b)
        right=max(b[2]+shift_x for b in all_bounds if b)
        horizontal_padding=math.ceil(max(0,-left,right-canvas_width)/PPC)*PPC
        shift_x+=horizontal_padding
        canvas_width+=2*horizontal_padding
        row=dict(id=data['id'], definition=str(definition.relative_to(ROOT)).replace('\\','/'),
            oldCells=cells, width=target_width, height=target_height, pixelsPerCell=PPC,
            floorX=canvas_width/2, floorY=bottom_padding, layers=[])
        for key, im in parts.items():
            shift_y=canvas_height-im.height+base_y-bottom_padding
            b=im.getchannel('A').getbbox()
            if b:
                assert b[0]+shift_x>=0 and b[2]+shift_x<=canvas_width, (data['id'],key,'horizontal overflow')
                assert b[1]+shift_y>=0 and b[3]+shift_y<=canvas_height, (data['id'],key,'vertical overflow')
            aligned=Image.new('RGBA',(canvas_width,canvas_height))
            aligned.paste(im,(shift_x,shift_y))
            if b:
                target=(b[0]+shift_x,b[1]+shift_y,b[2]+shift_x,b[3]+shift_y)
                assert aligned.crop(target).tobytes()==im.crop(b).tobytes()
                if key!='activity':
                    relative_left=target[0]-row['floorX']+target_width*PPC/2
                    relative_right=target[2]-row['floorX']+target_width*PPC/2
                    assert relative_left>=SIDE_CLEARANCE and relative_right<=target_width*PPC-SIDE_CLEARANCE
            token=(im.size, im.tobytes(),canvas_width,canvas_height,shift_x,shift_y)
            if token not in reused:
                name='facility-grid-'+str(len(images))
                reused[token]=name
                images.append(aligned); slices.append(dict(name=name,width=canvas_width,height=canvas_height))
            row['layers'].append(dict(field=key,sprite=reused[token]))
        rows.append(row)
    # Fixed 256px packing slots; each sprite rect remains an integer cell multiple.
    slot=math.ceil(max(max(im.size) for im in images)/64)*64
    columns=16; page_height=math.ceil(len(images)/columns)*slot
    atlas=Image.new('RGBA',(columns*slot,page_height))
    for i,(im,slice_) in enumerate(zip(images,slices)):
        assert im.width<=slot and im.height<=slot
        x,top=(i%columns)*slot,(i//columns)*slot
        atlas.paste(im,(x,top)); slice_.update(x=x,y=page_height-top-im.height)
    OUT.mkdir(parents=True,exist_ok=True); EVIDENCE.mkdir(parents=True,exist_ok=True)
    atlas.save(OUT/'facilities.png')
    (OUT/'manifest.json').write_text(json.dumps(dict(pixelsPerCell=PPC,sideClearancePixels=SIDE_CLEARANCE,
        atlas='facilities.png',sprites=slices,facilities=rows),ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    # Authoring board is explicitly separate from the Unity gameplay captures.
    board=Image.new('RGB',(1024,math.ceil(len(rows)/4)*256),(34,35,40))
    draw=ImageDraw.Draw(board)
    by_name={s['name']:im for s,im in zip(slices,images)}
    for i,row in enumerate(rows):
        x,y=(i%4)*256,(i//4)*256
        for gx in range(0,row['width']*PPC+1,PPC):draw.line((x+16+gx,y+25,x+16+gx,y+217),fill=(65,69,74))
        for gy in range(25,218,PPC):draw.line((x+16,y+gy,x+16+row['width']*PPC,y+gy),fill=(65,69,74))
        for layer in row['layers']:
            if layer['field'] in ('activity','occupiedForeground'):continue
            im=by_name[layer['sprite']]
            board.paste(im,(round(x+16+row['width']*PPC/2-row['floorX']),round(y+217-im.height+row['floorY'])),im)
        draw.text((x+16,y+225),row['id'],fill=(220,217,203))
        draw.text((x+16,y+239),f"{row['width']}x{row['height']} cells / native64",fill=(180,186,172))
    board.save(EVIDENCE/'authoring-grid.png')
    print(f'Aligned {len(rows)} definitions, {len(images)} layers; opaque source pixels preserved.')


if __name__ == '__main__':
    main()
