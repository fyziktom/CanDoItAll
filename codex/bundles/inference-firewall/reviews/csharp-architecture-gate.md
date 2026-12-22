# Architektonická kontrola před vývojem

**Po závěrečné revizi plánu.** Přidat přímé důkazy M01–M08, inventář příjemců výsledků a [bezpečnostní podmínky](../../../../docs/architecture/decision-models-prompt-firewall/22-security-review.md). Přezkoumat rozhodnutí před prvním vydáním a pořadí vůči historii, protokolu nástrojů a přehrání. Vyžadovat D08 před spuštěním více hostů a tři bilance [práce, ceny a účinků](../plan/01-phase-plan.md) před uzavřením.

**Rozhodnutí pro návrh.** Lze zadat SB01. Každý další krok vyžaduje předchozí důkaz. Souhlas s návrhem nenahrazuje uzavření změny C#.

| Kontrolní otázka | Podklad a závěr pro přípravu | Budoucí důkaz |
|---|---|---|
| Je známý původ problémů? | [Výchozí stav](../architecture/00-csharp-current-state-inventory.md) spojuje hotspoty, deklarace a části tříd. Grafy jsou dílčí. | Zopakovat na aktuálním sestavení, prokázat cesty runtime a rozsah změny. |
| Zůstane jediný vlastník? | [Rozdělení](../architecture/01-csharp-boundary-map.md) určuje i odstraněné větve. | Ověřit staré symboly, konstrukce mimo DI a všechny cesty volání. |
| Udrží se směr závislostí? | [Mapa](../architecture/02-csharp-dependency-direction.md) zachovává moduly a oddělení složení. | Překlad, kontrola referencí, cyklů, registrací a reálného použití po změně. |
| Stačí jednodušší řešení? | [Rozhodnutí](../architecture/03-csharp-pattern-selection-records.md) dávají přednost čistým funkcím, vlastníkovi životnosti a explicitním stavům. | Rozšířit testovací ovladač a metodu bez další větve původního typu. |
| Lze vyvrátit falešně zelený výsledek? | [Testy](../architecture/04-csharp-testability-plan.md) oddělují stav, živou kompozici a transport. | Negativní důkaz navíc k pozitivnímu, viditelný koncový účinek a žádný osiřelý stav. |

Při návratu stejné logiky jiným názvem, nové vrstvě bez vlastního rozhodnutí, skryté závislosti, růstu staré třídy bez odebrání povinnosti nebo neprokázaném úplném průchodu vrátit návrh dotčené etapy. Pro implementaci zbývají všechny [kontrolní body](../plan/architecture-checkpoints.md).
