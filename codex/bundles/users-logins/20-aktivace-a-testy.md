# 20. Ochrana osobní instalace a první regresní testy

15. 12. 2026 · [rozhodnutí](19-architektura.md) · [plán](19g-plan-fazi.md) · [měření](19f-lokalni-rezim-a-vykon.md)

Začátek fází 0 a 1. Rozsah zahrnuje otevření databáze, první vstup v navigaci a chování souborů. Neuzavírá celý převod oprávnění ani srovnání všech 39 tras. Práce probíhá na `development` bez změny `main`, publikace nebo nasazení. Vychází z `bddd22fa4249517541f65528cfe31274f0936285` včetně dříve rozpracovaných místních změn.

## Co rozhoduje o přístupu k datům při spuštění

| Stav | Požadovaný výsledek a místo změny |
|---|---|
| Chybí nebo nesouhlasí identita sdílené instance | Server a offline příkaz načtou stejná nastavení. Konfigurace Shared vyžaduje identitu instance a odpovídající profil. U registrované databáze se ověří také režim a kořen úložiště. |
| Schéma čeká na migrace | [WorkspaceHostingAdmission](../../../src/Foundation/CanDoItAll.Infrastructure/ControlPlane/WorkspaceHostingAdmission.cs) kontroluje posloupnost historie, při potřebě změny získá zámek PostgreSQL, zopakuje čtení a ověří příslušnost dat k dané operaci. Aktivní osobní databázi bety nelze převzít spuštěním v režimu Shared. |
| Schéma je aktuální | Odpadají opakované volání migrátoru a zámek pro migraci. [Koordinátor](../../../src/App/CanDoItAll.Composition/DatasetActivationCoordinator.cs) i nadále kontroluje registraci, místní záznam a SQL. |
| Kontrola nainstalovaného profilu | Samotné ověření vyžaduje registraci a žádnou nezapisuje. První registrace patří do transakce potvrzující připravenost nebo aktivaci. Selhání této transakce zápis vrátí. |
| Připojení, pokračování, reaktivace a obnova | Pro každou operaci se před případnou změnou schématu kontroluje její vlastní očekávaný výchozí stav. Obnova předchozího výběru kontroluje identitu bez spouštění migrací. |

Výchozí testy zachytily i případy, kdy odmítnutý pokus zanechal registraci, offline příkaz přijal jiný režim nebo se šest migrací provedlo ještě před odmítnutím cizí databáze. Testy kontrolují stav po pokusu včetně historie, uchovaného jmenného prostoru a absence neoprávněného zápisu. Stejný mechanismus zámků používá přenos databáze. Nevznikla nová migrace. Dokončenou migraci nelze vrátit odvoláním transakce následné aktivace. Pro obnovu je potřeba odpovídající záloha databáze, souborů i řídicích dat podle [provozního postupu](../../../docs/operations/postgresql-beta-baseline.md).

## Viditelné změny

- [AppShell](../../../src/UI/CanDoItAll.AppComponents/Components/AppShell.razor) zachová neaktivní ovládání při statickém vykreslení. Interaktivnímu uživateli zpřístupní menu hned. Měření v prohlížeči upravuje pouze počet řádků. Odpadá jedno explicitní překreslení po připojení pozorovatele.
- [Mapper uzlů](../../../src/Modules/CanDoItAll.Modules.Workbench/Workbench/ProjectWorkbenchNodeMapper.cs) se shoduje se zdrojem bety. Obecný soubor bez podtypu si zachová původní odznaky a paletu `info / #14b8a6`. Testy zahrnují TXT, Markdown, PDF a XLSX i odlišení výslovně uloženého druhu. Rozpoznání typu nového sdíleného uploadu zůstalo při zápisu. Vykreslení nemění identitu pro následnou editaci.
- [Otevírání příloh](../../../src/Modules/CanDoItAll.Modules.Workbench/ProjectStructure/ProjectStructureFileScopeResolver.cs) rozlišuje chybějící záznam vazby, chybějící referenci a chybějící identifikátor úložiště. Nevybírá úložiště podle shody názvu souboru. Ručně vytvořeným přílohám z [původního šetření](18a-projekt-a-soubory.md) tím žádné ID nepřibylo. Reálná data uživatele zůstala beze změn.
- U procesu po přeuspořádání test míří na konkrétní krok `step:intake`. Před jediným fyzickým kliknutím vyčká na shodnou polohu a zásah těla uzlu. První testovací pokus s asynchronní podmínkou vracel prázdné souřadnice. Konečná podmínka porovnává snímky synchronně. Nastavení kroku musí zůstat přístupné v původním editoru. Jde o změnu testu, produkční nabídka procesu se neměnila.

