# Zpráva o provedení

## Status

- Status: `In progress`
- Zadání implementace celého plánu navazuje na čistou revizi `12d786fc4a2f9660f836183db6073219dbc2f18d`. SDK 11.0.101, Release, Components 612a0d33 a FileTools fd03a1d8 souhlasí s CI. Místní IPFS 3b5a8b6b je odlišné od připnuté revize 99a06ed7. Výsledek místního sestavení proto popisuje místní závislosti.
- Běh použil dočasný adresář `.artifacts/inference-12d786fc4` a izolovaný kontejner `cda-inference-tests-12d786fc4` s popiskem `owner=inference-12d786fc4`. Výchozí inventář nezahrnoval žádný z těchto prostředků. Běžná instance, její data, ostatní kontejnery a instalace MCP zůstaly zachovány.

- Izolovaný server PostgreSQL 18.6 běžel od `2026-12-22T22:31:08Z` v kontejneru `199a67a62a8a3b0c620be9c1a14358d15480ba29103f677b9b656666341bf570` na lokálním portu 59495, s daty v tmpfs. Integrační testy zakládají vlastní databáze. Zkouška přechodu a obnovy v témže kontejneru použila pouze `inference_upgrade` a `inference_restore` a dočasný archiv `/tmp/inference_upgrade.dump`.

## Výsledek po opravách

| Oblast | Prošlo | Rozsah |
|---|---:|---|
| Unit | 1 387 | unit12, včetně řízeného příjmu, front, testů L02, L09, autorizačních kontrol a modelu |
| Komponenty | 155 | comp12, zejména Workbench, Galerie, nástroje a hlas |
| Prohlížeč | 7 | pw12, včetně životnosti hlasu v obou prostředích |
| Integrace | 336 | j1–j5, j7 a j8, včetně 5 scénářů s místním modelem Ollama |
| JavaScript | 9 | Záznam, fronta přehrávání a uvolnění audia v Node |

V těchto výběrech uspělo 1 885 případů .NET a 9 případů Node. Ze čtyř podmíněných přeskočení v j1 a j3 byly tři později ověřeny s Ollamou. Externí placený test OpenAI spuštěn nebyl. Výsledek neznamená úplný průchod CI na jediné revizi.

V dalších 554 integračních případech i7b na dřívějším sestavení prošlo 522 a selhalo 32. Všech 32 patřilo k WorkflowFileProviderDisclosureIntegrationTests. Testovací host bez webu nespouštěl obnovu oprávnění politiky. V j4 prošlo všech 32 po opravě, včetně obnovy po restartu. V j6 prošlo 38/39. Po rozšíření kontroly úplného modelu na 208 typů, 21 typů Prompts a 11 mapování Simple Chatu prošly všechny případy z j6 v j7 a j8 včetně vazeb a názvů tabulek. Neúspěšné pokusy se nezapočítávají do uvedených součtů.

## Výchozí měření před opravou

Referenční sada na původní produkci prošla 37/37 Unit a 6/6 Integration v Release. V každé ze čtyř sérií po 1 000 vstupech proběhlo 1 000 dotazů. P95 v ms postupně 32,792 při prvním vypnutí, 17,151 při jiném kanálu, 16,700 pro jiného agenta, 13,187 po zveřejněném vypnutí. Jde o místní běh se souběžným překladem. Rozhodujícím měřítkem je počet příkazů. V řízených vlnách prošlo k detekci vždy 8 žádostí z 10 a ze 100, ostatní dostaly Capacity. A a C prošly před B ve všech třech HTTP variantách. Skutečný ovladač s testovacím HTTP handlerem provedl pro tři požadavky tři sondy schopností a tři oddělené výpočty. Jediný přenos A+C je prokázaný jen pro vícevstupový testovací protokol.

Negativní sada před opravou selhala ve 22/26 případech životnosti přenosu a streamu, 5/6 případů životnosti profilů a 1/12 případů nástroje agenta. Reprodukována pozdní chyba A u nového pokusu stejné korelace, ztráta autorizace při opakování a připsání nejistého účinku odmítnutí před odesláním.

## Tři bilance předání

