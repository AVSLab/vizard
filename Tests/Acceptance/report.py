# Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
# SPDX-License-Identifier: ISC
"""Collect independent checks, retain diagnostics, and never count a partial run as clean."""

from collections import Counter
import csv
import json
import time
import traceback


class Review(Exception):
    """The check ran but found something requiring manual review."""


class Report:
    def __init__(self, output):
        self.output = output
        self.rows = []

    def check(self, stage, case, function, *args):
        start = time.monotonic()
        result = None
        try:
            result = function(*args)
            status, detail = "PASS", str(result or "")
            if stage == "Unity":
                detail = "Built a matching temporary diagnostic player"
        except Review as issue:
            status, detail = "REVIEW", str(issue)
        except Exception as error:
            status, detail = "FAIL", f"{type(error).__name__} {error}"
            with (self.output / "failures.log").open("a") as log:
                print(stage, case, file=log)
                traceback.print_exc(file=log)
        duration = round(time.monotonic() - start, 2)
        row = dict(stage=stage, case=case, status=status, seconds=duration, detail=detail)
        with (self.output / "results.csv").open("a", newline="") as stream:
            writer = csv.DictWriter(stream, fieldnames=row)
            if not self.rows:
                writer.writeheader()
            writer.writerow(row)
        self.rows.append(row)
        print(status, stage, case, detail[:240], flush=True)
        return result

    def finish(self, metadata):
        counts = Counter(row["status"] for row in self.rows)
        summary = dict(metadata=metadata, counts=counts, checks=self.rows)
        (self.output / "results.json").write_text(json.dumps(summary, indent=2) + "\n")
        title = "Vizard negative regression results" if metadata.get("negative") else "Vizard acceptance results"
        lines = [f"# {title}", "", metadata["candidate"], "",
                 "| Stage | Pass | Review | Fail |", "|---|---:|---:|---:|"]
        for stage in dict.fromkeys(row["stage"] for row in self.rows):
            totals = Counter(row["status"] for row in self.rows if row["stage"] == stage)
            lines.append(f"| {stage} | {totals['PASS']} | {totals['REVIEW']} | {totals['FAIL']} |")
        lines += ["", "Each row counts checks. One recording can have findings in multiple stages.",
                  "Playback checks cover startup and a short observation window.", ""]
        for row in self.rows:
            if row["stage"] in ("Scheduled", "Image", "Live") and row["status"] == "PASS":
                lines.append("- {case} — {detail}".format(**row))
        if counts["FAIL"] or counts["REVIEW"]:
            lines += ["", "## Findings", ""]
        for row in self.rows:
            if row["status"] != "PASS":
                lines.append("- **{status}** {stage} `{case}` — {detail}".format(**row))
        (self.output / "Summary.md").write_text("\n".join(lines) + "\n")
        print(dict(counts), self.output)
        if counts["FAIL"] or not self.rows:
            return 1
        return 2 if counts["REVIEW"] else 0
