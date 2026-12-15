# 18a. Project Structure a soubory

Stav 15. 12. 2026. [Rozsah a revize](18-audit-vuci-bete.md) · [další moduly](18b-pracovni-postupy.md) · [návrh ověření](18c-rozhodnuti-a-overeni.md). Čísla řádků platí pro analyzovaný pracovní strom.

## Jak oddělit čtyři proměnné

Dva snímky ukazují různé prohlížeče, motivy, zoom plátna (80 a 100 %), projekty, soubory, vazby i identity. Nelze z nich určit, který rozdíl způsobila verze. Proto jsem porovnala postupně tyto dvojice.

1. **Stejný zdrojový tvar dat a jiná verze.** Dvě izolované instalace, oficiální beta z main a aktuální vývoj v osobním režimu. Dvě prázdné databáze, stejná sémantika záznamů a stejný obsah. Součástí byly i dvě pozitivní kontroly se skutečným ID úložiště příslušné instalace.
2. **Stejný soubor a jiná identita.** Na jednom serveru 5232 a stejném uzlu vlastní čerstvé relace admin, vedouci, autor. Fyzické kliknutí na tělo uzlu, odečet nabídky z DOM, samostatně dvojklik a pravé tlačítko → Open. Pro srovnání všech uzlů také rekurzivní odečet dat nabídky před vykreslením z modelu plátna.
3. **Skutečná osobní instance 5231.** Kontrola obou existujících vazeb a souborů, opakování dvojkliku v prohlížeči. Do žádného z původních projektů jsem nezapisovala. Prohlížeč byl Chromium s plochou 2100 × 1180 CSS px. Základní snímky jsou v místní složce důkazů popsané v hlavní zprávě.
4. **Odlišení vstupů.** Otevření uzlu, prohlížeč stromu, Resources, souhrn, místní otevření a stažení jsou různé operace. Zobrazení textu nedokládá možnost upravovat obsah, uložit konkrétní revizi ani změnit metadata uzlu.

## Dvojklik v Pilotní zakázce

Při obou pokusech na 5231 se událost do aplikace dostala. Log zaznamenal `Project file interaction failed` pro konkrétní klíče. Rozhraní vrátilo `The node does not identify a supported stored file.`. Otevírání skončilo před vytvořením okna. Samotná změna velikosti dialogu nebo události myši by tento případ neřešila.

| Tvar vazby přílohy | Osobní 5231 | Vydaná beta | Vývoj na stejných kontrolních datech |
|---|---|---|---|
| `ukazka.ps1`, 56 B, pouze komentář, bez StorageId | chyba vazby | chyba vazby | chyba vazby |
| `zadani.txt`, 53 B, bez StorageId | chyba vazby | chyba vazby | chyba vazby |
| Stejný TXT, ID platného místního úložiště | původní data beze změny | FileInteraction, text, View/Edit, Revision guarded | totéž |
| Stejný PS1, ID platného místního úložiště | původní data beze změny | FileInteraction, jen čtení, nepodporovaný formát | totéž |

Kontrolní uzly měly vlastní identifikátory, klíč s předponou `bound-`, rozlišující název a pozici. Pro rozlišení obsahu zůstaly podstatné údaje včetně cesty a bajtů stejné. Ověření se týkalo otevření. Skript se nespouštěl a nedošlo k uložení.

