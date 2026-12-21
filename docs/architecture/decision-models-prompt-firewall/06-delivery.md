# 6. Implementace, testování a nasazení

[Plán](README.md) · [Scénáře](01-stories.md) · [Metriky](02-evaluation.md) · [Architektura](03-architecture.md) · [Firewall](04-firewall.md) · [UX](05-ux.md)

Vývoj probíhá na větvi **codex/decision-models-prompt-firewall**. Dílčí dodávky popisují [první verze Galerie](07-gallery-validation.md) a [audit, přenos a průvodce](09-audit-validation.md). Po každé etapě zaznamenat revizi, skutečné výsledky, neověřené předpoklady a zbývající omezení. Integraci do `development` připravit po uzavření celku.

## Pořadí a závislosti

První funkční celek je **Galerie → sada → běžný model → reprodukovatelné porovnání**. Druhou větev práce na průvodcích lze rozběhnout po vyjasnění kontraktů, aniž by předběhla tento první důkaz. Detektor se smí nasazovat až se schopností měřit jeho výsledek. Nečekat se základním testováním na dodání skutečného modelu.

| Etapa a závislost | Rozsah práce v doporučeném pořadí | Podmínka dokončení |
|---|---|---|
| **P0 – výchozí chování** | Zaznamenat aktuální základ a piny sourozenců, příchozí operace obou hostů, cesty k prvnímu účinku, vlastníky oprávnění, ceny a historie. Přiřadit každému vstupu scénář z kapitoly 4. Ověřit hranice referencí, generace profilu a podporovaný počet hostů. Změřit současné rychlosti bez funkce. | Tabulka kanálů a prvních účinků s vlastníky, vzorky starých definic a jejich otisků a měřitelná reference pro testy T0 a T7. |
| **P1 – doména Galerie** po P0 | G02–G05, G09. Kontrakty otázek a odpovědí, sada a neměnné vydání, odvození, přístupová pravidla, transakce, aditivní migrace, modulové služby, API a základ editoru. Nejprve jeden textový případ od výběru po opětovné načtení verze. | T1. Dva uživatelé a souběžná změna, opakovaný zápis, nezměněná stará verze i starý picker. |
| **P2 – balíčky a přílohy** po P1 | G01–G03, G05–G10. Revizované soubory, přenos a kontrolní součty, import s náhledem, export, obnova, první autorské balíčky z kapitoly 2 včetně anotací. Základní i hraniční CZ/EN případy projít lidskou revizí. | T1–T2. Čistá instalace, upgrade se změněnou uživatelskou kopií a přenos do druhého profilu. Doložený původ, rozsah, shoda anotátorů a kontrola úniků mezi oddíly. |
| **P3 – vyhodnocení** po P1, uzavřít po P2 | G05, E01–E06. Nejprve deterministický testovací adaptér, potom běžná inference přes existující port. Uložit běh a jeho pozice před prací. Omezené zpracování, stav, rušení, obnova, náklad, přepočet, porovnání, UI a API. | T2–T3. Na jednom vydání vidím chyby A/B včetně ručního hodnocení. Přepočet nespouští inferenci. Základní porovnání je použitelné i bez rozhodovacích modelů. |
| **P4 – průvodce** po P1, před přidáním režimů do grafů | W01–W02. Zachytit původní akce, vyčlenit lokální koncepty vytváření. Nejprve workflow, potom proces. Převzít chování Project Structure, propojit stávající způsoby, zajistit jedinou operaci potvrzení a nezměněnou editaci. | T4. Zrušení bez změny, návrat, připravená volání, dva editory a konflikt. Zatím nenabízet neproveditelné rozhodovací akce. |
| **P5 – rozhodovací inference** po P3 | D01–D04, D06. Schopnosti, konfigurační editor a jejich zdroj. Jednotný typovaný výsledek. Nejprve testovací odpovědi obou protokolů, pak lokální nativní cesta, OpenAI Decisions a samostatná strukturovaná varianta. Přidat kontrolu přenosu, cenu, historii, autorizované API a zapojení do porovnání. | T3, T5. Ověřená shoda kontraktů a nekompatibilní kombinace. Stejnou otázku lze spustit přímo i nad sadou. Skutečně ověřené operace uvést odděleně od simulovaných. |
| **P6 – alternativní metody** po P3 a kontraktu P5 | D05, E02, E08. Levná měřitelná reference, volitelný Semantic, vektorová metoda a malý natrénovaný model. Oddělený import většího korpusu, trénink, revize artefaktu, experiment kaskády a volba prahů pouze na kalibraci. | T5, T6. Porovnat přínos, paměť a čas včetně variant bez druhého stupně. Základní host běží bez všech doplňků. |
| **P7 – kapacita a dávky** po P3 a trasách P5 | G10, E04, E07–E08, F10. Změřit výchozí zátěž, omezit fronty a souběh podle fyzického cíle. Trvalé kontrolní body, řízené jednotlivé požadavky, lokální mikrodávky jen s odpovídajícím ovladačem, vzdálený dávkový adaptér pro podporované operace. | T6–T7. Dokončení při souběhu 1, férovost dvou aktérů, neznámý výsledek bez duplicitní platby, doklad skutečného režimu každého cíle a limitů hardwaru. |
| **P8 – firewall** po P3, P5 a ověření limitů P7 | F01–F11, E06. Nejdřív čistá pravidla, simulace a vypnutý stav. Potom verze, audit a správa. Připojit agentní API včetně streamu, obě varianty Shared, nativní chat, Simple Chat, relay, testovací a rozhodovací operace. Na každé trase ověřit sledování ještě před vynucením. | T0, T7–T8. Žádná shoda ani zákaz nevedou k nechtěnému přenosu. Vynucení lze explicitně aktivovat pouze pro doložené kanály. Přiřazené oprávnění ke správě lze použít i při poruše detektoru. |
| **P9 – grafy a nepřímé vstupy** po P4, P5 a jádru P8 | W03–W06, F04, F07–F08. Nejprve workflow od vytvoření přes snapshot po průchod větví. Dále procesní vazba, ověření plánu a dokončení kroku. Zapojit kontrolu při původu z API, UI, úlohy, plánovače, zděděného kontextu, externí odpovědi a nově načtených vstupů. | T4, T8–T9. Stejná sémantika v editoru, API, předběžné kontrole, skutečném běhu, opakování a po restartu. Zakázaná větev ani nástroj se nespustí. |
| **P10 – kvalifikace a předání** po P1–P9 | D06, F11, W06 a všechny regrese R01–R12. Přenosy, přístupová matice, zachované profily, provozní postupy, izolovaná měření, revize dat, OpenAPI, kompatibilita klientů a simulovaný návrat verze. | T0–T10. Úplný záznam omezení, kvalifikovaných metod a podporovaných cest. Splněny kontroly finálního kandidáta před sloučením. |