## Referenční prostředí

Vydaný archiv `CanDoItAll.InstanceManager-win-Portable.zip` měl SHA-256 `2F484BB30CD78FD08646A38433E51BD68374566D1A8D47EEC53027D81B00A210`. Kontrola verze webového procesu potvrdila `0.3.1-beta.1+42e826806b9423e720ab8e1513854ae185dc150f`. Z archivu byla spuštěna pouze webová aplikace s vlastním pracovním adresářem, omezená na loopback. Zkouška nepoužívá instalační program ani běžný uživatelský profil.

Vývojový kandidát používá Release, .NET SDK 10.0.405, runtime 10.0.16, PostgreSQL 18.6 a místní závislosti Components `ddab1a33`, FileTools `4786d12c`, Rag `40d91579` a SemanticCompletion `cefb0f30`. Testy sdílely dočasný server s oddělenými databázemi. Test výběru dat agenta používal řízeného poskytovatele modelu. Nevyžadoval volání placeného API.

## Přechod z vydané bety na stejné syntetické databázi

1. Spuštění bety v osobním režimu se samostatným pracovním adresářem, řídicími daty a prázdnou databází. Historie obsahovala dvě původní migrace. [Test přílohy](../../../tests/Playwright/CanDoItAll.Tests.Playwright/AppSmokeTests.ProjectStructureTextFile.cs) založil přes UI projekt a přes projektové API uložil soubor `project-brief.txt` s obsahem `Local project attachment 2718`. Dvojklik na tělo uzlu i pravé tlačítko → Open otevřely po jednom dialogu FileInteraction na stejné adrese. Samostatně ověřeno i Object index → pravé tlačítko → Open.
2. Po zastavení bety byl spuštěn kandidát nad toutéž sadou. Historie měla osm migrací včetně `20261214121434_AddSimpleChatConversationOwner`. Registrace obsahovala jeden řádek Personal s prázdnými hodnotami InstanceId a ProfileId. V Object indexu byl dostupný stejný příkaz Open. Dialog ukázal stejný text, View, Edit i Revision guarded.
3. Po novém spuštění kandidáta zůstalo osm migrací, stejná registrace i původní příloha. Před editací se ve všech třech kontrolách shodoval jmenný prostor, ID údržby, projekt, klíč uzlu, ID vazby, otisk serializované reference a SHA-256 skutečných bajtů.
4. Na této příloze proběhlo Edit → změna na `Reopened after beta upgrade 314159` → Save. Stav přešel z Unsaved changes na Saved. Nový obsah byl ověřen samostatným čtením z disku a po zavření a otevření dialogu ve View. Identita uzlu i vazby zůstala stejná.

| Kontrolní hodnota | Výsledek |
|---|---|
| Projekt a uzel | `f515e7c6-74dc-4aff-8c79-700f809e534a`, `custom:73075f08d7f543638d688625fae8dd2f` |
| SHA-256 před a po migraci | `9DB3F0131594865E6069C3C77A7F56821C1EF3CB14693DEC77EE9F4442E82402` |
| SHA-256 po vědomém uložení v kandidátovi | `B7843A403400D09C16BAFDE2CF8B1F0AE91D21CF761B5A975235833BE34F6492` |

Test zpožděného měření v [AppSmokeTests](../../../tests/Playwright/CanDoItAll.Tests.Playwright/AppSmokeTests.cs) drží pouze volání pozorovatele navigace. Během čekání přejde kliknutím na Projects, klávesou Enter na Dashboard a zmenší okno. Po uvolnění se méně položek vejde do pruhu, zpřístupní se More a Projects zůstane dostupný. Původní vývojová verze zůstala při čekání neaktivní. První verze testu po uvolnění vyžadovala diagnostický atribut chybějící v betě. Konečná zkouška kontroluje skutečnou změnu nabídky a prošla na betě i kandidátovi.

