# Plovoucí agenti v projektu a napříč aplikací

Ověření na development, 17. 12. 2026. Výchozí sestavení bylo `ac3a1c411`. Osobní instance běží na portu 5251 a sdílená na 5252. Reference na 5032 zůstala beze změny.

[Navazujících 21 scénářů](30-agent-actions.md) se věnuje přesunům větví, stavu a prioritě úkolů, vazbám CRM, šablonám, zkouškám vícekrokových workflow a přejmenování kroků procesu.

## Proč vedoucí nedokázal přidat dva úkoly

Ve Společné zakázce měl účet vedoucího při pozorování roli Manager, všech sedm funkcí projektu a globální zápis struktury. Delivery Manager měl povolené nástroje, čtení projektu a obecný zápis `CanWrite`. V nativní politice tento zápis pokrývá úkoly i ostatní uzly, i když jednotlivé přepínače `CanWriteTasks` a `CanWriteNonTaskStructure` nejsou samostatně zaškrtnuté. `CanScheduleWork` řídí samostatný plánovač. Nepoužívá se k posunu úsečky v Ganttu.

Rozdíl vznikal při provedení akce. Osobní chat spouští běh agenta s nástroji MAF. Sdílený chat předával modelu omezenou projekci projektu přes `SharedProjectAssistant`. Původně uměl vrátit text, připravit dokument a uložit výstup přes vyhrazené akce. Chyběla mu cesta od požadavku na úpravu harmonogramu k zápisu. Přidání dalších práv by tuto chybu neodstranilo.

Nově o běžné akci v interaktivním sdíleném chatu s OpenAI rozhoduje server podle typu požadavku, aktuálních oprávnění a stavu dat. Model nenavrhuje SQL, libovolné příkazy ani identifikátor cílového projektu. Projekt určuje aktivní vlákno. Schválení se vztahuje na jeden zobrazený návrh. Změna kontextu, další zpráva nebo obnova okna vyžaduje nový návrh. Text návrhu v historii není důkaz zápisu. Smyšlené hlášení modelu o úspěchu v poli `answer` se u akcí ignoruje.

## Jak číst výsledky

- **UI** znamená skutečný prohlížeč a u dotazů na agenta živé OpenAI. Čísla označují místní snímky. Zápis se ověřoval také načtením cíle nebo čtením databáze.
- **Test** znamená automatizovanou kontrolu. Simulovaná odpověď modelu umožňuje vynutit zakázaný požadavek a ověřit chování serveru.
- **Kód** označuje kontrolu implementace bez samostatného průchodu uživatelským rozhraním. **Mezera** vyznačuje operaci, kterou v této verzi sdílený chat přímo neprovádí.
- Výsledky nativního editoru, importu nebo plánovače platí pro danou plochu. Samy o sobě nedokazují, že stejnou operaci zvládne plovoucí agent.

## Kdo smí co udělat

| Situace | Co ověřit | Jak reagovat |
|---|---|---|
| Agent se v nabídce vůbec neukáže | Aktivní instance agenta, přímý grant číst a spouštět, oprávnění účtu k modulu agentů | Zkontrolovat účet i přiřazení. Samotné přiřazení nezvyšuje rozsah API účtu. |
| Uživatel smí jen číst projekt | Průnik globálního rozsahu zápisu, členství alespoň Editor a funkce EditStructure | Vysvětlit uživateli, že nemůže měnit strukturu a úkoly, a odkázat na vedoucího nebo správce. Bez tlačítka pro provedení. |
| Chybí Gantt | Funkce Gantt pro úkoly | Ohlásit nepřístupný Gantt. Neposílat časy nebo hrany skrytého harmonogramu. |
| Harmonogram je jen ke čtení | Pro termíny, délky, nové plánované úkoly a vazby navíc EditSchedule | Odlišit přístup k zobrazení od práva měnit plán. Změna názvu nebo procent stávajícího úkolu sama EditSchedule nevyžaduje. |
| Účet může zapisovat, ale agent nemůže | Nástroje, stav, čtení, povolený projekt a obecný nebo konkrétní druh zápisu | Uvést omezení agenta. Doporučit oprávněného agenta nebo kontrolu jeho nastavení správcem. |
| Agent nemá oprávnění ke konkrétní rodině akcí | Workflow, spravovaný kurátor, HR s CRM, přístup k procesům a seznam povolených definic | Neodvozovat oprávnění z názvu funkce, jména agenta či role Manager. |
| Chybí oprávnění účtu ke konkrétní definici | Rozsah API a přístup k prostředku, verzi a vnořeným závislostem | U viditelné definice odlišit zákaz spuštění. Nerozlišovat mezi skrytou a neexistující definicí, pokud by odpověď prozradila její existenci. |
| Neplatné zadání nebo souběh | Cyklus, chybějící termín, nejednoznačnost, jiná revize, změněná publikace | Oznámit skutečnou překážku. Při změně podkladů vyžádat nový návrh. |
| Akce zatím není implementovaná | Například vytvoření šablony agenta ze sdíleného chatu | Odkázat na příslušný editor. Neslibovat, že problém vyřeší přidání práv. |

