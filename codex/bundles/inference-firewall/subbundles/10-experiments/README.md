# SB10 · Galerie, účtování a obnova

## Status

- Status: `In progress`
- [Manifest etapy](../../proof/SB10/manifest.md) · [Ověřované chování](../../proof/SB10/semantic-invariants.md)
- Výsledky a dosud neprokázané podmínky uvádí [zpráva o provedení](../../reviews/01-execution-report.md).

## Objective

Odstranit čekání na nejpomalejší řádek při zachování nedělitelnosti výslovně potvrzeného exportu.

## Covered Inputs

- [R10 a vazby na review](../../traceability/01-requirement-traceability.md) · N02, N05.
- [kap. 14](../../../../../docs/architecture/decision-models-prompt-firewall/14-inference-design.md) a [kap. 17](../../../../../docs/architecture/decision-models-prompt-firewall/17-policy-lifecycle.md). Povinné scénáře zahrnují T01, T04–T05, T09–T12, P04–P05, Q04.

## Prerequisites

- Uzavřít [SB08 · Vstupy, sestavený obsah a jedinečnost chatu](../../subbundles/08-ingress/README.md). Znovu ověřit jejich předpoklady na aktuální revizi.
- Předem projít [kontrolní body](../../plan/architecture-checkpoints.md), zapsat očekávání a nezávislý negativní případ.

## Exact Source References

- `repo://src/Modules/CanDoItAll.Modules.Prompts/PromptExperiments.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts/PromptBatchExecution.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts/PromptRemoteExecution.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts/Persistence/PromptExperimentRecords.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts.Contracts/PromptExperimentContracts.cs`
- `repo://src/App/CanDoItAll.Web/Api/WebPromptExperimentInvoker.cs`
- `repo://src/App/CanDoItAll.Web/Api/WebPromptBatchInvoker.cs`
- `repo://tests/Integration/CanDoItAll.Tests.Integration/PromptRemoteBatchApiIntegrationTests.cs`
- `repo://tests/Unit/CanDoItAll.Tests.Unit/AgentFramework/Providers/RemoteChatBatchTests.cs`

## Deliverables

- Rozdělit původní záměr, potvrzení, žádost o storno a skutečnou cenu. Oddělit stažení, ověření výsledku a jeho vydání. Při obnově po pádu použít pouze původní prokázaný přenos a opět ověřit práva.

- U Managed odstranit bariéru po skupině a znovu získávat další pozici do potvrzených limitů. Oddělit kontext každého pracovníka. V Local batch provádět omezené kontroly s průběžným výběrem povolených řádků.
- U vzdálené úlohy rozdělit přípravu, záměr uploadu, známý soubor a vytvoření úlohy. Sdílet ověření mezi přímým pokračováním a obnovou. Každý přechod podmínit očekávanou verzí a ověřenou autoritou.
- Uložit trvalé storno, rezervaci hlavní práce zvlášť od zaplacené kontroly, nejistotu a stav úklidu. Aditivně migrovat používané instalace. Chybu zápisu neopravovat novým odesláním.

## C# Architecture Impact

Trvalé přechody vlastní modul Prompts. Web adaptuje přenos, nepotvrzuje pravdivost stavu databáze. Zúžit stávající částečné třídy.

## Boundary Ownership

Prompts, Web a vlastník vzdáleného transportu. [Hranice a vlastnictví](../../architecture/01-csharp-boundary-map.md) určují umístění i to, které původní chování odstranit.

## Dependency Direction

Dodržet [směr závislostí](../../architecture/02-csharp-dependency-direction.md). Složení přes existující kontrakty a registrace. Vlastník doménového rozhodnutí se nesmí přesunout do ovladače.

## Pattern Decision

Jeden příznak Uploading nedokáže odlišit chybu přípravy a možné doručení. Lokální dílčí úspěch nelze zaměnit za potvrzení celé úlohy.

## Testability Contract

C začne před dokončením B. Úspěšný řádek se po restartu neúčtuje znovu. Zamítnutá vzdálená dávka se nedělí. Obnova po uploadu respektuje změnu pravidel a zrušení. Vyhodnocovat proti nezávislé stopě skutečných účinků.

## Partial Class Policy

Nevytvářet další části PromptExperiments ani WebPromptExperimentInvoker. Přesunuté přechody odstranit z původního vlastníka.

## Architecture Proof Required

- Doložit změnu odpovědností, závislostí a míst přímé konstrukce vůči [inventáři](../../architecture/00-csharp-current-state-inventory.md). Doložit, že nahrazovaná větev už není dosažitelná ani jiným vstupem.

## Dependency Impact

- Následuje [SB11 · Ověření kvality a kapacity](../../subbundles/11-qualification/README.md). Znovu ověřit předpoklady navazujících spotřebitelů při změně smlouvy.

## Validation Depth

- Proof tier: `Governed`
- [Původní výběr](../../architecture/04-csharp-testability-plan.md) U1, U2, U3, U4, I1, I2. Unit 274, Integration 47. Před spuštěním přepočítat pro dané SHA a přidat nové případy samostatně.
- [Doplněný výběr](../../architecture/06-regression-impact.md) U10 U11 I5 I7. Celkem se základem Unit 512, Integration 347. [Průřezové důkazy](../../traceability/01-requirement-traceability.md) M04, M08 · D06–08 · A06 · O04, O07 · S04–05, S08.
- Zaměřené testy po kroku, širší kontrola podle změněných hranic a společné uzavření v SB12. Statickou kontrolu chráněných změn neodkládat.

## Acceptance Checklist

- [ ] Pád po přijetí výsledku a před potvrzením úložiště nevede k druhému založení úlohy. Neznámý náklad se po stornu neuvolní jen podle stavu pozice.

- [ ] C začne před dokončením B. Úspěšný řádek se po restartu neúčtuje znovu. Zamítnutá vzdálená dávka se nedělí. Obnova po uploadu respektuje změnu pravidel a zrušení.
- [ ] Před SB11 vyúčtovat nebo výslovně doložit nejisté stavy všech testů po pádu a ukončit úklid izolovaných souborů.

## Proof Required

- Zaznamenat T01, T04–T05, T09–T12, P04–P05, Q04 podle [plánu ověření](../../architecture/04-csharp-testability-plan.md) a [vzoru důkazů](../../templates/subbundle-readme-template.md). Uložit selhání před opravou nebo kontrolovanou negativní variantu i průchozí výsledek.
- U dotčených uživatelských cest doložit viditelný výsledek a konzistenci s backendem v podporovaném hostu.

## Progression Gate

- Před SB11 vyúčtovat nebo výslovně doložit nejisté stavy všech testů po pádu a ukončit úklid izolovaných souborů.
- Do [zprávy](../../reviews/01-execution-report.md) zapsat přezkoumané důkazy, dopady, úklid a rozhodnutí. Změna předpokladu, nedoložená cesta nebo neúspěšná regrese vrací krok jeho vlastníkovi.
