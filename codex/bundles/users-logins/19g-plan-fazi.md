# 19g. Plán sjednocení po fázích

Platí po přijetí [architektury 19](19-architektura.md). **Stav 15. 12. 2026.** Ruční ověření je připravené pro vybrané postupy z fází 0 až 8. Závěrečná přejímka a odstranění všech souběžných cest ve fázi 9 zůstávají otevřené. [První změny a rozsah ověření](20-aktivace-a-testy.md). Na ně navazuje [průběžná přejímka 21](21-sjednoceni-a-prijimka.md) s [evidencí pro 39 tras](21-trasy.csv). Fáze jsou závislosti a podmínky převzetí, nikoli odhad termínů. Jde o vývoj mimo main, bez publikace, bez nasazení do uživatelských profilů. Žádná fáze nevytváří automatický souhlas s vydáním.

## Pořadí a odpovědnost

Nejdříve uzamknout očekávané chování a obnovitelnost osobní instalace (0–1). Pak ukotvit původ volání a životnost (2). Ověřit návrh na třech rozdílných pracovních postupech (3). Teprve potom převádět celé postupy modulů (4–8) a zrušit poslední paralelní řízení (9). Každé číslo lze rozdělit po samostatně ověřitelných operacích. Netvořit velkou změnu, která vymění všechny stránky najednou.

- Závislosti tvoří řetězec **0 → 1 → 2 → 3**. Po něm se mohou souběžně navrhovat projekty (4), agenti (5), automatizace (6) a nezávislé správní operace (8). U editací stejných vlastníků a sestavení sdílejících výstupy postupovat postupně.
- Výběr zdrojů a nástroje v 5 potřebují 4. Vložené prompty, výběry agentů a projektů v 6 potřebují příslušné operace z 3–5. Běhy a Scheduler v 7 potřebují 4–6. Před dokončením 8 potvrdit také vazby do 4–7. K uzavření 9 je třeba dokončit všechny předešlé fáze.
- Čísla fází v [matici 39 tras](19i-trasy-a-scenare.csv) označují věcnou práci. Kontroly startu, negativní případy a závěrečné srovnání se vztahují na všechny. Před odpojením starého vlastníka platí [podmínky pro konkrétní soubory](19e-hranice-a-vyrazeni.md).

## 0. Připravit referenci a rozhodnout o významech

**Vstup.** Zaznamenat přesnou betu, vývojovou revizi včetně místních rozdílů, verze závislostí a inventář dostupných konfigurací. Rozpracované změny uchovat. Zkoušky se sdílenými daty oddělit od osobního pracovního profilu.

1. Pro každý postup z 19a–d, 18a a 19i vyplnit vlastníka stránky, původního vlastníka operace, varianty vstupu, konkrétní data a výsledek, načítané závislosti, volané účinky, zdůvodnění omezení, úklid a časy. U komponent projít i dynamické hostitele, modeless okna, menu, zkratky, historii prohlížeče a přímé volání služby. [19h](19h-komponenty.csv) je výchozí seznam pro dohledání vazeb.
2. Na stejných syntetických datech reprodukovat osobní betu i současný osobní vývoj. Oddělit závadu už přítomnou v betě, neplatný vstup, úmyslné rozšíření a regresi. Pro nové funkce bez předlohy stanovit samostatnou očekávanou hodnotu. Zachovat například vyhledávání v historii již z katalogu.
3. Stanovit konkrétní rozhodnutí z 19 o přístupu správce k obsahu, přenosu souboru do modelu, změně obsahu, rozsahu delegace, zprávách a plánech. Popsat účinek na historická data. Dokud význam není dohodnut, nerozšiřovat dané oprávnění. Pokračovat s nezávislými částmi.

**Výstup.** Opakovatelné datové sady, původní pozitivní výsledky a negativní kontroly, přehled odchylek, A/A podle [19f](19f-lokalni-rezim-a-vykon.md). Při chybě reference neurčovat výsledek podle toho, co momentálně vrátí development.

## 1. Ochrana dat a osobní cesty

**Zásah.** Nejdřív na kopiích ověřit samostatný server, nainstalovaný produkt a offline příkaz včetně chybně zvoleného režimu a profilu. Prověřit šest migrací po betě podle [18c](18c-rozhodnuti-a-overeni.md), externí soubory, vazbu úložiště, identitu datasetu, konverzace bez vlastníka a starší granty. Sjednotit vyhodnocení konfigurace. Oddělit kontrolu existujícího stavu od registrace či změny schématu, odmítnout konflikt před vedlejším účinkem.

**Výstup.** Ověřitelná obnova staré kopie včetně úložišť, úspěšný povolený přechod na kopii, nesprávný vstup nic nezmění. Srovnat první a další start, první navigaci a původní horké cesty s betou. Nikdy nesměrovat betu na novější pracovní databázi jako zkratku k návratu. Nová migrace pouze při prokázané potřebě, vždy navazující na historii.

