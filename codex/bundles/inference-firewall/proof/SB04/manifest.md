# SB04 · L02, T01

Výchozí revize `12d786fc4a2f9660f836183db6073219dbc2f18d`. Kandidát je určen obsahem [vstupů](../inputs.tsv) z indexu Git. Přesné filtry, časy a kódy běhů jsou v [protokolu](../runs.md). Jednotlivé případy jsou v [přehledu testů](../tests.tsv).

## Rozsah

- Zadání N02, N04 · [podmínky ověření](semantic-invariants.md)
- `ProviderDispatchLaneGate` · Lokální zdroj má společné omezení čekajících a aktivních, včetně aliasů.
- Odstraněné nebo kontrolované chování — Vlastní DecisionDispatchCapacity a násobení souběhu šířkou dávky.
- Následné dopady — Chat, detekce a fyzické předání
- Pozitivní kontrola `L02_measured_arrivals_include_every_rejection_and_drain_before_reuse`
- Negativní kontrola `L02_four_full_endpoints_refuse_a_fifth_until_a_slot_is_released`
- Související běhy unit12, j1

## SHA256

V každé dvojici je první původní obsah a druhý kandidát. Pomlčka znamená, že soubor v revizi neexistoval.

- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderDispatchLaneGate.cs`
  - `c919debb3d46cf02e326445a0f9ede0add89ee48e9f9ca15b257dca9f2364e66`
  - `c0c488e660770586ba75f9591d677d61af5e643d118337b67b8f69504627ff39`
- `repo://tests/Unit/CanDoItAll.Tests.Unit/AgentFramework/Providers/ProviderDispatchLaneGateTests.cs`
  - `cf103c9cff6a6a534803902e8c7bf129d4956d3e6295fc3317a9654d8d70cb40`
  - `63b5fca52b72641226699d54d5cae1a9b8573b09338bdc861430706b1728c12b`
- `bundle://proof/SB04/semantic-invariants.md` · `0bb350bdf2a85364ea6b3211a2578749ba1d9cd9e586e6f12f9ddf4fc89fbdf4`
- `bundle://proof/inputs.tsv` · `2f6713224bcd4fc28ae725951b21a2ec4a90ad760f4a391ebdd19c3ca1789726`
- `bundle://proof/runs.md` · `4d98dc46d95ae6ab55d97c4538394ab1c5d24301e4332cb31b422003926d0caa`
- `bundle://proof/tests.tsv` · `588d674ed40578e6cd90c9267db120b8f1f8e52a138d6e46d67a1ba89a0b0e55`

Závěr a hranice přenositelnosti výsledku uvádí [zpráva o provedení](../../reviews/01-execution-report.md).
