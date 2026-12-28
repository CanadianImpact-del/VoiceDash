"""Adds up the coverage of all test projects and fails when it's below the minimum.

usage: python scripts/check-coverage.py <folder with coverage.cobertura.xml files>
"""
import os
import pathlib
import sys
import xml.etree.ElementTree as ET

# Just below what was measured, so it can only go up. The rules on what may run have to be covered best.
# Measured with coverlet 10, which also counts async code that version 6 left out (72% became 70% for the same tests).
# GitHub's machines have no microphone or graphics card, so they reach a little less than a PC.
MINIMUM = {"all": (75, 65), "ActionPolicy.cs": (98, 93)}

lines, branches = {}, {}
for report in pathlib.Path(sys.argv[1]).rglob("coverage.cobertura.xml"):
    for cls in ET.parse(report).getroot().iter("class"):
        # Reports write paths relative to different folders. No two source files here have the same name.
        name = pathlib.PureWindowsPath(cls.get("filename")).name
        for line in cls.iter("line"):
            key = (name, int(line.get("number")))
            lines[key] = lines.get(key, False) or int(line.get("hits")) > 0
            if line.get("branch", "").lower() == "true":
                done, total = line.get("condition-coverage").split("(")[1].rstrip(")").split("/")
                # The best single run: which branches a run took isn't in the report.
                branches[key] = max(branches.get(key, (0, 0)), (int(done), int(total)))
if not lines:
    sys.exit("No coverage reports found.")


def percent(which):
    ours = lambda key: which == "all" or key[0] == which
    hit = [v for k, v in lines.items() if ours(k)]
    took = [v for k, v in branches.items() if ours(k)]
    return 100 * sum(hit) / len(hit), 100 * sum(d for d, _ in took) / max(1, sum(t for _, t in took))


failed = False
for which, (min_line, min_branch) in MINIMUM.items():
    line, branch = percent(which)
    good = line >= min_line and branch >= min_branch
    failed |= not good
    # On GitHub this shows on the run's page.
    mark = "" if "GITHUB_ACTIONS" not in os.environ else "::notice title=Coverage::" if good else "::error title=Coverage::"
    print(f"{mark}{which}: lines {line:.1f}% (minimum {min_line}), branches {branch:.1f}% (minimum {min_branch}){'' if good else '  TOO LOW'}")
if "--files" in sys.argv:
    for name in sorted({k[0] for k in lines}):
        line, branch = percent(name)
        print(f"  {name}: {line:.0f}% / {branch:.0f}%")
sys.exit(1 if failed else 0)
