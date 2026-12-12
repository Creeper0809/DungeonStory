"""Static floor trap bodies, native 64 pixels per cell; no activity state implied."""
from pathlib import Path
import importlib.util
from PIL import Image, ImageDraw, ImageFont
ROOT=Path(__file__).resolve().parent
spec=importlib.util.spec_from_file_location('facility_style',ROOT/'draw_facilities.py')
s=importlib.util.module_from_spec(spec);spec.loader.exec_module(s)
OUT=ROOT.parents[2]/'Assets/Art/Environment/CombatTraps'

def plate(im,x=17,y=43,w=158):
    s.poly(im,[(x+5,y),(x+w-7,y),(x+w-1,y+6),(x+w-1,63),(x,63),(x,y+6)],'edge')
    s.poly(im,[(x+6,y+2),(x+w-8,y+2),(x+w-4,y+6),(x+3,y+6)],'stone')
    s.rect(im,(x+2,y+8,x+w-3,61),'iron_s')
    s.line(im,[(x+4,y+8),(x+w-5,y+8)],'iron_l')
    for xx in (x+6,x+w-11):s.rivet(im,xx,y+10)

def draw(kind):
    im=s.cv(64,64)
    if kind=='spikes':
        plate(im,3,47,58)
        for x in (13,28,43):
            s.poly(im,[(x-4,50),(x+8,50),(x+10,54),(x-5,54)],'deep')
            s.poly(im,[(x-1,52),(x+2,35),(x+7,52)],'edge')
            s.poly(im,[(x+1,51),(x+2,39),(x+4,51)],'silver')
    elif kind=='knockback':
        plate(im,2,49,60)
        s.metal(im,5,36,17,22)
        s.gear(im,13,46,8)
        s.rect(im,(21,44,43,51),'edge')
        s.rect(im,(22,46,43,49),'stone')
        for x in (24,30,36):
            s.line(im,[(x,42),(x+3,51)],'edge',3)
            s.line(im,[(x,42),(x+3,51)],'wood_l')
        s.metal(im,43,31,9,27)
        s.poly(im,[(52,33),(59,37),(59,53),(52,56)],'edge')
        s.poly(im,[(53,36),(57,39),(57,51),(53,53)],'stone')
    elif kind=='stun':
        plate(im,3,48,58)
        for x in (9,45):
            s.metal(im,x,35,10,23)
            for y in (39,45,51):
                s.rect(im,(x+1,y,x+8,y+2),'wood_l')
                s.line(im,[(x+2,y),(x+7,y)],'gold')
            s.line(im,[(x+3,32),(x+6,32)],'stone_l',2)
        s.pipe(im,[(19,54),(23,54),(23,44),(40,44),(40,54),(45,54)],3)
        s.metal(im,24,40,16,18)
        s.rect(im,(28,45,36,53),'edge');s.rect(im,(29,46,35,52),'arcane')
        s.line(im,[(29,46),(34,46)],'arcane_m')
    elif kind=='trapdoor':
        # Compact edge actuator leaves x=24..63 clear for the actual floor opening.
        s.metal(im,2,46,18,18)
        s.gear(im,12,47,7)
        s.pipe(im,[(18,56),(24,56)],3)
        s.metal(im,23,52,6,12)
    else:raise ValueError(kind)
    return im


def main():
    OUT.mkdir(parents=True,exist_ok=True)
    qa=ROOT.parents[2]/'Artifacts/QA/Runs/2026-12/CombatTrapArt'
    qa.mkdir(parents=True,exist_ok=True)
    preview=Image.new('RGBA',(384,176),'#22272b')
    font=ImageFont.truetype('C:/Windows/Fonts/malgun.ttf',12)
    for i,key in enumerate(('spikes','knockback','stun','trapdoor')):
        im=draw(key);im.save(OUT/(key+'.png'))
        assert set(im.getchannel('A').get_flattened_data())<={0,255}
        assert all(px[:3] in {Image.new('RGB',(1,1),v).getpixel((0,0)) for v in s.P.values()} for px in im.get_flattened_data() if px[3])
        x=i%2*192;y=i//2*88
        ImageDraw.Draw(preview).text((x+8,y+2),'combat-facility:'+key,font=font,fill='#cdd1d2')
        preview.alpha_composite(im,(x,y+20))
        print(key,im.size,im.getbbox(),(OUT/(key+'.png')).stat().st_size)
    preview.save(qa/'combat-traps-native.png')
if __name__=='__main__':main()
