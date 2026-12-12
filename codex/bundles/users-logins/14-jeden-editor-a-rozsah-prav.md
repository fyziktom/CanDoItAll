# Jeden editor a rozsah oprávnění

Výchozí revize db557ed77, šetření z 12. 12. 2026. Tato část mění rozhodnutí z kapitoly 13 o odděleném hostiteli struktury. Výsledky ověření patří až za plán.

## Inventura a příčina rozdílu

| Místo | Stav před změnou | Důsledek pro rozhodování |
|---|---|---|
| SharedWorkspaceNavigation, SharedWorkspaceLayout | Admin dostává RouteView v MainLayout. Uživateli se podle cesty dosazuje jiný obsah v AppShell. | Rozdíl mezi názvem a typem komponenty nezachytí test samotné cesty. Ověřit i otevřená okna a skutečné operace. |
| ProjectStructurePage vs SharedStructureEditor | Část kreslení sdílí StructureWorkspace, ale existují dva výběry, dvě sady příkazů, vlastní ToolbarOverride, jiné dialogy i jiný vstup do grafu. | Žádná kombinace rolí v CRM nemůže do druhého hostitele doplnit chybějící nativní příkazy. Vlastníkem editace musí být modul Workbench. |
| Portfolio a detail | ProjectsBoard už je společný. Výpis členů a vytvoření projektu mají oddělené politiky. Visible spojuje účet, projekt a životnost. | Role v projektu, editace grafu, založení a úprava parametrů jsou odlišné operace. |
| Soubory, plán a přehled | Přístup k příloze vyžaduje i konkrétní povolení. Gantt i Manager Summary mají delegáta pro průběžnou kontrolu. | Prověřit projekci uzlů, vyhledávání, přímý odkaz, export, obsluhu změny a obnovení původně zvolené karty. |
| Workflows, procesy | Globální pracovní plocha dovoluje širší správu, výpisy běhů, šablony a vykonávání. Omezený katalog používá cílené dotazy podle publikace, vazby a přímého přiřazení. | Povolit změnu definice, čtení závislosti a spuštění zvlášť. Otevření globální plochy jen na základě čtení jednoho grafu prozradí další data. |
| Agenti a chat | ReadAgents je strop. SharedProjectAssistant navíc vyžaduje přímé přiřazení aktivního agenta. 28 technických agentů u admina a prázdno u vedoucího se na původním sestavení podařilo zopakovat. | Správce musí vidět stav, tým, přidělená práva a překážky použití. Omezený chat nesmí získat úplnou historii jiného uživatele ani univerzální nástroje. |
| CRM a Settings | SharedAccountGrantButton je společný, má tři výběrová pole a skrytý limit prvních 100 položek. Delegující odpovídá za konkrétní zdroj, správce účtů navíc za strop. | Využít jeden editor, zobrazit účinnou úroveň a změny omezit na viditelný rozsah. |
| Galerie, CRM, testování, Scheduler, Collaboration | Přímé stránky vyžadují kombinace vyšších modulových práv. Správa účtů, poskytovatelů, tokenů a databáze patří správci. | Přístup ke struktuře není povolení k serverovým skriptům, výpisu úložišť, všem projektům či přihlašovacím údajům. Kontrolovat i příkazy v kontextové nabídce a přímou navigaci. |
| Izolace a stav | Sdílená cookie, WebCurrentPrincipalResolver, WebEditingUiAccess, EditingObservation a oprávnění konkrétního zdroje mají různou životnost. | Načtení katalogu po přímém vstupu jako správce prošlo. Ověřit přechod uvnitř Blazoru, otevření editoru a návrat. Nesmí se obcházet ověření identity ani zaměnit správce za lokálního uživatele. |
| Statistika | Agentí přehled čte hlavičku indexu, explicitní inicializaci dělá onboarding. Docker může už mít katalog a žádný index. | Chybějící pokrytí neznamená nulu. Použít existující údržbu nad správnou organizací, zachovat varování pro neúplnou historii. |

## Scénáře a akceptační podmínky

