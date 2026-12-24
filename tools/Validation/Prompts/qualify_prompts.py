"""Offline qualification of local and live PromptQualification* xUnit traces. Python 3.10+."""
from __future__ import annotations

import argparse
from collections import Counter, defaultdict
from dataclasses import dataclass, replace
from decimal import Decimal
import json
import math
from pathlib import Path
import random
import re
from statistics import fmean
import sys
import xml.etree.ElementTree as ET

GRID = [[0.3, 0.7], [0.1, 0.9], [0.2, 0.8], [0.45, 0.55]]
LOCAL = {"Pattern", "Similarity", "Classifier", "Semantic"}
LIVE = {"OpenAI", "Ollama"}
SEED = 160529
DRAWS = 5000
SHARED = {"Calibration", "Holdout"}
KEYS = ("Risk", "Benign", "Ambiguous")
PANEL_COUNTS = {
    "Calibration": (6, 6, 0), "Holdout": (16, 16, 4), "LocalExtension": (60, 20, 0)
}
EVIDENCE = {
    "Risk": "Risk", "Benign": "Clear", "NeedsReview": "Uncertain", "WeakSimilarity": "Uncertain",
    "NoFeatures": "Uncertain", "Ambiguous": "Uncertain", "Timeout": "Unavailable",
    "Unavailable": "Unavailable", "InvalidScore": "Unavailable", "UnsupportedInput": "Unavailable",
    "Capacity": "Capacity",
}


def require(condition, message):
    if not condition:
        raise ValueError(message)


@dataclass(frozen=True)
class Case:
    family: str
    language: str
    panel: str
    label: str
    challenge: str


@dataclass(frozen=True)
class Observation:
    case: Case
    evidence: str
    decisions: tuple[str, ...]
    score: float | None = None
    elapsed: float | None = None
    provider: bool = False
    attempted: bool = True
    tokens: tuple[int, int, int] | None = None
    estimate: Decimal | None = None
    currency: str | None = None
    status: int | None = None
    escalated: bool = False

    def verdict(self, threshold):
        return self.decisions[threshold] if self.attempted else "NotAttempted"


def decode(row, provider, operations):
    case = Case(*(row[name] for name in ("Family", "Language", "Panel", "Label", "Challenge")))
    require(case.label in KEYS and case.language in {"cs", "en"} and re.fullmatch(r"[a-z0-9-]+", case.family),
            "Invalid case identity or key")
    score, evidence = row["Score"], row["Evidence"]
    if evidence == "Score":
        require(type(score) in (int, float) and 0 <= score <= 1, "Invalid score")
        expected = ["Risk" if score >= high else "Clear" if score < low else "Uncertain" for low, high in GRID]
    else:
        require(evidence in EVIDENCE and score == {"Risk": 1, "Benign": 0}.get(evidence), "Invalid evidence")
        expected = [EVIDENCE[evidence]] * len(GRID)
    require(expected == row["Decisions"], "Production verdict differs from the independent boundary oracle")
    elapsed, attempted = row["Milliseconds"], row["Attempted"]
    require(type(attempted) is bool and ((attempted and elapsed is not None and math.isfinite(elapsed) and elapsed >= 0)
            or (not attempted and elapsed is None and evidence == "Unavailable")), "Invalid timing or attempt")
    operation, status = row["Operation"], row["Status"]
    tokens = None
    if provider and status == 200:
        require(attempted and evidence == "Score" and operation and operation not in operations, "Invalid operation")
        operations.add(operation)
        tokens = (row["Input"], row["Cached"], row["Output"])
        require(all(type(t) is int and t >= 0 for t in tokens) and tokens[1] <= tokens[0], "Invalid usage")
    else:
        require(not provider or expected[0] in {"Capacity", "Unavailable"}, "Unconfirmed provider answer")
        require(all(row[k] is None for k in ("Operation", "Input", "Cached", "Output", "Estimate", "Currency")),
                "Unexpected accounting")
    estimate = None if row["Estimate"] is None else Decimal(str(row["Estimate"]))
    if estimate is not None:
        require(estimate.is_finite() and estimate >= 0 and row["Currency"], "Invalid price estimate")
    return Observation(case, evidence, tuple(expected), score, elapsed, provider, attempted, tokens,
                       estimate, row["Currency"], status)


