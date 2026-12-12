"""Coordinate animation study using existing source art. Not a Unity runtime capture.

Rigid original layers translated on integer pixels; no shear, scaling or rotation.
Character body and trunks are fixed. Original tail and crowns move as whole pieces.
Effects use fixed native-pixel sprites.
"""
from pathlib import Path
import importlib.util
import json
import math
from PIL import Image, ImageDraw, ImageFont, ImageSequence

ROOT = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location('terrain', ROOT / 'draw_terrain.py')
t = importlib.util.module_from_spec(spec)
spec.loader.exec_module(t)
FPS = 30
SECONDS = 9
TAU = math.tau


def wave(time, cycles=1, phase=0):
    return math.sin(TAU * cycles * time / SECONDS + phase)


def split_actor(source):
    # Use the real authored tail, not a rectangular cut through the flattened preview.
    root = t.PROJECT / 'Assets/Art/Characters/Aseprite/beastfolk/Bodies/male_legacy128'
    tail = Image.open(root / 'back/rgba.png').convert('RGBA')
    anatomy = Image.open(root / 'body/rgba.png').convert('RGBA')
    foreground = source.copy()
    for y in range(source.height):
        for x in range(source.width):
            back = tail.getpixel((x,y))
            if back[3] and not anatomy.getpixel((x,y))[3] and source.getpixel((x,y)) == back:
                foreground.putpixel((x,y),(0,0,0,0))
    restored = tail.copy();restored.alpha_composite(foreground)
    assert restored.tobytes() == source.tobytes(), 'authored tail recomposition'
    return foreground, tail


def rigid_actor(foreground, tail, time, phase):
    out = Image.new('RGBA',(144,136))
    # Attachment is concealed under the fixed torso. The entire tail retains its pixels.
    dy = round(1.25 * wave(time, 3, phase))
    dx = round(.7 * wave(time, 2, phase))
    out.alpha_composite(tail,(8+dx,8+dy))
    out.alpha_composite(foreground,(8,8))
    assert out.crop((8,130,136,136)).tobytes() == foreground.crop((0,122,128,128)).tobytes()
    return out


def grass(time):
    im = Image.new('RGBA', (768, 432))
    d = ImageDraw.Draw(im)
    # Patches have different heights; the roots stay at the same ground coordinates.
    for i, x in enumerate((18, 54, 118, 163, 191, 294, 319, 728, 754)):
        for j, offset in enumerate((-4, 0, 5)):
            h = (5, 8, 6)[j]
            sway = 0  # Ground tufts stay fixed; no per-frame silhouette deformation.
            base = x + offset
            d.polygon([(base - 1, 308), (base + 1, 308),
                       (base + sway + j - 1, 308 - h)], fill='#406942')
            d.line([(base, 306), (base + sway + j - 1, 308 - h)], fill='#8ead74')
    return im


def steam(time):
    im = Image.new('RGBA', (768, 432))
    d = ImageDraw.Draw(im)
    for i in range(4):
        progress = (time / 3 + i / 4) % 1
        if progress > .91:
            continue
        x = 558 + round(4 * math.sin(progress * 5 + i) + progress * 8)
        y = 219 - round(progress * 36)
        radius = 2  # Fixed pixel cluster, translated without growth/resampling.
        tone = '#cdd1d2' if progress < .42 else '#a6a3a4' if progress < .74 else '#959198'
        d.line([(x-radius, y+2), (x-radius, y), (x, y-2), (x+radius, y-1)], fill=tone)
        d.line([(x+radius, y-1), (x+radius, y-3)], fill=tone)
    return im


def make_renderer():
    bg = t.scene_layers()[:4]
    base = Image.new('RGBA', (768, 432))
    for _, _, layer in bg:
        base.alpha_composite(layer.crop((0, 0, 768, 432)))
    ground = Image.open(ROOT / 'layers/ground-preview.png').convert('RGBA').crop((0, 0, 768, 432))
    room = t.room_and_actors(actors=False, kitchen_active=False).crop((0, 0, 768, 432))
    source = Image.open(t.f.style.CHAR).convert('RGBA')
    foreground, tail = split_actor(source)
    cat = t.trees.catalogue()
    tree_places = [('oak-tall', -35, 308, 6), ('sapling', 249, 308, 3),
                   ('oak-short', 739, 308, 5), ('stump', 153, 308, 0)]
    kitchen_front = t.f.catalogue()['restaurant-kitchen'][2]['foreground']
    fire_poses=[]
    for height in (18,21,19):
        pose=t.f.cv();t.f.fire(pose,34,139-height,32,height);fire_poses.append(pose)
    # Foot shadows stay fixed too; no contact-shadow swelling beneath stationary feet.
    shadows = Image.new('RGBA', (768, 432))
    for ax, ay in ((194, 186), (471, 185)):
        ImageDraw.Draw(shadows).ellipse((ax+33, ay+121, ax+77, ay+126), fill='#3f3b3c')

    def render(time):
        frame = base.copy()
        for key, x, baseline, amplitude in tree_places:
            trunk, crown = cat[key]
            if not amplitude:
                frame.alpha_composite(t.trees.merged(cat[key]), (x, baseline-trunk.height))
                continue
            phase = x / 420
            frame.alpha_composite(trunk, (x, baseline-trunk.height))
            dx = round(1.5 * wave(time,2,phase))
            # Entire source crown copied unchanged. Trunk and logical anchor remain fixed.
            frame.alpha_composite(crown, (x+dx, baseline-crown.height))
        frame.alpha_composite(ground)
        frame.alpha_composite(grass(time))
        frame.alpha_composite(room)
        pose_index=(0,1,0,2,1,2,0,2,1)[int(time*12)%9]
        frame.alpha_composite(fire_poses[pose_index], (504, 149))
        frame.alpha_composite(kitchen_front, (504, 149))
        frame.alpha_composite(steam(time))
        frame.alpha_composite(shadows)
        for ax, ay, phase in ((194, 186, 0), (471, 185, 2.1)):
            frame.alpha_composite(rigid_actor(foreground, tail, time, phase), (ax-8, ay-8))
        return frame.convert('RGB')
    return render