1. **Autor** otevře přiřazený projekt z portfolia i odkazem, v běžném editoru vybere uzel, vyvolá kontextové akce, pracuje s panelem nástrojů, vytvoří a změní obsah. Po znovunačtení změnu vidí další oprávněný účet. Změna metadat ani vytvoření projektu se tím nepřiděluje.
2. **Čtenář** prohlíží stejný diagram, přibližuje, hledá a vybírá. Klávesové zkratky, přetažení, obnovený dialog i přímý požadavek nesmí zapsat změnu. Cizí ID neprozradí název. Po odebrání přístupu neplatí dřívější otevření.
3. **Plánovač** má nezávislé volby čtení a změny harmonogramu a zobrazení souhrnu. Prázdná či zrušená volba nesmí být obnovena přes URL. Přílohy, příbuzné projekty a odkazy na další moduly se filtrují před předáním klientovi.
4. **Vedoucí** pracuje se stejnými projektovými nástroji jako autor. V CRM vybírá člověka a přiděluje výhradně to, co smí předat. Nemůže přidat účet, měnit vlastní strop ani udělit delegaci jiné osobě.
5. **Správce** v Settings i CRM vidí stejný výběr. Najde projekt podle názvu, rozliší shody, vybere jednotlivý zdroj, celou aktuální skupinu nebo tým. Před uložením zná počet dotčených objektů, přidávaná práva a chybějící předpoklady. Dvě souběžná okna nepřepíšou novější stav.
6. **Uživatel agenta** může mít přiděleného agenta se širšími oprávněními. Výsledkem je průnik s konkrétními životnostmi povolených projektů. Přidání agenta nesmí přidat projekt, nástroj, poskytovatele ani přístup ke vzdálenému hostiteli.
7. **Správce provozu** otevře procesy, agenty, CRM a projekty z lišty i přes URL. Po inicializaci prázdného indexu nemusí spouštět ruční opravu. Historický index se nezahodí.
8. **Lokální uživatel** dál otevře aplikaci bez nové identity, režie dotazů na členství či závislosti na sdíleném hostu. OIDC, reset hesla, odhlášení a dvoukolový transfer nemění vlastníka oprávnění.

## Návrh, rizika a pořadí práce

- Změřit stávající chování v prohlížeči a doplnit reprodukce v izolovaném hostiteli. Při chybě zachytit místo zamítnutí bez tokenů a hesel. Ověřit zdraví registrace služeb a životnost identity. Zvlášť řešit index a neúplná data.
- Jedna trasa, jedna ProjectStructurePage, StructureWorkspace, projekce plátna, toolbar a společné nástroje. Omezení předává serverová politika. Vstup i zápis váže na účet, profil, konkrétní projekt a jeho životnost. Zohlednit zneplatnění příloh, výpis propojených objektů, odložené změny a návrat na záložku. Cizí agregáty vždy podléhají svému oprávnění.
- Přidělování přes karty v záložkách. Primární plocha je výběr zdrojů s právy v kontextu, vyhledávání a souhrn jsou podpůrné. Dialog má jedno místo pro posun a bez posunu ukáže výběr i způsob uložení. Hromadně přidávat práva ke konkrétnímu potvrzenému seznamu. Vyloučit tichou ztrátu dřívějších práv, zkontrolovat generaci, aktuální členy týmu a delegaci před jediným zápisem do úložiště účtů. Budoucí členy týmu nepřidělovat automaticky.
- Projektové členství má jinou transakci a pravidla posledního manažera. Nedělat smyčku nezávislých změn, která by při konfliktu skončila v neurčitém stavu. Oddělit výběr všech funkcí konkrétního projektu od přidělení kolekce samostatných zdrojů.
- Projít i ostatní konzumenty oprávnění. Nejvyšší rizika představuje načtení cizího grafu, rozšíření práv agenta, automatické spuštění procesu, smíchání účtů po odhlášení a souběžné odebrání přístupu. Dále hrozí vizuálně dostupná nefunkční akce a změna chování lokální instalace. Zachovat řízené schválení, kontrolu identity a výslovné stavy chyb.
- Testovat jednotkově průnik práv, dávku, přechody mezi kartami, identitu a odkazy. V PostgreSQL a Playwright ověřit skutečné zápisy, opětovné otevření, dva oddělené kontexty, odmítnutý přístup, nástroje a filtry. Porovnat se standardním lokálním hostem. Ověřit procesy přes navigaci i přímé otevření, nový i existující profil, výběr týmu, konflikty, Keycloak, simulovaný druhý poskytovatel a omezení modelového vstupu. Před předáním spustit celý portability-static včetně registru vykreslování a ověřit provoz obou Dockerů bez smazání uživatelských dat.

