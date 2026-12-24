# SB11 · L01, L02, L09, Q05, A07

Výchozí revize `12d786fc4a2f9660f836183db6073219dbc2f18d`. Kandidát je určen obsahem [vstupů](../inputs.tsv) z indexu Git. Přesné filtry, časy a kódy běhů jsou v [protokolu](../runs.md). Jednotlivé případy jsou v [přehledu testů](../tests.tsv).

## Rozsah

- Zadání N04, N06 · [podmínky ověření](semantic-invariants.md)
- `PromptEffectAudit.Summarize` · Unikátní cena za operaci v měně. Opožděné a opakované účtenky nesmějí nafouknout součet.
- Odstraněné nebo kontrolované chování — Odhad podle počtu pravidel. Neznámou cenu nelze nahradit nulou.
- Následné dopady — Přehled správce, rozhodnutí, místní měření
- Pozitivní kontrola `Reference_matrix_counts_unique_submissions_despite_two_rules_and_separates_technical_denials`
- Negativní kontrola `Wilson_upper_bound_requires_independent_families_even_with_zero_observed_errors`
- Související běhy unit12, j1, j5

## SHA256

V každé dvojici je první původní obsah a druhý kandidát. Pomlčka znamená, že soubor v revizi neexistoval.

- `repo://src/Modules/CanDoItAll.Modules.Prompts/Persistence/PromptEffectAudit.cs`
  - `-`
  - `477735b623ae8133fc30e2472fee04ab024f8e6dceab6d7766a11b272a053cf6`
- `repo://tests/Integration/CanDoItAll.Tests.Integration/PromptFirewallQualificationTests.cs`
  - `-`
  - `3de2844519ad0446af14f8df244c8837a9e930fbbd39d73ee61984fc7feb6434`
- `bundle://proof/SB11/semantic-invariants.md` · `a71574858a3bdda5a0afd809f2913041c9b33347f56ea6347eb7d9ae20b6c72e`
- `bundle://proof/inputs.tsv` · `2f6713224bcd4fc28ae725951b21a2ec4a90ad760f4a391ebdd19c3ca1789726`
- `bundle://proof/runs.md` · `4d98dc46d95ae6ab55d97c4538394ab1c5d24301e4332cb31b422003926d0caa`
- `bundle://proof/tests.tsv` · `588d674ed40578e6cd90c9267db120b8f1f8e52a138d6e46d67a1ba89a0b0e55`

Závěr a hranice přenositelnosti výsledku uvádí [zpráva o provedení](../../reviews/01-execution-report.md).
