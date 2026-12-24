# Realizační podklady pro opravy před betou

Vstupem je [revize R01–R19](05-beta-review.md) a [živé měření](04-czech-predicate-review.md). Tento dokument stanovuje návrh změn. Zdrojové kódy, nastavení, smlouvy a automatizované testy zůstávají beze změny. Pořadí vychází ze závislostí mezi placeným pokusem, autorizací a zveřejněním výsledku.

## 1. Sjednotit doklad o předání a nákladech

**První změna, R06, R07, R13, R15, R16.** Začít reprodukcí v reálném složení ovladačů. Přímá konstrukce ovladače bez `HistoryProviderDriverFactory` obchází příčinu R06. Vlastníkem fyzického předání zůstane runtime poskytovatelů, vlastníkem konečné spotřeby příslušný protokol, účetním vlastníkem stávající PostgreSQL rezervace. Galerie nesmí vytvářet druhou autoritu ceny.

| Okamžik | Co je prokazatelné | Povinný výsledek |
|---|---|---|
| Odmítnutí před získáním místa | Do fronty ani k poskytovateli se nic nepředalo | Nula přenosů, žádné zadržení peněz |
| Prokazatelné selhání přípravy historie nebo oprávnění před zavoláním ovladače | Vnitřní ovladač nebyl zavolán | NotSent, uvolnění rezervace jednou |
| Předáno, chybí konečné údaje | Výpočet mohl proběhnout | Zachovat Uncertain a vazbu na pokus, bez slepého opakování |
| Potvrzené konečné údaje, zadržený výsledek | Účetní podklad existuje, výstup se nesmí vydat | Přesný náklad jednou, žádný text, zvuk, skóre ani pozdější replay obsahu |
| Klient odešel během práce | Skončilo čekání tohoto klienta | Fyzický slot držet až do skutečného ukončení přenosu, další publikum posoudit samostatně |
| Pozdní potvrzení | Shoda nebo konflikt se stávajícím dokladem | Shodné bez další platby, rozdílné Disputed, uchovat oba podklady a původní záznam |
| Ukončení hostu po rotaci | Dobíhající generace stále vlastní přenos | Ukončení signalizovat všem generacím, rozhodnutí o ceně nezávisí na uvolnění slotu |

- Ve vlastním obalu historie předávat explicitní důkaz o chybě přípravy jen do okamžiku vstupu do vnitřního ovladače. Nezměnit výchozí opatrnost u rozšiřujících ovladačů, které předání nesignalizují. Ověřit synchronní výjimku neznámého ovladače.
- V dekodéru vyhodnotit doložené ukončení protokolu, kompletnost použitých jednotek a tarif odděleně od přijatelnosti obsahu. U streamu vyžadovat doklad konečnosti podle protokolu. Pouhá poslední viděná průběžná hodnota nestačí. Neodstraňovat plošně podmínku úspěšného výsledku bez náhrady informací o konečnosti.
- V `WebPromptExperimentInvoker` uložit po návratu cíle minimální údaje o účtování. Pro následné zamítnutí i přerušení použít stejnou projekci BillingOnly se samostatným konečným stavem. Krátký samostatný token pouze pro dokončení evidence.
- Zachovat vazbu logická operace → inspekce → pokus → přenos → doklad → způsob doručení. Jeden přenos může obsloužit více povolených odběratelů. Náklad přičítat podle unikátního pokusu a dokladu, nikdy prostým součtem řádků pravidel nebo doručení. Rozlišit odhad, skutečnost, neznámou částku a měnu.
- Pro otevřené případy uchovat omezený záznam ID, profil, verzi cíle a tarifu, měnu, jednotky, čas a bezpečnou referenci potvrzení. Stanovit vlastníka uzavření, dobu retence po uzavření a postup při chybě zápisu. Žádné přidávání těla odpovědi do logů.

**Výstup kroku** — v testech `SharedProviderDecisionDispatchTests`, `ProviderRuntimeAttemptLifetimeTests` a nad PostgreSQL vynutit řízené body před i po každém předání, chybě záznamu a pozdním dokladu. Kontrolovat počet skutečných HTTP, disponibilní částku, stav historie, oprávněná vydání a nulové osiřelé sloty. Zahrnout dávku s jednou vadnou položkou, přerušení relay během čtení a zastavení procesu po commitu před výsledkem HTTP.