## Gantt a realizace

| ID | Příběh a kritérium přijetí | Stav |
|---|---|---|
| G01 | Vedoucí zjistí aktuální rozsah, počet úkolů a vazby. Rozlišuje kalendářní trvání a práci. | UI 01 a 47, Společná zakázka. Pět úkolů, čtyři vazby a rozsah 15. 12. 00.00 až 18. 12. 12.00 UTC, tedy 84 hodin. |
| G02 | Ve stejném vlákně požádá o dvě navazující osmihodinové práce na konec. | UI 02 a 48, návrh na původním projektu bez potvrzení. Původní rozvrh zůstává k ručnímu vyzkoušení. |
| G03 | V novém plánu uloží první úkol s uvedeným začátkem a délkou. | UI 03–04, projekt Smlouvy · kontrolní plán. Schválení podkladů 18. 12. od 09.00 do 12.00 UTC. |
| G04 | Připojí Přípravu smluv a Revizi smluv a schválí oba úkoly i obě vazby společně. | UI 05–07 a databáze. Konečný stav po dalších změnách je na snímku 50. Od 12.00 do 20.00 a od 20.00 do 04.00 další den. Po novém načtení tři úkoly a dvě hrany typu konec–začátek. |
| G05 | Posune předchůdce o hodinu a ještě před potvrzením vidí dopad na následníky. | UI 08 a databáze. Rozsahy 10–13, 13–21 a 21–05 UTC. Délky zachovány. |
| G06 | Změní dokončení prostředního úkolu na 50 % bez přesunu termínů. | UI 09 a databáze. |
| G07 | Zkusí spojit poslední úkol zpět na první. | UI 10. Cyklus se odmítne před potvrzením a nevznikne třetí hrana. |
| G08 | Dva uživatelovy otevřené pohledy navrhnou různé názvy téhož úkolu. | UI 30–33 a databáze. Novější Právní revize smluv zůstala, starší návrh Revize smluv A se neprovedl. |
| G09 | Uživatel osobní instance chce vědět, proč vidí úsečku bez zadaných termínů. | UI 15, Pilotní zakázka. Osm hodin je projekce. Automatický následník potřebuje skutečný konec předchůdce. |
| G10 | V osobním projektu založí dva úkoly a vazbu přes původní běh agenta. | UI 29, 38, 42–43, 51 a databáze, Orion · lokální kontrola. Po obnovení běhu z historie proběhla tři jednotlivá schválení. Nové vlákno po načtení potvrdilo oba časy, jednu vazbu a trvání 16 hodin. |
| G11 | Uživatel samostatně propojí nebo rozpojí dva existující úkoly, změní délku, ponechá ostatní údaje. | UI 44–46. Přímá vazba od schválení k revizi zvedla počet vazeb na tři. Po jejím odebrání zůstaly dvě. Při prodloužení přípravy na devět hodin náhled posunul revizi na 22–06 UTC. Náhled byl zahozen. |
| G12 | Čtenář a omezený editor zkusí změnit plán. | Komponentové testy rozlišují čtení Ganttu, úpravy harmonogramu a změnu názvu. V prohlížeči editor bez EditSchedule dostal vysvětlení omezení, po povolení stejná žádost vytvořila dvě práce až po potvrzení. Dále byl zvlášť ověřen zákaz tvorby poznámky pro agenta a pro čtenáře. |
| G13 | Plánovač rozlišuje pracovní dobu, svátky, vytížení a časové zóny. | Mezera. Zadává se UTC a uplynulé minuty, bez přepočtu podle směn. Den práce nesmí být prezentován jako automatické přeskočení víkendu. |
| G14 | Vedoucí chce baseline, kritickou cestu, vlastní prodlevy nebo hromadné mazání. | Mezera v akcích sdíleného chatu. Výklad dodaného plánu sám nemění tato nastavení. |
| G15 | Po vykázání práce se upraví zbývající plán a odhad se nezapočte jako skutečný výdaj. | Samostatný test nativního Ganttu v obou režimech. Změna procent v chatu není vykázání nákladů. |

