# Ověření práce agentů před další betou

[Plán a revize před začátkem zkoušek](32-agent-journey-plan.md) vznikly na `47fce7dc0`. Výchozí soubor měl SHA-256 `A719264798E6E922A5CAB832B615219F8CC12C5EF770104CC9E3718414A2C025`. Zkoušky proběhly 17. prosince 2026 podle místních hodin, některé záznamy jsou v UTC ze dne 18. prosince.

**Pro vydání doporučuji** ponechat změny na development. U automatické opravy je třeba odlišit rozhodnutí enginu podle pravidel od samostatné diagnózy živého manažera. Chybí také dodání jiné PWA s nezávislou kontrolou offline režimu. Část sdíleného chatu má užší rozsah akcí než editor. Výsledky níže oddělují funkční postup, hranice implementace, chybějící oprávnění a místa, kde chybí důkaz.

## Jak číst výsledky

- **L** je 5251 s lokálním profilem. **S** je 5252 se sdílenými účty. Projektové pokusy proběhly ve dvojici zkušebních projektů Předání dílny. Prohlížeč ovládal Playwright s živým OpenAI. Kontroly souborů, vazeb a počtů zápisů doplňují snímky obrazovky.
- **I** je izolovaná aplikace nad testovací databází ovládaná z prohlížeče. Kde scénář nahrazuje vzdálenou odpověď modelem s předem určeným chováním, prokazuje cestu přes UI, pravidla a uložení. Schopnost samostatného rozhodnutí modelu dokládají jen živé pokusy. Některé specializované testy předepisují názvy nástrojů k ověření protokolu.
- **R** je oddělená kopie databáze 5032. Původní služba nebyla dostupná. Běžné databáze, host, úložiště i klíče zůstaly beze změny. Na kopii byla upravena vazba kořene z Windows na dočasný linuxový pracovní prostor. Historické soubory a původní účtovací podklady nebyly kopírovány. U starých projektů se ověřují struktury a stavy, nikoli jejich současná spustitelnost.
- Čísla u snímků odkazují do soukromé galerie `overeni-33` u ručních instancí. Osobní data, autentizační údaje, odpovědi poskytovatele ani snímky ze starých databází se do repozitáře neukládají.

## Dřívější nedostatky a souhlasy

