# SB06 · P01–P04

Výchozí revize `12d786fc4a2f9660f836183db6073219dbc2f18d`. Kandidát je určen obsahem [vstupů](../inputs.tsv) z indexu Git. Přesné filtry, časy a kódy běhů jsou v [protokolu](../runs.md). Jednotlivé případy jsou v [přehledu testů](../tests.tsv).

## Rozsah

- Zadání N03, N05 · [podmínky ověření](semantic-invariants.md)
- `PromptPolicyCoordinator` · Autorita se obnovuje mimo běžný vstup. Při neplatné epoše se nové předání zastaví.
- Odstraněné nebo kontrolované chování — Synchronní čtení DB při každém OFF. Současné ukončení hosta již neopakuje uvolnění.
- Následné dopady — Všechny chráněné operace, druhý host a správa
- Pozitivní kontrola `PostgreSql_waits_for_another_host_and_rejects_stale_authorization_even_after_reopening`
- Negativní kontrola `Persisted_revision_zero_is_corrupt_and_cannot_authorize_as_an_empty_table`
- Související běhy j1, j2, pw12

## SHA256

V každé dvojici je první původní obsah a druhý kandidát. Pomlčka znamená, že soubor v revizi neexistoval.

- `repo://src/Modules/CanDoItAll.Modules.Prompts/PromptPolicyCoordinator.cs`
  - `-`
  - `5a7d0a1028dc860cbf113966c6bac6be076348d7cb11d7dd0c5a5c807744677c`
- `repo://tests/Integration/CanDoItAll.Tests.Integration/PromptPolicyEpochTests.cs`
  - `-`
  - `bbbc2fdb5feb82fb9c1d1bd6f367f668eee5c57aa6bab3f72c5983a3248bc1f8`
- `bundle://proof/SB06/semantic-invariants.md` · `0cf7c6c7fec2bd913c84d332639456f03cb54f3122b3263eed55523084ce5855`
- `bundle://proof/inputs.tsv` · `2f6713224bcd4fc28ae725951b21a2ec4a90ad760f4a391ebdd19c3ca1789726`
- `bundle://proof/runs.md` · `4d98dc46d95ae6ab55d97c4538394ab1c5d24301e4332cb31b422003926d0caa`
- `bundle://proof/tests.tsv` · `588d674ed40578e6cd90c9267db120b8f1f8e52a138d6e46d67a1ba89a0b0e55`

Závěr a hranice přenositelnosti výsledku uvádí [zpráva o provedení](../../reviews/01-execution-report.md).
