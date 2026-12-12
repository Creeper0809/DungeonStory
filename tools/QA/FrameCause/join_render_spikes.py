"""Join over-budget Unity intervals with CPU timings and D3D11 camera observations."""

import argparse
import csv
import json
from pathlib import Path
import struct


def records(path, delimiter=","):
    with path.open(encoding="utf-8-sig", newline="") as source:
        yield from csv.DictReader(source, delimiter=delimiter)


def boundary_qpc(anchor, stopwatch_hz, qpc_hz):
    """Map the Update boundary, not the later observer sample, onto the QPC clock."""
    _, boundary, qpc, before, after = anchor
    if stopwatch_hz <= 0 or qpc_hz <= 0 or qpc <= 0 or after < before:
        return 0
    midpoint = before + (after - before) // 2
    return qpc - round((midpoint - boundary) * qpc_hz / stopwatch_hz)


def export(directory, destination):
    profile = json.loads((directory / "grid-rendered-profile.json").read_text(encoding="utf-8-sig"))
    wanted = {f["unityFrame"] for run in profile["runs"]
              for f in run["frameCaptures"] if f["overBudget"]}
    cameras = {int(row["frame"]): row for row in records(directory / "render-frames.tsv", "\t")
               if int(row["frame"]) in wanted}
    with destination.open("w", encoding="utf-8", newline="") as output:
        writer = csv.writer(output)
        writer.writerow(["speed", "unityFrame", "frameMs", "actionStarts", "routeSearches", "gc0",
                         "longestPhase", "phaseMs", "nativeStatus", "mainMs", "mainPresentWaitMs",
                         "cameraStatus", "cameraSubmitCpuMs", "cameraRenderThreadMs", "cameraGpuMs",
                         "fenceStatus", "gpuFinishedAtLeastMsBeforeNextUpdate"])
        for run in profile["runs"]:
            speed = run["speed"]
            with (directory / f"update-anchors-{speed}.bin").open("rb") as source:
                stopwatch_hz, qpc_hz = struct.unpack("<qq", source.read(16))
                boundaries = {a[0]: boundary_qpc(a, stopwatch_hz, qpc_hz)
                              for a in struct.iter_unpack("<i4q", source.read())}
            anchors = {int(r["startUnityFrame"]): r for r in records(directory / f"spike-alignment-{speed}.csv")}
            phases = {int(r["frame"]): r for r in records(directory / f"spikes-{speed}.csv")}
            starts = {int(a["startNativeFrameStart"]) for a in anchors.values() if a["startNativeStatus"] == "matched"}
            with (directory / f"native-frame-details-{speed}.bin").open("rb") as native:
                native.read(8)  # timestamp frequency
                timings = {row[0]: row for row in struct.iter_unpack("<4Q5d", native.read()) if row[0] in starts}
            for f in run["frameCaptures"]:
                if not f["overBudget"]:
                    continue
                frame = f["unityFrame"]
                anchor, phase, camera = anchors.get(frame, {}), phases.get(frame, {}), cameras.get(frame, {})
                timing = timings.get(int(anchor.get("startNativeFrameStart", 0)))
                headroom = None
                if (camera.get("timelineStatus") == "observed" and boundaries.get(frame + 1, 0) > 0
                        and qpc_hz > 0 and qpc_hz == int(camera["qpcFrequency"])):
                    ticks = boundaries[frame + 1] - int(camera["independentFenceUpperQpc"])
                    headroom = round(ticks * 1000 / int(camera["qpcFrequency"]), 5)
                ready = camera.get("status") == "ready"
                writer.writerow([speed, frame, f["frameMs"], f["startCalls"], f["routeSearches"],
                                 f["gc0Collections"], phase.get("firstPhase"), phase.get("firstMs"),
                                 anchor.get("startNativeStatus"), timing[5] if timing else None,
                                 timing[6] if timing else None, camera.get("status"), f["cameraSubmitMs"],
                                 camera.get("renderBracketMs") if ready else None,
                                 camera.get("gpuBracketMs") if ready else None,
                                 camera.get("timelineStatus"), headroom])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("destination", type=Path)
    args = parser.parse_args()
    export(args.directory, args.destination)
