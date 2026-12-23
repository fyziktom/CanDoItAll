# SB11 · Ověření kvality a kapacity

## Status

- Status: `In progress`
- [Manifest etapy](../../proof/SB11/manifest.md) · [Ověřované chování](../../proof/SB11/semantic-invariants.md)
- Výsledky a dosud neprokázané podmínky uvádí [zpráva o provedení](../../reviews/01-execution-report.md).

## Objective

Rozhodnout pro konkrétní kombinaci dat, modelu a zařízení na základě měření, jakou zátěž bezpečně unese.

## Covered Inputs

- [R11 a vazby na review](../../traceability/01-requirement-traceability.md) · N04, N06.
- [kap. 15](../../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md) a [kap. 16](../../../../../docs/architecture/decision-models-prompt-firewall/16-model-qualification.md). Povinné scénáře zahrnují T01–T12, P01–P06, Q01–Q06, V01–V06, L01–L11.

## Prerequisites

- Uzavřít [SB09 · Hlas, média a přílohy](../../subbundles/09-voice-media/README.md) a [SB10 · Galerie, účtování a obnova](../../subbundles/10-experiments/README.md). Znovu ověřit jejich předpoklady na aktuální revizi.
- Předem projít [kontrolní body](../../plan/architecture-checkpoints.md), zapsat očekávání a nezávislý negativní případ.

## Exact Source References

- `repo://src/Modules/CanDoItAll.Modules.Prompts.Contracts/PromptTrainingReport.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts/PromptExperimentScoring.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts.Contracts/PromptSuiteGrading.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts.Contracts/PromptSafetyCorpus.cs`
- `repo://src/Integration/CanDoItAll.PromptSemantics/PromptSemanticClassifier.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts/PromptExperimentDetectors.cs`
- `repo://tests/Integration/CanDoItAll.Tests.Integration/PromptTestSuiteApiIntegrationTests.cs`
- `repo://tests/Unit/CanDoItAll.Tests.Unit/AgentFramework/Providers/Pipelines/ProviderLocalBatchDispatcherTests.cs`
- `repo://tests/Integration/CanDoItAll.Tests.Integration/PromptFirewallIntegrationTests.cs`

## Deliverables

- Změřit kromě L01–08 i L09–11 a kombinace přerušení, auditu a vydání. Vyhodnotit nejstarší dluhy, dobu zotavení, spotřebu odpovědí, stavy jednotlivých účtů a shodu s nezávislým přepočtem.

- Připnout kandidáty a očekávanou matici, nezávislé oddíly i kritéria před během. Spustit úplné povinné kombinace a doložit pokrytí všech přípustných dvojic.
- Změřit Q01–Q06 nad stejnými případy. Porovnat algoritmy, prahy a kaskády na kalibraci, zvolený profil potvrdit na uzavřeném testu. Změnu po zhlédnutí výsledku ověřit na novém testu.
- Provést L01–L11, reprodukovat ztrátu hostu a ověřit zotavení. Uložit surové anonymní bilance a přepočet. Uvést i konfigurace bez prokázaného přínosu a oddělit syntetické a fyzické výsledky.

## C# Architecture Impact

Výpočet metrik vedle dosavadního hodnocení Galerie s verzí a nezávislým kontrolním přepočtem. Měřicí prostředí mimo runtime.

## Boundary Ownership

Hodnocení Prompts, testovací projekty a vlastník provozního profilu. [Hranice a vlastnictví](../../architecture/01-csharp-boundary-map.md) určují umístění i to, které původní chování odstranit.

## Dependency Direction

Dodržet [směr závislostí](../../architecture/02-csharp-dependency-direction.md). Testovací instrumentace nesmí být závislostí produkčního projektu.

## Pattern Decision

Jediný průměr přes CZ a EN nebo počet úspěšných odpovědí skryje úniky i hladovění. Umělý ovladač nedokládá zrychlení skutečné GPU.

## Testability Contract

U zvoleného profilu známé meze, intervaly, neúspěchy, cena a maximální ověřená zátěž. Kontrolní záměna výsledků a vynechané řádky musí způsobit neúspěch. Vyhodnocovat proti nezávislé stopě skutečných účinků.

## Partial Class Policy

Nevytvářet další soubory partial pro rozdělení logiky. Při změně existujícího typu zkontrolovat všechny jeho části.

## Architecture Proof Required

- Doložit změnu odpovědností, závislostí a míst přímé konstrukce vůči [inventáři](../../architecture/00-csharp-current-state-inventory.md). Doložit nepřítomnost testovacího přepínače v produkci.

## Dependency Impact

- Následuje [SB12 · Přechod instalací a závěrečná revize](../../subbundles/12-rollout/README.md). Znovu ověřit předpoklady navazujících spotřebitelů při změně smlouvy.

## Validation Depth

- Proof tier: `Governed`
- [Původní výběr](../../architecture/04-csharp-testability-plan.md) U1, U2, U3, U4, U5, U6, U7, U8, I1, I2, I3, I4. Unit 597, Integration 193. Před spuštěním přepočítat pro dané SHA a přidat nové případy samostatně.
- [Doplněný výběr](../../architecture/06-regression-impact.md) U9 U10 U11 U12 I5 I6 I7. Celkem se základem Unit 1046, Integration 658. [Průřezové důkazy](../../traceability/01-requirement-traceability.md) M01–08 · D01–08 · A01–07 · O01–08 · S01–10.
- Zaměřené testy po kroku, širší kontrola podle změněných hranic a společné uzavření v SB12. Statickou kontrolu chráněných změn neodkládat.

## Acceptance Checklist

- [ ] Při výpadku auditní projekce, pozdním vyúčtování a návratu hostu zůstávají všechny přenosy vysvětlitelné. Kvalifikace s nevysvětleným rozdílem nebo ztraceným záchytem neprojde.

- [ ] U zvoleného profilu známé meze, intervaly, neúspěchy, cena a maximální ověřená zátěž. Kontrolní záměna výsledků a vynechané řádky musí způsobit neúspěch.
- [ ] Nevyhovující požadovanou konfiguraci vrátit vlastníkovi k opravě. Neověřený profil nelze schválit z výsledků jiného zařízení.

## Proof Required

- Zaznamenat T01–T12, P01–P06, Q01–Q06, V01–V06, L01–L11 podle [plánu ověření](../../architecture/04-csharp-testability-plan.md) a [vzoru důkazů](../../templates/subbundle-readme-template.md). Uložit selhání před opravou nebo kontrolovanou negativní variantu i průchozí výsledek.
- Doložit hranici reálné kompozice. Snímek obrazovky sám nevypovídá o přenosu.

## Progression Gate

- Nevyhovující požadovanou konfiguraci vrátit vlastníkovi k opravě. Neověřený profil nelze schválit z výsledků jiného zařízení.
- Do [zprávy](../../reviews/01-execution-report.md) zapsat přezkoumané důkazy, dopady, úklid a rozhodnutí. Změna předpokladu, nedoložená cesta nebo neúspěšná regrese vrací krok jeho vlastníkovi.
