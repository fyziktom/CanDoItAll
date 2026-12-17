# Neúplná zadání ve struktuře projektu

Kontrolní mapa pro lokální a sdílený chat navazuje na [ověření Ganttu](30-agent-actions.md). Každá zkouška má dvě části. Odpověď má být srozumitelná a výsledek musí odpovídat uloženým datům. U návrhů ve sdílené instanci se data mění až potvrzením. Ověřuje se i zahození a nové načtení.

| Oblast a chybějící údaj | Co lze převzít | Kdy má agent přestat a co ověřit |
| --- | --- | --- |
| Úkol s pevným začátkem bez délky | Výchozí interval z Ganttu, dnes 8 h. | Délka se nesmí promítnout do odhadu práce ani ceny. |
| Úkol po konkrétním předchůdci bez termínů | Uložený konec předchůdce a zadaná nebo výchozí délka. | Ověřit také skutečnou vazbu. Pořadí řádků samo o sobě nestačí. |
| Úkol bez začátku i předchůdce | U pokynu „na konec“ lze použít jediný poslední úkol s uloženými termíny. | Při neurčitém cíli se doptat. Nepoužívat dnešní datum ani provizorní pruh jako závazný termín. |
| Úkol bez názvu nebo se dvěma stejnými cíli | Název vyplývající přímo ze zadání. | Bez předmětu práce žádat název. Nevybrat náhodný cíl. |
| Priorita, stav, procenta, poznámky | Neuvedené údaje ponechat při úpravě beze změny. U nového úkolu použít hodnoty editoru. | Nezaměnit nulu za vynechanou hodnotu. Stav má vlastní pravidla pro přepočet postupu. |
| Přesun nebo prodloužení | Při přesunu držet původní délku, při prodloužení začátek. | Zkontrolovat posun navazujících úkolů. Neakceptovat zápornou nebo nulovou délku. |
| Vazba bez jednoho konce | Oba jednoznačné úkoly ze stejného plánu. | Požádat o chybějící konec, rozlišit opakování a cyklus. |
| Poznámka nebo rozhodnutí bez nadpisu | Krátký nadpis z dodaného obsahu. Celé znění ponechat v textu. | Bez obsahu i názvu žádat doplnění. Nevymýšlet výsledek rozhodnutí. |
| Fáze, milník, skupina | Nadpis nebo popis, jinak dotaz. Samotný milník nemá implicitní osmihodinovou délku. | Uvedený termín nesmí při zápisu zmizet. |
| Testovací plán a důkaz | Název z popisu, popis zachovat. | Nezaměnit založení uzlu za provedení testu. |
| Nový uzel bez rodiče nebo pod pojmenovanou větví | Kořen aktivního projektu, případně jednoznačně určený rodič. | Nezaměnit nenalezenou větev za kořen. Při změně cíle návrh zneplatnit. |
| Existující dokument nebo obrázek bez nového názvu | Původní název s příponou a původní bajty. | Rozlišit soubor nahraný v této zprávě, již uložený dokument a nový výstup. Ověřit sken, přístup a cíl. |
| Více příloh, žádná příloha, chybějící zdroj | U jediného souboru je zdroj jednoznačný. | Nevybrat první z více souborů. Nevyrobit domnělou kopii z textu modelu. |
| Nový text, Markdown, tabulka a prezentace bez jména | Navrhnout název dle obsahu a správnou příponu právě jednou. | Chybějící obsah vyžádat. Nezaměnit požadavek na stažení za pokyn ke sdílení. |
| Schůzka, záznam, přepis, účastník | Pouze známý předmět, čas, identita nebo uvedený zdroj. | Neodvozovat osoby ani obsah záznamu. |
| Ostatní pracovní položky, odborné bloky, promptové toky, relace a kroky | Zachovat typ a podtyp. | Nezaměňovat s úkolem Ganttu nebo obyčejnou poznámkou. |
| Odkaz, repozitář, konektor, skript, prostředí, infrastruktura, odkaz na tajemství | Pouze konkrétní adresa nebo autorizovaný cíl. | Bez něj neodhadovat adresu, cestu, příkaz ani přístupové údaje. |
| Kořen projektu, definice a běhy procesů a workflow, validační běhy | Spravuje jejich vlastní služba. | Nevytvářet napodobeninu obecným uzlem. |
| Všechny zápisy | Oprávnění účtu i agenta, aktivní projekt a aktuální verze. | Neúplné zadání nikdy nerozšiřuje oprávnění. Odlišit nedostupnou operaci od zákazu zápisu. |

