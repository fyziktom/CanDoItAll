# Souběžné chaty a práce s dokumenty v projektu

Ověřeno 16. 12. 2026 v sestavení Release na větvi `development`. Testovací instance 5251 a 5252 používají stejnou publikaci. Běžná instance na 5032 nebyla součástí nasazení. Nastavení přístupů, seznamy účtů a materiály zákazníka zůstaly mimo repozitář.

## Reprodukce a oprava

1. Z nabídky chatů otevřete agenta. Napište otázku, vyberte dalšího agenta a napište jinou otázku. Původně druhá volba zakryla první konverzaci změnou jediného aktivního okna. Shell nyní sleduje viditelnost každého okna zvlášť. Výběr účastníků zůstane otevřený. Změna zaměření nemění přiřazení konceptu ani jeho projektu.
2. Zmenšete a rozbalte druhé okno. Skryjte je s ponecháním rozpracovaného chatu a vraťte se k němu v Active. Další okna se otevřou v kaskádě. Přesuňte je za záhlaví. U všech tří se po obnovení oprávnění kontroluje původní text. Na menším displeji se mohou překrývat. Skrytí či minimalizace ukončí zachytávání zvuku v daném okně.
3. V projektu 5252 s dostupným PDF se zeptejte „Máme v projektu pdf. co v něm je?“ bez ručního připojení dokumentu. Původně dostal model názvy uzlů bez obsahu přílohy. Kromě chybějícího práva uživatele se na spravovanou přílohu aplikovala podmínka pro čtení celého úložiště.
4. Chat rozpoznává přímo uvedené formáty PDF, DOCX, XLSX a PPTX. Ze stránek projektových příloh vybere povolené kandidáty. U jednoho dokumentu nabídne potvrzení, u několika je potřeba vybrat soubor. Zrušení zachová dotaz bez volání modelu. Vzájemné porovnání lze zadat s projektovým dokumentem a samostatnou přílohou z počítače. Funkce neprovádí plošné prohledávání obsahu všech souborů.
5. Model dostává zvolený dokument i v dalších zprávách daného vlákna. Změna souboru po první odpovědi založí nové vlákno. Při opakování dotazu ve staré konverzaci bez přílohy bylo ověřeno nabídnutí PDF i návrat k otázce. Historie kontroluje identitu projektu, agenta, vazbu na soubor a otisk obsahu.
6. Projektový soubor ve správě aplikace může přijmout agent s právem číst soubory. Odkazy na externí úložiště nadále vyžadují příslušné oprávnění ke katalogu. Člen potřebuje Files i Send files to model a přístup ke konkrétní příloze. Ověření před přenosem zůstává oddělené od získání nabídky. Při inicializaci a jednotlivé průběžné kontrole se používá jedno čtení konfigurace agenta pro hlas, projekty a soubory. Mezi kontrolami se oprávnění pro další operace neukládají.
7. V Resources otevřete sešit. Prohlížeč dříve nedostal registrované zobrazovací komponenty. Po opravě byly na 5252 ověřeny hodnoty v pěti listech ze tří sešitů a shoda stažených bajtů. PPTX nabízí údaje o souboru a stažení.

## Sdílené příklady

Zůstaly zachovány původní uzly i původní soubory. Přibylo 16 úkolů, 15 závislostí a 9 souborů. Kontrolovala se struktura, harmonogram, kalendář, vazby, podklady a výhled. Vedoucímu bylo ve třech projektech na výslovnou žádost povoleno odeslání dokumentů modelu. Oprávnění autora a výjimky pro jednotlivé soubory zůstaly zachovány.

| Projekt | Uzly | Požadavky | Tokeny | Historie chatů v USD | Zbývající plán v USD |
| --- | ---: | ---: | ---: | ---: | ---: |
| Atlas | 11 | 4 | 6 259 | 0,0108879 | 1 107,00 |
| Boreal | 12 | 3 | 6 145 | 0,0086710 | 921,50 |
| Společná zakázka | 13 | 2 | 65 457 | 0,1369060 | 628,00 |
| Celkem | 36 | 9 | 77 861 | 0,1564649 | 2 656,50 |

