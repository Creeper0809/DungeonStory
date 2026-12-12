"""Read Unity sprite source rectangles without changing import metadata."""
import json, math, re, subprocess
from pathlib import Path
import yaml
from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
LAYERS = ('body', 'contents', 'activity', 'foreground', 'occupiedForeground')

def read(path):
    text = Path(path).read_text(encoding='utf-8-sig')
    return yaml.safe_load('\n'.join(line for line in text.splitlines()
        if not line.startswith('%') and not line.startswith('--- !u!')))

class Sources:
    def __init__(self):
        self.paths = {}
        self.images = {}
        self.metadata = {}

    def find(self, guids):
        missing = set(guids) - self.paths.keys()
        if not missing: return
        pattern = '^guid: (' + '|'.join(sorted(missing)) + ')\r?$'
        result = subprocess.run(['rg', '-l', pattern, str(ROOT/'Assets'), '-g', '*.meta'],
            capture_output=True, text=True, encoding='utf-8', check=False)
        if result.returncode not in (0,1): raise RuntimeError(result.stderr)
        for filename in result.stdout.splitlines():
            meta = read(filename)
            self.paths[meta['guid']] = Path(filename[:-5])
            self.metadata[meta['guid']] = meta
        if missing - self.paths.keys(): raise ValueError('Unresolved GUIDs: ' + repr(missing-self.paths.keys()))

    def sprite(self, reference):
        guid, file_id = reference['guid'], reference['fileID']
        self.find([guid])
        path = self.paths[guid]
        if path.suffix == '.asset':
            sprite = read(path)['Sprite']
            texture_guid = sprite['m_RD']['texture']['guid']
            self.find([texture_guid])
            texture_path = self.paths[texture_guid]
            rect = sprite['m_Rect']; name = sprite['m_Name']
        else:
            texture_path = path
            importer = self.metadata[guid]['TextureImporter']
            if importer.get('spriteMode') == 1:
                if file_id != 21300000:
                    raise ValueError('Invalid single-sprite reference: ' + repr(reference))
                if texture_path not in self.images:
                    self.images[texture_path] = Image.open(texture_path).convert('RGBA')
                image = self.images[texture_path]
                rect = dict(x=0, y=0, width=image.width, height=image.height)
                name = texture_path.stem
            else:
                sprite = next(s for s in importer['spriteSheet']['sprites'] if s['internalID']==file_id)
                rect = sprite['rect']; name = sprite['name']
        if texture_path not in self.images: self.images[texture_path] = Image.open(texture_path).convert('RGBA')
        atlas = self.images[texture_path]
        x,y,w,h = (int(rect[k]) for k in ('x','y','width','height'))
        image = atlas.crop((x,atlas.height-y-h,x+w,atlas.height-y))
        bounds = image.getchannel('A').getbbox()
        info = dict(name=name,reference=reference,asset=str(path.relative_to(ROOT)),
            texture=str(texture_path.relative_to(ROOT)),rect=[x,y,w,h],
            alphaTopLeft=list(bounds) if bounds else None,
            alphaBottomLeft=[bounds[0],h-bounds[3],bounds[2],h-bounds[1]] if bounds else None)
        return image, info
