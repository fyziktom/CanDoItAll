# Inference, rozhodování a firewall promptů

**Na větvi jsou změny runtime, migrace a regresní testy.** [Zpráva o provedení](reviews/01-execution-report.md) odlišuje naměřené chování od předpokladů návrhu. [Bezpečnostní revize](reviews/02-security-check.md) zachycuje nálezy během vývoje a zbylá rizika. Způsobilost sdíleného nasazení zůstává otevřená.

[Druhá revize a živá měření](reviews/03-qualification.md) zahrnují OpenAI, dva lokální modely na stejné GPU, hlas, zadržení odpovědí a sdílené účtování. [Provozní postup](proof/SB04/shared.md) popisuje přechod všech replik a obnovu nejistých přenosů.

- [Mapa dopadů napříč aplikací](inventories/02-effect-inventory.md) a [izolace měřitelných funkcí](architecture/05-isolation-and-measurement.md)
- [19 · Odpojení a obnova](../../../docs/architecture/decision-models-prompt-firewall/19-failure-lifecycle.md) · [20 · Audit a náklady](../../../docs/architecture/decision-models-prompt-firewall/20-audit-costs.md) · [21 · Kontrola výstupu](../../../docs/architecture/decision-models-prompt-firewall/21-output-control.md) · [22 · Bezpečnostní revize](../../../docs/architecture/decision-models-prompt-firewall/22-security-review.md)
- [Doplněný výběr testů](architecture/06-regression-impact.md) a [podmínky postupu](plan/01-phase-plan.md)

**Co je ověřeno.** [Dopady na jednotlivé vlastníky](architecture/07-implementation-impact.md) rozlišují podporu skutečného vícevstupového přenosu, lokální dávky a samostatných požadavků na model. [Protokol běhů](proof/runs.md) uvádí také neúspěšné pokusy a podmínky reprodukce. Před nasazením zbývá provozní kvalifikace a doložení uzavření všech požadavků.

## Jak postupovat

1. Přečíst [původní zadání](inputs/00-original-request.md), [nálezy](analysis/01-current-state.md), [rozhodnutí a rizika](analysis/02-assumptions-and-risks.md) a [cílovou architekturu](architecture/01-target-solution.md).
2. Podle [mapy požadavků a důkazů](traceability/01-requirement-traceability.md) vyhledat konkrétní scénář. [Inventář](inventories/01-scope-inventory.md) určuje, který vlastník zná konečnou podobu vstupu.
3. Po zadání implementace začít [SB01 · Referenční průchod a měřitelné předání](subbundles/01-baseline/README.md). Dodržet [závislosti](plan/01-phase-plan.md), [kontrolní body](plan/architecture-checkpoints.md) a [testovací plán](architecture/04-csharp-testability-plan.md). Na začátku každé etapy ověřit platnost předchozích závěrů.
4. Pro předání použít [zadání vývoje](shared-prompts/implementation-prompt.md) a [zadání nezávislé kontroly](shared-prompts/qa-prompt.md). [Zpráva o postupu](reviews/01-execution-report.md) je jediným místem pro stav skutečného provedení.

## Pořadí prací

| Etapa | Požadovaný výsledek |
|---|---|
| [SB01 · Referenční průchod a měřitelné předání](subbundles/01-baseline/README.md) | Zachytit dnešní chování v reprodukovatelném pokusu ještě před přesunem odpovědnosti. |
| [SB02 · Identita, doručení a životnost pokusu](subbundles/02-attempts/README.md) | Ustálit, co znamená zrušení, placený pokus a poslední kontrola před předáním ve všech druzích přenosu. |
| [SB03 · Profil, výpůjčky a dostupnost modelů](subbundles/03-profile-lifetime/README.md) | Oddělit životnost skutečné konfigurace od dočasné projekce pro volání a ověřovat schopnost konkrétního modelu. |
| [SB04 · Jedno řízení kapacity fyzického zdroje](subbundles/04-dispatch/README.md) | Odstranit vnořené čekání. Všechny aktivní cesty musí mít jeden měřitelný příděl na daný fyzický účinek. |
| [SB05 · Sestavování dávek a samostatné offline úlohy](subbundles/05-batching/README.md) | Spojit připravené položky bez druhé fronty a narovnat obnovu existujícího rozdělování úloh. |
| [SB06 · Platnost politiky a audit na hranici předání](subbundles/06-policy/README.md) | Odstranit dotaz na revizi z každého vstupu a současně nedovolit novou práci podle již neúčinné politiky. |
| [SB07 · Jediný význam výsledku metody a Decision](subbundles/07-detectors/README.md) | Zajistit shodu skóre, nejistoty, eskalace a skutečných volání v každé cestě. |
| [SB08 · Vstupy, sestavený obsah a jedinečnost chatu](subbundles/08-ingress/README.md) | Přivést každou chráněnou operaci s ověřeným původem až k hranici předání a odstranit dvojí placené posouzení téhož tahu. |
| [SB09 · Hlas, média a přílohy](subbundles/09-voice-media/README.md) | Prokázat oprávnění i skutečný obsah pro každou fázi od načtení vstupu po syntézu a přehrávání. |
| [SB10 · Galerie, účtování a obnova](subbundles/10-experiments/README.md) | Odstranit čekání na nejpomalejší řádek při zachování nedělitelnosti výslovně potvrzeného exportu. |
| [SB11 · Ověření kvality a kapacity](subbundles/11-qualification/README.md) | Rozhodnout pro konkrétní kombinaci dat, modelu a zařízení na základě měření, jakou zátěž bezpečně unese. |
| [SB12 · Přechod instalací a závěrečná revize](subbundles/12-rollout/README.md) | Doložit uzavření na jednom sestavení, obnovitelnost a podmínky řízeného nasazení bez změny uživatelských politik. |

## Podrobný návrh

[13 · Výchozí review](../../../docs/architecture/decision-models-prompt-firewall/13-backend-review.md) · [14 · Inference](../../../docs/architecture/decision-models-prompt-firewall/14-inference-design.md) · [15 · Kombinace a zátěž](../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md) · [16 · Kvalita](../../../docs/architecture/decision-models-prompt-firewall/16-model-qualification.md) · [17 · Politika](../../../docs/architecture/decision-models-prompt-firewall/17-policy-lifecycle.md) · [18 · Hlas](../../../docs/architecture/decision-models-prompt-firewall/18-voice-media.md)

## Validation Summary

- Bundle preparation status: `Prepared`
- Execution status: `In progress`
- Subbundle gate review: `In progress`
- Final closure gate: `Not run`

[Revize přípravy](reviews/00-bundle-self-review.md) a [architektonická kontrola](reviews/csharp-architecture-gate.md) hodnotí návrh. Skutečné výsledky a omezení jsou vedené samostatně v [záznamu provedení](reviews/01-execution-report.md).