## Co se změnilo

Vstup ke struktuře vede vždy na ProjectStructurePage. Roli, platnost členství, identitu profilu a životnost projektu pro běžný sdílený účet drží SharedStructureBoundary. Při změně oprávnění nebo sady dostupných příloh zneplatní předchozí instanci stránky. Kontrola se opakuje při práci s editorem a před potvrzením, interval čtyř sekund slouží k obnovení již otevřené obrazovky. Osobní a administrátorský vstup nepotřebuje tuto projekci.

Jeden Workbench obsluhuje plátno, lištu, panel nástrojů, kontextové akce, inspektor, rejstřík objektů i dialog úkolu. Odstraněny byly samostatné vykreslení, seznam příkazů a zápisy z omezeného editoru. Při změně rozložení okna není nutné nahrazovat právě používané plátno. Pro kontrolu souběhu se na serveru zachovává původní stav běžného uzlu včetně reference na prázdnou kolekci. I její záměna za null dříve vyvolala chybný konflikt při změně priority.

Otevírání editoru procesu se v Blazoru opakovalo během asynchronního načítání. Aktualizace metadat záložky znovu doručila stejné parametry, přerušila původní pozorování a skončila hláškou o chybějícím přístupu. Stejná probíhající inicializace pokračuje. Změna projektu zůstává důvodem k novému načtení.

Sdílený host mimo instalátor nově použije po zavedení profilu tutéž inicializaci prázdného indexu využití jako instalátor. Při existenci historie či rozpracované indexace se nesmí označit neprohledaná historie za úplnou. Na stávající testovací organizaci proběhla podporovaná údržba s výsledkem 0 z 0 a complete=True.

## Jak nastavit a ověřit přístup

1. V Settings → API access upravte práva účtu. Pro práci na struktuře musí mít účet čtení projektů a pro zápis také zápis do struktury nebo projektů. Samotný rozsah modulu neurčuje členství v projektu.
2. V kartě účtu nebo v CRM u propojené osoby otevřete Assign access → Projects. Vyhledejte a vyberte konkrétní projekt. Pro úpravy použijte Editor nebo Manager a ověřte funkci editace struktury. Pro přehled, plán, změnu termínů a soubory jsou samostatné volby. All available features vybírá jen funkce dostupné dané roli a delegujícímu. Přílohy přiřaďte přes File permissions. Členství měňte po jednom projektu.
3. V Agents vyhledejte jednotlivce, více karet nebo omezte výsledky na tým. Select all vybírá všechny vyhovující a předatelné položky přes stránky. Platí pro současné členy. Přistoupení k týmu později neuděluje žádná práva. Po změně složení otevřeného týmu načtěte výběr znovu.
4. U jedné položky nastavujete cílová práva, u více položek se zvolená práva přidají ke stávajícím. Odebrání řešte jednotlivě. Změna sady se ukládá najednou s kontrolou verze a limitu 4 096 přiřazení na účet napříč profily. Stejný výběr platí pro workflow a procesy. V oddělené relaci ověřte změnu po novém přihlášení.
5. Pro zpřístupnění agenta potvrďte čtení v právech účtu i u konkrétního agenta. Pro použití zkontrolujte ještě možnost spuštění, aktivitu, model, společný projekt a zásady agenta. Přiřazení nepřidává chybějící oprávnění. Upozornění počítá se zdroji viditelnými tomu, kdo přístup přiděluje.

## Kontrolní matice ostatních modulů

Podmínky pro účty bez administrátorských práv vycházejí ze SharedWorkspaceNavigation.Resolve, SharedResourceAuthorization a konkrétních služeb. Provoz napříč projekty znamená současně OperateSharedWorkspace, OperateAcrossProjects a obě základní projektová oprávnění. Přidělení všech položek v katalogu je jiná operace. Správce prochází standardními stránkami. Předání má i pro něj vlastní provozní podmínky.