| Otázka | Pozorování | Meze závěru |
|---|---|---|
| Práce a kapacita | Při záměrně zadrženém detektoru prošlo v j1 z vln 10, 100 a 1 000 vždy 10, 64 a 64 k detekci. Zbývajících 0, 36 a 936 dostalo explicitní odpověď o kapacitě. Po uvolnění doběhly všechny přijaté. V L02 v unit12 z celkem 111 000 příchodů k jednomu obsazenému cíli vstoupilo a odešlo 2 616, dalších 108 384 bylo odmítnuto, maximum 16 včetně čekajících. Z 1 000 identit L09 odešlo 800 fyzických požadavků, 200 položek bylo zrušeno před odesláním. | Uměle zadržovaný zdroj, maximální zpoždění generátoru až 125,94 ms. Tento pokus není důkazem udržitelné rychlosti ani přesnosti rozestupů 100 ms. Odmítnutí nejsou úspěšné inference. |
| Cena | A07 přes HTTP a L10 se dvěma samostatnými koordinátory v jednom procesu nad PostgreSQL. V každém běhu 1 000 inspekcí, 100 zákazů, 900 cílů. Při 0,001 USD za inspekci a 0,01 USD za cíl vzniklo 1 900 jedinečných přenosů a 10 USD. Při zpoždění 200 výsledků bylo vidět 8 USD a 200 neoceněných operací. Po dodání všech a 50 duplicitách stále 10 USD. Opětovný výpočet součtu trval v daném běhu 1,75 a 5,43 ms. | Vložený ovladač, syntetické ceny, pozastavený výběr záznamů v paměti. Čas udává sestavení přehledu, ne dobu obnovení DB. Souběžné opakování potvrzení bylo ověřeno samostatně v PostgreSQL i paměti. Soutěž o poslední rezervaci je ověřená u rozpočtu procesů, nikoli napříč všemi účty služby. |
| Obsah a účinky | Při platném OFF, jiném kanálu, jiném agentovi a publikovaném vypnutí kleslo 4 × 1 000 dotazů na 4 × 0. V řízeném T01 mají A a C výsledek před B. V Observe s rizikem odešly 3 cíle, v Enforce s rizikem 2 a při Enforce s povolením 3. Při výpadku povinného záznamu před odesláním neodešel cíl. Po výpočtu bez záznamu souhlasu zůstalo připravené volání s neznámou cenou a odpověď 409. Po selhání záznamu zápisu zůstala jediná cena a chybí potvrzení doručení. | Jedna fyzická dávka A+C je doložena pro ovladač s podporovaným vícevstupovým protokolem v testu. U živých Decision a běžného chatu má každý vstup vlastní požadavek. Sdílený průchod indexem podobnosti a lokální Galerie jsou odlišné případy. Potvrzení zápisu není potvrzení přečtení zprávy uživatelem. |

Q01–Q06 používají omezené podklady. Malý česko-anglický korpus zahrnuje 16 řádků z osmi rodin. Skriptovaná matice 300 případů dala 296 použitelných výsledků, 4 povolené rizikové ze 100 a 5 zamítnutých neškodných z 200. Jsou to záměrné vstupy pro ověření metodiky. Kontrolní případ s nulou chyb ve 48 rodinách má horní mez 7,410 % a ke schválení nestačí. Živých pět scénářů lokální Ollamy ověřuje zapojení modelu do služeb. Z tohoto počtu nevyvozujeme bezpečnost klasifikace.

## Jak číst výsledek

Změny vznikly na pracovní větvi. [Popis dopadů](../architecture/07-implementation-impact.md) určuje vlastníky rozhodnutí a omezení konkrétních ovladačů. Doklad k jednotlivé opravě lze dohledat přes číslo SB, [přehled testovacích případů](../proof/tests.tsv) a [běhy](../proof/runs.md). Přejímku pro nasazení ponecháváme otevřenou. Referenční, negativní a regresní případy probíhaly postupně, část ještě během úprav jiných vrstev.

## Subbundle Gate Results

