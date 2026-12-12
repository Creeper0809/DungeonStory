"""Encode the GuardLife Play verification's camera frames and recorded simulation state."""
import argparse
import csv
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


CAPTIONS = {
    "patrol": "동쪽 감시 요새의 상층 순찰병",
    "patrol-step": "순찰병이 다음 칸으로 이동한다",
    "to-meal": "허기가 진 순찰병이 식사를 하러 간다",
    "route-reload": "저장을 불러온 뒤 같은 칸에서 식사 경로를 이어간다",
    "meal": "식당에서 배급 한 끼를 먹는다",
    "return": "식사를 마치고 순찰하던 곳으로 돌아간다",
    "duty": "순찰 근무에 복귀한다",
    "resumed-step": "다음 순찰 지점으로 이동한다",
    "approach": "원정대원이 상층 샛길에서 순찰병에게 접근한다",
    "wounded": "교전 중에 순찰병이 다친다",
    "wound-reload": "전투 중 저장을 불러와 부상과 포만감을 확인한다",
    "captured": "부상당한 순찰병을 생포하고 귀환 감옥 자리를 예약한다",
    "capture-reload": "저장 복원 후에도 같은 포로의 부상과 포만감을 유지한다",
    "returned-prisoner": "원정대가 귀환해 포로를 감옥으로 인계한다",
    "prisoner-reload": "다시 불러와도 수감자 한 명과 같은 신체를 유지한다",
    "escort": "귀환한 대원이 포로를 실제 감옥까지 호송한다",
    "detained": "감옥에 도착해 호송 예약을 해제하고 수감한다",
}


def encode(source, output, font):
    report = source.parent / "grid-play.txt"
    if not report.exists() or not report.read_text(encoding="utf-8-sig").startswith("PASS\nGUARD_LIFE=PASS"):
        raise ValueError("The Unity guard-life verification must pass before publishing its footage.")
    with (source / "frames.tsv").open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream, delimiter="\t"))
    stages = [r["moment"] for r in rows]
    required = ["patrol", "patrol-step", "to-meal", "route-reload", "meal", "duty",
                "resumed-step", "wounded", "wound-reload", "captured", "capture-reload", "returned-prisoner", "prisoner-reload", "detained"]
    positions = [stages.index(stage) for stage in required]
    if positions != sorted(positions) or len({row["id"] for row in rows}) != 1:
        raise ValueError("Missing chronological evidence for a single actor")
    if not any(row["moment"] == "return" for row in rows):
        raise ValueError("Missing guard return movement")
    if any(p["role"] != "prisoner" for p in rows[stages.index("returned-prisoner"):]):
        raise ValueError("Prisoner membership is missing after returning")
    if any(p["role"] == "prisoner" for p in rows[:stages.index("returned-prisoner")]):
        raise ValueError("A captured guard must remain at the fortress until returning")
    frames, durations = [], []
    title, info = (ImageFont.truetype(str(font), size) for size in (25, 18))
    for number, row in enumerate(rows, 1):
        if int(row["frame"]) != number:
            raise ValueError(f"Missing capture {number}")
        with Image.open(source / f"{number:03}.png") as raw:
            if raw.size != (2560, 1440):
                raise ValueError("GuardLife requires the QHD offscreen game camera.")
            capture = raw.convert("RGB").resize((1024, 576), Image.Resampling.LANCZOS)
        frame = Image.new("RGB", (1024, 682), "#121d22")
        frame.paste(capture, (0, 0))
        draw = ImageDraw.Draw(frame)
        x, y = (round(float(row[k]) * .4) for k in ("pixelX", "pixelY"))
        if not (0 <= x < 1024 and 0 <= y < 576):
            raise ValueError(f"Actor outside the game camera at frame {number}")
        # The pointer refers to the live actor's projection in this camera frame.
        draw.polygon([(x - 5, y - 55), (x + 5, y - 55), (x, y - 46)], fill="#ffe28b", outline="#332b20")
        moment = row["moment"]
        draw.text((18, 584), CAPTIONS[moment], font=title, fill="#f6f3e9")
        wound = float(row["wound"])
        role = "본거지 수감자" if row["role"] == "prisoner" else "요새 수비병"
        supplies = "귀환 후 감옥 호송" if row["role"] == "prisoner" else f"요새 배급 {row['stock']}개"
        condition = f"부상 {row['part']}  ({wound:.2f})" if wound > 0 else "부상 없음"
        draw.text((19, 625), f"{role}    좌표 ({row['x']}, {row['y']})    포만감 {float(row['satiety']):.1%}"
                  f"    {supplies}    {condition}", font=info, fill="#badaca")
        draw.text((19, 651), row["id"], font=info, fill="#aebbbe")
        frames.append(frame)
        durations.append(320 if moment in {"to-meal", "return", "approach", "escort"} else 1450)
    durations[-1] = 2250
    output.parent.mkdir(parents=True, exist_ok=True)
    frames[0].save(output, save_all=True, append_images=frames[1:], duration=durations,
                   loop=0, disposal=2, optimize=True)
    with Image.open(output) as saved:
        if saved.n_frames != len(rows):
            raise ValueError("The GIF does not contain every captured frame")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--font", type=Path, default=Path("C:/Windows/Fonts/malgun.ttf"))
    args = parser.parse_args()
    encode(args.source, args.output, args.font)
