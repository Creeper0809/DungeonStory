"""Integer-translation walk study; source body pixels are never deformed."""
from pathlib import Path
import importlib.util
import json
import math
from PIL import Image, ImageDraw, ImageSequence

ROOT=Path(__file__).resolve().parent
spec=importlib.util.spec_from_file_location('living',ROOT/'animate_scene.py')
a=importlib.util.module_from_spec(spec);spec.loader.exec_module(a)
t=a.t
FPS=30
DURATION=9


def motion(time):
    clock=time%DURATION
    returning=clock>=4.5
    local=clock%4.5
    moving=.35<local<3.85
    elapsed=min(3.5,max(0,local-.35))
    step=elapsed/.5
    # Continuous forward travel with a short slow-down at each footfall, never backwards.
    progress=(step-.35*math.sin(math.tau*step)/math.tau)/7
    logical_x=105+175*(1-progress if returning else progress)
    bob=round(2*math.sin(math.pi*step)**2) if moving else 0
    # Alternating weight cadence, with zero offset on contact and on stopping.
    weight=round(math.sin(math.pi*step)) if moving else 0
    return logical_x, bob, weight, returning, moving, step


def make_renderer():
    base=Image.new('RGBA',(768,432))
    for _,_,layer in t.scene_layers()[:4]:base.alpha_composite(layer.crop((0,0,768,432)))
    # Clear demonstration lane; no stump or resource node placed across the walk.
    tree=t.trees.merged(t.trees.catalogue()['oak-tall'])
    base.alpha_composite(tree,(-160,308-tree.height))
    base.alpha_composite(Image.open(ROOT/'layers/ground-preview.png').convert('RGBA').crop((0,0,768,432)))
    base.alpha_composite(t.room_and_actors(actors=False).crop((0,0,768,432)))
    source=Image.open(t.f.style.CHAR).convert('RGBA')
    front,tail=a.split_actor(source)
    # Sprite is layered once, then translated or exactly mirrored: no interpolation.
    def render(time):
        logical_x,bob,weight,returning,moving,step=motion(time)
        local=Image.new('RGBA',(128,128))
        tail_y=round(math.sin(math.pi*step-.5)) if moving else 0
        local.alpha_composite(tail,(0,tail_y))
        local.alpha_composite(front)
        for y in range(128):
            for x in range(128):
                if front.getpixel((x,y))[3]:assert local.getpixel((x,y))==front.getpixel((x,y))
        if not returning:local=local.transpose(Image.Transpose.FLIP_LEFT_RIGHT)
        pivot=55 if returning else 73
        x=round(logical_x)+weight-pivot
        y=310-124-bob
        frame=base.copy()
        ImageDraw.Draw(frame).ellipse((round(logical_x)-19,308,round(logical_x)+19,312),fill='#3f3b3c')
        frame.alpha_composite(local,(x,y))
        # Ground remains fixed even while the visual root is lifted by at most two pixels.
        return frame.convert('RGB'),(round(logical_x),bob)
    return render


def main():
    render=make_renderer()
    assert render(0)[0].tobytes()==render(DURATION)[0].tobytes()
    manifest=json.loads((t.PROJECT/'Assets/Art/Characters/Aseprite/manifest.json').read_text(encoding='utf-8'))
    colors=[]
    for key in ('basePath','dyePath'):
        colors.extend(Image.open(t.PROJECT/'Assets/Art/Characters/Aseprite'/manifest['palettes'][key]).convert('RGB').get_flattened_data())
    pal=Image.new('P',(1,1));flat=[v for rgb in colors for v in rgb];pal.putpalette(flat+[0]*(768-len(flat)))
    full=[];detail=[];allowed=set(colors)
    for i in range(FPS*DURATION):
        frame,_=render(i/FPS)
        assert not(set(frame.get_flattened_data())-allowed)
        full.append(frame.quantize(palette=pal,dither=Image.Dither.NONE))
        crop=frame.crop((42,175,347,325)).resize((610,300),Image.Resampling.NEAREST)
        detail.append(crop.quantize(palette=pal,dither=Image.Dither.NONE))
        if i%90==0:print(f'rendered {i}/270',flush=True)
    durations=[30,30,40]*90
    for name,frames in (('waddle-walk.gif',full),('waddle-walk-detail.gif',detail)):
        frames[0].save(ROOT/name,save_all=True,append_images=frames[1:],duration=durations,loop=0,optimize=False,disposal=2)
        target=0;total=0
        for frame in ImageSequence.Iterator(Image.open(ROOT/name)):
            ms=frame.info['duration'];used=0
            while used<ms:
                assert frame.convert('RGB').tobytes()==frames[target].convert('RGB').tobytes()
                used+=durations[target];target+=1
            assert used==ms
            total+=ms
        assert target==270 and total==9000
    # Contact -> lift -> contact samples, aligned on the original ground plane.
    sheet=Image.new('RGB',(768,340),'#34323d')
    for i,sec in enumerate((.85,.975,1.10,1.225,1.35,1.475)):
        frame,(x,bob)=render(sec)
        tile=frame.crop((x-55,170,x+73,340))
        sheet.paste(tile,(i*128,0))
        ImageDraw.Draw(sheet).text((i*128+8,175),f'{sec:.3f}s / {bob}px',fill='#fdf3ed')
    sheet.crop((0,0,768,195)).resize((1536,390),Image.Resampling.NEAREST).save(ROOT/'waddle-contact-check.png')
    info={'kind':'Python original-art walk study, not Unity capture','fps':30,'seconds':9,
          'maxBodyLiftPixels':2,'maxWeightOffsetPixels':1,'stepSeconds':.5,
          'bodyPixelsPreserved':True,'scaling':False,'rotation':False,'shear':False,
          'motion':'integer translation and exact horizontal mirror; separate original tail',
          'limitation':'standing leg poses remain; stylized bobbing travel, not articulated gait',
          'runtimeIntegrated':False,'all270GifSamplesVerified':True}
    (ROOT/'waddle-walk.json').write_text(json.dumps(info,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    print('PASS: body pixels, palette, loop and 270 GIF samples; files generated.')


if __name__=='__main__':main()
