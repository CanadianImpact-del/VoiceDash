"""Sums up a test run as Markdown: how many tests, how long they took, and the speeds. GitHub shows it on the page of each run.

usage: python scripts/results.py <folder with .trx files>
"""
import collections
import datetime
import pathlib
import sys
import xml.etree.ElementTree as ET

NS = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"


def seconds(duration):
    hours, minutes, rest = duration.split(":")
    return int(hours) * 3600 + int(minutes) * 60 + float(rest)


projects, classes, speeds = [], collections.Counter(), []
for file in sorted(pathlib.Path(sys.argv[1]).rglob("*.trx")):
    run = ET.parse(file).getroot()
    methods = {test.get("id"): test.find(f"{NS}TestMethod") for test in run.iter(f"{NS}UnitTest")}
    results = [(methods[r.get("testId")], r) for r in run.iter(f"{NS}UnitTestResult")]
    if not results:
        continue
    if all(method.get("className").endswith(".SpeedTests") for method, _ in results):  # the step that measures them
        for method, result in results:
            said = (result.findtext(f"{NS}Output/{NS}StdOut") or "").strip()
            took, _, most = said.partition(". The most is ")
            speeds.append((method.get("name").replace("_", " "), took, most.rstrip(".")))
        continue
    began, ended = (datetime.datetime.fromisoformat(run.find(f"{NS}Times").get(at)) for at in ("start", "finish"))
    passed = sum(r.get("outcome") == "Passed" for _, r in results)
    projects.append((pathlib.PureWindowsPath(results[0][0].get("codeBase")).stem, len(results), passed, (ended - began).total_seconds()))
    for method, result in results:
        classes[method.get("className").split(".")[-1]] += seconds(result.get("duration", "0:0:0"))

if not projects and not speeds:
    sys.exit("No test results found.")
print("| Tests | How many | Passed | Seconds |\n|---|---:|---:|---:|")
for name, count, passed, took in projects:
    print(f"| {name} | {count} | {passed} | {took:.0f} |")
print("\nThe slowest: " + ", ".join(f"{name} {took:.0f} s" for name, took in classes.most_common(8)) + ".")
if speeds:
    print("\n| Speed | Measured | At most |\n|---|---:|---:|")
    for name, took, most in sorted(speeds):
        print(f"| {name} | {took} | {most} |")
