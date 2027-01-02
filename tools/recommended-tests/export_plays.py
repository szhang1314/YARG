"""Write the plays of a YARG score database as JSON for the checks in this folder (Program.cs, --plays and --picks).

    python export_plays.py <copy of scores.db> <plays.json>

Give it a COPY of <persistent data>/scores/scores.db, never the file the game has open. The result lists every
finished song, newest first: date, artist and name, as the game's Recommended sort reads them. Given a copy of
profiles.db it writes the old picks the same way.
"""
import json
import sqlite3
import sys
from datetime import datetime, timedelta
from pathlib import Path


def main() -> int:
    if len(sys.argv) != 3:
        print(__doc__)
        return 2
    source, target = Path(sys.argv[1]), Path(sys.argv[2])
    con = sqlite3.connect(f"file:{source.as_posix()}?mode=ro", uri=True)
    picks = con.execute("SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'Picks'").fetchone()
    table = "Picks" if picks else "GameRecords"
    rows = con.execute(f"SELECT Date, SongArtist, SongName FROM {table} ORDER BY Date DESC, Id DESC").fetchall()
    con.close()
    # sqlite-net stores a DateTime as .NET ticks: 100 ns since 0001-01-01
    plays = [{"date": (datetime(1, 1, 1) + timedelta(microseconds=ticks // 10)).isoformat(),
              "artist": artist or "", "name": name or ""} for ticks, artist, name in rows]
    target.write_text(json.dumps(plays, ensure_ascii=False, indent=1), encoding="utf-8")
    print(f"{len(plays)} rows of {table} -> {target}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
