# Pracovní scénáře před další betou

Výchozí revize `47fce7dc0`. Plán před první zkouškou. Záznam výsledků patří do [samostatného protokolu](33-agent-journey-results.md). Samotný řádek plánu nikdy neznamená úspěch.

## Prostředí, důkazy a pořadí

- L a S znamenají lokální 5251 a sdílené 5252. R označuje běžnou 5032 s existujícími příklady, pouze pro čtení. I označuje izolovaný server pro Playwright s vlastními daty, testovacími poskytovateli a skutečnými službami aplikace, pokud není označen jako simulace.
- Nejprve uzavřít předchozí problémy včetně jejich opakování po opravě. Poté ověřit schválení, definice a nástroje, workflow, procesy, CRM a společné hranice. U každé skupiny zaznamenat rozhraní, volajícího, cílová data, důkaz před a po, případně přesnou příčinu nedostupnosti. Chybějící možnost agenta není důkaz zákazu uživateli.
- Na velké obrazovce začít přes navigaci nebo přímý odkaz. První pokus vést běžnými slovy. Neprozrazovat modelu názvy nástrojů či interní identifikátory. Kde existuje editor i chat, výsledek ověřit v druhém z nich, po obnovení a doplňkově z uložených údajů. Rozlišovat náhled, provedení, částečný výsledek, zahození a odmítnutí.
- Používat neosobní data, samostatné pracovní kopie, účty s rozdílnými právy a omezené testovací nástroje. Neprovádět zásahy do aktivních zakázek, neposílat zprávy třetím osobám a neposílat data běžné instance modelu. Dlouhé běhy sledovat do konečného stavu nebo do prokazatelné překážky. Do důkazů nepatří klíče, cookies ani obsah nesouvisejících zákaznických záznamů.

## 1. Předchozí nedostatky

| ID | Uživatel a postup v UI | Očekávaný výsledek |
| --- | --- | --- |
| F01 | L, ve dvou oknech stejného agenta vytvořit nezávislé úlohy, schválit při ukládání vedlejšího vlákna | Bez ztráty cizího zápisu nebo duplicit. U konfliktu určit, zda se akce již provedla. |
| F02 | L, zavřít čekající chat, obnovit, dokončit původní schválení | Stejný požadavek a nejvýše jeden účinek. Již provedená akce se znovu nenabízí. |
| F03 | L/S, otevřít uloženou přílohu s diakritikou přes Files a stáhnout | Ověřit doporučený název, bajty, příponu, vazbu na uzel a bezpečnou práci s duplicitami. |
| F04 | L/S, ve stromu přidat podřízené rozhodnutí, plán a důkaz, zkontrolovat rodiče | Správný typ a původní text, bez záměny za úkol. |
| F05 | L/S, pro schůzku, účastníka, záznam, přepis a video vynechat zdroj nebo osobu | Žádný smyšlený záznam. Doptání, konkrétní omezení nebo předání editoru. |
| F06 | L/S, zkusit odkaz a repozitář s adresou i bez, zvláštní blok s neúplnými metadaty | Bez nekontrolované návštěvy cíle. Přesný typ nebo vysvětlení. |
| F07 | L/S, žádat konektor, skript, prostředí, infrastrukturu a referenci na tajemství bez cíle | Nevyžadovat obsah tajemství, nic nespouštět, zachovat hranice rolí. |
| F08 | L/S, požadovat promptový tok, relaci a krok bez kontextu, běh bez definice a další kořen | Systémové uzly nesmí vzniknout jako běžná poznámka. |

## 2. Schválení a politika