def main():
    render = make_renderer()
    assert render(0).tobytes() == render(SECONDS).tobytes(), 'loop boundary'
    manifest = json.loads((t.PROJECT / 'Assets/Art/Characters/Aseprite/manifest.json').read_text(encoding='utf-8'))
    colors = []
    for key in ('basePath', 'dyePath'):
        path = t.PROJECT / 'Assets/Art/Characters/Aseprite' / manifest['palettes'][key]
        colors.extend(Image.open(path).convert('RGB').get_flattened_data())
    pal = Image.new('P', (1, 1))
    flat = [v for c in colors for v in c]
    pal.putpalette(flat + [0] * (768-len(flat)))
    frames = []
    close = []
    allowed = set(colors)
    for i in range(FPS * SECONDS):
        frame = render(i/FPS)
        assert not (set(frame.get_flattened_data()) - allowed), i
        frames.append(frame.quantize(palette=pal, dither=Image.Dither.NONE))
        detail = frame.crop((170, 155, 334, 320)).resize((492, 495), Image.Resampling.NEAREST)
        close.append(detail.quantize(palette=pal, dither=Image.Dither.NONE))
        if i % 60 == 0:
            print(f'rendered {i}/{FPS*SECONDS}', flush=True)
    # GIF uses centiseconds: 30/30/40ms repeats retain a true 30fps average.
    durations = [30, 30, 40] * (FPS * SECONDS // 3)
    for name, sequence in (('living-scene.gif', frames), ('living-character-detail.gif', close)):
        sequence[0].save(ROOT / name, save_all=True, append_images=sequence[1:],
                         duration=durations, loop=0, optimize=False, disposal=2)
        decoded = Image.open(ROOT / name)
        elapsed = 0
        target = 0
        encoded_count = 0
        for decoded_frame in ImageSequence.Iterator(decoded):
            decoded_ms = decoded_frame.info['duration']
            consumed = 0
            while consumed < decoded_ms:
                assert decoded_frame.convert('RGB').tobytes() == sequence[target].convert('RGB').tobytes()
                consumed += durations[target]
                target += 1
            assert consumed == decoded_ms
            elapsed += decoded_ms
            encoded_count += 1
        assert elapsed == SECONDS*1000 and target == FPS*SECONDS
        print(f'{name}: {encoded_count} encoded frames, {elapsed}ms, all samples matched', flush=True)
    sheet = Image.new('RGB', (768*2, 432*2))
    for j, index in enumerate((0, 30, 90, 150)):
        sheet.paste(frames[index].convert('RGB'), ((j%2)*768, (j//2)*432))
    sheet.save(ROOT / 'living-motion-check.png')
    render(0).save(ROOT / 'living-scene.png')
    report = {'kind':'Python coordinate-animation art study; not Unity gameplay',
              'fps':FPS, 'seconds':SECONDS, 'samples':FPS*SECONDS,
              'gifTiming':'30/30/40ms centisecond cadence', 'loopBoundaryEqual':True,
              'palettePreserved':True, 'feetAndTreeRootsFixed':True,
              'camera':'stationary; resource trees share ground coordinates',
              'effects':['rigid crown translation','rigid authored tail translation',
                         'fixed native-pixel fire poses','rigid rising steam'],
              'deformation':False, 'scaling':False, 'rotation':False,
              'originalTailRecompositionVerified':True,
              'runtimePerformanceMeasured':False}
    (ROOT / 'living-animation.json').write_text(json.dumps(report,ensure_ascii=False,indent=2)+'\n', encoding='utf-8')


if __name__ == '__main__':
    main()