- Zdroj záznamů na 5231 je **mimo repozitář** v `%LOCALAPPDATA%\CanDoItAll\ManualTesting\collaboration\operator\seed\Program.cs`, ř. 63–75. Konstruktor `StorageObjectReference(null, FileSystem, RelativePath, …)` pro obě přílohy. Soubor na disku ani vyplněná cesta neidentifikují jednoznačně oprávněné úložiště. Jde o ruční přípravu dat, která neprošla běžným vytvořením přílohy.
- `ProjectWorkbenchNodeMapper.cs` 77–96 používá pro odznak i původní jméno média. `ProjectStructureNodeHelpers.cs` 77–86 dovolí zahájit náhled podle přítomné vazby. Ani jedna indicie nepotvrzuje čitelnost souboru.
- `ProjectStructurePage.ComponentAdapters.cs` → `ProjectStructurePage.razor` 1267–1339 → `OpenAttachmentPreviewAsync` 2528–2626 → `KnownFileInteractionCoordinator.OpenBoundAsync`. Při chybě se nastaví `workflowFeedback`, k nastavení `previewNode` se nedojde. Vizuální dojem „nic se nestalo“ má konkrétní příčinu.
- `ProjectStructureFileScopeResolver.cs` 233–260 a 338–380 vyžaduje platný neprázdný `StorageId`. Výjimka je úzce vymezena pro systémovou projekci snímku běhu procesu. Běžný ručně vložený File ji nesplní. Resolver ani koordinátor nejsou v rozdílu proti betě. To vyvrací předpoklad, že by **tento konkrétní vstup** na betě fungoval. Netýká se to historických projektů s jinou vazbou.
- `SharedProjectAttachments.cs` 66–83 oproti tomu umí u reference bez ID vyžádat výchozí souborové úložiště a následně kontroluje poskytovatele a původ. Pravidla řešení stejného tvaru reference jsou rozdílná. U testovaných souborů na 5232 ID existovalo. Nelze vyvozovat, že každý starý záznam je sdílitelný.

**Budoucí oprava dat má vlastní postup.** Prověřit výskyt chybějících ID podle původu (ruční příprava, import, historický upload, výstup procesu). U nových dat používat skutečnou cestu vytvoření přílohy. U starých nejdřív výpis bez zápisu a kontrola projektu, kořene, fyzické identity, původu, obsahu a rozhodnutí o přístupu. Nejednoznačné případy vyžadují výslovné nové připojení. Dosazení výchozího úložiště plošně by mohlo otevřít jiný stejnojmenný soubor. V UI rozlišit chybnou vazbu, odepření oprávnění, změnu revize, nedostupný soubor a nepodporovaný typ náhledu.

## Ověřená změna v osobním režimu

U TXT **bez uloženého podtypu** vykázala beta `info / #14b8a6`, vývoj `neutral / #64748b`. Platí pro původní i správně navázaný TXT. PS1 zůstal v obou verzích `info`. Počty a posloupnost ID položek menu těchto kontrol byly shodné. Jde o měření dat plátna, nikoli o odhad z barev motivu.

`Workbench/ProjectWorkbenchNodeMapper.cs` 52–74 nově dopočte `visualSubtype` z názvu a MIME, zatímco uložený podtyp ponechá. Změna zasáhla i lokální volání. Proto může být na plátně vizuální styl textu, současně popisek „File“ a v jiném místě „Text“. V reálné Společné zakázce se oba TXT u všech tří účtů zobrazily s paletou neutral, jeden s druhem Text a druhý File. Schválit jednotné pravidlo pro výchozí typ a zvlášť pro rozpoznaný obsah. Identita pro souběh se nesmí měnit kvůli barvě.

## Stejný uzel Společné zakázky pod třemi účty

Příloha `spolecne-zadani.txt`, ID uzlu plátna `custom:6d5b0d11dc8e4ab386cb2f5342a66d4b`, patří k projektu `79a4babb-2b87-4bdc-bba7-cbddde051d8f`. Srovnání proběhlo nad jedním záznamem, jehož skutečné `IsSystemManaged` je false. Druhý TXT `podklady-pro-poradu-37098faa9.txt` má v datech jiný podtyp, výsledek projekce práv na menu je stejný.

| Vstup | Admin | Vedouci | Autor |
|---|---|---|---|
| Skutečná role a zapsané vlastnosti projektu | administrátor | Manager, 63 | Editor, 63 |
| Explicitní změna přístupu k této příloze | nevyžadována | žádná | žádná |
| Název v předaném modelu | Podklady ke společné zakázce | spolecne-zadani.txt | spolecne-zadani.txt |
| `isReadOnly` v modelu plátna | false | true | true |
| Fyzicky zobrazené položky pravého menu | 28 | 17 | 17 |
| Dvojklik i Open z menu | Revision guarded, Edit node details, View/Edit | Read only, Download | Read only, Download |
| Vnitřní `file-interaction` po otevření | 1018 × 748 | 1252 × 748 | 1252 × 748 |

