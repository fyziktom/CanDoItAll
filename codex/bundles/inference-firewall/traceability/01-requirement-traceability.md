# Zadání → problém → změna → důkaz

[Poznámky](../inputs/02-structured-input.md) · [požadavky](../requirements/01-normalized-requirements.md) · [zdrojové nálezy](../../../../docs/architecture/decision-models-prompt-firewall/13-backend-review.md)

| ID | Poznámka | Nález nebo mezera | Návrh | Etapa | Nový důkaz |
|---|---|---|---|---|---|
| R01 | N01, N02, N06 | Bez společné stopy nelze rozlišit volání služby, síť a skutečnou dávku. | [kap. 13](../../../../docs/architecture/decision-models-prompt-firewall/13-backend-review.md), [kap. 15](../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md) | [SB01 · Referenční průchod a měřitelné předání](../subbundles/01-baseline/README.md) | T01, T04–T09, L01–L02 |
| R02 | N01, N05 | Pozdní dokončení, opakování streamu, MetadataOnly, neznámé doručení a předčasné uvolnění. | [kap. 14](../../../../docs/architecture/decision-models-prompt-firewall/14-inference-design.md), [kap. 15](../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md) | [SB02 · Identita, doručení a životnost pokusu](../subbundles/02-attempts/README.md) | T04–T06, T12 |
| R03 | N01, N04 | Přepis profilu při relay a schopnost chatu na DecisionOnly. | [kap. 14](../../../../docs/architecture/decision-models-prompt-firewall/14-inference-design.md), [kap. 17](../../../../docs/architecture/decision-models-prompt-firewall/17-policy-lifecycle.md) | [SB03 · Profil, výpůjčky a dostupnost modelů](../subbundles/03-profile-lifetime/README.md) | T06–T07, P04 v rozsahu oprávnění |
| R04 | N02, N04 | Limity 8/16/64, sdílená GPU, přesměrování offline do interaktivní třídy a nesčítané termíny. | [kap. 14](../../../../docs/architecture/decision-models-prompt-firewall/14-inference-design.md), [kap. 15](../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md) | [SB04 · Jedno řízení kapacity fyzického zdroje](../subbundles/04-dispatch/README.md) | T02, T05–T09, L02–L05 |
| R05 | N02, N04 | Samostatné přenosy, zachycený delegát, plný zápis, doba odstavení, obnova a ukládání úspěchů. | [kap. 14](../../../../docs/architecture/decision-models-prompt-firewall/14-inference-design.md), [kap. 15](../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md) | [SB05 · Sestavování dávek a samostatné offline úlohy](../subbundles/05-batching/README.md) | T01–T06, T08–T10, L01–L04 |
| R06 | N03, N05 | Čtení při OFF, porucha Observe, neplatná revize, změna účinnosti při čekání, publikace a audit. | [kap. 17](../../../../docs/architecture/decision-models-prompt-firewall/17-policy-lifecycle.md), [kap. 15](../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md) | [SB06 · Platnost politiky a audit na hranici předání](../subbundles/06-policy/README.md) | P01–P05, T01, T08–T09, T12, L01, L05 |
| R07 | N01, N06 | Nedostatek důkazů, vlastní prahy, prázdný vektor, protokoly a rozdílná interpretace v simulaci. | [kap. 16](../../../../docs/architecture/decision-models-prompt-firewall/16-model-qualification.md), [kap. 14](../../../../docs/architecture/decision-models-prompt-firewall/14-inference-design.md) | [SB07 · Jediný význam výsledku metody a Decision](../subbundles/07-detectors/README.md) | Q01–Q04, T01–T03, T09, T12 |
| R08 | N01, N03 | Rozdílná pole Decision, manager, Workbench, API a souběžná kontrola stejné zprávy. | [kap. 17](../../../../docs/architecture/decision-models-prompt-firewall/17-policy-lifecycle.md), [kap. 18](../../../../docs/architecture/decision-models-prompt-firewall/18-voice-media.md) | [SB08 · Vstupy, sestavený obsah a jedinečnost chatu](../subbundles/08-ingress/README.md) | P04–P06, Q03–Q04, T03–T05, T12 |
| R09 | N01, N04 | Přepis po částech, změna konceptu, nezařazené přílohy, oprávnění k médiím, STT, TTS a relay. | [kap. 18](../../../../docs/architecture/decision-models-prompt-firewall/18-voice-media.md), [kap. 15](../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md) | [SB09 · Hlas, média a přílohy](../subbundles/09-voice-media/README.md) | V01–V06, T06–T07, T12, L08 |
| R10 | N02, N05 | Bariéra Managed, sériová lokální dávka, upload a založení úlohy, storno, rezervace a obnova. | [kap. 14](../../../../docs/architecture/decision-models-prompt-firewall/14-inference-design.md), [kap. 17](../../../../docs/architecture/decision-models-prompt-firewall/17-policy-lifecycle.md) | [SB10 · Galerie, účtování a obnova](../subbundles/10-experiments/README.md) | T01, T04–T05, T09–T12, P04–P05, Q04 |
| R11 | N04, N06 | Pilot 391/491, nedostatečné vzorky, propustnost bez rozlišení odmítnutí a chybějící zátěžová měření. | [kap. 15](../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md), [kap. 16](../../../../docs/architecture/decision-models-prompt-firewall/16-model-qualification.md) | [SB11 · Ověření kvality a kapacity](../subbundles/11-qualification/README.md) | T01–T12, P01–P06, Q01–Q06, V01–V06, L01–L11 |
| R12 | N05, N06 | Změna významu uložených dat, stará publikace, neznámé účinky po restartu, návrat a provozní rozhodnutí. | [kap. 15](../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md), [kap. 17](../../../../docs/architecture/decision-models-prompt-firewall/17-policy-lifecycle.md) | [SB12 · Přechod instalací a závěrečná revize](../subbundles/12-rollout/README.md) | P01–P06, Q06, T04–T12, V01–V06 a opakování dotčených L01–L11 |