## Ověření v pracovním stromu

| Skupina | Rozsah | Výsledek |
|---|---|---|
| Unit | Životnost a obnova dat, příkazy, režim hostitele, registr typů, mapování a reference souborů | 87 prošlo |
| Components | Project Structure a akce editoru 138, navigace a MainLayout 49, samostatná Application.UI 28 | 215 prošlo |
| Integration | Aktivace a obnova, historie migrací, přenosy, údržba produktu, vlastníci inicializace a obnova původního výběru | 67 prošlo |
| Playwright | Šest osobních scénářů a devět sdílených včetně agenta, oddělení dat, Simple Chats, procesů, workflow, změny práv, uživatelů a projektu | V jednom běhu 14 z 15. Opravený scénář a dvě související kontroly poté 3 ze 3. Celkem doloženo 15 různých scénářů. |
| Přenositelnost | 6 testů vynucení, 4 testy kontroly artefaktů, 7 testů registru a kontrola 1 374 vstupů | Prošlo. Kontrola sledovaných souborů v dočasném indexu i kontrola včetně nových souborů shodně prošly bez zápisu základny s 16 301 posouzenými nálezy. |

Test projektu kontroloval nepřítomnost Ganttu ještě před dokončením navigace. Následovala kontrola tlačítka Files, která v souběžném běhu vypršela. Test nyní nejdřív vyžaduje načtené plátno. Zachovává všechny kladné i záporné kontroly včetně odvolání oprávnění. Opravené čekání na menu procesu bylo ověřeno opakovaně. Tři přesunutá místa práce s kořenem úložiště byla v základně přenositelnosti zkontrolována proti původním třem místům v koordinátoru.

Sestavení podle [Testing](../../../docs/testing.md) postupně pro `tests/Solutions/CanDoItAll.Tests.Stable.slnx` a `tests/Solutions/CanDoItAll.Tests.Playwright.slnx` s `--configuration Release --no-restore -p:UseLocalCanDoItAllLibraries=true /m:1`. Po pozdějších změnách testů byla sestavena také dotčená testovací sestavení. Výběry přes `dotnet test` byly před spuštěním ověřeny pomocí `--list-tests` a poté spuštěny se stejným filtrem a `--no-build --no-restore`. Počty zahrnují výsledky po jednotlivých změnách, neúspěšné pokusy a opakování se nepřičítají.

Sestavení byla bez chyb. Zůstala varování včetně NU1903 pro `Microsoft.Extensions.Validation` 10.0.14 v sousedních Components, MSB3277 v testech Memory, CS1573, CS8601, CS8602 a xUnit2030. Zkušební aplikace při spuštění upozornila mimo jiné na mapování PromptArtifact a PromptVersion a výchozí hodnotu MaterialProtocol. Tyto oblasti se v tomto kroku neměnily. Po testech byly ukončeny vlastní webové procesy a relace prohlížeče, obnoven předchozí snímek přihlášení a odstraněn vyhrazený PostgreSQL s dočasnými daty.

## Otevřená práce

- Před uzavřením 0–1 zbývá opakované výkonnostní porovnání s betou, obnova celé kopie včetně externích úložišť a další případy starších grantů a konverzací. Kontrola prvního vstupu za zpožděného měření je funkční zkouška. Časy z paralelních běhů testů nejsou podkladem pro závěr o výkonu. Celá sada Stable a distribuční zkoušky nebyly spuštěny.
- [Další postup](19g-plan-fazi.md) počítá s původem volání a životností oprávnění v aplikačních službách. Stále existuje členská projekce souborů se systémovým příznakem a samostatnou filtrací akcí. Současný test dostupnosti vybraných akcí neprokazuje shodu všech nabídek. Totéž platí pro paralelní vlastníky agendy, agentů a automatizací.
- U starších příloh chybí inventář bezpečně opravitelných vazeb. Případné opětovné přiřazení musí ověřit identitu úložiště, původ souboru a oprávnění. Do té doby se nemají rozšiřovat přístupy podle samotné relativní cesty.
