# 14. Jak plánovat inference před kontrolou a po ní

[Review](13-backend-review.md) · [Měření a testy](15-load-evaluation.md) · [Kvalita modelů](16-model-qualification.md) · [Životní cyklus politiky](17-policy-lifecycle.md) · [Implementační plán](../../../codex/bundles/inference-firewall/README.md)

**Návrh pro revizi `756b7939c`. Implementace zatím nezačala.** Nejdřív ustálit význam pokusu, vlastnictví prostředků a způsob předání dat. Teprve potom má smysl rozhodovat, které nezávislé položky lze spojit. Jinak dávka znásobí následky zrušení cizího požadavku, zastaralého souhlasu i chybného účtování.

## Co bude uživatel pozorovat

- Při potvrzeném vypnutí nebo neshodě pravidel nevznikne práce pro detektor ani další databázový dotaz na zprávu. Původní oprávnění, přenosové limity a schopnost hlavního modelu dávkovat platí dál.
- Ve sledování se dozvíme i o neprovedené kontrole. Čisté sledování má vlastní malý časový a kapacitní rozpočet. Ve vynucení se bez úplného výsledku a povinného auditu nic chráněného neodešle. Jak zachovat tento rozdíl i při změně pravidel určuje [protokol publikace](17-policy-lifecycle.md).
- Pomalý vstup zdrží jen práci, která na něm opravdu závisí nebo využívá tutéž nedělitelnou kapacitu. Zákaz či zrušení jedné položky nepřenese její obsah s ostatními. Každá má vlastní výsledek, cenu i historii.
- Jedna zpráva má rychlou cestu. Stovky dalších se vejdou do předem omezené fronty, nebo dostanou včas odlišitelné odmítnutí. Velká fronta se neprohlásí za vyšší propustnost.

**Po závěrečné revizi.** U každého fyzického předání rozlišovat [vlastníka po odpojení](19-failure-lifecycle.md), [povinnost vypořádat cenu](20-audit-costs.md) a [oprávnění uvolnit výsledek](21-output-control.md). Tyto stavy mohou skončit v různých časech. Omezení prostředků a kontrola důvěry zahrnují také vrácená data. [Bezpečnostní podmínky](22-security-review.md) platí pro každou dotčenou etapu.

## 1. Základní refaktoring před rozšířením

