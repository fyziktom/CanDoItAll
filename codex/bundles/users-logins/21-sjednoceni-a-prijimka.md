# 21. Jednotné Blazor UI a ověření uživatelských postupů

Pracovní stav nad `development` (`bddd22f`) dne 15. 12. 2026. Navazuje na [ochranu dat](20-aktivace-a-testy.md) a [plán 0–9](19g-plan-fazi.md). Referencí je místní `main` na vydané `v0.3.1-beta.1` (`42e8268`). Větev `main` zůstala beze změn. Sestavení nebylo vydáno. Testy používají oddělené profily. Ruční ověření běží nad samostatnými ukázkovými daty. Starší instance na portech 5231 a 5232 a běžící aplikace na 5032 nedokládají chování této revize.

## Co se změnilo a jak se pozná správný výsledek

| Oblast | Kontrola změny | Meze |
|---|---|---|
| 0–1. Osobní data | Samostatný vydaný Windows host, kontrola původu kopie, obnova databáze a pracovního adresáře a spuštění kandidáta nad kopií s týmž souborem. Ověřit otevření přes nabídku i dvojklik do FileInteraction. | Výměna adresáře bez odpovídající databáze není obnova. Do upgradované kopie se nevrací staré binárky. |
| 2. Přístup a životnost | Každý druh editoru má výslovné pravidlo. Neznámý druh je odmítnut. Práce nad strukturou používá konkrétní ID, životnost a možnosti projektu. Při změně účtu nebo projektu starý editor nesmí pokračovat. | Oddělit čtení a zápis. Skrytá akce nenahrazuje ověření ve službě. Kontrola konfigurace pro všechny druhy odložených účinků zůstává samostatná. |
| 3. Dashboard a karty | Posledních šest přístupných projektů se vybírá po omezení dotazu. Ověřit s více novějšími nepřístupnými projekty. Odebraný projekt včetně jeho jména zmizí z nabídky karet a historie. | Součty celé organizace, uživatelská cache a zdroje statistik vyžadují vlastní pravidla. |
| 3. Workforce | Přidání přes tým, štítek či celou množinu má stejnou sémantiku i pro jedinou shodu. Jednotlivá karta umožňuje změnit dosavadní oprávnění. Po zápisu a chybě obnovení nenabádat k opakování zápisu. | Bez práva delegace a přístupu k příslušné položce nelze přidělení vynutit. Zkusit také dvě souběžná okna. |
| 3. Galerie | Během kontroly přístupu změnit parametry. Použije se poslední požadavek právě jednou. Reprodukce v komponentovém testu nejprve vyvolávala chybu se žádostí o opakování. | Zvlášť je ověřována vložená galerie v editoru workflow. |
| 4. Portfolio a struktura | Původní ProjectsBoard dostává vazby a počty jen mezi viditelnými projekty. Ověřit kořen a děti se skrytým sourozencem. U souboru otevřít nabídku, změnit název a ověřit původní metadata uloženého souboru. Obnovení seznamu a otevření v Resources musí ukázat shodný obsah. | Čtenář bez zápisu neuvidí editaci. Omezení přístupu k souboru je nezávislé. Systémové uzly se nesmí vydávat za uživatelské a opačně. |
| 5. Agenti a chat | Editor identity využívá původní AgentDetailsDialog a AgentEditorSession. Otevřít dvojklikem, upravit identitu, explicitně otevřít plovoucí chat, změnit projekt a znovu ověřit viditelnost. Simple Chats zkusit i bez čtení agentů. | Oprávnění k identitě nepovoluje nastavení nástrojů, tajné hodnoty a všechny ostatní části agenta. Samotný výsledek modelu nedokládá neodeslání cizího kontextu. |
| 6. Workflow | Otevřít galerii v původním WorkflowCanvasEditor. Zkusit poskytovatele bez určené ceny, opravit cenu, uložit dvakrát bez uzavření rozpracovaného editoru. Zkontrolovat přesnou verzi promptu po znovuotevření. | Výběr konkrétní publikace a otevření současné definice musí mít zřetelně odlišný účel. Při nepotvrzené dostupnosti nepoužít jinou verzi. |
| 6–7. Procesy a historie | Odlišit publikaci v projektu od přímo uděleného přístupu ke globálnímu návrhu. Ověřit historii, náklady a manažera z katalogu, ze struktury vstoupit ve správném projektu. | Globální historie přiřazených běhů neprokazuje podporu projektové historie, živých akcí, plánů a podprocesů pod identitou člena. |
| 8. Ostatní moduly | Přímá adresa i navigace. Zvlášť projít každou ze sedmi částí CRM, Collaboration, plánovač, Test Lab a správcovské stránky. Stejným účtem ověřit vstup i odmítnutí mimo rozsah. | Načtení a dostupnost ovládacího prvku nedokládá přijetí všech příkazů, účinky a obnovu po přerušení. |

