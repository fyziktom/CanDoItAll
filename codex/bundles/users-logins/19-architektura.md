# 19. Jednotné Blazor UI s oprávněními v aplikačních službách

**Návrh rozhodnutí k 15. 12. 2026.** Směr jednoho Blazoru je dohodnutý. Tento dokument vymezuje jeho provedení, doporučené výchozí chování a podmínky ověření. Všechny změny jsou návrhy. Rozsah končí plánem. Nezahrnuje implementaci, vydání ani změny větve main.

**Doporučení.** Ponechat původní pracovní postup každého modulu včetně stavu editoru, vnořených dialogů, příkazů, výsledku a obnovy. Přenést do jeho aplikačních operací ta pravidla sdílení, která dnes vlastní webová stránka nebo samostatná služba ve webovém hostiteli. Převádět vždy jeden ověřitelný postup napříč všemi vstupy. Plošné přepnutí na `Native` by dnes mohlo způsobit chybné autorství, práci s plnými daty a spuštění pod lokálním operátorem. Pouhé obnovení zdrojů bety by ztratilo již fungující kontrolu členství, verzí, účtu a přenosů.

## Jak podklady číst

| Podklad | Rozhodnutí, ke kterému slouží |
|---|---|
| [18. Důkazy vůči vydané betě](18-audit-vuci-bete.md) a [18a. Project Structure a soubory](18a-projekt-a-soubory.md) | Co bylo skutečně pozorováno v prohlížeči a na kontrolních datech. Proč se u stejného objektu lišila nabídka a jak oddělit neplatná data od regrese. |
| [19a. Agenti a konverzace](19a-agenti-a-konverzace.md) | Katalog, týmy, celý editor, poskytovatelé, schopnosti, hlas, souhlas, plovoucí okna a Simple Chats. |
| [19b. Automatizace](19b-automatizace.md) | Dvojí vlastnictví editorů, verze, spouštění, historie, analytika, náklady, živé běhy, manažer, Scheduler a Test Lab. |
| [19c. CRM, galerie a správa](19c-crm-galerie-a-sprava.md) | Sedm ploch CRM/HR, propojení osoby a účtu, granty a přílohy, vložené výběry, nastavení, pluginy a Memory. |
| [19d. Pracovní prostředí](19d-shell-portfolio-a-spoluprace.md) | Přímé adresy, záložky, dashboard, vytváření a správa projektů, Resources a Collaboration. |
| [19e. Rozhodnutí o konkrétních souborech](19e-hranice-a-vyrazeni.md) | Které implementace zachovat, rozdělit, přestat rozvíjet či po převodu vyřadit. Zahrnuje i místa mimo web. |
| [19f. Osobní režim a výkon](19f-lokalni-rezim-a-vykon.md) | Start, desktop, změna profilu, migrace, měření proti skutečné betě a pravidla zastavení. |
| [19g. Plán po fázích](19g-plan-fazi.md) | Návaznosti, minimální zásahy, ověřovací scénáře, rozhodovací body a návrat. Nahrazuje pořadí navržené v 18c. |
| [19h. Inventář komponent](19h-komponenty.csv) a [19i. Scénáře podle adres](19i-trasy-a-scenare.csv) | Dohledání původní komponenty včetně vnořených prvků a konkrétní přejímací zkouška pro každou adresu. |

## 1. Proč se problém opakuje v různých modulech

Hlavní chyba vzniká **před vykreslením**. [SharedWorkspaceNavigation.Resolve](../../../src/App/CanDoItAll.Web/Collaboration/SharedWorkspaceNavigation.cs) podle cesty a sady práv vybírá implementaci stránky. [SharedWorkspaceLayout](../../../src/App/CanDoItAll.Web/Components/Collaboration/SharedWorkspaceLayout.razor) poté volí odlišné vlastníky stavu, klíče instance a způsoby přístupu k datům. Pod stejnou URL proto přihlášený uživatel mění i způsob práce. Rozdíl bývá vidět až při otevření dialogu, dalším výběru, uložení nebo návratu.

