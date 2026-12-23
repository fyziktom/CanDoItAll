# SB06 · Platnost politiky a audit na hranici předání

## Status

- Status: `In progress`
- [Manifest etapy](../../proof/SB06/manifest.md) · [Ověřované chování](../../proof/SB06/semantic-invariants.md)
- Výsledky a dosud neprokázané podmínky uvádí [zpráva o provedení](../../reviews/01-execution-report.md).

## Objective

Odstranit dotaz na revizi z každého vstupu a současně nedovolit novou práci podle již neúčinné politiky.

## Covered Inputs

- [R06 a vazby na review](../../traceability/01-requirement-traceability.md) · N03, N05.
- [kap. 17](../../../../../docs/architecture/decision-models-prompt-firewall/17-policy-lifecycle.md) a [kap. 15](../../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md). Povinné scénáře zahrnují P01–P05, T01, T08–T09, T12, L01, L05.

## Prerequisites

- Uzavřít [SB05 · Sestavování dávek a samostatné offline úlohy](../../subbundles/05-batching/README.md). Znovu ověřit jejich předpoklady na aktuální revizi.
- Předem projít [kontrolní body](../../plan/architecture-checkpoints.md), zapsat očekávání a nezávislý negativní případ.

## Exact Source References

- `repo://src/Foundation/CanDoItAll.SharedKernel/PromptInspection.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts/PromptFirewall.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts.Contracts/PromptPolicy.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts/PromptPolicyAdministration.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts/Persistence/PromptPolicyRecords.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts/Persistence/PromptsDbContext.cs`
- `repo://src/App/CanDoItAll.Web/Api/PromptProtectionApi.cs`
- `repo://src/App/CanDoItAll.Web/Api/PromptFirewallApiGate.cs`
- `repo://src/Foundation/CanDoItAll.Infrastructure/ControlPlane/CanonicalRuntimeDatabase.cs`
- `repo://src/App/CanDoItAll.Composition/RuntimeHostServiceCollectionExtensions.cs`

## Deliverables

- Uložit odděleně výsledek metody, rozhodnutí o vstupu, skutečný účinek a stav vydání odpovědi. Metadata se nesmějí stát kopií obsahu. Zahrnout vynucení na výstupu do stejné autority publikace, jen pro výslovně podporované cesty.

- Zavést aditivní data politiky, identitu datové sady, epochu a ověřený snímek při startu. Odstranit závislost na MAX(Revision) a druhém čtení při shodě. Neznámý stav ponechat odlišný od OFF.
- Doplnit ověření modelu před publikací, souběh zapisovatelů, opakování PublicationId a protokol uzavření hostů podle kap. 17. Pro jediného účastníka zachovat tentýž protokol. Pro sdílený profil otestovat přerušení přechodu a obnovu.
- Zapojit souhlas s přesným obsahem do posledního ověření SB02. Znovu posoudit změněné položky mimo obsazený cíl. Oddělit povinný audit od čistého sledování, včetně poruchy DB. Neaktivovat neprověřené kanály.

## C# Architecture Impact

Neměnný snímek, krátké transakce a typovaný důkaz politiky v Prompts. Runtime zná jen výsledek předávací kontroly.

## Boundary Ownership

Prompts, SharedKernel, Web, host a PostgreSql migrace. [Hranice a vlastnictví](../../architecture/01-csharp-boundary-map.md) určují umístění i to, které původní chování odstranit.

## Dependency Direction

Dodržet [směr závislostí](../../architecture/02-csharp-dependency-direction.md). Složení přes existující kontrakty a registrace. Vlastník doménového rozhodnutí se nesmí přesunout do ovladače.

## Pattern Decision

Časová cache ani samotné oznámení neprokazují účinnou revizi. Čekání v otevřené transakci přes síť by zvyšovalo dobu blokace.

## Testability Contract

Po zahřátí 1 i 1 000 žádostí OFF nebo bez shody bez dotazů a přípravy textu pro kontrolu. Po potvrzení přechodu žádná stará předání. Při nedoloženém uzavření druhého procesu změna neuspěje. Vyhodnocovat proti nezávislé stopě skutečných účinků.

## Partial Class Policy

Nevytvářet další soubory partial pro rozdělení logiky. Při změně existujícího typu zkontrolovat všechny jeho části.

## Architecture Proof Required

- Doložit změnu odpovědností, závislostí a míst přímé konstrukce vůči [inventáři](../../architecture/00-csharp-current-state-inventory.md). Doložit, že nahrazovaná větev už není dosažitelná ani jiným vstupem.

## Dependency Impact

- Následuje [SB07 · Jediný význam výsledku metody a Decision](../../subbundles/07-detectors/README.md). Znovu ověřit předpoklady navazujících spotřebitelů při změně smlouvy.

## Validation Depth

- Proof tier: `Governed`
- [Původní výběr](../../architecture/04-csharp-testability-plan.md) U1, U2, U4, I1, I2, I4. Unit 238, Integration 141. Před spuštěním přepočítat pro dané SHA a přidat nové případy samostatně.
- [Doplněný výběr](../../architecture/06-regression-impact.md) U10 U11 I5 I6. Celkem se základem Unit 476, Integration 430. [Průřezové důkazy](../../traceability/01-requirement-traceability.md) M05, M07 · D03–06, D08 · A04 · O01–02, O04 · S03, S07, S09.
- Zaměřené testy po kroku, širší kontrola podle změněných hranic a společné uzavření v SB12. Statickou kontrolu chráněných změn neodkládat.

## Acceptance Checklist

- [ ] Při dvou pravidlech nevykázat dva zakázané požadavky. Při odvolání autority nebo nepotvrzeném povinném auditu žádný další chráněný účinek. OFF nevyvolá zápis kontroly.

- [ ] Po zahřátí 1 i 1 000 žádostí OFF nebo bez shody bez dotazů a přípravy textu pro kontrolu. Po potvrzení přechodu žádná stará předání. Při nedoloženém uzavření druhého procesu změna neuspěje.
- [ ] Uzavřít v izolované DB migraci, restart i ztrátu potvrzení. Vyžadovat výslovné rozhodnutí o chování čistého Observe a dostupnosti při odpojení.

## Proof Required

- Zaznamenat P01–P05, T01, T08–T09, T12, L01, L05 podle [plánu ověření](../../architecture/04-csharp-testability-plan.md) a [vzoru důkazů](../../templates/subbundle-readme-template.md). Uložit selhání před opravou nebo kontrolovanou negativní variantu i průchozí výsledek.
- U dotčených uživatelských cest doložit viditelný výsledek a konzistenci s backendem v podporovaném hostu.

## Progression Gate

- Uzavřít v izolované DB migraci, restart i ztrátu potvrzení. Vyžadovat výslovné rozhodnutí o chování čistého Observe a dostupnosti při odpojení.
- Do [zprávy](../../reviews/01-execution-report.md) zapsat přezkoumané důkazy, dopady, úklid a rozhodnutí. Změna předpokladu, nedoložená cesta nebo neúspěšná regrese vrací krok jeho vlastníkovi.
