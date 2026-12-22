# Rozklad zadání

| Poznámka | Záměr | Rozsah |
|---|---|---|
| N01 | Důvěryhodný backend pro Decision, hlas a další vstupy | Hodnotit výsledný vstup, jeho vlastníka, oprávnění a každý účinek. |
| N02 | Zachovat účinné dávky před kontrolou i po ní | Původní skupina neváže následnou. Odeslání vyžaduje kompatibilitu a podporu cíle. |
| N03 | Při vypnutí nebrzdit aplikaci | Lokálně potvrzený stav v okamžiku předání, nulové dodatečné I/O na zprávu. |
| N04 | Lokální běh a sdílené špičky | Měřit jednotlivé požadavky, souběh, izolaci a zotavení. |
| N05 | Nejdřív opravit příčiny | Zrušit soupeřící mechanismy. Nedeklarovat připravenost na základě jediné zelené vrstvy. |
| N06 | Hodnocení a podklady bez implementace | Připravit postup a kritéria, žádné zdrojové změny, spuštění živých modelů ani nové testy v tomto kroku. |
| N07 | Odpojení, storno, restart a stabilita | Zachovat vlastníka do fyzického konce a samostatně dořešit účinky po pádu. |
| N08 | Izolace a dlouhodobá údržba | Oddělit malé funkce a měření. Odstranit převzatou logiku a ověřit trasu z obou stran. |
| N09 | Audit spotřeby a ceny | Propojit přenos, účet, rezervaci, účtenku, opravu a projekci včetně nejistoty po odpojení. |
| N10 | Záchyt a zpracování výsledku | Odlišit výsledek metody, rozhodnutí, následný účinek a vydání odpovědi. Volitelnou obsahovou kontrolu výstupu zapnout jen výslovně. |
| N11 | Bezpečnost v celém průchodu | Znovu ověřovat autoritu, cíl a vystavení dat včetně přehrání, obnovy, exportu a použití nástroji. |

Příklad 100 ms určuje rozptyl příchodů. Optimální čekací okno a kapacita stroje jsou výstupem kvalifikace.