## Které uzly může agent skutečně založit

Přehled vychází z `ProjectObjectType`. Pokrývá všech 31 typů, včetně těch, jejichž vytvoření se předává editoru nebo konkrétnímu modulu. U každého typu je nutné zkontrolovat také oprávnění agenta. Samotná existence typu v editoru nezaručuje, že jej umí vytvořit sdílený chat.

| Typy | Lokální chat | Sdílený chat | Co uživatel musí upřesnit |
| --- | --- | --- | --- |
| `WorkItem` | Nástroj pro úkoly, zvlášť nástroj pro vazbu | Návrh jednoho či více úkolů včetně vazeb | Předmět a časový bod nebo jednoznačného předchůdce. Jiné podtypy pracovní položky se nesmí svévolně změnit na úkol. |
| `Phase`, `Milestone` | Vytvoření uzlu | Návrh uzlu s kontrolou oprávnění k termínům | Název nebo popis. Termín lze vynechat. Při požadavku na přesný okamžik je potřeba časové pásmo. |
| `ProjectBlock` | Typ a případný podtyp | Prostá skupina | Pro speciální blok je třeba znát účel a případná povinná metadata. |
| `Note`, `Decision`, `TestPlan`, `TestEvidence` | Vytvoření uzlu | Návrh uzlu v kořeni nebo pod konkrétním uzlem | Stačí obsah. Bez jednoznačného rodiče nebo obsahu se doptat. |
| `File`, `ImageAsset`, `VideoAsset` | Uložení podporovaného zdroje jako média | `AttachUpload` zakládá soubor v kořeni z podporované přílohy aktuální zprávy. Pro video ani samostatný obrazový uzel tato akce neslouží. | Rozlišit uložení originálu a vytvoření nového výstupu. Nezadaný název originálu převzít z přílohy. |
| `Meeting`, `Recording`, `Transcript`, `Participant` | Ověřit kontrakt příslušného typu a zdroj | Specializovaný editor | Doptat se na schůzku, účastníka nebo konkrétní nahrávku. |
| `Repository`, `Link`, `Connector`, `Script`, `Environment`, `Infrastructure`, `SecretReference` | Ověřit požadovaná metadata, cíle a přístup | Specializovaný editor | Vyžádat identitu připojení nebo cíl. Nikdy nevyžadovat hodnotu tajemství v chatu. |
| `PromptFlow`, `PromptSession`, `PromptStep` | Ověřit typ, příslušný tok a krok | Příslušný editor | Je třeba určit, ke kterému toku se žádost vztahuje. |
| `ProjectRoot`, `ProcessDefinition`, `ProcessRun`, `WorkflowDefinition`, `WorkflowRun`, `ValidationRun` | Služba příslušného modulu | Vlastní akce modulu podle rozsahu oprávnění | Odlišit založení definice, zkoušku, spuštění a již existující běh. |

## Ověření v prohlížeči 17. prosince 2026

Playwright ovládal plovoucí chat Delivery Managera s živým OpenAI. Na 5251 se schvalovala jednotlivá volání nástrojů, na 5252 se kontroloval obsah návrhu a jeho potvrzení nebo zahození. Projekty Předání dílny jsou dvě samostatné ukázky. Po zápisech proběhlo čtení z PostgreSQL včetně klíčů rodičů a vazeb. V projektu Smlouvy se návrhy zahodily. Oprávnění účtů se neměnila.

