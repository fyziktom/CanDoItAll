# Dohledatelnost a přehledy pro správce

[Plán](README.md) · [Testování](06-delivery.md)

Tato kapitola rozšiřuje požadavky. Popis cílového stavu zahrnuje i pozdější etapy. Dokončené scénáře jsou vymezené v záznamech ověření.

## Od podezřelé změny k rozhodnutí

| Scénář | Co správce potřebuje | Ověřitelná podmínka |
|---|---|---|
| A01 | U konkrétního promptu zjistím, kdo a kdy upravil koncept, vydal verzi, importoval, archivoval či obnovil položku. | Osvědčená identita pochází z hostitele, klient nemůže autora podvrhnout. U účtu je dostupné stabilní ID i po přejmenování. U strojového přístupu evidujeme identitu pověření. |
| A02 | Rozliším změnu znění, změnu metadat a nové vydání stejného textu. | Vidím druh operace, čas UTC, identifikátor položky, verzi a otisky obsahu. Chyba zápisu auditu zruší změnu. Vrácená transakce ani odmítnutá souběžná změna nevytvoří falešný záznam úspěchu. |
| A03 | Mohu prověřit i změnu hodnoticího klíče. | Historie soukromé sady se řídí vlastnictvím sady. Otisk pokrývá pořadí, zadání, režimy a odpovědi. V přehledu jiného účtu se neobjeví ani název sady. |
| A04 | Při incidentu dohledám, která změna skutečně ovlivnila provoz. | P8 připne ID a otisk konkrétního vydání otázky, prahy, cílový model, verzi pravidla a rozsah. Aktivace nové verze a návrat na původní jsou samostatné auditované akce. |
| A05 | Správce odhalí oslabení pravidla před jeho aktivací. | Zobrazit rozdíl proti aktivnímu vydání, výsledky na stejné kontrolní sadě, změny chyb a přenosu dat. Pro citlivé rozsahy umožnit povinné nezávislé schválení. |

Každý zápis má jednoho odpovědného aktéra. Import z workflow nese identitu volajícího, pokud ji má hostitel k dispozici. Interní operace bez lidské relace, prvotní naplnění a otevřený provoz mají odlišné označení. Přihlašovací údaj se do protokolu neukládá. Starší změny před zavedením auditu nelze zpětně bezpečně připsat konkrétnímu člověku.

Audit patří do transakce vlastníka záznamu, včetně operací připravených v transakci jiného modulu. Projekce vyhledávání a proud aktivit mohou selhat po potvrzení. Pro incident proto nejsou autoritativní. Čtení auditu je stránkované, oddělené od běžných prohlížečů promptů. Otisk textu pomáhá ověřit známé znění, neumožní obnovit přepsaný koncept. Přístup k otiskům je citlivý i u krátkých předvídatelných textů.

Protokol zachycuje úspěšné aplikační zápisy od nasazení migrace. Správce databáze může změnit stejnou databázi včetně protokolu. Pro vyšší záruku v P8 odesílat kopii do odděleného úložiště s omezeným zápisem, monitorovat mezery a ověřit obnovu. Odmítnuté pokusy sledovat v bezpečnostní telemetrii bez textu dotazů. Dobu uchování stanovit před aktivací podle politiky provozovatele.

## G11 – od celku k jednotlivým promptům

1. Výchozí pracovní seznam zůstane použitelný pro běžnou editaci. Na vyžádání otevřít přehled celé knihovny s velikostí, počtem konceptů, vydaných a archivovaných položek. Zřetelně označit rozsah jmenovatele a čas načtení.
2. Správce vybírá fázi, zdrojovou skupinu nebo štítek, může hledat v názvech skupin a řadit podle velikosti nebo podílu rozpracovaných změn. U štítků připomenout, že jedna položka může patřit do několika skupin. Nezařazené položky potřebují vlastní cestu.
3. Kliknutí na skupinu otevře omezený seznam se zachovaným významem filtru. Odtud má být dostupný detail, konkrétní vydání a časová osa. Před hromadnou akcí zobrazit počet dotčených položek a změny od původního výběru.
4. Souhrny počítat na serveru bez přenosu těl promptů. Velké skupiny stránkovat, nevyvolávat dotaz na každou položku, rušit zastaralé dotazy. Ověřit 1 000 i 10 000 položek s překryvem štítků a nepravidelnou distribucí.

## E09 – průvodce a přehled výsledků

| Krok | Co ukázat | Čemu zabránit |
|---|---|---|
| 1. Zdroj | Název a vydání, počet vstupů, zdroj, dostupnost odpovědí a příloh. | Záměna rozpracovaného konceptu za vydaný vzorek. |
| 2. Výběr | Srovnatelné vodorovné sloupce pro celý vstup a vybraný test. Vedle procent uvést počty. Ukázat chybějící třídy, duplicity a případy bez klíče. | Záměna počtu alternativ za počet případů. Podmnožina není nezávislý ověřovací korpus. |
| 3. Metoda | Při ručním hodnocení vysvětlit formát dodaných odpovědí. V P3 přidat kandidáty, počet volání, režim dávek, odhad ceny a přenos mimo instanci. | Neúmyslné zpoplatnění či odeslání klíčů. |
| 4. Kontrola | Ukázat přesný počet plánovaných případů, rozsah, zdroj odpovědí a případné mezery. Výslovně potvrdit spuštění. | Tichá změna verze či výběru mezi náhledem a během. |
| 5. Výsledek | Plánováno, doručeno, hodnoceno, bez klíče, chybí, zakázáno. Skóre s jmenovatelem, rozdělení výsledků, přechod na konkrétní případ. | Chybějící výsledek nesmí vypadat jako správná odpověď ani jako naměřená nula. |

Po zavedení trvalých běhů v P3 přidat přepnutí mezi přehledem, chybami a náklady. Při porovnání A/B zobrazit jen odpovídající případy stejného vydání a samostatně rozdíl v pokrytí. V matici záměn musí být zřejmé, která osa je očekávání a která výsledek. Pro firewall rozlišit propuštěné útoky a nesprávně odmítnuté běžné dotazy. Kliknutí na buňku otevře právě tyto případy. Při nízkém počtu případů ukázat velikost vzorku, nevyhlašovat vítěze jen podle průměru.

V P2–P3 přidat oddíly trénink, kalibrace a nezávislý test, porovnat jazyk, třídu, zdroj a rodinu případu. Kontrolovat průnik rodin napříč oddíly včetně překladu a parafrází. Při shodě test nezahrnout do podkladu pro produkční rozhodnutí. Barva musí být vždy doplněna názvem, číslem a ovládáním z klávesnice. Při úzkém okně skládat přehledy pod sebe.