Všechny tři relace měly `project-structure-direct-file-interaction` a uvnitř `file-interaction`. Členský dialog připomíná prostý náhled, protože režim, název, nabídka nástrojů a poskytovatel obsahu se opravdu liší. Starší snímek s malým náhledem přímo v `/resources?project=…&file=…` zachycuje jiný vstup a starší stav. Pouhá přítomnost stejného prvku v DOM zavádí.

### Rozsah odchylky v celém grafu

V tabulce jsou nejprve počty položek první úrovně a za lomítkem počty listů při rekurzivním průchodu, včetně voleb uvnitř skupin. Jde o nabídku předanou plátnu. Počet listů zahrnuje varianty stejné operace. Neříká, kolik samostatných příkazů by server přijal. První úroveň obou rolí členů se shodovala s adminem jen částečně.

| Uzel | Admin | Vedouci i autor | Co z první úrovně vypadlo |
|---|---:|---:|---|
| Backlog block | 32 / 136 | 27 / 99 | summary, move-descendants-to-subproject, test, group-people, group-infrastructure |
| Task | 27 / 118 | 23 / 91 | summary, move-descendants-to-subproject, test, group-people |
| Project | 26 / 130 | 17 / 61 | progress, marker, project:add-subproject, edit, browse-files, summary, priority, group-people, group-infrastructure |
| Note, dvě instance | 32 / 136 | 27 / 99 | stejné jako u Backlog block |
| Text a File | 28 / 97 | 17 / 33 | progress, marker, edit, add-process, add-workflow, summary, move-descendants-to-subproject, priority, test, delete, group-infrastructure |

Přesné pořadí a složení ostatních skupin je v [uzlech](18e-uzly.csv) a [příkazech](18f-prikazy.csv). Na zkoušeném souboru v Pilotní zakázce bylo 26 položek. `ProjectStructureActionCatalogAdapter.cs` 262–265 vynechá `disconnect` a `reconnect` při prázdném ParentId. Rozdíl 26 proti 28 odpovídá této podmínce. Rozdíl 28 proti 17 lze připsat projekci a filtru při stejné topologii.

Při měření u položek s potomkem, jehož šířka textu překročila šířku prvku a CSS používá výpustku, vyšlo 18 z 28 u správce, 10 ze 17 u člena a 16 z 26 na kontrolním TXT v betě i ve vývoji. Celá nabídka se do plochy vešla. Tím se vysvětluje část špatné čitelnosti, ne odstranění příkazů. Samostatné téma pro původní komponentu je čitelnost názvů, zkratek a stabilita polohy akcí při různých počtech položek.

### Jak vzniká rozdíl