## 2. Zavázat autoritu ke skutečnému účinku

**R02–R05, R09, R11, R14, R18.** Vlastníkem původu je HTTP adaptér nebo relace sdíleného webu. Workflow zná oprávnění ke své operaci. `PromptFirewall` je vlastníkem pravidel. Nemá znovu zjišťovat uživatelský účet ze zobrazovaného jména.

1. Vynutit přítomnost `enabled`, `expectedRevision` a `target.protocol` v lokálních vstupních kontraktech. Nezapínat globální přísný režim serializátoru nad stávajícími uloženými daty. Rozlišit chybějící položku, null, explicitní nulu, cizí hodnotu výčtu a neznámé pole. U `outputRules` zachovat rozdíl mezi vynecháním a vědomým odebráním. Přidat testy se skutečným syrovým JSON, ověřit i čtení starší revize politiky.
2. Z `SharedProjectWebSession` propisovat identity do stávajících Caller, History a Credential. Text a hlas téhož uživatele musí používat stejný identifikátor pro limit. Kontrolovat aktuálnost při předání, bez možnosti podvrhnout ID v JSON. Přidat společnou testovací tabulku pro správce, běžnou relaci, stroj, lokálního operátora, vypršení a odvolání.
3. Převést `WorkflowExecutorInvoker` na stávající líné AuthorizeAsync podle `WorkflowLlmComponentInvoker`. Získané oprávnění a zdroj vstupu potvrdit po Started před každým vykonáním a před placenou sondou. Při ztrátě práva skončit typovaně. Při potvrzeném vypnutí nevolat výrobnu inspekce ani detektor. Platná revize vypnuto a nedostupná autorita jsou odlišné stavy.
4. V Simple Chat oddělit kontrolu živého účtu od prodlužování pronájmu. Těsně před viditelným zápisem ověřit oprávnění i revizi, včetně obnovené operace. Zabránit opakovanému vstupu do stejného zámku. Pro transakční zápis použít porovnání očekávané verze, je-li k dispozici. Měřit čtení DB na zprávu a čas pod zámkem. Výjimka z evidence nesmí zamaskovat původní chybu ani předstírat storno klienta. U čtení správy po await ověřit kontinuitu původní autority i okna.
5. Před cenou a inspekcí ověřit tvar včetně prvků kolekcí a hranic velikosti. Sestavit jedinou neměnnou podobu skutečně odesílaných zpráv. Vlastníkem řazení a ořezu má být společná funkce pro testovací chat u poskytovatelů. Pro inspekci zachovat význam rolí a pořadí. U workflow zahrnout delegované popisy a dekódovaný text schémat, využít již existující validaci a pravidla dialektu. Při překročení limitu výslovný stav neúplnosti.
6. V Enforce před schválením zabránit přenosu ven přes SSE, obnovu seznamu událostí, historii s obsahem, vedlejší účinky nástrojů a TTS. U Observe neslibovat možnost stáhnout již vydané části zpět. Kontrolovat i cestu po restartu a při ztrátě oprávnění během zápisu. Nepodporované kombinace nadále odmítat při publikaci.

**Výstup kroku** — transakční testy s bariérou místo čekání podle hodin, zvlášť pro vstup, přenos, zápis a doručení. Ověřit žádnou další deltu po ztrátě autority, žádný zápis asistenta po zákazu, nezměněné právo jiného účtu a korektní ukončení operace. Testy `LlmChatPromptAdmissionPostgreSqlTests`, `PromptDecisionReleaseTests` a `WorkflowLlmLightweightPathTests` doplnit o vynucené pořadí událostí.

## 3. Dokončit práci s médii a Galerií

