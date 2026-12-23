# SB09 · Hlas, média a přílohy

## Status

- Status: `In progress`
- [Manifest etapy](../../proof/SB09/manifest.md) · [Ověřované chování](../../proof/SB09/semantic-invariants.md)
- Výsledky a dosud neprokázané podmínky uvádí [zpráva o provedení](../../reviews/01-execution-report.md).

## Objective

Prokázat oprávnění i skutečný obsah pro každou fázi od načtení vstupu po syntézu a přehrávání.

## Covered Inputs

- [R09 a vazby na review](../../traceability/01-requirement-traceability.md) · N01, N04.
- [kap. 18](../../../../../docs/architecture/decision-models-prompt-firewall/18-voice-media.md) a [kap. 15](../../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md). Povinné scénáře zahrnují V01–V06, T06–T07, T12, L08.

## Prerequisites

- Uzavřít [SB08 · Vstupy, sestavený obsah a jedinečnost chatu](../../subbundles/08-ingress/README.md). Znovu ověřit jejich předpoklady na aktuální revizi.
- Předem projít [kontrolní body](../../plan/architecture-checkpoints.md), zapsat očekávání a nezávislý negativní případ.

## Exact Source References

- `repo://src/App/CanDoItAll.Web/Api/AgentVoiceApi.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Voice/AgentVoiceService.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Voice/ProviderRuntimeVoiceDriver.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Voice/AgentVoiceSpeechTextChunker.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Voice/AgentVoiceSpeechTextPreprocessor.cs`
- `repo://src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/SharedProviderRelayApplicationService.cs`
- `repo://src/MAF/WorkflowExecutors/Standard/CanDoItAll.AgentFramework.WorkflowExecutors.Standard.Media/ImageAnalyzeWorkflowExecutor.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Maf/Runtime/Images/ProviderRuntimeImageAnalysisService.cs`
- `repo://src/Modules/CanDoItAll.Modules.Workbench/Pages/ProjectStructurePage.Content.cs`
- `repo://src/MAF/WorkflowExecutors/CanDoItAll.AgentFramework.WorkflowExecutors.Core/WorkflowExecutorInvoker.cs`

## Deliverables

- Prokázat přepis, finální zprávu, odpověď, syntézu a přehrání zvlášť. Kontrolovat skutečný mediální objekt, velikost, verzi, příjemce a účinek při zrušení rozpracované části.

- Před materializací uplatnit rezervace podle V01. Při překročení mezí uvolnit vše včetně rozpracované části. Ověřit oddělené schopnosti zdrojového a místního profilu.
- Prověřit pořadí částí, přerušení, skládání s konceptem a jeho přepsání. Ověřit skutečný odeslaný text ve všech popsaných hostech. Kontrolu přenosu audia a povolení textu evidovat odděleně.
- Zapojit kontrolu skutečné verze přílohy a promptu až po jejich dohledání. Při nepokryté příloze dodržet deklarovaný režim. Prokázat oprávnění pro jednotlivé přenosy syntézy, odpojení a vyúčtování.

## C# Architecture Impact

Vstup vlastní limit a původ. Hlasová služba vlastní díly a jejich posloupnost, oprávnění ke zprávě náleží jejímu odesílateli.

## Boundary Ownership

Voice, Web, Workbench a vykonavatelé médií. [Hranice a vlastnictví](../../architecture/01-csharp-boundary-map.md) určují umístění i to, které původní chování odstranit.

## Dependency Direction

Dodržet [směr závislostí](../../architecture/02-csharp-dependency-direction.md). Složení přes existující kontrakty a registrace. Vlastník doménového rozhodnutí se nesmí přesunout do ovladače.

## Pattern Decision

Spojení přepisu se souhlasem k budoucímu chatu by umožnilo editaci po kontrole. Textový detektor nedokládá analýzu pixelů.

## Testability Contract

Zákaz finální zprávy dovoluje jen již oprávněný přepis. Žádný nepovolený cíl ani následná syntéza této odpovědi. Změněný soubor se nepřenese na původní souhlas. Vyhodnocovat proti nezávislé stopě skutečných účinků.

## Partial Class Policy

Nevytvářet další soubory partial pro rozdělení logiky. Při změně existujícího typu zkontrolovat všechny jeho části.

## Architecture Proof Required

- Doložit změnu odpovědností, závislostí a míst přímé konstrukce vůči [inventáři](../../architecture/00-csharp-current-state-inventory.md). Doložit, že nahrazovaná větev už není dosažitelná ani jiným vstupem.

## Dependency Impact

- Následuje [SB11 · Ověření kvality a kapacity](../../subbundles/11-qualification/README.md). Znovu ověřit předpoklady navazujících spotřebitelů při změně smlouvy.

## Validation Depth

- Proof tier: `Governed`
- [Původní výběr](../../architecture/04-csharp-testability-plan.md) U1, U4, U5, U6, U7, I1, I3, I4. Unit 465, Integration 162. Před spuštěním přepočítat pro dané SHA a přidat nové případy samostatně.
- [Doplněný výběr](../../architecture/06-regression-impact.md) U10 U12 I5 I7. Celkem se základem Unit 779, Integration 462. [Průřezové důkazy](../../traceability/01-requirement-traceability.md) M01, M07 · D04, D06 · A05 · O08 · S02, S06, S09.
- Zaměřené testy po kroku, širší kontrola podle změněných hranic a společné uzavření v SB12. Statickou kontrolu chráněných změn neodkládat.

## Acceptance Checklist

- [ ] Při zákazu před vydáním 0 zahájených syntéz. Při odvolání za běhu zachovat historii již přenesených dílů bez obsahu a nezačít další.

- [ ] Zákaz finální zprávy dovoluje jen již oprávněný přepis. Žádný nepovolený cíl ani následná syntéza této odpovědi. Změněný soubor se nepřenese na původní souhlas.
- [ ] Zahrnout prostředí nativního i sdíleného uživatele a viditelné výsledky odeslání. U nepodporované modality ověřit, že příjem končí před transportem.

## Proof Required

- Zaznamenat V01–V06, T06–T07, T12, L08 podle [plánu ověření](../../architecture/04-csharp-testability-plan.md) a [vzoru důkazů](../../templates/subbundle-readme-template.md). Uložit selhání před opravou nebo kontrolovanou negativní variantu i průchozí výsledek.
- U dotčených uživatelských cest doložit viditelný výsledek a konzistenci s backendem v podporovaném hostu.

## Progression Gate

- Zahrnout prostředí nativního i sdíleného uživatele a viditelné výsledky odeslání. U nepodporované modality ověřit, že příjem končí před transportem.
- Do [zprávy](../../reviews/01-execution-report.md) zapsat přezkoumané důkazy, dopady, úklid a rozhodnutí. Změna předpokladu, nedoložená cesta nebo neúspěšná regrese vrací krok jeho vlastníkovi.