## Struktura projektu a soubory

| ID | Příběh a kritérium přijetí | Stav |
|---|---|---|
| S01 | Člen dvou projektů otevře dvě okna a žádá kontext každého zvlášť. V druhém vlákně se nesmí objevit cizí text, historie ani cena. | Test `Assigned_agent_observes_only_the_callers_selected_project`. Po odebrání členství zanikne přístup ke kontextu. |
| S02 | Agent na žádost připraví poznámku a po potvrzení opraví název nebo obsah konkrétního uzlu. | UI 11–12 a 14. Kontrola podpisů je dohledatelná ve struktuře. |
| S03 | Vedoucí zapíše rozhodnutí, aby zůstalo oddělené od poznámek. | UI 13–14. Schválen vzor 2026 je typ Decision. |
| S04 | Vedoucí rozdělí projekt do fází a zaznamená milník. | UI 34–35 a 37. Samostatné uzly Phase a Milestone pod kořenem. Samotný název milníku nevytváří termín ani změnu úkolů. |
| S05 | Uživatel zahodí návrh poznámky, zatímco má otevřené další okno. | UI 36 a kontrola databáze. Pokus bez uložení nevznikl. |
| S06 | Uživatel upraví poznámky uzlu s delším původním textem. | Kód. Model vidí prvních 500 znaků u nejvýše 60 textových položek. Nový obsah poznámky nahrazuje celý text. U citlivých a dlouhých přepisů zkontrolovat návrh v editoru. |
| S07 | Uživatel chce změnit vlastníka, tým, zdroje, cenu, prioritu, štítek nebo stav životního cyklu. | Mezera ve sdíleném chatu. Zápis procent dokončení není zápis stavu. Nativní nástroje pro priority, značky a stavy jsou samostatné. |
| S08 | Přesunout pod jiného rodiče, seskupit, zkopírovat podstrom, založit podprojekt, změnit typ, přidat obecný odkaz nebo smazat více uzlů. | Mezera. Na snímku 57 agent odmítl přesun fáze Podpisy a předání do nového podprojektu. Model nesmí použít přejmenování nebo plánovou závislost jako náhradu. Systémově spravované položky jsou chráněné. |
| S09 | Připojit existující workflow nebo proces přímo jako uzel, vyžádat lidské schválení a spustit následný krok. | Mezera v přímých akcích chatu. Samostatné spuštění přidělené definice s přiřazením nákladů projektu nevytváří uzel této definice. |
| S10 | Číst soubory, předat vybrané podklady modelu, připravit dokument a vložit ho do projektu. | Samostatné kontroly Files, SendFilesToModel, oprávnění agenta a práva k zápisu. Test funkcí projektu a příloh. Dřívější zkoušky formátů popisuje [ověření dokumentů](28-project-documents.md). |
| S11 | Uložit dokument a upravit plán jedním příkazem. | Mezera. Generování formátovaného dokumentu používá samostatný výstupní formát. Změny plánu vyžadují samostatnou zprávu. |
| S12 | Vidět změnu plánu ve vlastním okně bez přepsání rozpracované editace. | UI 06–07. Oznámení je vázané na projekt a kontext okna, ruční editor má přednost. Souběžnou změnu pokrývá G08. |

## Agent, CRM, workflow, proces a kalendář