| Příčina | Konkrétní projev mimo plátno projektu | Architektonický důsledek |
|---|---|---|
| Výběr stránky supluje oprávnění | `/agents` u člena vždy míří na AssignedAgents. U globálního procesu může široký operátor dostat původní pracovní plochu, zatímco přes projekt dostane katalog. U CRM rozhoduje pořadí podmínek i o cíli Home. | Přidání grantů nemusí zpřístupnit funkci. Jiná URL nesmí změnit původ volání. |
| Sdílí se povrch bez jeho obsluhy | Agentní editor je přepnut na `IdentityOnly`. Workflow vkládá samotné plátno bez původního hostitele náhledu a nastavení. Přehled projektu otevře jinou funkci. | Shodná komponenta a screenshot úvodního stavu nedokládají stejný výsledek. |
| Omezený výsledek se vydává za doménový stav | Nulové počty hierarchie, vyprázdněná konfigurace agenta a filtrované týmy, systémový příznak běžného uzlu. | Další kód rozumně vyhodnotí nesprávná data. Úplná náhrada uložené kolekce z takového formuláře může odstranit skryté položky. |
| Rozhodnutí platí na jiné úrovni | `WebEditingUiAccess` spojuje více oddílů jedním zápisem, široká oprávnění otevřou původní proces s `CaptureLocalAsync`. Collaboration předpokládá místního operátora. | Platná editace nedokazuje oprávnění ke spuštění, nákladu, cizímu vláknu ani účinku nástroje. |
| Původní stránka má implicitní načítání a efekty | Settings mimo Providers spouští načtení Secrets, CRM má výběr všech projektů, dashboard souhrnný snímek profilu. Náhled hlasu může nejprve ukládat. | I pouhé připojení původní stránky nebo otevření dialogu může být příliš široké. Prověřovat závislosti ještě před renderem. |
| Stav má chybnou dobu platnosti | Portfolio může zachovat starý výběr po změně parametrů, katalog přijít o koncept, dotaz A se vrátit do dialogu B. Volba verze na kartě nemusí přežít až ke spuštění. | Oddělit identitu cíle, verzi dat, revizi oprávnění a život otevřeného okna. |
| Potvrzení se zaměňuje s následným čtením | Po uložení grantu se znovu načítá editor. Vytvoření projektu, startovní objekty a návrat do přehledu mají samostatný výsledek. | Výpadek čtení nesmí vyvolat druhý zápis. Počet položek nesmí měnit význam příkazu. |
| Test má užší záběr než slib funkce | Otevření správné URL a vykreslený povrch mohou projít i bez poslední záložky, správné služby, vedlejšího účinku nebo čitelného výsledku po reloadu. | Přejímka musí projít celý postup se stejným příkazem, uloženými daty, odmítnutím i časem. |

**Co zachovat.** Existující členství a funkce projektu, přímé granty, vazbu na konkrétní publikaci, kontrolu identity souboru a jeho obsahu, účtové vlastnictví Simple Chats, průvodce, hostitele dialogů a oken, oddělené uživatelské preference, omezení přenosů, původní aplikační výsledky a ochranu před souběhem. Zásah se zaměřuje na rozhodování a řízení kolem těchto částí. [Příloha 19e](19e-hranice-a-vyrazeni.md) určuje podmínky převzetí.

## 2. Cílové rozdělení odpovědností

**Jedna operace má jednoho vlastníka pravidel a jedna otevřená editace jednoho vlastníka stavu.** Jednotná implementace nevylučuje současně otevřít dvě nezávislé editace. Vztah mezi stránkou a komponentou zůstane podle [UI component seams](../../../docs/architecture/ui-component-seams.md).

