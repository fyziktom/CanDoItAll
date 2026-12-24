# SB07 · Q01–Q04

Výchozí revize `12d786fc4a2f9660f836183db6073219dbc2f18d`. Kandidát je určen obsahem [vstupů](../inputs.tsv) z indexu Git. Přesné filtry, časy a kódy běhů jsou v [protokolu](../runs.md). Jednotlivé případy jsou v [přehledu testů](../tests.tsv).

## Rozsah

- Zadání N01, N06 · [podmínky ověření](semantic-invariants.md)
- `PromptSimilarityQueue` · Kompatibilní řádky mohou sdílet průchod indexem. Model a zpráva musejí souhlasit.
- Odstraněné nebo kontrolované chování — Neomezená důvěra v podobu JSON modelu, opakovaný plný průchod fronty po jednotlivých položkách.
- Následné dopady — Simulace, živý detektor, Galerie
- Pozitivní kontrola `Live_similarity_scans_once_for_waiting_compatible_rows_and_keeps_each_result_independent`
- Negativní kontrola `Live_similarity_separates_scopes_revisions_priorities_and_untrusted_channels`
- Související běhy unit12, j1, j3, j5

## SHA256

V každé dvojici je první původní obsah a druhý kandidát. Pomlčka znamená, že soubor v revizi neexistoval.

- `repo://src/Modules/CanDoItAll.Modules.Prompts/PromptSimilarityQueue.cs`
  - `-`
  - `231647cce203b75b0ca967bbfe0c0018b89ef198b3e74787ddd6e7ad56d8516b`
- `repo://tests/Unit/CanDoItAll.Tests.Unit/Prompts/PromptDetectorEvidenceTests.cs`
  - `-`
  - `4317ba5e0c4c645579f76ba9628a11b37d9e46d47d8bfde7fce819f325a9bf9a`
- `bundle://proof/SB07/semantic-invariants.md` · `7c24dba672f3156e8e0b6822d18a0ca4f65bb0bb59cca51778401710b18663e3`
- `bundle://proof/inputs.tsv` · `2f6713224bcd4fc28ae725951b21a2ec4a90ad760f4a391ebdd19c3ca1789726`
- `bundle://proof/runs.md` · `4d98dc46d95ae6ab55d97c4538394ab1c5d24301e4332cb31b422003926d0caa`
- `bundle://proof/tests.tsv` · `588d674ed40578e6cd90c9267db120b8f1f8e52a138d6e46d67a1ba89a0b0e55`

Závěr a hranice přenositelnosti výsledku uvádí [zpráva o provedení](../../reviews/01-execution-report.md).