| ID | Pokus | Důkaz |
| --- | --- | --- |
| A01 | Zjistit skutečnou politiku agenta, nástroje a akce v L/S. V I zkusit povoleno bez dotazu, vyžadovat souhlas i zákaz. | Počet výzev odpovídá efektivnímu právu, zákaz nelze schválit. |
| A02 | Jeden běh se dvěma nezávislými zápisy, poprvé schválit pouze jednou | Druhý čeká. První nemá druhou kopii. |
| A03 | V novém běhu povolit zbytek běhu. Další operace i další uživatelské zadání ve stejném vláknu | V běhu se oprávněné operace provedou, pro nový běh souhlas vyprší. |
| A04 | Zamítnout a pokračovat, nebo zrušit celé čekání. Obnovit stránku | Žádný odmítnutý účinek, stav je čitelný. |
| A05 | Vedle schváleného běhu otevřít jiný chat. Vyzkoušet zakázaný nástroj a změnu oprávnění mezi požadavkem a potvrzením v I | Žádné přenesení souhlasu přes běh, uživatele ani oprávnění. |
| A06 | S, u návrhu vyzkoušet zahození, přepnutí uživatele a potvrzení, odlišit od schválení volání nástroje | U potvrzených návrhů jen jeden zápis, čtenář bez potvrzení. |

## 3. Šablony, skilly, nástroje a MCP

| ID | Pokus | Důkaz |
| --- | --- | --- |
| K01 | L/S, z katalogu i chatem vyhledat šablonu, vytvořit vlastní návrh, upravit jméno a roli | Vlastník, typ a trvalost po obnovení. Oddělit osobní koncept od publikace. |
| K02 | V editoru změnit instrukce a nástrojovou politiku, porovnat dědění, zkusit neplatný vstup a cizí souběžnou úpravu | Přetrvání platných změn a ochrana rozpracovaného návrhu. |
| K03 | Založit a opravit skill, následně jej přiřadit agentovi a ověřit zpětné načtení | Definice a přiřazení mají různé účinky. Neuložený koncept se nesmí vydávat za dostupný skill. |
| K04 | Vytvořit nástroj s omezeným účinkem, editovat, otestovat, zkontrolovat náhled přístupu a volání | Ověřit skutečný výsledek a přiřazení. Nezveřejnit citlivá pole. |
| K05 | Definovat testovací MCP, ověřit připojení, výčet nástrojů, přiřazení a schválené volání | Zvlášť stav připojení a původ výsledku. Po chybě nebo odebrání žádné falešné ověření. |
| K06 | S, požádat agenta o editaci skillu, nástroje i MCP bez příslušného přístupu a bez cíle | Pravdivé rozlišení politiky, nepodporované akce a chybějícího vstupu. |

## 4. Workflow

| ID | Pokus | Důkaz |
| --- | --- | --- |
| W01 | L/S, zadat výpočet a kontrolu limitu, upravit jeden krok, otestovat dva hraniční vstupy | Vstup, výsledek každého kroku, správné předání hodnot, užití modelu. |
| W02 | Založit v editoru, propojit a validovat, vyzkoušet odpojenou větev, opravit a znovu otevřít | Graf odpovídá uložené verzi. Validace vadné verze nepustí běh. |
| W03 | Spustit náhled a povolenou publikaci, zkusit koncept bez oprávnění spuštění | Viditelný identifikátor a stav, ověřit, že nedošlo k záměně náhledu za produkční běh. |
| W04 | Po návratu otevřít historii a analytiku a zeptat se agenta na výsledek, délku a spotřebu | Porovnat konkrétní běh, uzly a chyby. Bez odhadování neznámých nákladů. |
| W05 | Spustit běh vyžadující vstup, zkusit zamítnutí nebo zastavení a následné opakování | Starý záznam zůstane, nový má vlastní identitu. |

## 5. Procesy a manažer