| Vrstva | Co má dělat | Co jí nepřísluší |
|---|---|---|
| Hostitel a sestavení služeb | Vybrat důvěryhodný způsob získání aktéra, ověřit relaci, profil a dostupné zařízení. Převést web, desktop, API a systémový úkol na rozlišitelné původy. | Nahrazovat stránku modulu, sestavovat jeho katalog nebo spouštět odlišnou konverzaci. |
| Blazor stránka a původní správce editace | Převzít typovaný cíl, načíst oprávněnou podobu, držet koncept, validaci, výběr a návrat. Předat dětem stav a přijímat záměry. | Číst účty, rozhodovat o obsahu cizích dat nebo měnit doménový typ podle role. |
| Aplikační služba vlastníka | Vyhodnotit pravidla operace, omezit dotaz, ověřit vazby a verze, provést právě povolenou změnu a vrátit výsledek. | Záviset na URL, komponentě, ClaimsPrincipal či přítomnosti Blazor obvodu. |
| Doména a persistence | Vynutit invarianty, souběh, jednoznačnost přijetí a konzistentní uložení. Zpřístupnit dotaz omezený už před stránkováním. | Domýšlet, kdo je přihlášen v UI. |
| Vykonavatel běhu a integrace | Převzít serverem ověřený rozsah úkolu, znovu ověřit plánovaný účinek a jeho cíl. Zaznamenat původ, přijetí, stav a výsledek. | Zvyšovat oprávnění po odpojení, změně profilu nebo při opakování. |

### Kam změny umístit

- Následovat existující směry závislostí. `CanDoItAll.Web` zná HTTP a Blazor, `CanDoItAll.Composition` propojuje moduly. Ve webu převést `WebCurrentPrincipalResolver` na vstup do již existujících smluv operací. Tam, kde chybí, předávat úzkou typovanou informaci o původu. Stávající lokální přímé volání nesmí kvůli sjednocení projít vlastním HTTP API, serializací ani načtením účtu.
- Projects již odkazuje na Projects.Contracts, Workspace na Projects. Pravidlo členství patří na stranu projektu. Přímou závislost Projects → Workspace by vznikl cyklus. Pokud Projects potřebuje výsledek ověření účtu, spotřebuje úzkou smlouvu v dosažitelném projektu, kterou složení spojí s poskytovatelem účtu. Ověřený kontext nesmí být vytvořitelný z polí formuláře. Nevkládat do Contracts implementaci s přístupem do databáze.
- AgentFramework odkazuje na CrmHr i Workbench, Processes na AgentFramework. Workbench už používá Processes.Application a Projections. U výběru agenta a spouštění procesu použít existující rozhraní mostu a aplikační smlouvy. Nepřidávat opačnou referenci na kompletní implementaci procesů nebo agentů. Autoritu při výkonu kontroluje i runtime.
- `IEditingUiAccess.OpenAsync/ValidateAsync` zachovat jako kontrolu platnosti editace. U `WebEditingUiAccess` zrušit automatickou volbu CRM pro nerozpoznaný případ, každý druh přidělit explicitně. Dvojice „čtení/zápis“ nestačí jako smlouva pro všechny příkazy. Rozlišit možnosti u konkrétní operace a vracet je s její projekcí.
- Nevytvářet univerzální správce všech obrazovek, další katalog práv ve webu ani jeden obecný příkaz s textovým názvem akce. V prvním kroku využít stávající typy účtu, projektové reference, verzí a výsledků. Sdílet jen významy prokazatelně stejné nejméně ve dvou postupech. Nové rozhraní má cenu na hranici modulu nebo při dvou reálných zdrojích. Dílčí soubory stejné třídy jsou pořád jeden vlastník stavu.

### Jak má projít jeden požadavek