## Rozhodnutí pro existující data z 15. prosince 2026

* Ke změně obsahu projektu je nutná kombinace Files a EditStructure v účinném oprávnění. Vztahuje se na upravitelné textové soubory spravované projektem. Rozhodnutí o konkrétním otisku cizího souboru zůstává platné jen pro přečtené bajty. Změna obsahu používá kontrolu revize při zápisu, opakovanou kontrolu oprávnění a kontrolu obsahu stejným skenerem jako při vložení.
* Nový příznak SendFilesToModel je nezávislý na zápisu struktury. Vyžaduje zároveň Files. Starým členstvím s výchozími příznaky ani se starým plným výčtem se nepřidá. V přiřazeném chatu vedoucího ověřit odebrání i v otevřeném okně. Právo ke čtení souboru přitom zůstává. Dříve odeslaná data tím nelze odvolat. Ověřená cesta je připojení konkrétní přílohy projektu v přiděleném chatu. Samostatně zůstávají ostatní zdroje kontextu, správcovské nástroje a explicitní vstupy operátora.
* Soukromé konverzace jsou určené jen vlastníkům a konkrétním příjemcům. V Simple Chats se vyhodnocuje vlastník, včetně konfigurací vytvořeného správce. Jeho rezervovaný identifikátor nesmí být identifikátorem člena. Neexistuje automatické převzetí starých řádků bez vlastníka. Vlákna organizace v Collaboration mají jiný význam. Případné adresné sdílení soukromé konverzace vyžaduje evidenci příjemce. Není odvozeno z přístupu k šabloně.
* Uložením ve sdíleném plánovači vzniká pozastavená verze. Obsluha musí zvolit **Authorize runs after sign-out** a může zvolit **Revoke background runs**. Povolení se váže na instanci, profil, plán, jeho revizi a účet včetně generace přihlášení. Vlastní odhlášení již udělené pověření nezruší. Změna plánu, jeho pozastavení či zánik oprávnění brání dalšímu spuštění. Již přijatý běh má vlastní pravidla ukončení. Samotná příprava ani evidence dřívějšího běhu nezakládá právo na nový pokus. Migrace 20261215212734_AddSchedulerMandate doplňuje volitelný sloupec. U starých řádků zůstane prázdný. Osobní plánovač nadále používá původní přepínač Enabled after save.

## Měření osobního režimu

Izolovaný PostgreSQL 18.6 a samostatný Windows host. Ověřený distribuční archiv bety, stejná syntetická předloha, stejná cesta, logická databáze a obnova před porovnáním. Otisk testovacího textu SHA-256 `9DB3F0131594865E6069C3C77A7F56821C1EF3CB14693DEC77EE9F4442E82402`. Zahřívací průchod se do výsledku nezapočítává. V A/A po 50 dvojicích měly Projects mediány 117,69 a 118,83 ms, Dashboard 61,12 a 59,71 ms. Poté pět střídavých bloků AB, BA, AB, BA, AB po 100 dvojicích pro každou variantu, vždy závěrečná kontrola načtení stejného projektu a akce Fit canvas.

| Měřená operace | Beta, medián | Kandidát, medián | Beta, p95 | Kandidát, p95 |
|---|---:|---:|---:|---:|
| Start hostitele, 5 běhů | 7 656 ms | 7 172 ms | — | — |
| Přechod na Projects, 500 běhů | 120,34 ms | 119,05 ms | 138,58 ms | 137,12 ms |
| Přechod na Dashboard, 500 běhů | 59,21 ms | 57,62 ms | 75,62 ms | 71,48 ms |

Měření proběhlo v průběhu práce před následnými úpravami přerušení čtení a výběru verzí. V jednom bloku se v protokolu při přechodu ze stránky objevilo dokončení již zrušeného čtení. Kontrola zrušení nyní obklopuje čtení. Tabulka hodnotí jen uvedené operace. Neprokazuje výkon všech editorů, testy náběhu na velkých datech ani nulový rozdíl celé aplikace.

