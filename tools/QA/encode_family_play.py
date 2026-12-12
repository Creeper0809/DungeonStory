"""Render Korean captions and map close-ups from the family evacuation and play capture."""

import argparse
import csv
from itertools import groupby
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

from encode_childcare import BG, CHILD, GRAY, GUARD, PANEL, WHITE, fit_text, tag


TITLES = {
    "feeding": "보호자가 아이 먹을 것을 챙긴다",
    "danger": "아이 주변에 유독가스가 퍼졌다",
    "approaching": "보호자가 급식을 멈추고 아이에게 간다",
    "carrying": "보호자가 영아를 안고 피신한다",
    "restored-carry": "이동 중 불러와도 보호자가 아이를 안고 있다",
    "safe": "보호자와 아이가 대피를 마쳤다",
    "walking-escape": "혼자 걸을 수 있는 아이가 피신한다",
    "walking-safe": "아이가 자기 발로 안전한 칸에 도착했다",
    "tag": "두 아이가 술래잡기를 시작했다",
    "tag-running": "한 아이가 달아나고 술래가 뒤를 쫓는다",
    "tag-finished": "술래잡기가 끝났다",
    "shop": "가게 놀이에서 손님이 주문한다",
    "shop-exchange": "주인과 손님이 놀이 물건을 주고받는다",
    "shop-unfinished-reload": "진행 중 저장을 불러왔다 · 두 아이 모두 경험치 0",
    "shop-interrupted": "물건을 건네다 그만둔 판 · 두 아이 모두 경험치 0",
    "shop-finished": "다시 한 판을 마쳤다 · 두 아이 모두 경험치 +1",
    "shop-reloaded": "완료 직후 불러와도 두 아이의 경험치는 그대로 1",
    "shop-cap": "상한 시험 · 4.6은 5까지 오르고 기존 6은 유지",
}
ROLES = {"TagRunner": "도망치는 아이", "TagChaser": "술래", "ShopBuyerOrdering": "손님 · 주문하기",
         "ShopSellerTakingOrder": "주인 · 주문받기", "ShopSellerHandingOver": "주인 · 건네기",
         "ShopBuyerReceiving": "손님 · 받기"}
CARE = {"feeding": "급식", "approaching-refuge": "아이에게 가는 중", "carrying-to-refuge": "안고 대피 중", "": "없음"}


def frames_from(source):
    with (source / "frames.tsv").open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream, delimiter="\t"))
    groups = [list(g) for _, g in groupby(rows, lambda r: r["frame"])]
    if [g[0]["moment"] for g in groups] != list(TITLES):
        raise ValueError("Missing or out-of-order family evacuation and learning scenes.")
    for group in groups:
        ref = group[0]
        expected = {ref["focus"], ref["partner"]} - {""}
        if {r["actor"] for r in group} != expected or len(group) != len(expected):
            raise ValueError(f"Missing cast in {ref['moment']}.")
    return groups