1. **Vstup.** Ověřený původ vybere hostitel podle skutečného volajícího. Místní interaktivní operátor, přihlášený účet včetně správce, klient API a plánovaná práce mají odlišný původ. Samotný příznak Personal nedává lokální identitu požadavku API. Chybějící nebo propadlý původ ve sdíleném režimu vede k odmítnutí.
2. **Cíl.** Adresu, volbu z karty, dialogu nebo zkratky převede původní modul na shodný typ cíle. Podle povahy operace obsahuje profil, druh a ID, životnost projektu, verzi dokumentu či publikace, zdroj vazby a účel. Pro vytvoření místo neexistujícího ID ověřit cílový kontejner a oprávnění vytvořit. Nezaměňovat profil, instanci projektu, verzi dat a generaci práv.
3. **Dotaz.** Služba před sestavením projekce vymezí čitelné cíle. Až potom hledá, třídí, stránkuje, počítá a sestaví seznam dostupných akcí. Stejné omezení platí pro názvy, miniatury, automatické doplnění, sloupce, export a zdroj vložených výběrů. Právo použít model nebo referenci nepředává konfiguraci či hodnotu tajemství. Při oddělených úložištích předat omezenou množinu klíčů nebo filtrovaný dotaz k datům. Neskenovat všechny účty a nenačítat celý graf pro každý řádek.
4. **Prezentace.** Výsledek nese povolená data, verzi a typované možnosti konkrétních akcí. UI mapuje důvod na text. U známého objektu zachovat obvyklou pozici nepovolené akce, deaktivovat ji a vysvětlit omezení. Neexistenci přístupu k samotnému objektu nesmí prozradit ani název, počet nebo důvod. Odlišit dočasný výpadek, neúplný souhrn, nepotvrzený přístup, konflikt a prázdný výsledek. Skrýt citlivé podrobnosti i ze stavu klienta.
5. **Příkaz.** Předat přesný záměr a změnu, očekávanou verzi, cíl a existující identitu podání. Služba znovu ověří skutečného volajícího a všechny dotčené vazby. Ve stejné databázi svázat ověření členství, verze a změnu podmíněným zápisem či transakcí. Změnu v jiném úložišti nelze označit za atomickou jedním lokálním zámkem. U ní určit okamžik přijetí, znovu prověřit platnost při předání a před nevratným účinkem, vrátit dohledatelný stav jednotlivých kroků. Odmítnout neověřitelný účinek. Žádné přepsání skrytých polí z oříznutého čtení.
6. **Dokončení.** Odlišit zamítnutí před zápisem včetně konfliktu, potvrzený zápis, potvrzený zápis s dalším problémem a skutečně neznámý výsledek. Zachovat potvrzení a vydat dokončení jednou. Po problému s načtením opakovat jen čtení. U neznámého nejprve dohledat podání v rozsahu původního aktéra. Během zápisu rozlišit odeslaný snímek od aktuálního konceptu. Při obnově ponechat novější editace i `EditContext`, obdobně jako v `CrmHrDraftReconciler`.
7. **Další události.** Odebírat události a obnovovat výsledek pouze pro stále dostupný cíl. Dokončení starého dotazu nesmí přepsat nový výběr. Přístup k výsledku, událostem, detailům, řízení a zrušení cizí práce ověřovat odděleně. Totéž pro asynchronní soubor, chat a navázaný nástroj.

## 3. Model oprávnění a dosud otevřená produktová rozhodnutí

**Pro každou akci vyjmenovat podporované důvody přístupu.** U přímého přidělení je účinný průnik oprávnění modulu, grantu a pravidel konkrétního cíle. Čtení publikace přes projekt je jiná legitimní cesta s vlastním rozsahem a konkrétní verzí. Vyhodnotit každou cestu jako celek. Nekombinovat například projektový přístup k verzi 2 s právem měnit nesouvisející současnou verzi. Zachovat platné výjimky a výslovné zákazy v příslušném rozsahu. U vazby na další objekt ověřit i jeho použití pro zamýšlený účel. Výsledek pro UI je informace platná v čase načtení. Serverové rozhodnutí o příkazu vzniká z aktuálních podkladů.

Dnes existují `AccountResourceRights.Read/Edit/Execute/Delegate` a `ProjectWorkspaceFeatures.EditStructure/EditMetadata/Files/Gantt/EditSchedule/ManagerSummary`. Například `ProjectWorkspaceAccess.Ceiling` pro editora umožňuje všech šest, `Defaults` přidává k souborům jen editaci struktury a metadat. Vysvětlit účinná práva přímo v administraci. Nerozšiřovat starou hodnotu na nové účinky bez výslovného migračního rozhodnutí.

