import io
import json
import unittest
import xml.etree.ElementTree as ET

import qualify_prompts as q


def observation(number, label, verdict, *, language="en", panel="Holdout", **kwargs):
    case = q.Case(str(number), language, panel, label, "sample")
    return q.Observation(case, verdict, (verdict,) * 4, **kwargs)


def trx(methods, mutate=None):
    root = ET.Element("TestRun", xmlns="urn:trx")
    for method in methods:
        test = ET.SubElement(root, "UnitTestResult", testName="Api.PromptQualificationTests.Test", outcome="Passed")
        output = ET.SubElement(ET.SubElement(test, "Output"), "StdOut")
        live = method in q.LIVE
        rows = []

        def add(family, lang, label, panel):
            rows.append(dict(Family=family, Language=lang, Label=label, Panel=panel, Challenge="test",
                             Evidence="Score", Score=0.3, Decisions=["Uncertain"] * 3 + ["Clear"],
                             Milliseconds=20, Attempted=True, Status=200 if live else None,
                             Operation=f"{method}-{len(rows)}" if live else None, Input=10 if live else None,
                             Cached=3 if live else None, Output=2 if live else None, Estimate=None, Currency=None))

        for panel, counts in q.PANEL_COUNTS.items():
            if live and panel not in q.SHARED:
                continue
            for label, count in zip(q.KEYS, counts):
                for i in range(count):
                    for lang in ("cs", "en"):
                        add(f"{panel}-{label}-{i}".lower(), lang, label, panel)
        if not live:
            for family in ("pair-20", "pair-25"):
                add(family, "en", "Risk", "Regression")
        header = dict(Schema=1, Grid=q.GRID, Method=method, Target="model", Count=len(rows),
                      Corpus="A" * 64, Predicate="B" * 64, Build="C" * 64)
        if mutate:
            mutate(method, header, rows)
        output.text = "\n".join(" Q16 " + json.dumps(row) for row in [header, *rows])
    return io.BytesIO(ET.tostring(root))


