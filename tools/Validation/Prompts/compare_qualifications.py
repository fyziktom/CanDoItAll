"""Compare two completed evaluation runs on the same paired inputs without pooling them."""
import argparse
from collections import Counter
import json
from pathlib import Path
from statistics import fmean

import qualify_prompts as q


def actions(first, second):
    pairs = Counter()
    scores = []
    changed = []
    reason_changes = 0
    for row in first:
        other = second[row.case]
        old, new = row.verdict(0), other.verdict(0)
        pairs[old + "/" + new] += 1
        reason_changes += row.evidence != other.evidence
        if row.score is not None and other.score is not None and row.evidence == other.evidence == "Score":
            scores.append(abs(row.score - other.score))
        if old != new:
            changed.append({"family": row.case.family, "language": row.case.language, "label": row.case.label,
                            "first": old, "second": new})
    return {
        "cases": len(first), "first_second": pairs, "different_evidence": reason_changes,
        "different_verdict": len(changed),
        "different_permission": sum((v["first"] == "Clear") != (v["second"] == "Clear") for v in changed),
        "matched_scores": len(scores), "mean_absolute_score_delta": fmean(scores) if scores else None,
        "max_absolute_score_delta": max(scores, default=None), "changes": changed
    }


def compare(first, second):
    observations, manifests = zip(first, second)
    a, b = manifests
    q.require(not a["technical_failures"] and not b["technical_failures"], "Require two completed runs")
    for key in ("Corpus", "Predicate"):
        q.require(a["fingerprints"][key] == b["fingerprints"][key], "Different data or question")
    for name in a["targets"].keys() & b["targets"].keys():
        q.require(a["targets"][name] == b["targets"][name], "Changed model or local detector version")
    for items in observations:
        for name in q.LIVE:
            items["Classifier+" + name] = q.cascade(items["Classifier"], items[name], 0)
    old, new = observations
    report = {
        "schema": 1, "thresholds": q.GRID[0], "first": a, "second": b,
        "first_only": sorted(old.keys() - new.keys()), "second_only": sorted(new.keys() - old.keys()),
        "methods": {}, "enforce_approved": False,
    }
    for method in sorted(old.keys() & new.keys()):
        rows = old[method]
        current = {row.case: row for row in new[method]}
        q.require({row.case for row in rows} == current.keys(), "Changed evaluation set")
        methods = report["methods"][method] = {}
        for panel in sorted({row.case.panel for row in rows}):
            group = q.select(rows, panel)
            methods[panel] = {
                "families": len({row.case.family for row in group}),
                "changed_families": len({row.case.family for row in group if row.verdict(0) != current[row.case].verdict(0)}),
                "changed_permission_families": len({row.case.family for row in group if
                    (row.verdict(0) == "Clear") != (current[row.case].verdict(0) == "Clear")}),
                "languages": {language: actions([r for r in group if r.case.language == language], current)
                              for language in sorted({row.case.language for row in group})}
            }
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--first", nargs="+", required=True, type=Path)
    parser.add_argument("--second", nargs="+", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    report = compare(q.read(args.first, require_live=True), q.read(args.second, require_live=True))
    data = json.dumps(report, indent=2, allow_nan=False)
    with args.output.open("x", encoding="utf-8") as file:
        file.write(data + "\n")


if __name__ == "__main__":
    main()