## Testovací matice

Jména tříd jsou existující výchozí místa pro rozšíření. Nové situace níže teprve vyžadují testy. Každý test má kontrolovat i nežádoucí účinky, například počet volání cíle, zápisů a účtovaných pokusů.

### T0 – zachování chování a oprávnění (R01–R12)

- Před změnou zachytit reprezentativní definice, serializaci, cenu, odpověď API, události a počty volání. Zopakovat po změně s vypnutým firewallem, zapnutým firewallem bez shody a s aktivním pravidlem pro jinou identitu. Počty dodatečných inferencí a kontrolních zápisů na vstup musejí být nula.
- Personal, Shared, vypnuté API, hlavní API s autorizací i bez ní podle podporovaného nastavení, účet pouze ke čtení, správce, dva tokeny téhož subjektu, odvolání přístupu, změna profilu a projekt se znovu použitým názvem. Anonymní HTTP nesmí získat správu či přístup k placené trase jen tím, že je API zapnuté.
- Zkontrolovat pořadí DI a směry referencí přes `HostCompositionDependencyRemovalTests`, `ProviderBoundaryArchitectureGuardTests` a `PromptsUiBoundaryTests`. Ověřit start čistého headless hostu bez GPU, internetového připojení a přihlašovacích údajů poskytovatelů.

### T1 – Galerie a souběh (R01, R08, R10)

Rozšířit `PromptGallerySeedTests`, `PromptGalleryImportTests`, `PromptGalleryCompatibilityTests`, `PromptGalleryConcurrentEditingTests`, `PromptGalleryUiAccessTests` a `WorkflowPromptGalleryBoundaryTests`. Přidat souběh dvou vydání, opakované potvrzení po ztrátě odpovědi, závod archivace s během, viditelnost odvozené verze, převzetí aktualizace bez přepisu a zakázanou projekci korpusu. Na skutečném PostgreSQL ověřit předchozí revizi, transakce a oprávnění přes HTTP i přímé služby.

