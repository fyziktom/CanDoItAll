# SB05 · Sestavování dávek a samostatné offline úlohy

## Status

- Status: `In progress`
- [Manifest etapy](../../proof/SB05/manifest.md) · [Ověřované chování](../../proof/SB05/semantic-invariants.md)
- Výsledky a dosud neprokázané podmínky uvádí [zpráva o provedení](../../reviews/01-execution-report.md).

## Objective

Spojit připravené položky bez druhé fronty a narovnat obnovu existujícího rozdělování úloh.

## Covered Inputs

- [R05 a vazby na review](../../traceability/01-requirement-traceability.md) · N02, N04.
- [kap. 14](../../../../../docs/architecture/decision-models-prompt-firewall/14-inference-design.md) a [kap. 15](../../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md). Povinné scénáře zahrnují T01–T06, T08–T10, L01–L04.

## Prerequisites

- Uzavřít [SB04 · Jedno řízení kapacity fyzického zdroje](../../subbundles/04-dispatch/README.md). Znovu ověřit jejich předpoklady na aktuální revizi.
- Předem projít [kontrolní body](../../plan/architecture-checkpoints.md), zapsat očekávání a nezávislý negativní případ.

## Exact Source References

- `repo://src/MAF/Common/CanDoItAll.AgentFramework.ProviderPipelines/ProviderLocalBatchDispatcher.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Providers/Batching/ProviderBatchJobBalancer.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Models/Providers/ProviderDispatchModels.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/DecisionTransport.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/DecisionProtocolCodec.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/OllamaProviderDriver.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/OpenAiProviderDriver.cs`
- `repo://tests/Unit/CanDoItAll.Tests.Unit/AgentFramework/Providers/Pipelines/ProviderLocalBatchDispatcherTests.cs`
- `repo://tests/Unit/CanDoItAll.Tests.Unit/AgentFramework/Providers/ProviderBatchJobBalancerTests.cs`

## Deliverables

- Před slučováním ověřit účetní režim, izolaci účtu, schopnost oddělit odpovědi a cenu. Zrušeného příjemce po přenosu odpojit bez ztráty jeho nákladové vazby.

- Rozšířit výběr ze SB04 o kompatibilitu, čas uzavření a rozpočet. Zrušit druhý buffer a časovače, registrovat stabilního vykonavatele. Zrušit zachycení prvního delegáta a jeho kontextu. Ověřit také odstavení plné fronty.
- Deklarovat skutečné schopnosti ovladače. S testovacím vícevstupovým protokolem ověřit přeskupení A a C, odmítání neplatných ID, izolaci storna a přepočet po odebrání položky. Bez schopnosti nezavádět čekání.
- Samostatně upravit ProviderBatchJobBalancer. Omezit rozpracování bez čekání s drženým globálním místem, obnovovat dle identity plánu a vstupu, oddělit zápis výsledku od nového pokusu. Nezapojovat jej jako plánovač živých zpráv.

## C# Architecture Impact

Rozšíření volby počtu položek v jedné existující frontě, oddělená smlouva pro podporovaný fyzický přenos. Vyhodit duplicitní kapacitní logiku ze staré implementace.

## Boundary Ownership

ProviderPipelines, Providers a ovladače. [Hranice a vlastnictví](../../architecture/01-csharp-boundary-map.md) určují umístění i to, které původní chování odstranit.

## Dependency Direction

Dodržet [směr závislostí](../../architecture/02-csharp-dependency-direction.md). Předávání do ovladače nesmí importovat aplikační modul ani služby Web.

## Pattern Decision

Slepení promptů mění význam, počet otázek i izolaci. Dvojí fronta by navíc přidala další časové okno.

## Testability Contract

Jeden přenos {A,C} ve 520 ms při T01, jednotlivě bez prodlevy u běžných ovladačů. Bez úniku stavu cizího scope. Po chybě zápisu úspěchu nula nových účtovaných volání. Vyhodnocovat proti nezávislé stopě skutečných účinků.

## Partial Class Policy

Nevytvářet další soubory partial pro rozdělení logiky. Při změně existujícího typu zkontrolovat všechny jeho části.

## Architecture Proof Required

- Doložit změnu odpovědností, závislostí a míst přímé konstrukce vůči [inventáři](../../architecture/00-csharp-current-state-inventory.md). Doložit, že nahrazovaná větev už není dosažitelná ani jiným vstupem.

## Dependency Impact

- Následuje [SB06 · Platnost politiky a audit na hranici předání](../../subbundles/06-policy/README.md). Znovu ověřit předpoklady navazujících spotřebitelů při změně smlouvy.

## Validation Depth

- Proof tier: `Governed`
- [Původní výběr](../../architecture/04-csharp-testability-plan.md) U2, U3, U4, U6, I2, I4. Unit 381, Integration 125. Před spuštěním přepočítat pro dané SHA a přidat nové případy samostatně.
- [Doplněný výběr](../../architecture/06-regression-impact.md) U10 U12 I5 I6. Celkem se základem Unit 695, Integration 414. [Průřezové důkazy](../../traceability/01-requirement-traceability.md) M03–04 · D06 · A03 · O03, O07 · S01, S05–06.
- Zaměřené testy po kroku, širší kontrola podle změněných hranic a společné uzavření v SB12. Statickou kontrolu chráněných změn neodkládat.

## Acceptance Checklist

- [ ] T01 zopakovat s C odpojeným před předáním i po něm. U neoddělitelné ceny odmítnout společný placený přenos z nezávislých rozpočtů.

- [ ] Jeden přenos {A,C} ve 520 ms při T01, jednotlivě bez prodlevy u běžných ovladačů. Bez úniku stavu cizího scope. Po chybě zápisu úspěchu nula nových účtovaných volání.
- [ ] Před SB06 prokázat chování s vypnutou kontrolou, bez aktivních starých front a bez delegáta převzatého od prvního uživatele.

## Proof Required

- Zaznamenat T01–T06, T08–T10, L01–L04 podle [plánu ověření](../../architecture/04-csharp-testability-plan.md) a [vzoru důkazů](../../templates/subbundle-readme-template.md). Uložit selhání před opravou nebo kontrolovanou negativní variantu i průchozí výsledek.
- Doložit hranici reálné kompozice. Snímek obrazovky sám nevypovídá o přenosu.

## Progression Gate

- Před SB06 prokázat chování s vypnutou kontrolou, bez aktivních starých front a bez delegáta převzatého od prvního uživatele.
- Do [zprávy](../../reviews/01-execution-report.md) zapsat přezkoumané důkazy, dopady, úklid a rozhodnutí. Změna předpokladu, nedoložená cesta nebo neúspěšná regrese vrací krok jeho vlastníkovi.
