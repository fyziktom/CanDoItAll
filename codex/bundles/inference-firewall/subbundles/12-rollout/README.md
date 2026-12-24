# SB12 · Přechod instalací a závěrečná revize

## Status

- Status: `In progress`
- [Manifest etapy](../../proof/SB12/manifest.md) · [Ověřované chování](../../proof/SB12/semantic-invariants.md)
- Výsledky a dosud neprokázané podmínky uvádí [zpráva o provedení](../../reviews/01-execution-report.md).

## Objective

Doložit uzavření na jednom sestavení, obnovitelnost a podmínky řízeného nasazení bez změny uživatelských politik.

## Covered Inputs

- [R12 a vazby na review](../../traceability/01-requirement-traceability.md) · N05, N06.
- [kap. 15](../../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md) a [kap. 17](../../../../../docs/architecture/decision-models-prompt-firewall/17-policy-lifecycle.md). Povinné scénáře zahrnují P01–P06, Q06, T04–T12, V01–V06 a opakování dotčených L01–L11.

## Prerequisites

- Uzavřít [SB11 · Ověření kvality a kapacity](../../subbundles/11-qualification/README.md). Znovu ověřit jejich předpoklady na aktuální revizi.
- Předem projít [kontrolní body](../../plan/architecture-checkpoints.md), zapsat očekávání a nezávislý negativní případ.

## Exact Source References

- `repo://src/Modules/CanDoItAll.Modules.Prompts/Persistence/PromptsDbContext.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts/Persistence/PromptPolicyRecords.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts/Persistence/PromptExperimentRecords.cs`
- `repo://src/MAF/SimpleChats/CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence/EntityConfigurations/LlmChatOperationConfigurations.cs`
- `repo://src/App/CanDoItAll.Composition/RuntimeHostServiceCollectionExtensions.cs`
- `repo://tests/Integration/CanDoItAll.Tests.Integration/PromptFirewallManagementTests.cs`
- `repo://tests/Integration/CanDoItAll.Tests.Integration/SharedProviderRuntimeProjectionIntegrationTests.cs`

## Deliverables

- Doložit souběh starých dat a nového kontraktu, obnovu po pádu, práva čtenářů i dobu uchování. Zopakovat incident s odebráním práv a nezávisle porovnat tři bilance uvedené v plánu.

- Na zmrazeném sestavení zopakovat klíčové invarianty i široké ověření podle aktuální CI. Překontrolovat závislosti, úklid a zrušené staré cesty. Přezkoumat všechny změněné veřejné smlouvy.
- Nacvičit čistou i převzatou DB, nejednoznačné stavy, zálohu a obnovu. Zabránit současnému běhu hostů bez stejného protokolu ochrany. Dokázat návrat konfigurace a odmítnutí nebezpečného downgrade.
- Vyhotovit rozhodnutí pro každou konfiguraci, postup omezeného spuštění a zastavení, dohled i vlastníka zásahu. Ověřit na izolovaném hostu. Vydání, přepnutí zákazníků a placené operace nejsou součástí přípravy.

## C# Architecture Impact

Existující host a migrační projekt. Oddělit ověřený stav aplikace od publikace pravidel a volby provozního profilu.

## Boundary Ownership

Kompozice hostu, PostgreSql migrace, provoz a nezávislá revize. [Hranice a vlastnictví](../../architecture/01-csharp-boundary-map.md) určují umístění i to, které původní chování odstranit.

## Dependency Direction

Dodržet [směr závislostí](../../architecture/02-csharp-dependency-direction.md). Testovací instrumentace nesmí být závislostí produkčního projektu.

## Pattern Decision

Automatické vypnutí firewallu nebo návrat starší binárky nad novými zápisy by změnily bezpečnostní smlouvu.

## Testability Contract

Po obnově se neodešle nejistá práce, nesníží se účinnost ochrany a starý host nezíská přístup. Každá položka původního review má dohledatelný konečný výsledek. Vyhodnocovat proti nezávislé stopě skutečných účinků.

## Partial Class Policy

Nevytvářet další soubory partial pro rozdělení logiky. Při změně existujícího typu zkontrolovat všechny jeho části.

## Architecture Proof Required

- Doložit změnu odpovědností, závislostí a míst přímé konstrukce vůči [inventáři](../../architecture/00-csharp-current-state-inventory.md). Doložit nepřítomnost testovacího přepínače v produkci.

## Dependency Impact

- Zasahuje všechny předchozí etapy. Změna kandidáta znovu otevře dotčené důkazy i závěrečnou kontrolu.

## Validation Depth

- Proof tier: `Governed`
- [Původní výběr](../../architecture/04-csharp-testability-plan.md) U1, U2, U3, U4, U5, U6, U7, U8, I1, I2, I3, I4. Unit 597, Integration 193. Před spuštěním přepočítat pro dané SHA a přidat nové případy samostatně.
- [Doplněný výběr](../../architecture/06-regression-impact.md) U9 U10 U11 U12 I5 I6 I7. Celkem se základem Unit 1046, Integration 658. [Průřezové důkazy](../../traceability/01-requirement-traceability.md) M08 · D07–08 · A07–08 · O04, O08 · S01–10.
- Na jediném výsledném SHA provést široké ověření včetně požadavků aktuální CI a nezávislé revize.

## Acceptance Checklist

- [ ] Před nasazením musí každý aktivní příjemce, ovladač a účetní zdroj mít vlastníka a úspěšný důkaz. Chybějící podpora zůstane vypnutá a viditelná.

- [ ] Po obnově se neodešle nejistá práce, nesníží se účinnost ochrany a starý host nezíská přístup. Každá položka původního review má dohledatelný konečný výsledek.
- [ ] Žádné nevyřešené povinné scénáře. Uzavřít až po nezávislé kontrole důkazů, skutečných počtů běhů, výsledného rozdílu a úplné evidence v závěrečné zprávě.

## Proof Required

- Zaznamenat P01–P06, Q06, T04–T12, V01–V06 a opakování dotčených L01–L11 podle [plánu ověření](../../architecture/04-csharp-testability-plan.md) a [vzoru důkazů](../../templates/subbundle-readme-template.md). Uložit selhání před opravou nebo kontrolovanou negativní variantu i průchozí výsledek.
- U dotčených uživatelských cest doložit viditelný výsledek a konzistenci s backendem v podporovaném hostu.

## Progression Gate

- Žádné nevyřešené povinné scénáře. Uzavřít až po nezávislé kontrole důkazů, skutečných počtů běhů, výsledného rozdílu a úplné evidence v závěrečné zprávě.
- Do [zprávy](../../reviews/01-execution-report.md) zapsat přezkoumané důkazy, dopady, úklid a rozhodnutí. Změna předpokladu, nedoložená cesta nebo neúspěšná regrese vrací krok jeho vlastníkovi.