| Situace | Doporučený význam pro sjednocení |
|---|---|
| Osobní operátor | Zachovat veškeré možnosti bety, stávající podmínky dostupnosti zařízení, konfiguraci a původní práci s daty. Oprávnění přihlášeného API klienta se nadále vyhodnocují samostatně. |
| Správce Shared | Zpřístupnit běžné funkce a správu v podporovaném prostředí se skutečnou identitou správce. Neměnit původ na LocalOperator. Oddělit operace fyzického zařízení, práci s tajemstvími a obsah soukromých vláken. |
| Autor či vedoucí se zápisem struktury | Vrátit úplné původní příkazy nad běžnými uzly včetně editace, mazání, přesunů, vazeb, stavu, priorit a poznámek. Pro skutečné systémové objekty zachovat původní invarianty. Přidání odkazu vyžaduje dostupný cíl. Spuštění a změna obsahu jsou odlišné operace. Zápis do jedné struktury nesmí vyžadovat globální správu. |
| Práce s dokumentem | Ke změně obsahu je třeba současně přístup k souborům a zápis do struktury daného projektu. Zachovat výjimky pro jednotlivé přílohy, ověření revize a možností úložiště. Předání souboru modelu vyžaduje samostatné povolení a oprávněný výběr konkrétního souboru. |
| Vedoucí v CRM | Zvlášť právo vybrat příjemce, delegovat daný zdroj a rozsah příjemce. Doporučuji cílovou skupinu pracovníků vymezit explicitně, nikoli odhadovat podle názvu funkce. Výběr všichni/tým/tag je prozatím potvrzený snímek všech odpovídajících dostupných položek i přes stránky. Dynamickou dědičnost řešit zvlášť. Zobrazit dopad, počet, přidání proti nahrazení, vynechané položky v bezpečném rozsahu a potřebný projekt. Nepřidat automaticky další práva. |
| Editor agenta a uživatel chatu | Editace přidělené definice má otevřít původní editor včetně všech povolených oddílů. Oddělit přiřazení schváleného modelu, osobní volby, správu přihlašovacích údajů, správu nástrojů a skutečné použití. Úprava definice neznamená automatický souhlas s nákladem. |
| Vlastník workflow, procesu či testu | Zvlášť čtení verze, změna konceptu, publikace, kopie, spuštění a povolené dopady. Výběry agentů, zdrojů, promptů, rolí a projektů musí mít odpovídající účel. Stejná verze od karty až k potvrzení. |
| Historie, manažer, náklady | V katalogu zachovat možnost hledat přes všechny dostupné běhy. Projekt a detail nastaví explicitní předfiltr. Vlastní, týmová a provozní historie jsou samostatné rozsahy. Graf, export i chat manažera musí používat shodná omezení. Obsah požadavků a cenu posuzovat zvlášť. |
| Zprávy, soukromé chaty a plány | Soukromý obsah ve sdílené instanci patří jen vlastníkovi a určeným příjemcům. Historická vlákna bez vlastníka nepřidělovat. U Collaboration oddělit týmové vyřízení a osobní přečtení. Běh po odhlášení vyžaduje výslovné, odvolatelné pověření. |

Rozhodnutí z 15. prosince 2026 platí i pro existující účty. Samotné oprávnění správce nezakládá přístup k cizímu soukromému chatu. Z dřívějších oprávnění k souborům ani z dřívějšího zapnutí plánu neodvozovat souhlas s předáním modelu nebo během na pozadí. Historický rozbor 19a popisuje původní stav. Aktuální ověření a omezení eviduje [záznam 21](21-sjednoceni-a-prijimka.md). Pojmenované role jsou testovací scénáře. Bez seznamu skutečných účinných oprávnění nelze vysvětlit konkrétní účet jeho názvem.

## 4. Životnost, průběžná práce a náklady

| Co má vlastní životnost | Klíč a reakce na změnu |
|---|---|
| Přihlášená relace | Instance, profil, subjekt, generace oprávnění. Změna zneplatní původní kontext, odpojí staré odběry a zastaví nové příkazy. Nesmí čekat jen na další ruční načtení. Při nedostupném ověření omezit chráněné operace a umožnit nové ověření. |
| Záložka a cílový editor | Cíl včetně životnosti a záměru, samostatná identita otevření. Změna filtru či sekce zachová koncept. Změna cíle výslovně vyřeší neuloženou práci. Kontext zůstane svázán i s odpojeným plovoucím oknem, které nemusí dědit hodnoty rodiče. |
| Vedlejší dialog, výběr a načítání | Samostatný požadavek a zrušení pro každé otevření. Ověřit souvislost s rodičem před převzetím výsledku. Při odvolání ukončit práci s chráněným obsahem i v náhledu, zrušit odběry a vyčistit dočasné údaje. |
| Podání | Stabilní identita vázaná na původ, cíl a obsah. Potvrzení může přežít zánik UI. Po změně osoby nezobrazit ani cizí koncept, ani citlivé údaje z potvrzení. Uložený odkaz prověřovat na serveru. |
| Běh | Uložený původ a nejvýše schválené dopady. Při dalším kroku, nástroji i pokračování ověřit účel, revize, oprávnění a souhlas. Po odvolání zabránit novému účinku, dokončit nezbytný bezpečný úklid a zachovat faktický stav již přijatého účinku. |
| Cache a události | Zachovat osobní klíče v Personal. Pro účtová data začít omezeným dotazem. Výsledky sdílet jen při prokázané stejné viditelnosti včetně profilu a příslušných revizí. Invalidovat při změně členství, grantů, objektu či profilu. Zkontrolovat i titulek, počet, odkaz, stream a data připravovaná agentovi. |

