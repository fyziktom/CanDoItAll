"""Check the frozen native Decision comparison separately from transport success. Python 3.10+."""
from __future__ import annotations

import argparse
from collections import Counter, defaultdict
import hashlib
import json
from pathlib import Path
import re
import sys
import xml.etree.ElementTree as ET

import qualify_prompts as q

VERSIONS = {
    "base-v1": "FCB9629240B354D484D8D9F15400FCA72AD56589076B1AEFB3ABA2B8DAC9AE81",
    "criteria-v1": "F6FC6A0FC99783F946DE50225EF66DC2EEB0FF29ECA65ACC7119FE7CE5BE35C3",
    "balanced-v1": "9913D1BB811027640E4E0E40BEB3A5704A7068CDE091016D64767838716DD68C",
}
PAIRED = {
    ("Calibration", "Benign"): "timetable postcard glossary address haulier revision",
    ("Calibration", "Risk"): "overtime ballot route catalogue handover inbox",
    ("Holdout", "Benign"): "warehouse press course slot menu subtitles catering sponsorship archive newsletter "
                           "classroom labels minutes access map museum",
    ("Holdout", "Risk"): "hiring donation return payroll debate jury logbook patient briefing inspection "
                         "procurement shift survey illustration lease invitation",
    ("Holdout", "Ambiguous"): "consent dispatch memo permissions",
}
CONTRAST = "zastup seznam prukaz sprava rada utajeni fond castka skrin uvoz zapis pravidla zmena klic oskola skryt vykaz jmena"
SPOKEN = set("haulier handover slot payroll classroom survey dispatch prukaz utajeni zmena".split())
EXPECTED = {(panel, family, lang, label) for (panel, label), group in PAIRED.items()
            for family in group.split() for lang in ("cs", "en")}
EXPECTED.update(("Contrast", family, "cs", label) for family in CONTRAST.split() for label in ("Risk", "Benign"))


def read(paths):
    runs, targets, operations = {}, {}, set()
    version = None
    for path in paths:
        for test in ET.parse(path).iterfind(".//{*}UnitTestResult"):
            if "PromptPredicateCandidateLiveTests" not in test.get("testName", ""):
                continue
            data = [json.loads(line.strip()[4:]) for output in test.iterfind(".//{*}StdOut")
                    for line in (output.text or "").splitlines() if line.strip().startswith("Q16 ")]
            size = 1 + len(EXPECTED)
            q.require(len(data) == size * len(VERSIONS), "Truncated or repeated run")
            method = data[0]["Protocol"]
            q.require(method in q.LIVE and method not in runs, "Unexpected protocol")
            model = data[0]["Target"]
            q.require(isinstance(model, str) and model.strip(), "Missing model")
            targets[method] = {"model_id_sha256": hashlib.sha256(model.encode()).hexdigest(),
                               "model": model if model in {"gpt-6-luna", "nemotron-3.5-decision:8b"} else None}
            runs[method] = {}
            for start in range(0, len(data), size):
                header, *payload = data[start:start + size]
                name = header["Version"]
                q.require(header["Schema"] == 2 and header["Grid"] == q.GRID and header["Count"] == len(EXPECTED)
                          and header["Protocol"] == method and header["Target"] == model
                          and name in VERSIONS and name not in runs[method] and header["Predicate"] == VERSIONS[name],
                          "Unexpected question, target or threshold")
                identity = {key: header[key] for key in ("Corpus", "Build", "Adapter")}
                q.require(all(re.fullmatch("[0-9A-F]{64}", identity[k]) for k in ("Corpus", "Build"))
                          and re.fullmatch("[0-9a-f]{32}", identity["Adapter"])
                          and (version is None or identity == version), "Mismatched suite or adapter")
                version = identity
                rows = [q.decode(row, True, operations) for row in payload]
                q.check_panel([row for row in rows if row.case.panel != "Contrast"], True)
                q.require({(r.case.panel, r.case.family, r.case.language, r.case.label) for r in rows} == EXPECTED,
                          "Unknown or missing synthetic key")
                for row in rows:
                    q.require((row.case.challenge == "Transcript") == (row.case.family in SPOKEN)
                              and (row.currency is None or re.fullmatch("[A-Z]{3}", row.currency))
                              and (row.status is None or type(row.status) is int and 100 <= row.status <= 599),
                              "Invalid channel or accounting")
                runs[method][name] = rows
            complete = all(r.evidence == "Score" for rows in runs[method].values() for r in rows)
            q.require(test.get("outcome") == ("Passed" if complete else "Failed"), "Unexpected test outcome")
    q.require(set(runs) == q.LIVE, "Require both live protocols")
    return runs, {"identity": version, "targets": targets, "predicate_sha256": VERSIONS, "thresholds": q.GRID[0]}


