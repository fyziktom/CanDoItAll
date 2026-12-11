# Co skutečně dovoluje přiřazení projektu

Při ručním ověření na `bfa3422a7` bylo možné v CRM vybrat roli Editor a otevřít plátno. To nestačilo k běžné práci. Ověření načítalo titulky, přidávalo blok tlačítkem a kontrolovalo dialog. Nezkusilo pravé tlačítko nad uzlem, otevření harmonogramu ani vygenerování manažerského přehledu.

| Pracovní postup | Příčina a požadované chování |
| --- | --- |
| Autor upraví uzel pravým tlačítkem | Sdílená projekce nevytvářela nabídku uzlu a host neobsluhoval její událost. Editor potřebuje otevřít uzel, změnit jeho obsah, uložit a ověřit výsledek po opětovném otevření. Čtenář může prohlížet vlastnosti. |
| Plánovač pracuje s termíny | Renderer má nativní záložku Gantt. O její existenci rozhoduje předaný obsah. Samostatná práva k prohlížení a změnám harmonogramu musí fungovat i při otevřeném detailu. |
| Vedoucí čte náklady a postup prací | Manager Summary umí agregovat potomky a nezařazené aktivity celé organizace. Přidělení souhrnu k jedné zakázce dovolí vypočítat report právě této zakázky. Platnost oprávnění je třeba ověřit před čtením i před předáním výsledku. |
| Správce omezí jednu zakázku externisty | Roli doplňuje nastavení editace struktury, údajů projektu, souborů, plánu a reportingu na daném členství. Stejný dialog v Settings i CRM musí ukázat konkrétní možnosti a jejich strop daný účtem a delegací vedoucího. |
| Člen hledá podklady | Zákaz souborů odebere zdroj z Resources, náhled i stažení. U jednotlivých příloh nadále rozhoduje vazba, případné vyloučení a u výslovně schválených souborů otisk. |
| Autor upraví workflow nebo proces | Vstup z kontextové nabídky či detailu musí použít oprávnění přesně k vybrané definici. Čtenář smí otevřít vlastnosti, zápis návrhu a spuštění mají oddělené kontroly. |

## Rozhodnutí a rizika

Členství vlastní Projects v PostgreSQL a je vázáno na životnost projektu. Přidání volitelných práv do tohoto záznamu umožní zachovat existující explicitní souhlas k jednotlivým přílohám, kontrolovat souběžné změny pod stávajícím projektovým zámkem a oddělit dvě zakázky jednoho uživatele. Běžná lokální instance nadále volá vlastní nativní služby. Starší členství má dosavadní přístup k souborům a úpravám podle role. Přístup k reportingu s finančními údaji vyžaduje výslovné přiřazení. Při delegování se uplatní strop příjemce i vedoucího. Monitorovat je potřeba také otevřené záložky, staré odkazy, dropdown po změně projektu a zápis zahájený před odebráním práva.

## Ověření

Vytvořit dvě odlišné zakázky, dva prohlížečové kontexty a měnit jeden atribut členství najednou. Ověřit skutečný pravý klik myší, výběr nabídky, zápis a opětovné načtení. U plánu a souhrnu ověřit data projektu i samostatné zapínání záložek včetně situace, kdy je dostupný pouze souhrn. Po odebrání práv ověřit stažení souboru přímo, zánik otevřeného reportu a odmítnutí dříve rozepsané změny. Zachovat testy osobní instance a původního protokolu spolupráce.

## Vazba oprávnění na běžné pracovní postupy

| Volba v CRM a Settings | Co dovoluje |
| --- | --- |
| Členství Reader | Otevřít zakázku, plátno a vlastnosti viditelných uzlů. Bez samostatného souhlasu se neotevře manažerský souhrn. |
| Edit project structure | Upravit text projektu uvnitř uzlů, přidat uzel nebo potomka, přemístit uzly, propojit pracovní uzly vizuální vazbou, nastavit postup, příznak a prioritu. Přístup k definici workflow či procesu se znovu ověřuje při přechodu do cílového modulu. |
| Edit project details | Upravit základní údaje zakázky. Vytváření nové zakázky má vlastní oprávnění účtu. |
| View Gantt schedule | Prohlížet úkoly a jejich časové vazby ve standardním plánu. |
| Edit Gantt schedule | Vytvořit úkol, upravit jeho název nebo harmonogram nativními nástroji. Tato volba zahrnuje čtení plánu. |
| View manager summary | Vygenerovat report s údaji a náklady přidělené zakázky. Firemní agregace, potomci a nezařazené aktivity mají jiný rozsah. |
| Browse and download project files | Zobrazit přílohy ve struktuře i v Resources. Akce File permissions umožňuje zahrnout konkrétní schválený externí podklad nebo vyloučit přílohu vlastněnou projektem. |