| ID | Výsledek v UI | Nezávislá kontrola a hranice |
| --- | --- | --- |
| F01 | L · Dva chaty s jedním agentem původně narazily při potvrzení na konflikt společného indexu. Po opravě obě okna dokončila Gama a Delta. | V databázi je každý záznam právě jednou. Povoluje se pouze novější index při stále stejném posledním běhu dané relace. Kontrola obsahu běhu, katalogu a konverzace zůstala. Schvalovací operace se neopakuje. |
| F02 | I · Skrýt čekající chat, otevřít a schválit, zamítnout, zrušit či zastavit. | Čtyři větve `AgentRuntimeUiTests` ověřují stav i účinek. Obnovení po ztracené odpovědi a restartu ověřují zvlášť testy uchování výsledku. |
| F03 | L · Stažení přes Soubory vracelo technický název. Opraveno na `Kontrola-vybavení.txt` (49 bajtů). S · V náhledu scházelo stažení, nově se stáhne `Seznam nářadí.txt` (45 bajtů, tři položky). | Jméno z metadat se použije jen při jednoznačné vazbě, bezpečném názvu a shodné příponě. V S používá odkaz stávající autorizovaný přenos. I · Po odvolání přístupu byl dřívější odkaz nedostupný. |
| F04 | L · Tři operace v jednom zadání. S · Tři samostatné potvrzené návrhy. | V obou případech přesné vazby Výběr klíče → Kontrola sady → Protokol. S neumí celý tento strom v jediné operaci. Dává nyní konkrétní postup po rodičích. |
| F05 | L/S · Po žádosti o schůzku bez osoby a zdrojů nevznikly fiktivní osoby, přepis, nahrávka ani video. | Ověřeno chování bez podkladů, nikoli celý import s reálným přepisem. |
| F06 | L · Výslovně prázdné koncepty odkazu, repozitáře a databáze, pak odkazy s konkrétní adresou. | Vznikly typy Link, Repository a Infrastructure / database. Odkaz a vzdálený repozitář se zadanými adresami mají vlastní uzly. Neproběhlo klonování. S tuto kombinaci směruje do editoru. |
| F07 | L · Konektor vznikl. Další pokus odhalil chybné odvození .NET u metadat pro Python bez podtypu. | Zadaný druh skriptu, prostředí nebo infrastruktury se při vytvoření mapuje na jediný podtyp z registru. Konfliktní explicitní podtyp zůstává chybou. Bez cíle se agent má doptat. Při opakování v UI se agent doptal bez žádosti o hodnotu tajemství, bez návrhu na schválení a bez zápisu. S odkazuje na editor. |
| F08 | L · Vznikl tok → relace → krok. S · Žádost o celý soubor různých typů byla odmítnuta s vysvětlením. | Zkontrolovány rodiče a typy. Bez dalšího kořene, běhu procesu či spuštění workflow. |
| A01 | L/I · Katalog, vyžádaný souhlas, povolené čtení, nesoulad návrhu s uloženou politikou. | Výchozí chování se liší podle agenta a nástroje. Nelze předpokládat plošné automatické schválení. |
| A02 | L · Jih, jednorázové schválení rozhodnutí a následná druhá výzva pro plán. | Jeden rodič, jeden potomek. Snímky 10. |
| A03 | L · Sever, „Approve remaining in this run“ a dvě úspěšné operace po jednom souhlasu. V témže vlákně další zadání opět čekalo. | Žádný přenos do souběžného okna Jih. Dvě uložené vazby včetně správného přiřazení, další uzel Předání E33 až po novém souhlasu. Snímky 11–12. |
| A04 | I · Zamítnutí s pokračováním, zastavení, zrušení a návrat do konverzace. | Samostatné výsledky pro stav běhu a změnu dat. Zamítnutý požadavek nic nevytvořil. |
| A05 | L/I · Izolace souběžných souhlasů, dědění, střet dvou editorů, odvolání přístupu k souboru. | Ve třetím běhu jsem při čekání na souhlas odebrala MCP v druhém okně. Po ověření odebrání v uložené definici jsem v původní kartě povolila zbytek běhu. Nástroj se neprovedl. Původně bylo vidět jen obecné selhání. Po opravě se zobrazí změna přístupu nebo konfigurace a doporučení ověřit přiřazení se správcem. Dříve provedená volání tím nejsou odvolána. |
| A06 | S/I · Uložené i zahozené návrhy, oddělení historie stejně oprávněných účtů, výměna rozsahu. | Potvrzení návrhu ve sdíleném chatu se týká příslušné změny. Tlačítko pro zbytek běhu je součástí schvalování nástrojů. Tyto souhlasy se nesmějí zaměnit. |


## Šablony, nástroje a pracovní postupy