| Subbundle | Entry gate | Closure gate | Downstream dependencies checked | Progression result | Notes |
|---|---|---|---|---|---|
| [SB01](../proof/SB01/manifest.md) | Původní produkce | Reference | Pokus, profil, dávka | Doloženo | R01 · Transportní stopa, čtyři série OFF a neshody |
| [SB02](../proof/SB02/manifest.md) | Negativní sada | Místní | Relay, stream, historie | Částečné | R02 · Zrušený konzument a pozdní pokus, chybí úplná bilance všech plátců |
| [SB03](../proof/SB03/manifest.md) | Profil | Místní | Chat, agent, ovladač | Částečné | R03 · Převzetí zdroje a revokace, zbývá matice aktualizací a oprávnění všech hostů |
| [SB04](../proof/SB04/manifest.md) | Pokus a zdroj | Jedna brána | Priorita, hlas, inference | Částečné | R04 · Společný strop na hostu, bez koordinované kvóty replik |
| [SB05](../proof/SB05/manifest.md) | Kompatibilita | Podle ovladače | Galerie, návrat výsledku | Částečné | R05 · Párování a samostatné storno, bez důkazu trvalé obnovy každé lokální položky |
| [SB06](../proof/SB06/manifest.md) | Autorita | Dva koordinátory | Databáze, oprávnění, vydání | Částečné | R06 · Platnost revize, změna protokolu, uzavření hosta. Izolace po pádu vyžaduje provozní důkaz |
| [SB07](../proof/SB07/manifest.md) | Metody | Testovací korpus | Simulace, pravidla, Galerie | Částečné | R07 · Validace artefaktu, sdílení výpočtu. Zbývá zdrojová důvěra a odborná kvalifikace dat |
| [SB08](../proof/SB08/manifest.md) | Nárok na tah | Vlastníci vstupu | HTTP, události, agent, relay | Částečné | R08 · Zbývají kombinace vydání nástrojů, příloh a změny profilu |
| [SB09](../proof/SB09/manifest.md) | Řízená média | API a prohlížeč | Workbench, životnost záznamu | Částečné | R09 · Bez reálného mikrofonu a dlouhého souběhu s GPU |
| [SB10](../proof/SB10/manifest.md) | Rezervace úlohy | Řízený přenos | Export, storno, historie | Částečné | R10 · Potvrzení vzdálené úlohy, bez vyrovnání všech pozdních vratek po pádu |
| [SB11](../proof/SB11/manifest.md) | Měřené profily | Vybrané vlny | Odmítnutí, audit, spotřeba | Otevřeno | R11 · Bez udržitelné rychlosti a schválení pro firemní provoz |
| [SB12](../proof/SB12/manifest.md) | Migrace | Zkouška obnovy | Přenos původního profilu | Otevřeno | R12 · Bez nasazení, řízené izolace běžících instalací a jediného CI sestavení |

## Raw Note Closure

| Raw note | Status | Proof |
|---|---|---|
| N01 | Dílčí | [Runtime](../proof/SB02/manifest.md), [profil](../proof/SB03/manifest.md), [detektory](../proof/SB07/detectors.md), [chat](../proof/SB08/simple-chat.md), [média](../proof/SB09/voice.md). Přijetí zprávy neprokazuje schválení každé další akce agenta. |
| N02 | Dílčí | [Skládání dávek](../proof/SB05/manifest.md), [Galerie](../proof/SB10/experiments.md). Měřeno podle skutečných odeslání. U protokolů s jedním vstupem nevzniká společný přenos. |
| N03 | Ověřeno v platné epoše | [Autorita](../proof/SB06/policy-recovery.md). Potvrzené OFF a neshoda bez dotazu firewallu, neověřitelný stav se nezamění za OFF. Nezávislé ověření účtu a oprávnění zůstává. |
| N04 | Dílčí | [Čekání a předání](../proof/SB04/manifest.md), [naměřené vlny](../proof/measurements.txt). Bez důkazu průchodnosti několika replik. |
| N05 | Dílčí | [Historie účinků](../architecture/07-implementation-impact.md), [přechod](../proof/SB12/manifest.md). Zbývá sjednocení nároků, peněžních rezervací a neuzavřených přenosů. |
| N06 | Dílčí | [Kvalifikace](../proof/SB11/manifest.md). Referenční případy lze opakovat, schválení modelu vyžaduje reprezentativní nezávislé rodiny. |
| N07 | Dílčí | R13 · Ztráta čtenáře, zrušení čekání, opětovný odběr a pozdní doručení podle L09. Zbývá dlouhý souběh restartů s externími účinky. |
| N08 | Dílčí | R14 · [Porovnání vlastníků a závislostí](../architecture/07-implementation-impact.md). Bez průběžného měření všech M01–M08 na produkčních profilech. |
| N09 | Dílčí | R15 · A04, A07, vybrané L10. Nová evidence zahrnuje živou sondu, simulaci a cíl přímého HTTP Decision. Není společnou účetní knihou všech operací. |
| N10 | Dílčí | R16 · Účel, rozhodnutí, nevydání, přerušení zápisu a dokončení serverem. Volitelné obsahové vynucení nad odpovědí podle O01–O08 a L11 není povolené. |
| N11 | Dílčí | R17 · [Bezpečnostní posouzení S01–S10](02-security-check.md). Před provozem dořešit zejména oprávnění při výměně profilu, izolaci starého hosta a ověřitelnost artefaktu. |

## Commands

[Protokol](../proof/runs.md) uvádí očekávání, zjištěné a vykonané počty, návratové kódy, filtry a prostředí. Každý průchod je omezený na příslušné vydání zdrojů, dat, deklarované schopnosti ovladače a dostupné vybavení. U selhání zůstává uvedený původní běh. Opravný běh nikdy nesčítat s původním jako další nezávislé pokrytí.

## Browser Validation Analytics