V osobním režimu nepřidávat časovače kontrolující přihlášení nebo serverová oprávnění ke každému gestu. Sdílený hostitel může spojovat kontrolu stejné relace pro jednu operaci a využít oznámení o změnách. Ochranu před zápisem při odebrání práva ponechat. Sledování stavu běhu oddělit od sledování relace. V [19f](19f-lokalni-rezim-a-vykon.md) je samostatný postup pro lokální výkon.

## 5. Rozsah a jistota zjištění

- Kontrolovaný stav je `development` nad `bddd22fa4249517541f65528cfe31274f0936285` s již přítomnými 20 změnami sledovaných souborů. Strom sledovaných souborů `0fcca832a27378825b1d93ca521a6733e9a53a3f`. Místní main a tag bety ukazují na `42e826806b9423e720ab8e1513854ae185dc150f`. [18g](18g-rozsah-zmen.csv) uvádí 369 rozdílů vůči main. Odkazy na řádky platí pro tento stav.
- [19h](19h-komponenty.csv) obsahuje všechny sledované soubory Razor pod `src/App`, `src/Modules`, `src/MAF` a `src/UI`. Z 651 jde o 53 importů, 34 souborů s trasou a 564 dalších komponent. Proti 623 v betě je 28 přidaných, 49 změněných, 574 obsahově stejných, žádný odstraněný. **22 z 34 souborů s trasou je obsahově stejných jako v betě.** Web přitom může tyto stránky obejít nebo jim předat jiné služby. Právě proto by kontrola pouze rozdílu Razor minula podstatnou část problému.
- `prvky` vybírá podle názvu možná vnořená okna, editory, výběry a panely v 455 souborech. `prime_znacky` obsahuje jména souborů s přímou značkou komponenty. Jde o textový index včetně možných shod jmen, nikoli sémantickou vazbu. `zmenene_prilohy` je jen rozdíl souborů se shodnou předponou včetně `.razor.`. Dynamické dialogy, částečné třídy s jiným názvem, RenderFragment, služby, DI a zejména skutečná aktivace vyžadují dohledání zvlášť. Inventář uživatelských ploch nezahrnuje vývojové sandboxy a UI instalátoru. Způsob startu instalovaného výrobku je posouzen zvlášť.
- Přímé deklarace `ProjectReference` se v porovnání projektových souborů s betou nezměnily. V projektu webu přibyl balík OpenID Connect, v projektu Playwright dvě vložené zkušební pomůcky. To nevylučuje změnu běhových závislostí. Omezený snímek CodeAnalytics s 12 projekty, 1 587 dokumenty a 81 diagnostikami hlásil blokující chyby. Navazující dotazy CodeAnalytics jsem po delším čekání ukončila. Směry závislostí výše jsem proto kontrolovala přímo v XML projektů a zdrojích. Nejde o čisté sestavení ani důkaz absence cyklů v celé sestavené aplikaci.
- Toto kolo je statická revize a návrh. Výsledky z prohlížeče jsou převzaté z [auditu 18](18-audit-vuci-bete.md). Jeho 234 odpovědí HTTP nedokazuje provedení 234 pracovních postupů. [19i](19i-trasy-a-scenare.csv) popisuje budoucí testy. Zde uvedená rizika přístupu, souběhu a výkonu bez provozního důkazu nelze označovat za potvrzený únik, přepsání dat nebo naměřené zpomalení.

## C# Architecture Gate Result

