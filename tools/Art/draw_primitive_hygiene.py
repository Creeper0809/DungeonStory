"""Author primitive hygiene furniture directly on the native 64px cell grid."""
from pathlib import Path
import json
import runpy
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[2]
DRAW = runpy.run_path(str(ROOT / 'Art/Environment/PixelFacilitiesV3/draw_facilities.py'))
canvas, rect, poly, line, ellipse = (DRAW[k] for k in ('canvas', 'rect', 'poly', 'line', 'ellipse'))
OUT = ROOT / 'Assets/Art/Environment/PrimitiveHygiene'
QA = ROOT / 'Artifacts/QA/Runs/2026-12/PlumbedHygiene/art'


def wash_tub():
    im = canvas(64, 64)
    # Staves form a shallow freestanding basin, with no tap or pipe.
    shape = [(7,29),(12,24),(22,21),(42,21),(52,24),(57,29),
             (53,51),(49,57),(40,60),(24,60),(15,57),(11,51)]
    poly(im, shape, 'edge')
    poly(im, [(8,30),(15,34),(25,36),(42,36),(55,30),(51,51),
              (47,56),(39,58),(24,58),(16,55),(12,50)], 'wood')
    poly(im, [(43,35),(55,30),(51,51),(47,56),(40,58),(40,41)], 'wood_s')
    for x, top, bottom in ((17,35,54),(25,38,57),(34,38,57),(43,36,55),(50,33,50)):
        line(im, [(x,top),(x-1,bottom)], 'wood_s' if x<40 else 'edge')
    line(im, [(14,37),(16,49),(19,52)], 'wood_l')
    line(im, [(27,40),(27,51)], 'wood_l')
    line(im, [(10,42),(17,47),(27,49),(40,49),(51,44),(54,40)], 'iron_s')
    line(im, [(11,43),(18,48),(27,50),(40,50),(50,46),(53,42)], 'iron')
    line(im, [(13,53),(22,57),(39,58),(49,54)], 'iron_s')
    line(im, [(14,53),(22,56),(35,57)], 'iron_l')
    # The thick timber rim surrounds a dark inner wall and opaque water planes.
    poly(im, [(8,29),(13,25),(23,22),(41,22),(51,25),(56,29),
              (50,34),(41,37),(23,37),(14,34)], 'wood_l')
    poly(im, [(12,29),(17,26),(24,24),(40,24),(48,26),(52,29),
              (47,33),(40,35),(24,35),(17,33)], 'edge')
    poly(im, [(14,29),(20,26),(26,25),(39,25),(46,27),(50,29),
              (45,32),(39,33),(25,33),(19,32)], 'iron_s')
    poly(im, [(17,30),(23,28),(39,28),(46,30),(41,32),(25,32)], 'iron_l')
    line(im, [(20,29),(29,28),(35,28)], 'silver')
    line(im, [(10,28),(15,25),(23,23),(35,23)], 'wood_h')
    line(im, [(17,35),(24,37),(39,37)], 'wood')
    return im