1. `ProjectMembership.cs` 6–33 zná Reader, Editor, Manager. Hodnota 63 pokrývá EditStructure, EditMetadata, Files, Gantt, EditSchedule, ManagerSummary. Výpočet je průnik přidělení (případně výchozího nastavení), stropu role a stropu účtu. Staré null přidělení není 63. `SharedProjectWebSession.cs` 80–95 rozlišuje čtení, široký zápis, zápis struktury, delegaci, vytvoření a působnost napříč projekty. Samostatné oprávnění k reviznímu zápisu bajtů mezi šesti volbami chybí. Změna role Editor → Manager tento stav neřeší.
2. `SharedStructureBoundary.razor` 7–10 předá do stejné stránky `ProjectStructureMemberAccess`. `SharedStructureScope.cs` 17–37 zachytí databázi, projekt, jeho životnost, účinné volby a seznam souborů. Tato hranice má smysl. Současně mění chování už pouhá přítomnost objektu v kaskádě.
3. `SharedProjectStructure.cs` 25–67 vytváří druhý popis grafu z nesystémových řádků a zvlášť řeší odkazované procesy. `ProjectStructureMemberAccess.ProjectAsync` 118–168 jej skládá s plným modelem. Pro soubory a definice vymění titul, smaže podtitul, poznámky, cesty, metadata a reference, rekonstruuje trasu a nastaví **IsSystemManaged = true**. Kvůli ochraně údajů tak mění i význam objektu. Jiným druhům rozhoduje o existenci `OwnsContent`. Chybějícího rodiče nahradí kořenem, hrany k neviditelným uzlům zmizí, údaj o rodičích kořene se vynuluje, stav pohledu je null a v rozsahu hierarchie zbývá jeden projekt.
4. `ProjectStructurePage.razor` 1088–1100 přiřadí takovému souboru na plátně jen čtení. `ProjectStructurePage.Access.cs` 22–70 a `.CreateCatalog.cs` 24, 73 navíc filtrují menu, podnabídky i vytvoření podle ID akce. Volby založení obsahu a spojování mají výjimky před kontrolou systémového uzlu. Editace a mazání jí neprojdou. Neznámá ID mimo povolené skupiny vypadnou i na normálním úkolu. `.NodeEditing.cs` 405–420 u systémového uzlu hledá jinou autorskou plochu. Kosmeticky vrátit Edit nestačí.
5. V `ProjectStructurePage.razor` 1275–1282 dává členovi dvojklik na systémovém nebo needitovatelném uzlu `OpenMemberNodeAsync`. U jiného editovatelného uzlu kromě odkazu se před běžnou obsluhou otevřou rychlé akce. `.NodeQuickActions.cs` 37–48 zamění primární akci za inspektor a vyprázdní sekundární akce. Open z menu má vlastní větev na ř. 1662–1667. `OpenMemberNodeAsync` 80–93 rozlišuje pouze soubor, navázanou automatizaci a obecný inspektor. Proto je třeba měřit všechna vstupní gesta i pro další druhy uzlů.
6. `ProjectStructurePage.razor` 2539–2558 načte pro člena `ProjectAttachmentSource`. Jeho `Request` má pevný `FileInteractionMode.View`. `ProjectStructureAttachmentPreviewDialog.razor` 40–65 skládá stejný `ContentFileInteractionDialog`, avšak bez místní editační relace, jejího uložení, změny režimu a editace detailu uzlu. Otevření v aplikaci a složce na hostiteli je výslovně omezené. Poslední dvě akce by na serveru mohly pracovat s cizím počítačem a zaslouží samostatné rozhodnutí o cílovém zařízení.

**Zásadní závislost pro budoucí změnu.** Prosté odstranění příznaku IsSystemManaged může poslat dvojklik přímo do dialogu rychlých akcí. Ponechání surové vazby by zase zpřístupnilo interní informace. Nejdříve je nutné rozdělit původ uzlu, bezpečné údaje pro zobrazení, dostupnost jednotlivých operací a cílový způsob otevření. Test musí ověřit i to, že úprava jiného pole nezapíše zredigované prázdné údaje zpět do databáze. Takovou ztrátu jsem při tomto auditu nezpůsobila ani nedoložila.

## Kudy soubor prochází a kde se cesty rozcházejí

| Vstup | Lokální a zpravidla správce | Člen | Důsledek |
|---|---|---|---|
| Projects → soubory | panel nad projektem, zdroje dle hostitele | `SharedProjectWorkspace.razor:233` přesměruje na `/resources?project=…` | jiný návrat, historie, aktivní projekt a výběr |
| Plátno → soubory projektu | standardní poskytovatelé a katalog akcí | `ProjectStructurePage.ToolWindows.cs` a `SharedResourceFileProvider`, kořen aktuálního projektu | stejné okno, užší operace, v menu kořene chybí i browse-files |
| Dvojklik → konkrétní uzel | rozlišení vazby, relace a revizní ochrana | přístup přes účet, projekt, životnost, uzel a otisk | stejný renderer, dostupný obsah a editační smlouva se liší |
| Resources | `ResourcesPage` umí registry i browse, editor typovaného zdroje, konektory, vyhledávání a validaci | `SharedResourceBrowser` zobrazuje `ResourceFileContent` a vlastní dialog pro přidání, registr zde není | volba režimu mění účel celé stránky |
| Přidání | standardní výběr a uložení aktiv | `SharedProjectUploads` a kontrola na serveru, z Resources i z plátna | bezpečnostní kontrolu zachovat, sjednotit nabídku a výsledek včetně cílového rodiče |
| Agent | politika agenta, nástrojů, úložiště a běhu | navíc omezený výběr jednoho textu a přímé předání výňatku kontextu modelu | přečtení TXT v UI neznamená schopnost agenta volat původní nástroje |

