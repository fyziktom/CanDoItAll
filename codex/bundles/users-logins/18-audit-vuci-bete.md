# 18. Sdílená a osobní instance vůči vydané betě

**Rozhodovací podklad k 15. 12. 2026. Pouze analýza.** Vychází z historie vývoje, aktuálního pracovního stromu, skutečného vydání, dvou předem připravených instalací a oddělených pokusů s kontrolními daty.

## Závěr

**Současnou verzi bych jako funkčně rovnocennou sdílenou instanci neuvolnila. Zachovala bych jeden Blazor a vrátila řízení každého úkonu jeho původnímu modulu.** Část rozdělení podle typu účtu zůstala ukrytá za stejnými komponentami. Člen a správce mohou kliknout na stejně vypadající ovládací prvek a předat odlišný objekt jiné službě s jiným výsledkem. Na některých místech je druhý i samotný editor, registr, navigace nebo systém běhu.

Nejsilnější důkaz pochází z jednoho projektu na jednom serveru. Jeden soubor má u správce **28** položek pravého menu, u vedoucího i autora **17**. U obou členů je u projektu uloženo všech šest příznaků. V uloženém záznamu je uzel vedený jako běžný. Aplikace mu během přípravy členského pohledu nastaví `IsSystemManaged = true`. Další části editoru tím dostanou signál o systémovém původu a omezí jeho editaci. Současně platí ještě samostatný filtr akcí a větev pro čtení souboru. **Chybějící zaškrtávátko v CRM nevysvětluje tento rozdíl.** Ani přiřazení globálních oprávnění kvůli jednomu projektu není přijatelné řešení.

Dvojklik v osobní Pilotní zakázce skutečně selhal. Příčinou u obou zkoušených příloh je **neúplná vazba na úložiště z ruční přípravy dat**. Zopakovala jsem stejné selhání s vydanou betou. V izolovaném projektu jsem přidala kontrolní uzly se stejnými soubory a platnou vazbou. Beta i vývoj otevřely TXT ve FileInteraction s možností editace. Naopak změnu výchozího barevného stylu TXT v osobní verzi jsem skutečně naměřila. Tyto výsledky mají různé příčiny a vyžadují různé zásahy.

### Kde najít důkazy

| Podklad | Obsah |
|---|---|
| [18a. Project Structure a soubory](18a-projekt-a-soubory.md) | Dvojklik, přímý vstup a kontextové menu, původ dat, druh uzlu, názvy, barvy, cesty do FileInteraction, oprávnění příloh, agent, Gantt a Manager Summary. Místa v kódu a konkrétní výsledky. |
| [18b. Mapa pracovních postupů](18b-pracovni-postupy.md) | Všechny produkční Razor trasy, vrstva navigace, účty, portfolio, dashboard, CRM, agenti, chaty, obě automatizace, náklady, galerie, správa, přenosy, provoz a rozsah dopadů na osobní režim. |
| [18c. Rozhodnutí a ověření](18c-rozhodnuti-a-overeni.md) | Srovnání pěti cest včetně samostatného Blazoru přes API, sousedního SPA a návratu k betě. Návrh rozdělení odpovědností, oprávnění, pořadí a podmínek přijetí. |
| [18d. Trasy](18d-trasy.csv) | 39 tras × 6 prostředí či účtů, celkem 234 stavů HTTP před přesměrováním. |
| [18e. Uzly](18e-uzly.csv) a [18f. Příkazy](18f-prikazy.csv) | Všech 35 pozorování uzlů kontrolních a skutečných projektů. Sloupec nabídka odkazuje na 12 různých sestav ID první úrovně a listů v pořadí plátna. |
| [18g. Úplný rozdíl souborů](18g-rozsah-zmen.csv) | Inventář 369 změněných sledovaných souborů proti main před přidáním této zprávy, včetně migrací, testů, dokumentace a CI. Počty z git numstat, u binárních souborů pomlčky. Inventář neslouží jako tvrzení o vykonání každého řádku. |

## Co je prokázáno, co už funguje a kde zůstává riziko