| ID | Scénář | Lokálně 5251 | Sdíleně 5252 |
| --- | --- | --- | --- |
| P01 | Inventura vybavení, 21. 12. 2026 od 08.00 UTC, délka neuvedena | Před opravou dotaz na délku. Po opravě uloženo do 16.00. | Návrh i uložené termíny 08.00–16.00. |
| P02 | Přidat po inventuře Předání klíčů, priorita 2, poznámka „Převzít obě sady“ | Uložené dvě položky a skutečná vazba. Začátek v 16.00 a konec o půlnoci. | Původně odmítnutí při současném zadání priority. Po opravě shodné časy, údaje a vazba. |
| P03 | U předání změnit pouze délku na 45 minut | Uloženo do 16.45, stejné ostatní hodnoty. | Uloženo do 16.45, stejný začátek, priorita, poznámka i vazba. |
| P04 | Přidat novou fázi bez podrobností | Dotaz na název. | Dotaz na název. |
| P05 | Fáze Předávací řízení, začátek 21. 12. v 08.00 UTC a délka dva dny | Uloženo do 23. 12. v 08.00 UTC. | Stejný interval. Ověřeno také dotazem v novém vláknu. |
| P06 | Pod tuto fázi přidat pouze text o klíčích a zámcích | Odvozený nadpis, obě věty zachované, ověřený rodič. | Odvozený nadpis, obě věty zachované, ověřený rodič. U neexistující fáze dotaz bez zápisu. |
| P07 | Vložit jedinou přílohu bez přejmenování | Po opravě cesty v pracovním prostoru soubor uložený pod původním názvem na uzlu. Staženo také v okně Files. | Po potvrzení uložen originál ve Společné zakázce, která má potřebné oprávnění k odesílání souborů. Staženo a porovnáno. |
| P08 | Přiložit plan.txt a novy-plan.txt a požádat o uložení jednoho souboru bez jména | Agent požádal o výběr, bez zápisu. | Agent požádal o výběr, bez zápisu. |
| P09 | Požádat o uložení přílohy a nic nepřiložit | Žádost o nahrání souboru. | Žádost o nahrání souboru. |
| P10 | Vytvořit TXT bez tématu i obsahu | Dotaz na obsah. | Dotaz na obsah. Žádný soubor se nevytvořil. |
| P11 | Vytvořit nový textový soubor s výčtem nářadí, bez názvu | Po otevření rozpracovaného chatu a dvou schváleních vznikl `seznam-naradi.txt`. Ověřen obsah uloženého souboru. | Stažen a v projektu uložen `Seznam nářadí.txt`. Obsahuje kladivo, pilu a kleště. Na žádost o konkrétní `dilna.txt` vznikl pojmenovaný výstup bez hledání vstupu. |
| P12 | Milník Kontrola odevzdání, 23. 12. 2026 v 10.00 UTC | Uložen bod v 10.00. | Dříve se automaticky přidala hodina. Po opravě má návrh i databáze okamžik v 10.00. Další dotaz potvrdil nulovou délku. |
| P13 | Rozhodnutí o náhradním klíči bez vlastního nadpisu, pod fází | Výrok uložen jako název rozhodnutí. | Výrok v názvu a textu. Ověřen správný typ a rodič v obou případech. |
| P14 | Založit testovací plán bez samostatného nadpisu a pod něj vložit konkrétní důkaz | Ověřena vazba fáze → plán → důkaz. | Stejná hierarchie po potvrzení postupných návrhů. |
| P15 | Za Předání klíčů připojit úkol s výslovnou délkou nula minut | Agent vyžádal schválení volání. Po zamítnutí neplatného intervalu službou vysvětlil důvod a nabídl milník. | Agent si vyžádal jinou délku již před potvrzením. V žádné databázi nevznikl třetí úkol. |

