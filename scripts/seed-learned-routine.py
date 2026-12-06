#!/usr/bin/env python3
"""Copy the Winter 25 reel save and seed a fresh learned-routine sandbox."""

import json
from pathlib import Path
import shutil
import tempfile


def main():
    repo = Path(__file__).resolve().parents[1]
    reel = repo / "runs" / "reel-20261204"
    save_name = "Selfplaye66c2d2e1850_454395324"
    source_save = reel / "snapshots" / "Y2-winter-25" / save_name
    source_record = reel / "days" / "Y2-winter-24.json"
    entries = json.loads(source_record.read_text(encoding="utf-8"))["jobEntries"]
    jobs = [entries[index] for index in (0, 8, 14)]
    expected = ["tend_animals", "tend_machines", "put_things_away"]
    if [job["job"] for job in jobs] != expected or any(job["outcome"] != "done" for job in jobs):
        raise SystemExit(f"Unexpected fixture entries in {source_record}")
    if not (source_save / save_name).is_file():
        raise SystemExit(f"Missing source save {source_save}")

    sandbox = Path(tempfile.mkdtemp(prefix="stardewpilot-learned-"))
    shutil.copytree(source_save, sandbox / "config" / "StardewValley" / "Saves" / save_name)
    memory = sandbox / "Mods" / "StardewPilot" / "data" / save_name / "player-1763540715447651397"
    records = memory / "selfplay"
    records.mkdir(parents=True)
    for day in range(22, 25):
        date = f"Y2-winter-{day}"
        record = {"date": date, "selfPlayJobs": len(jobs), "jobEntries": jobs}
        (records / f"{date}.json").write_text(json.dumps(record, indent=2) + "\n", encoding="utf-8")

    print(sandbox)


if __name__ == "__main__":
    main()