| Priorita | Zjištění a jeho význam | Typ důkazu |
|---|---|---|
| Před rozšířením pravomocí | Účet, modul, profil, projekt, životnost, objekt, verze, původ vazby a možnosti hostitele mají odlišné významy. Dnes se jejich důsledky určují v několika vrstvách. Pouhé vynechání členské větve nebo přeskočení filtru může pustit nepovolený zdroj či účinek. To je riziko návrhu. Únik dat se tímto auditem neprokázal. | Zdrojový kód |
| Před vydáním | Menu a rychlé akce se mění i na úkolu, kořeni, poznámkách a bloku. Na přiloženém souboru se zobrazí stejný vnitřní FileInteraction, ale člen dostane pouze režim View s Download. Příznak Files neznamená zápis obsahu. | Stejný objekt ve třech účtech, kód, model i DOM |
| Před vydáním | Stejná adresa Resources s parametry project a file otevře dokument oběma členům. Správce skončí bez tohoto náhledu. Jeden uživatel tedy nemůže spolehlivě předat kolegovi adresu stejného cíle. | Přímá URL a dva různé výklady parametrů |
| Před vydáním | Prompt Gallery po přímém vstupu nebo reloadu selže správci i vedoucímu na chybějícím aktuálním oprávnění relace, Retry vrátí 111 položek. Okamžitá příčina je dohledaná. Přesné pořadí asynchronních událostí vyžaduje řízený test. | Opakované UI a výjimka v kódu |
| Před uznáním shody | Dvojklik agenta už používá Technical editor. Vedoucí však dostává pouze identitu, deset záložek je zakázáno. Plovoucí okno je společné, služba obsluhující agentní konverzaci se liší včetně přípravy kontextu a přímého volání modelu. | Editor a okno v UI, průchod kódem bez živého dotazu |
| Před uznáním shody | Historie a analytika přibyly do základních katalogů i v osobním vývoji. Pro člena se historie procesů na trase projektu explicitně vypíná. Čtení workflow má vlastní plátno a spuštění obou druhů automatizace je omezené na podmnožinu definic. | Navigace v UI, podmínky v kódu |
| Před hodnocením lokálních regresí | Ruční ukázka bez StorageId není platná pozitivní kontrola dvojkliku ani na betě. U souboru bez explicitního podtypu se paleta TXT změnila z info na neutral. Přístup ke správnému úložišti a vzhled jsou nezávislá rozhodnutí. | A/B s vydaným obrazem a záznam aplikace |
| Zachovat a dále prověřit | Na současných datech fungovalo otevření pětikrokového průvodce pro vedoucího, nabídka 28 agentů, 4 týmů a 63 tagů ve Workforce, Simple Chats pro vedoucího, chat z menu i Ganttu, otevření vybraného procesu pro správce i vedoucího a vybraného workflow pro všechny tři účty. | Interakce v prohlížeči v rozsahu uvedeném v 18a a 18b |

**Měřítko shody.** Dva uživatelé se stejným právem na stejný úkon nad stejným objektem mají dostat stejný průběh i s následky. Účet pouze s jedním projektem nepotřebuje právo provozovat celou instanci, aby mohl změnit poznámku nebo prioritu. Rozdíl u cizího projektu, citlivého údaje, systémového výstupu nebo lokálního zařízení vyžaduje jasnou příčinu. Samotné členství takovým vysvětlením není.

## Jak se k tomu vývoj dostal

Kontrola změn po betě ukazuje několik postupně navrstvených rozhodnutí. Lze oddělit okamžik vzniku konkrétní podmínky od jejího pozdějšího projevu. Samotný název commitu pro určení příčiny nestačí.

