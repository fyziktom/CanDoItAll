# Plovoucí agenti po schválení změny

Ověření z 17. 12. 2026 navazuje na [mapu 42 scénářů](29-agent-actions.md) a sestavení `6c8a4794f` na větvi `development`. Níže jsou konkrétní výsledky pro dříve otevřené části S04, S07–08, A03–05, W05 a P03. Čísla v závorkách odpovídají snímkům z tohoto průchodu. Pro zkoušky používáme vyhrazené příklady. V referenční instanci 5032 se nic nemění.

## Jak rozpoznat důvod odmítnutí

| Kde rozhodnutí vzniklo | Příklad a náprava | Ověření |
| --- | --- | --- |
| Účet | Autor nemá právo spravovat šablony. Vyžádá si změnu práv od vedoucího nebo správce. | Autor, .NET Application Developer (35) |
| Přidělený agent | Tentýž autor má ve Společné zakázce právo měnit harmonogram. Přidělený vývojář nesmí měnit úkoly. Pomůže agent s oprávněním k úkolům. | Požadavek přidat dvouhodinovou předávku, bez nabídky zápisu (34) |
| Zaměření agenta | Vedoucí smí zakládat šablony, ale Delivery Manager nemá schopnost je zakládat. HR Agent má. Oprávnění upravovat proces je samostatné. | Stejný účet, dva agenti (30, 32, 33) |
| Stav dat | Rodič nesmí být vlastním potomkem. Pro přesun zvolte uzel mimo větev. Opakovaný přesun pod stejného rodiče nemění data. | Přesun milníku a větve, dva pokusy o cyklus, stejný rodič (05–06, 24, 44) |
| Pravidla editoru | Nový název kroku nesmí kolidovat s jiným krokem. Nejednoznačné názvy se řeší výběrem přesného názvu v editoru. | Řízený model, skutečný server a prohlížeč, P30 |
| Rozsah sdíleného chatu | Kopírování mezi projekty, složité větvení a publikace vyžadují práci v příslušném editoru. Změna práv sama tyto akce nezpřístupní. | Živý dotaz na kopii do Atlasu a publikaci workflow (44, 48) |

## Struktura a Gantt