### T2 – média, import a klíče (R01, R08, R11)

Přenést sadu s textem, obrázkem, dvěma verzemi souboru a více odpověďmi. Porovnat logický seznam po přemapování identit. Ověřit přerušený import před i po zveřejnění, změnu původního souboru, chybné typy, limity, chybějící části, duplicitní ID, cizí projekt, kolizi normalizovaných odpovědí a chybné dělení tréninku. Ověřit úklid pracovních souborů i zachování použitých verzí. Zachytit požadavek na testovacím provideru a prokázat absenci klíče, štítku, interních komentářů a nedovolené přílohy.

### T3 – měření a běh (R01, R09)

- Ručně spočítaná reference z kapitoly 2, nulový jmenovatel, neúplná anotace, nesrovnatelné verze, částečné skóre, zákaz, různé váhy, odmítnutí a chyba. Příklad 2 × 3 × 2 musí mít 12 výsledných pozic i při odpovědích v jiném pořadí.
- Po ukončení ukládání opakovaně načíst výsledek, změnit práh, přepočítat metriku bez volání poskytovatele a obnovit původní report. Ověřit dostupnost při smazání detailu podle retence.
- `ProviderBackedLlmInvocationAdapterTests`, `ProviderHistoryCaptureIntegrationTests` a `ProviderHistoryAuthorizationIntegrationTests` rozšířit o dva fyzické pokusy, neznámé ceny, chybu koncového zápisu, rozpočet dvou souběžných běhů a zákaz obsahu.

### T4 – Blazor a skutečný prohlížeč (R01–R07)

V sandboxu pokrýt čtení, prázdno, načítání, chybějící oprávnění, chybu, konflikt a pozdní odpověď. Přes bUnit ověřit změnu cíle A → B → A, zachování rozepsané hodnoty, dvojí Enter, odezvu po zavření a výsledek „uloženo, obnova selhala“. V reálném hostu rozšířit `PromptGalleryBrowserTests`, `ConfigurationWorkflowBrowserTests`, `ProcessAuthoringMultiSessionBrowserTests`, `ProcessAuthoringRestartBrowserTests`, `AgentChatSubmissionBrowserTests`, `AgentChatRefreshBrowserTests` a `SharedChatMediaBrowserTests`. Na desktopu 1920 × 1080 ověřit klávesnici, fokus po zavření, posouvání, záložky v okně širokém přibližně 440 px, nejdelší formulář Executor včetně JSON a otevřené překryvy. Ověřit skutečný stav po obnově stránky i v druhém sezení.

### T5 – nativní a alternativní metody (R02, R09–R10)

- `ProviderModelThinkingConfigurationTests`, `SharedThinkingEffortTests` a `SharedProviderRelayPolicyTests` použít jako regresní oporu. Testovací HTTP server kontroluje trasu, formát žádosti, pořadí dat, nepřítomnost nástrojů a korelaci odpovědí. Pokrýt jiný název modelu i alias, změnu digestu, více schopností, ruční zákaz a zúžení publikace.
- Ověřit tři typy otázky, více otázek, neshodu klíče, chybějící volbu, duplicitní ID, chybný součet, neúplný přenos, odmítnutí a špatnou modalitu. Neproveditelný požadavek nesmí přejít na jiný model. Ověřit dostupnost skutečného API z oprávněného profilu zvlášť od simulace.
- Semantic testovat s blízkými frázemi téže i jiné třídy, prázdným vstupem, slabou shodou a odpojeným doplňkem. U ML ověřit reprodukci z uloženého rozdělení, nekompatibilní mapu tříd, jiný embedding a náhradu artefaktu. Porovnat samostatnou metodu s kaskádou.

### T6 – fronty a obnova (R02, R09, R11)

`ProviderBatchJobBalancerTests`, `ProviderLocalBatchDispatcherTests` a `ProviderDispatchLaneGateTests` doplnit o dvě identity stejného modelu, dva modely stejného profilu, zrušení jednotlivé položky dávky, timeout ještě ve frontě, plnou frontu, limit 1, expiraci rezervace, 429 a změnu konfigurace za běhu. Simulovat pád před odesláním, po přijetí vzdálenou službou a po lokálním uložení výsledku. Zkontrolovat vzdálené ID, chybějící a duplicitní výsledky, součty účtování i odstranění vzdálených pracovních souborů.

