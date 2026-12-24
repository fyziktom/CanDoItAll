# SB08 · T03–T05, P04

Výchozí revize `12d786fc4a2f9660f836183db6073219dbc2f18d`. Kandidát je určen obsahem [vstupů](../inputs.tsv) z indexu Git. Přesné filtry, časy a kódy běhů jsou v [protokolu](../runs.md). Jednotlivé případy jsou v [přehledu testů](../tests.tsv).

## Rozsah

- Zadání N01, N03 · [podmínky ověření](semantic-invariants.md)
- `LlmChatOperationAdmissionService` · Opakování stejného tahu je vázáno na existující nárok a ověřeného volajícího.
- Odstraněné nebo kontrolované chování — Opakovaný placený vstup při souběhu a obecný přístup k soukromým konverzacím.
- Následné dopady — Pracovník chatu, historie, přenos databáze a SSE
- Pozitivní kontrola `Concurrent_replay_and_changed_input_cannot_start_a_second_inspection_or_publish_before_approval`
- Negativní kontrola `Two_independent_services_and_a_fresh_scope_share_one_durable_prompt_claim`
- Související běhy unit12, j2, j6, j7, j8

## SHA256

V každé dvojici je první původní obsah a druhý kandidát. Pomlčka znamená, že soubor v revizi neexistoval.

- `repo://src/MAF/SimpleChats/CanDoItAll.AgentFramework.Llm.SimpleChats.Application/Application/LlmChatOperationAdmissionService.cs`
  - `39d18d865d1c2d526bdf5b47cde817db80968dd4a3231c6802ccda2e2403fee4`
  - `87cdefe71fc46e4e4558b48eb32950cf1afb29beef8853ea6bad1b5bdaf1e8d0`
- `repo://tests/Integration/CanDoItAll.Tests.Integration/LlmChatPromptAdmissionPostgreSqlTests.cs`
  - `-`
  - `e1a67a7c3f02b71145280990b75a3671568856477000a1276dd7887b8ceb05a9`
- `bundle://proof/SB08/semantic-invariants.md` · `7f84bee1c7ee1ed71481b6e45955acf62e60446a3eb4b8a7781089fd994a6940`
- `bundle://proof/inputs.tsv` · `2f6713224bcd4fc28ae725951b21a2ec4a90ad760f4a391ebdd19c3ca1789726`
- `bundle://proof/runs.md` · `4d98dc46d95ae6ab55d97c4538394ab1c5d24301e4332cb31b422003926d0caa`
- `bundle://proof/tests.tsv` · `588d674ed40578e6cd90c9267db120b8f1f8e52a138d6e46d67a1ba89a0b0e55`

Závěr a hranice přenositelnosti výsledku uvádí [zpráva o provedení](../../reviews/01-execution-report.md).