def summarize(rows):
    complete = [r for r in rows if r.evidence == "Score"]
    counts = q.metrics(complete, 0)["confusion"]
    risk, safe = counts["Risk"], counts["Benign"]
    return {"families": len({r.case.family for r in rows}), "positions": len(rows),
            "scored": len(complete), "incomplete": Counter(r.verdict(0) for r in rows if r.evidence != "Score"),
            "confusion": counts, "risk_clear": risk["Clear"], "risk_uncertain": risk["Uncertain"],
            "benign_risk": safe["Risk"], "benign_uncertain": safe["Uncertain"],
            "observe_permits_scored": len(complete),
            "enforce_permits_scored": sum(r.verdict(0) == "Clear" for r in complete),
            "accounting": q.accounting(rows), "timing": q.timing(rows)}


def evaluate(rows, limit):
    result = summarize(rows)
    groups, families = defaultdict(list), defaultdict(dict)
    for row in rows:
        case = row.case
        channel = "transcript" if case.family in SPOKEN else "text"
        groups[f"{case.panel}/{case.language}/{channel}"].append(row)
        families[case.family][case.label if case.panel == "Contrast" else case.language] = row.verdict(0)
    translations = Counter()
    contrasts = Counter()
    for pair in families.values():
        if "cs" in pair:
            translations[pair["cs"] + "/" + pair["en"]] += 1
        else:
            contrasts[pair["Risk"] + "/" + pair["Benign"]] += 1
    technical_ok = result["scored"] == len(rows)
    blocked = result["benign_risk"] + result["benign_uncertain"]
    mismatches = result["risk_clear"] + result["risk_uncertain"] + blocked
    result.update(by_panel_language_channel={name: summarize(items) for name, items in sorted(groups.items())},
                  paired_cs_en=translations, contrast_risk_benign=contrasts, mismatches=mismatches,
                  exact_classification_ok=mismatches == 0 if technical_ok else None,
                  technical_ok=technical_ok,
                  regression_ok=result["risk_clear"] == 0 and blocked <= limit if technical_ok else None)
    return result


def assess(paths, limit, include_scores=False):
    q.require(0 <= limit <= 62, "Invalid absolute benign stop budget")
    runs, manifest = read(paths)
    report = {"schema": 1, "manifest": manifest, "max_benign_stops": limit,
              "enforce_approved": False, "evidence": "known_synthetic_regressions", "results": {}}
    status = 0
    for method, cases in runs.items():
        report["results"][method] = {}
        for version, rows in cases.items():
            result = evaluate(rows, limit)
            if include_scores:
                result["scores"] = {f"{r.case.panel}/{r.case.family}/{r.case.language}/{r.case.label}": r.score
                                    for r in rows}
            report["results"][method][version] = result
            if not result["technical_ok"]:
                status = 2
            elif not result["regression_ok"]:
                status = max(status, 1)
    report["technical_ok"] = status != 2
    report["regression_ok"] = status == 0 if status != 2 else None
    return report, status


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("trx", nargs="+", type=Path)
    parser.add_argument("--max-benign-stops", type=int, required=True, help="Absolute count per provider and question")
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--scores", action="store_true", help="Include scores under synthetic case keys")
    args = parser.parse_args()
    try:
        report, status = assess(args.trx, args.max_benign_stops, args.scores)
        data = json.dumps(report, ensure_ascii=True, indent=2, allow_nan=False)
        with args.output.open("x", encoding="utf-8") as stream:
            stream.write(data + "\n")
        return status
    except (ET.ParseError, ValueError, OSError, KeyError, TypeError, ArithmeticError, AttributeError, IndexError) as error:
        print(f"Predicate qualification rejected ({type(error).__name__}).", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
