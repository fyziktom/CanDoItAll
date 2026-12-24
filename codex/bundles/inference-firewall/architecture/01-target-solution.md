# Cílové uspořádání

**Jeden konkrétní pokus o přenos má jediného vlastníka od přijetí do ukončení.** Posuzovat lze samostatně, slučovat lze těsně před fyzickou prací. Rozdělení revizí, oprávnění a výsledků po položkách platí i pro společnou práci.

| Rozhodnutí | Kde je úplná specifikace | Co nesmí zůstat |
|---|---|---|
| Přesun od vnořených rezervací k výběru připravené práce | [kap. 14](../../../../docs/architecture/decision-models-prompt-firewall/14-inference-design.md) · části 1–4 | Globální místo držené při čekání na další omezení, buffer před bufferem, opakování na více vrstvách. |
| Nezávislé zpracování povolených řádků a nedělitelná vzdálená úloha | [kap. 14](../../../../docs/architecture/decision-models-prompt-firewall/14-inference-design.md) · část 5 | Čekání všech na nejpomalejší řádek, společný neúspěch po dílčím úspěchu, druhý upload po výpadku. |
| Ověřitelné účinky, plán kombinací, měření a výběr okna | [kap. 15](../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md) | Vyhodnocování podle HTTP 200 nebo pouze podle průměrného času. |
| Jediný význam skóre, prahů, smlouvy a metrik | [kap. 16](../../../../docs/architecture/decision-models-prompt-firewall/16-model-qualification.md) | Druhá verze algoritmu v simulaci nebo použití chybějících podkladů jako čísla. |
| Platné OFF, pozorování, audit, opakované přijetí a přechod všech hostů | [kap. 17](../../../../docs/architecture/decision-models-prompt-firewall/17-policy-lifecycle.md) | Dotaz DB na každou zprávu, ověření politiky pouze při vstupu, smazání nejistých pokusů. |
| Voice, média, vstupy a konečný obsah | [kap. 18](../../../../docs/architecture/decision-models-prompt-firewall/18-voice-media.md) a [inventář](../inventories/01-scope-inventory.md) | Automatický souhlas s přenosem jiné verze textu, nezapočítané vstupní bajty nebo neohlášená příloha. |

## Nejmenší první krok

Začít řízeným průchodem A/B/C a pozdní odpovědí A v dnešním hostu. Jako první produkční změnu zavést rozlišení pokusu a korelace se společným ověřením předání. Před integrací ochrany musí tatáž cesta prokázat ukončení streamu, zrušení a izolaci účtů. Nemigrovat rozhraní spekulativně pro budoucí vzdálený produkt. Schopnost sloučit konkrétní protokol musí doložit jeho ovladač.

## Architektonická sada

Doplnění po poslední revizi zahrnuje [odpojení a převzetí běhu](../../../../docs/architecture/decision-models-prompt-firewall/19-failure-lifecycle.md), [nákladový a bezpečnostní audit](../../../../docs/architecture/decision-models-prompt-firewall/20-audit-costs.md), [rozhodnutí nad odpovědí](../../../../docs/architecture/decision-models-prompt-firewall/21-output-control.md) a [bezpečnostní hodnocení](../../../../docs/architecture/decision-models-prompt-firewall/22-security-review.md). Přímé a integrační důkazy rozlišuje [izolace a měření](05-isolation-and-measurement.md). U zapnutého firewallu sledovat záchyt a průchod výsledku. Obsahovou kontrolu celé odpovědi uplatnit jen při zvoleném podporovaném režimu.

[Současný stav](00-csharp-current-state-inventory.md) · [Odpovědnosti](01-csharp-boundary-map.md) · [Směr závislostí](02-csharp-dependency-direction.md) · [Volba řešení](03-csharp-pattern-selection-records.md) · [Testy](04-csharp-testability-plan.md) · [Podmínky uzavření](../plan/architecture-checkpoints.md)