Poslední kontrola po migraci pověření proběhla samostatně v pořadí kandidát, beta, beta, kandidát, po 50 dvojicích. Pořadí bylo důležité. U Projects byl v první dvojici kandidát o 2,76 ms pomalejší, ve druhé o 6,60 ms rychlejší. Souhrn kontrolních 100 přechodů na variantu je zde oddělený od výše uvedených 500. Tato malá série nedovoluje potvrdit ani vyloučit změnu v pomalejších odpovědích Dashboardu.

| Kontrolní série | Beta, medián | Kandidát, medián | Beta, p95 | Kandidát, p95 |
|---|---:|---:|---:|---:|
| Projects | 122,54 ms | 119,71 ms | 142,05 ms | 134,77 ms |
| Dashboard | 56,46 ms | 56,57 ms | 69,29 ms | 74,75 ms |

## Co převzala společná obsluha

- `WebEditingUiAccess` přiděluje explicitní pravidlo druhu editace. Záměna vlastníka, profilu či projektu ruší přístup. Každá struktura dostává vlastní pozorování se zdrojem oprávnění. Změna otevřené karty nepřepíše oprávnění souběžně otevřeného projektu. Přístup ke galerii kontroluje i vlastníka.
- `AccountResourceAccess` kombinuje rozsah modulu a práva konkrétního cíle. Přidání týmu nebo štítku zachová existující individuální přístup a nedává právo předat členství jiného člověka. Přehled karet a titulky se po odebrání přístupu čistí i v historii. Ve výběru promptu má přednost nejnovější požadavek.
- `ProjectStructureMemberAccess` používá skutečné systémové příznaky. Při zápisu kontroluje i původní podobu před filtrovaným zobrazením souboru. Změna názvu nezahazuje metadata úložiště. Chybějící identifikátor úložiště se nesmí doplnit z výchozí konfigurace jiného profilu. Starší záznamy se samovolně nepřevazují.
- `AgentDetailsDialog` je opět vlastníkem editoru i pro přidělenou identitu. Samostatný `SharedAgentEditor` byl odebrán. Přihlášenému účtu s povolením pro identitu se načítají jen schválená pole. Kontrolují se také revize, relace, společné projekty a zrušení oprávnění při otevřeném editoru.
- `WorkflowCanvasEditor` používá původní výběr promptu. Odkaz na konkrétní vydanou verzi zůstává na této verzi. Uložený návrh mění očekávanou revizi, zachovává vlastníka editace a umožňuje další zápis. Změna konceptu nepřepne spuštění na jinou verzi bez výslovné volby.
- `ProcessExecutableDefinitionResolver` ověřuje přímou publikaci i aktuálnost načtené definice. Interaktivní spuštění ve sdíleném režimu zachycuje relaci operátora. Totožný požadavek od jiné relace nemá převzít předchozí běh. Přístup napříč projekty vyžaduje zvlášť pokrytí projektů i provozní práva.
- `AccountCollaborationWorkspace` odvozuje autora ze skutečného účtu a přístup ověřuje při čtení i zápisu. Původní osobní a automatické cesty zůstaly oddělené. Samostatně je nutné potvrdit pravidla historických vláken.

## Podklady k ruční zkoušce

Dvojice 5251 a 5252 má oddělené databáze se syntetickými projekty a lokální zkušební antivirovou službu. Přihlašovací údaje jsou jen u této dvojice mimo repozitář. Testovací profily se nesmějí používat pro běžná data. Prohlížeč může sdílet cookies pro localhost přes porty. Porovnávat v samostatných profilech.

[Záznam položek nabídky](proof/21-menu.json) odpovídá ověřenému sestavení po migraci pověření. Každý ze čtyř vstupů otevřel text souboru `zadani.txt` v původním FileInteraction dvojklikem i přes Open. Nabídka obsahovala Open, Edit, Delete, Priority, Marker i Progress. Osobní uživatel a správce měli 26 akcí nejvyšší úrovně, vedoucí 23 a autor 22. Vedoucí v katalogu otevřel editor agenta, Simple Chats i plovoucí výběr.