## 2. Základ společného volání

**Zásah.** Ve webu oddělit ověření účtu a oprávnění vstupu na stránku od volby vlastníka modulu. V existujících službách výslovně rozlišit osobní volání, účet, API a odloženou práci. Prověřit `IEditingUiAccess` a platnost kontextu v každém typu editace. Upravovat původní aplikační smlouvy jednotlivě. V této fázi hromadně neměnit cíle tras.

- Před prvním přesměrováním na původní plochu dohledat všechny vstupy do lokální autority, opravné zápisy při čtení, neomezené dotazy a přístup přes globální události. Tam, kde stará cesta již může přiřadit chybný původ, řešit to před rozšířením funkcí. Chybný vstup odmítnout u účinku.
- Připravit společný postup pro parametry a život otevření v existující obálce, oddělit uživatelské uložení od profilu a vymezit vlastníka událostí. Nepřidat nové univerzální úložiště všech konceptů.

**Výstup.** Dvě okna, dva projekty, dva účty na stejném profilu, přihlášení jiné osoby, opětovné spojení a záměna profilu. Žádný starý výsledek, cizí titulky ani náhradní místní operátor. Ověřit i chybové trasy a přímé HTTP vstupy. Lokální volání nepřidá dotazy na účty. Nový druh editoru bez pravidla musí mít zachytitelnou chybu v testu.

## 3. Tři nezávislé zkoušky návrhu před širším převodem

| Zkouška | Nejmenší úplný postup | Co rozhoduje o pokračování |
|---|---|---|
| A. Omezené čtení a cache | Dashboard → poslední dostupný projekt → návrat, obnova počtů po odvolání při otevřeném okně. Využít Home a původní karty. | Žádné globální načtení skryté za filtrem. Filtrovaný součet i pořadí, ochrana druhého účtu a zachovaná rychlá cesta osobní cache. |
| B. Zápis s více vstupy | Workforce → oprávnění účtu → tým nebo tag agentů. Totéž ze správy účtů. Přidat při jediném výsledku i při více stranách, mezitím změnit členství, poté vyvolat chybu následného čtení. | Explicitní operace, stejné rozhodnutí a potvrzení z obou vstupů. Uložené granty nezmění skryté položky ani samotný tým. Nepovolený příjemce nedostane změnu. |
| C. Editor a vnořený výběr | Prompt Gallery po reloadu → otevření položky → editace → ověření v původním výběru workflow. Vklad potvrdit po změně verze a po změně oprávnění. | První vstup bez ručního Retry. Stejný výběr, typ výsledku, správné cílové pole, konflikt a zachování novějšího textu při zpoždění. Žádné předání celé neveřejné knihovny. |

**Rozhodovací bod.** Všechny tři postupy musí projít od UI až k výsledku na serveru i v osobní referenci tam, kde existuje. Pokud návrh vyžaduje další vlastníka formuláře, neomezený přístup nebo nový dotaz pro každou buňku, vrátit se k příslušné smlouvě ve fázi 2. Nešířit vzor do dalších modulů. Jediný úspěšný editor ještě není důvod přepnout celý modul.

## 4. Projekty, struktura a zdroje ve třech převodech

1. **Portfolio a vytváření.** ProjectsPage, karty, strom, průvodce, výběr z CRM, založení i převod příležitosti. Ověřit životnost, vazbu zakladatele a oddělený výsledek startovních objektů. Dokončit také přístup z `/team/projects` a výjimky k přílohám. Ověřit návrat na existující projekt po selhání načtení.
2. **Plátno a plánování.** Ponechat skutečný původ uzlů. Jedna sada pravidel příkazů pro pravé tlačítko, klávesnici, výběr, lištu i služby. Projít všechny typy z [18e](18e-uzly.csv) a [18f](18f-prikazy.csv), skutečný systémový výstup i běžný objekt. Testovat skryté hrany, přesuny, kalendář, Gantt, aktualizace a Manager Summary se zápisem i bez něj. Ověřit volbu stejného cíle ze všech způsobů otevření.
3. **Soubory.** Jediný FileInteraction pro projekt, Resources i přímý odkaz. Projít platný text, obrázek, PDF, DOCX, XLSX, neplatnou vazbu, změnu bajtů, nepodporovaný formát, omezení velikosti, stažení a uložení po změně verze. Testovat skutečné asociace osobního Windows zvlášť od prohlížeče.

**Výstup.** Výsledek po znovuotevření a původní rozložení, typy uzlů a paleta. Pro stejný objekt a stejnou operaci požadovat shodu konkrétních příkazů a účinku, ne pevný počet položek. Odpojit druhé portfolio a zdroje až po převzetí posledního vstupu a pravidel čtení.

