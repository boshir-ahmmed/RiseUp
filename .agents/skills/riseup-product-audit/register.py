"""Read the RiseUp register without treating its historical labels as test results."""
import argparse
from collections import Counter
from pathlib import Path
import re

source = Path(__file__).resolve().parents[3] / "REQUIREMENTS_TRACEABILITY.md"
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("ids", nargs="*", help="Requirement IDs, e.g. FR-071 UR-01")
parser.add_argument("--open", action="store_true", help="Partial, not verified and deployment rows")
args = parser.parse_args()
rows = {}
for number, line in enumerate(source.read_text(encoding="utf-8-sig").splitlines(), 1):
    if not re.match(r"^\|\s*(UR|SR|FR|NFR)-\d+\s*\|", line):
        continue
    fields = [part.strip() for part in line.strip("|").split("|", 3)]
    if len(fields) != 4 or not all(fields[:3]) or fields[0] in rows:
        parser.error(f"Malformed or repeated requirement at {source.name} line {number}")
    rows[fields[0]] = fields
if not rows:
    parser.error("No register rows found")
unknown = set(args.ids) - rows.keys()
if unknown:
    parser.error("Unknown IDs " + ", ".join(sorted(unknown)))
print(f"{len(rows)} requirements. Recorded labels only.")
for label, count in sorted(Counter(row[2] for row in rows.values()).items()):
    print(f"{count:4}  {label}")
if args.ids or args.open:
    for key in args.ids or rows:
        row = rows[key]
        if not args.open or row[2] in {"Partial", "Not verified", "Deployment concern"}:
            print(" | ".join(row))
