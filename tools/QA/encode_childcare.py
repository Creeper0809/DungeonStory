"""Annotate the actual Unity map frames for family care and age-dependent actions."""

import argparse
import csv
from itertools import groupby
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


SCENES = {
    "hungry": "영아가 배고파한다",
    "fetching": "보호자가 음식을 가지러 창고로 간다",
    "carrying": "음식 한 끼를 들고 아이에게 돌아간다",
    "restored": "운반 중 저장한 장면을 다시 불러왔다",
    "fed": "보호자가 아이에게 한 끼를 먹였다",
    "tired": "영아가 졸려 한다",
    "attending": "보호자가 아이 곁에 와서 재운다",
    "rested": "보호자가 재운 뒤 아이의 수면 욕구가 채워졌다",
    "age-3": "세 살이 되어 혼자 걷고 먹고 놀 수 있다",
    "walking": "아이가 밥을 먹으러 혼자 식탁으로 간다",
    "age-7": "일곱 살부터 혼자 잠자리에 들 수 있다",
    "sleeping": "아이가 자기 침대에 누웠다",
    "age-18": "열여덟 살이 되어 일을 맡을 수 있다",
    "working": "자란 아이가 공사장에서 일한다",
}
BG, PANEL, WHITE, GRAY = "#14222b", "#202f38", "#f4f7f6", "#bbccd0"
CHILD, GUARD, STOCK = "#ffd887", "#9aeee2", "#c7d2ee"
AUTONOMY = ((1, "이동"), (2, "식사"), (4, "수면"), (8, "놀이"), (16, "노동"))


def read_frames(source):
    with (source / "frames.tsv").open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream, delimiter="\t"))
    groups = [list(group) for _, group in groupby(rows, lambda row: row["frame"])]
    if [group[0]["moment"] for group in groups] != list(SCENES):
        raise ValueError("Expected a complete sequence of childcare scenes.")
    for i, group in enumerate(groups, 1):
        if [r["role"] for r in group] != ["child", "first", "second"] or int(group[0]["frame"]) != i:
            raise ValueError(f"Missing family members in frame {i}.")
    infants = [g[0] for g in groups if g[0]["scenario"] in ("1", "2")]
    if len({(r["mapX"], r["mapY"]) for r in infants}) != 1 or any(int(r["autonomy"]) & 1 for r in infants):
        raise ValueError("The dependent infant changed position or had independent movement.")
    return groups


def fit_text(draw, point, value, width, font, color):
    if draw.textlength(value, font=font) > width:
        while value and draw.textlength(value + "…", font=font) > width:
            value = value[:-1]
        value += "…"
    draw.text(point, value, fill=color, font=font)


def tag(draw, point, label, color, font, width, below=False):
    x, y = point
    half = int(draw.textlength(label, font=font) / 2) + 9
    center = max(half + 4, min(width - half - 4, x))
    label_y = y + 43 if below else y - 62
    draw.line((center, label_y, x, y + 8 if below else y - 12), fill=color, width=2)
    draw.rounded_rectangle((center - half, label_y - 14, center + half, label_y + 14),
                           radius=5, fill=BG, outline=color)
    draw.text((center, label_y - 1), label, fill=color, font=font, anchor="mm")


