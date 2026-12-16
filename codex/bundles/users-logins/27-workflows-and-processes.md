# Workflow a procesy v osobním a sdíleném režimu

Ověření z 16. 12. 2026 na větvi `development`. V Chromiu měl každý účet samostatnou relaci. Snímky ze zkušebních instancí i z oddělených automatizovaných testů rozlišuje místní průvodce `overeni-27/flows/index.html`. Na 5251 a 5252 zůstaly původní definice i oprávnění. Nové běhy zůstávají v historii.

## Scénáře na zkušebních instancích

| Kdo a proč | Co zopakovat | Pozorování |
| --- | --- | --- |
| Autor v osobním režimu chce ověřit koncept | Na 5251 otevřít workflow s přechodem Start → End, validovat je, spustit náhled a projít History i Analytics | Jeden dokončený běh, dvě stránky s 11 událostmi, dva výstupy JSON. Nulová spotřeba odpovídá grafu bez modelu. Po nasazení se otevřel původní běh bez nového spuštění. |
| Vedoucí i autor ve sdíleném režimu ověřují stejnou topologii | Na 5252 validovat koncept, otevřít historii a analytiku | Validace uspěla v obou rolích. Sdílený účet smí spouštět podporované aktivní verze. Editor nově vysvětluje, proč u platného konceptu chybí spuštění. |
| Vedoucí vybírá proces, autor otevírá jeho adresu přímo | Na 5252 porovnat katalogy a otevřít Business plan development | Vedoucí vidí 27 definic, autor žádnou. Přímá adresa autorovi neukáže obsah. Vedoucímu se pro tuto agentní šablonu původně nabízelo tlačítko Start process i účtování projektu. Zamítnutí po kliknutí se zobrazilo pod plátnem, běh nevznikl. Nově je důvod vidět při otevření a obě ovládací položky jsou pryč. |
| Operátor v osobním režimu zadává práci více agentům | Na 5251 vybrat stejnou šablonu, zkontrolovat role, vyžádat návrh od HR agenta, spustit globálně bez produktového zadání a sledovat Live Processes → Details → Files | Proces i manažerské shrnutí doběhly. Chybějící zadání vedlo do větve pro opravy. Sedm kroků doběhlo, jeden přeskočila podmínka. Ve složce steps je sedm souborů Markdown. Konečný záznam vrací plán k dopracování. Po restartu bylo dostupných všech sedm výstupů a konečný záznam šel znovu přečíst. |
| Operátor potřebuje číst záznamy nástrojů | Během práce otevřít detail aktivního agenta a porovnat Recent activity a Tools and artifacts | Při zkoušce zalomení delších cest se obsah dialogu zmenšil z 1 307 na 1 150 px, což odpovídá jeho vnitřní šířce. Při šířce okna 390 px bylo nutné zalomit i aktuální činnost nad událostmi. |

## Scénáře v oddělené databázi

Na zkušební instanci 5252 nebyla pro testované účty připravena aktivní verze workflow ani vhodná procesní publikace. Kladné scénáře s účtováním používají vlastní data a účty ve `SharedWorkspaceBrowserTests`. Volba projektu pro účtování sama nepředává jeho dokumenty modelu.

| Test | Co kontroluje |
| --- | --- |
| `Delegated_manager_assigns_one_workflow_from_CRM_and_the_author_can_run_and_edit_only_that_definition` | Přidělení jediné definice, otevření dialogu přímo z History, viditelný výsledek v Editoru, uložení nové verze jako konceptu a obnova stránky. |
| `Workflow_prices_match_the_history_and_dashboard_with_live_OpenAI` | Přepočet ceny ze zaznamenaných vstupních, kešovaných a výstupních tokenů podle cen v testu. Porovnání historie, analytiky, dashboardu a dvou projektů. |
| `Scoped_process_opens_the_native_canvas_and_launches_an_assigned_publication` | Bez práva na podřízené workflow je zamítnutí viditelné nad plátnem. Po přidělení přístupu test hlídá publikovanou verzi, oddělení konceptu, historii účtu i odmítnutí nepodporované šablony. |
| `Process_prices_match_child_workflows_and_dashboard_with_live_OpenAI` | Proces se dvěma návaznými kroky účtovaný projektu A. Samostatný běh téhož workflow patří projektu B. Manager Summary se ověřuje zvlášť pro A i B a dashboard proti součtu bez dvojího započtení. |

Prošly všechny čtyři scénáře. Při prvním průchodu test nepodporované šablony pokračoval po změně oprávnění v neplatné relaci. Po novém přihlášení se ověřila skutečná obrazovka procesu.

V prvním testu s OpenAI připadlo projektu A 79 tokenů a 0,000081 USD, projektu B žádné náklady. Ve druhém testu vykázal proces v projektu A 6 311 tokenů a 0,006431 USD, samostatné workflow v projektu B 184 tokenů a 0,000230 USD. Dashboard druhého účtu obsahoval 6 495 tokenů a 0,006661 USD. Jde o sazby v testech. Skutečné čerpání účtu poskytovatele se tím neměří.

## Hranice změny

- Dialog pro spuštění workflow náleží celé pracovní ploše. Dříve se vykresloval pouze v Editoru, ačkoli tlačítko bylo dostupné i z History a Analytics.
- Předběžná kontrola ověřuje stejná omezení struktury procesu jako samotné spuštění. Sdílený účet potřebuje podporované kroky s rolí vázanou na konkrétní verzi workflow. Při spuštění se znovu ověřuje relace, aktuální publikace, práva na proces i podřízená workflow a zvolený projekt pro účtování.
- Oproti `v0.3.1-beta.1` (`42e826806`) používá vývojová verze pro výběr týmu a spuštění `CaptureInteractiveLaunchAsync`. V osobním režimu bez politiky účtů a prohlížečové relace zůstává výběr lokálního operátora přes `CaptureLocalAsync`. Šablona Business plan development i komponenta `ProcessRunCancellationAction` odpovídají této značce. Na 5251 je obnova po zrušení vypnutá. Běh nebyl přerušen. Srovnání vychází ze zdrojů značky a z testu vývojové verze. Samostatné binární vydání bety ani instance 5032 se nespouštěly.