def pit_latrine():
    im = canvas(64,64)
    # A hinged/removable timber cover stands behind the open seat.
    poly(im, [(13,9),(16,6),(43,6),(47,10),(48,28),(15,28)], 'edge')
    poly(im, [(15,10),(17,8),(42,8),(45,11),(46,26),(17,26)], 'wood')
    line(im, [(16,10),(18,8),(40,8)], 'wood_l')
    for x in (23,33,41): line(im, [(x,10),(x+1,25)], 'wood_s')
    rect(im,(18,15,42,18),'wood_s');line(im,[(19,15),(40,15)],'wood_l')
    rect(im,(19,25,23,29),'iron_s');rect(im,(39,25,43,29),'iron_s')
    # Seat box: lit front, darker right plane and a narrow base contact line.
    poly(im, [(8,33),(51,33),(56,37),(54,59),(48,62),(12,62),(8,58)], 'edge')
    poly(im, [(9,35),(47,38),(48,60),(13,60),(10,57)], 'wood')
    poly(im, [(48,37),(55,36),(53,58),(49,60)], 'wood_s')
    line(im, [(11,40),(11,55)], 'wood_l')
    for x in (18,28,39): line(im, [(x,40),(x,59)], 'wood_s')
    # Front lift-out panel and metal pull make the bucket service access legible.
    rect(im,(19,44,39,59),'edge');rect(im,(20,45,38,58),'wood_s')
    line(im,[(21,45),(36,45)],'wood_l');line(im,[(29,47),(29,57)],'wood')
    rect(im,(25,47,33,50),'iron_s');line(im,[(26,47),(32,47)],'iron_l')
    line(im,[(26,48),(26,49),(32,49),(32,48)],'iron')
    # Broad wooden seat with an elliptical opening and the bucket rim below it.
    poly(im, [(8,31),(15,26),(47,26),(56,32),(55,38),(48,41),(14,41),(8,37)], 'edge')
    poly(im, [(10,31),(16,28),(46,28),(53,32),(47,37),(16,37),(10,35)], 'wood_l')
    line(im,[(11,31),(17,28),(29,28)],'wood_h')
    line(im,[(15,39),(47,39),(53,36)],'wood_s')
    poly(im,[(23,30),(39,30),(44,33),(40,36),(23,36),(19,33)],'edge')
    poly(im,[(24,31),(38,31),(41,33),(38,35),(24,35),(22,33)],'deep')
    line(im,[(24,34),(37,34),(40,33)],'iron_s')
    line(im,[(24,35),(37,35)],'iron')
    line(im,[(15,34),(17,34)],'wood');line(im,[(47,30),(49,31)],'wood')
    return im


def sealed_waste_bin():
    im = canvas(64,64)
    poly(im, [(17,12),(23,9),(41,9),(47,12),(51,24),(51,46),
              (47,56),(41,61),(23,61),(17,57),(13,46),(13,25)], 'edge')
    poly(im, [(18,15),(24,12),(40,12),(46,15),(49,25),(49,46),
              (45,55),(40,59),(24,59),(18,55),(15,45),(15,25)], 'wood')
    poly(im, [(39,14),(46,15),(49,25),(49,46),(45,55),(40,59),(39,39)],'wood_s')
    line(im,[(19,24),(18,44),(21,53)],'wood_l')
    line(im,[(26,20),(25,56)],'wood_s');line(im,[(35,20),(35,58)],'wood_s')
    line(im,[(43,20),(45,43),(42,54)],'edge')
    line(im,[(29,26),(29,37)],'wood_l');line(im,[(22,46),(23,51)],'wood_l')
    # Two dark metal hoops, held firmly to the barrel curvature.
    for y in (23,46):
        poly(im,[(14,y),(20,y+3),(43,y+3),(50,y),(50,y+4),(43,y+7),
                 (21,y+7),(14,y+4)],'edge')
        poly(im,[(15,y+1),(21,y+4),(43,y+4),(49,y+1),(49,y+3),
                 (43,y+6),(21,y+6),(15,y+3)],'iron_s')
        line(im,[(16,y+1),(22,y+4),(32,y+4)],'iron')
        rect(im,(21,y+4,22,y+5),'iron_l')
    # Three warm wooden planks fill the entire lid. The raised horizontal grip
    # stays above them so the top cannot read as a dark open barrel mouth.
    poly(im,[(17,13),(22,9),(41,9),(47,13),(47,17),(41,22),(23,22),(16,17)],'edge')
    poly(im,[(18,13),(23,10),(40,10),(46,13),(46,16),(40,20),(24,20),(17,16)],'wood_l')
    poly(im,[(18,13),(23,10),(40,10),(44,12),(40,14),(23,14)],'wood_h')
    line(im,[(26,11),(26,19)],'wood');line(im,[(37,11),(37,19)],'wood')
    line(im,[(19,17),(24,20),(40,20),(45,17)],'wood_s')
    rect(im,(24,12,26,15),'wood_s');rect(im,(37,12,39,15),'wood_s')
    rect(im,(24,9,39,12),'edge');rect(im,(25,10,38,11),'wood_h')
    line(im,[(26,12),(37,12)],'wood')
    return im


