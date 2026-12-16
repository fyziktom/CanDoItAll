# Projektové dokumenty v plovoucím chatu

Ověření na vývojové větvi navazuje na [plán a soubory](27-agent-project-chats.md) a [workflow a procesy](27-workflows-and-processes.md). Pracovní instance jsou určeny k ručnímu opakování. Kopie podkladů, snímky obrazovky a výstupy zůstávají mimo repozitář.

## Chování sdílené instance

- **Automatic** vybere jednoznačně pojmenované soubory nebo jedinou dostupnou shodu pro daný formát. Maximem jsou čtyři projektové dokumenty v jedné zprávě včetně dokumentu navázaného na vlákno. Má-li více typů různé kandidáty, je potřeba otázku zpřesnit. Při ručně připnutém dokumentu aplikace ověřuje změnu výběru. Volba **No attachment** vypne automatický výběr. Přílohy z počítače platí pouze pro jednu zprávu.
- Při pokračování se znovu čte hlavní soubor a poslední sada dalších podkladů. Zmínění nové sady dalších souborů nahradí předchozí výběr. Před použitím historie se kontroluje verze i přístup ke všem dříve použitým souborům. Velký katalog opakovaně zvýší počet účtovaných tokenů.
- Chat rozlišuje požadovaný výstup a vstupní přílohy. Pro PPTX, XLSX, MD a TXT sestavuje nový soubor ověřený vykreslovač. Excel ukládá hodnoty, zachová počáteční nuly kódů a nespouští text připomínající vzorec. Původní soubory se nepřepisují.
- Přímá závěrečná výzva ke sdílení v aktuálním projektu předvolí zaškrtávací políčko. Pole je viditelné ještě před odesláním a uživatel smí volbu zrušit. Nejednoznačné zadání, otázka, citace a vložení z galerie ponechají sdílení vypnuté. Bez oprávnění k zápisu je k dispozici pouze stažení. Před přidáním proběhne opětovná kontrola konverzace, projektu, oprávnění a skenování obsahu.
- Plovoucí okna sdílejí panel konverzace. Sdílený účet používá povolené projektové operace v rozsahu aktuálního účtu, agenta a projektu. Osobní běhy MAF si uchovávají vlastní nástroje a schvalování. Změna nezpřístupňuje souborový systém hostitele, spouštění programů ani nástroje jiného účtu. Nemění veřejné HTTP rozhraní ani schéma databáze.

## Scénáře

| Uživatel a postup | Očekávaný výsledek |
| --- | --- |
| Vedoucí otevře ve Společné zakázce Delivery Managera, zeptá se na obsah PDF a poté zadá „Udělej z toho PPTX prezentaci a přidej ji jako asset do projektu.“ | PDF se použije bez potvrzení. Je vidět postup, výsledný soubor je ke stažení a po skenu i ve struktuře projektu. |
| V novém vlákně zadá „Porovnej spolecna-plan.xlsx a spolecna-kontrola.md s Ganttem. Vytvoř XLSX a přidej ho do projektu.“ | V první zprávě jsou uvedeny oba vstupy. Po novém přihlášení jsou bajty projektové kopie shodné se staženým sešitem. |
| Po otázce na harmonogram nechá porovnat dva soubory, vytvoří MD, vypne sdílení a dále se zeptá na stejné podklady ve formátu TXT. | Oba podklady se předají při pokračování. Soukromé dokumenty jsou dostupné z chatu a v projektu se neobjeví. |
| Uživatel vidí soubor, ke kterému agent nemá oprávnění. | Aplikace vysvětlí omezení před odesláním. Bez výslovné volby nepředá modelu ani část požadavku. |
| Vedoucí otevře prezentaci ze seznamu souborů. Osobní uživatel ji otevře dvojklikem z plátna. | Stránkování, text, tabulky, hodnoty sloupcových grafů, podporované vložené obrázky a poznámky fungují v náhledu pouze pro čtení. Náhled používá zjednodušené rozložení. Věrnou sazbu lze zkontrolovat v PowerPointu. |
| Porovnání s vydáním v0.3.1-beta.1 | Na izolované databázi vydané verze i na 5251 otevřít Gantt, katalog, Delivery Managera a šablonu z Prompt Gallery. Výběr agentů má zůstat otevřený. Vydaná verze slouží jako kontrola ovládání bez placené inference. |
| Správce spustí dvě navazující workflow v procesu nad prvním projektem a samostatné workflow nad druhým. | Přehledy projektů ukazují vlastní náklady. Dashboard odpovídá jejich součtu, aniž by přičetl vnořené běhy podruhé. |
| Vedoucí po uložení souboru „Seamark výběr zařízení.pptx“ otevře Soubory v nové relaci. | Název s diakritikou zůstane viditelný. Obsah stažený z projektu se shoduje s uloženou přílohou. Úložiště smí zapsat znaky názvu pomocí kódování URI, vazba na skutečný klíč a prostor daného projektu musí souhlasit. |
| Vedoucí po vytvoření XLSX hned pokračuje další zprávou. | Během práce je vstup jen ke čtení. Po dokončení lze navázat, aniž by se zadání ztratilo během ukládání. |

## Kontrola oddělených nákladů

V průchodu se skutečnou inferencí z 16. prosince 2026 ukázal Manager Summary projektu Atlas za proces včetně vnořených workflow 6 348 tokenů a 0,006440 USD. V Borealu byl přehled procesů prázdný. Samostatné workflow v Borealu mělo 184 tokenů a 0,000230 USD. Dashboard stejného testovacího účtu vykázal 6 532 tokenů a 0,006670 USD. Částky vycházejí z testovacího ceníku. Opakování může vrátit jiné počty tokenů. Test kontroluje účtování podle jednotlivých pozorování, nikoli předem zadanou cenu.

## Regresní zkoušky

- `PresentationDocumentTests` kontroluje Open XML, obrázky, zdroj dat grafu, editovatelná pole, poznámky, pořadí a meze dokumentu.
- `SharedDocumentRequestTests` a `SharedPresentationTests` ověřují rozpoznání výstupu, volbu vstupů, záporné pokyny, oddělení hodnot od vzorců a obnovení zdrojových dat starší prezentace.
- `Assigned_agent_observes_only_the_callers_selected_project` kontroluje plovoucí okna, zamítnutí přístupu, průběh a oddělení uživatelských účtů. Varianta `_with_live_OpenAI` navíc kontroluje obsah staženého souboru, skenované bajty, historii, listování, další podklad v již otevřeném vlákně a následnou otázku.
- Pro práci s databází a spouštění sad platí [testovací postup](../../../docs/testing.md). Živá varianta používá vlastní databázový pronájem, testovací ceník, přepínač `CANDOITALL_TESTS_SHARED_LIVE_MODEL=1` a kredit nakonfigurovaného poskytovatele.