def encode(source, output, font_path):
    groups = read_frames(source)
    heading, body, small = (ImageFont.truetype(str(font_path), n) for n in (29, 21, 16))
    frames, delays = [], []
    for group in groups:
        child = group[0]
        moment, scenario = child["moment"], int(child["scenario"])
        active = next((r for r in group[1:] if r["actor"] == child["caregiver"]), None)
        with Image.open(source / f"{int(child['frame']):02}.png") as image:
            shot = image.convert("RGB")
        width, height = shot.size
        top, bottom = 62, 224
        canvas = Image.new("RGB", (width, top + height + bottom), BG)
        canvas.paste(shot, (0, top))
        draw = ImageDraw.Draw(canvas)
        draw.text((22, top // 2), SCENES[moment], font=heading, fill=WHITE, anchor="lm")
        section = {1: "보호자 급식", 2: "보호자 재우기", 3: "성장과 자립"}[scenario]
        draw.text((width - 22, top // 2), section, font=body, fill=GUARD, anchor="rm")
        if scenario == 1:
            tag(draw, (int(child["stockX"]), top + int(child["stockY"])), "창고", STOCK, small, width, True)
        if active:
            label = "보호자 A" if active["role"] == "first" else "보호자 B"
            tag(draw, (int(active["pixelX"]), top + int(active["pixelY"])), label, GUARD, small, width)
        cx, cy = int(child["pixelX"]), int(child["pixelY"])
        tag(draw, (cx, top + cy), child["stage"], CHILD, small, width, True)

        y = top + height
        draw.rectangle((0, y, width, y + bottom), fill=PANEL)
        # Crop the original world render, before any map labels, around the actual drawn actor.
        crop = shot.crop((cx - 62, cy - 40, cx + 62, cy + 40)).resize((248, 160), Image.Resampling.NEAREST)
        canvas.paste(crop, (18, y + 16))
        draw.rectangle((17, y + 15, 266, y + 176), outline=CHILD, width=2)
        draw.text((18, y + 185), f"{child['stage']} 주변 2배 확대", font=small, fill=CHILD)

        px, right = 292, width - 22
        age = int(float(child["years"]))
        elapsed = float(child["clock"])
        draw.text((px, y + 12), f"{age}세 {child['stage']}   ·   주민 시계 {elapsed:.1f}초", font=body, fill=WHITE)
        draw.text((px, y + 51), f"포만감 {float(child['hunger']):.0%}     수면 충족도 {float(child['sleep']):.0%}",
                  font=body, fill=CHILD)
        if scenario == 3:
            abilities = " · ".join(name for mask, name in AUTONOMY if int(child["autonomy"]) & mask)
            detail = f"혼자 할 수 있는 행동    {abilities}"
        else:
            care = {"feeding": "먹이기", "soothing": "재우기", "": "없음"}[child["claim"]]
            detail = f"현재 돌봄    {care}"
            if scenario == 1:
                detail += f"     창고 {child['stock']}끼     보호자 가방 {sum(int(r['bag']) for r in group[1:])}끼"
        draw.text((px, y + 92), detail, font=body, fill=GUARD)
        coords = lambda r: f"({float(r['mapX']):.1f}, {float(r['mapY']):.1f})"
        positions = f"아이 {coords(child)}"
        if active:
            positions += f"     보호자 {coords(active)}"
        if moment == "sleeping" and child["using"] == "1":
            positions += "     침대 사용 중"
        if moment == "working":
            positions += f"     현장 작업량 {float(child['work']):.2f}초"
        draw.text((px, y + 134), positions, font=small, fill=WHITE)
        log = child["journal"]
        if log:
            fit_text(draw, (px, y + 174), f"아이 일지    {log}", right - px, small, GRAY)
        frames.append(canvas.quantize(colors=256, dither=Image.Dither.NONE))
        delays.append(2900 if moment in ("restored", "fed", "rested", "working") else 2100)
    output.parent.mkdir(parents=True, exist_ok=True)
    frames[0].save(output, save_all=True, append_images=frames[1:], duration=delays, loop=0, optimize=False)
    with Image.open(output) as result:
        if result.n_frames != len(groups):
            raise ValueError("Encoded childcare animation is missing frames.")
        result.seek(result.n_frames - 1)
        result.load()
        print(f"{result.n_frames} frames, {result.width} x {result.height} -> {output}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("frames", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--font", type=Path, default=Path("C:/Windows/Fonts/malgun.ttf"))
    args = parser.parse_args()
    encode(args.frames, args.output, args.font)
