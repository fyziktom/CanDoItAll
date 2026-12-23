# SB02 · D01–D08

Výchozí revize `12d786fc4a2f9660f836183db6073219dbc2f18d`. Kandidát je určen obsahem [vstupů](../inputs.tsv) z indexu Git. Přesné filtry, časy a kódy běhů jsou v [protokolu](../runs.md). Jednotlivé případy jsou v [přehledu testů](../tests.tsv).

## Rozsah

- Zadání N01, N05 · [podmínky ověření](semantic-invariants.md)
- `ProviderRuntimeHandle` · Pokus vlastní běžící přenos až do předání nebo uzavření výstupu.
- Odstraněné nebo kontrolované chování — Navázání storna a pozdního výsledku jen na veřejné ID.
- Následné dopady — Stream, relay, klient a historie
- Pozitivní kontrola `Delivered_relay_body_owns_the_lane_until_disposed`
- Negativní kontrola `Reusing_correlation_after_cancellation_keeps_each_result_with_its_attempt`
- Související běhy unit12, i7b, j2

## SHA256

V každé dvojici je první původní obsah a druhý kandidát. Pomlčka znamená, že soubor v revizi neexistoval.

- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderRuntimeContracts.cs`
  - `48e8206798c05a0f6c98d162b5daae591e65dfab8f197a7d1748f3911065e5a5`
  - `d3fa5b123968b97a783a6bf5fdc55b8d77e1dcb3bc1ef4bde28a759a46b966c3`
- `repo://tests/Unit/CanDoItAll.Tests.Unit/AgentFramework/Providers/ProviderRuntimeAttemptLifetimeTests.cs`
  - `-`
  - `b12b83eb3c901cb53a1d3ef41f09ac3f5b9574aacd3db64f3744e7c47b5f5b46`
- `bundle://proof/SB02/semantic-invariants.md` · `a2adc5c4825d70e0fbb32c2aa9ea1d4855ae9e79000eff2cc78cbe3014012092`
- `bundle://proof/inputs.tsv` · `2f6713224bcd4fc28ae725951b21a2ec4a90ad760f4a391ebdd19c3ca1789726`
- `bundle://proof/runs.md` · `4d98dc46d95ae6ab55d97c4538394ab1c5d24301e4332cb31b422003926d0caa`
- `bundle://proof/tests.tsv` · `588d674ed40578e6cd90c9267db120b8f1f8e52a138d6e46d67a1ba89a0b0e55`

Závěr a hranice přenositelnosti výsledku uvádí [zpráva o provedení](../../reviews/01-execution-report.md).
