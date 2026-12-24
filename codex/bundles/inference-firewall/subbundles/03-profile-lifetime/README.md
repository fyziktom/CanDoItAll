# SB03 · Profil, výpůjčky a dostupnost modelů

## Status

- Status: `In progress`
- [Manifest etapy](../../proof/SB03/manifest.md) · [Ověřované chování](../../proof/SB03/semantic-invariants.md)
- Výsledky a dosud neprokázané podmínky uvádí [zpráva o provedení](../../reviews/01-execution-report.md).

## Objective

Oddělit životnost skutečné konfigurace od dočasné projekce pro volání a ověřovat schopnost konkrétního modelu.

## Covered Inputs

- [R03 a vazby na review](../../traceability/01-requirement-traceability.md) · N01, N04.
- [kap. 14](../../../../../docs/architecture/decision-models-prompt-firewall/14-inference-design.md) a [kap. 17](../../../../../docs/architecture/decision-models-prompt-firewall/17-policy-lifecycle.md). Povinné scénáře zahrnují T06–T07, P04 v rozsahu oprávnění.

## Prerequisites

- Uzavřít [SB02 · Identita, doručení a životnost pokusu](../../subbundles/02-attempts/README.md). Znovu ověřit jejich předpoklady na aktuální revizi.
- Předem projít [kontrolní body](../../plan/architecture-checkpoints.md), zapsat očekávání a nezávislý negativní případ.

## Exact Source References

- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderRuntimePool.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderRuntimeContracts.cs`
- `repo://src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/SharedProviderPublicationEligibilityPolicy.cs`
- `repo://src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/SharedProviderRelayApplicationService.cs`
- `repo://src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/SharedProviderCatalogProjection.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Voice/ProviderRuntimeVoiceDriver.cs`
- `repo://src/Integration/CanDoItAll.SharedProviders.Http/SharedProviderInferenceRelayTransport.cs`

## Deliverables

- Ověřit identitu příjemce, oprávnění pro konkrétní operaci, pověření, lokalitu, povolený dopravní protokol i podporu zadržení odpovědi. Změna příjemce vyžaduje opětovné schválení.

- Vymezit kanonický profil, jeho generaci a kontext výběru. Převést získávání runtime z dvojice zápis a čtení podle ID na atomické přidělení správné výpůjčky. Nezapisovat projekci jako profil.
- Uzavřít starou generaci novým zájemcům, doběhnout platné přenosy mimo zámek. Při odvolání odmítnout další práci a oddělit přerušení běžícího přenosu od jeho vyúčtování.
- Odvodit schopnosti každého modelu při publikaci i při použití staré publikace. U vydavatele znovu ověřit přípustnost operace a konkrétní model včetně ručně vybrané trasy.

## C# Architecture Impact

Výpůjčka runtime v Providers s kontextem volání bez změny základní konfigurace. Promítnutí katalogu nikdy nezvyšuje oprávnění.

## Boundary Ownership

Providers, ProviderManagement a vydavatel sdílené trasy. [Hranice a vlastnictví](../../architecture/01-csharp-boundary-map.md) určují umístění i to, které původní chování odstranit.

## Dependency Direction

Dodržet [směr závislostí](../../architecture/02-csharp-dependency-direction.md). Předávání do ovladače nesmí importovat aplikační modul ani služby Web.

## Pattern Decision

Přidání modelu do klíče celého poolu by duplikovalo spojení a neřešilo skutečné odvolání.

## Testability Contract

Pozdržené A při souběžném relay B nezanikne. Původní generace se uvolní po posledním těle. Starý čtenář ji neobnoví. Chat na DecisionOnly má nula přenosů. Vyhodnocovat proti nezávislé stopě skutečných účinků.

## Partial Class Policy

Nevytvářet další soubory partial pro rozdělení logiky. Při změně existujícího typu zkontrolovat všechny jeho části.

## Architecture Proof Required

- Doložit změnu odpovědností, závislostí a míst přímé konstrukce vůči [inventáři](../../architecture/00-csharp-current-state-inventory.md). Doložit, že nahrazovaná větev už není dosažitelná ani jiným vstupem.

## Dependency Impact

- Následuje [SB04 · Jedno řízení kapacity fyzického zdroje](../../subbundles/04-dispatch/README.md). Znovu ověřit předpoklady navazujících spotřebitelů při změně smlouvy.

## Validation Depth

- Proof tier: `Governed`
- [Původní výběr](../../architecture/04-csharp-testability-plan.md) U4, U5, U6, I4. Unit 407, Integration 94. Před spuštěním přepočítat pro dané SHA a přidat nové případy samostatně.
- [Doplněný výběr](../../architecture/06-regression-impact.md) U10 U11 I5 I6. Celkem se základem Unit 645, Integration 383. [Průřezové důkazy](../../traceability/01-requirement-traceability.md) M02 · D04–05, D07 · A01 · O05, O07 · S01, S04.
- Zaměřené testy po kroku, širší kontrola podle změněných hranic a společné uzavření v SB12. Statickou kontrolu chráněných změn neodkládat.

## Acceptance Checklist

- [ ] Při nové trase, jiné generaci nebo odebraném právu neodejde na novou adresu původní obsah ani cizí pověření. Neschopnost zadržet hostovanou akci je viditelná před přijetím požadavku.

- [ ] Pozdržené A při souběžném relay B nezanikne. Původní generace se uvolní po posledním těle. Starý čtenář ji neobnoví. Chat na DecisionOnly má nula přenosů.
- [ ] Před SB04 znovu projít sestavení profilu pro chat, Decision, STT a obě strany relay včetně změny pověření.

## Proof Required

- Zaznamenat T06–T07, P04 v rozsahu oprávnění podle [plánu ověření](../../architecture/04-csharp-testability-plan.md) a [vzoru důkazů](../../templates/subbundle-readme-template.md). Uložit selhání před opravou nebo kontrolovanou negativní variantu i průchozí výsledek.
- U dotčených uživatelských cest doložit viditelný výsledek a konzistenci s backendem v podporovaném hostu.

## Progression Gate

- Před SB04 znovu projít sestavení profilu pro chat, Decision, STT a obě strany relay včetně změny pověření.
- Do [zprávy](../../reviews/01-execution-report.md) zapsat přezkoumané důkazy, dopady, úklid a rozhodnutí. Změna předpokladu, nedoložená cesta nebo neúspěšná regrese vrací krok jeho vlastníkovi.
