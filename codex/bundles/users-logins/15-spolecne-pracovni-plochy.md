# Společné pracovní plochy a oprávnění k cílům

## Rozbor a uživatelské scénáře

Navazuje na 14. Kontrola porovnává registrace @page, rozhodování SharedWorkspaceNavigation, skutečné hostitele za RouteView, zdroje čtení a místo provedení příkazu. Shodná adresa ani shodná komponenta tlačítka nezaručují stejnou funkčnost.

| Oblast | Rozdíl a příčina | Akceptační podmínka |
| --- | --- | --- |
| / a /dashboard | Shell ručně kreslí odkazy a seznam. Globální snímek obsahuje cizí projekty, historii a náklady. | Člen vidí stejnou plochu, odkazy odpovídají dostupným trasám, poslední projekty jsou omezené před výběrem šesti. Obnova nesmí načíst globální metriky. |
| /projects, structure, calendar | Tabule už je sdílená, část akcí a výběrů má hostitel pouze pro místní režim. | Čtenář otevře povolený projekt. Editor mění úkol a přiřazení, Gantt a souhrn respektují individuální příznaky. Cizí osoba se neobjeví ani jako původní volba. |
| Workflow, procesy, projektové procesy | Vlastní galerie a mezikrok před editací rozcházejí ovládání. Editor má odlišnou autoritu nad historií, verzemi a spuštěním. | Autor se z odkazu dostane přímo do shodného editoru. Přidání vazby se ověří vůči konkrétní definici. Čtenáři zůstane přípustná verze. Otevření projektu nesmí zpřístupnit globální logy, koncepty a vstupní data. |
| /agents, /chats | Přiřazení agenta a dostupnost projektu jsou nezávislé. | Editor mění pouze povolené parametry přiřazeného agenta. Provoz zachovává průnik práv, konfigurace nesmí přepsat nástroje ani poskytnout tajemství. |
| /resources a CRM včetně workforce, directory, recruiting a assignments | Přístup k příloze ani osobě v projektu není oprávnění k celému úložišti či personalistice. | Zobrazit dostupné zdroje, zachovat delegaci bez správy účtů. Po odvolání ověřit čtení i zápis. |
| Galerie promptů, scheduler, test-lab, collaboration, processes/live | Dnešní provozní hostitelé používají sdílený stav celé instance. | Neodvozovat provozní oprávnění ze čtení jednoho objektu. Prověřit samostatné čtení a oddělit globální operace. |
| Memory, plugins, settings včetně runtime, /team a systémové trasy | Globální konfigurace, účty, tikety a diagnostika mají odlišné vlastníky. | Zachovat správu prostředí správci. Žádosti otevřít jen účastníkům se zapnutou funkcí, chybové stránky bez dat. |

## Návrh změn a pořadí

1. Vlastník dat předá do stávající prezentační komponenty pouze povolené položky a operace. Odstranit vlastní vykreslení dashboardu v layoutu. Upřednostnit stejnou cestu z tabule i z odkazu. U osobní instance žádná nová autorizace při vykreslování.
2. Použít společné prohlížeče a plátna. Hostitel drží průběh ukládání a otevřenou revizi. Při změně URL nebo účtu zahodit neplatnou relaci. Read nesmí zprostředkovat upravitelný dokument nebo historii. Execute je nezávislé.
3. U úkolu a uzlu kontrolovat v serverové vrstvě druh cíle, identitu a verzi. Volby filtrovat před předáním dialogu a znovu ověřit před změnou. Nepřítomný původní cíl se nesmí sám odpojit. Zprostředkované čtení přes projekt nesmí stačit na šíření do dalšího projektu.
4. U agenta oddělit změnu popisu od zásahu do prováděcích oprávnění. Zachovat kontrolu aktuálnosti a respektovat odvolání i při otevřeném formuláři.

## Ověření a rizika

Osy zahrnují osobní režim, správce, vedoucího, autora a čtenáře, volbu z menu, přímou URL i přechod z uzlu. Kritické dvojice se testují přímo. Patří sem čtení bez zápisu, změna oprávnění během práce, rozpor cíle s projektem, rozdílná publikovaná a pracovní verze, správce po návratu z omezeného účtu. Kontrolovat obsah a uloženou změnu, včetně zachování nesouvisejících dat. Při selhání načtení nesmí vzniknout falešná nula ani se použít širší dotaz. Ověřit Release, komponentové a integrační scénáře, skutečný prohlížeč včetně MCP, statické kontroly a obě ruční instance. Skutečný rozsah důkazů oddělit od tohoto plánu.