| Revize ve vývoji | Co se změnilo a co zůstalo |
|---|---|
| `3d7677b62`, `185dd6454`, `a244ec411` | Přibylo přihlášení, spolupráce, řízené přenosy a napojení na standardní Blazor. Oddělení identity a životnosti operací řeší skutečný požadavek. Nová cesta ke stejným úkolům ale získala vlastní hostitele. |
| `647baccf2`, `87075d2a4`, `410fd743d` | Přibyl přístup podle konkrétních zdrojů, omezený katalog a vlastnosti projektu. Rozhodnutí o oprávnění se postupně rozložilo mezi navigaci, výběr dat, plátno, událost i konkrétní službu. |
| `49ad78cec`, `5de08c82c` | Oprava mizení otevřeného menu a návrat ke standardnímu Workbench editoru řešily vykreslení a ovládání. Historie `ProjectStructureMemberAccess.cs` ukazuje zavedení přepisu `IsSystemManaged = true` v `5de08c82c`. Tato konkrétní změna významu přežila přechod na původní komponentu. |
| `9d5c54433`, `d4667614c`, `ab94f190f` | Stabilizace viditelnosti oken, výběru po fokusu a napojení původních pracovních ploch. Obsluha výběru a životnost okna jsou nezávislé na tom, který seznam příkazů obdrží. |
| `37098faa9`, `6f14bd170` | Rozšíření delegace, historie, příloh a chatů. Dodalo chybějící možnosti, ale ponechalo jinou službu agentních dotazů, jiné hranice historie i další přechody mezi pohledy. |
| `e58521be5` | Opětovné použití původních komponent dialogů a oken řeší část starších příkladů. V této revizi přibyl `visualSubtype` v `ProjectWorkbenchNodeMapper.cs` i pro běžný lokální vstup. Doloženo vyhledáním změny výrazu v historii a porovnáním modelu plátna. |
| `f815d23c4`, `bddd22fa4` a rozpracovaný strom | Fyzický dvojklik a ověření čitelné plochy čtečky chrání jeden důležitý případ. Větvení dat, editovatelnost a rozdílné zpracování odkazu přetrvávají i v testovaném obrazu s rozpracovanými změnami. |

### Šest kořenových příčin

1. **Stejná adresa vybírá jiný pracovní postup.** `SharedWorkspaceNavigation.Resolve` a `SharedWorkspaceLayout.razor` 34–79 rozhodují současně o přístupu a o výběru hostitele. Správce jde často rovnou do původního RouteView. Člen téže instance může dostat SharedProjectWorkspace, SharedAssignedAgents, SharedResourceBrowser či SharedAutomationCatalog. U dalších tras se původní stránka používá s jinými vstupy. Dokud se jinde řeší výběr, parametry, dialogy, čtení a zápis, stejné CSS ani společná karta shodu nezajistí.
2. **Ochrana údajů mění význam doménových dat.** Na projektu se spojí původní a omezený graf, soubor ztrácí metadata a dostává systémový příznak. U agentů se interní údaje správně skrývají, ale pro člena zbývá editace identity. U kalendáře se při očištění dat vytratí cíl. Ochrana má zachovat pravdivou informaci o druhu objektu a explicitně vymezit možnosti práce s ním.
3. **Oprávnění a implementované schopnosti se směšují.** Kromě účtu a členství jsou v kódu pevné seznamy přípustných příkazů, typů souborů, uzlů, kroků a parametrů. V `ProjectStructurePage.*` je v jedenácti souborech 48 výskytů identifikátoru `MemberAccess` včetně předání parametrů. Nejde o 48 vad. Vyjadřuje to rozsah, v jakém je tematika uvnitř jediné stránky rozprostřená. `AllowsAction` může vyřadit existující příkaz ještě před voláním služby. Širší role nepřidá kód pro zápis souboru, konfiguraci nástrojů nebo komplexní běh.
4. **Výkon operace se rozdělil i pod stejným UI.** U člena vede otevření dokumentu k pevnému View a samostatné cestě pro obsah. Agentní dotaz sestavuje malý kontext a volá model přímo. U workflow vzniká zvláštní projekce pro čtení. V těchto místech nepomůže další výměna dialogu. Nutná je shoda pracovního postupu od oprávněných dat přes účinek až po návrat a obnovení.
5. **Životnost přístupu, dat a editoru nemá ve všech větvích stejný význam.** Přihlášení, členství, identita projektu při novém založení, konkrétní revize přílohy a aktivní dialog mohou zaniknout zvlášť. Gallery je doložený příklad dotazu bez přiděleného přístupu. Dvojí interpretace URL v Resources je příklad rozdílného vlastníka výběru. Změna parametrů a pozdní odpověď potřebují vlastní důkazy. Ostatní případy nelze automaticky připsat stejné příčině jako Gallery.
6. **Předchozí kritéria přijetí byla užší než cílová zkušenost.** [Předchozí posouzení](17-jednotne-rozhrani.md) už rozeznalo problém převodu na systémový uzel. Při kontrole výsledku souboru ale zdůraznilo návrat ke stejné čtečce a vizuální profil. Ve skutečnosti se zachoval přepis původu, čistě čtecí režim i druhý výklad URL. Funkční důkaz musí zahrnovat původní uživatelský úkol, povolené operace a následek po opětovném načtení.