Snímek stavu účtu vedoucího po třech živých požadavcích s PDF. Odpovědi na dvě testovací nabídky obsahovaly správné kódy i částky. Třetí odpověď popisovala původní dokument uživatele. Přírůstek podle aplikace byl 73 882 tokenů a 0,1499938 USD. Záznamy o spotřebě v databázi byly porovnány s kartami Manager Summary a kategorií Project chats na dashboardu za sedm dní. Následné zprávy výsledek změní. Jde o výpočet aplikace. Samostatná databáze automatických testů ani případná jiná spotřeba u poskytovatele v tomto součtu nejsou.

## Ověření

- Release build webu a tří testovacích projektů se standardními výstupy a `UseLocalCanDoItAllLibraries=true`. Shoda SHA-256 nasazené webové knihovny na 5251 i 5252 s publikací. Build hlásil NU1903 pro Microsoft.Extensions.Validation 10.0.14 v závislostech Components a dvě upozornění nullable v nezměněných komponentových testech.
- 28 jednotkových testů registru a koordinátoru. 31 komponentových testů oken a účastníků, 111 testů panelu a vlastnictví efektů, 9 testů prohlížeče souborů. Soubory se ověřovaly včetně skutečných hodnot v buňkách, dostupnosti stažení a typu dokumentu.
- Chromium na 5251 a 5252. Dva až tři souběžné chaty, minimalizace, skrytí s ponecháním konceptu, návrat přes Active a nezávislý přesun. Kontrola ze struktury i z Ganttu. Na 5252 také dvě konverzace téhož agenta, opětovné přihlášení a omezený účet. Čas otevření se měřil od kliknutí do zobrazení textového pole. Po změně čtení katalogu v jednom průchodu trvalo první otevření na 5252 asi čtyři sekundy, jiný průchod pod souběžnou zátěží trval až třináct sekund na okno. Výsledky nejsou garancí latence.
- Pět cílených scénářů Playwright. Osobní `AgentChatRefreshBrowserTests` s kontrolovaným poskytovatelem ověřil při dvou obnoveních stránky jediný požadavek a původní běh. V `SharedWorkspaceBrowserTests` se ověřila změna přístupu přes Workforce, dvě oddělené historie běžného chatu s OpenAI a obě varianty `Assigned_agent_observes_only_the_callers_selected_project`.
- V živém scénáři se přečetl identifikátor z PDF a částka ze sešitu, zkontroloval se rozdíl 53 EUR a po uložení se znovu načetly vytvořené XLSX a PPTX. Ve scénáři s hlasem se v Chromiu použil syntetický vstup. Ověřil se přepis, hlasová odpověď, ukončení stopy mikrofonu při minimalizaci, zachování konceptu a návrat k historii po obnovení stránky. Fyzický mikrofon ani sluchátka uživatele nebyly součástí testu.
- Statická kontrola podle [Testing](../../../docs/testing.md#portability-static-gate) včetně 17 testů ověřovacích nástrojů, 1 378 vstupů registru vykreslování a závěrečného prosazení pravidel bez zápisu baseline. Obě nové položky `case-policy` porovnávají příponu a název uvedený v dotazu pomocí ordinal ignore-case. Neurčují identitu objektu, cestu k úložišti ani dokument, který bude odeslán bez potvrzení.
- Jde o cílené testy, bez úplného běhu CI a bez měření na fyzických zařízeních. Nebyl změněn HTTP kontrakt, OpenAPI ani schéma databáze. Změněné kontrakty oken jsou uvnitř aplikace.

Snímky a scénáře k opakování jsou v místním průvodci `overeni-26/index.html` u obou zkušebních instancí. Při opakování v prohlížeči použijte pro každou roli vlastní relaci. Při změnách prostředí nikdy nevkládejte soukromé přihlašovací údaje, tokeny ani obsah projektových dokumentů do tohoto záznamu.