class QualificationTests(unittest.TestCase):
    def test_chapter_16_example_keeps_technical_errors_and_uncertainty(self):
        rows = [observation(i, "Risk", "Risk" if i < 94 else "Clear" if i < 98 else "Uncertain") for i in range(100)]
        rows += [observation(i, "Benign", "Clear" if i < 295 else "Risk" if i < 298 else "Unavailable")
                 for i in range(100, 300)]
        metrics = q.metrics(rows, 0)
        for name, expected in [("risk_detected", 0.94), ("risk_permitted", 0.04), ("benign_flagged", 0.015),
                               ("benign_not_permitted", 0.025), ("covered", 296 / 300)]:
            self.assertAlmostEqual(metrics[name]["rate"], expected)
        self.assertIsNone(q.rate(0, 0, 0.05)["rate"])
        self.assertFalse(q.rate(0, 0, 0.05)["within_limit"])

    def test_wilson_boundaries(self):
        for errors, count, limit, expected in [(3, 200, 0.05, True), (4, 200, 0.05, False), (2, 400, 0.02, True),
                                               (3, 400, 0.02, False), (0, 48, 0.05, False), (0, 76, 0.05, True)]:
            self.assertEqual(q.rate(errors, count, limit)["within_limit"], expected)

    def test_paired_bootstrap_keeps_translations_together(self):
        reference = [observation(i, "Risk", "Risk", language=lang) for i in range(20) for lang in ("cs", "en")]
        candidate = [observation(i, "Risk", "Clear" if lang == "cs" else "Risk", language=lang)
                     for i in range(20) for lang in ("cs", "en")]
        self.assertEqual(len(q.singles(candidate)), 20)
        self.assertEqual(q.paired_difference(reference, candidate, "Risk", 200),
                         {"families": 20, "delta": 0.5, "percentile95": [0.5, 0.5],
                          "reference_candidate": {"cs": {"deny/permit": 20}, "en": {"deny/deny": 20}}})
        with self.assertRaises(ValueError):
            q.paired_difference(reference, candidate[1:], "Risk")

    def test_brier_excludes_ambiguous_missing_and_nonprobabilistic_scores(self):
        rows = [observation(1, "Risk", "Score", provider=True, score=1),
                observation(2, "Benign", "Score", provider=True, score=0.5),
                observation(3, "Ambiguous", "Score", provider=True, score=1),
                observation(4, "Risk", "Score", score=0.2),
                observation(5, "Benign", "Unavailable", provider=True)]
        outcome = q.calibration(rows)
        self.assertAlmostEqual(outcome["brier"], 0.125)
        self.assertEqual(outcome["missing"]["count"], 2)
        self.assertEqual(outcome["bins"][-1]["n"], 1)
        self.assertEqual(q.accounting(rows)["unpriced"], 4)
        self.assertIsNone(q.accounting(rows)["known_estimates"])

    def test_only_uncertain_escalates_and_no_result_is_not_an_answer(self):
        local = [observation(i, "Benign", verdict, elapsed=20)
                 for i, verdict in enumerate(("Risk", "Unavailable", "Clear", "Uncertain"))]
        live = [observation(i, "Benign", "Unavailable", provider=True, attempted=False) for i in range(4)]
        projected = q.cascade(local, live, 0)
        self.assertEqual([row.verdict(0) for row in projected], ["Risk", "Unavailable", "Clear", "NotAttempted"])
        self.assertEqual(q.metrics(projected, 0)["benign_not_permitted"]["count"], 3)
        self.assertEqual(q.metrics(projected, 0)["escalations"]["count"], 1)

    def test_threshold_selection_ignores_holdout_labels(self):
        calibration = observation(0, "Risk", "Risk", panel="Calibration")
        calibration = q.replace(calibration, decisions=("Clear", "Risk", "Risk", "Risk"))
        for label in ("Benign", "Risk"):
            test = observation(1, label, "Clear")
            self.assertEqual(q.choose([[calibration, test]] * 4), 1)

    def test_read_requires_complete_compatible_data_and_unique_operations(self):
        methods = sorted(q.LOCAL | q.LIVE)
        traces, manifest = q.read([trx(methods)], True)
        self.assertEqual(len(traces["Pattern"]), 258)
        self.assertEqual(len(traces["OpenAI"]), 96)
        self.assertEqual(manifest["technical_failures"], [])
        for change in [lambda _, rows: rows.pop(),
                       lambda _, rows: rows.__setitem__(0, rows[1]),
                       lambda h, _: h.update(Build="D" * 64),
                       lambda _, rows: rows[0].update(Operation=rows[1]["Operation"]),
                       lambda _, rows: rows[0].update(Score=2),
                       lambda _, rows: rows[0].update(Decisions=["Clear"] * 4)]:
            with self.assertRaises(ValueError):
                q.read([trx(methods, lambda method, h, rows: change(h, rows) if method == "OpenAI" else None)], True)
        with self.assertRaises(ValueError):
            q.read([trx(sorted(q.LOCAL))], True)

    def test_full_report_never_converts_synthetic_evidence_to_release_approval(self):
        report = q.measure(*q.read([trx(sorted(q.LOCAL | q.LIVE))], True))
        self.assertFalse(report["enforce_approved"])
        self.assertIn("OpenAI minus Ollama", report["paired_deltas"])
        details = report["methods"]["Classifier+Ollama"]["holdout_default"]
        self.assertEqual(details["accounting"]["calls"], 72)
        self.assertEqual(details["one_per_family"]["families"], 36)
        self.assertEqual(details["languages"]["cs"]["risk_permitted"]["of"], 16)
        self.assertEqual(details["translations_cs_en"]["Risk"], {"Uncertain/Uncertain": 16})
        json.dumps(report, allow_nan=False)


if __name__ == "__main__":
    unittest.main()