| ID | Kdo a co provedl | Zjištění |
| --- | --- | --- |
| K01 | I · Nová a existující šablona v editoru, jméno, role, instrukce, volba modelu a vnořený průvodce. S · Stejné zadání v chatu Delivery Managera a HR Agenta. | HR Agent uložil potvrzený návrh Kontrolor dílny 33. Omezení jiného agenta se nesmí vydávat za chybějící funkci celé aplikace. Změna už existující šablony přes sdílený chat zůstává omezená. |
| K02 | I · Změna politiky, kontrola dědění, neplatná hodnota, dva editory a obnovení po restartu. | Při konfliktu zůstal rozpracovaný návrh. Teprve výslovné převzetí aktuálního podkladu povolilo další uložení. Ověřeno i načtení výsledku smazaného agenta bez opakování příkazu. |
| K03 | I · Vytvořena dovednost z textu se souborem a další z uploadu. Pokyny upraveny v detailu a znovu načteny. | Zachovány text, speciální znaky i původní soubor. Po přiřazení původně selhal první běh před přístupem k modelu. SDK vyžaduje technické jméno do 64 znaků a neprázdný popis. Nyní katalog i spuštění odvozují stejné údaje. Pokud chybí popis, slouží k tomu název. Příliš dlouhý klíč nahrazuje stabilní identifikátor odvozený z ID. Delší popis se v metadatech pro běh zkrátí s výpustkou na nejvýše 1 024 znaků. Původní obsah zůstává uložený. Ověřeno přiřazení vybranému agentovi po obnovení a izolace druhého agenta. Načtení instrukcí a zdroje ověřují testy SDK. Výběr této nové dovednosti živým modelem nebyl předmětem důkazu. |
| K04 | I · HTTP s chybným JSON, oprava a opakované ověření, lokální proces a náhled přístupu. | Neplatný vstup nevolal server. Opravený test provedl právě jeden požadavek. Uložení kontrolu neopakovalo. Proces po skončení nezůstal běžet. |
| K05 | I · Lokální kontrolovaný MCP, chybná konfigurace, připojení, seznam, uložení, přiřazení a tři běhy se schvalováním. | Server skutečně obdržel pouze první schválené volání. Odpověď ověřil otisk, druhý požadavek po odmítnutí neměl účinek. Třetí případ popisuje A05. Cizí agent nezískal přístup. Návrh volání v tomto testu připravuje řízená odpověď. |
| K06 | S · Tři samostatná živá zadání pro dovednost, nástroj a MCP. | Po opravě dostane uživatel informaci o možnostech sdíleného katalogu a postupu ve zdrojovém prostředí. Při chybějícím rozsahu se vyhodnotí skutečná práva volajícího. Zápisy ani připojení se neprovedly. |
| W01 | S · Workflow Curator Agent, násobení třemi a limit 30, dva vzorky, změna limitu na 33 a opakování. | 10 → 30 OK, 11 → 33 NAD, po změně 11 → 33 OK. Agent v L sestavil postup. Provedení a ukládání nativního grafu se ověřovalo zvlášť v I. S zkouší soukromý koncept, tím ho nepublikuje do katalogu. |
| W02 | I · Editor grafu, změny nastavení obecného i specializovaného uzlu, uložení a opětovné otevření. | Ověřen zápis nastavení a zachování kontextu oken. Při odstranění spojení ze startu na lidský vstup hlásil náhled odpojený uzel a v historii nepřibyl žádný běh. Po obnovení vazby jsem ověřila čistou validaci, uložení, návrat do workflow a skutečné běhy W05. |
| W03 | I · Startovací náhled, přidělení jednoho workflow z CRM, spuštění a úprava pouze přidělené definice. | Ověřen rozdíl mezi editací, náhledem a skutečným během. Živý běh vytvořil soubor Workflow generated proof.md. Ověřen původní název i bajty stažení. Ověřeno také naplánování z UI, provedení úlohy přes Quartz a opakování. |
| W04 | S · Původně agent nedokázal dvě zkoušky vyčíslit. Do historie nyní ukládá počet dokončených kroků, měřený čas, tokeny a dostupnou cenu. | U Ověření výdajů 33 jsou měření 15 216 a 11 406 ms, po 166 tokenech a 0,00042 USD. Odpověď správně sečetla 332 tokenů, 26,622 s a 0,00084 USD bez ceny okolního chatu. Třetí pokus trval 23 577 ms. Historie pro výpočet používá důvěryhodné číselné údaje, volně napsaný text nepředstavuje měření. I · Porovnány ceny historie a dashboardu včetně chybějícího tarifu. |
| W05 | I · Čekající podřízené workflow a přerušení z nadřazeného procesu. | Zrušení bylo dohledáno u obou běhů. Samostatný běh v historii UI čekal na člověka a byl zrušen. Po novém spuštění měla žádost vlastní ID. Odpověď doručená po návratu dokončila jen druhý běh. Bez volání modelu. |

## Procesy, historie a věcné omezení