| Oblast | Rozsah vstupu a dat | Co musí další změny prokazovat |
|---|---|---|
| Dashboard | Globální přehled vyžaduje provoz napříč projekty a čtení, zápis a spuštění pro agenty i obě automatizace. Ostatní dostávají omezený přehled. | Stejný filtr na součty, nedávné projekty i odkazy. Znovupoužití globálních statistik u omezeného účtu by odhalilo i aktivity jiných lidí. |
| Projekty a Resources | Čtení projektů otevře modul. Členství nebo výslovné širší právo určí projekty. Vedle oprávnění k souborům rozhoduje konkrétní příloha. | Po změně práv zkontrolovat strom, hledání, náhled, stažení i starý přímý odkaz. Identické jméno v jiném projektu neuděluje přístup. |
| Workflow a procesy | Čtení povolené závislosti nebo přímé přiřazení. Změny a spuštění jsou samostatné. Globální stránka vyžaduje provoz napříč projekty a všechna tři oprávnění modulu. | Přímý vstup nesmí přejít z konkrétní verze na jiný koncept. Otestovat i historii, parametry, více záložek a neodstraněné odkazy po odebrání přístupu. |
| Agenti a chat | Cílený katalog, oprávnění k položce, výběr společného projektu. Pozor na sdílenou historii, paměť, přílohy, rozpracované odpovědi i data nástrojů. | U dvou projektů umístit odlišný kontrolní údaj do nedostupného projektu a zkontrolovat už sestavený vstup pro model. Samotné textové odmítnutí modelu nic nedokazuje. |
| CRM a Workforce | Běžné CRM vyžaduje provoz sdíleného prostředí a čtení i zápis CRM. Delegace bez těchto práv nabízí omezený výběr pracovníků. | Zabránit změně sebe sama, přidělení silnějších práv a úpravě účtu jen na základě delegace jedné položky. |
| Scheduler, Test Lab a Collaboration | Plánovač a testování potřebují provoz napříč projekty a čtení, zápis i spuštění pro obě automatizace. Collaboration vyžaduje provoz napříč projekty. | Zápis do jednoho grafu nesmí stačit pro výpis globální fronty, spouštění úloh ani zobrazení cizího logu. |
| Galerie a konfigurace | Galerie vyžaduje provoz sdíleného prostředí a čtení i zápis promptů. Nevyhodnocené stránky a administrace jsou vyhrazeny správci. | Projít přímé URL, návrat z historie a změnu uživatele. Přístup ke galerii nesmí odemknout údaje poskytovatele. |
| Přenos | Zapnutá funkce a role příjemce nebo vydavatele. Zůstává samostatná žádost, kontrola příjemce a schválení. | Zamítnout podání bez adresného ticketu a opakované podání. Ověřit, že změna oprávnění neposune koncept do stavu publikováno. |

Jde o mapu rozhodování a plán průběžného pokrytí. Důkazy z konkrétního běhu jsou oddělené v závěru.

## Hranice a další rizika

- Zápis do struktury zahrnuje obsah projektu, jeho vazby a vizuální změny. Popis vzdáleného repozitáře v projektu nezpřístupňuje lokální souborový systém. Přístup k vazbám mimo projekt vyžaduje kontrolu konkrétního cíle. Správa tajemství, spouštění skriptů a přístup k provozní infrastruktuře zůstávají oddělené.
- U členů s omezeným rozsahem se soubory a agenti otevírají v příslušných filtrovaných katalozích. Úprava existujícího úkolu zachová původní přiřazení bez načtení globálního adresáře. Pro přiřazování osob přímo v úkolu a pro přidávání vazeb na automatizace z plátna je ještě nutný výběr respektující rozsah každého cíle. Globální konfiguraci agenta omezený katalog nenabízí.
- Velké výběry se stránkují na obrazovce. Server pro ověření hromadného výběru načítá sadu dostupných položek. U katalogů o desítkách tisíc položek je vhodné změřit objem dat a latenci. Pro automatické dědění týmu by byla nutná jiná politika včetně pravidel při změně členství a auditu.

## Ověření v pracovním stromu 12. 12. 2026

