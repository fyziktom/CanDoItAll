# SB01 · Referenční průchod a měřitelné předání

## Status

- Status: `In progress`
- [Manifest etapy](../../proof/SB01/manifest.md) · [Ověřované chování](../../proof/SB01/semantic-invariants.md)
- Provedení zahájeno na revizi `12d786fc4`.

## Objective

Zachytit dnešní chování v reprodukovatelném pokusu ještě před přesunem odpovědnosti.

## Covered Inputs

- [R01 a vazby na review](../../traceability/01-requirement-traceability.md) · N01, N02, N06.
- [kap. 13](../../../../../docs/architecture/decision-models-prompt-firewall/13-backend-review.md) a [kap. 15](../../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md). Povinné scénáře zahrnují T01, T04–T09, L01–L02.

## Prerequisites

- Před první změnou zaznamenat výchozí SHA, čistotu a verze závislostí, ověřit prostředí a reprodukovatelnost revize z review.
- Předem projít [kontrolní body](../../plan/architecture-checkpoints.md), zapsat očekávání a nezávislý negativní případ.

## Exact Source References

- `repo://tests/Unit/CanDoItAll.Tests.Unit/Prompts/PromptFirewallTests.cs`
- `repo://tests/Unit/CanDoItAll.Tests.Unit/AgentFramework/Providers/Pipelines/ProviderLocalBatchDispatcherTests.cs`
- `repo://tests/Integration/CanDoItAll.Tests.Integration/PromptFirewallIntegrationTests.cs`
- `repo://tests/Unit/CanDoItAll.Tests.Unit/AgentFramework/Providers/ProviderRuntimeLifecycleTests.cs`
- `repo://tests/Unit/CanDoItAll.Tests.Unit/AgentFramework/Providers/DecisionInvocationTests.cs`
- `repo://tests/Integration/CanDoItAll.Tests.Integration/SharedProviderRuntimePathCharacterizationTests.cs`

## Deliverables

- Doplnit referenci účinků o všechny příjemce včetně nástrojů, historie, diagnostiky a přehrání. Zadržet odděleně poslední zápis, fyzický přenos, vrácení ceny a první vydání obsahu.

- Připnout původní revizi, DI registrace, profily, omezení, sadu požadavků i pořadí událostí. Připravit měření skutečných přenosů a neutrální ovladač s více nezávislými ID jen v testu.
- Zastavit a uvolňovat fáze přes řízený transport a hodiny. Zachytit průchod OFF, cenu dotazů na revizi, samostatné inference a původní odmítnutí. Uložit referenci L01 a L02.
- Připravit negativní reprodukce pozdního dokončení, výměny profilu a neplatného souhlasu. Uložit očekávaný a původní výsledek zvlášť. Nezavádět trvale zelený test požadující vadné chování.

## C# Architecture Impact

Řízený server a hodiny zůstanou v testovacím projektu. Zachovat produkční registrace, nepřidávat režim pro obcházení ochrany.

## Boundary Ownership

Testy Unit a Integration, stávající kompozice Web. [Hranice a vlastnictví](../../architecture/01-csharp-boundary-map.md) určují umístění i to, které původní chování odstranit.

## Dependency Direction

Dodržet [směr závislostí](../../architecture/02-csharp-dependency-direction.md). Testovací instrumentace nesmí být závislostí produkčního projektu.

## Pattern Decision

Samotné počítání volání aplikační služby by skrylo opakování SDK i přenos po zrušení.

## Testability Contract

Reference přesně vyčíslí přenosy i odmítnutí A/B/C, test rozpozná i záměrně přidaný přenos a záměnu ID. Vyhodnocovat proti nezávislé stopě skutečných účinků.

## Partial Class Policy

Nevytvářet další soubory partial pro rozdělení logiky. Při změně existujícího typu zkontrolovat všechny jeho části.

## Architecture Proof Required

- Doložit změnu odpovědností, závislostí a míst přímé konstrukce vůči [inventáři](../../architecture/00-csharp-current-state-inventory.md). Doložit nepřítomnost testovacího přepínače v produkci.

## Dependency Impact

- Následuje [SB02 · Identita, doručení a životnost pokusu](../../subbundles/02-attempts/README.md). Znovu ověřit předpoklady navazujících spotřebitelů při změně smlouvy.

## Validation Depth

- Proof tier: `Governed`
- [Původní výběr](../../architecture/04-csharp-testability-plan.md) U1, U2, U3, U4, I1, I2. Unit 274, Integration 47. Před spuštěním přepočítat pro dané SHA a přidat nové případy samostatně.
- [Doplněný výběr](../../architecture/06-regression-impact.md) U9 U10 U11 U12 I5 I6 I7. Celkem se základem Unit 723, Integration 512. [Průřezové důkazy](../../traceability/01-requirement-traceability.md) M01–08 · D01–08 · A01 · O01 · S01–04.
- Zaměřené testy po kroku, širší kontrola podle změněných hranic a společné uzavření v SB12. Statickou kontrolu chráněných změn neodkládat.

## Acceptance Checklist

- [ ] Vyvolat chybějící a duplicitní účinek i událost po odpojení. Nezávislá stopa musí rozlišit všechny tři od běžného dokončení.

- [ ] Reference přesně vyčíslí přenosy i odmítnutí A/B/C, test rozpozná i záměrně přidaný přenos a záměnu ID.
- [ ] Před změnami musí existovat opakovatelná reference a samostatný důkaz citlivosti testu. Známé vady jsou otevřené až do své etapy.

## Proof Required

- Zaznamenat T01, T04–T09, L01–L02 podle [plánu ověření](../../architecture/04-csharp-testability-plan.md) a [vzoru důkazů](../../templates/subbundle-readme-template.md). Uložit selhání před opravou nebo kontrolovanou negativní variantu i průchozí výsledek.
- Doložit hranici reálné kompozice. Snímek obrazovky sám nevypovídá o přenosu.

## Progression Gate

- Před změnami musí existovat opakovatelná reference a samostatný důkaz citlivosti testu. Známé vady jsou otevřené až do své etapy.
- Do [zprávy](../../reviews/01-execution-report.md) zapsat přezkoumané důkazy, dopady, úklid a rozhodnutí. Změna předpokladu, nedoložená cesta nebo neúspěšná regrese vrací krok jeho vlastníkovi.