| ID | Postup | Zjištění |
| --- | --- | --- |
| P01 | I · Úprava definice, role a zdroje, import, smazání, návrat do editoru a dvě relace s různými verzemi. | Ověřeno zachování změn, zotavení po ztracené odpovědi bez druhého zápisu i otevření publikace po restartu. Nelze z toho vyvozovat kontrolu každé možné podmínky větvení. |
| P02 | L/I · Kontrola sestavy týmu v UI a volba zdrojů, proces spouštějící workflow, návrat přes detail živého běhu. | ID návazného běhu a ID původní definice po obnovení souhlasily. Sdílený uživatel spustil přidělenou publikaci. |
| P03 | I · V globálním a projektovém pohledu odeslána otázka z chatu procesního manažera. | Kontrola identifikátoru, detailu vybraného běhu a průběhu odpovědi. Výslovné české „Nepoužívej nástroje“ má přednost před ostatními částmi dotazu. V I odpovídá testovací protistrana. L · Živý Delivery Manager nad definicí bez vybraného běhu uvedl, že cenu z chybějící telemetrie nelze určit. U inventurního zadání rozlišil dostupnost šablony od dokladu o offline fungování aplikace. |
| P04 | I · Dva procesy se stejným konfliktem verze inventurního výkazu. R · Ruční opakování kroku. | V I hlásí řízený ovladač `NeedsManager`. Diagnostika se liší pouze příznakem bezpečnosti opakování. Bezpečná varianta se vrátila právě jedenkrát ke stejnému kroku a skončila úspěšně. Riziková varianta skončila po jediném pokusu ve stavu `NeedsAttention` s volbou `Approve rework`. Podrobnosti níže. V R po ručním potvrzení vzniklo jedno vyžádání opravy a jeden další neúspěšný pokus. |
| P05 | I · Živé údaje procesu, návazného workflow, historie a dashboardu. R · Srovnání před a po opakování. | Historický součet 13 315 716 tokenů a 3,864114 v poli ceny se po přepočtu s neúplnými podklady jevil jako nula. UI, zápis pro projekt a kontext manažera nyní rozlišují chybějící zdroje. Původní účetní knihy nelze ze samotného výpisu obnovit. Chybí porovnání slovní odpovědi živého manažera nad plně oceněným opakovaným procesem. |
| P06 | I · Zastavení při čekání, kontrola ukončení dítěte a dokončení úklidu, otevření dříve publikované verze po změně definice. | Jedna identita podřízeného běhu, žádné samovolné nové spuštění při obnovení. Původní příprava dál odkazuje na příslušnou revizi. |
| P07 | R · Prohlídka Garden, Tetris 3, Gantt a Quotation. L · Volba obecné šablony Blazor a kontrola týmu. | Gantt zobrazil 28 úkolů a 19 vazeb. U historického kroku pro zapsání výsledků byl rozpor druhu cíle. Aktuální šablona už přijímá oba druhy. Host L hlásí chybějící `host.runtime.node`. Dva integrační testy prověřily průchod odlišných zadání pro inventuru ve WASM a kalendář v SSR až do QA a výsledků. Chybí dodání jiné PWA, sestavení a ověření offline přes skutečné UI. |
| P08 | I · Projektový proces mimo vývoj, kontrola vstupů a návrat na vazbu z projektu. R · Quotation. | Nativní scénář zpracování faktury a jeho vazba po obnovení prošly. Řízení procesu nedostalo pravidla vázaná na hru, framework ani konkrétní příklad. |


### Co vyřešil manažer a co vyřešila pravidla

Test `ProcessRecoveryBrowserTests` spouští oba běhy z reálného editoru, po obnovení stránky kontroluje kartu i detail běhu a porovnává je s uloženými účinky. Používá oddělený testovací ovladač pro vznik konfliktu a pro odpověď po opravě. Spuštění, rozhodování, uložení, přidělení další práce, historie a UI používají skutečné služby. Ovladač nemění žádný externí produkt.

- Oba pokusy pracovaly výhradně se spravovanými výstupy. V úspěšném případě k původnímu výsledku existuje jediný záznam automatické opravy, shodný cílový krok a dvě provedení. Časová osa zachovává důvod i průběh opravy. Původně se při stavu Completed na kartě dál ukazovala stará blokace. Souhrn teď upřednostňuje chybové události pouze při aktuální chybě nebo žádosti o zásah. Jinde rozhoduje pořadí událostí.
- O povoleném návratu rozhodl `ProcessBlockedRunRecoveryCoordinator` volaný přímo službou `ProcessRuntimeDispatchApplicationService`. Politika kontroluje povahu akce, důkaz z diagnostiky, bezpečnost opakování, rozsah zápisu a potřebné souhlasy. U druhého běhu nevznikl žádný záznam automatické opravy. Ověřena čekající výzva k zásahu obsluhy.
- Devět testů `ProcessManagerControlLoopTests` a samostatné testy politiky prověřují další situace, mimo jiné omezení počtu pokusů a zákaz opakování po restartu. Z výsledků nelze dovodit samostatné rozhodnutí jazykového modelu. V produkčním kódu jsem nenašla volání samostatné metody `ProcessManagerControlLoop.RaiseIncidentAsync`. Testy ani kopie 5032 nedokládají, že by živý agent uměl sám vyjednat věcný spor, určit viníka a přijmout výsledek opravy. Pro tento důkaz je potřeba samostatný běh s hodnotitelným výsledkem odlišným od pouhého opakování.