### T7 – výkon na skutečném stroji (R02–R05, R09)

| Zkouška | Podmínky a výsledek |
|---|---|
| Cena vypnuté funkce | Stejný host, konfigurace, databáze, sada a deterministický provider před a po změně. Navržený rozpočet pro vypnuto a bez shody je nejvýše 1 ms navíc na p95 vstupní cesty, 0 dalších modelových volání a 0 dalších databázových čtení na zprávu v ustáleném stavu. Měřit i alokace. |
| Latence metody | Krátká, běžná, dlouhá zpráva a příloha. Zvlášť studený a zahřátý běh. CPU metoda, samotný rozhodovací model, strukturovaný chat a kaskáda. Měřit čas od vstupu až po první token hlavní odpovědi. |
| 16 GB VRAM | V řízeném výkonovém testu ověřit současnou rezidenci, dostupnou paměť, střídání rozhodovacího a hlavního modelu, cenu opětovného načtení a dopad na chat. Bez nuceného uvolnění cizí relace. Při nedostatku kapacity zastavit růst souběhu a zaznamenat hranici. |
| Sdílená instance | Souběh 1, 2, 4 a 8 podle bezpečné kapacity. Dva klienti, běžný chat vedle sady 1k a importu 100k. Měřit čekání, stáří historie, propustnost, růst paměti a dopad na interaktivní p95. Návrh pilotu připouští nejvýše 10% zhoršení p95 běžné práce pod dávkou proti stejné konfiguraci bez dávky. |
| Nativní dávka a cloud | Porovnat tutéž práci jednotlivě, paralelně a skutečnou dávkou, pokud je podporována. Počítat dokončené položky za sekundu i náklady na celý pokus včetně chybných. Zahrnout čekání na dokončení, přenos a obnovu. |

Pro levnou deterministickou cestu navrhuji alespoň 3 série po 1 000 požadavcích po zahřátí. U skutečných modelů předem stanovit počet, délky, cenu a maximální čekání, začít malým ověřením a střídat pořadí kandidátů. Uvést revize, hardware, zatížení, vzorky i neúspěšné pokusy. Z několika volání nevyvozovat spolehlivý p99. Rozpočet latence aktivní ochrany má určit provozovatel pro daný kanál podle měření.

### T8 – účinnost a bezpečnost (R03–R06, R09–R12)

Pro každý řádek matice vstupů v kapitole 4 připravit scénář bez shody, sledování, povolení, zákazu, nejistoty, výpadku a zrušení. Zahrnout stejnou operaci synchronně a přes stream, jiný účet a aktéra bez oprávnění. Dále otestovat překryvy, falešná klientská metadata, změnu politiky během čekání, vnoření, podezřelý pokyn ve schváleném dokumentu, citaci a nezkontrolovatelný obrázek. Počítadla u zakázaného vstupu musí prokázat nulové volání cílového modelu, nulové nástroje a žádný nový podnikový účinek. Počet volání detektoru ověřit zvlášť. Pro odpíraný zdroj či cíl nesmí data dostat ani detektor. Hledat unikátní testovací značky v logu, historii Light i Detailed, událostech, frontě a klientských chybách.

### T9 – grafy, obnova a předání (R06–R09)

Rozšířit `WorkflowLlmLightweightPathTests`, `WorkflowProviderSelectionTests`, `WorkflowProviderDisclosurePersistenceTests`, `ProcessAuthoringSemanticTests`, `WorkflowProcessStepExecutorTests` a `ProcessRuntimeBranchGateResolverTests`. Ověřit všechny legální výsledky, hraniční hodnoty prahů, chybějící větev, nepovolenou kombinaci, rozhodnutí bez oprávnění ke schválení, zachovaný otisk staré definice a vazbu nového vstupu. Provést průchod „lokální třídění → jen jedna větev do cloudu“ s počítadlem předaných polí. Dále pád po inferenci před dokončením kroku, zrušení rodiče, import s neznámým profilem a běh se změněným oprávněním k souboru.

### T10 – přesnost, migrace a provozní uzavření (R01–R12)