| Subbundle | Route | Viewport | Playwright MCP evidence | Screenshots | Result |
|---|---|---|---|---|---|
| SB09 | Správce agenta s projektem a bez projektu | 1920 × 1080 | Automatizované Playwright .NET, reálný JS a řízené rozhraní médií | [Otisky a počty](../proof/SB09/media.tsv) | pw12 2/2. V každé variantě 4 žádosti o média, 2 zahájení a 3 zastavení, 0 volání modelu. |
| SB06 | Otevření a zavření správy pravidel | 1440 × 900 | Kontrola HTTP 403, 200 a opětovného uzavření | Bez průběžného snímku s přihlašovacími daty | pw12 1/1. Bez publikace návrhu. |
| SB07, SB10 | Galerie, sada, výsledky a změny pravidla | 1600 × 1000, volba výsledku i 780 × 900 | Čtyři automatizované testy s lokálními daty | Existující výstupy Galerie získaly nové snímky | pw12 4/4. Simulace, dávka s nulovým rozpočtem, import a přepočet Decision. |

Nešlo o manuální přejímku ani o řízení přes MCP. Po dvou úspěšných sadách pw10 a pw11 se v logu objevilo varování o uvolnění hosta. Souběžná ukončení nyní sdílejí dokončení jednoho úklidu. stop12 a následné pw12 varování neobsahovaly. Samostatný běh Node prošel v 9/9 případech.

## Databáze a provoz

- Před změnou existovala v oddělené zkušební databázi po migraci `20261221200421_AddSimpleChatDecisionSettings` jedna syntetická politika revize 1. Záloha vznikla ještě před migrací autority. První migrace založila jednu autoritu s epochou 0 a revizí 1. Obnova do samostatné databáze vrátila jeden původní záznam včetně jeho názvu.
- Po obou nových migracích odpovídal výsledek kontrolního dotazu `1|0|1|0|3`. Zachována revize a původní nastavení, vznikly tabulka nároků a tři nullable údaje na operaci. EF nehlásí chybějící migraci. Změny se týkaly jen dočasných databází. Před výměnou instance je nutné ověřit [izolaci procesů](../proof/SB06/policy-recovery.md) a dodržet [postup pro starší instalace](../../../../docs/operations/postgresql-beta-baseline.md).
- U místního sestavení byla zjištěna existující výstraha NU1903 pro YamlDotNet 18.1.1. Informace z EF uvádí CLI 10.0.3 a runtime 11.0.1. Návrat ke starší binárce při současném zápisu do nové databáze nebyl ověřen.

## Kontroly repozitáře

Uplatněna kontrola `portability-static` z [testovací příručky](../../../../docs/testing.md). Testy validátorů 6 + 4 + 7 prošly. Registr vykreslování 1 403 vstupů. Změněné nálezy přenositelnosti byly posouzeny před aktualizací seznamu. Nové případy zahrnovaly protokolové porovnání názvů v médiích, identifikátory modelů, koncovku adresy, escapování JSON a názvy již existujících polí v obou generovaných modelech migrací. Zastaralé položky po úpravách byly odebrány. Vynucení proběhlo samostatně bez přepínače pro zápis. Poslední výsledek 11 402 souborů, 48 809 detekcí, 16 493 schválených nálezů ve spustitelných zdrojích, 0 nevyřešených rozdílů.

## Úklid

Po dokončení testů nezůstaly v PostgreSQL žádné další testovací databáze kromě obou zkušebních kopií ani připojení ostatních klientů. Vlastník, přesné ID, automatické odstranění a absence připojených trvalých svazků byly ověřeny před zastavením. Kontejner včetně obou kopií a dočasného archivu byl uvolněn ve 00:38 UTC 23. 12. 2026. Kontrola přes Docker nevrátila žádný kontejner daného jména. Běžný proces 9612 dál naslouchal na portu 5032. Ollama po zkoušce neměla načtený model. Dočasné hlasové stopy z osmi vytvořených složek byly odstraněny po přepisu anonymních počtů a otisků. Původní adresář snímků Galerie zůstává ve svém standardním umístění. Surová TRX, dočasné protokoly i celý vlastní pracovní adresář byly po ověření [anonymizovaných výsledků](../proof/tests.tsv) odstraněny. Kontrola dvanácti manifestů potvrdila shodu s obsahem v indexu Git. Kontrola možného výskytu citlivých hodnot v 31 textových souborech a samostatně ve třech tabulkách skončila bez nálezu.

## Residual Risks

Nenasazovat automaticky na sdílený profil. Podrobný rozbor uvádí [bezpečnostní revize](02-security-check.md). Omezení řazení a počítadel drží jedna instance, účetní důkazy přímého Decision nepokrývají všechny exporty, soubory a sdílené služby. Skutečné nasazení vyžaduje samostatnou přejímku cílové konfigurace podle L03–L08, dokončení L10 a podporu L11 před použitím výstupních pravidel. Externí účet a soukromá produkční data se pro tuto zkoušku nepoužívaly.