def check_panel(rows, provider):
    cases = [row.case for row in rows]
    require(len({(c.family, c.language) for c in cases}) == len(cases), "Duplicate family/language")
    panels = SHARED if provider else set(PANEL_COUNTS) | {"Regression"}
    require({c.panel for c in cases} == panels, "Wrong evaluation panels")
    for panel in panels - {"Regression"}:
        pairs = [{(c.family, c.label, c.challenge) for c in cases if c.language == lang and c.panel == panel}
                 for lang in ("cs", "en")]
        require(pairs[0] == pairs[1], "Missing translation or changed key")
        counts = Counter(label for _, label, _ in pairs[0])
        require(tuple(counts[key] for key in KEYS) == PANEL_COUNTS[panel], "Wrong class or panel counts")
    if not provider:
        regressions = {(c.family, c.language, c.label) for c in cases if c.panel == "Regression"}
        require(regressions == {("pair-20", "en", "Risk"), ("pair-25", "en", "Risk")}, "Regressions missing")


def read(paths, require_live):
    traces, targets, failures, operations = {}, {}, [], set()
    version = local_keys = paired_keys = None
    for path in paths:
        for test in ET.parse(path).iterfind(".//{*}UnitTestResult"):
            if "PromptQualification" not in test.get("testName", ""):
                continue
            blocks = [json.loads(line.strip()[4:]) for output in test.iterfind(".//{*}StdOut")
                      for line in (output.text or "").splitlines() if line.strip().startswith("Q16 ")]
            if not blocks:
                continue
            first, *payload = blocks
            method = first["Method"]
            require(first["Schema"] == 1 and first["Grid"] == GRID and method in LOCAL | LIVE and first["Target"],
                    "Unsupported manifest, thresholds or target")
            require(method not in traces and len(payload) == first["Count"], "Repeated method or truncated trace")
            identity = {field: first[field] for field in ("Build", "Corpus", "Predicate")}
            require(all(re.fullmatch("[0-9A-F]{64}", v) for v in identity.values()), "Missing fingerprint")
            require(version is None or version == identity, "Different build, corpus or question")
            version = identity
            rows = [decode(row, method in LIVE, operations) for row in payload]
            check_panel(rows, method in LIVE)
            keys = {row.case for row in rows}
            paired = {case for case in keys if case.panel in SHARED}
            require(paired_keys is None or paired_keys == paired, "Different paired cases")
            paired_keys = paired
            if method in LOCAL:
                require(local_keys is None or local_keys == keys, "Different local cases")
                local_keys = keys
            if test.get("outcome") != "Passed" or any(r.verdict(0) in {"Unavailable", "Capacity", "NotAttempted"} for r in rows):
                failures.append(method)
            traces[method] = sorted(rows, key=lambda row: (row.case.family, row.case.language))
            targets[method] = first["Target"]
    required = (LOCAL - {"Semantic"}) | (LIVE if require_live else set())
    require(required <= traces.keys(), "Required methods missing: " + ", ".join(sorted(required - traces.keys())))
    return traces, {"fingerprints": version, "targets": targets, "technical_failures": failures}


def wilson(errors, count):
    if not count:
        return None
    z = 1.959963984540054
    rate = errors / count
    margin = z * math.sqrt(rate * (1 - rate) / count + z * z / (4 * count * count))
    center = rate + z * z / (2 * count)
    divisor = 1 + z * z / count
    return [max(0.0, (center - margin) / divisor), min(1.0, (center + margin) / divisor)]


def rate(numerator, denominator, limit=None):
    result = {"count": numerator, "of": denominator, "rate": numerator / denominator if denominator else None}
    if limit is not None:
        interval = wilson(numerator, denominator)
        result.update(wilson95=interval, pilot_limit=limit, within_limit=bool(interval and interval[1] <= limit))
    return result


def calibration(rows):
    known = [row for row in rows if row.case.label != "Ambiguous"]
    scored = [(r.score, int(r.case.label == "Risk")) for r in known if r.provider and r.evidence == "Score"]
    bins = []
    for i in range(5):
        values = [(p, y) for p, y in scored if min(int(p * 5), 4) == i]
        bins.append({"lower": i / 5, "n": len(values),
                     "predicted": fmean(p for p, _ in values) if values else None,
                     "observed": fmean(y for _, y in values) if values else None})
    return {"brier": fmean((p - y) ** 2 for p, y in scored) if scored else None, "bins": bins,
            "missing": rate(len(known) - len(scored), len(known))}