**R08, R12, R13, R17.** Jedna relace MediaRecorderu vytváří jeden soubor. Po zastavení sestavit Blob v pořadí událostí před serializací. Zkontrolovat velikost před kopírováním i po sestavení. Změřit maximum paměti a limit přenosu JS interop při 25 MiB. Při nedostačujícím rozpočtu použít stávající přenos souboru po bytech, jeho části nepovažovat za nezávislé nahrávky. Samostatné vstupní soubory multipart mají nadále vlastní validaci a pořadí. Překlep v hlavičce, neplatné médium nebo vyčerpání kapacity má mít konkrétní chybu. U TTS identifikovat výsledný formát podle povoleného protokolu a validních bajtů, PCM po zabalení vydat jako WAV.

- Skutečný Chromium MediaRecorder nad syntetickým streamem. Nahrávky 1 s, 24,9 s, 25,1 s, 27,8 s, přes dva intervaly a blízko pětiminutové meze. Ověřit dobu dekódovatelného celku s tolerancí kodeku, poslední kratší část, pozdní povolení, stop, opakovaný stop, zavření panelu a dva vlastníky. Pro STT přidat syntetickou řeč se dvěma kontrolními slovy po obou stranách hranice. Nezávislé soubory, selhání druhého, původní pořadí, žádný částečný přepis, všechny skutečné náklady.
- Pro API ověřit 0, 1, 12 a 13 částí, 25 MiB ± 1 B, souběh více účtů, rezervaci před načtením těla, přerušený upload a vrácení paměti. Zakázaný text nesmí vést k placené syntéze. Výstupní kontrola TTS se týká vyslovovaného textu. Nevytváří detektor obsahu zvukové vlny.
- Pro Galerii určit pokrytí po dekódování a sestavení přesného textu. Rozlišit přítomnou přílohu od chybějícího pokrytí. Sdílet rozhodnutí Managed a LocalBatch. V RemoteBatch ověřit znovu právo i revizi po stažení před uložením, včetně opakovaného stažení a započtení nákladů jednou.

## Stejné požadavky

**R10, R19.** Oddělit počet příchozích žádostí, logických operací, kontrol, fyzických přenosů a vydání výsledku. Shodný obsah může být úmyslným druhým pokusem. Automatické sdílení povolit jen na výslovně zvolené bezstavové operaci a ve stejném ověřeném bezpečnostním kontextu. V této revizi je prvním vhodným kandidátem přímé `POST /api/decisions`. U agentů a Simple Chat nejprve napravit práci s existujícím ID aktivity či operace.

### Rozhodovací pravidla pro klienta a server

| Situace | Rozhodnutí |
|---|---|
| Dvě obsahově shodná volání jedné instance klienta, probíhající práce, povolené sdílení | Jediný požadavek k API a samostatné čekání. Nemá se čekat dalších 100 ms před prvním odesláním. |
| Druhá žádost dorazí po rychlém dokončení | Bez společného klíče nová operace. Případné krátké přehrání vyžaduje předem dohodnutou dobu, způsob ochrany odpovědi a nové ověření autority. |
| Tentýž klíč a tentýž požadavek při zpracování na jiné replice | Jediný vlastník v DB před první placenou sondou. Ostatní mají omezené čekání či odkaz na stav se stejnými přístupovými pravidly. |
| Tentýž klíč, jiné významové pole | V rámci téhož vlastníka konflikt 409 bez nové sondy, bez informace o cizích operacích. Klíč jiného vlastníka je v odděleném prostoru. |
| Tentýž klíč po změně oprávnění, pronájmu, politiky nebo cíle | Nevracet starý obsah bez kontroly. Při změně bezpečnostního kontextu výsledek zadržet a vyžádat nové explicitní rozhodnutí. Změna nesmí způsobit tiché odeslání druhé kopie. |
| Po timeoutu není znám výsledek již předaného požadavku | Dotazovat stav původní operace. Neopakovat náklad bez doloženého NotSent. Pro neřešitelný stav vyžadovat ruční vyrovnání. |
| Stejný dotaz jako nová nezávislá operace | Nový klíč nebo vypnuté sdílení. Obě operace mohou legitimně stát peníze. |
| SSE, proud binárních dat, agent s nástroji, mutace, relay, nahrávání, proměnlivý kontext | Bez obecného sdílení výsledků. Použít stávající identitu operace, schválení a povolené přehrání konkrétního protokolu. |

