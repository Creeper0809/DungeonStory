"""Read-only value study of the authored room; no exposure or contrast adjustment."""
from pathlib import Path
import json
from PIL import Image, ImageDraw, ImageFont, ImageStat

ROOT=Path(__file__).resolve().parent

def main():
    source=Image.open(ROOT/'room-native.png').convert('RGBA')
    # Same matte as the existing presentation; convert only once, before enlargement.
    matte=Image.new('RGBA',source.size,'#22272b')
    matte.alpha_composite(source)
    gray=matte.convert('RGB').convert('L')
    gray.save(ROOT/'value-study-native.png')
    gray.resize((gray.width*2,gray.height*2),Image.Resampling.NEAREST).save(ROOT/'value-study-2x.png')
    crop=gray.crop((138,48,458,248))
    crop.resize((640,400),Image.Resampling.NEAREST).save(ROOT/'value-study-character-2x.png')
    furniture=gray.crop((26,110,202,240))
    furniture.resize((528,390),Image.Resampling.NEAREST).save(ROOT/'value-study-bed-3x.png')
    # Numeric samples identify the ramps, not a universal readability pass threshold.
    colors={'wall_face':'#796c6d','wall_joint':'#514e59','wall_highlight':'#a6a3a4',
            'actor_outline':'#341c1a','vest_and_wood':'#7c492e','pants_light':'#8fc26c',
            'pants_shadow':'#406942','shirt_light':'#fdf3ed','hair_main':'#e3ad60'}
    values={name:Image.new('RGB',(1,1),color).convert('L').getpixel((0,0)) for name,color in colors.items()}
    report={'method':'Pillow RGB to L; 0.299R + 0.587G + 0.114B, 8-bit',
            'autocontrast':False,'exposure_adjustment':False,'pixel_scale':'nearest integer',
            'sample_gray_values_0_to_255':values,'source_art_modified':False}
    before_path=ROOT/'value-before-room.png'
    if before_path.exists():
        before=Image.open(before_path).convert('RGBA')
        bg=Image.new('RGBA',before.size,'#22272b');bg.alpha_composite(before)
        before_gray=bg.convert('RGB').convert('L')
        board=Image.new('RGB',(640,862),'#22272b')
        font=ImageFont.truetype('C:/Windows/Fonts/malgun.ttf',18)
        for y,im,title in ((0,before_gray,'수정 전'),(431,gray,'수정 후')):
            board.paste(im.crop((138,48,458,248)).resize((640,400),Image.Resampling.NEAREST),(0,y+30))
            ImageDraw.Draw(board).text((12,y+5),title,font=font,fill='#fdf3ed')
        board.save(ROOT/'value-before-after.png')
        wall_stats={}
        for name,path in [('before',ROOT/'value-before-wall.png'),('after',ROOT/'sprites/wall-repeat.png')]:
            wall=Image.open(path).convert('RGB').convert('L')
            vals=list(wall.get_flattened_data())
            wall_stats[name]={'gray_stddev':round(ImageStat.Stat(wall).stddev[0],2),
                              'pixels_at_least_160_percent':round(100*sum(v>=160 for v in vals)/len(vals),2)}
        report['wall_value_distribution']=wall_stats
    (ROOT/'value-study.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
    print(json.dumps(report))

if __name__=='__main__':main()