**Reprodukovaná nekompatibilita odkazu.** Na stejném serveru jsem přímo otevřela `/resources?project=79a4babb-2b87-4bdc-bba7-cbddde051d8f&file=9a4db3a8-69b2-44a6-9518-566379374b32`. Vedouci i autor dostali vnitřní FileInteraction 2000 × 940 se správným textem, admin na tomto odkazu neměl otevřený žádný FileInteraction. `SharedResourceBrowser.razor` 136–138 a 158–165 interpretuje `project` a `file` jako dvojici a automaticky otevře položku při jednom odpovídajícím zdroji. `ResourcesUrlState.cs` 27–35 a `ResourcesPage.razor.cs` 16–23 používají `project` jako filtr, `projectId` a `resourceId` pro jiný význam a klíč `file` takto nezpracovávají. Odkaz předaný z jedné role jiné tedy nezachovává cíl. Výsledek neříká nic o oprávnění správce otevírat tentýž soubor jinou cestou.

### Co se musí zachovat

- `SharedProjectFiles.cs` 65–209 rozlišuje viditelnost, čtení a delegaci. Projektová příloha s ověřeným původem může být čitelná bez jednotlivého přidělení. Excluded ji vyloučí. PinnedContent omezí čtení na konkrétní vazbu a obsah. Čtení znovu kontroluje právo a otisky, u delegace se ověřuje i právo správce projektu. Po změně obsahu nelze automaticky přenést souhlas příjemce na jiné bajty.
- `SharedProjectAttachments.cs` 66–119 přijímá FileSystem s RelativePath, vyžaduje podporované čtení a omezuje obsah na 8 MiB. Cesta, příslušnost k projektu a validace původu ovlivňují příznak ProjectOwned. `SharedResourceFileProvider.cs` 8–18, 48–50 vypíná uchování stavu relace, pro soubor nabízí Select a Preview. `ProjectAttachmentSource.cs` 25–44 ověřuje vazbu i hash v dalším čtení, ale i rozsahové čtení začíná opětovným načtením celého souboru. Změřit provoz u PDF, velkých dokumentů, více oken a odvolání. Neprohlašuji výkonnostní regresi bez měření.
- Přidání vyžaduje Files a EditStructure. `SharedProjectUploads.cs` 10–69 kontroluje typ, velikost, výsledek skeneru, vhodné výchozí úložiště a opakovaně přístup. Povoleny jsou TXT, MD, CSV, JSON, LOG, PDF, XLSX, DOCX, PNG, JPG, JPEG a WEBP. Výběr obrázku jako souboru a vytvoření uzlu ImageAsset jsou odlišné operace. `ProjectAssetStorageService` nyní předává preferované ID z této cesty. Neotevírat vzdálenému prohlížeči lokální cesty hostitele a nevyřazovat kontrolu nahraného obsahu.
- `SharedProjectAssistant.cs` 93–170 a 264–266 vyžaduje povoleného agenta, společný projekt v odpovídající životnosti, přístup agenta k nástrojům a úložišti i přístup uživatele. Do výběru jdou jen TXT, MD, CSV, JSON, LOG. Zvolený soubor musí být UTF-8 do 32 KiB bez nulového bajtu. Výběr podle přípony a kontrola velikosti při dotazu probíhají v různou dobu. Soubor větší než limit tak může být vidět před pozdějším odmítnutím. Doporučuji zobrazit důvod už při výběru.

## Gantt, kalendář, souhrn a pracovní úkoly

Ve vydané betě, izolovaném vývoji i ve třech účtech na 5232 jsem otevřela Gantt a Manager Summary. Tlačítko chatu v Ganttu bylo viditelné a přidání úkolu povolené. Po načtení přehledu se zobrazily metriky. Bez zápisu do úkolů. Oba členové dostali pouze This project. Správce a oba osobní kontrolní běhy také Project + all subprojects a Uncategorized agent activity.

