# SB08 · Vstupy, sestavený obsah a jedinečnost chatu

## Status

- Status: `In progress`
- [Manifest etapy](../../proof/SB08/manifest.md) · [Ověřované chování](../../proof/SB08/semantic-invariants.md)
- Výsledky a dosud neprokázané podmínky uvádí [zpráva o provedení](../../reviews/01-execution-report.md).

## Objective

Přivést každou chráněnou operaci s ověřeným původem až k hranici předání a odstranit dvojí placené posouzení téhož tahu.

## Covered Inputs

- [R08 a vazby na review](../../traceability/01-requirement-traceability.md) · N01, N03.
- [kap. 17](../../../../../docs/architecture/decision-models-prompt-firewall/17-policy-lifecycle.md) a [kap. 18](../../../../../docs/architecture/decision-models-prompt-firewall/18-voice-media.md). Povinné scénáře zahrnují P04–P06, Q03–Q04, T03–T05, T12.

## Prerequisites

- Uzavřít [SB07 · Jediný význam výsledku metody a Decision](../../subbundles/07-detectors/README.md). Znovu ověřit jejich předpoklady na aktuální revizi.
- Předem projít [kontrolní body](../../plan/architecture-checkpoints.md), zapsat očekávání a nezávislý negativní případ.

## Exact Source References

- `repo://src/Foundation/CanDoItAll.SharedKernel/PromptInspection.cs`
- `repo://src/App/CanDoItAll.Web/Collaboration/SharedProjectAssistant.cs`
- `repo://src/MAF/SimpleChats/CanDoItAll.AgentFramework.Llm.SimpleChats.Application/Application/LlmChatOperationAdmissionService.cs`
- `repo://src/MAF/SimpleChats/CanDoItAll.AgentFramework.Llm.SimpleChats.Application/Application/LlmChatOperationExecutor.cs`
- `repo://src/MAF/SimpleChats/CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence/EntityConfigurations/LlmChatOperationConfigurations.cs`
- `repo://src/Modules/CanDoItAll.Modules.AgentFramework/Services/AgentChatOperationExecutor.cs`
- `repo://src/App/CanDoItAll.Web/Api/AgentEventsApi.cs`
- `repo://src/MAF/WorkflowExecutors/CanDoItAll.AgentFramework.WorkflowExecutors.Core/WorkflowExecutorInvoker.cs`
- `repo://src/Processes/CanDoItAll.Processes.Application/ProcessLaunchApplicationService.cs`
- `repo://src/App/CanDoItAll.Web/Api/PromptProtectionApi.cs`
- `repo://src/Modules/CanDoItAll.Modules.Workbench/Pages/ProjectStructurePage.Content.cs`

## Deliverables

- Přenést souhlas až k příjemci. Oddělit čtení aktivity od vydání výsledku i od provedení nástroje. Při výslovné kontrole celku zachytit odpověď před historií, deníkem, schválením a další inferencí. Znovu ověřit změněnou autoritu při přehrání.

- Vyplnit celý inventář vstupů včetně managera a Workbench. Oddělit nové zdroje v pravidlech a výchozím mapování podle kap. 17. Ověřit oprávnění před přípravou, propagovat rozhodnutí k poslednímu předání i po frontě.
- Ověřit výsledná pole, důvěryhodné části, původ a změny nástrojových dat. Změřit délku sestaveného Decision včetně instrukcí a možností na hranicích 65 535, 65 536 a 65 537 znaků při výchozím limitu 65 536.
- V Simple Chat získat trvalý nárok před kontrolou. Rozlišit vlastníka, obsah, expiraci převzetí a neznámé doručení. Odstranit závod samostatného čtení a pozdějšího vložení. Nepřidávat druhou organizaci fronty tahů.

## C# Architecture Impact

Vlastník vstupu sestaví typovaný kontext a oprávnění. Rozšířit stávající přijetí a stav operace, bez univerzálního middleware čtoucího těla.

## Boundary Ownership

