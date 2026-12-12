import csv
import json
from pathlib import Path
import struct
import tempfile
import unittest

from summarize_render_frames import CPU_PHASES, join_frames, summarize, match_native
from join_render_spikes import boundary_qpc


class RenderFrameSummaryTests(unittest.TestCase):
    def test_observer_delay_does_not_select_the_following_native_frame(self):
        # The observer samples 80 ticks after each Update boundary. Native start
        # 250 belongs to the following interval, although it precedes raw QPC 280.
        anchors = [(10, 100, 180, 179, 181), (11, 200, 280, 279, 281)]
        timings = [(150, "correct"), (250, "following")]
        status, timing = match_native(1, anchors, timings, [150, 250], 1000, 1000, 1000)
        self.assertEqual(status, "matched")
        self.assertEqual(timing[1], "correct")
        self.assertEqual(boundary_qpc(anchors[1], 1000, 1000), 200)

    def test_ambiguous_native_interval_is_not_guessed(self):
        anchors = [(10, 100, 180, 179, 181), (11, 200, 280, 279, 281)]
        status, timing = match_native(1, anchors, [(150,), (160,)], [150, 160], 1000, 1000, 1000)
        self.assertEqual(status, "multiple-native-starts")
        self.assertIsNone(timing)

    def make_capture(self, root):
        (root / "grid-rendered-profile.json").write_text(json.dumps({"runs": [{"speed": 3, "frames": 2}]}))
        with (root / "update-anchors-3.bin").open("wb") as output:
            output.write(struct.pack("<qq", 1000, 1000))
            for frame, qpc in ((10, 100), (11, 200), (12, 300)):
                output.write(struct.pack("<i4q", frame, qpc, qpc, qpc, qpc))
        with (root / "native-frame-details-3.bin").open("wb") as output:
            output.write(struct.pack("<Q", 1000))
            output.write(struct.pack("<4Q5d", 150, 160, 170, 180, 1, 5, 2, 3, 4))
        headers = ["unityFrame", "workStepDelta", "frameMs", "cameraSubmitMs", *CPU_PHASES,
                   "betweenLoopPhasesMs", "otherLoopPhasesMs", "gridTickMs", "boundaryMs",
                   "gridViewMs", "overlayMs", "gcCollections", "startUpdateRawQpc", "endUpdateRawQpc"]
        with (root / "frame-intervals-3.csv").open("w", newline="") as output:
            writer = csv.DictWriter(output, headers)
            writer.writeheader()
            for frame, work, duration, submit, qpc in ((10, 0, 8, 2, 100), (11, 1, 10, 4, 200)):
                row = dict.fromkeys(headers, 0)
                row.update(dict.fromkeys(CPU_PHASES, 1))
                row.update(unityFrame=frame, workStepDelta=work, frameMs=duration, cameraSubmitMs=submit,
                           startUpdateRawQpc=qpc, endUpdateRawQpc=qpc + 100)
                writer.writerow(row)
        with (root / "render-frames.tsv").open("w", newline="") as output:
            writer = csv.writer(output, delimiter="\t")
            writer.writerow(["frame", "status", "renderBracketMs", "gpuBracketMs", "timelineStatus"])
            writer.writerow([10, "ready", 1.5, 2.5, "pending"])
            writer.writerow([11, "pending", 99, 99, "pending"])

    def test_same_frame_work_partition_and_unavailable_gpu(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            self.make_capture(root)
            rows = list(join_frames(root))
            self.assertEqual(rows[0]["workClass"], "noWork")
            self.assertEqual(rows[0]["cameraGpuMs"], "2.5")
            self.assertEqual(rows[0]["nativeStatus"], "no-prior-update")
            self.assertEqual(rows[1]["mainMs"], 5)
            self.assertIsNone(rows[1]["cameraGpuMs"])
            self.assertEqual(rows[0]["residualMs"], 3)
            report = summarize(rows)["runs"]
            no_work = next(r for r in report if r["group"] == "noWork")
            work = next(r for r in report if r["group"] == "work")
            self.assertEqual(no_work["metrics"]["frameMs"]["p99Ms"], 8)
            self.assertEqual(no_work["metrics"]["cameraSubmitMs"]["p99Ms"], 2)
            self.assertEqual(work["metrics"]["cameraGpuMs"]["samples"], 0)
            self.assertEqual(work["metrics"]["cameraGpuMs"]["missing"], 1)

    def test_missing_interval_is_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            self.make_capture(root)
            (root / "grid-rendered-profile.json").write_text(json.dumps({"runs": [{"speed": 3, "frames": 3}]}))
            with self.assertRaisesRegex(ValueError, "lightweight intervals"):
                list(join_frames(root))


if __name__ == "__main__":
    unittest.main()