### Proč mohl test oprávněně projít

`tests/Playwright/CanDoItAll.Tests.Playwright/SharedAccountAssignmentBrowserTests.cs` obsahuje část třídy `SharedWorkspaceBrowserTests`. Metoda `VerifyAssignedAgentAsync` na ř. 599–649 skutečně nahraje `selection.txt` přes Resources, čeká na skener, ověří uložený podtyp text a čitelnost v různých vstupech. V deterministické variantě provádí i fyzický dvojklik. Vlastní ověření `AssertReadablePreviewAsync` začíná na ř. 407. Tento test dokáže odhalit například nulovou výšku čtečky. Nevyžaduje shodu Edit, Delete, Priority, zápisu obsahu ani stejného odkazu pod správcem. Použitá příloha prošla skutečným uploadem. Test tedy neobsahuje ani stejný typ ručně vytvořené vazby jako projekt na 5231.

`.github/workflows/ci.yml` 328–351 navíc pro uvedený výběr prohlížečových testů skládá pevný seznam včetně pěti jmen ze SharedWorkspaceBrowserTests. Obě varianty Assigned_agent_observes_only_the_callers_selected_project v tomto výběru chybějí. Přítomnost třídy v repozitáři a úspěšný vybraný běh se nesmějí interpretovat jako provedení každé metody. Z tohoto zjištění nelze vyvozovat, že by nikdy neproběhly v jiné sadě nebo ručně.

## Referenční stav a síla důkazů

| Předmět | Ověřená identita a rozsah |
|---|---|
| Vydání | Místní main, vzdálený main i cíl vydaného tagu `v0.3.1-beta.1` ukazovaly na `42e826806b9423e720ab8e1513854ae185dc150f`. Pro běhovou kontrolu jsem použila publikovaný obraz `ghcr.io/fyziktom/candoitall:0.3.1-beta.1` podle digestu `sha256:e6eaf0942ecf1e180a8fccc173b2df74fb06defb8d8a1725d8591380364ef394` s odpovídajícím označením Git revize. |
| Vývoj | Místní `development` na `bddd22fa4249517541f65528cfe31274f0936285`. O jednu revizi před místní referencí origin/development `f815d23c4`. Při zahájení 20 rozpracovaných souborů, +160 a −78 řádků proti HEAD. Analyzovaný obsah sledovaných souborů odpovídal stromu `0fcca832a27378825b1d93ca521a6733e9a53a3f`. |
| Spuštěný kandidát | Stávající `candoitall-parity-check:tree-5aa09cf584ae`. Rozdíl stromu `5aa09cf584ae013c00e196dd5b7e3a6018c3b111` proti rozpracovanému obsahu se týká pouze `tools/Validation/Portability/portability-risk-baseline.json`. Zdrojový kód a testy se shodují. Naměřené chování se vztahuje k tomuto náhledu včetně rozpracovaných změn. Samotný HEAD se od obrazu liší v 17 souborech pod src. |
| Závislosti | V CI se reference CanDoItAll.Components mezi betou a vývojem posunula z `1c24e9d3f` na `ddab1a338`. FileTools zůstává na `4786d12c4`. Rozdílný seznam příkazů je přítomen již v modelu poskytovaném jednotné komponentě na stejném serveru. K vysvětlení tohoto rozdílu není potřeba předpokládat vadu knihovny plátna. |
| Rozsah porovnání | 50 commitů včetně sloučené historie, 41 po první rodičovské linii. Rozdíl od main k rozpracovanému stavu je 369 sledovaných souborů, +89 639 a −1 726 řádků. Z toho 278 souborů v src (75 App, 18 Foundation, 22 MAF, 97 Modules včetně 54 Workbench, 11 Processes a 55 UI) a 54 v tests. |
| Interpretace velikosti | Po vyloučení generovaných Designer a ModelSnapshot v src zůstane 271 souborů, +11 886 a −1 400 řádků. Jen `CanDoItAll.Web/Collaboration` a `CanDoItAll.Web/Components/Collaboration` přidaly 5 730 řádků ve 48 souborech. Patří sem i nezbytná autentizace a přenosy. Toto číslo neměří množství duplicit. |

### Provedené pokusy

