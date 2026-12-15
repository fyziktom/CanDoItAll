# 22. Ruční nálezy v Project Structure, Workforce a konverzacích

Výchozí podepsaný commit `cae1bc891` odpovídá otiskům zdrojů, testů a nástrojů předaného sestavení 21. Osobní prohlížeč na 5251 při 2010 × 1100 zobrazil jedno obnovení a 28 tlačítek historie. Seznam zůstal viditelný a skrytí otevřelo potvrzení. V samostatném kontextu na 5252 stejná kontrola jako vedoucí našla dvě obnovení a nula tlačítek historie. Seznam zmizel a zavření vlákna nevyžádalo potvrzení. V detailu autora ve Workforce po výběru agenta zůstalo Execute i Save access zakázané. Původní testy používaly účet s modulem Agents již povoleným a ověřovaly vstup do chatu a odpověď. Po vložení textu test přešel přes adresu Resources a tím získal novou projekci.

## Změny v pořadí ověřitelných kroků

1. Projektová příloha. Po přijetí souboru se na plátno vkládal surový uzel bez nového seznamu přístupných příloh. Změnu projekce a jejího oprávnění převzít společně až pro platnou generaci zobrazení. Neopakovat zápis. Osobní režim ponechat na původní cestě. Ověřit nahrání, okamžitý dvojklik bez navigace a skutečné vykreslení PDF.
2. Workforce. Stávající formulář protíná delegovatelné akce s globálním oprávněním příjemce dříve, než lze vyjádřit úmysl získat přístup k jednomu agentovi. Použít stejný výběr karet jako u zdrojů Ganttu. Umožnit výslovný souhlas s chybějícím přístupem k vybraným agentům v tomto profilu. Ověřit identitu, práva předávajícího, typ, výběr a verzi při uložení. Samostatně zobrazit předpoklady pro projekt a úložiště. Žádná změna globálních oprávnění účtu, přístupů k jiným agentům nebo práv modelu. Otestovat autora bez modulu a kontrolní účet s existujícími právy, konkrétní kartu, tým i štítek.
3. Konverzace. Původní obsluha sdíleného režimu sama zavírala katalog a ukončovala okno, bez obsluhy historie. Využít společné komponenty výběru, chatu, historie a rozhodnutí o zavření. Zachovat kontrolu kontextu ve službě. Načítání i zápis historie přiřazeného agenta vázat na instanci, profil, konkrétní účet, agenta a revizi. S projektem ověřit jeho životnost a u přílohy i aktuální oprávnění a otisk. Nepřebírat bezejmenná vlákna ani běhy manažera. Při konfliktu zápisu neopakovat volání modelu.
4. Přijímka. Kontrolovat obě okna současně, počet akcí a jejich viditelnost, aktivní chat po skrytí, ukončení, načtení z historie po nové navigaci a oddělení uživatelů. Zopakovat s odvoláním práva v otevřeném kontextu. Ověřit migraci PostgreSQL, sestavení, vybrané testy, přenositelnost a stejný postup nad aktualizovanými ručními instancemi při zachování jejich dat.

## Co se změnilo

### Příloha v Project Structure

Před opravou selhalo otevření PDF po nahrání na hlášce „File unavailable“. Plátno už znalo ID uzlu, ale projekce oprávněných příloh pocházela ze staršího čtení. F5 původní nesoulad skrylo. Nyní se oprávnění a uzly převezmou společně pro přijatou verzi zobrazení. Při zapnuté práci na více kartách se změna může objevit i v už otevřeném okně souborů. Ověření kontroluje vykreslenou stránku PDF, obsah staženého souboru i odebrání přístupu. Nejde o pouhou přítomnost dialogu.

### Workforce a přiřazení agenta

Karta z `ResourceCardPicker` vybere jednoho agenta k úpravě. Zaškrtávací políčka slouží pro hromadné přidání, které zachová stávající oprávnění. Výběr týmu a štítku pracuje s konkrétními členy v okamžiku výběru. Při změně skupiny nebo verze účtu je nutné výběr znovu načíst.

Při chybějícím oprávnění modulu lze chybějící práva Read, Edit a Execute výslovně potvrdit u výběru nebo na kartě Workspace. Potvrzení platí pro konkrétní agenty v profilu. Po změně výběru nebo práv se potvrzuje znovu. Execute dovolí chat. Edit dovolí úpravu identity. Přístup k nástrojům, úložištím, dalším agentům a předání souboru modelu vyžadují vlastní rozhodnutí. Tímto postupem nelze získat Delegate. Aplikační služba kontroluje rozsah delegace a ukládá změnu s novou revizí přihlášení. Autor se po změně přihlásí znovu.

Webový účet i jeho přiřazení pocházejí ze stejného čtení. Při požadavku přes API se oprávnění konkrétního pracovního prostoru nepřidá. Průchod ve třech kontextech prohlížeče začíná účtem autora s pouhým ReadProjects. Ověřuje i zamítnutí API a odmítnutí staré relace po odvolání přístupu.

### Katalog, okna a historie

