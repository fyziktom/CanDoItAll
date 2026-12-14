# Jedno rozhraní pro lokální práci a spolupráci

## Srovnání před změnou

Referencí je tag v0.3.1-beta.1 na 42e826806, shodný s místním main. Porovnáváme jej se stavem development na 6f14bd170. Lokální režim a správce používají MainLayout, zatímco člen dostává SharedWorkspaceLayout. Rozhraní mezi směrováním a modulem musí rozlišovat povolené zdroje a operace. Volba účtu nesmí zavést další implementaci téže uživatelské akce. Samotná shoda URL, viditelný text nebo funkční tlačítko tuto podmínku nepotvrzují.

| Oblast | Vlastník v lokální aplikaci | Zjištění u člena a kritérium opravy |
| --- | --- | --- |
| Navigace, okna | AppShell, ConversationShellHost, IConversationShellCoordinator | Katalog byl samostatné ConversationFloatingWindow, jeden příznak přepínal seznam na detail a stránka vlastnila zprávy. Ponechat jediného vlastníka oken včetně minimalizace, dostupných a aktivních konverzací, fokusu a zavření. |
| Agents | AgentsShellSurface, AgentCatalogPanel, AgentEditorCoreSurface | Přepsané obsluhy dvojkliku, malý dialog identity, chat vložený před seznam. Oddělit výběr, otevření detailu a spuštění chatu. Úprava nesmí umožnit přepsání pověření, nástrojů nebo správcovských politik. |
| Simple Chats | SimpleChatsWorkspace, LlmChatConversationShellContributor | Přímá cesta i katalog pro účet s oprávněním k chatům končily v seznamu agentů. Respektovat nezávislé Read, Manage a Execute, žádná automatická práva z agentů. Ověřit rozsah historie před zpřístupněním. |
| Projekty | ProjectsBoard, ProjectModalHost, ProjectEditorDraft, ProjectDefinitionWriter | Člen měl jen textové pole, pozadí konstruovalo prázdný příkaz. Ověřit všech pět kroků, validaci, fáze, nastavení, plán objektů, vlastníka nového projektu, uložení a otevření struktury. Rozlišit odmítnutí zápisu a chybu po potvrzení. |
| Struktura, plán, kalendář | ProjectStructurePage, ProjectStructureGanttPanel, ProjectManagerSummaryPanel | Editor je již společný. Převod přílohy na systémový uzel, vymazaný název média a navigace mimo plátno mění chování. Zachovat povolenou vizuální identitu, nikdy neposkytnout cestu na server. Respektovat zvláštní práva plánu, přehledu a souborů. |
| Soubory | ContentFileInteractionDialog nad plátnem, ResourceFileBrowsePane s FileInteraction v Resources | Vlastní textový dialog pouze do 128 KiB, dvě odlišné cesty. Použít standardní čtečku a autorizovaný zdroj dat. Ověřit přechod zpět, změnu oprávnění, revizi a výběr při souběhu. |
| Workflow, procesy | společné katalogy, editory a pracovní plochy | Rozlišit přímo přidělenou definici a odkaz z projektu. Kontrola původu a oprávnění zůstává při otevření, uložení, spuštění, čtení historie i dotazu na běh. |
| Dashboard, CRM, galerie | společné směrované stránky a renderery | Souhrny, výběry a akce musí odpovídat stejnému rozsahu jako detail. Delegace z Workforce neopravňuje k otevření celé personalistiky. |
| Privilegované nástroje | nastavení, profily, protokoly, správa přístupů, plánovač, Test Lab | Neschvalovat neznámé přímé trasy. Kontrolovat oprávnění i za dialogem. Správce a osobní instance zachovávají původní služby. Přenosy a žádosti mají samostatný účel. |

## Postup a rizika

1. Zachovat komponenty, jejich standardní události, výchozí hodnoty a chování při zavření. Na hranici účtu poskytovat pouze oprávněná data. Odstranit náhradní vykreslování.
2. U projektů zachovat vazbu operace na účet, databázi a životnost, nepoužít lokální identitu pro zápis člena. Po potvrzení projektu nespouštět znovu jeho vytvoření kvůli chybě při zakládání objektů.
3. V prohlížeči souborů kontrolovat identitu obsahu při každém novém čtení. Neudělit přístup k jiným objektům stejného úložiště. Otevření lokální aplikace na serveru ani zápis přes neprověřený zdroj nejsou členskými operacemi.
4. U konverzací sdílet životní cyklus oken. Chránit oddělení uživatele, agenta, projektu a přílohy i po odebrání oprávnění za běhu. Nezavádět globální přístup k historii agenta jako vedlejší důsledek použití stejného okna.
5. Ověřit v samostatných relacích lokální režim, správce, editora a čtenáře. Test musí ověřit identitu původního ovládacího prvku a výsledek interakce. U zápisu ověřit i opakované čtení, zamítnutí a vedlejší účinky. U plovoucího okna ověřit polohu, souběh s katalogem a návrat po navigaci. U každé odchylky od bety odlišit důsledek oprávnění od regrese.

## Rozhodnutí po kontrole zdrojů