Při volbě zakázky se zobrazuje účinný rozsah příjemce. Vedoucí může přidělit jen pravomoci, které sám smí delegovat na dané zakázce. U souborů musí sám disponovat odpovídající dostupnou vazbou a u schválené kopie rovněž otiskem obsahu. Při otevření projektu se názvy souborů čtou v jedné dávce. Načítání plátna neotevírá soubory ani globální adresář CRM. Při vstupu do harmonogramu se načte projekce daného projektu, při výpočtu souhrnu je rozsah opakovaně ověřen.

Seznam uzlů lze otevřít standardním tlačítkem Object index. Používá stejný vyhledávací panel jako lokální instance a pracuje s viditelnými uzly stejného plátna. Pravé tlačítko v indexu otevírá akce k danému uzlu. Stejná nativní nástrojová lišta zpřístupňuje Blocks, Inspector, Files a Gantt podle kontextu a oprávnění.

Dřívější členství zůstává čitelné díky nullable sloupci `Projects_Memberships.Features`. Po prvním výslovném uložení platí vybrané položky. Změny pro jiné zakázky a účetní či personální pravomoci se tímto zápisem nepřenášejí.

Zkoušky začínají oddělenými relacemi správce, vedoucího a autora. Kontrolují přístup v CRM, pravé kliknutí v prohlížeči, obsah detailu, zápis do příslušné zakázky, zavření rozpracovaných dialogů a odebrání přímého přístupu k příloze. Samostatný test mění pořadí zpřístupnění záložek v otevřené relaci. To zachytí chybu, při které se aktivovala jiná záložka, než na kterou uživatel klikl.

## Jak ověřit změnu oprávnění při práci

1. V CRM otevřete osobu, **Assign access** a její projekt. Nechte zapnuté úpravy struktury, vypněte úpravy základních údajů a uložte. V druhém profilu prohlížeče jako autor otevřete stejný projekt, pravým tlačítkem upravte uzel a po obnovení ověřte jeho hodnotu. Základní údaje zůstávají jen ke čtení.
2. Povolte čtení harmonogramu a souhrnu. Autor má otevřít obě záložky a v souhrnu zvolit jen přidělenou zakázku. Potom povolte úpravy plánu, jako autor otevřete dialog nového úkolu a v relaci správce oprávnění k zápisu odeberte. Otevřený dialog se má zavřít a již vytvořené úkoly zůstat čitelné.
3. Zkontrolujte přílohu přes **Resources** i přes její přímý odkaz. Po odebrání oprávnění nesmí být dostupný ani obsah dříve otevřené přílohy při novém stažení. U schváleného externího souboru se kontroluje také verze obsahu.
4. Ve dvou samostatných relacích otevřete stejné členství. První správce změní souhrn a uloží. Při pokusu druhého správce uložit starší výběr Ganttu se musí zobrazit konflikt. Přes **Reload access** se načtou aktuální práva stejného projektu včetně změny prvního správce. Do té doby je opakované uložení zablokované.

## Co ověřují regresní testy

Při ručním ověření se projevila ještě jedna chyba. Pravý klik vybral uzel a otevřel nabídku, ale po potvrzení výběru z Blazoru se na plátno vrátil starší stav s prázdným výběrem. Nabídka zmizela během čtení. Sdílený editor proto přebírá stav plátna pro právě otevřenou relaci. Výběr, zoom a posun jsou údaje uživatelského rozhraní. Uložení obsahu uzlu i nadále samostatně kontroluje projekt a právo zápisu. Regresní scénář nyní počká na potvrzený počet vybraných uzlů, rozbalí podnabídku priority a až potom otevře editor.

| Oblast | Kontrola v aplikaci |
| --- | --- |
| Projekt a delegování | Vedoucí předává práva jen v rozsahu svého členství. Druhá relace zachytí souběžnou změnu oprávnění. Autor fyzicky klikne pravým tlačítkem na uzel, přidá potomka a propojí uzly. Po změně práv se znovu ověří otevřený plán, souhrn i dostupnost konkrétní přílohy. [Prohlížečové scénáře projektu](../../../tests/Playwright/CanDoItAll.Tests.Playwright/SharedProjectFeatureBrowserTests.cs) |
| Workflow, procesy a agenti | Test otevře vlastnosti přes plátno, uloží změnu přiděleného workflow a ověří řízené spuštění. U procesu ověří potřebné oprávnění k navázanému workflow. U přiřazeného agenta ověří rozsah projektu před předáním dat poskytovateli modelu. [Prohlížečové scénáře přiřazení](../../../tests/Playwright/CanDoItAll.Tests.Playwright/SharedAccountAssignmentBrowserTests.cs) |
| Přílohy a otevřené relace | Dvě přihlášené osoby pracují se stejným projektem. Po odebrání oprávnění test pošle nový požadavek na přímé stažení souboru. Dříve stažená kopie souboru zůstává na zařízení příjemce. [Prohlížečové scénáře sdílené instance](../../../tests/Playwright/CanDoItAll.Tests.Playwright/SharedWorkspaceBrowserTests.cs) |