## 5. Agenti, konverzace a skutečný účinek

**Pořadí.** Výběr a tým → kompletní technický editor a vložená nastavení → Simple Chats → agentní okna a nástroje. Zachovat stávající registr oken a vlastníky chatu. Převést kontrolu čtených dat, hlasu, připojení, souhlasu, vykonavatele a historie podle [19a](19a-agenti-a-konverzace.md). Dokončit vazby z CRM, menu, Ganttu a projektu. Ověřit i přímý vstup uživatele s právem jen na Simple Chats.

**Výstup.** Dvojklik editora, explicitní chat a výběr z původního menu mají svůj správný cíl. Uložený tým má i nadále skryté členy. Odvolání během streamu a během čekání na nástroj zabrání dalšímu nepovolenému výstupu. Syntetický soubor s unikátním obsahem přidat v projektu, přečíst i ze zdrojů a ověřit skutečné použití nástroje, identity a revize v autorizovaném chatu. Zopakovat s odvoláním a změnou obsahu. Modelu nesmí přijít zakázaná data. Nejprve řízený poskytovatel se skutečnou orchestrací, případnou živou kontrolu s povolenými náklady oddělit od měření. Při srovnání nikdy zdvojit placenou operaci. Samostatného asistenta odstranit až po převodu manažera běhu v 7.

## 6. Editory obou automatizací

**Pořadí.** Přesná adresa publikace, návrhu či kopie → původní správce dokumentu → výběry a dialogy → změny, ověřování, náhled, uložení, publikace a opětovné načtení. Nejdříve workflow a vložená komponenta, pak proces v globálním i projektovém kontextu. Zachovat povolené funkce šablon, importu a exportu. Převzít pravidla čtečky i více verzí. Přesné vstupy a rozdíly v [19b](19b-automatizace.md).

**Výstup.** Dva projekty s různými verzemi téže definice a souběžný autor. Ověřit graf včetně vazby na prompty, reference na chráněnou hodnotu bez vyzrazení, nastavení vykonavatele, role, kroky a podproces. V úzkém okně 440 px otevřít Executor až po JSON, ověřit všechny řady záložek, myš, klávesnici a návrat fokusu. U procesu i workflow zvlášť ověřit změnu velikosti a přesuny během zpožděného uložení. Převod editoru nezakládá oprávnění jej spustit. Neodpojovat obsluhu již dostupného běhu před fází 7.

## 7. Spouštění, historie a provoz

1. Začít společnou přípravou a kontrolou přijetí. Prověřit `CaptureLocalAsync`, `ProcessLaunchAuthority` a uložené otisky. Nový formát musí rozlišit účet i projekty, plán a povolené účinky. Zachovat čitelnost schválených starších pokusů bez připsání nových oprávnění.
2. Nejprve ověřit ruční spuštění s reálnými vstupy a přesnou verzí. Pak dítě, podproces, nástroje, artefakty, čekání, obnovení a zrušení. Odmítnutí nepovolí práci jiným vykonavatelem. Pro plán doložit pověření a chování při změně publikace, po odhlášení, odvolání a restartu.
3. Vrátit dostupnou historii na základní katalogy i do kontextu projektu. Propojit podrobnosti, náklady, vyhledávání, Live a manažera se stejnou množinou přístupných běhů. U neúplného indexu sdělit rozsah i oprávněnou cestu nápravy. Nezaměnit chybějící důkaz za nulovou cenu.

**Výstup.** Jedno podání má jediný dohledatelný běh, včetně opakování po ztrátě odpovědi. Správný aktér i v potomcích a po restartu. Stejná definice z katalogu, projektu, plánovače i oprávněného nástroje má očekávanou verzi a omezení. Po důkazu pro všechny vstupy odstranit paralelní katalog, historii a omezené spouštění.

## 8. Dokončení CRM a ostatních ploch

- **CRM/HR.** Všech sedm ploch jednotlivě podle [19c](19c-crm-galerie-a-sprava.md). Dokončit i archiv, sloučení, konverzi kandidáta, pohovory, kapacity, dovednosti, odpovědné osoby, navázání agentů a pracovních úkolů. Ověřit zápis i obnovu všech propojených částí.
- **Collaboration.** Stanovit příjemce historických vláken, autorství lidí i automatů a stav přečtení. Ověřit počet, odpověď a odkaz na cíl dvěma uživateli. Zachovat původní místní význam starých dat.
- **Test Lab.** Čtení plánu, případy, důkazy, spuštění, porovnání a potvrzení po chybě. Zvlášť ověřit omezení projektů a osob z CRM.
- **Settings, Plugins, Memory.** Rozdělit čtení před zpřístupněním sekce. Ověřit místní zařízení, oprávněný vzdálený provoz, vlastníka připojení a povolený návrat OAuth na kontrolovaném poskytovateli. Oddělit správu paměti od dotazů a ovládání úlohy.
- **Přenosy a správa.** Převzít záměrně odlišné vstupy obou režimů, potvrdit vypnutý přenos, příjem a kontrolu balíčku, úklid po přerušení, účet s externím přihlášením i obnovu hesla. Použít izolovaná data.

