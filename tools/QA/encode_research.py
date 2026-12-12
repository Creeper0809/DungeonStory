"""Combine real sandbox cameras and research inspector captures into a captioned GIF."""

import argparse
import csv
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


CAPTIONS = {
    "locked": "연구 전에는 붕대 제작과 함정 착공이 잠겨 있다",
    "first": "첫 연구자가 연구대에서 야전 의학을 조사한다",
    "reloaded": "저장한 월드를 불러오면 연구 진척이 이어진다",
    "paused": "과제를 취소하면 쌓인 진척을 남기고 작업이 멈춘다",
    "resumed": "같은 과제를 다시 예약해 조사를 이어 간다",
    "handoff": "두 번째 연구자가 연구대에 도착해 남은 작업을 맡는다",
    "medicine": "야전 의학을 마쳐 연구대에서 붕대를 만들 수 있다",
    "crafting": "나무 한 개와 식수 한 개로 붕대를 만든다",
    "crafted": "완성된 붕대 한 개가 연구대 재고에 들어왔다",
    "defense": "야전 의학을 마친 뒤 방어 공학을 연구한다",
    "unlocked": "방어 공학을 마쳐 새 함정을 설치할 수 있다",
    "building": "주민이 자재를 나르고 함정을 설치한다",
    "built": "공사가 끝나 출입구 함정이 월드에 놓였다",
    "restored": "다시 불러와도 함정과 붕대, 두 연구의 완료 이력이 남는다",
}

BG, LIGHT, MUTED, ACCENT = "#17242a", "#f1f3ef", "#b9c7c6", "#a4e3c1"


def encode(source, output, font_path):
    with (source / "frames.tsv").open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream, delimiter="\t"))
    if [row["moment"] for row in rows] != list(CAPTIONS):
        raise ValueError("Research captures are missing or out of order.")
    title, normal, small = [ImageFont.truetype(str(font_path), size) for size in (27, 21, 17)]
    frames = []
    for i, row in enumerate(rows, 1):
        if int(row["frame"]) != i:
            raise ValueError(f"Unexpected frame number {row['frame']}.")
        frame = Image.new("RGB", (1000, 680), BG)
        draw = ImageDraw.Draw(frame)
        draw.text((20, 24), CAPTIONS[row["moment"]], font=title, fill=LIGHT)
        with Image.open(source / f"{i:02}.png") as camera:
            frame.paste(camera.convert("RGB").resize((960, 320), Image.Resampling.LANCZOS), (20, 74))
        actor = {"resident": "첫 연구자", "research-relief": "두 번째 연구자"}.get(row["actor"])
        if actor and 0 <= int(row["actorX"]) < 960:
            x, y = 20 + int(row["actorX"]), 74 + int(row["actorY"])
            label_y = max(100, y - 78)
            draw.line((x, label_y + 4, x, y - 14), fill=ACCENT, width=2)
            box = draw.textbbox((x, label_y), actor, font=small, anchor="mb")
            draw.rounded_rectangle((box[0]-7, box[1]-4, box[2]+7, box[3]+4), radius=5, fill=BG)
            draw.text((x, label_y), actor, font=small, fill=ACCENT, anchor="mb")
        with Image.open(source / f"{i:02}-panel.png") as capture:
            panel = capture.convert("RGB")
            scale = min(960 / panel.width, 125 / panel.height)
            panel = panel.resize((max(1, round(panel.width * scale)), max(1, round(panel.height * scale))),
                                 Image.Resampling.LANCZOS)
            frame.paste(panel, (20, 408 + (125 - panel.height) // 2))
        work, required = float(row["work"]), float(row["required"])
        draw.text((20, 546), f"{row['project']}   {work:g} / {required:g}", font=normal, fill=LIGHT)
        researcher = actor or "없음"
        draw.text((435, 548), f"담당   {researcher}", font=small, fill=MUTED)
        draw.text((758, 548), f"완료 기록   {row['logCount']}건", font=small, fill=MUTED)
        draw.rounded_rectangle((20, 583, 980, 590), radius=3, fill="#33464a")
        extent = min(960, max(0, round(960 * work / required)))
        if extent:
            draw.rounded_rectangle((20, 583, 20 + extent, 590), radius=3, fill=ACCENT)
        recipe = "해금" if row["recipeUnlocked"] == "True" else "잠김"
        trap = "설치 완료" if row["built"] == "True" else ("착공 가능" if row["buildingUnlocked"] == "True" else "잠김")
        if float(row["buildRequired"]) > 0:
            trap = f"공사 {row['buildWork']} / {row['buildRequired']}"
        draw.text((20, 614), f"붕대 제작   {recipe}     ·     연구대 붕대   {row['dressings']}개", font=normal, fill=LIGHT)
        draw.text((563, 614), f"출입구 함정   {trap}", font=normal, fill=LIGHT)
        frames.append(frame)
    output.parent.mkdir(parents=True, exist_ok=True)
    frames[0].save(output, save_all=True, append_images=frames[1:], duration=[1750] * (len(frames) - 1) + [2800],
                   loop=0, disposal=2, optimize=True)
    with Image.open(output) as artifact:
        if artifact.n_frames != len(rows):
            raise ValueError("Encoded GIF lost a research scene.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--font", type=Path, default=Path("C:/Windows/Fonts/malgun.ttf"))
    options = parser.parse_args()
    encode(options.source, options.output, options.font)