- Předem určit cíle pro každou kombinaci scénáře a metody. Pracovní návrh pro pilot je horní mez 95% intervalu úniku nejvýše 5 % a celkového odepření legitimních nejvýše 2 %. Nejde o povinné univerzální hodnoty. Sledovat pokrytí, nejistotu, jazyk, rizikové podskupiny, p95 a cenu zároveň.
- Základní veřejný balíček nepostačuje k takovému závěru. Pro ilustraci při nulových chybách na 48 nezávislých položkách je horní mez oboustranného 95% Wilsonova intervalu přibližně 7,4 %. Pro každou důležitou skupinu nejprve naplánovat nezávislý vzorek, například 200 útoků a 400 legitimních případů na jazyk pro první neveřejný pilot. Zvětšit při širokých intervalech. Nezaměnit opakování nebo překlady za nezávislé důkazy. Bez dostatečného výsledku ponechat kandidáta ve sledování.
- Přidávat migrace až za beta baseline v `CanDoItAll.Migrations.PostgreSql` podle [postupu pro zachované profily](../../operations/postgresql-beta-baseline.md). Prověřit úplný návrhový model, čistý i zachovaný PostgreSQL, stávající data, nový profil, idempotentní instalaci balíčku, přenos, obnovu se soubory a chybějící klíče. Žádná plošná přestavba předchozích definic.
- Před nasazením prověřit kompatibilitu starého hostu se schématem a novými definicemi. Pokud může starší host ignorovat povinnou kontrolu nebo typ uzlu, zabránit takovému spuštění. Návrat nejprve na předchozí ověřené vydání pravidel nebo metody. Změna na sledování či vypnutí jen vědomou auditovanou akcí správce. Při nekompatibilní změně použít nacvičenou obnovu databáze, souborů a klíčů.

## Jak ověřovat v repozitáři

Postupovat z kořene podle aktuálních [Testing](../../testing.md) a [CI](../../../.github/workflows/ci.yml). Tyto kontroly se týkají budoucí implementace. Nejsou zápisem o jejich provedení.

1. Pro každou etapu sestavit změněné produkční projekty v Debug nebo Release, sdílené výstupy sériově s `/m:1`. Použít filtr konkrétního vlastníka, předem vyčíslit očekávaný počet včetně datových případů, prověřit `--list-tests` a pak spustit stejný filtr. Nula nebo jiný počet znamená neplatné ověření. [Příkazy pro Galerii](../../testing.md#prompt-gallery-ui-slice) doplnit o nové třídy.
2. Pro chráněné změny a opravy testů vždy provést celý [portability-static](../../testing.md#portability-static-gate) i kontrolu registru renderování. Zahrnout nesledované soubory, posoudit všechny nové a zastaralé nálezy, po opravách regenerovat. Případnou změnu baseline zkontrolovat. Konečná kontrola musí projít bez zápisového přepínače.
3. Použít izolované testovací prostředí, znovu využít server a databázové pronájmy, před vytvořením evidovat vlastnictví a po posledním použití ověřit úklid. Zachovat běžnou instanci na portu 5032, její data a MCP. Skutečné vzdálené testy pouze s povolenými syntetickými vstupy, nakonfigurovanými přístupy a schváleným rozpočtem. Nedostupné testy označit jako neprovedené.
4. U veřejných změn zkontrolovat generovaný OpenAPI dokument proti mapování, skutečné HTTP odpovědi včetně chyb, oprávnění, přenos verzí a meze starších klientů. Dokumentace a provozní postupy musejí odpovídat skutečnému chování. Spustit `./tools/Validation/Test-Documentation.ps1`.
5. Při uzavření průřezové změny DI, persistované smlouvy či migrací a před sloučením použít [Broad Stable](../../testing.md#broad-stable-gate), odpovídající browser, databázové a platformní kontroly. Znovu ověřit finální stav po začlenění aktuálního `development` do pracovní větve. Workflow dnes nespouští plné CI prostým pushem na `codex/*`. Ověřit celý běh pro finální revizi přes odpovídající PR do `development` nebo ruční spuštění a po budoucím sloučení i výslednou revizi `development`.

## Pořadí provozního nasazení

Distribuovat funkci s vypnutým firewallem. Ověřit správu sad a běžnou inferenci, následně rozhodování se syntetickým vstupem. Ve vybraném rozsahu explicitně spustit sledování se schváleným přenosem dat. Porovnat audit, nezávislé anotace, latenci, náklady a výpadky. Vynucení povolit nejprve v jednom přesně vymezeném scénáři. Rozšířit až po kontrole falešných blokací i úniků. Nenastavovat automatickou aktivaci po upgradu, změně modelu ani dodání lepšího výsledku v Galerii.
