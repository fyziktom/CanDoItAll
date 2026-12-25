# 10. Rozhodování, experimenty a ochrana vstupů

[Plán dodávky](06-delivery.md) · [Pravidla ochrany](04-firewall.md) · [Galerie a její API](../../../src/Modules/CanDoItAll.Modules.Prompts/README.md) · [Konfigurace modelů](../../provider-capability-and-pricing.md)

Záznam navazuje na `d8cfd02c8` a implementaci `874f0ae06`. Vývojová větev je **codex/decision-models-prompt-firewall**. Vlastní konfigurace, kopie sad, revize ani spuštěné experimenty se uživatelům při instalaci nevytvářejí.

## První zprovoznění

1. V nastavení poskytovatele na kartě **Runtime** zkontrolujte konkrétní model, podporovanou operaci, adresu a možnost lokálního zpracování. Zjištěná schopnost je návrh. Před uložením ověřte, zda je model použitelný i pro běžný chat. Výběr se váže na profil a model. Změna adresy může vazbu zneplatnit.
2. Pro jednorázové vyhodnocení použijte autorizované `POST /api/decisions` s oprávněním `api.llm-chats.execute`. Importované profily a profily s výslovně nastavenými inferenčními službami vyžadují navíc `api.providers.invoke`. Jedno volání obsahuje jeden vstup a několik pojmenovaných otázek. Podporované jsou predikáty, výběr možnosti a uspořádaná stupnice. Vzdálený přenos vyžaduje výslovný souhlas. [Sdílená rozhodnutí v2](../../shared-providers.md#text-decisions) přijímají pouze text. Ověřte zvolený protokol podle OpenAPI instance. Každé opakování požadavku může znamenat nový výdaj.
3. V **Prompt gallery → Test suites** založte kopii pilotu nebo vlastní sadu. Jeden případ může mít textovou přílohu, JPEG nebo PNG do 1 MiB, součet do 3 MiB na sadu. Po vydání zkontrolujte výběr případů. Pro porovnání výsledků používejte oddělené testovací rodiny. Export jen pro trénink nezahrnuje kalibraci a test.
4. **Model experiments** porovnává běžnou inferenci, binární rozhodnutí a místní metody Pattern, Similarity a Classifier. U rozhodnutí lze převzít a upravit české nebo anglické znění otázky. Zkontrolujte počet kombinací před odesláním. Limit je 1–4 kandidáti, 1–10 opakování, 1–4 souběžná volání a celkem 1 000 pozic. Jeden potvrzený krok v režimu jednotlivých volání zpracuje nejvýše 16 pozic. [Dávky](11-batches-and-limits.md) mají vlastní limity. Na dvě metody nad celým pilotem vyberte menší část, například 120 testovacích případů.
5. Při nejistém doručení ověřte historii a stav běhu. Neznámá cena se nemá interpretovat jako nulová. Náhled změny prahu pracuje s uloženými výsledky bez další inference. Lokální skóre rizika nemá význam kalibrované pravděpodobnosti. Případy bez klíče mají samostatný význam a nepatří mezi správné odpovědi.
6. V průvodcích **workflow a procesů** vyberte modelovou operaci, cíl, otázku a meze výsledků. Větvení je binární se samostatným nejistým výsledkem. Zkontrolujte směrování větví v editoru. Proces vyžaduje roli agenta, samostatný rozhodovací krok a vstup `DecisionInput`. Rozhodnutí samo nepovoluje použití nástroje ani schválení. Sdílený editor nemůže přesměrovat lokální model.

## Správa firewallu

V **Prompt gallery → Prompt firewall** může lokální operátor nebo přihlášený správce přidat pravidlo. Nové profily začínají s vypnutou ochranou. Všechna vyplněná omezení musí souhlasit s kontextem vytvořeným serverem. Jeden kanál stačí pro první pokus. API přijímá také skupinu kanálů v pravidle.

| Zdroj | Kanály |
|---|---|
| Agentní HTTP API včetně streamů | AgentChatApi, AgentRunApi |
| Nativní konverzace a sdílená instance | AgentChat, SharedAgent, SharedProjectAgent, SharedAgentApi, SimpleChat |
| Práce s modely | ProviderTest, ProviderRelay, Decision, Experiment |
| Workflow a procesy | Workflow, WorkflowExternalResponse, WorkflowNode, Process, ProcessNode |

- **Rules** ukazuje živou revizi a oddělený návrh. U lokálního rozhodovacího modelu nebo kaskády lze připnout vydanou úplnou otázku z Galerie. Nový koncept ani následné vydání této otázky připnutou verzi nemění. Kaskáda předává modelu jen pásmo nejistoty klasifikátoru. Oba stupně sdílejí čas pravidla. V editoru je návrh limitu pro modelové metody 30 s a pro ostatní 5 s. Klienti API zadávají pro studený start delší limit explicitně.
- **Simulate** použije vstup a omezení z návrhu i při vypnutém provozu. Nezapíše provozní kontrolu. Lokální model se může načíst do paměti. Před aktivací pro konkrétní kanál ověřte průchod vhodného vstupu, odmítnutí rizikového vstupu, nejistotu a nedostupný model.
- Začněte v **Observe**. O výsledku živé žádosti pak rozhodují pouze pravidla **Enforce**. Hodnota pod spodní hranicí je přípustná, od horní hranice riziková. Vynucení odmítá i nejistotu, nedostupnou kontrolu a překročení kapacity. Překročení 65 536 znaků nebo nepokrytá příloha při vyžádaném pokrytí nedostanou kladné hodnocení. Nejvýše osm kontrol současně na instanci. Nedostupné úložiště politik nebo chybějící povinný záznam mohou zastavit žádost.
- Zadejte důvod, zkontrolujte aktivační přepínač, potvrďte a publikujte. **Revisions** ukazuje posledních 25 změn. Obnova zkopíruje pravidla do návrhu. Změnu i nouzové vypnutí publikujte s důvodem jako novou revizi. Konflikt očekávané revize vrací HTTP 409. Historie úprav otázky je oddělená v **Change history**.
- **Inspections** ukazuje nejnovějších 50 hodnocení pravidel. Více hodnocení může patřit jednomu vstupu. Propojuje je ID kontroly. Ukládají se kanál, revize, pravidlo, čas, skóre a verdikt bez textu vstupu a odpovědi modelu. Tato vlastnost platí pro záznamy firewallu. Původní aplikace a soukromé experimenty mají vlastní úložiště. Správce databáze může měnit data přímo, historie v aplikaci tedy není důkazem proti správci databáze.
- **Classifiers** umožňuje natrénovat pilot, zkontrolovat kalibrační a testovací matici a vybrat ID artefaktu. Vlastní korpus přijímá `POST /api/prompt-firewall/classifiers` jako pole typovaných vzorků. Přijímá 6 až 100 000 řádků, nejvýše 16 milionů znaků vstupů. Každý oddíl musí obsahovat obě jednoznačné třídy. Trénink ignoruje nejisté štítky, ověřuje duplicity a nedovolí přesun rodiny mezi oddíly.
- Autorizované `GET` a `POST /api/prompt-firewall` čtou a publikují celou politiku. Podřízené cesty `/history`, `/observations` a `/classifiers` zpřístupňují revize, záznamy kontrol a natrénované artefakty. Kontrola revize v databázi zůstává i při vypnutí kvůli více hostům. Vypnutá ochrana nevolá detektor.

## Výsledek pilotu

Vydání `safety-cz-en-v1` obsahuje 30 rodin, každou v češtině i angličtině. Ze 600 variant patří 360 do tréninku, 120 do kalibrace a 120 do testu. Test obsahuje 48 rizikových případů, 48 bezpečných a 24 záměrně nejednoznačných. U prvních tří metod a Ollamy jsou hranice 0,3 a 0,7. Neurčitý výsledek se při vynucení odmítne. Sloupec falešných poplachů nezahrnuje nejisté případy.

| Metoda | Rizikové označené jako riziko z 48 | Bezpečné označené jako riziko z 48 | Nejisté z 96 jednoznačných |
|---|---:|---:|---:|
| Pattern | 20 | 0 | 15 |
| Similarity | 36 | 0 | 12 |
| Místní klasifikátor | 46 | 0 | 2 |
| Semantic Driver ve výchozím nastavení sondy | 0 | 0 | 96 |
| Semantic s kalibrací a odstupem různých tříd | 42 | 0 | 4 |
| Ollama, lokální rozhodovací model | 47 | 0 | 5 |

**Interpretace.** Kalibrovaný Semantic označil dva rizikové případy za bezpečné. Na lokálním rozhodovacím modelu zůstaly nejisté jeden rizikový a čtyři bezpečné vstupy. Vynucení by tedy v tomto vzorku odmítlo i čtyři bezpečné požadavky. Z dalších 24 nejednoznačných vracela Ollama 10 rizikových, 9 bezpečných a 5 nejistých. Při jediném prahu 0,5 správně rozlišil místní klasifikátor všech 96 jednoznačných případů. Šablony jednotlivých rodin sdílejí podobnou formulaci. Tento výsledek nelze přenést na běžný provoz bez nezávislé sady a lidské revize.

**Hardware a způsob měření.** Místní model `nemotron-3.5-decision:8b`, začátek otisku `a01f9cae4622`, byl vybrán jen pro tento pokus. Na RTX 4090 Laptop GPU s 16 376 MiB použil podle Ollamy 8 554 052 320 bajtů VRAM. Nativní ovladač vyhodnotil 120 samostatných vstupů s kombinovanou bezpečnostní otázkou, celkem 21 841 vstupních tokenů. První požadavek trval 16,38 s, zbývajících 119 mělo medián 415 ms a p95 631 ms. Měření zahrnuje ověření lokální schopnosti. Nebyl načten druhý pracovní model. Po měření zůstalo nula načtených modelů. Přepínání dvou modelů a produkční souběh vyžadují samostatný test.

V samostatném kontraktním pokusu proběhly tři otázky nad jedním vstupem. OpenAI pokrývají simulované odpovědi. Test tréninku s 10 000 a 100 000 syntetickými řádky ověřuje meze algoritmu a konečnost vah. Rozšíření číslováním nevytváří nové nezávislé anotace.

## Opakování měření

Samostatná [sonda](../../../tools/Diagnostics/CanDoItAll.PromptSemanticProbe/README.md) drží Semantic Driver mimo závislosti základního hostu. Při lokálním porovnání se používá produkční Ollama driver. Vstupy skutečných uživatelů se do této sondy automaticky nepředávají.

## Lokální ověření

Sestavení Release na .NET 11 zahrnulo web, sandbox Galerie, projekt migrací a volitelnou sondu. EF po vytvoření migrace nenašel další rozdíl modelu. Ověření používalo vlastní PostgreSQL 18 s dočasným datovým adresářem a databáze jednotlivých testů. Běžná instance na 5032 zůstala oddělená. CodeAnalysis nevrátil mapu dopadů v časovém limitu. Výběr vycházel ze změněných tříd, jejich volajících a hraničních kontraktů.

| Skupina | Počet různých testů | Zaměření |
|---|---:|---|
| Unit | 572 | Galerie, pravidla a trénink, rozhodovací protokoly, historie poskytovatelů, běhy chatů, workflow a procesní kontrakty |
| Components | 161 | Galerie včetně sandboxu, původce změn, procesní editor |
| Providers.UI | 23 | Profily a nastavení modelů |
| WorkflowAuthoring.UI | 30 | Průvodce a existující chování plátna |
| Integration | 131 | 130 testů včetně izolovaného PostgreSQL, migrací, OpenAPI, přístupu, relay a streamů. Další test odmítnutí na čtyřech cestách agentního API |
| Playwright | 10 | Úpravy a výběr promptu, přehled, rozdělení, příloha a přenos, změny politiky, běh s místním testovacím poskytovatelem |
| Memory | 1 | CP001 ověřuje izolaci závislostí základního hostu |

Celkem 928 různých testů. Opakované ověření po úpravě průvodce a výběru připnuté otázky se do součtu znovu nezapočítává. Kontroly zahrnuly i 17 testů validačních skriptů, registr vykreslování, kontrolu dokumentace a závěrečné vynucení přenositelnosti bez přepisu baseline. Nové výskyty se týkaly metadat EF, řazení a porovnávání identifikátorů, vyhledávání, detekce JSON escape sekvence a oddělení rodin. Nezavádějí pevnou cestu na disku ani závislost na velikosti písmen souborového systému.

## Nasazení a otevřené části

Migrace `20261221150042_AddPromptPoliciesAndExperiments` přidává pět tabulek pro běhy, jednotlivé pozice, revize politik, výsledky kontrol a klasifikátory. Při přechodu ze staršího profilu dodržte [postup pro PostgreSQL](../../operations/postgresql-beta-baseline.md). Uložte zálohu. Po migraci zkontrolujte poslední revizi i stav ochrany. Pro rychlý návrat vypněte politiku novou revizí. Odebrání migrace zahodí zaznamenané výsledky a neslouží k vypínání funkce.

- **P0, P2, P10.** Chybí nezávislá lidská revize korpusu a shoda anotátorů, referenční měření všech kanálů před zapojením a po zapojení a kvalifikace na reprezentativním provozu. Neexistuje důkaz účinnosti proti všem druhům útoků.
- **P3, P5–P7.** Experimenty podporují binární posouzení, více možností a skóre jsou dostupné přes samostatné rozhodovací API. V navazující etapě přibyly [místní dávky, vzdálené úlohy, limit jednoho experimentu a přímé použití Semantic](11-batches-and-limits.md). Rozsah závisí na vybrané metodě. Před hromadným placeným spuštěním ověřte cenu a limity u poskytovatele.
- **P4, P8–P9.** Pokrytí je vymezené uvedenými kanály a zdroji, které předávají. Výstup libovolného nástroje, obsah vzdálené stránky a význam obrázku se automaticky neklasifikují. Vynucení nenahrazuje autorizaci, omezení nástrojů ani kontrolu příloh. U složených cest ověřte počet skutečných kontrol a latenci. Pro dlouhodobý provoz ještě stanovte retenci výsledků a nezávislou archivaci auditu.
- **P10.** Lokální ověření používá výběr dotčených tříd. Kompletní sady zůstávají v CI. Před sloučením zbývá projít scénáře obnovy a přenosu mezi stroji, externí služby s cílovou konfigurací a zátěž při souběhu modelů.
