"""Join lightweight all-frame intervals to the same camera frame and summarize work/no-work.

CPU phases partition the Update-to-Update interval. Camera submission is nested in
LateUpdate; render-thread and GPU brackets overlap CPU work and must not be added.
Residual means phases outside the selected CPU brackets, not an OS scheduling diagnosis.
"""

import argparse
from bisect import bisect_right
from collections import Counter
import csv
import json
import math
from pathlib import Path
import struct

from join_render_spikes import records, boundary_qpc


CPU_PHASES = ("batchModeUpdateMs", "scriptUpdateMs", "scriptLateUpdateMs",
              "finishFrameRenderingMs", "playerSendFrameCompleteMs")
METRICS = ("frameMs", "cameraSubmitMs", *CPU_PHASES, "betweenLoopPhasesMs",
           "otherLoopPhasesMs", "residualMs", "gridTickMs", "boundaryMs",
           "gridViewMs", "overlayMs", "mainMs", "mainPresentWaitMs",
           "cameraRenderThreadMs", "cameraGpuMs")


def native_frames(directory, speed):
    with (directory / f"update-anchors-{speed}.bin").open("rb") as source:
        stopwatch_hz, qpc_hz = struct.unpack("<qq", source.read(16))
        anchors = list(struct.iter_unpack("<i4q", source.read()))
    with (directory / f"native-frame-details-{speed}.bin").open("rb") as source:
        native_hz, = struct.unpack("<Q", source.read(8))
        timings = list(struct.iter_unpack("<4Q5d", source.read()))
    return stopwatch_hz, qpc_hz, native_hz, anchors, timings


def match_native(index, anchors, timings, starts, qpc_hz, native_hz, stopwatch_hz):
    if index == 0:
        return "no-prior-update", None
    previous, current = anchors[index - 1], anchors[index]
    if previous[0] + 1 != current[0]:
        return "nonadjacent-updates", None
    previous_boundary = boundary_qpc(previous, stopwatch_hz, qpc_hz)
    current_boundary = boundary_qpc(current, stopwatch_hz, qpc_hz)
    if qpc_hz <= 0 or qpc_hz != native_hz or previous_boundary <= 0 or current_boundary <= previous_boundary:
        return "clock-unavailable", None
    low = bisect_right(starts, previous_boundary)
    if low == len(starts) or starts[low] > current_boundary:
        return "missing-native-start", None
    if low + 1 < len(starts) and starts[low + 1] <= current_boundary:
        return "multiple-native-starts", None
    return "matched", timings[low]


def join_frames(directory):
    profile = json.loads((directory / "grid-rendered-profile.json").read_text(encoding="utf-8-sig"))
    cameras = {}
    for row in records(directory / "render-frames.tsv", "\t"):
        frame = int(row["frame"])
        if frame in cameras:
            raise ValueError(f"Duplicate camera frame {frame}")
        cameras[frame] = row
    for run in profile["runs"]:
        speed = run["speed"]
        stopwatch_hz, qpc_hz, native_hz, anchors, timings = native_frames(directory, speed)
        timings.sort(key=lambda row: row[0])
        starts = [row[0] for row in timings]
        anchor_indices = {row[0]: index for index, row in enumerate(anchors)}
        count = 0
        for interval in records(directory / f"frame-intervals-{speed}.csv"):
            frame = int(interval["unityFrame"])
            work = int(interval["workStepDelta"])
            if work < 0:
                raise ValueError(f"Completed work count decreased at frame {frame}")
            index = anchor_indices[frame]
            if (index + 1 >= len(anchors) or anchors[index + 1][0] != frame + 1
                    or anchors[index][2] != int(interval["startUpdateRawQpc"])
                    or anchors[index + 1][2] != int(interval["endUpdateRawQpc"])):
                raise ValueError(f"Interval/anchor mismatch at frame {frame}")
            status, timing = match_native(index, anchors, timings, starts, qpc_hz, native_hz, stopwatch_hz)
            row = {"speed": speed, "unityFrame": frame, "workStepDelta": work,
                   "workClass": "work" if work else "noWork", **interval}
            row["nativeStatus"] = status
            row["mainMs"] = timing[5] if timing else None
            row["mainPresentWaitMs"] = timing[6] if timing else None
            phases = [float(interval[key]) for key in CPU_PHASES]
            row["residualMs"] = float(interval["frameMs"]) - sum(phases) if min(phases) >= 0 else None
            camera = cameras.get(frame, {})
            ready = camera.get("status") == "ready"
            row["cameraStatus"] = camera.get("status", "missing")
            row["cameraRenderThreadMs"] = camera.get("renderBracketMs") if ready else None
            row["cameraGpuMs"] = camera.get("gpuBracketMs") if ready else None
            row["fenceStatus"] = camera.get("timelineStatus", "missing")
            row["gpuFinishedAtLeastMsBeforeNextUpdate"] = None
            if (camera.get("timelineStatus") == "observed" and qpc_hz > 0
                    and int(camera["qpcFrequency"]) == qpc_hz):
                row["gpuFinishedAtLeastMsBeforeNextUpdate"] = (
                    boundary_qpc(anchors[index + 1], stopwatch_hz, qpc_hz)
                    - int(camera["independentFenceUpperQpc"])) * 1000 / qpc_hz
            count += 1
            yield row
        if count != run["frames"]:
            raise ValueError(f"Speed {speed}: {count} lightweight intervals for {run['frames']} measured frames")


def summarize(rows):
    result = {"percentile": "nearest-rank", "notes": [
        "noWork means workStepDelta == 0; AI, combat, environment and rendering may still run.",
        "cameraSubmitMs is nested in scriptLateUpdateMs; GPU and render-thread times overlap CPU phases.",
        "residualMs is outside the selected CPU phases; it does not identify OS scheduling or GPU waits.",
        "GPU/render-thread percentiles include ready same-frame camera samples only; inspect missing counts.",
        "A negative GPU completion headroom cannot establish that the CPU waited for the GPU."], "runs": []}
    for speed in sorted({row["speed"] for row in rows}):
        for group in ("all", "noWork", "work"):
            selected = [r for r in rows if r["speed"] == speed and (group == "all" or r["workClass"] == group)]
            entry = {"speed": speed, "group": group, "frames": len(selected), "metrics": {},
                     "cameraStatuses": dict(Counter(r["cameraStatus"] for r in selected)),
                     "nativeStatuses": dict(Counter(r["nativeStatus"] for r in selected))}
            for key in METRICS:
                values = sorted(float(r[key]) for r in selected if r.get(key) not in (None, "")
                                and math.isfinite(float(r[key])) and float(r[key]) >= 0)
                entry["metrics"][key] = {"samples": len(values), "missing": len(selected) - len(values),
                    "p50Ms": values[math.ceil(.50 * len(values)) - 1] if values else None,
                    "p99Ms": values[math.ceil(.99 * len(values)) - 1] if values else None,
                    "maxMs": values[-1] if values else None}
            result["runs"].append(entry)
    return result


def export(directory, destination, summary):
    rows = list(join_frames(directory))
    if not rows:
        raise ValueError("No measured intervals")
    with destination.open("w", encoding="utf-8", newline="") as output:
        writer = csv.DictWriter(output, fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    summary.write_text(json.dumps(summarize(rows), ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("destination", type=Path)
    parser.add_argument("summary", type=Path)
    args = parser.parse_args()
    export(args.directory, args.destination, args.summary)