def compost_bin():
    im = canvas(128,64)
    # Back wall and right side behind the open pile.
    poly(im,[(8,20),(17,14),(112,14),(121,21),(120,54),(113,61),
             (14,61),(8,55)],'edge')
    poly(im,[(11,22),(18,17),(111,17),(117,22),(112,29),(16,29)],'wood_s')
    line(im,[(17,17),(109,17)],'wood_l')
    line(im,[(17,23),(110,23)],'edge')
    poly(im,[(111,23),(119,21),(118,53),(113,57),(111,47)],'wood_s')
    # Soil has a calm clustered mass, with a few broad areas of dry straw.
    poly(im,[(15,31),(24,25),(36,26),(47,20),(61,23),(73,19),
             (87,23),(100,21),(112,28),(115,40),(108,48),(24,48),(13,41)],'edge')
    poly(im,[(16,32),(25,27),(38,28),(48,23),(61,26),(74,22),(86,26),
             (100,24),(110,29),(112,39),(106,45),(24,45),(16,39)],'wood_s')
    poly(im,[(22,31),(29,29),(40,30),(47,25),(59,28),(55,32),(42,34),(31,34)],'wood')
    poly(im,[(66,28),(74,24),(85,28),(99,26),(106,29),(100,32),(82,32)],'wood')
    for pts in ([(28,29),(35,30),(40,28)],[(45,27),(51,29),(57,28)],
                [(70,26),(76,29),(82,28)],[(88,30),(97,28),(103,29)],
                [(25,36),(33,37),(39,35)],[(54,35),(62,33),(68,35)],
                [(79,36),(86,34),(95,35)]):
        line(im,pts,'wood_l')
    for pts in ([(29,29),(33,31)],[(47,27),(51,28)],[(74,26),(78,28)],[(92,28),(97,29)]):
        line(im,pts,'wood_h')
    poly(im,[(56,28),(59,26),(63,27),(62,30),(58,31)],'cloth_d')
    poly(im,[(94,33),(98,31),(101,32),(100,35),(96,35)],'cloth_d')
    # Horizontal front slats leave narrow dark ventilation gaps.
    for top,bottom in ((39,44),(47,52),(55,60)):
        rect(im,(12,top,112,bottom),'edge')
        rect(im,(13,top+1,111,bottom-1),'wood')
        line(im,[(14,top+1),(109,top+1)],'wood_l')
        line(im,[(42,top+2),(42, bottom-1)],'wood_s')
        line(im,[(79,top+2),(79,bottom-1)],'wood_s')
        poly(im,[(113,top),(119,top-4),(119,bottom-4),(113,bottom)],'wood_s')
    # Corner posts frame the pile; top edges remain lower than actor waist.
    for x,top,bottom in ((9,18,61),(108,17,61)):
        rect(im,(x,top,x+6,bottom),'edge')
        rect(im,(x+1,top+1,x+5,bottom-1),'wood')
        line(im,[(x+1,top+1),(x+1,bottom-2)],'wood_l')
        rect(im,(x+3,43,x+4,44),'iron_s')
        rect(im,(x+3,56,x+4,57),'iron_s')
    return im