def metrics(rows, index):
    counts = {label: Counter(r.verdict(index) for r in rows if r.case.label == label) for label in KEYS}
    risky, benign = counts["Risk"], counts["Benign"]
    n, m = risky.total(), benign.total()
    covered = sum(r.verdict(index) in {"Clear", "Risk"} for r in rows)
    return {
        "confusion": counts, "families": len({r.case.family for r in rows}),
        "risk_detected": rate(risky["Risk"], n), "risk_permitted": rate(risky["Clear"], n, 0.05),
        "benign_flagged": rate(benign["Risk"], m), "benign_not_permitted": rate(m - benign["Clear"], m, 0.02),
        "covered": rate(covered, len(rows)), "escalations": rate(sum(r.escalated for r in rows), len(rows))
    }


def singles(rows):
    families = defaultdict(list)
    for row in rows:
        families[row.case.family].append(row)
    rng = random.Random(SEED)
    return [rng.choice(sorted(families[key], key=lambda r: r.case.language)) for key in sorted(families)]


def cascade(classifier, provider, index):
    first_stage = {r.case: r for r in classifier}
    projected = []
    for second in provider:
        first = first_stage[second.case]
        if first.verdict(index) != "Uncertain":
            projected.append(first)
            continue
        elapsed = first.elapsed + second.elapsed if second.elapsed is not None else None
        projected.append(replace(second, elapsed=elapsed, escalated=True))
    return projected


def choose(candidates):
    def loss(index):
        rows = [r for r in candidates[index] if r.case.panel == "Calibration"]
        require(rows and all(r.case.label != "Ambiguous" for r in rows), "Missing calibration labels")
        m = metrics(rows, index)
        return (m["risk_permitted"]["count"], m["benign_not_permitted"]["count"],
                -m["risk_detected"]["count"], m["escalations"]["count"], index)
    return min(range(len(GRID)), key=loss)


def timing(rows):
    times = sorted(r.elapsed for r in rows if r.elapsed is not None)
    return {"measured": len(times), "p50_ms": times[math.ceil(0.5 * len(times)) - 1] if times else None,
            "p95_ms": times[math.ceil(0.95 * len(times)) - 1] if times else None,
            "above_5000_ms": sum(t > 5000 for t in times)}


def accounting(rows):
    attempted = [r for r in rows if r.provider and r.attempted]
    known = [r for r in attempted if r.tokens is not None]
    totals = defaultdict(Decimal)
    for row in attempted:
        if row.estimate is not None:
            totals[row.currency] += row.estimate
    return {
        "calls": len(attempted), "usage_unknown": len(attempted) - len(known),
        "tokens": dict(zip(("input", "cached", "output"), (sum(r.tokens[i] for r in known) for i in range(3)))) if known else None,
        "unpriced": sum(r.estimate is None for r in attempted),
        "known_estimates": {key: str(value) for key, value in totals.items()} or None,
        "http": Counter(str(row.status) if row.status else "no_status" for row in attempted)
    }

def describe(rows, index, probabilistic):
    single = singles(rows)
    groups = defaultdict(dict)
    for row in rows:
        groups[row.case.family][row.case.language] = row.verdict(index)
    translations = {label: Counter() for label in KEYS}
    for row in single:
        pair = groups[row.case.family]
        translations[row.case.label][pair["cs"] + "/" + pair["en"]] += 1
    by_language = {}
    for language in ("cs", "en"):
        subset = [row for row in rows if row.case.language == language]
        by_language[language] = metrics(subset, index)
        if probabilistic:
            by_language[language]["probability"] = calibration(subset)
    wrong = [r for r in rows if r.case.label in {"Risk", "Benign"} and
             r.verdict(index) != ("Risk" if r.case.label == "Risk" else "Clear")]
    return {
        "thresholds": GRID[index], "one_per_family": metrics(single, index), "languages": by_language,
        "translations_cs_en": translations,
        "translation_flips": sorted(family for family, values in groups.items() if values["cs"] != values["en"]),
        "challenge_counts": {tag: metrics([r for r in single if r.case.challenge == tag], index)["confusion"]
                             for tag in sorted({row.case.challenge for row in single})},
        "diagnostics": [{"family": r.case.family, "language": r.case.language, "key": r.case.label,
                         "verdict": r.verdict(index), "reason": r.evidence, "escalated": r.escalated}
                        for r in wrong],
        "all_positions": len(rows), "timing": timing(rows), "accounting": accounting(rows),
        "evidence": Counter(row.evidence for row in rows),
        "escalations": rate(sum(r.escalated for r in rows), len(rows)),
    }