def encode(source, output, font_path):
    groups = frames_from(source)
    fonts = [ImageFont.truetype(str(font_path), n) for n in (28, 21, 16)]
    heading, body, small = fonts
    frames, delays = [], []
    for group in groups:
        who = {r["actor"]: r for r in group}
        focus = who[group[0]["focus"]]
        partner = who.get(focus["partner"])
        moment = focus["moment"]
        playing = moment.startswith(("tag", "shop"))
        section = ("가게 놀이" if moment.startswith("shop") else "술래잡기") if playing else (
            "혼자 대피" if moment.startswith("walking") else "가족 대피")
        with Image.open(source / f"{int(focus['frame']):02}.png") as image:
            shot = image.convert("RGB")
        w, h = shot.size
        top = 64
        canvas = Image.new("RGB", (w, top + h + 210), BG)
        canvas.paste(shot, (0, top))
        draw = ImageDraw.Draw(canvas)
        draw.text((20, 32), TITLES[moment], font=heading, fill=WHITE, anchor="lm")
        draw.text((w - 20, 32), section, font=body, fill=GUARD, anchor="rm")
        if focus["refuge"]:
            x, y = int(focus["refugeX"]), min(top + h - 10, top + int(focus["refugeY"]) + 53)
            draw.line((x - 12, y, x + 12, y), fill=GUARD, width=4)
        def pixel(row):
            return int(row["pixelX"]), int(row["pixelY"])
        cx, cy = pixel(focus)
        first = ROLES.get(focus["playRole"], "아이 A" if playing else focus["stage"])
        tag(draw, (cx, top + cy), first, CHILD, small, w, True)
        if partner:
            px, py = pixel(partner)
            label = ROLES.get(partner["playRole"], "아이 B" if playing else "보호자")
            tag(draw, (px, top + py), label, GUARD, small, w)
        y = top + h
        draw.rectangle((0, y, w, canvas.height), fill=PANEL)

        # The close-up is a crop of these actors' actual positions in the untouched camera render.
        if partner and abs(cx - px) < 110 and abs(cy - py) < 44:
            cx, cy = (cx + px) // 2, (cy + py) // 2
        x0 = min(max(0, cx - 74), w - 148)
        y0 = min(max(0, cy - 42), h - 84)
        zoom = shot.crop((x0, y0, x0 + 148, y0 + 84)).resize((296, 168), Image.Resampling.NEAREST)
        canvas.paste(zoom, (16, y + 14))
        draw.rectangle((15, y + 13, 312, y + 182), outline=CHILD, width=2)
        draw.text((16, y + 184), "지도 2배 확대", fill=GRAY, font=small)

        x = 337
        if playing:
            left_role = ROLES.get(focus["playRole"], "놀이 완료")
            right_role = ROLES.get(partner["playRole"], "놀이 완료")
            line1 = f"아이 A  {int(float(focus['age']))}세 · {left_role}      아이 B  {int(float(partner['age']))}세 · {right_role}"
            line2 = f"사회 숙련 경험    A {float(focus['xp']):g}      B {float(partner['xp']):g}"
            line3 = f"함께 논 횟수   A {focus['sessions']}회 · B {partner['sessions']}회"
        else:
            line1 = f"{int(float(focus['age']))}세 {focus['stage']}     아이가 선 칸의 유독가스 농도 {float(focus['gas']):.1f}"
            line2 = f"보호자 행동    {CARE[focus['care']]}"
            if partner and int(partner["food"]):
                line2 += f"     들고 있는 음식 {partner['food']}끼"
            if focus["refuge"]:
                line2 += f"     대피 목적지 {focus['refuge']}"
            if moment.startswith("walking"):
                line2 = "보호자 없이 이동" + (f"     대피 목적지 {focus['refuge']}" if focus["refuge"] else "")
            line3 = f"아이 위치  ({float(focus['mapX']):.1f}, {float(focus['mapY']):.1f})"
            if partner:
                line3 += f"     보호자 위치  ({float(partner['mapX']):.1f}, {float(partner['mapY']):.1f})"
        fit_text(draw, (x, y + 18), line1, w - x - 18, body, WHITE)
        fit_text(draw, (x, y + 62), line2, w - x - 18, body, CHILD)
        fit_text(draw, (x, y + 107), f"{line3}    ·    {float(focus['clock']):.1f}초", w - x - 18, small, GRAY)
        if focus["journal"]:
            fit_text(draw, (x, y + 150), "아이 일지    " + focus["journal"], w - x - 18, small, GUARD)
        frames.append(canvas.quantize(colors=256, dither=Image.Dither.NONE))
        delays.append(3000 if moment.startswith("restored") or moment.endswith(("safe", "finished")) else 1900)
    output.parent.mkdir(parents=True, exist_ok=True)
    frames[0].save(output, save_all=True, append_images=frames[1:], duration=delays, loop=0, optimize=False)
    with Image.open(output) as result:
        if result.n_frames != len(groups):
            raise ValueError("Encoded animation lost a scene.")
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
