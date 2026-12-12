"""Render the RoomShopTests public-API observations as an animated diagram."""

import argparse
import csv
import os
from itertools import groupby
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


EVIDENCE = Path(__file__).resolve().parents[2] / "Artifacts/QA/RoomShops"
INK, MUTED = "#192b3b", "#485f71"
MAP_COLORS = [("#d9eee8", "#237264"), ("#e8e4f6", "#6b5692")]


def render(rows, index, count, fonts):
    first = rows[0]
    width, height = 940, 510
    image = Image.new("RGB", (width, height), "#f9faf8")
    draw = ImageDraw.Draw(image)

    def label(x, y, text, size=17, color=INK, bold=False, anchor="la"):
        draw.text((x, y), str(text), font=fonts[size, bold], fill=color, anchor=anchor)

    label(32, 19, "상점의 병합과 분할", 28, bold=True)
    label(35, 60, "Unity 월드의 공개 API에서 읽은 상태를 그린 도식", color=MUTED)
    label(907, 23, f"{index} / {count}", 19, color=MUTED, anchor="ra")
    draw.line((32, 97, 908, 97), fill="#d3dada", width=2)
    label(32, 111, first["stage"], 24, bold=True)

    grid_x, grid_y, grid_width = 40, 191, 860
    cell_width = grid_width / int(first["width"])
    divider = grid_x + int(first["dividerX"]) * cell_width
    def center(coord):
        return round(grid_x + (int(coord) + .5) * cell_width)

    rooms = {}
    for row in sorted(rows, key=lambda item: int(item["x"])):
        rooms.setdefault(row["room"], []).append(row)
    colors = dict(zip(rooms, MAP_COLORS))
    first_room, last_room = list(rooms)[0], list(rooms)[-1]
    for start, end, room in [(grid_x, divider, first_room), (divider, grid_x + grid_width, last_room)]:
        draw.rectangle((start, grid_y, end, 266), fill=colors[room][0])
    for cell in range(int(first["width"]) + 1):
        x = grid_x + cell * cell_width
        draw.line((x, grid_y, x, 266), fill="#b6c5c7", width=1)
    draw.rectangle((grid_x, grid_y, grid_x + grid_width, 266), outline="#839899")
    for row in rows:
        x = center(row["x"])
        if row["cashier"]:
            draw.rounded_rectangle((x - 13, 211, x + 13, 235), radius=4, fill=INK)
            draw.line((x - 7, 219, x + 7, 219), fill="white", width=2)
            draw.rectangle((x + 3, 225, x + 7, 229), fill="white")
        else:
            draw.rectangle((x - 13, 211, x + 13, 235), outline=INK, width=3)
            draw.line((x - 12, 223, x + 12, 223), fill=INK, width=3)
        label(x, 240, "계산대" if row["cashier"] else "진열대", 14, anchor="ma")
        if row["cashier"]:
            cx = center(row["cashierX"])
            draw.polygon([(cx, 205), (cx - 6, 195), (cx + 6, 195)], fill="#1f697b")
    if int(first["customerX"]) >= 0:
        x = center(first["customerX"])
        draw.ellipse((x - 6, 271, x + 6, 283), fill="#b74e23")
    edge = first["boundary"]
    if edge == "Wall":
        draw.rectangle((divider - 4, grid_y, divider + 4, 266), fill=INK)
    elif edge == "OpenDoor":
        for y in range(grid_y, 267, 15):
            draw.line((divider, y, divider, min(y + 7, 266)), fill=INK, width=4)
    edge_name = {"Wall": "벽", "OpenDoor": "열린 문", "Open": "경계 없음"}[edge]
    label(divider, 163, edge_name, 15, bold=True, anchor="ma")
    label(38, 289, "▼ 계산원", 15, "#1f697b")
    label(139, 289, "● 손님", 15, "#b74e23")
    label(906, 289, "한 칸 = 월드 셀 1개", 15, MUTED, anchor="ra")

    for i, (room, fixtures) in enumerate(rooms.items()):
        left = 32 + i * 302
        right = 624 if len(rooms) == 1 else left + 290
        fill, accent = colors[room]
        draw.rounded_rectangle((left, 329, right, 480), radius=12, fill=fill)
        tills = [item for item in fixtures if item["cashier"]]
        shelves = [item for item in fixtures if not item["cashier"]]
        label(left + 15, 340, f"방 {room}", 19, accent, bold=True)
        label(left + 15, 377, f"진열대 {len(shelves)}   계산대 {len(tills)}   직원 {len(tills)}명", 16)
        stock = sum(int(item["stock"]) for item in shelves)
        label(left + 15, 405, f"진열대 식수 {stock}개", 16)
        label(left + 15, 437, f"매출 {fixtures[0]['revenue']}골드  ·  결제 {fixtures[0]['sales']}건", 19, accent, bold=True)

    draw.rounded_rectangle((636, 329, 908, 480), radius=12, fill="#e9eef0")
    label(651, 340, "손님", 19, bold=True)
    if int(first["customerX"]) < 0:
        label(651, 384, "매장에 손님 없음", 17, MUTED)
    else:
        label(651, 377, f"지갑 {first['wallet']}골드", 17)
        label(651, 405, f"미결제 상품 {first['basket']}개", 17)
        phase = {"Paying": "결제 중", "Leaving": "퇴장 중"}.get(first["phase"], first["phase"])
        label(651, 437, phase, 19, "#984822", bold=True)
    return image


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("input", type=Path, nargs="?", default=EVIDENCE / "room-shop-observations.tsv")
    parser.add_argument("--output", type=Path, default=EVIDENCE / "room-shops.gif")
    parser.add_argument("--font", type=Path, default=Path(os.environ.get("WINDIR", "C:/Windows")) / "Fonts/malgun.ttf")
    parser.add_argument("--bold-font", type=Path, default=Path(os.environ.get("WINDIR", "C:/Windows")) / "Fonts/malgunbd.ttf")
    args = parser.parse_args()
    fonts = {(size, bold): ImageFont.truetype(str(args.bold_font if bold else args.font), size)
             for size in [14, 15, 16, 17, 19, 24, 28] for bold in [False, True]}
    with args.input.open(encoding="utf-8-sig", newline="") as stream:
        stages = [list(group) for _, group in groupby(csv.DictReader(stream, delimiter="\t"), key=lambda row: row["stage"])]
    if not stages:
        raise ValueError("No observed stages in " + str(args.input))
    frames = [render(rows, i, len(stages), fonts) for i, rows in enumerate(stages, 1)]
    frames[0].save(args.output, save_all=True, append_images=frames[1:], duration=2300, loop=0, disposal=2)
    with Image.open(args.output) as result:
        if result.n_frames != len(stages):
            raise ValueError("Frame count differs from observed stage count")
    print(f"{args.output} ({len(stages)} stages)")


if __name__ == "__main__":
    main()
