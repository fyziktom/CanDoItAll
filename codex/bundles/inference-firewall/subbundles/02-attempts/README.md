# SB02 · Identita, doručení a životnost pokusu

## Status

- Status: `In progress`
- [Manifest etapy](../../proof/SB02/manifest.md) · [Ověřované chování](../../proof/SB02/semantic-invariants.md)
- Výsledky a dosud neprokázané podmínky uvádí [zpráva o provedení](../../reviews/01-execution-report.md).

## Objective

Ustálit, co znamená zrušení, placený pokus a poslední kontrola před předáním ve všech druzích přenosu.

## Covered Inputs

- [R02 a vazby na review](../../traceability/01-requirement-traceability.md) · N01, N05.
- [kap. 14](../../../../../docs/architecture/decision-models-prompt-firewall/14-inference-design.md) a [kap. 15](../../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md). Povinné scénáře zahrnují T04–T06, T12.

## Prerequisites

- Uzavřít [SB01 · Referenční průchod a měřitelné předání](../../subbundles/01-baseline/README.md). Znovu ověřit jejich předpoklady na aktuální revizi.
- Předem projít [kontrolní body](../../plan/architecture-checkpoints.md), zapsat očekávání a nezávislý negativní případ.

## Exact Source References

- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderRuntimeContracts.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Llm.ProviderRuntime/ProviderBackedLlmInvocationAdapter.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Llm.ProviderRuntime/ProviderBackedLlmStreamingInvocationAdapter.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Llm.ProviderRuntime/ProviderBackedDecisionInvocationAdapter.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Maf/Runtime/Providers/MafProviderTransportBoundaryChatClient.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Maf/Runtime/History/HistoryStreamingChatDriver.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Providers/Contracts/ProviderInferenceRelayContracts.cs`
- `repo://src/Modules/CanDoItAll.Modules.AgentFramework/AgentTools/DecisionAgentRuntimeToolProvider.cs`

## Deliverables

- Přiřadit přenosu TransferId a uchovat vazby na AttemptId a vlastníka vypořádání. Oddělit ukončení čtenáře, storno operace a skutečný konec práce. Určit nejčasnější místo čtení před Detailed a přehráním.

- Rozlišit OperationId a AttemptId. Odstraňovat čekající pokus jen při shodě konkrétní instance. Oddělit dokončení klienta, doručení a úklid včetně odpovědi po zrušení.
- Přenést DispatchAuthorization až k fyzickému předání. Sjednotit ověření a pravidla opakování v běžném volání, streamu, dokončené alternativě, MAF i nativní cestě. Sepsat a vyloučit skrytá opakování v každém ovladači.
- Přenést stav NotSent, DeliveryUnknown a potvrzený výsledek do nástroje, historie a volajících. Předat vlastnictví streamu s tělem. Dodržet MetadataOnly i po chybě, odstranit předčasné sent a odhady doručení z typu výjimky.

## C# Architecture Impact

Typované stavy a jediný držitel odpovědi v existujících smlouvách. Vlastník předání volá kontrolu, runtime nesmí znát pravidla Prompts.

## Boundary Ownership

Models, Providers, Llm.ProviderRuntime, Maf a majitel historie. [Hranice a vlastnictví](../../architecture/01-csharp-boundary-map.md) určují umístění i to, které původní chování odstranit.

## Dependency Direction

Dodržet [směr závislostí](../../architecture/02-csharp-dependency-direction.md). Předávání do ovladače nesmí importovat aplikační modul ani služby Web.

## Pattern Decision

Další obal s retry by násobil pokusy i účtování. Ponechat jednu autoritu pro povolený další pokus.

## Testability Contract

Pozdní A neukončí nové B. SingleAttempt nedovolí druhý přenos ani při prázdné odpovědi. Odvolání mezi pokusy zabrání dalšímu předání. Pomalé tělo si ponechá výpůjčku. Vyhodnocovat proti nezávislé stopě skutečných účinků.

## Partial Class Policy

Nevytvářet další soubory partial pro rozdělení logiky. Při změně existujícího typu zkontrolovat všechny jeho části.

## Architecture Proof Required

- Doložit změnu odpovědností, závislostí a míst přímé konstrukce vůči [inventáři](../../architecture/00-csharp-current-state-inventory.md). Doložit, že nahrazovaná větev už není dosažitelná ani jiným vstupem.

## Dependency Impact

- Následuje [SB03 · Profil, výpůjčky a dostupnost modelů](../../subbundles/03-profile-lifetime/README.md). Znovu ověřit předpoklady navazujících spotřebitelů při změně smlouvy.

## Validation Depth

- Proof tier: `Governed`
- [Původní výběr](../../architecture/04-csharp-testability-plan.md) U2, U4, U6, I2, I4. Unit 345, Integration 125. Před spuštěním přepočítat pro dané SHA a přidat nové případy samostatně.
- [Doplněný výběr](../../architecture/06-regression-impact.md) U9 U10 I5 I6. Celkem se základem Unit 574, Integration 414. [Průřezové důkazy](../../traceability/01-requirement-traceability.md) M01, M04 · D01–08 · A01 · O02, O04 · S01, S05.
- Zaměřené testy po kroku, širší kontrola podle změněných hranic a společné uzavření v SB12. Statickou kontrolu chráněných změn neodkládat.

## Acceptance Checklist

- [ ] Zastavit klienta po předání a před účtenkou. Druhý čtenář nezpůsobí nový placený pokus. Po přijetí ceny zůstane jediný doložitelný příspěvek.

- [ ] Pozdní A neukončí nové B. SingleAttempt nedovolí druhý přenos ani při prázdné odpovědi. Odvolání mezi pokusy zabrání dalšímu předání. Pomalé tělo si ponechá výpůjčku.
- [ ] Překontrolovat všechny implementace přenosu včetně historických dekorátorů a původní testy kontraktů. Otevřený přenos bez vlastníka zastavuje SB03.

## Proof Required

- Zaznamenat T04–T06, T12 podle [plánu ověření](../../architecture/04-csharp-testability-plan.md) a [vzoru důkazů](../../templates/subbundle-readme-template.md). Uložit selhání před opravou nebo kontrolovanou negativní variantu i průchozí výsledek.
- Doložit hranici reálné kompozice. Snímek obrazovky sám nevypovídá o přenosu.

## Progression Gate

- Překontrolovat všechny implementace přenosu včetně historických dekorátorů a původní testy kontraktů. Otevřený přenos bez vlastníka zastavuje SB03.
- Do [zprávy](../../reviews/01-execution-report.md) zapsat přezkoumané důkazy, dopady, úklid a rozhodnutí. Změna předpokladu, nedoložená cesta nebo neúspěšná regrese vrací krok jeho vlastníkovi.
