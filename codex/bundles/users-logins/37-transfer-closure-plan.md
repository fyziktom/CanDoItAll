# Od lokální práce k provozu v týmu

Rozsah z 18. prosince 2026 navazuje na [výsledky](36-transfer-results.md). Plán vychází z požadavků uživatele a po kontrole kódu rozlišuje oprávnění k projektu, přístup do CRM a rozhodnutí o archivovaných datech.

| Krok | Příběh a ověření v UI | Zamítnutí a kontrola po změně |
|---|---|---|
| 1 | Autor připraví projekt s úkoly, dokumentem a řešitelem. Kontrolující výslovně zvolí kopii dokumentů a cílové osoby. | Bez souhlasu nebo bez odpovídajícího aktivního člověka akci nepovolit. Odmítnout nepodporované soubory, neplatné alokace, přeskočení kontroly i změnu kandidátů. |
| 2 | Znovu otevřít cílový projekt. Porovnat obsah, úložiště, nová ID a návaznosti, cenu a přístup. | Žádné automatické členství, nepřepsat originál. Zkusit dvě karty pro stejnou pozvánku, dvě samostatně schválené pozvánky se stejnými požadavky a změnu ceny před zápisem. |
| 3 | Po přijetí workflow otevřít cílovou verzi a spustit ji. Ověřit výstup a historii. | Udržet oddělený původní firemní záznam a testovací kopii. |
| 4 | Zkontrolovat historii procesu s placeným opakováním. Ověřit cenu pokusů i součet. | Rozlišit další pokus od dalšího kroku a chybějící cenu od nuly. |
| 5 | Ověřit schválení pro celý běh. Po první akci odebrat oprávnění, sledovat druhou akci a stav dat. | Jednorázový souhlas musí skončit, dlouhodobější souhlas nesmí obejít nové restrikce. |
| 6 | Připravit praktickou zkoušku dvou instalací, kontrolu konfigurace a společný návod pro agenty. | Reprodukce z čistých vstupů bez klíčů, zkouška chybné role a chybného přiřazení. |
| 7 | Sestavit a otestovat knihovny na development, ověřit spotřebitele a audit. | Neměnit main ani veřejné verze, ověřit statickou bránu a zaznamenat nedokončené scénáře. |

Revize doplnila oddělené skenování souborů, rozlišení fyzického uložení a databázové transakce, evidenci neznámého výsledku a kontrolu životnosti projektu. Výchozí zkouška souborů používá samostatné databáze s testovacím skenerem. Trvalé profily slouží k ověření nastavení a obsluhy, nikdy k resetu.

## Revize po kontrole spuštění serveru

Při kontrole návodu vyšlo najevo, že sdílený host sám neregistruje rozhraní poskytovatele. Ověřit na skutečném hostu výchozí nepřístupnost a samostatné zapnutí, anonymní přístup, přístup pouze do katalogu, spuštění s oprávněním, ověření kontextu projektu a izolaci ostatních rozhraní. Práva na předávání balíčků nesmějí sama umožnit používání placeného modelu. Ověřit i stejné adresy po vypnutí. U dvou čerstvých cvičných firem v CRM ověřit záznam hovoru, změnu po zobrazení náhledu, nové sloučení, zachování historie a nepřístupnost omezenému autorovi.