1. Proti vydanému linuxovému obrazu a kandidátovi v osobním režimu jsem použila oddělené instalace s vlastními dočasnými daty a dvěma čerstvými databázemi na izolovaném PostgreSQL 18. Srovnatelný projekt se dvěma původními a dvěma správně navázanými kontrolními uzly. Každá verze dostala vlastní platnou identitu úložiště. Poslední dvojice poslouchala na loopbacku 52719 a 52720. Vlastní data uživatele nebyla použita pro provoz staršího kódu.
2. V běžící osobní ukázce 5231 a sdílené ukázce 5232 jsem ověřila reálné projekty ze snímků, stav vazeb, přidělení a chování stránky. Pro oddělení vlivu rolí jsem ve sdílené instanci porovnávala stejné objekty v samostatných relacích. U původních projektů jsem neprováděla opravy, nahrávání, ukládání, přidělování ani spouštění běhů.
3. Sčítání produkčních stránek zahrnuje `@page` a `@attribute [Route(…)]` webu a modulů. V betě 34, ve vývoji 39. U všech dnešních vzorů jsem zkontrolovala přímý vstup HTTP, včetně pěti nových oproti betě. Trasy s parametry dostaly konkrétní identifikátory. Kód 200 pro interaktivní Blazor může znamenat i prázdný seznam, editor odmítnutý při načítání nebo chybu po prvním renderu. Proto jsem důležité scénáře ověřila samostatně v Chromium pomocí Playwrightu.
4. Zvlášť jsem porovnala datový model plátna, fyzicky otevřené menu, výsledek skutečného dvojkliku, příkazu Open a zvolených přímých odkazů. V dalších oblastech detailní přílohy rozlišují pozorování v UI, omezení v kódu a hypotézy k budoucímu ověření.

| Prostředí | HTTP 200 | 302 | 404 |
|---|---:|---:|---:|
| Beta v izolaci | 34 | 0 | 5 |
| Vývoj v izolaci | 35 | 0 | 4 |
| Osobní 5231 | 35 | 0 | 4 |
| Sdílená 5232, správce | 38 | 1 | 0 |
| Sdílená 5232, vedouci | 23 | 1 | 15 |
| Sdílená 5232, autor | 15 | 1 | 23 |

**Důkazy mimo Git.** Na tomto počítači v `%LOCALAPPDATA%\CanDoItAll\ManualTesting\collaboration\overeni\beta-audit-20261215` je 24 PNG, `pozorovani.json` s výběrem odečtů ze stránky, `ownership.md` s identitami dočasného prostředí a `SHA256SUMS.txt`. U JSON chybějící položka znamená, že údaj není v daném výběru zachycen. Pro soubor jsou nejvhodnější dvojice `beta-bound-zadani-dbl.png` a `dev-bound-zadani-dbl.png`, dále `local-ukazka-dbl.png`, `beta-ukazka-dbl.png` a sady `admin-…`, `vedouci-…`, `autor-…` se stejným ID uprostřed a příponami `-menu`, `-dbl` a `-open`. Pro Gallery jsou zvlášť snímky prvního vstupu a po Retry. V CSV označuje `dev` izolovaný vývoj, `local` osobní 5231. U členské konfigurace je `sdilena-6` první TXT druhu Text a `sdilena-7` druhý TXT druhu File.

**Omezení.** Rozsah je úplný pro inventář rozdílu souborů a přímé vstupy na uvedené Razor trasy. U jednotlivých operací jsem vybrala popsané cesty podle hlášení a rizika. Nejde o důkaz všech kombinací práv, dat, připojených zařízení a stavů. Nebyl proveden úplný průchod nativním Windows desktopem ani test všech backendů úložišť. Nebyla provedena nová živá interakce s placeným modelem, hromadná změna účtů, editace a zápis nad původními daty, obnova instalace ani test všech dlouhotrvajících běhů. Závěry o těchto účincích vycházejí z rozboru kódu a jsou odděleny od výsledků prohlížeče. Neproběhlo sestavení ani plná sada .NET či CI. Zpráva a tabulky v `codex/` jsou jedinými novými soubory v repozitáři. Žádné chráněné soubory se v rámci této analýzy neměnily.

**Úklid.** Po pokusech byly odstraněny vlastní testovací kontejnery obou verzí a PostgreSQL, izolovaná síť, dočasný certifikát, pracovní adresář a nově stažený obraz bety. Ověřena nepřítomnost dočasných zdrojů i naslouchajících portů. Ukázky 5231 a 5232 i jejich databáze zůstaly na místě. Běžná instalace na 5032 byla mimo test.

