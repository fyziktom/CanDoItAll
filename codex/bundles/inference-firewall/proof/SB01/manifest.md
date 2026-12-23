# SB01 · T01

Výchozí revize `12d786fc4a2f9660f836183db6073219dbc2f18d`. Kandidát je určen obsahem [vstupů](../inputs.tsv) z indexu Git. Přesné filtry, časy a kódy běhů jsou v [protokolu](../runs.md). Jednotlivé případy jsou v [přehledu testů](../tests.tsv).

## Rozsah

- Zadání N02, N07, N09 · [podmínky ověření](semantic-invariants.md)
- `T01` · Referenční porovnání původní a nové cesty, oddělení sondy od cíle.
- Odstraněné nebo kontrolované chování — Žádná změna při charakterizaci. Chybná stopa musí zneplatnit výsledek.
- Následné dopady — Lokální a síťová inference
- Pozitivní kontrola `ReadyItemsReachOnePhysicalBatchBeforeSlowInspection`
- Negativní kontrola `TransportTraceDetectsExtraSend`
- Související běhy ref, iref, unit12, j1

## SHA256

V každé dvojici je první původní obsah a druhý kandidát. Pomlčka znamená, že soubor v revizi neexistoval.

- `repo://src/MAF/Common/CanDoItAll.AgentFramework.ProviderPipelines/ProviderLocalBatchDispatcher.cs`
  - `759e1ba66f633d24b900c24ac734ee1def1c96514ea668ef7e0fb0721ca7f2ef`
  - `54b3cffad0c3c1dc702acd14500fd8924f9d403fe0f96c66e88cfcfabe28c927`
- `repo://tests/Unit/CanDoItAll.Tests.Unit/AgentFramework/Providers/Pipelines/InferenceTransferTraceTests.cs`
  - `-`
  - `0398657ce646ec6c37b8f48e0babc1ab04b0712cc8d17960522cf4181c52ac0d`
- `bundle://proof/SB01/semantic-invariants.md` · `19a064fc3b583696954ab78300926e2dc1af91efab152cc91633cd23483819cc`
- `bundle://proof/inputs.tsv` · `2f6713224bcd4fc28ae725951b21a2ec4a90ad760f4a391ebdd19c3ca1789726`
- `bundle://proof/runs.md` · `4d98dc46d95ae6ab55d97c4538394ab1c5d24301e4332cb31b422003926d0caa`
- `bundle://proof/tests.tsv` · `588d674ed40578e6cd90c9267db120b8f1f8e52a138d6e46d67a1ba89a0b0e55`

Závěr a hranice přenositelnosti výsledku uvádí [zpráva o provedení](../../reviews/01-execution-report.md).
