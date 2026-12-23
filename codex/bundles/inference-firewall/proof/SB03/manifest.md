# SB03 · S01, S04

Výchozí revize `12d786fc4a2f9660f836183db6073219dbc2f18d`. Kandidát je určen obsahem [vstupů](../inputs.tsv) z indexu Git. Přesné filtry, časy a kódy běhů jsou v [protokolu](../runs.md). Jednotlivé případy jsou v [přehledu testů](../tests.tsv).

## Rozsah

- Zadání N01, N04 · [podmínky ověření](semantic-invariants.md)
- `ProviderRuntimePool` · Nahrazené generace nepřijímají nové žádosti, již zapůjčený klient doběhne.
- Odstraněné nebo kontrolované chování — Odeslání podle profilu načteného před čekáním.
- Následné dopady — Ovladače a editor profilu
- Pozitivní kontrola `Replacing_configuration_allows_an_active_call_to_finish_without_admitting_more_work_to_its_generation`
- Negativní kontrola `Stale_profile_is_rejected_before_lookup_and_again_after_waiting_for_a_lane`
- Související běhy unit12, j1, j5

## SHA256

V každé dvojici je první původní obsah a druhý kandidát. Pomlčka znamená, že soubor v revizi neexistoval.

- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderRuntimePool.cs`
  - `03b8ef414a17922f1d849adce8c3b6cb0868203fcef1d8df96eeaf5380131d38`
  - `f98ba1348386a7c0786c9ac3254f9d077a12036ba5c3b552d5aea3db3a155d5d`
- `repo://tests/Unit/CanDoItAll.Tests.Unit/AgentFramework/Providers/ProviderRuntimeProfileLifetimeTests.cs`
  - `-`
  - `378d7b1a2f0c0092bd5c1a852ee9c331d9be0ff60f1e76b21ccf92345f42aee4`
- `bundle://proof/SB03/semantic-invariants.md` · `9ed2dd8e56a79b3d6881f343d63616a65dcccd626ae248d2e9708c466305be77`
- `bundle://proof/inputs.tsv` · `2f6713224bcd4fc28ae725951b21a2ec4a90ad760f4a391ebdd19c3ca1789726`
- `bundle://proof/runs.md` · `4d98dc46d95ae6ab55d97c4538394ab1c5d24301e4332cb31b422003926d0caa`
- `bundle://proof/tests.tsv` · `588d674ed40578e6cd90c9267db120b8f1f8e52a138d6e46d67a1ba89a0b0e55`

Závěr a hranice přenositelnosti výsledku uvádí [zpráva o provedení](../../reviews/01-execution-report.md).
