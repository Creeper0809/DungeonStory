"""Caption the Unity caravan trade capture using the recorded stock, cargo and cash."""

import argparse
import csv
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


SCENES = {
    "arrived": "광석 상단이 입구에 도착했다",
    "reserved": "창고 철괴 10개를 예약했다. 대금은 아직 0이다",
    "to-warehouse": "주민이 빈 가방을 들고 출고 창고로 간다",
    "carrying": "철괴 4개를 싣고 상단이 기다리는 입구로 간다",
    "handover": "입구에서 철괴 4개를 넘기고 28을 받았다",
    "restored": "저장한 거래를 불러왔다. 남은 납품은 6개다",
    "raid": "습격 예고에 상단이 철수하고 창고의 철괴 6개가 풀렸다",
    "raid-reload": "철수 뒤 불러와도 대금과 인계 기록은 한 번만 남는다",
    "market": "습격 전 저장에서 새 상단과 광석 매입을 시작한다",
    "purchase": "18을 지불하고 입구에 광석 6개를 받았다",
    "ore-carried": "주민이 입구의 광석을 주워 창고로 옮긴다",
    "stored": "매입한 광석 6개가 모두 창고에 도착했다",
}
BG, LIGHT, MUTED = "#17242a", "#f1f3ef", "#b9c7c6"
GOLD, BLUE, MINT = "#ffcb77", "#a5c9ff", "#a4e3c1"


def encode(source, out, font_path):
    with (source / "frames.tsv").open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream, delimiter="\t"))
    if [row["moment"] for row in rows] != list(SCENES):
        raise ValueError("Caravan frames are missing or out of order.")
    heading, body, small = [ImageFont.truetype(str(font_path), size) for size in (29, 21, 16)]
    frames = []
    for i, row in enumerate(rows, 1):
        if int(row["frame"]) != i:
            raise ValueError(f"Unexpected frame {row['frame']}.")
        canvas = Image.new("RGB", (1120, 735), BG)
        draw = ImageDraw.Draw(canvas)
        draw.text((20, 22), SCENES[row["moment"]], font=heading, fill=LIGHT)
        top = 75
        with Image.open(source / f"{i:02}.png") as camera:
            if camera.size != (1080, 360):
                raise ValueError(f"Map frame {i} has an unexpected camera size.")
            canvas.paste(camera.convert("RGB"), (20, top))

        def label(point, title, color, offset):
            x, y = 20 + int(row[point + "X"]), top + int(row[point + "Y"])
            ly = y + offset
            draw.line((x, ly, x, y + (-13 if offset < 0 else 13)), fill=color, width=2)
            left, high, right, low = draw.textbbox((x, ly), title, font=small, anchor="mm")
            draw.rounded_rectangle((left-7, high-4, right+7, low+4), radius=4, fill=BG)
            draw.text((x, ly), title, font=small, fill=color, anchor="mm")

        label("entrance", "상단 입구", GOLD, 69)
        label("store", "출고 창고", BLUE, 69)
        cargo = "운반원"
        if int(row["bagIngot"]):
            cargo += f" · 철괴 {row['bagIngot']}"
        elif int(row["bagOre"]):
            cargo += f" · 광석 {row['bagOre']}"
        label("worker", cargo, MINT, -75)
        with Image.open(source / f"{i:02}-panel.png") as capture:
            panel = capture.convert("RGB")
            ratio = min(1080 / panel.width, 130 / panel.height)
            panel = panel.resize((max(1, round(panel.width * ratio)), max(1, round(panel.height * ratio))),
                                 Image.Resampling.LANCZOS)
            canvas.paste(panel, (20, 450 + (130 - panel.height) // 2))
        draw.line((20, 591, 1100, 591), fill="#476065", width=1)
        draw.text((20, 610), f"금고   {row['balance']}", font=body, fill=GOLD)
        draw.text((235, 610), f"미인계 철괴   {row['pending']}개", font=body, fill=LIGHT)
        draw.text((546, 610), f"즉시 출고 가능   {row['freeIngot']}개", font=body, fill=LIGHT)
        draw.text((897, 610), f"인계 기록   {row['journal']}건", font=body, fill=MINT)
        draw.text((20, 674), f"창고    철괴 {row['stockIngot']}개  ·  광석 {row['stockOre']}개",
                  font=body, fill=BLUE)
        draw.text((546, 674), f"가방    철괴 {row['bagIngot']}개  ·  광석 {row['bagOre']}개", font=body, fill=MINT)
        draw.text((915, 674), f"바닥 광석   {row['groundOre']}개", font=small, fill=MUTED)
        frames.append(canvas)
    out.parent.mkdir(parents=True, exist_ok=True)
    frames[0].save(out, save_all=True, append_images=frames[1:], duration=[1650] * (len(frames)-1) + [2700],
                   loop=0, disposal=2, optimize=True)
    with Image.open(out) as artifact:
        if artifact.n_frames != len(frames):
            raise ValueError("Encoded GIF lost an observed frame.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--font", type=Path, default=Path("C:/Windows/Fonts/malgun.ttf"))
    args = parser.parse_args()
    encode(args.source, args.output, args.font)
