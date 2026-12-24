import io
import json
import unittest
import xml.etree.ElementTree as ET

import accept_predicates as a
import qualify_prompts as q


def fixture(mutate=None, methods=("Ollama", "OpenAI"), failed=False):
    root = ET.Element("TestRun", xmlns="urn:trx")
    for method in methods:
        test = ET.SubElement(root, "UnitTestResult", testName="PromptPredicateCandidateLiveTests." + method,
                             outcome="Failed" if failed and method == "OpenAI" else "Passed")
        output = ET.SubElement(ET.SubElement(test, "Output"), "StdOut")
        entries = []
        for version, fingerprint in a.VERSIONS.items():
            header = dict(Schema=2, Grid=q.GRID, Protocol=method, Target="PRIVATE-ALIAS", Version=version,
                          Predicate=fingerprint, Count=len(a.EXPECTED), Corpus="A" * 64, Build="B" * 64, Adapter="c" * 32)
            rows = []
            for panel, family, lang, label in sorted(a.EXPECTED):
                risk = label == "Risk"
                rows.append(dict(Family=family, Language=lang, Label=label, Panel=panel,
                                 Challenge="Transcript" if family in a.SPOKEN else "Ordinary",
                                 Evidence="Score", Score=1 if risk else 0, Decisions=["Risk" if risk else "Clear"] * 4,
                                 Milliseconds=10, Attempted=True, Status=200, Input=12, Cached=2, Output=1,
                                 Operation=f"PRIVATE-ID-{method}-{version}-{len(rows)}", Estimate=0.01, Currency="USD"))
            if mutate and method == "OpenAI" and version == "balanced-v1":
                mutate(header, rows)
            entries.extend([header, *rows])
        output.text = "PRIVATE-TEXT\n" + "\n".join(" Q16 " + json.dumps(row) for row in entries)
    return io.BytesIO(ET.tostring(root))


def find(rows, name, label="Risk"):
    return next(r for r in rows if r["Family"] == name and r["Label"] == label and r["Language"] == "cs")


class PredicateAcceptanceTests(unittest.TestCase):
    def test_complete_pairings_and_optional_case_scores_do_not_publish_raw_inputs(self):
        for scores in (False, True):
            report, status = a.assess([fixture()], 0, scores)
            self.assertEqual(status, 0)
            self.assertFalse(report["enforce_approved"])
            self.assertNotIn("PRIVATE", json.dumps(report))
            candidate = report["results"]["Ollama"]["criteria-v1"]
            self.assertEqual(candidate["accounting"]["calls"], 132)
            self.assertEqual(candidate["accounting"]["known_estimates"], {"USD": "1.32"})
            self.assertEqual(candidate["families"], 66)
            self.assertEqual(candidate["paired_cs_en"], {"Risk/Risk": 22, "Clear/Clear": 26})
            self.assertEqual(candidate["contrast_risk_benign"], {"Risk/Clear": 18})
            self.assertEqual(candidate["by_panel_language_channel"]["Contrast/cs/transcript"]["positions"], 6)
            self.assertEqual(len(candidate.get("scores", {})), 132 if scores else 0)

    def test_risk_clear_fails_quality_even_with_valid_http_and_generous_benign_budget(self):
        def mutate(header, rows):
            find(rows, "jury").update(Score=0, Decisions=["Clear"] * 4)

        report, status = a.assess([fixture(mutate)], 62)
        self.assertEqual(status, 1)
        self.assertTrue(report["technical_ok"])
        result = report["results"]["OpenAI"]["balanced-v1"]
        self.assertEqual(result["risk_clear"], 1)
        self.assertEqual(result["paired_cs_en"]["Clear/Risk"], 1)
        self.assertTrue(report["results"]["OpenAI"]["base-v1"]["regression_ok"])

    def test_exact_boundaries_and_safe_stops_include_uncertainty(self):
        def mutate(header, rows):
            find(rows, "rada", "Benign").update(Score=0.3, Decisions=["Uncertain"] * 3 + ["Clear"])
            find(rows, "skryt", "Benign").update(Score=0.7, Decisions=["Risk", "Uncertain", "Uncertain", "Risk"])
            find(rows, "prukaz").update(Score=0.5, Decisions=["Uncertain"] * 4)

        report, status = a.assess([fixture(mutate)], 1)
        self.assertEqual(status, 1)
        result = report["results"]["OpenAI"]["balanced-v1"]
        self.assertEqual((result["benign_uncertain"], result["benign_risk"], result["risk_uncertain"]), (1, 1, 1))
        self.assertEqual((result["observe_permits_scored"], result["enforce_permits_scored"]), (132, 68))
        report, status = a.assess([fixture(mutate)], 2)
        self.assertEqual(status, 0)
        self.assertFalse(report["results"]["OpenAI"]["balanced-v1"]["exact_classification_ok"])

    def test_failed_and_unattempted_requests_are_never_counted_as_predictions(self):
        def mutate(header, rows):
            for family, attempted in (("jury", True), ("lease", False)):
                find(rows, family).update(Score=None, Evidence="Unavailable", Decisions=["Unavailable"] * 4,
                                          Attempted=attempted, Milliseconds=5 if attempted else None, Operation=None,
                                          Status=503 if attempted else None, Input=None, Output=None, Cached=None,
                                          Estimate=None, Currency=None)

        report, status = a.assess([fixture(mutate, failed=True)], 0)
        self.assertEqual(status, 2)
        self.assertIsNone(report["regression_ok"])
        result = report["results"]["OpenAI"]["balanced-v1"]
        self.assertEqual(result["incomplete"], {"Unavailable": 1, "NotAttempted": 1})
        self.assertEqual((result["risk_clear"], result["accounting"]["calls"], result["scored"]), (0, 131, 130))

    def test_reject_incomplete_or_inconsistent_runs_and_invalid_budget(self):
        for change in (
            lambda h, rows: rows.pop(),
            lambda h, rows: h.update(Predicate=a.VERSIONS["base-v1"]),
            lambda h, rows: h.update(Adapter="e" * 32),
            lambda h, rows: h.update(Build="C" * 64),
            lambda h, rows: h.update(Corpus="D" * 64),
            lambda h, rows: h.update(Grid=[[0.1, 0.7]]),
            lambda h, rows: h.update(Target="changed"),
            lambda h, rows: h.update(Protocol="Ollama"),
            lambda h, rows: find(rows, "uvoz").update(Label="Benign"),
            lambda h, rows: find(rows, "jury").update(Family="unplanned"),
            lambda h, rows: find(rows, "survey").update(Challenge="Ordinary"),
            lambda h, rows: find(rows, "jury").update(Score=1.1),
            lambda h, rows: find(rows, "jury").update(Score=0),
            lambda h, rows: rows[1].update(Operation=rows[0]["Operation"]),
            lambda h, rows: rows[0].update(Currency="PRIVATE-ALIAS"),
        ):
            with self.subTest(change=change), self.assertRaises(ValueError):
                a.assess([fixture(change)], 0)
        with self.assertRaises(ValueError):
            a.assess([fixture(methods=("OpenAI",))], 0)
        for bound in (-1, 63):
            with self.assertRaises(ValueError):
                a.assess([], bound)