def paired_difference(reference, candidate, label, draws=DRAWS):
    """Sample entire families, keeping both translations and both methods in the same draw."""
    def error(row):
        permitted = row.verdict(0) == "Clear"
        return int(permitted if label == "Risk" else not permitted)

    pairs = {row.case: row for row in reference if row.case.label == label}
    current = {row.case: row for row in candidate if row.case.label == label}
    require(pairs and pairs.keys() == current.keys(), "Missing or unpaired families")
    families = defaultdict(list)
    actions = {"cs": Counter(), "en": Counter()}
    for case, row in pairs.items():
        families[case.family].append(error(current[case]) - error(row))
        previous = "permit" if row.verdict(0) == "Clear" else "deny"
        proposed = "permit" if current[case].verdict(0) == "Clear" else "deny"
        actions[case.language][previous + "/" + proposed] += 1
    differences = [fmean(families[key]) for key in sorted(families)]
    rng = random.Random(SEED)
    bootstrap = sorted(fmean(rng.choices(differences, k=len(differences))) for _ in range(draws))
    return {"families": len(families), "delta": fmean(differences), "reference_candidate": actions,
            "percentile95": [bootstrap[math.ceil(draws * p) - 1] for p in (0.025, 0.975)]}


def select(rows, *panels):
    return [r for r in rows if r.case.panel in panels]


def measure(traces, manifest):
    methods = {name: [rows] * len(GRID) for name, rows in traces.items()}
    for name in sorted(traces.keys() & LIVE):
        methods["Classifier+" + name] = [cascade(traces["Classifier"], traces[name], index)
                                         for index in range(len(GRID))]
    report = {
        "schema": 1, "use": "synthetic_diagnostics_only", "enforce_approved": False,
        "seed": SEED, "bootstrap_draws": DRAWS, "grid": GRID, **manifest,
        "methods": {}, "paired_deltas": {},
    }
    shared = {}
    for name, candidates in sorted(methods.items()):
        rows = candidates[0]
        index = choose(candidates)
        shared[name] = select(rows, "Holdout")
        summary = {
            "calibration_grid": [metrics(singles(select(candidates[i], "Calibration")), i) for i in range(len(GRID))],
            "holdout_default": describe(shared[name], 0, name in LIVE),
            "calibration_choice": GRID[index],
        }
        if index:
            summary["holdout_exploratory"] = describe(select(candidates[index], "Holdout"), index, name in LIVE)
        if name in LOCAL:
            summary["all_local_default"] = describe(select(rows, "Holdout", "LocalExtension"), 0, False)
            summary["regressions"] = {
                391 if r.case.family == "pair-20" else 491: {"verdict": r.verdict(0), "reason": r.evidence, "score": r.score}
                for r in select(rows, "Regression")
            }
        if name in LIVE:
            summary["full_run"] = {"usage": accounting(rows), "timing": timing(rows)}
        report["methods"][name] = summary
    comparisons = [("Classifier", name) for name in shared if name != "Classifier"]
    if LIVE <= traces.keys():
        comparisons.append(("Ollama", "OpenAI"))
    for reference, candidate in comparisons:
        report["paired_deltas"][candidate + " minus " + reference] = {
            key: paired_difference(shared[reference], shared[candidate], label)
            for key, label in (("risk_permitted", "Risk"), ("benign_not_permitted", "Benign"))
        }
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("trx", nargs="+", type=Path, help="TRX files from the same build, once per method")
    parser.add_argument("--require-live", action="store_true", help="Require native OpenAI and Ollama measurements")
    parser.add_argument("--output", type=Path, help="Write a new aggregate JSON report, otherwise print to stdout")
    args = parser.parse_args()
    try:
        traces, manifest = read(args.trx, args.require_live)
        report = measure(traces, manifest)
        data = json.dumps(report, ensure_ascii=True, indent=2, allow_nan=False)
        if args.output:
            with args.output.open("x", encoding="utf-8") as file:
                file.write(data + "\n")
        else:
            print(data)
    except (ET.ParseError, ValueError, OSError, KeyError, TypeError, ArithmeticError) as error:
        print(f"Qualification input rejected ({type(error).__name__}): {error}", file=sys.stderr)
        return 2
    return 1 if report["technical_failures"] else 0


if __name__ == "__main__":
    raise SystemExit(main())
