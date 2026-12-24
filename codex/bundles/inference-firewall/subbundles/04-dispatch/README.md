# SB04 · Jedno řízení kapacity fyzického zdroje

## Status

- Status: `In progress`
- [Manifest etapy](../../proof/SB04/manifest.md) · [Ověřované chování](../../proof/SB04/semantic-invariants.md)
- Výsledky a dosud neprokázané podmínky uvádí [zpráva o provedení](../../reviews/01-execution-report.md).

## Objective

Odstranit vnořené čekání. Všechny aktivní cesty musí mít jeden měřitelný příděl na daný fyzický účinek.

## Covered Inputs

- [R04 a vazby na review](../../traceability/01-requirement-traceability.md) · N02, N04.
- [kap. 14](../../../../../docs/architecture/decision-models-prompt-firewall/14-inference-design.md) a [kap. 15](../../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md). Povinné scénáře zahrnují T02, T05–T09, L02–L05.

## Prerequisites

- Uzavřít [SB03 · Profil, výpůjčky a dostupnost modelů](../../subbundles/03-profile-lifetime/README.md). Znovu ověřit jejich předpoklady na aktuální revizi.
- Předem projít [kontrolní body](../../plan/architecture-checkpoints.md), zapsat očekávání a nezávislý negativní případ.

## Exact Source References

- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/DecisionTransport.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderDispatchLaneGate.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Models/Providers/ProviderDispatchModels.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.ProviderPipelines/ProviderLocalBatchDispatcher.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Maf/Runtime/Providers/MafProviderStreamingDispatchGate.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderRuntimeContracts.cs`
- `repo://src/MAF/Common/CanDoItAll.AgentFramework.Llm.ProviderRuntime/ProviderBackedDecisionInvocationAdapter.cs`
- `repo://src/App/CanDoItAll.Web/Api/PromptProtectionApi.cs`
- `repo://src/Modules/CanDoItAll.Modules.Prompts/PromptFirewall.cs`

## Deliverables

- Počítat paměť výsledků, limit zadržovaných bajtů, souběžné rezervace i úklid. Oddělit místo fyzické inference od paměti odpovědi a od omezení auditu. Nečekat na výstupní detektor s obsazeným místem téhož zdroje.

- Přiřadit aliasy ke skutečnému prostředku a rozpočtu replik. Zavést omezení účtu, počtu, bajtů a tokenů před drahou prací. Zachovat třídu od původního volajícího až do sondy.
- Využít existující projekt pro čistý výběr proveditelné práce a runtime pro její životnost. V první fázi vybírat po jedné. Zahrnout úklid, omezený vstup, termín a férové přidělování včetně jediné GPU.
- Převést všechny aktivní cesty včetně MAF, STT, TTS, obrázků, relay a experimentů. Odstranit překryv DecisionDispatchCapacity a ProviderDispatchLaneGate. Osm míst kontroly nahradit omezením příjmu a CPU výpočtu, nedržet je do ukončení modelu.

## C# Architecture Impact

Čistá volba z čekajících položek, jediný koordinátor rezervací daného zdroje a přenos vlastnictví ze SB02. Při nedostatku lokální kapacity rezervaci vůbec nebrat.

## Boundary Ownership

Models a ProviderPipelines pro výběr, Providers pro běh a Web pro přiřazení zdrojů. [Hranice a vlastnictví](../../architecture/01-csharp-boundary-map.md) určují umístění i to, které původní chování odstranit.

## Dependency Direction

Dodržet [směr závislostí](../../architecture/02-csharp-dependency-direction.md). Předávání do ovladače nesmí importovat aplikační modul ani služby Web.

## Pattern Decision

Další centrální semafor nad existujícími čekáními by ponechal prázdná rezervovaná místa.

## Testability Contract

Účet s malou frontou i offline práce se posouvají. Při N+1 je důvod odmítnutí přesný. Součet přes aliasy i dvě repliky drží strop. Vypnutí s aktivním čtením neuvolní cizí místo. Vyhodnocovat proti nezávislé stopě skutečných účinků.

## Partial Class Policy

Nevytvářet další soubory partial pro rozdělení logiky. Při změně existujícího typu zkontrolovat všechny jeho části.

## Architecture Proof Required

- Doložit změnu odpovědností, závislostí a míst přímé konstrukce vůči [inventáři](../../architecture/00-csharp-current-state-inventory.md). Doložit, že nahrazovaná větev už není dosažitelná ani jiným vstupem.

## Dependency Impact

- Následuje [SB05 · Sestavování dávek a samostatné offline úlohy](../../subbundles/05-batching/README.md). Znovu ověřit předpoklady navazujících spotřebitelů při změně smlouvy.

## Validation Depth

- Proof tier: `Governed`
- [Původní výběr](../../architecture/04-csharp-testability-plan.md) U2, U3, U4, U5, U6, I3, I4. Unit 481, Integration 146. Před spuštěním přepočítat pro dané SHA a přidat nové případy samostatně.
- [Doplněný výběr](../../architecture/06-regression-impact.md) U9 U10 U11 I5. Celkem se základem Unit 782, Integration 270. [Průřezové důkazy](../../traceability/01-requirement-traceability.md) M03–04 · D06–07 · A02 · O03 · S05–06.
- Zaměřené testy po kroku, širší kontrola podle změněných hranic a společné uzavření v SB12. Statickou kontrolu chráněných změn neodkládat.

## Acceptance Checklist

- [ ] Při jediném místě na GPU a plném čekání na audit se nezacyklí dokončení, nepřekročí se limit a přijatý uživatel dostane vysvětlitelný stav.

- [ ] Účet s malou frontou i offline práce se posouvají. Při N+1 je důvod odmítnutí přesný. Součet přes aliasy i dvě repliky drží strop. Vypnutí s aktivním čtením neuvolní cizí místo.
- [ ] Inventář každé aktivní cesty má potvrdit jediný příděl až do fyzického konce. Vnořený nebo obejitý příděl zastavuje dávkování.

## Proof Required

- Zaznamenat T02, T05–T09, L02–L05 podle [plánu ověření](../../architecture/04-csharp-testability-plan.md) a [vzoru důkazů](../../templates/subbundle-readme-template.md). Uložit selhání před opravou nebo kontrolovanou negativní variantu i průchozí výsledek.
- Doložit hranici reálné kompozice. Snímek obrazovky sám nevypovídá o přenosu.

## Progression Gate

- Inventář každé aktivní cesty má potvrdit jediný příděl až do fyzického konce. Vnořený nebo obejitý příděl zastavuje dávkování.
- Do [zprávy](../../reviews/01-execution-report.md) zapsat přezkoumané důkazy, dopady, úklid a rozhodnutí. Změna předpokladu, nedoložená cesta nebo neúspěšná regrese vrací krok jeho vlastníkovi.