Vlastníci kanálů, LlmChat, Web a Prompts.Contracts. [Hranice a vlastnictví](../../architecture/01-csharp-boundary-map.md) určují umístění i to, které původní chování odstranit.

## Dependency Direction

Dodržet [směr závislostí](../../architecture/02-csharp-dependency-direction.md). Složení přes existující kontrakty a registrace. Vlastník doménového rozhodnutí se nesmí přesunout do ovladače.

## Pattern Decision

Deduplikace v paměti nekryje restart ani druhý host. Vstupní HTTP filtr nerozumí novým údajům získaným v uzlu.

## Testability Contract

Dva souběžné požadavky na dvou hostech vytvoří právě jeden tah a jeden detektor. Jiný obsah je konflikt. Zamítnutý manager, Workbench i změněné pole po frontě mají nula dotčených přenosů. Vyhodnocovat proti nezávislé stopě skutečných účinků.

## Partial Class Policy

Nevytvářet další soubory partial pro rozdělení logiky. Při změně existujícího typu zkontrolovat všechny jeho části.

## Architecture Proof Required

- Doložit změnu odpovědností, závislostí a míst přímé konstrukce vůči [inventáři](../../architecture/00-csharp-current-state-inventory.md). Doložit, že nahrazovaná větev už není dosažitelná ani jiným vstupem.

## Dependency Impact

- Následuje [SB09 · Hlas, média a přílohy](../../subbundles/09-voice-media/README.md) a [SB10 · Galerie, účtování a obnova](../../subbundles/10-experiments/README.md). Znovu ověřit předpoklady navazujících spotřebitelů při změně smlouvy.

## Validation Depth

- Proof tier: `Governed`
- [Původní výběr](../../architecture/04-csharp-testability-plan.md) U1, U2, U5, U7, U8, I1, I2, I3, I4. Unit 254, Integration 193. Před spuštěním přepočítat pro dané SHA a přidat nové případy samostatně.
- [Doplněný výběr](../../architecture/06-regression-impact.md) U9 U10 U11 U12 I5 I6 I7. Celkem se základem Unit 703, Integration 658. [Průřezové důkazy](../../traceability/01-requirement-traceability.md) M05, M07–08 · D01–05, D08 · A05 · O01–02, O04–06 · S01–03, S07, S09.
- Zaměřené testy po kroku, širší kontrola podle změněných hranic a společné uzavření v SB12. Statickou kontrolu chráněných změn neodkládat.

## Acceptance Checklist

- [ ] U zamítnuté odpovědi zůstanou před všemi příjemci nulové počty vydání i akcí, zatímco náklad hlavního modelu zůstane doložen. Pouze vstupní kontrola nezmění stream na čekání na celek.

- [ ] Dva souběžné požadavky na dvou hostech vytvoří právě jeden tah a jeden detektor. Jiný obsah je konflikt. Zamítnutý manager, Workbench i změněné pole po frontě mají nula dotčených přenosů.
- [ ] Potvrdit každou položku inventáře včetně interních vstupů. Převzetí mediální části a Galerie dále vyžaduje samostatný důkaz SB09 a SB10.

## Proof Required

- Zaznamenat P04–P06, Q03–Q04, T03–T05, T12 podle [plánu ověření](../../architecture/04-csharp-testability-plan.md) a [vzoru důkazů](../../templates/subbundle-readme-template.md). Uložit selhání před opravou nebo kontrolovanou negativní variantu i průchozí výsledek.
- U dotčených uživatelských cest doložit viditelný výsledek a konzistenci s backendem v podporovaném hostu.

## Progression Gate

- Potvrdit každou položku inventáře včetně interních vstupů. Převzetí mediální části a Galerie dále vyžaduje samostatný důkaz SB09 a SB10.
- Do [zprávy](../../reviews/01-execution-report.md) zapsat přezkoumané důkazy, dopady, úklid a rozhodnutí. Změna předpokladu, nedoložená cesta nebo neúspěšná regrese vrací krok jeho vlastníkovi.