| Zbývající rozdíl nabídky | Jak se má posuzovat |
|---|---|
| Summary | Aplikace používá u členů právo Manager Summary, pro změnu stavu navíc zápis do struktury a dostupný upravitelný řádek. Export XLSX vyžaduje přístup k souborům a úspěšnou kontrolu obsahu. Export Ganttu do MMD zatím není mezi povolenými formáty člena. |
| Test | Vstup do Test Lab má vlastní provozní pravidla. Samotný zápis struktury nestačí. Ověřit účelově omezené spuštění pro jeden projekt. |
| Move descendants to subproject | Oprávnění k oběma projektům, přesun vazeb souborů, lidí a dalších cílů a atomické uložení zůstávají otevřené. |
| Infrastructure | Skupina zahrnuje privilegované zdroje. Zvlášť vyhodnotit každý příkaz, úložiště a použití chráněné hodnoty. |

[Úplná měření po jednotlivých vzorcích](proof/21-personal-times.json) a [pokrytí podle deklarované adresy](21-trasy.csv) oddělují skutečně ověřený průchod od dalších potřebných kontrol. Přímé odmítnutí přístupu na stránku je pouze jeden scénář.


**Společná změna textu.** Vedoucí nahrál `zapis-k-uprave.txt`, autor otevřel text z Resources, uložil změnu a vedoucí stejný text znovu otevřel. Soubor `zadani.txt` se záznamem o schválení konkrétní verze zůstává čitelný v původním prohlížeči. Samotný zápis do struktury nesmí zpřístupnit jinou verzi. Uživatel s právem k odeslání do modelu připojí konkrétní povolenou přílohu. Po odebrání tohoto práva nesmí rozpracovaná zpráva odeslat její obsah a uživatel ji stále může otevřít v projektu.

## Co prošlo a jak to zopakovat

[Počty a jména testů](proof/21-tests.json) se vztahují na pracovní strom z 15. prosince. Záznam obsahuje také identifikátory stromů Git pro zdroje, testy a nástroje a SHA-256 webového sestavení připraveného k ruční zkoušce. Nepoužívat jako potvrzení vydání. Lokální knihovny byly načítány přes `-p:UseLocalCanDoItAllLibraries=true`. Postup [Testing](../../../docs/testing.md) platí i pro izolaci databází a prostředí. Obě řešení `tests/Solutions/CanDoItAll.Tests.Stable.slnx` a `tests/Solutions/CanDoItAll.Tests.Playwright.slnx` se sestavují po sobě ve standardním Release s `/m:1`. U testů před spuštěním ověřit stejný filtr s `--list-tests` a skutečný počet nalezených případů. Použít `--no-restore --no-build` a již sestavené Release.

| Zkouška | Výsledek |
|---|---|
| Výběr ze tří velkých projektů | 59 Unit, 348 Components a 171 Integration, vše prošlo. Zahrnuje souběh v PostgreSQL, autorství, přechod starých záznamů plánovače bez pověření a zamítnutí dalšího pokusu po odvolání. |
| Další projekty z řešení Stable | 32 projektů Unit a Components, 1 606 případů prošlo s filtrem Stable. Dřívější samostatné ověření 14 testů analýzy obsahu se v tomto počtu opakuje. Bez tohoto překryvu celkem 2 184 testů, s následným výběrem z CRM celkem 2 203. |
| CRM, Test Lab a spotřeba agentů | Dalších 19 komponentových případů CRM prošlo. V osobní verzi prošlo osm z dvanácti scénářů prohlížeče rovnou, čtyři testy CRM po aktualizaci očekávání. Závěrečný společný průchod všech 12 testů trval 3 minuty 16 sekund a všechny prošly. Kontroly čtení dat po zápisu zůstaly v testech. Podrobnosti jsou v matici tras. |
| Prohlížeč | 19 z 20 průchodů v širším běhu prošlo napoprvé. Editor plánu procesu se při obnově otevíral dříve, než Blazor dokončil navigaci do detailu. Test nyní čeká na adresu s přesným ID, opakování prošlo. V témže opakování prošel i nový případ běhu po odhlášení. |
| Účinky po odhlášení | `Shared_schedule_runs_after_logout_and_stops_on_operator_revocation_while_other_schedules_continue` zapíná skutečné zpracování úloh. Vedoucí povolí vybranou verzi workflow bez externího modelu a odhlásí se. Kontrola čeká na nově vyvolaný běh a ID cílového běhu. Po odnětí práv ze správy účtů se tento plán znovu nespustil, souběžný kontrolní plán správce odeslal dva běhy. Kontrola sleduje přijetí, nikoli výsledek každého kroku. |
| Data projektu v chatu | Dva další samostatné průchody. S kontrolovaným poskytovatelem se ověřil obsah předaných dat, souběžná změna textu a odvolání přístupu. S OpenAI a syntetickými vstupy proběhl samostatný test přiřazeného agenta. Živý test je volitelný a může čerpat kredit. |
| Osobní Windows | Samostatné otevření přílohy stejnými gesty v distribuované betě a po přechodu kopie na současné sestavení. Prošel i konečný průchod nad aktualizovanou kopií. |
| Externí přihlášení a rozměry | Dva scénáře s Keycloak včetně skutečného lokálního doručení obnovy hesla a jeden s Playwright MCP prošly před poslední změnou plánovače. Externí přípravky po testech odstraněny. |
| Kontroly zdrojů | 17 kontrol nástrojů, registr vykreslování 1 374 vstupů. Kontroly přenositelnosti proběhly nad zdroji včetně nových souborů přes samostatný dočasný index i nad pracovním stromem. V kontrolovaném rozdílu byly identifikátory schématu z návrháře EF a explicitní odkazy na FileTools. Obě závěrečná vynucení bez zápisu do baseline prošla s 16 317 posouzenými zjištěními. |