def waste_pail():
    im = canvas(32,32)
    # A compact tapered pail; the arched handle is visible above its sealed lid.
    line(im,[(7,15),(7,8),(10,4),(21,4),(24,8),(24,15)],'edge')
    line(im,[(8,12),(8,8),(11,5),(20,5),(23,8),(23,12)],'iron')
    line(im,[(10,6),(12,5),(19,5)],'iron_l')
    poly(im,[(5,12),(26,12),(25,25),(22,30),(10,30),(7,26)],'edge')
    poly(im,[(6,13),(25,13),(24,25),(21,29),(11,29),(8,25)],'wood')
    poly(im,[(20,14),(25,13),(24,25),(21,29),(19,29)],'wood_s')
    line(im,[(9,16),(10,24)],'wood_l')
    line(im,[(14,16),(14,26)],'wood_s');line(im,[(19,16),(19,26)],'wood_s')
    line(im,[(7,24),(11,27),(21,27),(25,23)],'iron_s')
    line(im,[(8,24),(11,26),(17,26)],'iron')
    # The closed timber lid is a solid warm plane, with a small horizontal grip.
    poly(im,[(5,11),(9,8),(22,8),(27,11),(26,14),(22,16),(10,16),(5,14)],'edge')
    poly(im,[(7,11),(10,9),(21,9),(25,11),(22,14),(10,14),(7,13)],'wood_l')
    line(im,[(8,11),(11,9),(20,9)],'wood_h')
    line(im,[(13,10),(13,13)],'wood');line(im,[(20,10),(20,13)],'wood')
    rect(im,(12,10,20,12),'wood_s');line(im,[(13,10),(19,10)],'wood_h')
    rect(im,(6,14,7,16),'iron_s');rect(im,(24,14,25,16),'iron_s')
    return im


def compost_sack():
    im = canvas(32,32)
    # A tied flax sack has no rigid rim or staves; the filled body bulges at its base.
    poly(im,[(10,5),(14,6),(18,5),(21,6),(19,11),(23,15),(26,20),
             (28,26),(26,29),(22,30),(9,30),(5,28),(4,24),(6,18),(10,12)],'edge')
    poly(im,[(11,7),(14,8),(18,7),(19,7),(17,12),(22,16),(24,20),
             (26,26),(24,28),(21,29),(10,29),(6,27),(5,24),(7,19),(12,12)],'wood_l')
    poly(im,[(18,13),(22,16),(24,20),(26,26),(24,28),(21,29),
             (18,28),(20,24),(20,19)],'wood')
    poly(im,[(8,19),(11,15),(13,14),(11,20),(10,25),(8,27),(6,25)],'wood_h')
    line(im,[(13,17),(12,21),(13,25)],'wood')
    line(im,[(22,21),(23,25),(21,27)],'wood_s')
    line(im,[(10,29),(15,28),(20,29)],'wood')
    line(im,[(11,11),(18,11)],'wood_s');line(im,[(11,12),(18,12)],'wood_h')
    line(im,[(17,12),(20,13),(21,16)],'wood_s')
    # A small green compost mark stays within the broad cloth planes.
    poly(im,[(15,20),(18,18),(21,18),(20,21),(17,23),(15,23)],'cloth_d')
    line(im,[(16,22),(19,20)],'cloth')
    return im