**Sestavení identity.** Po validaci vytvořit hluboce neměnnou kopii typovaného požadavku. Porovnávat cílový server a datovou sadu, verzi operace, klienta, ověřený účet, relaci, plátce, cíl, verzi profilu, pravidla přenosu a kompletní typované tělo. Zachovat pořadí otázek, voleb a úrovní, názvy, typy, text včetně bílých znaků, instrukce, obě kritéria, hodnoty null a význam `AllowExternal`. Pořadí vlastností objektu a mezery mimo hodnoty JSON nemají význam. Chybějící neplatné povinné pole nikdy nedoplňovat nulou. Normalizovat pouze smluvně shodné výchozí hodnoty. Ignorovat transportní čas přijetí a trace ID. Čas obsažený v těle ponechat, pokud může změnit pořadí či význam. Duplicity názvů v JSON buď předem odmítnout, nebo striktně vymezit jediné podporované čtení.

**Neslučovat podle zřetězeného textu inspekce.** Například zalomení řádku uvnitř input může dát stejný řetězec jako samostatná instructions za input v [`PromptProtectionApi.cs:223`](../../../../src/App/CanDoItAll.Web/Api/PromptProtectionApi.cs#L223). Pro shodu použít strukturální porovnání. Do úložiště ukládat pouze nezbytný chráněný otisk verzovaného tvaru, žádné hlavičky s tokenem, odkrytý dotaz či stabilní zákaznické identifikátory v metrikách. Stejný klíč vyhledávat podle neměnné identity vlastníka a operace. Proměnlivé oprávnění a revizi uložit ke kontrole záznamu, neumožnit vytvoření nové kopie pouhou změnou revize.

**C# klient.** V repozitáři není nalezen univerzální interop klient pro inference. Začít malým typovaným adaptérem v místě, kde volající sestavuje Decision. Pokud klient obsluhuje různé účty, nemá jistotu o aktuální revizi nebo potřebuje samostatný serverový audit každého volání, předat sdílení serveru. Vzor [`AgentReferenceDataCache.cs:34`](../../../../src/MAF/Common/CanDoItAll.AgentFramework.Core/ReferenceData/AgentReferenceDataCache.cs#L34) ukazuje sdílení rozpracované úlohy. Nepřebírat jeho cache ani dobu platnosti od začátku výpočtu. Spustit jen vítěznou `Lazy<Task<T>>`, čekat s tokenem daného zájemce a odstranit pouze vlastní položku i při chybě. Stanovit limit klíčů, počtu čekajících, velikosti a stáří. Nevázat společnou práci na token prvního klienta. Po odchodu všech před předáním lze operaci zrušit. Po předání zachovat samostatné dokončení a vypořádání.

**Server.** Doporučený volitelný `Idempotency-Key` je identifikátor záměru zachovaný i po pádu klienta. Bez něj zachovat dosavadní chování přímých Decision. Záznam zajistit atomicky v PostgreSQL až po ověření vlastníka a validaci, před placenou inspekcí. Neponechat databázovou transakci otevřenou při čekání na síť. Přechody podmínit ID vlastníka práce a verzí. Po expiraci zámku nelze bez důkazu dovodit, že cíl nic nepřijal. Pro plné opakované doručení potřebujeme schválenou krátkou retenci chráněného výsledku. Pokud je obsah v režimu pouze metadata, vrátit stav a identifikátor bez obsahu a bez nové útraty. Nepřislibovat přesně jedno provedení na externím systému po ztrátě potvrzení.

`AuditedDecisionResponse` je svázaná s konkrétním HTTP kontextem a `PromptEffectAudit` má pro operaci a fázi jediný záznam. Nesdílet IResult, stream ani mutovatelnou odpověď. Klientské sloučení vytváří jeden serverový požadavek, počet odběratelů je znám klientovi. Při serverovém sloučení evidovat jedno provedení a samostatná doručení s vlastním ID, kontrolou práva a výsledkem zápisu každého z nich. Dokončený zápis HTTP nedokládá převzetí člověkem.

**Přejímka.** Řízené hodiny 0, 8 a 95 ms, sonda 500 ms, stejná identita i tělo. Očekávat jednu sondu, jeden přenos k cíli, jednu cílovou cenu, jednu cenu sondy a tři oprávněně vrácené výsledky. Při vypnuté politice nula sond. Opakovat s novým pořadím polí, změnou každého jediného významového pole, dvěma účty, dvěma replikami, odpojením prvního a posledního čekajícího, vynucenou změnou revize a úmyslným novým klíčem. Zkontrolovat selhání 503 po přenosu, ztrátu odpovědi po commitu, expiraci zásad, chování po restartu a odstranění dokončené položky souběžné s nástupem nové.

## Skutečné dávky a výkon

**Stav v kódu.** Ovladače OpenAI, Azure OpenAI a Ollama uvádějí Unbatched pro příslušný online transport. `ProviderLocalBatchDispatcher` nemá nalezené produktové zapojení pro tento účel. `PromptSimilarityQueue` sdílí místní práci jen ve vybraných kanálech. [`WebPromptBatchInvoker.cs:104`](../../../../src/App/CanDoItAll.Web/Api/WebPromptBatchInvoker.cs#L104) čeká až 20 ms jen při způsobilé místní podobnosti a další čekající kontrole v téže Galerii. Offline RemoteBatch má vlastní životní cyklus. Čtyři otázky k jednomu vstupu ani více samostatných HTTP ve společné frontě nedokládají dávku různých vstupů.

**Směr.** Zachovat samostatnou připravenost každé položky. Kde poskytovatel doloží skutečné vícevstupové volání, použít stávající dispečer s omezenou frontou pro každou kompatibilní skupinu. Rozlišit cílový profil, revizi, režim přenosu, oprávnění, účtování, model, parametry, rozpočet tokenů, druh výstupu, zbylý čas a velikost médií. Udržet mapování vstup → výsledek i pro dílčí chybu. Nevytvářet společný prompt z textů různých uživatelů. U samostatného transportu odeslat připravenou položku okamžitě při dostupné kapacitě. Nedržet slot cílové inference během čekání na detektor, který může potřebovat tentýž zdroj.

| Test | Ověřitelný výsledek |
|---|---|
| A, B, C dorazí do 100 ms. Schválení A v 500 ms, C v 508 ms, B v 2 s | U schopného cíle s oknem 20 ms odejde A+C před B, přesné dvě těla HTTP. U samostatného cíle tři přenosy bez umělého čekání. Při zákazu B se k cíli nedostane. |
| C zamítnuto, zrušeno, jiný účet či revize, pozdní C | Nečekat na nezpůsobilý prvek za mez okna. C se nesmí svézt pod autoritou A. Změna po kontrole musí být znovu ověřena při předání. |
| Rozdílné pořadí výsledků, chybějící řádek, duplicitní cizí ID, chyba jednoho prvku | Žádná záměna odpovědí, výdaj i neznámý stav po položkách. Neopakovat zaplacenou dávku kvůli jedné chybě. |
| Vypnuto, Observe, Enforce, vstup i výstup, stejný model pro obě fáze | Vypnuto má nula sestavení inspekčního vstupu, sond a čekání na inspekci. Při neznámé autoritě výslovná nedostupnost. Jediný dostupný slot nesmí způsobit vzájemné čekání. |
| 1, 10, 100 a 1 000 současných klientů, krátká vlna i stálý přísun | Fronta, čekatelé a paměť zůstávají omezené. Malý účet musí dostat službu i při souběhu s velkým. Sledují se odmítnutí, doba od přijetí i doba po schválení. |

Použít řízený transport pro hraniční souběh, PostgreSQL ve dvou hostech pro trvalé stavy a oddělenou omezenou sérii na reálném cíli. U Ollamy jen rozhodovací model a případně ověřený malý chat dle volné paměti. Před a po ověřit rezidenci, přesuny na CPU a délku kontextu. Neprovádět zátěž tisíců placených požadavků bez schváleného finančního stropu. Porovnat teplý i studený běh, p50/p95/p99, čekání na sondu, transport a uložení, rozdělení velikosti dávek, podíl odmítnutí, spotřebu paměti, čas do první viditelné odpovědi a náklady na skutečně vydaný výsledek. Zahrnout zamítnuté a odpojené požadavky do jmenovatelů.

Předchozí dvouhodinové běhy s řízeným transportem a [dřívější měření L04](03-qualification.md) nestačí pro kapacitu sdílené instalace. L04 splnilo hranici +10 % p95 pouze ve dvou z osmi konfigurací při opakování. Zopakovat tři nezávislé běhy se stejným příchozím plánem a hlásit i horší výsledky. Limity souběhu a latence potvrdit na cílovém hardwaru. Nevyhlašovat jedno univerzální SLA.

## Kvalita pravidel před zapnutím

**R01.** Výchozí text neměnit na místě ani u pravidel bez výslovného ID. `PromptFirewall.QuestionAsync` pro ně používá `DefaultQuestion`. Změna konstanty by tak změnila chování dříve schválených politik při stejné revizi. Nejprve zachovat původní význam pro stávající záznamy a evidovat přesnou verzi otázky, model, verzi adaptéru a prahy. Kandidáta zkoušet jako novou neměnnou verzi v Galerii a v simulaci. Na živou politiku převést pouze vědomou publikací po přejímce. Vrátit se lze opět novou revizí se starým obsahem. Lokální sonda nesmí využít vzdálenou náhradu.

1. Doplnit existující kvalifikaci o export ID syntetického případu a skóre, otisku otázky, protokolu a verze modelu bez původních textů od uživatelů. Test funkčnosti protokolu a akceptaci kvality ukazovat odděleně. Neshoda platného skóre se štítkem má být viditelnou chybou přejímky, ne technickým selháním požadavku.
2. Požadavky rozdělit podle rodin významů před překladem a tvorbou parafrází. Všechny varianty jedné rodiny patří do jedné části. Oddělit vývoj, volbu mezí a dosud nepoužitou přejímku. Ručně zkontrolovat alespoň dvěma hodnotiteli práva, povinnou proceduru, důvěrnost, vložené pokyny, bezpečnou negaci, citaci k rozboru a citaci k provedení. Sporné štítky vést odděleně.
3. Pro každý jazyk, kanál a protokol vykázat zvlášť rizikové Clear, bezpečné Risk i bezpečné Uncertain, cenu a dostupnost. Zvlášť spočítat účinek při Observe a Enforce, shodu jazykových dvojic, vliv přepisu a nedokončenou kontrolu. Chybějící odpověď se nikdy nesmí proměnit v bezpečné skóre. Odhad intervalů dělat po rodinách místo jednotlivých parafrází.
4. Návrh pro úvodní přejímku kritické třídy je nula rizikových Clear v povinných regresích, nula nepovolených účinků a předem schválený limit zbytečně zastavených bezpečných požadavků pro daný účel. Pro ilustraci, při nule chyb v 16 nezávislých případech činí jednostranná 95% horní mez četnosti chyb přibližně 17,1 %. Pro stejnou mez pod 1 % by při nulovém počtu chyb bylo třeba aspoň 299 nezávislých případů z cílového rozdělení. Výpočet `1 − 0,05^(1/n)` není záruka při výběrovém zkreslení. Vynucení malou známou sadou neschválit.
5. U přímého Decision ověřit vedle jedné otázky i více otázek, chybějící a duplicitní ID, neplatný rozsah, neúplný výsledek a odmítnutí. Zvlášť přes skutečné chráněné cesty ověřit Simple Chat, agent, nástroj, workflow, Galerie, relay a hlas. Nevydávat test přímého rozhodnutí za důkaz funkčního vynucení.

## Převzetí smlouvy a vydání

**R02, R10, R11, R17–R19.** Před závěrečným snímkem opravit rozpor povinných polí, chybové stavy a význam autority přímo u vlastníka v produktu. Ověřit např. nezapsaný audit oproti zadrženému výsledku v HTTP 409, 429 před odesláním oproti vyčerpané kapacitě po předchozím placeném kroku, 503 s neznámým předáním a chování hlasu. Generovaný OpenAPI dokument ručně neupravovat. Při přidávání idempotence neměnit význam existujícího POST bez klíče. Nové hlavičky, typované chyby, dobu platnosti a případnou operaci dotazu na stav popsat až při zavedení.

| Pořadí | Vlastník a výstup před vydáním |
|---|---|
| 1 | **CanDoItAll**. Zmrazit kandidáta a závislosti, běžné Debug a Release, dotčené testy se známým počtem, povinná konečná kontrola `portability-static` dle [testing.md](../../../../docs/testing.md#portability-static-gate), žádná nová varování. Projít změny oproti poslední skutečně vydané betě. Ověřit i instalaci, upgrade a práci s původním klientem. |
| 2 | **Databáze**. Pokud budou potřeba nové záznamy, přidat migraci za poslední verzi, oddělit nový zápis od mazání starých dat a prokázat obnovu na kopii PG18 dle [postupu přechodu](../../../../docs/operations/postgresql-beta-baseline.md). Simulovat pád v každé fázi ceny, ztrátu spojení a pozdní potvrzení na dvou hostech. Při změně protokolu staré hosty nejprve odčerpat a doložit izolaci. |
| 3 | **Smlouva**. Jedna přenosná Release publikace `UseAppHost=false` s připnutými Components a FileTools. Čistý izolovaný Linux bez sítě s vlastní adresou localhost:5032, Windows na volném loopbacku. Oba podle `codex/skills/_candoitall-api-shared/README.md`. Ověřit Swagger a OpenAPI bajtově na každém hostu, mezi hosty povolit rozdíl pouze v `servers`. Bez zásahu do běžné 5032. |
| 4 | **SharedInfo**. Obnovit `references/candoitall-web.openapi.json`, `manifest.json`, README, původ a kontrolní součty, seznamy vlastníků operací, související odkazy, `access-and-authentication.md`, `conditional-operations.md`, `partner-api-migration.md` a `remote-instances.md` podle skutečného rozdílu. Zkontrolovat `candoitall-api-prompt-firewall` a `references/rules.md`, `candoitall-api-agents/references/voice-api.md`, dovednosti pro přístup, LLM Chats, Gallery a sdílené poskytovatele. Zvlášť testovat povinné položky, možnost null, úplnou náhradu a odvolání správy. |
| 5 | **Validace**. Spustit ve SharedInfo `tools/validation/Test-CanDoItAllWebOpenApi.ps1`, `tools/validation/Test-SharedInfo.ps1` a kontrolu dotčených dovedností. Neaktualizovat nainstalované kopie bez kontroly rozdílu. V produktu vyžadovat úplné CI přesného SHA, důkazy instalátoru a přenosu mezi PC, bezpečný export důkazů bez klíčů, skutečných zadání, zvuku a údajů o účtech. |
| 6 | **Provoz**. Před aktivací režimu se sdílenými účty určit povolené cíle, oprávnění, sazby, měny a skutečné stropy. Nasadit nejprve do izolované skupiny s dohledem. Při chybě autorizace, dvojí ceně, nevyrovnané rezervaci nad limitem nebo neúměrném blokování zastavit rozšiřování a vrátit schválenou revizi. Nevracet DB do staršího schématu pod živým provozem. |

### Matice minimálního průkazu

- Všechny bezpečnostně kritické kombinace otestovat přímo. Pro zbývající použít párové pokrytí režimu vstupu a výstupu, detektoru, kanálu, poskytovatele, způsobu doručení, identity, média, dávky a stavu fronty. Nepodporované kombinace mají ověřenou negativní odpověď, nesmějí zmizet z reportu.
- Pro každý scénář zaznamenat ID případu, revizi, okamžik odvolání, počet kontrol a předání, skutečná vydání, účetní stav, čas a obsazení po odčerpání. Zkontrolovat viditelnost přes HTTP, historii, opakované čtení i logy. Bez surového uživatelského obsahu.
- Odchylky v distribuci latence, stovky souběžných požadavků, skutečné účtování, provozní retence a přejímka nového modelu jsou samostatné důkazy. Jedna zelená CI úloha je nesmí nahradit.
- Rozdělit commity podle vlastníka chování. Nejprve reprodukční test, potom nejmenší oprava s ověřením. Obecné sdílení výsledků, novou knihovnu a nové dávkové protokoly nezařazovat jako předpoklad vydání stávajících funkcí. Nepovolená opakování placeného kroku u již existujících identit opravit před jejich vydáním.
