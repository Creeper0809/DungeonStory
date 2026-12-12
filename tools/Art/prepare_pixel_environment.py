"""Prepare lossless pixel artwork atlases; source art is never modified."""
import json
import re
import sys
import importlib.util
from pathlib import Path
from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / 'Assets/Art/Environment/PixelSet'
CELL_W, CELL_H, WIDTH, ROWS = 192, 160, 2048, 12


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    source = ROOT / 'Art/Environment/FacilitySet'
    manifest = json.loads((source / 'manifest.json').read_text(encoding='utf-8'))
    sprites, images, entries, seen = [], [], [], {}
    for facility in manifest['facilities']:
        asset = ROOT / facility['sourceAsset']
        identity = re.findall(r'^  id: (.*)$', asset.read_text(encoding='utf-8-sig'), re.M)
        if identity != [facility['id']]:
            raise ValueError(f"Definition identity mismatch: {asset}")
        if facility['legacyDefinition']:
            continue
        entry = dict(id=facility['id'], definition=facility['sourceAsset'], pixelsPerCell=64)
        body = Image.open(source / facility['layers']['body']).convert('RGBA')
        bounds = body.getchannel('A').getbbox()
        if not bounds:
            raise ValueError(f"Empty body: {facility['id']}")
        entry.update(floorX=(bounds[0] + bounds[2]) / 2, floorY=body.height - bounds[3])
        entry.update(shadowWidth=round((bounds[2]-bounds[0])*.85)/64 if facility['mount']=='floor' else 0,
                     shadowDepth=8/64 if facility['mount']=='floor' else 0)
        entry['mountY'] = 1 - (bounds[3]-bounds[1])/64 if facility['mount']=='ceiling' else 0
        entry['bedPose'] = facility['artKey'] in ('bed','double-bed','medical-bed')
        entry['activitySource'] = {'area-lamp':2,'wired-worklight':2,'washbasin':3,'water-sprinkler':4,'dungeon-core':5,
                                   'watch-turret':0,'burst-turret':0,'room-guard':0,'shock-plate':0,
                                   'entry-trap':0,'burst-entry-trap':0,'room-discharge-trap':0}.get(facility['artKey'],1)
        entry['activityLiftPixels'] = 1 if facility['group']=='production' else 0
        for layer, relative in facility['layers'].items():
            key = (facility['artKey'], layer)
            if key not in seen:
                image = Image.open(source / relative).convert('RGBA')
                if image.size != (CELL_W, CELL_H):
                    raise ValueError(f'Unexpected layer size: {relative} {image.size}')
                name = facility['artKey'] + '__' + layer
                seen[key] = name
                images.append(image)
                sprites.append(dict(name=name, source=str((source / relative).relative_to(ROOT)).replace('\\','/')))
            entry[layer] = seen[key]
        entries.append(entry)
    columns = WIDTH // CELL_W
    per_page = columns * ROWS
    atlases = []
    for start in range(0, len(images), per_page):
        count = min(per_page, len(images)-start)
        height = ((count+columns-1)//columns) * CELL_H
        atlas = Image.new('RGBA', (WIDTH, height))
        page = start // per_page
        filename = f'facilities-{page}.png'
        rects = []
        for local in range(count):
            index = start + local
            x, top = local % columns * CELL_W, local // columns * CELL_H
            atlas.paste(images[index], (x, top))
            if atlas.crop((x,top,x+CELL_W,top+CELL_H)).tobytes() != images[index].tobytes():
                raise ValueError('Atlas pixel mismatch')
            rects.append(dict(name=sprites[index]['name'], x=x, y=height-top-CELL_H, width=CELL_W, height=CELL_H))
        atlas.save(OUT / filename)
        atlases.append(dict(file=filename, sprites=rects))
    # Terrain and door sprites retain native dimensions and pixel density.
    terrain = []
    terrain_root = ROOT / 'Art/Environment/TerrainDepth'
    sources = list((terrain_root/'tiles').glob('*.png')) + list((terrain_root/'layers').glob('*.png')) + list((terrain_root/'trees').glob('*.png'))
    sources += list((ROOT/'Art/Environment/PixelFacilitiesV3/layers').glob('door-*.png'))
    sources += [ROOT/'Art/Environment/PixelFacilitiesV3/sprites'/n for n in ('floor-repeat.png','partition-door-closed.png','partition-door-open.png')]
    for path in sorted(sources):
        relative = path.relative_to(ROOT / 'Art/Environment')
        filename = '__'.join(relative.parts)
        image = Image.open(path).convert('RGBA')
        if path.stem == 'near-meadow':
            # Keep the ground pivot and native pixels; omit empty sky from this low layer.
            image = image.crop((0,image.getbbox()[1],image.width,image.height))
        image.save(OUT/filename)
        rects=[]
        split = path.name in ('rear-wall.png','floor-repeat.png')
        for x in range(0,image.width,64) if split else [0]:
            width=min(64,image.width-x) if split else image.width
            rects.append(dict(name=path.stem + (f'-{x//64}' if split else ''),x=x,y=0,width=width,height=image.height))
        if path.parent.name == 'tiles' and (path.stem.startswith('grass-soil-') or path.stem in ('subsoil','deep-rock')):
            rects = [dict(name=path.stem+f'-{x//64}-{top//64}', x=x, y=image.height-top-64, width=64, height=64)
                     for top in range(0,image.height,64) for x in range(0,image.width,64)]
        terrain.append(dict(file=filename, source=str(path.relative_to(ROOT)).replace('\\','/'), sprites=rects))
    wall = Image.open(terrain_root/'tiles/structural-wall.png').convert('RGBA')
    doubled = Image.new('RGBA',(wall.width,wall.height*2))
    doubled.paste(wall,(0,0)); doubled.paste(wall,(0,wall.height))
    doubled.save(OUT/'structural-wall-repeat.png')
    terrain.append(dict(file='structural-wall-repeat.png',source='Art/Environment/TerrainDepth/tiles/structural-wall.png',
                        sprites=[dict(name='structural-wall-repeat',x=0,y=0,width=doubled.width,height=doubled.height)]))
    result=dict(pixelsPerCell=64, facilities=entries, atlases=atlases, terrain=terrain, sourceLayers=sprites)
    (OUT/'manifest.json').write_text(json.dumps(result,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    print(f'Prepared {len(entries)} definitions, {len(sprites)} lossless layers, {len(atlases)} atlases, {len(terrain)} terrain images.')


def occupied_covers_only():
    """Publish cover variants without repacking unrelated terrain or facility atlases."""
    source=ROOT/'Art/Environment/FacilitySet'
    spec=importlib.util.spec_from_file_location('facility_art',source/'draw_facilities.py')
    art=importlib.util.module_from_spec(spec);spec.loader.exec_module(art)
    authored=json.loads((source/'manifest.json').read_text(encoding='utf-8'))
    runtime=json.loads((OUT/'manifest.json').read_text(encoding='utf-8'))
    atlas=Image.new('RGBA',(CELL_W*3,CELL_H));slices=[]
    for i,(key,kind) in enumerate(zip(('bed','double-bed','medical-bed'),('single','double','medical'))):
        front=Image.open(source/f'sprites/{key}/foreground.png').convert('RGBA')
        raised=art.raised_bed_cover(front,kind)
        assert set(raised.getchannel('A').get_flattened_data()) <= {0,255}
        palette={tuple(bytes.fromhex(color[1:])) for color in art.P.values()}
        assert all(px[:3] in palette for px in raised.get_flattened_data() if px[3])
        relative=f'sprites/{key}/occupiedForeground.png';raised.save(source/relative)
        name=key+'__occupiedForeground';atlas.paste(raised,(i*CELL_W,0))
        slices.append(dict(name=name,x=i*CELL_W,y=0,width=CELL_W,height=CELL_H))
        for row in authored['facilities']:
            if row['artKey']==key:
                row['layers']['occupiedForeground']=relative
                for target in runtime['facilities']:
                    if target['id']==row['id']:target['occupiedForeground']=name
        runtime['sourceLayers']=[row for row in runtime['sourceLayers'] if row['name']!=name]
        runtime['sourceLayers'].append(dict(name=name,source=f'Art/Environment/FacilitySet/{relative}'))
    filename='occupied-bed-covers.png';atlas.save(OUT/filename)
    runtime['atlases']=[row for row in runtime['atlases'] if row['file']!=filename]
    for row in runtime['atlases']:
        row['sprites']=[slice for slice in row['sprites'] if not slice['name'].endswith('__occupiedForeground')]
    runtime['atlases'].append(dict(file=filename,sprites=slices))
    for path,data in ((source/'manifest.json',authored),(OUT/'manifest.json',runtime)):
        path.write_text(json.dumps(data,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    print('Published three occupied covers: native pixels, opaque palette, existing terrain retained.')


def doors_only():
    """Redraw/publish the two door poses without repacking unrelated atlases."""
    source=ROOT/'Art/Environment/PixelFacilitiesV3'
    spec=importlib.util.spec_from_file_location('door_art',source/'draw_facilities.py')
    art=importlib.util.module_from_spec(spec);spec.loader.exec_module(art)
    palette={tuple(bytes.fromhex(color[1:])) for color in art.P.values()}
    wall=Image.open(ROOT/'Art/Environment/TerrainDepth/tiles/structural-wall.png').convert('RGBA')
    palette.update(px[:3] for px in wall.get_flattened_data() if px[3])
    for opened,pose in ((False,'closed'),(True,'open')):
        layers=art.partition(opened)
        images=[(f'layers/door-{pose}-{name}.png',im) for name,im in zip(('rear','leaf','front'),layers)]
        images.append((f'sprites/partition-door-{pose}.png',art.join(*layers)))
        for relative,im in images:
            path=source/relative
            assert im.size==(128,196), str(path)
            assert all(px[3] in (0,255) and (not px[3] or px[:3] in palette) for px in im.get_flattened_data())
            im.save(path)
            im.save(OUT/'__'.join(path.relative_to(ROOT/'Art/Environment').parts))
    manifest_path=OUT/'manifest.json'
    manifest=json.loads(manifest_path.read_text(encoding='utf-8'))
    for row in manifest['terrain']:
        if row['file'].startswith('PixelFacilitiesV3__') and ('__door-' in row['file'] or '__partition-door-' in row['file']):
            for sprite in row['sprites']:sprite['width']=128
    manifest_path.write_text(json.dumps(manifest,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    print('Published door poses only: 128x196 canvas, same 64px/cell. Import door slices in Unity before use.')


def facility_only(key):
    """Replace a facility's pixels inside existing atlas rectangles, preserving IDs/pivots."""
    source=ROOT/'Art/Environment/FacilitySet'
    spec=importlib.util.spec_from_file_location('facility_art',source/'draw_facilities.py')
    art=importlib.util.module_from_spec(spec);spec.loader.exec_module(art)
    if key!='double-bed':
        raise ValueError('This repair only authors the reviewed double-bed artwork.')
    parts=art.bed_kind('double')
    folder=source/'sprites'/key
    for layer,im in parts.items():
        if layer=='activity' and not (folder/'activity.png').exists():continue
        im.save(folder/f'{layer}.png')
    for name,active,stocked in (('active',True,True),('idle',False,True),('empty',False,False)):
        art.merged(parts,active,stocked).save(folder/f'{name}.png')
    publish_facility_layers(key)


def publish_facility_layers(key):
    """Publish an existing authored layer set into its current stable rectangles."""
    source=ROOT/'Art/Environment/FacilitySet'
    spec=importlib.util.spec_from_file_location('facility_art',source/'draw_facilities.py')
    art=importlib.util.module_from_spec(spec);spec.loader.exec_module(art)
    definition=next(r for r in json.loads((source/'manifest.json').read_text(encoding='utf-8'))['facilities'] if r['artKey']==key)
    parts={name:Image.open(source/path).convert('RGBA') for name,path in definition['layers'].items()}
    manifest=json.loads((OUT/'manifest.json').read_text(encoding='utf-8'))
    palette={tuple(bytes.fromhex(color[1:])) for color in art.P.values()}
    updated=[]
    for atlas in manifest['atlases']:
        targets=[s for s in atlas['sprites'] if s['name'].startswith(key+'__')]
        if not targets:continue
        with Image.open(OUT/atlas['file']) as image: image=image.convert('RGBA')
        for s in targets:
            layer=s['name'].split('__',1)[1];im=parts[layer]
            assert im.size==(s['width'],s['height'])
            assert all(px[3] in (0,255) and (not px[3] or px[:3] in palette) for px in im.get_flattened_data())
            # Manifest slicing coordinates use Unity's bottom-left origin.
            image.paste(im,(s['x'],image.height-s['y']-s['height']))
            updated.append(s['name'])
        image.save(OUT/atlas['file'])
    assert set(updated)=={key+'__'+name for name in parts}, (key,updated,list(parts))
    # The live catalog uses the later cell-aligned atlas. Replace only this
    # definition's existing slices there as well, with the original floor anchor.
    grid_root=ROOT/'Assets/Art/Environment/FacilityGrid'
    grid=json.loads((grid_root/'manifest.json').read_text(encoding='utf-8'))
    row=next(r for r in grid['facilities'] if r['id']==key)
    original=next(r for r in manifest['facilities'] if r['id']==key)
    slices={s['name']:s for s in grid['sprites']}
    with Image.open(grid_root/grid['atlas']) as image:image=image.convert('RGBA')
    for layer in row['layers']:
        s=slices[layer['sprite']];im=parts[layer['field']]
        aligned=Image.new('RGBA',(s['width'],s['height']))
        shift=(round(row['floorX']-original['floorX']),
               round(s['height']-im.height+original['floorY']-row['floorY']))
        aligned.paste(im,shift)
        assert sum(p[3]>0 for p in aligned.get_flattened_data())==sum(p[3]>0 for p in im.get_flattened_data())
        image.paste(aligned,(s['x'],image.height-s['y']-s['height']))
    image.save(grid_root/grid['atlas'])
    print('Replaced existing native atlas rectangles:',', '.join(updated))


if __name__ == '__main__':
    if sys.argv[1:]==['--occupied-covers-only']:occupied_covers_only()
    elif sys.argv[1:]==['--doors-only']:doors_only()
    elif sys.argv[1:]==['--double-bed-only']:facility_only('double-bed')
    elif len(sys.argv)>2 and sys.argv[1]=='--facility-layers':
        for key in sys.argv[2:]:publish_facility_layers(key)
    elif not sys.argv[1:]:main()
    else:raise SystemExit('Usage: prepare_pixel_environment.py [--occupied-covers-only | --doors-only]')
