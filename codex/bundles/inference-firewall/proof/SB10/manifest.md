# SB10 · A06, T12

Výchozí revize `12d786fc4a2f9660f836183db6073219dbc2f18d`. Kandidát je určen obsahem [vstupů](../inputs.tsv) z indexu Git. Přesné filtry, časy a kódy běhů jsou v [protokolu](../runs.md). Jednotlivé případy jsou v [přehledu testů](../tests.tsv).

## Rozsah

- Zadání N02, N05 · [podmínky ověření](semantic-invariants.md)
- `PromptExperiments` · Příprava nezávislých řádků postupuje při čekání sousedů. Export vyžaduje celou platnou sadu.
- Odstraněné nebo kontrolované chování — Znovuodeslání neověřeného vzdáleného zadání a schválení založené pouze na staré revizi.
- Následné dopady — Galerie, časový limit, cena a správa vzdálených souborů
- Pozitivní kontrola `Export_checks_each_operation_once_and_never_submits_with_a_stale_revision`
- Negativní kontrola `Unknown_submission_is_not_replayed_or_refunded_by_advance_or_cancel`
- Související běhy unit12, j3, pw12

## SHA256

V každé dvojici je první původní obsah a druhý kandidát. Pomlčka znamená, že soubor v revizi neexistoval.

- `repo://src/Modules/CanDoItAll.Modules.Prompts/PromptRemoteExecution.cs`
  - `c7b9a867174715b6e11a2df114a67590e4828bded6f59211ab84886f2e023609`
  - `511738133e1a414fe88ec603024268892ce9d2572eeb6f09612bcb88603062c3`
- `repo://tests/Integration/CanDoItAll.Tests.Integration/PromptRemoteBatchApiIntegrationTests.cs`
  - `4e07205bc2043b65a46696c3bc6b28e0becb3c6ba0e9238870bf06329b8b38f8`
  - `dc7c667d04fd675b5002eebf6d55d931c2b5741ff8ee66e4da484722db1022ef`
- `bundle://proof/SB10/semantic-invariants.md` · `cd185b0ef1fdb8cc18bd47d15dde3bbc7e62da3fc5f83ddbfbab031e15f67798`
- `bundle://proof/inputs.tsv` · `2f6713224bcd4fc28ae725951b21a2ec4a90ad760f4a391ebdd19c3ca1789726`
- `bundle://proof/runs.md` · `4d98dc46d95ae6ab55d97c4538394ab1c5d24301e4332cb31b422003926d0caa`
- `bundle://proof/tests.tsv` · `588d674ed40578e6cd90c9267db120b8f1f8e52a138d6e46d67a1ba89a0b0e55`

Závěr a hranice přenositelnosti výsledku uvádí [zpráva o provedení](../../reviews/01-execution-report.md).