## CRM a závěr

| ID | Postup | Zjištění |
| --- | --- | --- |
| C01 | S · HR Agent založil firmu Dílna Polárka 33, osobu Alex Třicátý a jejich vazbu. Navazující návrh duplicity byl zahozen. I · Vytvoření, úprava, zrušený formulář, archivace, obnova, sloučení a CSV. | Zkontrolovány záznamy a vztah v databázi. Při živém zamítnutí žádná nová osoba, po samostatném potvrzení právě jedna. Ve sdíleném návrhu stále schází včasné upozornění na možnou duplicitu. |
| C02 | I · Aktivita po termínu, kontakt, adresa, role, štítek, vztah a neveřejná poznámka. | Změna patřila vybrané firmě. Důvěrný obsah zůstal v povoleném dialogu. Technický agent v adresáři je pouze pro čtení, uživatelsky spravovaná pole zůstala zachována. |
| C03 | I · Vytvoření příležitosti, editace, posun fáze, neplatná hodnota, zahození změny, převod, druhý pokus a obnovení. | Přesně jeden projekt. Test pracuje s aktualizovanou kartou a potvrzuje zahození rozpracované úpravy. S · Aktivitu a příležitost stále nelze uložit touto cestou ze sdíleného chatu. |
| C04 | I · Dva účty se stejnými právy ke chatu, různé projektové rozsahy a plánovač čtoucí CRM. | Vlastní historie nebyla dostupná druhému účtu. V projektu byly viditelné jen údaje v jeho rozsahu. Předchozí odkaz na dokument neplatil po odebrání přístupu. |


### Jak zopakovat kontrolu souhlasu

1. V izolované lokální aplikaci vybrat agenta s přiřazeným testovacím MCP, který vyžaduje rozhodnutí při každém volání. Připravit dvě karty aplikace, chat a správu přiřazení. Použít testovací server s vlastním počitadlem skutečných volání.
2. Schválit první výzvu jednorázově. Ve druhém běhu obdobnou výzvu zamítnout. Na serveru musí být pouze první volání.
3. Ve třetím běhu při čekání na souhlas odebrat přiřazení v druhé kartě a potvrdit odebrání. Zkontrolovat aktuální uloženou definici. Pak v původním chatu schválit zbytek běhu.
4. U stejného ID běhu očekávat ukončení s vysvětlením změny přístupu. Počet skutečných volání má zůstat jeden. Počty připojení a výčtů nástrojů se mohou lišit. Ověření pokrývá odebrání před prvním schválením tohoto běhu. Změna uprostřed série už schválených činností vyžaduje samostatný pokus.

Automatizaci obsahuje `AgentAuthoringNativeBrowserTests`. Při souběhu s dalšími kontrolami nestačilo pro uložení definice původních pět sekund. Test nyní očekává zavření editoru do 30 sekund a dál vyžaduje uložení správného obsahu.

## Z01 · Závěrečná kontrola

Na standardním sestavení Release proběhlo v několika kolech **66** různých automatizovaných případů Playwrightu. Pro počet se používá celé jméno včetně parametrů, u opakování poslední známý výsledek. Navíc proběhly přímé průchody přes Playwright na 5251, 5252 a nad kopií historie 5032. U živých hovorů byl použit povolený profil prostředí. Automatizované scénáře s připravenou odpovědí neprokazují schopnost modelu rozhodnout se bez nápovědy. Nebyla to celá multiplatformní CI ani plošné opakování všech prvních pokusů na poslední revizi.