## Provedené změny a hranice oprávnění

- Dashboard používá DashboardSurface. Pro člena se filtrují povolené projekty před řazením a výběrem posledních šesti. Rychlé odkazy vycházejí z dostupné navigace. Globální využití poskytovatelů a cizí náklady patří až k provoznímu přehledu.
- Projekty používají ProjectsBoard a ProjectOverview v obou režimech. Z karty se otevírá struktura, plán, manažerský souhrn, kalendář a projektové procesy podle práv. Přístup k popisu a členství má vlastní podmínky. Při souběhu je možné výslovně zahodit vlastní návrh a načíst uložený stav.
- Editor úkolu i Gantt dovolují výběr přípustné osoby a propojeného technického agenta. Kontroluje se profil, aktuální životnost projektu, oprávnění k operaci a vybranému cíli. Změna před potvrzením nesmí přenést původní oprávnění do nového projektu. Nepřístupného původního řešitele nelze omylem odebrat.
- Povolení jména řešitele neopravňuje k vyžádání sazby. Člen s omezeným rozsahem smí zadat ruční odhad. Přejmenování úkolu zachová uloženou kalkulaci, změna podkladů odstraní neplatný automatický výpočet u nezahájeného úkolu. Náhled, založení, editace ani připojení zdroje nesmí dodatečně načíst interní sazbu nebo historii zpracování. Osobní režim a správce zachovávají původní přepočet.
- Vazba z plátna vyžaduje přímo přidělenou definici. Projektová závislost umožní číst publikovaný obsah, nevytváří právo přebírat jej do jiných projektů. Projektový katalog procesů odděluje publikaci od aktuálního pracovního stavu. Má-li uživatel i samostatné oprávnění, může z publikace otevřít aktuální definici.
- WorkflowShellSurface, WorkflowCanvasSurface, ProcessCatalogSurface a ProcessDefinitionCanvasPanel přijímají data a příkazy podle rozsahu relace. Čtenář workflow používá stejný rámec s omezeným modelem uzlů, portů a spojení. Editor procesu před uložením kroku či role ověřuje i odkazované cíle. Výsledek zápisu se uchovává odděleně od následného načtení.
- Editace přiřazeného agenta vyžaduje kombinaci oprávnění modulu a objektu. Změnit lze jméno, roli a souhrn. Při konfliktu návrh zůstává otevřený. Viditelné jsou společné projekty. Konfiguraci poskytovatelů, nástrojů, instrukcí a rozšiřování práv zůstává oprávněn měnit správce. Samostatné přidělení agenta neotvírá všeobecnou historii chatů.
- Pro čtení adresáře a galerie promptů se používají stávající komponenty nad omezenými daty a akcemi. U adresáře se neposílají soukromé údaje do náhledu. Přístup k vybranému souboru nadále potřebuje oprávnění k projektu i souboru. Pro sledování celé instance, plánovač a Test Lab zůstává podmínkou provozní přístup. Neexistuje izolovaná delegace správy pluginů, připojení, tajemství ani globální paměti konkrétnímu členovi.

## Ověření při vývoji

V součtu s opakovanými opravnými běhy prošlo 861 různých komponentových testů, 111 integrací a 25 případů v Chromium. V těchto počtech se každý identifikátor testu započítává pouze jednou. Nejde o úplnou matici všech kombinací práv. Ověření zahrnovalo osobní režim i různé účty, Playwright MCP, Keycloak, simulovanou Entru a živé volání modelu OpenAI s rozdílnou množinou projektů uživatele a agenta.

První širší prohlížečový běh odhalil chybějící popis ve čtecím režimu a kliknutí do nabídky před dokončením předchozí změny diagramu. Po obnovení popisu test vyčkává také na nový uzel. U Ganttu původní zákaz soukromých dotazů správně odmítl neomezený výběr. Nová větev ověřuje harmonogram před i po načtení filtrovaných voleb. Následný test potvrdil obě vazby na osobu v databázi, nedostupnost soukromé sazby, vložení workflow i procesu, přechod z publikace na přidělenou definici a odebrání práv při otevřeném editoru.

Kontrola registru vykreslování prošla pro 1 365 vstupů. Statické testy prošly v sadách 6, 4 a 7 případů. U kontroly přenositelnosti byly přezkoumány změny řazení v katalogu a rozpoznávání adres procesů. Řetězec /processes byl částečnou shodou pravidla pro unixový /proc. Kontrola po úpravě referenčního souboru prošla bez jeho zápisu pro 16 278 přezkoumaných nálezů.
