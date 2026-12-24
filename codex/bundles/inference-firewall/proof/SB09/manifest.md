# SB09 · V01–V06

Výchozí revize `12d786fc4a2f9660f836183db6073219dbc2f18d`. Kandidát je určen obsahem [vstupů](../inputs.tsv) z indexu Git. Přesné filtry, časy a kódy běhů jsou v [protokolu](../runs.md). Jednotlivé případy jsou v [přehledu testů](../tests.tsv).

## Rozsah

- Zadání N01, N04 · [podmínky ověření](semantic-invariants.md)
- `AgentVoiceInputCapacity` · Rozhoduje velikost a formát skutečného vstupu i stav oprávnění. Starý záznam do nové relace nepatří.
- Odstraněné nebo kontrolované chování — Neomezené souběžné čtení a znovupoužití výsledku předchozího otevření.
- Následné dopady — Nativní hlasový klient, přepis, Workbench
- Pozitivní kontrola `Native_manager_voice_handles_denial_and_retires_late_media_for_same_agent_reopening`
- Negativní kontrola `Transcription_rejects_invalid_or_ambiguous_forms_before_dispatch`
- Související běhy unit12, j3, comp12, pw12, node

## SHA256

V každé dvojici je první původní obsah a druhý kandidát. Pomlčka znamená, že soubor v revizi neexistoval.

- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Voice/AgentVoiceInputCapacity.cs`
  - `-`
  - `c65d4a9050ddc9e140bcac0a249f9af3661cbc1b1504d972c2f8f7d8c15455fd`
- `repo://tests/Integration/CanDoItAll.Tests.Integration/AgentVoiceApiIntegrationTests.cs`
  - `1dae38bea798c0a0dd958b0f5964c63ae0f637663238e9d16fed9fe28e5a1e4d`
  - `a1f9f80603e59487b065647131e51ab3a9134f2ff1923b37e0e6bdb3e81bbc36`
- `bundle://proof/SB09/semantic-invariants.md` · `8b69a22c9cbc7998ec24148ef9aa02a21f12cd75c2b2528c56598fad9563dc5d`
- `bundle://proof/inputs.tsv` · `2f6713224bcd4fc28ae725951b21a2ec4a90ad760f4a391ebdd19c3ca1789726`
- `bundle://proof/runs.md` · `4d98dc46d95ae6ab55d97c4538394ab1c5d24301e4332cb31b422003926d0caa`
- `bundle://proof/tests.tsv` · `588d674ed40578e6cd90c9267db120b8f1f8e52a138d6e46d67a1ba89a0b0e55`

Závěr a hranice přenositelnosti výsledku uvádí [zpráva o provedení](../../reviews/01-execution-report.md).