Člen, správce a osobní profil nyní používají MainLayout. SharedWorkspaceLayout zůstává autorizačním bodem pro směrování, připojení dostupných zdrojů chatu a periodickou kontrolu relace. MainLayout se u člena nesmí zeptat na seznam všech projektů, nepřečtené zprávy celé instance ani nastavení databázových profilů. Pracovní záložky proto používají stejný WorkbenchStateService s úložištěm v paměti a popisem odvozeným z trasy. Zavřením relace člen přijde o stav lišty. Uživatelé na stejném počítači tak nepřebírají záložky správce. Při změně účtu nebo jeho rozsahů se pracovní plocha sestaví znovu. Pro běžný desktop zůstává původní obnova ze stavu prohlížeče.

| Uživatelský scénář | Zdroj oprávnění a ověření výsledku |
| --- | --- |
| Vedoucí dvakrát klikne na přiděleného agenta | AgentCatalogPanel předá záměr otevření. S právem Edit se otevře AgentEditorCoreSurface. Zápis vyžaduje stále platné přidělení, profil a původní revizi agenta. Upravitelné jsou jméno, role a shrnutí. Provozní konfiguraci, instrukce a udělení pravomocí může měnit správce. |
| Člen chce během práce požádat agenta o pomoc | Execute otevře okno přes ConversationShellHost. Při změně kontextu se oddělí odpovědi. Uživatel musí mít přístup k příloze a agent musí mít odpovídající přístup k projektu i úložišti. Zpráva jde poskytovateli až po kontrole. Obsah přiložený k této otázce je omezen na označený UTF-8 text do 32 KiB. |
| Člen chce vést běžnou konverzaci bez agentů | Stejný SimpleChatsWorkspace a přispěvatel do plovoucího katalogu. Čtení, správa a spuštění jsou samostatné rozsahy. Přístup k definicím je společný podle modulových práv. Seznam vlastních vláken se filtruje na serveru před stránkováním. Operace nad konkrétním vláknem kontrolují i vazbu ID operace k vlastníkovi. |
| Vedoucí vytvoří projekt s fázemi a výchozími objekty | Jeden ProjectModalHost a stejná definice kroků, validace a mapování. Před zápisem se kontroluje Create. Pro změny metadat a zakládání objektů se zvlášť ověřují příslušná práva. Otevření projektu nevytváří přístup k celé databázi. Zastaralý návrh se bez potvrzení nepřepíše. |
| Člen otevře přílohu z plátna nebo z Resources | Stejný ContentFileInteractionDialog přímo v kontextu uzlu a stejný ResourceFileContent na stránce souborů. Oba používají FileInteraction. Původní přílohy bez podtypu získají vizuální profil podle jména a typu média. Identita záznamu pro souběžné úpravy se tím nemění. |
| Člen přejde z projektu na proces nebo workflow | Nadále platí rozdíl mezi publikovanou referencí a uděleným přístupem k definici. Katalogy využívají ProcessCatalogSurface a WorkflowShellSurface, oprávněné editory ProcessDefinitionCanvasPanel a WorkflowCanvasSurface, historie a náklady RunActivitySurface. Čtenář odkazu dostane omezený model grafu, porty a spoje. Z odkazu nelze odvodit právo číst konfiguraci, měnit definici ani spustit běh. |
| Správce přiděluje práva v CRM nebo Settings | Obě místa otevírají SharedAccountGrantButton. U více agentů lze přidat oprávnění výběru včetně týmu či štítku. Současná práva se zachovají. Hromadný výběr je snímek, při změně skupiny se znovu načítá. Přístup k budoucím agentům se tím nevytváří. |

## Databáze a nasazení

Migrace `20261214121434_AddSimpleChatConversationOwner` přidává volitelný identifikátor vlastníka běžné konverzace a index pro stránkování. Neodvozuje autora ze jména ani z autora definice. Historie vytvořená před migrací zůstává ve sdíleném režimu dostupná správci. Nové konverzace člena nesou ID účtu. Správce má přístup k historii v rámci své správcovské role. Lokální instance vlastníka nevyžaduje. Při obnově zálohy je nutné zachovat vazbu na původní identitu účtu. Před případným návratem na starší aplikaci je potřeba zastavit přístup členů, starší verze nezná vlastnictví vláken.

## Co dále hlídat

- Každý nově povolený modul musí mít kontrolu přímé trasy, načtení, změny, oprávnění při opětovném otevření i odběru změn. Skrytí ovládacího prvku neposkytuje datovou izolaci.
- Podmínky zobrazení komponent nesmějí aktivovat privilegovaného poskytovatele dat se seznamem všech uživatelů, historie nebo profilů. U sdílených souborů nesmí aplikace otevřít výchozí aplikaci na počítači serveru.
- Změny výchozího dialogu, navigace, plátna a oken ověřovat v kombinaci lokální profil, sdílený správce, člen s právem změny, čtenář a člen po odebrání přístupu. Provozní náklady a dobu běhu úplné matice omezit volbou kritických kombinací. Vždy zahrnout přímou URL, odebrání přístupu za běhu a kontrolu výsledku zápisu po změně relace.
