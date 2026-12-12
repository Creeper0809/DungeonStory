"""Combine Unity map captures with observed surgery, pregnancy and newborn records."""

import argparse
import csv
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


SCENES = {
    (1, "started"): "피임 수술 진행 중",
    (1, "canceled"): "피임 수술 취소",
    (1, "completed"): "다시 시행한 피임 수술 완료",
    (1, "sleep"): "피임 수술 후 두 주민이 함께 취침",
    (1, "wake"): "기상 후 임신 여부 확인",
    (2, "pregnant"): "피임 수술을 취소한 경우 · 임신 초기",
    (2, "restored"): "임신 중 저장한 월드 불러오기",
    (2, "term"): "만삭 도달",
    (2, "operating"): "분만 수술 진행 중",
    (2, "canceled"): "분만 수술 취소 후 저장·복원",
    (2, "resumed"): "다시 시작한 분만 수술을 저장·복원",
    (2, "birth"): "분만 완료 · 신생아 합류",
    (2, "restored-birth"): "출산 후 저장·복원 · 지도에서 신생아 선택",
}
BG, INK, MUTED, TEAL = "#14212a", "#f3f6f5", "#b8c7cf", "#a1e4d5"
NAMES = {"resident": "A", "resident-b": "B"}


def encode(source, output, font_path):
    with (source / "frames.tsv").open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream, delimiter="\t"))
    files = sorted(source.glob("*.png"))
    if ([int(p.stem) for p in files] != [int(r["frame"]) for r in rows] or
            [(int(r["scenario"]), r["moment"]) for r in rows] != list(SCENES)):
        raise ValueError("Expected both medical scenarios and their corresponding map captures.")
    observations = dict(zip(SCENES, rows))
    for scenario in (1, 2):
        if observations[scenario, "canceled"]["operation"]:
            raise ValueError("A canceled operation is still running.")
    if observations[1, "completed"]["protected"] != "1" or observations[1, "wake"]["pregnant"] != "0":
        raise ValueError("The recorded contraception and waking state are inconsistent.")
    if rows[-1]["child"] != rows[-2]["child"] or not rows[-1]["child"]:
        raise ValueError("The newborn was not preserved across reload.")
    inspected = (source / "newborn-inspection.txt").read_text(encoding="utf-8-sig")
    if not inspected.startswith(rows[-1]["child"]):
        raise ValueError("The map inspector did not identify the restored newborn.")

    heading, body, small = (ImageFont.truetype(str(font_path), n) for n in (28, 21, 17))
    frames, delays = [], []
    for path, row in zip(files, rows):
        case = int(row["scenario"])
        moment = row["moment"]
        with Image.open(path) as shot:
            width, h = shot.size
            top = 66
            canvas = Image.new("RGB", (width, top + h + 206), BG)
            canvas.paste(shot, (0, top))
        draw = ImageDraw.Draw(canvas)
        draw.text((24, 33), SCENES[case, moment], anchor="lm", font=heading, fill=INK)
        draw.text((width - 24, 33), "피임 수술" if case == 1 else "임신과 분만",
                  anchor="rm", font=small, fill=MUTED)
        groups = {}
        for label, col in (("A", "motherX"), ("B", "partnerX"), ("의료진", "doctorX"), ("신생아", "childX")):
            x = int(row[col])
            if x >= 0:
                groups.setdefault(x, []).append(label)
        for i, (x, people) in enumerate(sorted(groups.items())):
            label = " · ".join(people)
            y = top + h // 2 - (91 if i % 2 else 66)
            color = "#ffdc97" if "신생아" in people else TEAL
            draw.line((x, y + 12, x, top + h // 2 - 34), fill=color, width=2)
            box = draw.textbbox((x, y), label, anchor="mm", font=small)
            draw.rounded_rectangle((box[0] - 7, box[1] - 4, box[2] + 7, box[3] + 4),
                                   radius=4, fill=BG, outline=color)
            draw.text((x, y), label, font=small, anchor="mm", fill=color)

        y = top + h
        operation = row["operation"] or "없음"
        if row["operation"]:
            operation += f"   {float(row['work']):.0%}"
        pregnancy = f"{row['stage']}   {float(row['gestation']):.1%}" if row["pregnant"] == "1" else "임신 없음"
        for x, label, value in ((24, "A의 피임 수술", "받음" if row["protected"] == "1" else "받지 않음"),
                                (290, "A의 임신 상태", pregnancy), (557, "현재 수술", operation),
                                (873, "등록 주민", f"{row['population']}명")):
            draw.text((x, y + 27), label, font=small, anchor="lm", fill=MUTED)
            draw.text((x, y + 69), value, font=body, anchor="lm", fill=INK)
        draw.line((24, y + 104, width - 24, y + 104), fill="#415461")
        if row["child"]:
            detail = f"신생아  {row['child']}     ·     {int(float(row['years']))}세     ·     지도 위치 {row['childCell']}"
            second = f"부모  {NAMES[row['parentA']]} · {NAMES[row['parentB']]}"
            if moment == "restored-birth":
                second += "     ·     같은 주민을 지도에서 선택해 확인"
        elif moment in ("sleep", "wake"):
            detail = f"2인 침대 점유    {row['occupants']} / 2석"
            second = "A와 B의 공동 수면 후 임신 상태 확인" if moment == "wake" else "A와 B가 같은 침대를 사용 중"
        elif row["operation"]:
            detail = f"담당 의료진    {row['clinician']}"
            second = "진행 중인 수술을 불러온 상태" if moment == "resumed" else "수술 진행 상태"
        else:
            detail = "신생아 없음"
            second = "임신 중 저장한 진행률 복원" if moment == "restored" else ""
        draw.text((24, y + 138), detail, font=body, fill=TEAL, anchor="lm")
        draw.text((24, y + 176), second, font=small, fill=MUTED, anchor="lm")
        frames.append(canvas.quantize(colors=256, dither=Image.Dither.NONE))
        delays.append(3500 if moment in ("birth", "restored-birth", "restored", "canceled") else 2200)
    output.parent.mkdir(parents=True, exist_ok=True)
    frames[0].save(output, save_all=True, append_images=frames[1:], duration=delays, loop=0, optimize=False)
    with Image.open(output) as result:
        if result.n_frames != len(rows):
            raise ValueError("Encoded animation is missing a medical scene.")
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