Původní testy CRM předpokládaly, že se formulář automaticky zavře, z DOM zmizí obsah neaktivní záložky nebo přijde krátké oznámení o zápisu. Zachované koncepty, potvrzení zahození a viditelné výsledky u konkrétní operace vyžadují jiný postup. Ověření nyní sleduje především konkrétní záznam, jeho stav po zápisu a opětovné načtení. Při sloučení nebo importu nelze stejnou operaci potvrdit podruhé. V náboru se kontroluje i převzetí aktuálního rozhodnutí do konceptu převodu. Po tomto kroku zaměstnanec ještě neexistuje. Teprve vlastní převod vytvoří profil na stejné osobě.

V konečném výběru prošlo 36 různých případů v prohlížeči včetně otevření souboru ve Windows, dvou průchodů s agentem a dvanácti osobních scénářů CRM, Test Lab a přehledu spotřeby. Tři starší průchody s externími přípravky se k výsledku posledního sestavení nepřičítají.

Úplný dřívější běh řešení Stable skončil po více než hodině v rozsáhlém projektu Components bez závěrečného výsledku. Výše jsou výsledky samostatných ověřených běhů, bez domněnky o ostatních případech. Sestavení hlásí mimo jiné NU1903 pro Microsoft.Extensions.Validation 10.0.14 ve společných závislostech. Zůstala také upozornění MSB3277 na rozdílné verze sestavení a CS8601 a CS8602 ve dvou dřívějších komponentových testech. Verzi sdílených balíčků tato změna neupravuje.

## Hranice přejímky

Manuální zkoušení je připravené. Fáze 9 není uzavřená. Vstup řídí ještě `SharedWorkspaceNavigation.Resolve` a `SharedWorkspaceLayout`. V částech pro členy stále existují samostatní vlastníci načítání a povelů `SharedProjectWorkspace`, `SharedResourceBrowser`, `SharedAssignedAgents`, `SharedAutomationCatalog` a `SharedWorkforceAssignments`. Jednotlivé převody je potřeba dokončit až po ověření práce původní služby pod omezenou identitou. Přímé přepnutí všech členů na obsluhu správce by zpřístupnilo i nepovolené operace.

* U projektů zbývá pokrýt všechny druhy uzlů, pokročilé přesuny, externí úložiště, další exporty a jejich kombinace s oprávněním k souborům.
* U agentů a konverzací zbývá rozlišit jednotlivá práva pokročilé konfigurace a nástrojů, ověřit všechny zdroje kontextu a doplnit adresné sdílení soukromé historie, pokud má vzniknout taková možnost. Starší konverzace bez vlastníka se nepřidělují.
* U automatizací zbývají zejména projektová historie a zásahy do běhu, změna publikace a opětovné spuštění hostitele se starým pověřením.
* U CRM, Test Lab, pluginů, paměti a nastavení oddělit důkaz otevření stránky od změny dat, externího účinku, obnovy a viditelnosti dalším účtem. Jednotlivé otevřené kontroly jsou ve sloupci `otevrene_overeni` v matici tras.
* Závěrečná přejímka vyžaduje znovu projít [podmínky odstranění](19e-hranice-a-vyrazeni.md) a [měření výkonu](19f-lokalni-rezim-a-vykon.md).