## Přímé odkazy na rozhodující místa

Odkazy míří na soubory v tomto pracovním stromu. Čísla řádků a důsledky jsou rozvedeny v jednotlivých částech auditu.

| Oblast | Zdroje |
|---|---|
| Rozhodnutí o trase a výběr stránky | [SharedWorkspaceNavigation.cs](../../../src/App/CanDoItAll.Web/Collaboration/SharedWorkspaceNavigation.cs) · [SharedWorkspaceLayout.razor](../../../src/App/CanDoItAll.Web/Components/Collaboration/SharedWorkspaceLayout.razor) |
| Změna původu, příkazy a obsluha gest | [ProjectStructureMemberAccess.cs](../../../src/Modules/CanDoItAll.Modules.Workbench/WorkManagement/ProjectStructureMemberAccess.cs) · [ProjectStructurePage.Access.cs](../../../src/Modules/CanDoItAll.Modules.Workbench/Pages/ProjectStructurePage.Access.cs) · [ProjectStructurePage.razor](../../../src/Modules/CanDoItAll.Modules.Workbench/Pages/ProjectStructurePage.razor) |
| Vazba, vzhled a vstupy do prohlížeče souborů | [ProjectStructureFileScopeResolver.cs](../../../src/Modules/CanDoItAll.Modules.Workbench/ProjectStructure/ProjectStructureFileScopeResolver.cs) · [ProjectWorkbenchNodeMapper.cs](../../../src/Modules/CanDoItAll.Modules.Workbench/Workbench/ProjectWorkbenchNodeMapper.cs) · [ProjectAttachmentSource.cs](../../../src/Modules/CanDoItAll.Modules.Workbench/WorkManagement/ProjectAttachmentSource.cs) · [SharedResourceBrowser.razor](../../../src/App/CanDoItAll.Web/Components/Collaboration/SharedResourceBrowser.razor) · [ResourcesUrlState.cs](../../../src/Modules/CanDoItAll.Modules.Resources/Pages/ResourcesUrlState.cs) |
| Přidělení práv, editace agenta a dotaz modelu | [SharedAccountGrantButton.razor](../../../src/App/CanDoItAll.Web/Components/Collaboration/SharedAccountGrantButton.razor) · [SharedAgentEditor.razor](../../../src/App/CanDoItAll.Web/Components/Collaboration/SharedAgentEditor.razor) · [SharedProjectAssistant.cs](../../../src/App/CanDoItAll.Web/Collaboration/SharedProjectAssistant.cs) |
| Katalog, čtení a spuštění automatizací | [SharedAutomationCatalog.razor](../../../src/App/CanDoItAll.Web/Components/Collaboration/SharedAutomationCatalog.razor) · [SharedAutomationReader.cs](../../../src/App/CanDoItAll.Web/Collaboration/SharedAutomationReader.cs) · [SharedWorkflowExecution.cs](../../../src/App/CanDoItAll.Web/Collaboration/SharedWorkflowExecution.cs) · [SharedProcessExecution.cs](../../../src/App/CanDoItAll.Web/Collaboration/SharedProcessExecution.cs) |
| První vyhledávání v galerii | [PromptGallerySearchHost.razor](../../../src/Modules/CanDoItAll.Modules.Prompts/Components/PromptGallerySearchHost.razor) · [PromptGalleryObservation.cs](../../../src/Modules/CanDoItAll.Modules.Prompts/Components/PromptGalleryObservation.cs) · [PromptGallerySearchSession.cs](../../../src/Modules/CanDoItAll.Modules.Prompts/Components/PromptGallerySearchSession.cs) |
| Podoba HTTP rozhraní sdíleného serveru | [SharedWebEndpoints.cs](../../../src/App/CanDoItAll.Web/Collaboration/SharedWebEndpoints.cs) · [ApiEndpointRouteBuilderExtensions.cs](../../../src/App/CanDoItAll.Web/Api/ApiEndpointRouteBuilderExtensions.cs) |
| Ověření čitelnosti náhledu a výběr testů | [SharedAccountAssignmentBrowserTests.cs](../../../tests/Playwright/CanDoItAll.Tests.Playwright/SharedAccountAssignmentBrowserTests.cs) · [ci.yml](../../../.github/workflows/ci.yml) |