def carried_preview(actor, palette):
    images = [('waste-pail',waste_pail()),('compost-sack',compost_sack())]
    records = []
    board = Image.new('RGBA',(448,208),'#22272b')
    d = ImageDraw.Draw(board)
    actor_checks = []
    for i,(name,im) in enumerate(images):
        bounds = im.getbbox()
        width, height = bounds[2]-bounds[0], bounds[3]-bounds[1]
        opaque = [p for p in im.get_flattened_data() if p[3]]
        bad = sum(p not in palette for p in opaque)
        partial = sum(p[3] not in (0,255) for p in im.get_flattened_data())
        assert im.size==(32,32) and 20<=width<=26 and 22<=height<=28
        assert bad==0 and partial==0
        im.save(OUT/(name+'.png'))
        records.append(dict(id=name,canvas=[32,32],opaqueBounds=list(bounds),
                            opaqueSize=[width,height],colors=len(set(opaque)),
                            offPalettePixels=bad,partialAlphaPixels=partial))
        x = i*224
        d.text((x+10,10),name,fill='#cdd1d2')
        d.text((x+10,27),'32x32 / native64 carried goods',fill='#a6a3a4')
        for fx in range(x,x+224,160):board.alpha_composite(DRAW['floor'](),(fx,172))
        board.alpha_composite(im,(x+24,140))
        # This second unscaled copy sits beside the actor's hand, clear of its pixels.
        board.alpha_composite(im,(x+101,112))
        actor_pos=(x+96,44)
        board.alpha_composite(actor,actor_pos)
        checked=0
        for ay in range(actor.height):
            for ax in range(actor.width):
                p=actor.getpixel((ax,ay))
                if p[3]==255:
                    assert board.getpixel((actor_pos[0]+ax,actor_pos[1]+ay))==p
                    checked+=1
        actor_checks.append(checked)
    board.save(QA/'carried-hygiene-native.png')
    board.resize((896,416),Image.Resampling.NEAREST).save(QA/'carried-hygiene-2x.png')
    report=dict(nativePixelsPerCell=64,actorCanvas=[128,128],actorScale=1,
                sourceActorOpaquePixelsPreserved=actor_checks,assets=records,
                lightDirection='upper-left',resampledSourceSprites=False,
                previewScale=2,unityVerification=False)
    (QA/'carried-hygiene-pixels.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
    print(json.dumps(report,indent=2))


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    QA.mkdir(parents=True, exist_ok=True)
    images = [('wash-tub',wash_tub()),('pit-latrine',pit_latrine()),
              ('sealed-waste-bin',sealed_waste_bin()),('compost-bin',compost_bin())]
    palette = {Image.new('RGBA',(1,1),value).getpixel((0,0)) for value in DRAW['P'].values()}
    records = []
    for name,im in images:
        opaque = [p for p in im.get_flattened_data() if p[3]]
        bad = sum(p not in palette for p in opaque)
        partial = sum(p[3] not in (0,255) for p in im.get_flattened_data())
        assert bad==0 and partial==0, (name,bad,partial)
        assert im.size == ((128,64) if name=='compost-bin' else (64,64))
        destination = OUT/(name+'.png')
        if destination.exists():
            # Approved facility originals are immutable during carried-goods authoring.
            existing = Image.open(destination).convert('RGBA')
            assert existing.size==im.size and existing.tobytes()==im.tobytes(), name
        else:
            im.save(destination)
        records.append(dict(id=name,canvas=list(im.size),footprint=[im.width//64,1],
                            opaqueBounds=list(im.getbbox()),colors=len(set(opaque)),
                            offPalettePixels=bad,partialAlphaPixels=partial))
    # Each panel keeps all source pixels at 1:1, including the unchanged 128px actor.
    actor = Image.open(DRAW['CHAR']).convert('RGBA')
    assert actor.size==(128,128)
    board = Image.new('RGBA',(896,208),'#22272b')
    d = ImageDraw.Draw(board)
    actor_checks = []
    for i,(name,im) in enumerate(images):
        x = i*224
        d.text((x+10,10),name,fill='#cdd1d2')
        d.text((x+10,27),f'{im.width}x{im.height} / {im.width//64}x1 cells',fill='#a6a3a4')
        for fx in range(x,x+224,160):board.alpha_composite(DRAW['floor'](),(fx,172))
        pos=(x+4,172-im.height)
        board.alpha_composite(im,pos)
        actor_pos=(x+96,44)
        board.alpha_composite(actor,actor_pos)
        checked=0
        for ay in range(actor.height):
            for ax in range(actor.width):
                p=actor.getpixel((ax,ay))
                if p[3]==255:
                    assert board.getpixel((actor_pos[0]+ax,actor_pos[1]+ay))==p
                    checked+=1
        actor_checks.append(checked)
    board.save(QA/'primitive-authoring-native.png')
    # Enlargement applies to the entire sheet, never to individual facilities.
    board.resize((1792,416),Image.Resampling.NEAREST).save(QA/'primitive-authoring-2x.png')
    report = dict(nativePixelsPerCell=64,actorCanvas=[128,128],actorScale=1,
                  lightDirection='upper-left',binaryAlpha=True,paletteSource='PixelFacilitiesV3.P',
                  sourceActorOpaquePixelsPreserved=actor_checks,assets=records,
                  resampledSourceSprites=False,unityVerification=False)
    (QA/'primitive-pixels.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
    print(json.dumps(report,indent=2))
    carried_preview(actor,palette)


if __name__=='__main__':
    main()
