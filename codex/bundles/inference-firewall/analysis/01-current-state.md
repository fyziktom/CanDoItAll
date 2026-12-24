# Stav před změnou

Výchozí [review](../../../../docs/architecture/decision-models-prompt-firewall/13-backend-review.md) odděluje pozorované výsledky, rizika odvozená z pořadí volání a otevřené hypotézy. Zatím není doložena kapacita pro firemní provoz. Nativní Decision kóduje jednu sadu otázek k jednomu vstupu. Živá volání používaných modelů ani 128 pozic kroku Galerie samy netvoří společný přenos.

| Oblast | Příčina nebo otevřená otázka | Vlastník nápravy |
|---|---|---|
| R01 | Bez společné stopy nelze rozlišit volání služby, síť a skutečnou dávku. | [SB01 · Referenční průchod a měřitelné předání](../subbundles/01-baseline/README.md) |
| R02 | Pozdní dokončení, opakování streamu, MetadataOnly, neznámé doručení a předčasné uvolnění. | [SB02 · Identita, doručení a životnost pokusu](../subbundles/02-attempts/README.md) |
| R03 | Přepis profilu při relay a schopnost chatu na DecisionOnly. | [SB03 · Profil, výpůjčky a dostupnost modelů](../subbundles/03-profile-lifetime/README.md) |
| R04 | Limity 8/16/64, sdílená GPU, přesměrování offline do interaktivní třídy a nesčítané termíny. | [SB04 · Jedno řízení kapacity fyzického zdroje](../subbundles/04-dispatch/README.md) |
| R05 | Samostatné přenosy, zachycený delegát, plný zápis, doba odstavení, obnova a ukládání úspěchů. | [SB05 · Sestavování dávek a samostatné offline úlohy](../subbundles/05-batching/README.md) |
| R06 | Čtení při OFF, porucha Observe, neplatná revize, změna účinnosti při čekání, publikace a audit. | [SB06 · Platnost politiky a audit na hranici předání](../subbundles/06-policy/README.md) |
| R07 | Nedostatek důkazů, vlastní prahy, prázdný vektor, protokoly a rozdílná interpretace v simulaci. | [SB07 · Jediný význam výsledku metody a Decision](../subbundles/07-detectors/README.md) |
| R08 | Rozdílná pole Decision, manager, Workbench, API a souběžná kontrola stejné zprávy. | [SB08 · Vstupy, sestavený obsah a jedinečnost chatu](../subbundles/08-ingress/README.md) |
| R09 | Přepis po částech, změna konceptu, nezařazené přílohy, oprávnění k médiím, STT, TTS a relay. | [SB09 · Hlas, média a přílohy](../subbundles/09-voice-media/README.md) |
| R10 | Bariéra Managed, sériová lokální dávka, upload a založení úlohy, storno, rezervace a obnova. | [SB10 · Galerie, účtování a obnova](../subbundles/10-experiments/README.md) |
| R11 | Pilot 391/491, nedostatečné vzorky, propustnost bez rozlišení odmítnutí a chybějící zátěžová měření. | [SB11 · Ověření kvality a kapacity](../subbundles/11-qualification/README.md) |
| R12 | Změna významu uložených dat, stará publikace, neznámé účinky po restartu, návrat a provozní rozhodnutí. | [SB12 · Přechod instalací a závěrečná revize](../subbundles/12-rollout/README.md) |

Další kontrola před návrhem odhalila i kolizi pozdního dokončení s novým pokusem pod stejnou korelací, odlišnou autorizaci streamu, změnu bias při prázdném vzorku a rozdíly hlasových konceptů mezi čtyřmi hosty. Jde o čtení implementace. Reprodukovatelné negativní případy patří do SB01, SB02, SB07 a SB09.
