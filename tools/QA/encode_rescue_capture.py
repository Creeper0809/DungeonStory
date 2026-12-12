"""Build a GIF from the isolated rescue Player's camera frames and observations.

From the Unity repository in PowerShell, choose a fresh evidence directory per run:

    $batch = Join-Path $PWD ('Artifacts/QA/Rescue-' + (Get-Date -Format yyyyMMdd-HHmmss))
    $build = Join-Path $batch 'build'
    $run = Join-Path $batch 'run'
    & ./Tools/QA/run_isolated_unity_batch.ps1 -Mode edit -SerializedStartup -ExecuteMethod DungeonStory.World.Editor.GridRenderedPlayerBuild.RunForBatch -OutputDirectory $build
    $exe = Join-Path $build 'unity-evidence/Player/DungeonStory.exe'
    $previous = $env:DUNGEONSTORY_QA_FACILITY_INTERACTIONS
    try {
        $env:DUNGEONSTORY_QA_FACILITY_INTERACTIONS = 'film-rescue'
        & ./Tools/QA/run_isolated_unity_batch.ps1 -Mode player -ExecuteMethod GridRenderedBenchmark.RunResidentDefense -UnityExecutable $exe -OutputDirectory $run
    } finally { $env:DUNGEONSTORY_QA_FACILITY_INTERACTIONS = $previous }
    python ./tools/QA/encode_rescue_capture.py (Join-Path $run 'rescue-frames') (Join-Path $run 'rescue.gif')

The encoder requires Pillow and a Hangul font. The TSV contains one simulation observation per PNG.
"""

import argparse
import csv
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


def caption(row):
    phase = row["criticalPhase"]
    if phase == "InBed":
        return "교대 구조자가 중환자를 병상에 인계했다"
    if row["replacement"]:
        return "교대 구조자가 환자를 이어받아 남은 길을 운반한다"
    if row["interrupted"] == "True":
        return "운반 도중 첫 구조자가 쓰러져 다른 주민이 구조에 나선다"
    if row["fieldRecords"] == "1":
        return "대기 환자의 응급 처치가 끝났다"
    if row["fieldOrder"] == "True":
        return "의식이 있는 대기 환자에게 현장에서 붕대를 감는다"
    if phase == "Carrying":
        return "구조자가 의식이 없는 환자를 병상으로 옮긴다"
    if row["bed"]:
        return "의식이 없는 환자에게 하나뿐인 병상을 먼저 배정했다"
    return "부상자 두 명이 쓰러졌다. 병상은 오른쪽에 하나 있다"


def encode(source, output, font_path):
    with (source / "frames.tsv").open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream, delimiter="\t"))
    files = sorted(source.glob("*.png"))
    if not rows or [f.stem for f in files] != [f"{int(row['frame']):04d}" for row in rows]:
        raise ValueError("Camera frames and simulation records disagree")
    if rows[-1]["criticalPhase"] != "InBed" or rows[-1]["arrivalRecords"] != "1":
        raise ValueError("Missing verified handover")
    if not any(row["fieldOrder"] == "True" for row in rows) or rows[-1]["fieldRecords"] != "1":
        raise ValueError("Missing field dressing")
    first, replacement = rows[-1]["first"], rows[-1]["replacement"]
    if not first or not replacement or first == replacement:
        raise ValueError("Missing new carrier")

    title = ImageFont.truetype(str(font_path), 28)
    small = ImageFont.truetype(str(font_path), 20)
    label_font = ImageFont.truetype(str(font_path), 16)
    frames, delays = [], []
    last_title = None
    for shot, row in zip(files, rows):
        with Image.open(shot) as src:
            width, height = src.size
            canvas = Image.new("RGB", (width, height + 112), "#14212b")
            canvas.paste(src, (0, 56))
        draw = ImageDraw.Draw(canvas)
        text = caption(row)
        draw.text((20, 28), text, font=title, anchor="lm", fill="#f7fafc")
        draw.text((width - 20, 28), f"{row['time']}초", font=small, anchor="rm", fill="#bdd5df")

        # Horizontal marker positions come from the Unity world camera's projection of each authoritative cell.
        markers = [("중환자", "criticalPixel", 64, "#ffe6d7"),
                   ("대기 환자", "waitingPixel", 91, "#bce9ff"),
                   ("병상", "bedPixel", 36, "#d2f0cc")]
        carrier_x = int(row["carrierPixel"])
        if carrier_x >= 0:
            markers.append(("교대 구조자" if row["interrupted"] == "True" and row["carrier"] != first else "구조자",
                            "carrierPixel", 235, "#ffdf96"))
        for name, column, offset, color in markers:
            x = int(row[column])
            y = 56 + offset
            box = draw.textbbox((x, y), name, font=label_font, anchor="mm")
            draw.rounded_rectangle((box[0] - 5, box[1] - 3, box[2] + 5, box[3] + 3),
                                   radius=3, fill="#1a2933", outline=color)
            draw.text((x, y), name, font=label_font, anchor="mm", fill=color)
            tip = -1 if offset > height / 2 else 1
            draw.line((x, y + tip * 15, x, y + tip * 25), fill=color, width=2)

        phase = {"Waiting": "대기", "Approaching": "구조자 접근", "Carrying": "운반 중",
                 "WalkingToBed": "병상으로 이동", "InBed": "병상 도착"}.get(row["criticalPhase"], "발견 전")
        status = (f"중환자  {phase}      대기 환자 실혈률  {float(row['bloodLoss']):.1%}      "
                  f"붕대 재고  {row['stock']}개      현장 처치 완료  {row['fieldRecords']}회")
        draw.text((20, height + 83), status, font=small, anchor="lm", fill="#e1edf0")
        frames.append(canvas.quantize(colors=256, dither=Image.Dither.NONE))
        delays.append(750 if text != last_title else 100)
        last_title = text
    delays[-1] = 1700
    output.parent.mkdir(parents=True, exist_ok=True)
    frames[0].save(output, save_all=True, append_images=frames[1:], duration=delays, loop=0, optimize=False)
    with Image.open(output) as result:
        if result.n_frames < 5:
            raise ValueError("GIF lost the filmed stages")
        result.seek(result.n_frames - 1)
        result.load()
        print(f"{len(rows)} source frames, {result.n_frames} GIF frames -> {output}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("frames", type=Path, help="Rescue Player's rescue-frames directory")
    parser.add_argument("output", type=Path, help="Destination GIF")
    parser.add_argument("--font", type=Path, default=Path("C:/Windows/Fonts/malgun.ttf"))
    args = parser.parse_args()
    encode(args.frames, args.output, args.font)
