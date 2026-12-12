"""Paste the user-requested unchanged sprite; do not generate/repaint the character."""
from pathlib import Path
import json
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parent
SOURCE = Path('Z:/01_Project/01_Aseprite/작업물_모음/52_전체의상_공통광원/Previews/current_male_legacy128.png')
source_bytes = SOURCE.read_bytes()
source = Image.open(SOURCE).convert('RGBA')
assert source.size == (128, 128)
assert all(a in (0, 255) for a in source.getchannel('A').get_flattened_data())
sprite = source.resize((256, 256), Image.Resampling.NEAREST)
font = ImageFont.truetype('C:/Windows/Fonts/malgun.ttf', 24)
small = ImageFont.truetype('C:/Windows/Fonts/malgun.ttf', 19)
checks = []

def paste_original(canvas, x, y, name):
    canvas.alpha_composite(sprite, (x, y))
    count = 0
    for sy in range(128):
        for sx in range(128):
            pixel = source.getpixel((sx, sy))
            if pixel[3] == 0:
                continue
            for dy in range(2):
                for dx in range(2):
                    assert canvas.getpixel((x + sx * 2 + dx, y + sy * 2 + dy)) == pixel
                    count += 1
    checks.append(dict(placement=name, position=[x, y], verified_opaque_pixels=count, mismatches=0))

room = Image.open(ROOT/'room-empty.png').convert('RGBA')
assert room.size == (1774, 887)
paste_original(room, 350, 292, 'bedroom')
paste_original(room, 800, 292, 'dining')
draw = ImageDraw.Draw(room)
draw.text((30, 28), '실제 원본 PNG ×2  |  가구·배경은 원화 시안', font=font, fill='#fdf3ed')
room.save(ROOT/'actual-character-room.png')

# Same rectangle and magnification for the generated vs original character comparison.
old = Image.open(ROOT.parent/'concepts/00-room-direction.png').convert('RGBA')
comparison = Image.new('RGBA', (1120, 680), '#22272b')
draw = ImageDraw.Draw(comparison)
region = (820, 280, 1060, 550)
for x, plate, caption in [(40, old, '이전: AI가 다시 그린 인물'), (600, room, '이번: 실제 캐릭터 원본')]:
    comparison.alpha_composite(plate.crop(region).resize((480, 540), Image.Resampling.NEAREST), (x, 70))
    draw.text((x, 22), caption, font=font, fill='#fdf3ed')
draw.text((40, 630), '원본의 색·윤곽 유지 / 캐릭터 재생성·색 보정 없음', font=small, fill='#cdd1d2')
comparison.save(ROOT/'generated-vs-original.png')

# Furniture relationship plate; bed/table are unscaled crops of the composited room.
board = Image.new('RGBA', (1770, 480), '#22272b')
draw = ImageDraw.Draw(board)
for x, rect, caption in [(10, (10, 200, 580, 580), '침대 옆'), (600, (600, 200, 1170, 580), '식탁 옆')]:
    board.alpha_composite(room.crop(rect), (x, 58))
    draw.text((x + 12, 15), caption, font=font, fill='#fdf3ed')
door_panel = Image.new('RGBA', (570, 380), '#47434b')
architecture = Image.open(ROOT.parent/'concepts/07-architecture.png').convert('RGBA')
door = architecture.crop((1000, 520, 1144, 774))
door_panel.alpha_composite(door, (105, 106))
ImageDraw.Draw(door_panel).line((30, 360, 540, 360), fill='#a6a3a4', width=1)
paste_original(door_panel, 275, 112, 'door')
board.alpha_composite(door_panel, (1190, 58))
draw.text((1202, 15), '문 옆', font=font, fill='#fdf3ed')
draw.text((22, 451), '세 장면 모두 같은 원본 ×2. 시안의 비례 비교이며 Unity 실행 화면은 아님.', font=small, fill='#cdd1d2')
board.save(ROOT/'bed-table-door.png')

assert SOURCE.read_bytes() == source_bytes
# Validate the serialized PNG, not only the in-memory composite.
saved = Image.open(ROOT/'actual-character-room.png').convert('RGBA')
for x, y in ((350, 292), (800, 292)):
    for sy in range(256):
        for sx in range(256):
            pixel = sprite.getpixel((sx, sy))
            if pixel[3]:
                assert saved.getpixel((x + sx, y + sy)) == pixel
(ROOT/'checks.json').write_text(json.dumps(dict(source=str(SOURCE), native_size=[128,128], scale=2, interpolation='NEAREST', source_unchanged=True, exported_png_verified=True, placements=checks, unity_capture=False), ensure_ascii=False, indent=2)+'\n', encoding='utf-8')
print(json.dumps(checks, ensure_ascii=False))