**Stav revize současné implementace — Blocked.** Schválený směr lze rozpracovat podle plánu. Současné řešení nesplňuje podmínky pro rozšíření přístupu pouhým přepojením stránek.

### Nálezy

| Závažnost | Nález | Důkaz | Nutná akce |
|---|---|---|---|
| Blokuje rozšíření přístupu | Implicitní lokální autorita při spouštění a autorství | `ProcessWorkspaceShell.razor` 1158 a 1191, `CollaborationService.Support.cs` 186–211 | Určit aktéra při vstupu, prokázat ho u samotného účinku a při pokračování. |
| Blokuje připojení původního hostitele | Příliš široké vstupy ještě před vykreslením | `SettingsPage.razor.cs` 40–77, `CrmHrAssignmentsPage.razor` 763–789, `DashboardSnapshotCache.cs` 95–125 | Dotazy a odběry omezit u zdroje. U zakázaných částí ověřit nulové načítání. |
| Blokuje převzetí editoru | Druhý vlastník editace nebo úplný zápis z částečné projekce | [19a](19a-agenti-a-konverzace.md) oddíl 2, [19b](19b-automatizace.md) oddíly 2–3, [19c](19c-crm-galerie-a-sprava.md) oddíl o grantech | Vrátit jediný koncept a potvrzení, zachovat skrytá data i novější text, obnovit bez opakování mutace. |
| Blokuje tvrzení o shodě | Osobní start, aktivace profilu a výkon nejsou proti betě dostatečně doloženy | [19f](19f-lokalni-rezim-a-vykon.md) odlišuje starší měření i nový postup | Obnovit kopii profilu, porovnat výkon a chování na desktopu i webu. |

### Směr závislostí a pořadí změny smluv

Před změnou registrací upřesnit původ ve stávajících voláních, ověřenou referenci cíle ve čtení, verzi a přípustný rozsah změny v příkazu a výsledek přijetí. U běhů nejprve kontrakt uloženého původu a čitelnost historických záznamů. Následují implementace ve vlastnících a teprve poté napojení stránky. Převodník identity má místo na rozhraní webu a aplikačního volání, protože důvěryhodné vstupy jsou skutečně odlišné. Pro volbu stránky není důvod přidat továrnu. Podmínka na stránce by minula příkaz odjinud a přepnutí všech účtů na Native by převzalo současné předpoklady lokálního operátora.

### Dílčí třídy a vytváření objektů

Rozšíření `MainLayout.*`, `ProjectStructurePage.*` nebo `SharedAutomationCatalog.Processes.cs` o další část s vlastní politikou by problém pouze přesunulo. Při revizi každého kroku odmítnout nové rozhodování o účtu uvnitř stránky, vnořené náhradní služby a hledání závislostí za běhu přes `IServiceProvider` v aplikační logice. Do původního správce vstupuje konkrétní operace z konstruktoru. Nové pravidlo musí být samostatně volatelné bez sestavení stránky. Složení zůstane v hostiteli, bez nové zpětné závislosti modulů.

### Důkaz testovatelnosti

Pro tři první ověření navrhuji samostatně testovat výběr posledních šesti při šesti novějších skrytých položkách, explicitní sloučení grantů u jediného agenta s dřívějším zápisem a zachování rozpracovaného textu při změně revize vybraného promptu. Pravidla ověřit bez Blazoru. Skutečné filtrování, stránkování a konflikty zopakovat v PostgreSQL. Integrační kontrola musí sestavit oba režimy reálnou registrací služeb, provést stejné volání z otevřeného uživatelského kontextu a potvrdit vybranou implementaci, skutečný původ a výsledek v úložišti. Připojit přímý autorizovaný vstup API, pokud jej produkt poskytuje, a pokračování vykonavatele po ukončení UI. Samotné vyřešení typu z DI nic z toho nepotvrzuje.

### Rozhodnutí o pokračování

Doporučuji postup podle [fází 0–9](19g-plan-fazi.md). Před přijetím každého kroku znovu posoudit skutečné závislosti, testy, chování osobní instalace i zachování účinných omezení. Pokud je k nové funkci třeba druhý vlastník téže práce, vrátit návrh k příslušné smlouvě. Zpráva sama nepotvrzuje technickou připravenost ani souhlas s vydáním.