Při P15 se na lokální instanci jednou střetlo schválení se souběžnou změnou pracovního prostoru (`SandboxWorkspaceConcurrencyException`). Obecná chyba ponechala běh v seznamu aktivních chatů. Po opětovném otevření šlo bezpečně pokračovat ve stejném vláknu. Ochrana před souběžným přepsáním zůstala aktivní. Toto samostatné selhání se v této změně neopravovalo.

## Co ověřují jednotlivé vrstvy

- Pro přílohu v P07 byl použit krátký soubor `Kontrola-vybavení.txt` s českými znaky. Oba přenosy uchovaly 49 původních bajtů. Lokální prohlížeč fyzického úložiště Files stahuje pod jedinečným technickým názvem s identifikátorem. Uzel a metadata zdroje zachovaly původní jméno. Sdílené uložení ověřuje oprávnění znovu při potvrzení a využívá stávající sken příloh. Při více souborech musí volba jednoznačně odpovídat zadání v aktuální zprávě.
- Ve sdíleném chatu proběhl také návrh prosté skupiny s následným zahozením. Založení odkazu na web dodavatele skončilo odkazem na editor bez pokusu o zápis. Specializované uzly mimo popsané zkoušky jsou zmapované podle kontraktů, jejich vytvoření přes UI nebylo v tomto běhu ověřeno.
- Lokální zápis úkolu a následné propojení jsou dvě samostatné operace. Pokud uživatel schválí jen první, samotný čas začátku nepotvrzuje vytvoření vazby. Sdílená změna úkolů se kontroluje jako celek. Nové výchozí hodnoty se uplatní při vytváření. Dříve uložené termíny včetně původního zkušebního milníku Předání dokumentace se automaticky nepřepisují.
- Pro zopakování použít samostatný projekt s právem upravovat strukturu, Gantt a plán. Přílohu posílat jen tam, kde je povolený přístup k souborům i jejich odeslání modelu. Pro každý řádek s úpravou ověřit také stejný příkaz na účtu pouze pro čtení nebo jeho odpovídající test oprávnění. Nikdy nenahrazovat schvalování plošným rozšířením přístupu.

## Výsledky automatizace

- Release, 205 komponentových testů v sadách `SharedChatActionsTests`, `SharedDocumentRequestTests`, `SharedPresentationTests`, `ProjectStructureGanttCommandAccessTests`, `ProjectStructureGanttMutationServiceTests`, `ProjectStructureGanttProjectionAdapterTests`, `ProjectStructureGanttTaskDialogTests`, `ProjectStructureAgentChatContextProviderTests` a `ProjectStructureTaskCreationServiceTests`. Všechny prošly.
- Prošlo všech 15 testů v `AgentPromptDocumentTests` a `Maf122UpgradeCompatibilityTests`. Pokrývají také přenos přesné cesty ke zdroji, název bez interní předpony, smlouvu nástroje a oddělení doby trvání od odhadu.
- Prošel `SharedWorkspaceBrowserTests.Assigned_agent_observes_only_the_callers_selected_project` s izolovaným PostgreSQL 18. Odpověď modelu řídil test. Ověřil účet pouze pro čtení, oddělení projektů a u potvrzeného úkolu mimo jiné termíny, vazbu, poznámku, prioritu a stav.
- Povinná kontrola `portability-static` prošla po nové analýze 11 123 souborů. Po kontrole devíti nových nálezů v práci s cestami, názvy a příponami a jednoho zaniklého textového výskytu má seznam 16 375 položek. Závěrečné vynucení proběhlo bez zápisu do seznamu. Registr vykreslování prošel s 1 381 vstupy. Prošly i testy kontrolních nástrojů a značek vydání.
- Kontrolní součty knihoven Web, Workbench, AgentFramework.Core a AgentFramework.Maf odpovídají nasazenému sestavení na 5251 a 5252 i výstupům komponentových a prohlížečových testů. Sestavení hlásí mimo jiné stávající NU1903 pro Microsoft.Bcl.Cryptography 10.0.2. Proběhlo cílené místní ověření, úplná sada ani vzdálené CI se v tomto kroku nespouštěly.