## Kontrola průřezových požadavků

- A/B/C vyžaduje společnou stopu SB01, základ SB02–05, skutečnou eskalaci a audit SB06–07, vstupy SB08–10 a kvalifikaci SB11. Ověřit s reálnou schopností cíle i s jejím odmítnutím.
- OFF závisí také na odstranění vzájemného rušení v SB03 a umělých prodlev v SB05. Cenový důkaz L01 zopakovat po změnách všech vstupů.
- Každý požadavek je předmětem závěrečné kontroly SB12. Stav důkazů patří do [zprávy](../reviews/01-execution-report.md).

## Dopad poslední revize

| Poznámka | ID | Oblast | Etapy | Závazná zkouška |
|---|---|---|---|---|
| N07 | R13 | Odpojení, storno, restart a stabilita | SB01–05, SB08–12 | D01–D08, L09 |
| N08 | R14 | Izolace a dlouhodobá údržba | SB01–12 | M01–M08, inventář účinků |
| N09 | R15 | Audit spotřeby a ceny | SB01–12 | A01–A08, L10 |
| N10 | R16 | Záchyt a zpracování výsledku | SB01–12 | O01–O08, L11 |
| N11 | R17 | Bezpečnost v celém průchodu | SB01–12 | S01–S10, L09–11 |

Konkrétní scénáře pro každou etapu stanoví [rozšířený výběr](../architecture/06-regression-impact.md). Odpovědnost za přijetí připravené položky přechází na vlastníka přenosu, rozhodnutí o vydání výsledku zůstává jeho příjemci. Uplatnit [izolaci M](../architecture/05-isolation-and-measurement.md), [odpojení D](../../../../docs/architecture/decision-models-prompt-firewall/19-failure-lifecycle.md), [audit A](../../../../docs/architecture/decision-models-prompt-firewall/20-audit-costs.md), [výstup O](../../../../docs/architecture/decision-models-prompt-firewall/21-output-control.md), [bezpečnost S](../../../../docs/architecture/decision-models-prompt-firewall/22-security-review.md) a [zátěž L](../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md).