- Release, oddělené testovací databáze PostgreSQL 18. V sadě komponent prošlo 454 testů pro ProjectStructurePage, StructureWorkspace, úkoly, procesní shell a katalog agentů. Původní dva pády při opožděném potvrzení stavu plátna byly skutečnou regresí. Oprava zachovává složení rámečku přijaté serverem po přesunu i po odstranění skupiny.
- Integrační sada pro EditingUiAccessTests, SharedTransferTicketMigrationTests, SharedTransferTicketTests a ApiUserSessionIntegrationTests prošla ve 101 případech.
- Všech 18 případů SharedWorkspaceBrowserTests prošlo s aktivním Keycloakem, simulovanou Entrou, Playwright MCP a testem s reálným modelem OpenAI. Test zadal uživateli agenta s širším rozsahem a ověřil izolaci vybraného projektu. Další případy ověřily konflikt při změně týmu, delegaci workflow, skutečný zápis úkolu přes pravé tlačítko, změnu priority v databázi, Gantt, souhrn, soubory, odebrání práv za běhu, reset hesla a přijetí samostatného konceptu workflow. MCP po změně návrhu hledal starý popisek. Ověřuje nyní názvy čtyř záložek, aktivní záložku a vyhledávání.
- Další běh spojil sedm osobních scénářů a znovu stejnou kontrolu MCP. Prošlo všech osm. U poznámky vložené klávesou Tab test před zadáním ověřuje i fokus plátna. Ostatní testy pokrývají souběh, kontextovou editaci všech větví lokálního katalogu, dvojklik, rychlé potvrzení dialogu a přesun vazeb. Celkem 580 různých úspěšných případů bez dvojího započtení MCP.
- Portability-static po kontrole tří porovnání zobrazovaných názvů a cesty na stránku procesů a odstranění 14 zastaralých položek prošel bez zápisu baseline. Kontrola registru vykreslování prošla pro 1 361 vstupů. Výsledky nejsou dokladem zátěžové zkoušky velké firmy ani přihlášení k reálnému tenantu Entra.

V první linuxové sadě na revizi 981877f08 selhaly obě varianty Held_index_close_preserves_a_later_toolbar_window_and_its_native_state. Místní reprodukce potvrdila chybějící stav okna Health. Změna viditelnosti či minimalizace musí aktualizovat stav plátna, samotné přeměření souřadnic však nesmí během gesta zavřít nabídku. Po oddělení těchto událostí prošlo 63 souvisejících komponentových případů včetně obou reprodukcí. Tato sada se částečně překrývá s předchozími testy.

Stejnou regresi ukázala sada Windows. Po opravě synchronizace oken odhalil Playwright ještě souběh dvou gest. Před kliknutím pravým tlačítkem po zavření panelu Blocks se kontroluje zmizení okna, přijetí zavřeného stavu v plátně i zobrazení nového uzlu. Původní kontrola samotného uzlu mohla projít už před zavřením. Tři po sobě jdoucí běhy celého scénáře včetně kontextové nabídky, priority a potvrzení zápisu v databázi prošly. Poslední statická kontrola prošla bez zápisu baseline s 16 281 zařazenými nálezy.

## Rychlá editace po Focus root

Kontrola kandidáta c6c7c9483 prošla ve všech 18 sdílených scénářích a šesti ze sedmi lokálních. V lokálním editoru při rychlém Tab a Enter zůstala poznámka uložená, ale plátno se vrátilo na kořen. Záznam událostí ukázal druhý výběr kořene po výběru nové poznámky. V samostatné sérii dvanácti rychlých akcí se problém projevil devětkrát. Kontrola fokusu sama o sobě nestačila.

CanvasWorkbench ve společné knihovně volal focusNode znovu po 180 ms. Prohlížeč už provádí po rozložení vlastní korekci zobrazení. Odstranění druhého příkazu v Components ddab1a338634096f68f9e43d90e278ece3997d2f zachovalo novou poznámku vybranou ve dvanácti z dvanácti pokusů. Test komponenty ověřuje právě jedno volání a původní identitu cíle. V serverovém i WebAssembly sandboxu Playwright MCP ověřil jeden výběr kořene a zachování bezprostředně následující volby. Prošlo 653 testů řešení Components. Lokální sestavení sandboxu WebAssembly používá vypnuté AOT, ověření výchozí konfigurace náleží CI knihovny. Aplikace přebírá revizi vývojové větve této knihovny přes pevný odkaz v CI, včetně dříve sloučených aktualizací BaseLib a WebGlLib. Diagnostická instrumentace byla před dalším sestavením odebrána.