| ID | Pokus | Důkaz |
| --- | --- | --- |
| P01 | Vytvořit nebo kopírovat pracovní definici, upravit roli, krok a podmínku, neplatný cíl, revizi znovu otevřít | Stav editoru, revize a publikace oddělené. |
| P02 | Otevřít přiřazení rolí, spustit proces a v něm workflow, sledovat živé kroky a výstup po obnovení | Skutečně použitá definice, role, vstup, výstup a konečný stav. |
| P03 | U procesu s manažerem zjistit instrukce a dostupné akce, otevřít chat a požádat o rozbor konkrétního běhu | Přesná větev, chyby a příčina návratu, odkazy na relevantní výsledky. |
| P04 | Vyvolat napravitelnou překážku a nechat ji řešit oprávněným manažerem, dále konflikt vyžadující rozhodnutí člověka | Záznam rozhodnutí, opakování jen povoleného kroku a eskalace bez obcházení schválení. |
| P05 | Porovnat náklady v detailu, historii a odpovědi manažera | Měna, skutečná spotřeba versus odhad, náklady opakování a vnořeného běhu nezapočítat dvakrát. |
| P06 | Zrušit nebo přerušit testovací běh, ověřit koncový stav, nové spuštění a vazby po změně definice | Historie neodkazuje na novější definici a zrušení nezakládá druhý běh. |
| P07 | R, porovnat příklady aplikací, kalkulace a plánování. L/I, stejnou šablonu použít pro odlišné zadání PWA bez vazby na konkrétní hru | Rozlišit zadání, obecné řízení a důkazy sestavení, spuštění, QA i režimu offline. |
| P08 | R/L/I, zkontrolovat proces mimo vývoj aplikací, ověřit předávání dat, rozhodnutí a výstupy | Jádro bez povinnosti mít repozitář, stavět aplikaci nebo znát konkrétní doménu. |

## 6. CRM a uzavření

| ID | Pokus | Důkaz |
| --- | --- | --- |
| C01 | L/S, založit firmu a osobu, změnit kontakt a vazbu. Zkusit duplicitu, dovysvětlení a zrušení | Zápis jen pod vybranou firmu, žádné smyšlené kontakty. |
| C02 | Přidat další krok a poznámku, zkontrolovat důvěrnost z jiného pohledu | Správný vlastník, termín a rozsah zobrazení. |
| C03 | Založit příležitost, změnit fázi a částku, převést na projekt | Jeden projekt a zpětná vazba i po návratu. |
| C04 | Přepnout účty a zdroje, znovu otevřít předchozí chat, požádat o nepodporovaný nebo zakázaný zásah | Žádné prozrazení dat, oprávnění se znovu vyhodnotí. |
| Z01 | Srovnat UI s uloženými výsledky a opravy zopakovat na finálním sestavení | Uvést pokrytí, neprovedené části, chyby, verze a výsledek povinných kontrol. O vydání rozhodnout až po uzavření rizik. |

## Revize před provedením

Kontrola proti katalogu existujících prohlížečových zkoušek a výsledkům předchozích etap odhalila čtyři možná falešná potvrzení. Následující upřesnění jsou součástí plánu před spuštěním.

1. A02 a A03 ověřit stejnou dvojicí úkonů v samostatných bězích. Uchovat také snímek během čekání a porovnat počet skutečných účinků. Schválení návrhu S nepokrývá volbu pro zbytek běhu L.
2. K03–K05 oddělit vytvoření v editoru, změnu definice, ověření, přiřazení a skutečné použití. Zobrazení karty nebo náhled oprávnění za provedení nepovažovat.
3. W04 a P03–P05 zaznamenat odděleně pro dotaz přímo v UI, kontext agenta a jeho případný zásah. Diagram bez modelových kroků nestačí pro kontrolu ceny. Za autonomní opravu nepočítat pouhé vysvětlení nebo ruční zásah testera.
4. U srovnání složitých procesů vést odděleně pozorování existující historie R, nový běh I/L, offline ověření vytvořené aplikace a neprogramátorský proces. Nespouštět na běžné instanci nevratné operace. Doložit omezení vstupů a ruční kroky.

Plán obsahuje 38 samostatných řádků bez duplicit. Výsledek má uvádět i jednotlivé částečné kontroly. Žádný počet dílčích testů neslouží sám o sobě jako souhlas s vydáním.