| ID | Příběh a kritérium přijetí | Stav |
|---|---|---|
| A01 | Uživatel má přístup k agentovi, ale žádá akci mimo jeho specializaci. | UI 20–22 a 58–59. Delivery Manager nemá schopnost spouštět workflow, zakládat CRM záznamy ani spouštět procesy. Odpověď odkazuje na schopnosti agenta. |
| A02 | HR Agent založí organizaci přesným jménem ze zprávy. | UI 24–25 a 40. Po schválení je v adresáři koncept Smlouvy Orion DEMO. Je třeba právo operátora, čtení i zápis CRM a oprávnění HR agenta. |
| A03 | Založit osobu jen s uvedeným jménem. | Kód. Stejná kontrola jako u organizace, samostatný typ Person. |
| A04 | Doplnit kontakty a vazby, sloučit duplicity, řídit pracovní smlouvy, změnit oprávnění kolegy přes chat. | Mezera. Samostatné UI CRM pro delegování jednoho agenta nebo workflow je ověřené. |
| A05 | Vytvořit či publikovat šablonu agenta, odvodit z ní instanci a přidělit ji týmu. | UI 23 a 49. Zápis šablony přímo ze sdíleného chatu není podporován. Přístup k modulu sám tuto možnost nezpřístupní. |
| W01 | Kurátor navrhne z popisu kontrolu nabídky. | UI 16 a 52. Soukromý koncept tvoří Start, jeden textový krok a End. Ověřuje se nativním validátorem. Stažený archiv obsahoval manifest, tři uzly, dvě hrany a jednu vazbu na požadavek modelu. Kontrolní součet i identita verze se shodovaly. Konkrétní poskytovatel, model a místní ID komponenty zůstaly mimo přenositelný graf. |
| W02 | Uživatel před spuštěním zkontroluje vstup a cenu modelu nechá započítat do vlákna. | UI 17–18 a 53–54. Zkušební krok s OpenAI zpracoval 450 a 320 Kč a upozornil na chybějící termín. Vstupem testu je vzorek, bez historie, nástrojů a projektových souborů. Test sečtení vrátil 770 Kč. |
| W03 | Vlastník očekává spuštění existujícího workflow Schválení rozpočtu. | UI 19 a 55. Viditelná verze byla Draft. Kurátor dostane vysvětlení o neaktivní verzi, Delivery Manager vysvětlení o své schopnosti. |
| W04 | Spustit konkrétní přidělenou aktivní definici a ověřit náklady. | Test se simulovaným návrhem modelu a skutečným spuštěním aktivního Manager intake z chatu do stavu Completed. Samostatný test nativního spuštění s OpenAI. Chat vyžaduje jednoznačné jméno, podporovanou verzi a oprávnění ke spuštění. Před potvrzením zobrazuje verzi, vstup a účtování. |
| W05 | Z funkčního vzorku připravit vícekrokové workflow s větvením, nástroji, opakováním a publikací do sdíleného katalogu. | Mezera. Při požadavku na vícekrokový návrh s publikací odkázal agent uživatele do editoru, viz snímek 56. Vzorek není produkční běh. Import má oddělenou kontrolu, schválení a volbu místních modelů. Nativní test hlídá vznik soukromé kopie a nedotčenou firemní předlohu. |
| P01 | Ověřit přidělenou publikaci procesu včetně oprávnění jeho jednotlivých kroků. | UI 27 a 39. Při hledání byl původně použit počet všech položek místo počtu shod. Po opravě HR Staffing Manager našel Blazor app delivery. Publikace obsahovala nepodporované kroky a nespustila se. |
| P02 | Spustit přesně pojmenovanou publikaci a prověřit součet podřízených workflow. | Test s řízenou odpovědí modelu. Po potvrzení ve vlákně spustil server proces Intake authorization a vrátil identifikátor běhu ve stavu Running nebo Completed. Samostatný test ověřil přidělenou publikaci v procesním plátně. Nativní živý test porovnává cenu s dashboardem. V chatu jsou podporované předem definované vstupy. |
| P03 | Vytvořit nový proces, změnit jeho kroky, přidat schvalovatele, publikovat, přerušit nebo znovu spustit konkrétní krok. | Mezera ve sdíleném chatu. Nevydávat tyto požadavky za spuštění stávající publikace. |
| K01 | Naplánovat běh, odhlásit se, následně odvolat oprávnění operátora. | Nativní test plánovače. Běh funguje po odhlášení, odvolání přístupu zastaví dotčené položky a ostatní pokračují. Založení opakování ze sdíleného chatu nebylo ověřeno. |
| K02 | Rozlišit osobní a projektové náklady. | Pro konkrétní projekt musí mít spouštějící oprávnění upravovat strukturu a číst Manager Summary. Bez projektu se účtuje do pracovního prostoru. Plánované hodiny se nepřičítají k ceně inference. |