- `ProjectStructurePage.razor` 97–119, `SharedProjectStructure.cs` 115–119 a `ProjectManagerSummarySource.cs` 45–70. Samostatné právo Gantt, další EditSchedule pro změnu rozvrhu a ManagerSummary pro čtení zprávy. Při existenci členského ověření je jiný rozsah než aktuální projekt zakázán i ve zdroji zprávy. Při povoleném rodiči i dítěti tudíž stále nelze získat souhrn stromu. Nezařazená aktivita vyžaduje vlastní rozumný rozsah.
- `ProjectStructureMemberAccess.cs` 100–115 odfiltruje v kalendáři soubory a definice, z událostí odstraní ArtifactId a ArtifactKind a odkaz vede na strukturu. Tlačítko Open linked artifact může být vidět i po ztrátě přesného cíle. Ověřit volbu události, cíl, návrat a obnovení filtru.
- `ProjectStructureGanttPanel.razor.cs` 129–142, 503–606, `ProjectStructurePage.ComponentAdapters.cs` 473–479 a `SharedStructureScope.cs` 40–63 odlišují cenu zdroje, výběr lidí, agentů a verzí automatizací. Vytvoření, editace, přetažení, přepočet, export a připojení zdroje potřebují testy pro kombinace EditSchedule bez EditStructure a obráceně. Neudělovat citlivé údaje o lidech s právem plánovat.
- Při ztrátě oprávnění se musí uzavřít i odvozené pohledy, dříve otevřené výběry, náhledy, historie a exporty. `SharedStructureBoundary` znovu kontroluje stav po 4 s. `ProjectStructureMemberAccess.HasCurrentFilesAsync` porovnává jména pro předchozí sadu ID. Shoda jmen nepotvrzuje shodu revize. Proto má význam samostatné ověření při čtení a budoucím zápisu.

## Kontrolní rozpad menu do poslední volby

Porovnání M7 → M12 na témže souboru dává 97 proti 33 listovým volbám. Všech 33 členských ID existuje i v M7. Zbývajících 64 voleb se rozpadá následovně.

| Ztracené volby | Počet | Proč rozhodnutí není stejné |
|---|---:|---|
| Hodnoty průběhu, značky a priority | 13 + 11 + 7 | Filtr na systémovém uzlu je odmítne před zpracováním obvyklých voleb. Jejich odebrání nemá přímou souvislost s oprávněním zapisovat bajty. |
| Editace uzlu a smazání | 2 | Stejná podmínka jako u priorit. Zvlášť prověřit, zda smazání odpojí uzel nebo provede i úklid připojeného aktiva. |
| Přidání procesu nebo workflow | 2 | Výslovná podmínka pro nesystémový uzel či aktivní projekt. Vlastní dostupnost cílových definic se posuzuje až v další vrstvě. |
| Summary, přesun potomků do podprojektu, Test | 3 | Chybí zde i na běžné poznámce. Omezení se tedy nevyčerpává systémovým příznakem na souboru. Cíl v jiném projektu či testovací prostředí může vyžadovat další souhlas. |
| Assets | 6 | Mermaid, audio, přidání a generování samostatného obrazového aktiva, video a reference na tajemství nejsou ve výběru. Příkaz pro vložení obrázku jako přílohy zůstal. |
| Runtime | 11 | Z dvanácti původních položek zůstal vzdálený repozitář. Chybějí místní a složkový repozitář, pět typů skriptů a čtyři prostředí. |
| Infrastructure | 9 | Server, doména, DNS, Docker, databáze, adresář, úložiště, klíč a AI. Celá skupina po filtraci nemá potomky. |

Přesně 64 vysvětlených rozdílů není 64 požadavků na automatické odemčení. Především u infrastruktury, místních aplikací a práce s tajemstvím je potřeba oddělit možnost kreslit a popsat prvek v projektu od oprávnění na daném systému něco provést. Právě tak je nutné rozlišit vložení odkazu, čtení cíle a změnu cíle. Jinak se běžná editace návrhu zbytečně spojí s provozním přístupem.

Za pozornost stojí i opačný směr. Na uzlu označeném v plátně pro člena jako pouze ke čtení jsou nadále přítomny `connect`, `reconnect`, `disconnect` a část vytvoření. Tuto kombinaci lze v modelu i nabídce přímo doložit. Zda se každá operace skutečně uloží, nebylo v původním projektu zkoušeno. Nespoléhat na jediný příznak `isReadOnly` jako na seznam povolených akcí. `ProjectStructurePage.ComponentAdapters.cs` 107 a `ProjectStructurePage.Access.cs` 22–70 kontrolují i způsob odeslání záměru. Zvlášť je třeba testovat již otevřený dialog, který po odvolání práva odešle dříve připravenou volbu.