| Pořadí | Současný problém a místo řezu | Výstup, který musí prokázat test |
|---|---|---|
| SB01 | [Místa kontroly](13-backend-review.md) a fyzického odeslání nejsou společně pozorovatelná. | Řízený transport se zastavením na konkrétní fázi, čas pod kontrolou testu a počítadla skutečných přenosů. Stejný vstup v původním i novém sestavení. |
| SB02 | [Runtime](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderRuntimeContracts.cs#L331-L489) odstraňuje čekající operaci podle korelace. Po zrušení A a použití stejné korelace pro B může pozdní dokončení A odstranit B. [Stream](../../../src/MAF/Common/CanDoItAll.AgentFramework.Llm.ProviderRuntime/ProviderBackedLlmStreamingInvocationAdapter.cs#L219-L326) může opakovat pokus před první deltou a nezohledňuje stejné ověření jako běžná cesta. | Jediné dokončení konkrétního pokusu. Pozdní odpověď patří A, B zůstává nedotčeno. Každý skutečný pokus projde ověřením. `SingleAttempt` všude znamená nejvýše jedno předání. |
| SB03 | [Výměna runtime](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderRuntimePool.cs#L22-L42) podle projekce pro relay ruší jiného uživatele. [Katalog](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/SharedProviderPublicationEligibilityPolicy.cs#L129-L151) přiřazuje schopnosti celému profilu. | Oddělit životnost konfigurace od výběru pro jedno volání. Běžné přepnutí modelu či transportu dovolí A doběhnout, skutečné odvolání zabrání dalším přenosům. `DecisionOnly` neobdrží chat ani ze starší publikace. |
| SB04 | [Vnější](https://github.com/fyziktom/CanDoItAll/blob/3880f5c6dc879e439b140f3e5c4cf057b03424bf/src/MAF/Common/CanDoItAll.AgentFramework.Llm.ProviderRuntime/DecisionDispatchCapacity.cs) a [vnitřní](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderDispatchLaneGate.cs) semafory soutěží o místa mezi sebou. MAF navíc vstupuje [přímo](../../../src/MAF/Common/CanDoItAll.AgentFramework.Maf/Runtime/Providers/MafProviderStreamingDispatchGate.cs#L35-L54). | Každá fyzická práce získá příděl právě jednou. Žádná rezervovaná GPU při čekání na jinou frontu. Doba čekání je součástí rozpočtu. |
| SB05 | [Lokální dispatcher](../../../src/MAF/Common/CanDoItAll.AgentFramework.ProviderPipelines/ProviderLocalBatchDispatcher.cs) má vlastní frontu, časovače a životní cyklus. Dosud nespojuje online inference. | Jediná sada čekajících položek. Dávka vzniká výběrem odebratelných položek z ní. Přidaný testovací ovladač pro více vstupů nevyžaduje další větev v runtime. |

**Podmínka pokračování.** Pokud v SB04 vede byť jedna aktivní inference přes starý samostatný limit nebo při přechodu z předání do streamu ztrácí vlastníka, SB05 nezačíná. [Kontrolní body](../../../codex/bundles/inference-firewall/plan/architecture-checkpoints.md) vyžadují také odstranění převzaté logiky. Nezakládat nový orchestrátor nad starými frontami.

## 2. Jedna operace, několik možných pokusů

Následující názvy označují navržené typy nebo význam existujících polí. Zachovat současné veřejné smlouvy všude, kde postačí vnitřní překlad.

| Identita nebo údaj | Kdo jej určí | Platnost a zákaz záměny |
|---|---|---|
| `OperationId` + oddíl vlastníka | Vlastník původní operace | Logický požadavek. Opakování se stejným obsahem vrátí stav, jiný obsah pod týmž ID je konflikt. Korelace ze sítě sama neprokazuje totožnost. |
| `AttemptId` | Runtime při každém pokusu o fyzickou práci | Jedinečné i při opakování. Výsledek, zrušení, účtování a odstranění čekajícího záznamu vyžadují konkrétní instanci pokusu. |
| `TransferId` | Vlastník předání před každým možným přenosem | Váže jeden přenos na jeden či více konkrétních pokusů. Samotné přidělení ID nedokazuje odeslání. Uvnitř jedné operace rozlišit sondu, kontrolu, hlavní inferenci a další účinky. |
| `BatchId`, `ItemId` | Ovladač před sestavením přenosu | Výsledky párovat podle uzavřené množiny ID. Číslo pořadí slouží k zobrazení. U sdílené práce zachovat vazbu na všechny oprávněné příjemce. |
| `ProviderRuntimeKey` a generace | Registr profilu a pool | Rozlišit kanonický profil, jeho verzi, typ spojení a verzi oprávnění k pověření. Název v relay, volba modelu a omezení konkrétní publikace patří do kontextu volání. |
| `DispatchAuthorization` | Aplikační vlastník připojí kontrolu ke konkrétnímu pokusu | Ověření identity, zdroje, konfigurace a oprávnění k přenosu těsně před účinkem. Obsahuje odkaz na ověření `PromptInspectionPermit`, pokud to cesta požaduje. Ovladač nerozhoduje o politice. |
| Čas, váha, účel | Server při přijetí | Jeden konečný termín, dílčí limity, velikost v bajtech, odhad tokenů, fyzický cíl a třída práce. Žádné povýšení priority polem klienta. |

### Doručení a zrušení

| Směrem k poskytovateli | Co může vlastník bezpečně udělat |
|---|---|
| Přijato, ve frontě, odmítnuto nebo zrušeno před předáním | Zaznamenat `NotSent`. Vrátit příděl a nevyužitou rezervaci. Opakování jen pokud původní operace trvá, má čas a dovoluje je její smlouva. |
| Transport převzal práci, potvrzení chybí | `DeliveryUnknown`. Odpojení před první deltou není důkaz neodeslání. Neopakovat naslepo. Případné ID úlohy použít pro dotaz na stav. |
| Přijato poskytovatelem | Žádost o zrušení vést odděleně od skutečného zrušení. Dokončit vyúčtování i po odchodu klienta. |
| Výsledek dorazil, důkaz nebo lokální zápis selhal | Opakovat jen bezpečný místní zápis se stejným klíčem. Při nedoloženém výsledku ponechat rezervaci. Úspěch providera nesmí přejít na nové volání kvůli výjimce úložiště. |

Oddělit **dokončení čekání klienta**, **výsledek fyzického pokusu** a **uvolnění zdroje**. Závod mezi timeoutem a výsledkem má pro klienta jediného vítěze. Pozdě doručené tělo převzít a uvolnit nebo bezpečně doúčtovat, nikdy jej nepředat jinému čekajícímu. Po zrušení nedržet původní HTTP scope při čekání na vzdálené vyúčtování. Při restartu rozpracované placené práce použít trvalý záznam vlastníka. U čistě synchronní cesty bez trvalé idempotence neslibovat automatické obnovení ani právě jedno doručení přes výpadek procesu.

**Společná pravidla pro opakování.** Každý transport (včetně MAF, dokončené odpovědi místo streamu a kaskády) nese tentýž kontrakt. Opakovat jen před prokazatelným odesláním nebo při výslovně povoleném a doloženém výsledku, například schváleném opakování po potvrzené prázdné odpovědi. Znovu autorizovat a účtovat nový pokus, dodržet `SingleAttempt`, čas i finanční strop. Po první viditelné deltě, nejistém přijetí nebo odvolání oprávnění nepokračovat dalším odesláním. Vyloučit násobení pokusů mezi SDK, klientem a nadřazeným během. Přidaný text při opravě prázdné odpovědi je změna obsahu.

### Profil, přenos a stream

- Místo odděleného `Upsert` a `GetRequiredAsync(id)` předat připnutou verzi deskriptoru přímo do získání výpůjčky poolu. Před startem porovnat se skutečným zdrojem verze. Opožděný starý čtenář nesmí vrátit registr na starší konfiguraci. Projekci relay nikdy nezapisovat jako novou základní konfiguraci.
- Změna běžného nastavení uzavře předchozí generaci pro nové požadavky. Platné rozpracované přenosy doběhnou, poslední výpůjčka uvolní starou instanci. Odvolání oprávnění, změna příjemce či kompromitované pověření vynutí nové ověření, zastavení dalších přenosů a podle oprávnění zrušení rozpracovaných. Nedržet zámek poolu při čekání na síť ani na úklid.
- [Relay odpověď](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Contracts/ProviderInferenceRelayContracts.cs#L90-L105) již vlastní životnost transportu. Převést na ni odpovědnost i za uvolnění přídělu až po konci těla, ukončení SSE nebo chybě. Při selhání před předáním uklízí odesílatel. V [MAF](../../../src/MAF/Common/CanDoItAll.AgentFramework.Maf/Runtime/Providers/MafProviderTransportBoundaryChatClient.cs) odlišit aktivní `MoveNextAsync` od zaseknutého úklidu po skončení čtení. Při visícím čtení zdroj nehlásit jako volný. Při zaseknutém úklidu po konci uvolnit výpočetní místo, omezit počet dobíhajících úklidů a hlásit zdravotní stav.

## 3. Jedno plánování fyzické práce

```mermaid
flowchart TD
    In["Ověřený vstup a termín"] --> Match{"Platný snímek a shoda?"}
    Match -->|vypnuto nebo bez shody| Ready["Připravená cílová položka"]
    Match -->|shoda| Score["Plán pravidel a společný výpočet"]
    Match -->|neověřený stav| Stop["Odmítnutí s důvodem"]
    Score -->|pouze potřebné položky| Esc["Rozhodovací model"]
    Score --> Join["Vyhodnocení a audit po položkách"]
    Esc --> Join
    Join -->|povoleno| Ready
    Join -->|zakázáno| Stop
    Ready --> Select["Výběr připravené práce podle kapacity a schopností cíle"]
    Select --> Check{"Platné oprávnění pro každou položku?"}
    Check -->|změna, po uvolnění místa| Match
    Check -->|odvoláno| Stop
    Check -->|ano| Send["Jeden přenos nebo podporovaná dávka"]
    Send --> Finish["Párování, vyúčtování a uvolnění"]
```

Diagram znázorňuje logické fáze. Výpočet detektoru a cíle používá stejné plánování fyzického prostředku, pokud sdílejí zařízení. **Nevkládat celý průchod firewallem do fronty obsazující místo hlavního modelu.** Vyhodnocení již obsahující interní volání detektoru nesmí znovu procházet vlastní kontrolou. Interní účel smí vzniknout jen uvnitř vlastníka, s omezeným cílem bez nástrojů a bez přesměrování přes relay.

### Přijetí a výběr

1. **Omezit už příjem.** Na vstupu ověřit autoritu, formát, kvótu a rezervaci paměti před načtením velkého těla. U neznámé délky číst v omezených blocích s rezervací před čtením. Paměť je obsazená i během čekání. Odlišit limit velikosti, vyčerpanou kapacitu, čas a nedostupnost. Stejná položka se při přechodu mezi fázemi nezapočte dvakrát, kopie a výsledné buffery ano.
2. **Oddělit dvě identity.** `ExecutionResourceKey` omezuje skutečné zařízení, účet providera nebo instanci serveru. Profily a aliasy jedné GPU mají sdílený strop. `BatchCompatibilityKey` určuje, které položky lze zahrnout do téhož výpočtu. Ani stejný endpoint, ani stejný název modelu samy nestačí. U více replik začít pevným rozdělením limitu mezi předem známé obslužné uzly. Součet přídělů nesmí přesáhnout změřenou kapacitu. Nová replika bez přídělu nesmí navýšit limit. Změna rozdělení až po odčerpání nebo prokázaném odpojení starých uživatelů prostředku.
3. **Jeden vlastník čekajících položek.** V ProviderPipelines upravit existující výběr z omezené fronty, v Providers nahradit činnost `ProviderDispatchLaneGate`. Čekající položka patří jednomu zdroji, je indexována podle třídy, účtu a kompatibility. Sledovat součet položek, bajtů i tokenů na účet, zdroj a host. Zahrnout i čekající zapisovatele. Nepřidávat `Task.Run` na každý příchozí požadavek nebo neomezenou frontu před omezenou frontu.
4. **Výběr bez blokování čela.** Vynechat expirované, zrušené a aktuálně neproveditelné hlavy skupin. Mezi připravenými třídami a účty použít vážené střídání s přenosem nevyčerpaného kreditu podle odhadu práce. Nejstarší termín uvnitř kompatibilní skupiny určí uzavření okna. Dlouhé položky nesmějí donekonečna propadat, velké položky nad fyzickým limitem odmítnout před frontou. Rezervovat přístup interaktivní práce už při příjmu. U kapacity jedna přidělovat po dokončených bězích, neběžet s nulovou kapacitou pro dávky a neslibovat přerušení běžící inference.
5. **Zvolit jednu nebo více položek.** Od zdroje získat velikost, počet současných přenosů, maximum tokenů, bajtů a dobu čekání. V jedné krátké kritické sekci ověřit všechny lokální limity a přidělit je najednou. Nikdy nedržet volné místo a čekat na naplnění dávky. Nepoužívat `MaxBatchSize × MaxInFlightBatches` jako počet nezávislých fyzických přenosů. Čekání na dávku měřit od první připravené položky, neprodlužovat každým příchodem.
6. **Autorizovat a předat.** Nákladné ověření provést před konečnou krátkou kontrolou. Po získání místa znovu prověřit platnost každé položky, včetně odvolání a změny těla při čekání. Neaktuální položku vyjmout, vrátit rezervaci výpočtu a znovu posoudit mimo zdroj. Zneplatněné tělo nepoužít. Při neustálých změnách ukončit v původním termínu. Přenos vytvářet pouze ze zbývajících platných položek a při změně před startem ho zahodit. Pro nedělitelnou potvrzenou dávku zastavit celý přenos.
7. **Dokončit nezávisle.** Vrátit jednotlivé odpovědi hned, jak je zaručeno jejich spárování. Při protokolu vracejícím pouze celek lze zveřejnit až po kontrole celku. Nejednoznačné, duplicitní, neznámé či chybějící ID nesmí převzít odpověď jiné položky. Pokud nelze prokázat izolaci platné podmnožiny, odmítnout celý výsledek. Zrušení B po předání odpojí jeho příjemce. Společný přenos rušit jen při zániku všech příjemců, pokud to smlouva dovolí, dále sledovat skutečnou cenu a ukončení.

**Rozhodnutí o okně.** Pro jednotlivé volání a studenou skupinu bez známky souběhu je čekání nulové. Při opakovaných kompatibilních příchodech nebo již čekajících položkách dovolí naměřený profil okno do minima z prvního času připravenosti plus limit okna a nejbližšího termínu po odečtení rezervy na výpočet a následující fáze. Při plné dávce, nulové rezervě či uvolnění dříve obsazeného zdroje s připravenou skupinou odeslat ihned. Příliš krátký zbývající čas pro garantované minimum znamená timeout. Test s pevným oknem 20 ms smí tento stav navodit zahřátím provozu. Hodnota 100 ms ze zadání popisuje rozptyl příchodů.

### Jak nastavit meze a ověřit výběr

**Jednotka kapacity.** Vždy evidovat odděleně počet klientských operací, fyzických pokusů, skutečných přenosů, položek v přenosu a současně držených bajtů. Tři logické požadavky se dvěma pravidly nad jedinou metodou mohou vytvořit šest výsledků pravidel, tři skóre a jeden fyzický výpočet. Pokud jen B eskaluje a je zamítnut, jedna další inference pro detektor a jeden přenos {A,C} ke způsobilému cíli plně vysvětlují stopu. Rozdílné fáze nebo částečný neúspěch nesmějí rozbít bilanci.

**Velikost fronty.** Nejdřív odečíst rezervu na běžící práci, dokončení a následující fáze od povolené latence. Zbývající čas na čekání vynásobený konzervativně změřenou rychlostí dané třídy dává počáteční odhad počtu čekajících při srovnatelné ceně položek. Například při 40 dokončeních za sekundu a 150 ms na frontu vychází šest čekajících. Tato čísla jsou ilustrativní. Do výběru zahrnout i zbývající servisní čas obsazeného místa. Pro různé délky pracovat se součtem odhadnuté práce. Omezit ho současně fyzickou pamětí a počtem položek. Změřit chvosty rozdělení v L03 a L04, samotný odhad termín nezaručuje.

**Příklad přidělení.** Pro řízený test jedné GPU použít poměr kreditů 4 pro interaktivní provoz, 2 pro pozadí a 1 pro simulaci. Ověření dědí třídu původní zprávy. Čisté sledování má navíc vlastní strop. V každém kole přičíst kredit aktivním třídám, uvnitř třídy střídat oprávněné účty se stejným přídělem. Neaktivní účty nehromadí kredit. Cena nejdražší přijatelné položky se musí do povoleného převodu kreditu vejít. Položka dražší než obvyklý příděl tak získá prostředky po několika kolech. Nezadržovat nevyužité místo jen proto, že jiná třída je prázdná.

U stejně drahých jednotlivých přenosů, trvale připravených tříd a nulového počátečního kreditu vyžadovat po deseti úplných kolech poměr 40/20/10. Zopakovat s krátkými a dlouhými vstupy. Za dávku odečíst součet cen členů, aby zaplněná dávka jednoho účtu nepřevzala více kol ostatních. U společného výpočtu více pravidel účtovat plánovači fyzickou práci jen jednou. Zvlášť zkoušet příjem s již plnou kvótou pozadí. Interaktivní položka se musí vejít do své vyhrazené části fronty, i když několik pracovníků stále dokončuje starší úlohy.

**Kontrola čekacího okna.** Pro první měření označit skupinu jako aktivní při dvou kompatibilních příchodech v předchozím měřeném intervalu, například 100 ms v testu. Po době klidu příznak zanikne. Evidovat jen omezený stav posledních příchodů pro platný klíč. Při přetížení neprodlužovat dobu čekání kvůli vyššímu využití dávky. Ověřit přesné časy před a po vychladnutí. Hranice ani poměr kreditů nejsou výchozí nastavení produktu, rozhodne porovnání s nulovým oknem v kapitole 15.

### Co skutečně lze sloučit

| Cíl | První provedení | Závazek při zapnutí firewallu |
|---|---|---|
| Pattern, vlastní klasifikátor, Semantic | Jednotlivě bez prodlevy. V rámci jedné operace neopakovat totožný výpočet. | Sdílet neměnný model, každé pravidlo má vlastní meze, platnost a výsledek. Nezaměnit třídu za pravděpodobnost. |
| Similarity | [Existující vektorový výpočet](../../../src/Modules/CanDoItAll.Modules.Prompts/PromptRiskModel.cs#L64-L102) použít i na proudu více vstupů. | První skutečná dávka kontrol. Stejná funkce pro jednotlivý případ i dávku. Měřit fyzické průchody indexem a shodu skóre. |
| Lokální Decision a běžný chat přes dnes připojené ovladače | Jednotlivé přenosy. Více otázek nad jedním vstupem není dávka nezávislých žádostí. | Nečekat na fiktivní dávku. U sdílené GPU zohlednit studený start a výměnu modelu. Limity měnit jen po kvalifikaci. |
| Ovladač podporující více vstupů | Typovaný kontrakt se seznamem nezávislých položek a jejich ID. Prokázat jej testovacím ovladačem v reálné kompozici. | Povolené A a C musí využít stejný přenos při splnění podmínek. Podporu konkrétního produktu deklarovat až po ověření jeho skutečného protokolu. |
| Stream, STT, TTS, obrázky | Do doložení multiplexování samostatně, bez umělé prodlevy. | Izolovat pořadí, odpojení, historii a limit bajtů. Analýza nebo syntéza nejsou způsob spojování textů. |
| Vzdálená dávka Galerie | Samostatný životní cyklus souboru a úlohy. | Nepřevádět interaktivní provoz na offline úlohu ani měnit potvrzený rozsah. |

Klíč kompatibility zahrne oddíl vlastníka a práva, referenci a verzi pověření, účel, lokalitu, profil a generaci, model, protokol, operaci, parametry, schéma, modalitu, stream a kompatibilní účetní režim. Pro kontrolu navíc metodu, verzi artefaktu, otázku, nutné instrukce a epochu politiky. Při různých prahových hodnotách lze sdílet pouze hrubé skóre stejné metody. Klíč cílového běhu neobsahuje ID původní dávky kontrol. Stejný klíč opravňuje ke společnému zpracování oddělených vstupů, nikdy ke slepení textu ani přenosu cizích souborů. Cenový strop i oprávnění ověřit pro každého zvlášť. Pokud ovladač nedokáže doložit potřebné individuální účtování, placená dávka pro oddělené rozpočty není způsobilá.

## 4. Co odstranit a co zachovat

**Dispatcher.** Vyjmout výběr položek a výpočet okna jako čisté rozhodnutí nad frontou a časem. Nenechat po migraci paralelní buffer v hubu, vlastní časovač v každé vrstvě ani neomezené čekání na zápis. Větve `TryWrite` i čekání musí mít společný atomický příjem a stejnou cestu úklidu při každém výsledku včetně expirace při čtení. Vykonavatel je stabilně registrovaný v kompozici. Nevzniká uvnitř `GetOrAdd` s delegátem, službami a ambientním kontextem prvního uživatele. Pracovník neběží se zděděným `AsyncLocal` původního požadavku. Každou položku obslouží jen v jejím platném kontextu. Když oprávnění nelze znovu ověřit bez již zaniklého scope, položku odmítnout. Při vypínání zastavit příjem, dokončit či zrušit frontu, vyčkat na všechny fyzické přenosy včetně dobíhajících a až poté uvolnit synchronizační objekty. Odstraňovat neaktivní klíče až po posledním uživateli.

**Rozdělování práce.** [ProviderBatchJobBalancer](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Batching/ProviderBatchJobBalancer.cs#L76-L128) připravuje přiřazení a obnovuje úspěchy podle ID. Není předpokladem ani náhradou živých dávek. V SB05 opravit samostatnou cestu úloh. Omezit počet rozpracovaných položek, nepřidělovat globální povolení před čekáním na dílčí, obnovovat jen při shodě vlastníka, vstupu, cíle a plánu. [Uložení úspěchu](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Batching/ProviderBatchJobBalancer.cs#L285-L349) oddělit od opakování volání, ukládat bezpečnou kategorii místo textu výjimky. Bez trvalého úložiště neslibovat obnovu. Nedovolit nepozorovaný přesun práce na jiný model.

**Historie.** [Streamovaný zapisovatel](../../../src/MAF/Common/CanDoItAll.AgentFramework.Maf/Runtime/History/HistoryStreamingChatDriver.cs) musí respektovat `MetadataOnly` i při Detailed, dokončeném přenosu a přerušení. U detektoru nepřenášet do historie ani vstup, ani odpověď. Zachovat vazbu logické operace, pokusu, účelu a úhrady. Událost typu „pokus zahájen“ před frontou neprokazuje odeslání. Pozdní výsledek nesmí přepsat koncový stav jiného pokusu.

## 5. Firewall a Galerie po stabilizaci runtime

**Pravidla.** Vybrat shody z neměnného snímku. V rámci jednoho vstupu sdílet přípravu stejných výpočtů, vyhodnocovat ve zveřejněném pořadí, zachovat předčasné ukončení při vynuceném riziku. Nespekulovat s placeným druhým stupněm před potřebou eskalace. Pravidla mohou mít odlišné timeouty. Kratší čekání nesmí ukončit stále platný společný výpočet pro další oprávněnou položku. Přístup simulací a offline sady řídit podle původu i uvnitř detektoru. Živá kontrola se do stejné fronty vrací jen jako nová fyzická práce bez drženého místa. Podrobnosti určují [kvalifikace](16-model-qualification.md) a [publikace](17-policy-lifecycle.md).

**Managed.** Zachovat potvrzený limit kroku, počet pracovníků, vlastnictví, optimistické získání pozice a výdajový strop. [Bariéru po skupinách](../../../src/Modules/CanDoItAll.Modules.Prompts/PromptExperiments.cs#L181-L229) nahradit průběžným výběrem další přijaté pozice při dokončení kterékoli předchozí. Každý pracovník vlastní kontext persistence. Ověřit před dalším přijetím zrušení a platnost vlastníka.

**Local batch.** V rámci kroku nejvýše 128 pozic posuzovat s omezeným souběhem a zpracovávat způsobilé položky po menších skupinách. Zákaz B nezruší hotové A a C. Zachovat ID a pořadí výstupu, potvrdit známé stavy po položkách a nikdy nepřepisovat hotové pozice na společný neúspěch při pozdní chybě. Oddělit prodlevu řádku od dokončení celé úlohy.

**Vzdálená dávka.** Podklady mají odlišný účinek při uploadu a při potvrzení úlohy. Převést [současný postup](../../../src/Modules/CanDoItAll.Modules.Prompts/PromptRemoteExecution.cs#L32-L119) na explicitní přechody s kontrolou očekávané verze. Uložit identitu plánu, položek, vlastníka, profilu, dat, ceny, zamýšlené fáze a žádosti o zrušení. Nová pole přidat aditivně. Staré neurčité záznamy nepovýšit na bezpečně neodeslané.

| Kontrolní bod | Povolený další krok | Pád nebo zrušení |
|---|---|---|
| Rezervace a příprava bez přenosu | Ověřit všechny řádky, stejnou účinnou epochu, vlastníka, cenu a skutečný obsah. | Zákaz ruší celý upload. Zrušení uvolní nevyužitou rezervaci. Technická chyba bez přenosu dovolí nové potvrzení. |
| Záměr uploadu uložen těsně před přenosem | Poslední kontrola platnosti, odeslání, trvalé uložení ID souboru. | Za běhu je doložené odmítnutí před přenosem `NotSent`. Po pádu bez důkazu o skutečném stavu zachovat nejistotu. Při známém ID uklidit soubor. |
| Soubor známý | Bezprostřední i obnovené pokračování volají tutéž kontrolu celku před vytvořením úlohy. | Při zákazu, odvolání nebo zrušení úlohu nezaložit, odstranit známý soubor, zachovat důkaz již proběhlého přenosu. |
| Záměr vytvoření úlohy, přijetí nebo ztracená odpověď | Při známém ID dotazovat stav, při žádosti o zrušení zastavit další nové operace a dořešit závod s potvrzením. | Při nejistotě neopakovat upload ani založení úlohy. Oddělit rezervaci ceny, jednotlivé výsledky a povinný úklid. |
| Uložené výsledky | Párovat a vyúčtovat právě jednou, včetně částečných a zrušených. | Opakovat pouze bezpečné načtení chybějícího stavu nebo úklid. Selhání úklidu neznamená nové volání modelu. |

Potvrzený příkaz ke zrušení uložit i při rozpracovaném kroku. Odpojení klienta není trvalý příkaz ke zrušení. Ztráta přístupového práva neuděluje nové právo na stažení výsledků ani odstranění cizích souborů. Pro neproveditelný úklid evidovat konkrétního vlastníka nápravy a další kontrolu. Pouhé stáří rozpracované pozice není důkazem doručení.

## 6. Rozsah změny

Zachovat současné hranice v [mapě odpovědností](../../../codex/bundles/inference-firewall/architecture/01-csharp-boundary-map.md). V první iteraci nepřidávat nový broker, distribuovanou frontu s texty ani vlastní proxy imitující dávkový protokol. Pokud test se skutečným ovladačem nenajde přínos, nepovolovat pro něj čekací okno. Příslušná konfigurace může být kvalifikována pro jednotlivé přenosy. Podpora živých dávek je samostatné tvrzení s vlastním důkazem.