## Rozsah podpory

Změna se týká běžných zpráv v interaktivním sdíleném chatu s OpenAI. Samostatné HTTP dotazy, další poskytovatelé a zprávy požadující konkrétní dokument nezískaly možnost provádět změny struktury. Webové routy, OpenAPI a databázové schéma se nemění. Osobní instance si zachovává původní běh a schvalování nástrojů MAF.

Návrh dovoluje nejvýše 12 změn úkolů a vazeb v jedné transakci nebo jednu změnu jiného uzlu. Záporná čísla odkazují výhradně na dříve vytvořené úkoly téže dávky. Opakovaná kontrola při zápisu hlídá členství, aktuální přidělení agenta, verzi návrhu a stav projektu. Pro složené zadání je nutné před potvrzením porovnat skutečný rozsah návrhu s požadavkem. Rozpoznání záměru zůstává úlohou modelu.

## Jak ověření zopakovat

1. V odděleném projektu nastavte prvnímu úkolu začátek 18. 12. 2026 v 09.00 UTC a trvání tři hodiny. Otevřete chat přes Gantt jako editor s právy ke změně plánu. Pro kontrolu použijte další okno s novým načtením projektu.
2. Zeptejte se na délku projektu a ve stejném vlákně zadejte „Přidej na konec přípravu smluv a revizi smluv, každý úkol potrvá 8 h a musí na sebe navazovat.“ Před potvrzením nesmí v druhém okně přibýt úkol. Po potvrzení a obnovení ověřte oba konce a dvě směrované vazby.
3. Vyžádejte si změnu ve dvou vláknech. Potvrďte jen novější návrh a pak zkuste starší. Porovnejte stav projektu se zprávou o konfliktu. Vyzkoušejte také zahození a cyklus.
4. Ověřte čtenáře, editora bez změn harmonogramu a agenta s právem jen k úkolům. Kontrolujte odpověď, nepřítomnost tlačítka potvrzení i stav po opětovném otevření. V automatickém testu dostává server od modelu také nepravdivou zprávu o úspěchu.
5. Ve vlákně kurátora si nechte připravit jednokrokovou kontrolu nabídky, stáhněte ZIP, pošlete vzorek se dvěma částkami a potvrďte test. V odděleném testovacím katalogu porovnejte stejný požadavek na spuštění pro Draft a Active, pro řádně publikovaný a nepodporovaný proces.
6. Pro automatické ověření použijte postupy v [Testing](../../../docs/testing.md) a izolovanou databázi. Klíčové filtry jsou `SharedChatActionsTests`, `ProjectStructureGantt`, `SharedWorkspaceBrowserTests.Assigned_agent_observes_only_the_callers_selected_project` a `SharedWorkspaceBrowserTests.Scoped_process_opens_the_native_canvas`. Varianty s živým modelem vyžadují povolený testovací účet a čerpají kredit.

## Výsledky validačních běhů

- Release s lokálními knihovnami. V průběhu změny prošlo 451 vybraných komponentových testů. Po poslední úpravě následoval cílený běh 74 testů včetně nových kontrol. Výběry se částečně překrývají.
- Deset průchodů Playwrightem pokrylo přidělení jednoho workflow, živé ceny workflow a procesu, publikovaný proces, realizaci plánu v obou režimech, přístup k projektu a přílohám, plánovač po odhlášení a odvolání práv, přidělení agenta a import schváleného soukromého konceptu.
- Rozšířený test přiřazeného agenta používá řízenou odpověď modelu, skutečný server, autorizaci, databázi a spouštění. V závěrečném sestavení znovu prošly oba průchody pro přiděleného agenta a pro otevření a spuštění publikovaného procesu. Snímky číslované v mapě pocházejí z nezávislých průchodů v běžících ukázkových instancích.
- Kontrola registru vykreslování prošla pro 1 381 vstupů. Výjimka přenositelnosti pro porovnání názvu definice bez ohledu na velikost písmen byla přezkoumána. Cesty souborů se tímto porovnáním nevyhodnocují. Poslední kontrola bez zápisu do baseline prošla pro 16 367 záznamů.