Dvojí obnovení bylo důsledkem vykreslení tlačítka pro každý zdroj. Katalog nyní obnoví všechny zdroje příslušného filtru jednou akcí. Chybu jednoho zobrazí a provede i další obnovení. `AgentConversationShellUi` je společné místo pro akce účastníka, popis okna, výběr vlákna a rozhodnutí při zavření. `ChatWorkspacePanel`, záhlaví, kontext a ovládání editoru používají stejné komponenty. Osobní režim si ponechává původního vlastníka běhů. Sdílený režim udržuje okna odděleně pro každé spojení a ověřuje přístup k projektu a příloze. Nové okno nemá překrýt původní koncept. Ukončení okna neodstraňuje historii uložené konverzace.

Migrace `20261215230107_AccountAgentConversations` přidává tabulku soukromých vláken. Rozhodující je instance, profil, účet, agent a identifikátor vlákna. Zápis porovnává předchozí revizi. Ukládají se dokončené dvojice otázky a odpovědi. Neodeslaný koncept zůstává v aktivním okně, při ukončení relace se ztratí. Historie nabízí až 25 posledních dostupných vláken. Přístup k projektu vyžaduje stejnou životnost projektu, u použitého souboru se ověřuje i vazba a otisk obsahu. Odebrání práv skryje příslušná vlákna. Staré konverzace bez vlastníka se nepřiřazují. Přenos historie poskytovatele soukromé konverzace nekopíruje.

Zůstávají omezení sdílené služby. Výběr projektu a povoleného souboru je v detailu kontextu. Přímé obrázkové přílohy, plánování úloh a přístup k běhovým nástrojům osobního agenta tato služba nenabízí. Rozhovor o průběhu automatizace má jiný rozsah dat a vlastní životnost. Tento průchod neuzavírá dosud otevřené oblasti [širší přejímky](21-sjednoceni-a-prijimka.md).

## Výsledky 15. prosince 2026

Ve větvi `development` prošlo 243 různých případů v cíleném výběru. [Seznam testů a otisky](proof/22-tests.json) uvádí počty parametrizovaných případů podle metody. Skupina finalwf opakuje jeden případ z interactions. Výchozí neúspěšné pokusy se do počtu nezapočítávají.

| Oblast | Počet | Co se ověřilo |
| --- | ---: | --- |
| Jednotkové testy | 71 | Rozsah a ukládání oprávnění, změna relace, oddělení profilů a model historie |
| PostgreSQL 18.6 | 54 | Migrace, soukromí účtů, konflikt revizí, přenos projektů a historie poskytovatelů |
| Komponenty | 94 + 13 | Karty, katalog, zachování okna, změna kontextu, editor chatu a akce |
| Chromium | 11 | Osm hlavních případů, jeden s živým OpenAI a syntetickými daty, dva s původním osobním chatem a ochranou konceptu |

Obě řešení Stable a Playwright se sestavila ve standardním Release se zapnutými lokálními knihovnami a `/m:1`. Každému běhu předcházel shodný filtr s `--list-tests`. Po posledním zpřesnění nápovědy ke kartám se znovu sestavil projekt Playwright a jeho závislosti. Opakovala se zkouška oprávnění ve Workforce i obě varianty ochrany konceptu. Zbylé případy se vztahují k předchozímu sestavení před změnou nápovědy a testu navigace. Verze v metadatech poslední binárky vychází z commitu při zahájení sestavení. Změny v pracovním stromu se během tohoto sestavení uložily do commitů `04689a3cd` a `e185c8d0a`. Otisk DLL je stejný v obou ručních instancích.

První běh odkryl chybějící tabulku v seznamu zámků pro přenos historie. Po doplnění prošly přenos i návrat po chybě. Test úložiště účtů nyní připravuje formát úložiště před čtením verze. Prohlížeč čeká na skutečné zavření historie před filtrováním. V osobním chatu test kontroluje obě volby při opuštění konceptu, zachování nepotvrzeného odeslání i zákaz opakování.

Kontrola EF nehlásí změny modelu po poslední migraci. Kontrola registru vykreslování prošla pro 1 376 vstupů. V kontrole přenositelnosti se změnil otisk řádku s řazením skupin podle názvu a vygenerovaný popis modelu zopakoval osm stávajících mapování předchozí migrace. Po kontrole rozdílu proběhl nový sken a vynucení bez zápisu do základny s výsledkem PASS. Sestavení nadále hlásí mimo jiné NU1903 u Microsoft.Extensions.Validation 10.0.14. Toto ověření není úplný běh CI ani kvalifikace vydání.

V ruční dvojici byly před aktualizací ověřeny oba archivy PostgreSQL a po ní kontrolní otisky projektů, uzlů, vazeb, členství, souborových práv, záznamů Workforce a konverzací Simple Chats. Shodují se. Při 2010 × 1100 mají obě instance katalog 560 × 720 a okno 760 × 720. V obou bylo 28 tlačítek historie a jedno obnovení. Ověřeno filtrování, souběžné zobrazení, skrytí, otevření s původním konceptem a ukončení. V existujícím projektu na 5252 se po fyzickém dvojkliku načetl PDF prohlížeč. Ruční účet autora zůstal bez změny. Zkouška se skutečným přidělením, uložením změny agenta a odvoláním práv používá oddělenou databázi.
