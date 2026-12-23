# SB01 · Pozorovatelné předání

- Invariant ID: T01
- Source raw note: N02, N07 a N09 v zadání
- Expected behavior: Přípustná A a C postupují samostatně před B. Ovladač obdrží jen oprávněné položky. Stopa rozliší jednotlivé a společné přenosy.
- Disallowed shallow implementation: Součet hotových volání, bez kontroly těl a párování.
- Failing-first test: TransportTraceDetectsExtraSend s chybějícím, cizím, duplicitním a pozdním záznamem.
- Passing test: ReadyItemsReachOnePhysicalBatchBeforeSlowInspection a skutečné přenosy Decision.
- Changed source files: Pouze testy. Výchozí runtime zůstává pro referenční měření beze změny.
- Production assertions: Zachytit volání ovladače a HTTP handleru, oddělit sondu od modelu a vyhodnotit ceny.
- Red-team negative case: Duplicitní přenos, záměna korelace, opožděné dokončení po zrušení.
- Downstream dependency check: SB02 musí dostat důkaz stávajícího chování na spor o vlastnictví pokusu a streamu.