Sdílený [kontrolní plán Smlouvy](https://localhost:5252/projects/f5b7397f-5113-436e-ba0d-aef5f13d49b3/structure?tab=gantt) na 5252 byl otevřený pod účtem vedoucího. Dotazy z plovoucího okna Delivery Managera šly přes OpenAI. Uvedené časy jsou UTC.

| ID | Požadavek | Kontrola výsledku |
| --- | --- | --- |
| S30 | Založit fázi Smluvní dokumentace. Přesunout pod ni fázi Podpisy a předání a přiřadit k ní existující milník Smlouvy podepsány. | Zápis nastal až po potvrzení každého kroku (02, 03, 05). |
| S31 | Vrátit větev Podpisy a předání do kořene projektu. | Návrh ukázal i milník. Milník zůstal pod svou fází. Smluvní dokumentace zůstala samostatná (06, 09). |
| S32 | Nastavit fázi prioritu 2 a stav Review. | Náhled zahrnul přechod z Draft a z 0 % na 78 %. Znovu načtená data souhlasila (07–09, 44). |
| S33 | Založit plán Ověření před podpisem a samostatný zápis Zápis z kontroly. Přesunout zápis pod plán. | Uložily se typy TestPlan a TestEvidence. Nové vlákno správně přiřadilo zápis k plánu a přečetlo jeho poznámku (20–22, 44). |
| S34 | Přesunout plán pod vlastní zápis nebo fázi pod její milník. | Oba pokusy skončily vysvětlením cyklu. První obecnou hlášku z dřívější zkoušky nahradil přesný důvod (24, 44). |
| S35 | Připojit milník znovu ke stejné fázi nebo zkopírovat větev do Atlasu. | První požadavek vrátil vysvětlení, že rodič už je nastavený. Pro kopii odkázal agent na editor. Ani jednou nevznikl návrh k potvrzení (44). |
| G30 | Zvýšit prioritu úkolu Příprava smluv z 0 na 3 a nastavit Active. | Při změně stavu se dřívějších ručních 50 % nahradilo 62 % podle společného výpočtu editoru. Tuto změnu musí uživatel vidět před potvrzením (25, 26). |
| G31 | V novém okně ověřit, zda plán po změně stavu stále trvá stejně dlouho. | Tři úkoly a dvě vazby od 18. 12. v 10.00 do 19. 12. v 05.00. Agent správně spočítal 19 hodin a rozlišil trvání od pracnosti (01, 44, 45). |
| G32 | Na [osobním Orionu](http://127.0.0.1:5251/projects/21568ae6-29c5-4b92-bd5e-a04fcb5b78f1/structure?tab=gantt) otevřít agenta z Ganttu. | Při zkoušce pomocí Playwright MCP zůstal výběr agentů otevřený. Delivery Manager přečetl závislost, začátek 18. 12. ve 12.00, konec 19. 12. ve 04.00 i 16 hodin celkem (40–42). |

Přesun je omezený na jednu viditelnou větev ve stejném projektu. Změny úkolů používají Gantt a vlastní kontroly práv. Skrytý, systémově spravovaný či nepodporovaný potomek zablokuje celý přesun. Do textového kontextu vstupuje nejvýše 60 dostupných uzlů. Přesun vyžaduje kontrolu stavu grafu při zápisu. Nový návrh je nutný, pokud se mezitím graf změnil.

## CRM, šablony, workflow a procesy

| ID | Požadavek | Kontrola výsledku |
| --- | --- | --- |
| A30 | Jako vedoucí pověřit HR agenta založením osoby Klára Testovací Orion. | Po potvrzení vznikl v CRM koncept typu Person (14). |
| A31 | Propojit osobu se Smlouvy Orion DEMO jako externí kontakt. Zopakovat totožný pokyn. | Uložila se jediná vazba bez změny hlavní organizace. Opakovaná žádost další vazbu nevytvořila (15, 16). Vyžadují se přesná, jednoznačná jména dostupných necitlivých a nearchivovaných záznamů. |
| A32 | Vytvořit návrh šablony Kontrolor nabídek Orion a opakovat název. | Kontrola uloženého katalogu potvrdila jeden Draft bez modelu, poskytovatele, nástrojů, tajných údajů, plánování, sdílení a přístupu přes API. Druhé založení se odmítlo (30, 31). |
| W30 | Požádat agenta Workflow Curator, aby navrhl tři samostatné textové kroky pro kontrolu rozpočtu. V dalším tahu zadat vzorek. | Po potvrzení zpracoval první krok vstup, druhý výpočet a třetí české doporučení. Při limitu 3 000 Kč a položkách 1 670 a 450 Kč vrátil 2 120 Kč a rezervu 880 Kč (10, 11). |
| W31 | Zkontrolovat stažený archiv Revize-rozpoctu.zip. | Kontrolní součet a velikost workflow.json souhlasí s manifestem. Graf obsahuje Start, tři výpočetní uzly a End. Čtyři přímé hrany jsou v pořadí. Všechny tři vazby komponent jsou přenosné, bez konkrétního poskytovatele. |
| W32 | V jedné zprávě navrhnout i vyzkoušet dvoukrokové workflow Kontrola limitu. | Potvrzení avizovalo dvě volání modelu. Z položek 170 Kč a 340 Kč vrátil první krok cenu 510 Kč. Druhý správně oznámil překročení limitu 480 Kč o 30 Kč (47). |
| W33 | Požadovat větvení, lidské schválení i publikaci stejného návrhu. | Chat vysvětlil omezení a odkázal na editor. Publikace se nenabídla (48). |
| W34 | Po novém spuštění aplikace načíst historii obou agentů. | Historie zachovala výsledky všech tří kroků i odmítnutí duplicitní šablony. U vyřízených zpráv se znovu nenabídilo potvrzení (11, 31). |
| P30 | V procesu Intake authorization přejmenovat krok Intake na už obsazený název Complete intake. | Editor byl přístupný. Server odmítl duplicitní jméno bez nabídky potvrzení. |
| P31 | Přejmenovat Complete intake na CheckStepTitle ve stejném procesu. | Před schválením zůstalo původní jméno. Po potvrzení se celá znovu načtená definice shodovala s původní po záměně jediného názvu. Identifikátor publikace zůstal stejný. |
| P32 | Jako vedoucí vyzkoušet tentýž požadavek v procesu Blazor app delivery s různými agenty. | Delivery Manager neměl oprávnění agenta. HR Staffing Manager požádal u neexistujícího kroku Návrh o kontrolu názvu v editoru (33, 49). |
| P33 | Přejmenovat Resolve Blazor delivery contract na Ověření zadání aplikace Blazor z katalogu a z plátna. | Oba návrhy uváděly dopad na koncept celého pracovního prostoru. Po zahození a opětovném načtení zůstal původní krok v grafu se 44 uzly a 45 vazbami (50, 51, 53, 54). |

Zkouška textového workflow používá jeden až pět po sobě jdoucích modelových volání. Každý další krok obdrží předchozí odpověď. Před odesláním a po převzetí výsledku se kontroluje přístup. Ve vlákně zůstává návrh k revizi. Import do katalogu má vlastní schválení a volbu modelů. Při úpravách procesů se kontroluje přímé oprávnění ke konkrétní definici, přístup agenta a původní verze návrhu.

### Proč proces potřeboval samostatnou změnu názvu

Během zkoušek odmítl editor uložit celý krok s chybějícím rozsahem operací. Doplnění rozsahu v testovací definici způsobilo, že obě cesty ke spuštění zmizely. Sdílený běh je omezený na kroky s jedním přiřazeným workflow bez vlastních operací a rozsahu. Proto se při přejmenování pořídí kopie téže verze obsahu, ověří se identita kroku, jeho původní název a jedinečnost nového názvu. Změní se pouze název v konceptu. Původní pravidla pro spuštění a validaci úplné konfigurace zůstala zachovaná.

Při prvním otevření chatu z plátna během souběžného testování uplynul dvacetisekundový limit testu. Při opakování byl chat připravený za 4,4 s. Příčinu prvního zdržení se nepodařilo určit.

## Co zbývá

- Struktura projektu stále vyžaduje editor pro přenos mezi projekty, kopírování, mazání, změny zdrojů, vlastníků, cen a připojení workflow či procesu jako uzlu.
- V CRM nejsou přes chat pokryté úpravy citlivých údajů, slučování duplicit ani pracovní smlouvy. Šablona čeká na ruční kontrolu, výběr modelu, publikaci a případné přidělení.
- Větvení, smyčky, schvalování a publikace přes chat zůstávají otevřené. U procesů zbývá tvorba celé definice, správa rolí a obnova konkrétních kroků.

## Ověření sestavení

- Snímky zachycují průběh úprav včetně živých volání OpenAI z obou instancí. Na konečném sestavení jsme zopakovali čtení plánu a stavů, odmítnutí cyklu a kopie, historii, dvoukrokovou zkoušku s překročením limitu a návrh přejmenování procesu. Živý proces zůstal bez zásahu.
- Tři testy Playwright prošly na serveru s izolovaným PostgreSQL 18. Kontrolují přístup k vybranému projektu, otevření plátna a spuštění přiřazené publikace procesu i oddělení soukromého návrhu workflow od firemní šablony. V P30 a P31 jsou odpovědi modelu řízené, přihlášení, kontrola oprávnění a uložení přes prohlížeč jsou skutečné.
- Prošlo 269 vybraných komponentových testů. Pokrývají mimo jiné přístup ke struktuře projektu, Gantt, kontext CRM i agentů, sdílené akce, přílohy a prezentace.
- Změny se týkají interních služeb a protokolu mezi chatem a modelem. Veřejné HTTP API, popis OpenAPI i databázové schéma zůstaly stejné.
- Kontrola `portability-static` prošla bez změny výchozího seznamu (16 367 záznamů), registr vykreslování prošel s 1 381 vstupy. Prošlo všech 17 testů kontrolních nástrojů. Sestavení Release hlásilo stávající varování NuGet NU1902 a NU1903.
- Kontrolní součty šesti změněných knihoven na obou instancích se shodují se sestaveními aplikace a obou testovacích projektů. Ověření proběhlo lokálně. Pro tuto fázi se nespouštělo vzdálené CI.