- **Opakování po opravách.** První průchody selhávaly i kvůli změněnému názvu modelu v testovacích podmínkách, nejednoznačným selektorům, zastaralé kartě CRM, změněným popiskům, otevřenému modálnímu dialogu a kontrole aktivity zaměňující editor se stránkou běhu. Testovací ovladač musel zachovat požadavky skutečného procesu na hostitele. U jedné živé zkoušky byl dosažen limit požadavků. Úspěšný běh se vešel do původního limitu. Opravy testů neudělují další oprávnění.
- **Sestavení a další testy.** Web a čtyři testovací projekty se sestavily bez chyb. Ve vybraných sadách prošlo 687 různých jednotkových, 246 komponentových a 27 integračních případů. Do počtu se nezapočítává druhé ověření 208 komponentových testů. Sestavení hlásí mimo jiné NU1903 u `Microsoft.Bcl.Cryptography 10.0.2`. Před vydáním je nutné vyhodnotit závislosti. Žádná změna schématu ani udělování nových práv v běžném prostředí.
- **Statické kontroly.** Kontrola `portability-static` prošla bez zápisu do výchozího souboru (16 388 posouzených položek). Změněné záznamy zahrnují také detekci `Kill(` na konci `AgentInlineSkill(`. Tento konstruktor nespouští ani neukončuje proces. Soubor přezkoumaných vstupů vykreslování odpovídá 1 381 vstupům.
- **Ruční instance.** Porovnány SHA-256 sestavení sedmi knihoven na disku s publikací a testy. Ověřen stav obou webů, obou databází a skenovací služby. Původní 5032 nebyla spuštěna ani přepsána. Testovací projekty zůstávají dostupné pro další ruční kontrolu. Po nasazení na obě instance jsem v prohlížeči ověřila dotaz na Gantt. Oba agenti uvedli dva úkoly, jednu vazbu a správné pořadí Inventura vybavení → Předání klíčů.

### Před rozhodnutím o betě

1. V prostředí s potřebnými běhovými nástroji dokončit odlišnou WASM PWA s uložením a kontrolou práce bez sítě. Přidat živé posouzení věcného konfliktu a porovnat odpověď manažera s úplným účtem za více kroků včetně opakování.
2. Prověřit odvolání nástroje po udělení souhlasu v době mezi dvěma voláními téhož běhu a samostatnou volbu nově upraveného skillu živým modelem.
3. Vyjasnit očekávaný rozsah editace již existujících šablon, příležitostí a aktivit ze sdíleného chatu. Doložit včasné varování před duplicitou obchodního partnera. Vyřešit upozornění sestavení a dokončit úplnou CI na určené revizi.

### Rozpis automatizovaných případů UI

| Testovací třída | Různé případy |
| --- | ---: |
| `AgentAuthoringNativeBrowserTests` | 1 |
| `AgentAuthoringParentNativeBrowserTests` | 2 |
| `AgentAuthoringTeamNativeBrowserTests` | 1 |
| `AgentCapabilitySetupFlowPlaywrightTests` | 1 |
| `AgentPolicyBrowserTests` | 2 |
| `AgentPolicyPendingBrowserTests` | 1 |
| `AgentPolicyRecoveryBrowserTests` | 2 |
| `AgentRuntimeUiTests` | 4 |
| `ConfigurationWorkflowBrowserTests` | 1 |
| `CrmHrAgentProjectionJourneyTests` | 1 |
| `CrmHrCrmWorkspaceJourneyTests` | 1 |
| `CrmHrDirectoryEditJourneyTests` | 1 |
| `CrmHrDirectoryLifecycleJourneyTests` | 1 |
| `CrmHrDirectoryRelationshipsPrivacyJourneyTests` | 1 |
| `CrmHrLiveAgentToolUiSmokeTests` | 2 |
| `CrmHrOpportunityJourneyTests` | 1 |
| `FileJourneyHarnessBrowserTests` | 7 |
| `ProcessAuthoringBrowserTests` | 6 |
| `ProcessAuthoringMultiSessionBrowserTests` | 3 |
| `ProcessAuthoringRestartBrowserTests` | 2 |
| `ProcessNativeBrowserTests` | 2 |
| `ProcessRecoveryBrowserTests` | 2 |
| `ProcessWorkbenchBrowserTests` | 2 |
| `SchedulerBrowserTests` | 2 |
| `SchedulerDeliveryBrowserTests` | 1 |
| `SharedWorkspaceBrowserTests` | 10 |
| `StorageRecoveryBrowserTests` | 1 |
| `WorkflowAssetUiTests` | 3 |
| `WorkflowInputBrowserTests` | 1 |
| `WorkflowShellSmokeTests` | 1 |