**Výstup.** Každý řádek 19i má konkrétního vlastníka a doloženou povolenou i omezenou cestu. Dosud neověřené schopnosti se neoznačí za rovnocenné. Zjištěný nesoulad se řeší u příslušné operace, bez druhé stránky.

## 9. Závěrečné odstranění souběžných cest a kontrola celku

Zrušit poslední volbu pracovní stránky podle účtu, zbylé měnitelné kontexty, překryté registrace, nepoužívané překlady, parametry, CSS a časovače. Znovu zkontrolovat každý řádek [19e](19e-hranice-a-vyrazeni.md). Zachovat přihlášení, kontrolu vstupu, skutečné funkce přenosů, dostupnost zařízení a zákaz neklasifikovaných úkonů. Projít Dashboard po převodu všech zdrojů včetně aktualizací, součtů, cizích názvů a osobní cache.

**Výstup.** Kontrolovatelná revize s úplným seznamem splněných, zamítnutých a dosud neověřených scénářů. U každého přípustného rozdílu uvést konkrétní pravidlo nebo schopnost hostitele. Chybějící důkaz, nevysvětlená ztráta funkce nebo zpomalení nedovoluje označit převod za dokončený. Bez publikace a bez sloučení do main.

## Přejímka každého převodu a návrat při neúspěchu

| Skupina | Budoucí ověření |
|---|---|
| Aktoři | Osobní beta, osobní kandidát, Shared správce, vedoucí se všemi relevantními právy bez plošné správy, autor s dílčími právy, čtenář, uživatel bez přístupu a účet po odvolání. Pro příslušné operace také autentizovaný klient API a odložená práce. Uložit skutečná oprávnění dané varianty, ne jen název předvolby. |
| Cesty | Menu, přímý odkaz, záložka, vložená volba, dialog, pravé tlačítko, klávesnice a příkaz služby, kde jsou relevantní. Zvolit tentýž objekt a verzi. Měnit jednu podmínku, například jediný příznak, skupinu, verzi či schopnost zařízení. Ověřit i dvě okna a dva souběžné účty. |
| Trvanlivost | Otevřít → zadat změnu → odeslat → změnit další pole během čekání → potvrdit → znovu otevřít. Dále konflikt, přerušení před přijetím a po něm, odvolání před dalším účinkem, obnovení a přechod na jiný účet. Zkontrolovat data, počet zápisů, vedlejších účinků a externích volání. |
| Testy a sestavení | Se změnou zdrojů načíst aktuální [Testing](../../../docs/testing.md) a [CI](../../../.github/workflows/ci.yml). Sestavit dotčené projekty a testovací řešení ve standardní konfiguraci Release, postupně při společných výstupech. Spustit odpovídající Unit, Components a Integration, ověřit počet a jména vybraných testů přes `--list-tests`. Použít skutečný PostgreSQL pro souběh, samostatný Playwright pro gesta, fokus a rozměry, odpovídající oddělené testy běhu a Windows pro zařízení. Potom Stable s filtrem z Testing. Zkontrolovat také povinné ověření `portability-static` včetně registru vykreslování nad výslednými zdroji, uzavřít nová i zastaralá zjištění a naposledy vynutit bez `--write-baseline`. |
| Výkon | U změněného postupu po každém převodu srovnat osobní variantu s betou podle [19f](19f-lokalni-rezim-a-vykon.md). Při uzavření měřit celou matici. Mimo podmínky A/B evidovat samostatně škálování Shared. |
| Záznam | Uvést revizi, otisk prostředí a dat, aktéra bez tajemství, cíl, vstup, příkaz, očekávaný a skutečný výsledek, rozsah zobrazených dat, provedené účinky, následný stav, měření a omezení důkazu. U výjimky uvést důvod a vlastníka. |

**Když převod selže.** Zastavit schválení dotčeného postupu. Vrátit nejmenší oddělitelnou změnu propojení v pracovním vývoji. Neobnovovat cestu, která přisuzuje účtu místní autoritu nebo vrací nepřípustná data. Chráněný účinek při nedoložené bezpečnosti ponechat zavřený a evidovat jako nevyřešený. Při změně uloženého stavu použít ověřenou obnovu celé izolované kopie nebo dopřednou opravu podle povahy změny. Samotný návrat kódu neobnoví databázi, uložené soubory ani již vykonaný externí účinek. V průběhu testů nevést dva zápisy současně a dlouhodobě neudržovat dvě různé implementace za volbou režimu.
