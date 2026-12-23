# SB07 · Jediný význam výsledku metody a Decision

## Status

- Status: `In progress`
- [Manifest etapy](../../proof/SB07/manifest.md) · [Ověřované chování](../../proof/SB07/semantic-invariants.md)
- Výsledky a dosud neprokázané podmínky uvádí [zpráva o provedení](../../reviews/01-execution-report.md).

## Objective

Zajistit shodu skóre, nejistoty, eskalace a skutečných volání v každé cestě.

## Covered Inputs

- [R07 a vazby na review](../../traceability/01-requirement-traceability.md) · N01, N06.
- [kap. 16](../../../../../docs/architecture/decision-models-prompt-firewall/16-model-qualification.md) a [kap. 14](../../../../../docs/architecture/decision-models-prompt-firewall/14-inference-design.md). Povinné scénáře zahrnují Q01–Q04, T01–T03, T09, T12.

## Prerequisites

- Uzavřít [SB06 · Platnost politiky a audit na hranici předání](../../subbundles/06-policy/README.md). Znovu ověřit jejich předpoklady na aktuální revizi.
- Předem projít [kontrolní body](../../plan/architecture-checkpoints.md), zapsat očekávání a nezávislý negativní případ.

## Exact Source References

- `repo://src/Modules/CanDoItAll.Modules.Prompts/PromptRiskModel.cs`
- `repo://src/Integration/CanDoItAll.PromptSemantics/PromptSemanticClassifier.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts/PromptFirewall.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts/PromptExperimentDetectors.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts/PromptExperimentScoring.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts.Contracts/PromptTrainingReport.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts.Contracts/PromptSafetyCorpus.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/DecisionProtocolCodec.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/DecisionTransport.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Llm.ProviderRuntime/ProviderBackedDecisionInvocationAdapter.cs`
- `repo://src/Modules/CanDoItAll.Modules.Processes/Services/RuntimeIntegration/ProcessModelDecisionExecutor.cs`

## Deliverables

- Vrátit ze sondy vedle typovaného výsledku také ověřené reference na přenos, spotřebu a cenu. Rozlišit vyhodnocení vstupu a výsledku. Samotný detektor nesmí rekurzivně aktivovat nový detektor.

- Oddělit hrubé skóre, třídu, nedostatek důkazů a technickou závadu. U prázdného vektoru nepřipustit trénovací aktualizaci bias. Stabilizovat identitu případu a verze modelu, odmítnout překryvy oddílů.
- Převést živý výpočet, simulaci, Galerie i tréninkové vyhodnocení na společnou interpretaci podle Q02. Sdílet jen tentýž výpočet v rámci povoleného kontextu. SimilarityBatch zapojit na výběr SB05, ostatní metody bez nedoloženého čekání.
- Ověřit nativní a strukturovanou smlouvu Decision včetně koncových spotřebitelů. Zachovat omezení pro větve procesu, otázky, data i oprávnění. Odstranit duplicitní tvorbu modelu. Omezit cache podle identity a paměti.

## C# Architecture Impact

Jeden čistý výpočet a jedna interpretace nad typovaným výsledkem. Vlastník procesu či workflow nadále rozhoduje o účinku odpovědi.

## Boundary Ownership

Prompts, PromptSemantics, Providers a vlastníci rozhodnutí. [Hranice a vlastnictví](../../architecture/01-csharp-boundary-map.md) určují umístění i to, které původní chování odstranit.

## Dependency Direction

Dodržet [směr závislostí](../../architecture/02-csharp-dependency-direction.md). Složení přes existující kontrakty a registrace. Vlastník doménového rozhodnutí se nesmí přesunout do ovladače.

## Pattern Decision

Stejná numerická mez na různých metodách není kalibrace. Sdílená cache konečných výsledků by zaměnila oprávnění i prahy.

## Testability Contract

Chybějící příznaky ani při vlastních prazích nejsou Clear. Podmíněná eskalace proběhne přesně jednou. Dávka a jednotlivé položky mají stejný verdikt a při T01 jeden skutečný průchod indexem. Vyhodnocovat proti nezávislé stopě skutečných účinků.

## Partial Class Policy

Nevytvářet další soubory partial pro rozdělení logiky. Při změně existujícího typu zkontrolovat všechny jeho části.

## Architecture Proof Required

- Doložit změnu odpovědností, závislostí a míst přímé konstrukce vůči [inventáři](../../architecture/00-csharp-current-state-inventory.md). Doložit, že nahrazovaná větev už není dosažitelná ani jiným vstupem.

## Dependency Impact

- Následuje [SB08 · Vstupy, sestavený obsah a jedinečnost chatu](../../subbundles/08-ingress/README.md). Znovu ověřit předpoklady navazujících spotřebitelů při změně smlouvy.

## Validation Depth

- Proof tier: `Governed`
- [Původní výběr](../../architecture/04-csharp-testability-plan.md) U1, U2, U3, U6, U7, I1, I2. Unit 267, Integration 47. Před spuštěním přepočítat pro dané SHA a přidat nové případy samostatně.
- [Doplněný výběr](../../architecture/06-regression-impact.md) U10 U12 I5 I6. Celkem se základem Unit 581, Integration 336. [Průřezové důkazy](../../traceability/01-requirement-traceability.md) M06 · D04–06 · A04 · O01, O06 · S02, S05, S08.
- Zaměřené testy po kroku, širší kontrola podle změněných hranic a společné uzavření v SB12. Statickou kontrolu chráněných změn neodkládat.

## Acceptance Checklist

- [ ] Ověřit platný výsledek i ztrátu odpovědi. Zákaz, prázdné příznaky či chyba protokolu nezakryjí uskutečněný náklad.

- [ ] Chybějící příznaky ani při vlastních prazích nejsou Clear. Podmíněná eskalace proběhne přesně jednou. Dávka a jednotlivé položky mají stejný verdikt a při T01 jeden skutečný průchod indexem.
- [ ] Porovnat výsledky všech spotřebitelů při změně modelu a prahů. Dříve schválený artefakt s odlišnou interpretací nelze automaticky převést do provozu.

## Proof Required

- Zaznamenat Q01–Q04, T01–T03, T09, T12 podle [plánu ověření](../../architecture/04-csharp-testability-plan.md) a [vzoru důkazů](../../templates/subbundle-readme-template.md). Uložit selhání před opravou nebo kontrolovanou negativní variantu i průchozí výsledek.
- Doložit hranici reálné kompozice. Snímek obrazovky sám nevypovídá o přenosu.

## Progression Gate

- Porovnat výsledky všech spotřebitelů při změně modelu a prahů. Dříve schválený artefakt s odlišnou interpretací nelze automaticky převést do provozu.
- Do [zprávy](../../reviews/01-execution-report.md) zapsat přezkoumané důkazy, dopady, úklid a rozhodnutí. Změna předpokladu, nedoložená cesta nebo neúspěšná regrese vrací krok jeho vlastníkovi.
