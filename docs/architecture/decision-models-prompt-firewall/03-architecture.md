# 3. Rozhodovací modely, architektura a kritická revize

[Plán](README.md) · [Data a měření](02-evaluation.md) · [Firewall](04-firewall.md) · [Ověření](06-delivery.md)

## Rozhodnutí o hranicích

Navrhuji jeden nezávislý způsob vyvolání rozhodnutí. Výběr akce vlastní volající. Tatáž pravděpodobnost může ve workflow vybrat větev, v experimentu vstoupit do metriky a ve firewallu zastavit předání dat. Výsledek nikdy neuděluje oprávnění.

```mermaid
flowchart TD
    G["Prompt Gallery · vydané verze a sady"] --> E["Vyhodnocení a porovnání"]
    G --> Q["Připnutá definice otázky"]
    E --> D["Rozhodovací služba"]
    E --> L["Běžná inference"]
    Q --> D
    A["Agent, chat, API, workflow, proces"] --> F{"Pravidla pro tento vstup"}
    F -->|bez shody| X["Původní vykonání"]
    F -->|kontrola| D
    D --> N["Nativní ovladač providera"]
    D --> L
    D --> S["Lokální klasifikátor"]
    D --> O["Typovaný výsledek"]
    O --> P{"Akce podle pravidla"}
    P -->|povoleno| X
    P -->|odepřeno| R["Bezpečná odpověď"]
    X -->|výslovná rozhodovací úloha| D
    O --> B["Výsledek úlohy, větev nebo metrika"]
```

Šipky vyjadřují možné cesty. Jedno volání má vždy konkrétní účel i příjemce výsledku. Kontrola vlastního vstupu detektoru se znovu nespustí. Vypnutá větev neřeší žádné závislosti na datech či modelu.

| Vlastník | Doplnit | Zachovat hranici |
|---|---|---|
| Prompts, Prompts.Contracts, Prompts.UI | Autorství, vydávání, přílohy, testovací sady, definice otázek, zobrazení běhů a anotace | Jediný zapisovatel promptů, oddělená data pro výběr a pro hodnocení. UI přijímá prezentační modely. |
| Aplikační vrstva vyhodnocení | Sestavení plánu pokusů, omezená fronta, rozpočty, pokračování, agregace a přepočet | Začít jako oddělená část modulu s malými čtecími a vykonávacími porty. Prompts nezíská referenci na konkrétního providera ani procesy. |
| Společné typy a volání | Úzké neutrální kontrakty mezi volajícími a službou. Při nemožnosti jednosměrných referencí použít malou samostatnou knihovnu kontraktů podle [mapy modulů](../modules.md). | Žádné DTO výrobce, EF ani UI. Procesní kontrakty drží jen vlastní typované reference a výstup. Překlad v RuntimeIntegration. Nerozšiřovat SharedKernel o produktová pravidla. |
| AgentFramework.Models, Providers, ProviderManagement | Schopnosti modelu a konkrétního přenosu, vyjednání, konfigurace, ovladače, účtování a omezení | Rozšířit současný provider runtime. Oddělit nativní rozhodování od volání chatu. Katalog poskytuje metadata, nerozhoduje o důvěryhodnosti vstupu. |
| Aplikační služba rozhodování | Ověřit otázky a data, vybrat explicitní adaptér, koordinovat schválené stupně a ověřit odpověď | Jeden kontrakt pro skutečně zaměnitelné metody. Žádná agentní relace, paměť, nástroje ani automatický výběr náhradního providera. |
| Workspace a vlastníci jednotlivých vstupů | Pravidla, jejich verze, oprávnění, náhled, načtení účinné konfigurace, audit a uplatnění verdiktu | Aplikační politika je nezávislá na Blazoru a HTTP. Každý vlastník dodává ověřený kontext. Uložená volba uživatele není důkaz oprávnění. |
| Web a Composition | Mapování tras, autentizace, bezpečné chyby, závislosti a životnost úloh | Tenké adaptéry. Storage, PostgreSQL a tajemství přes současné vlastníky. Žádné povinné procesy ani nativní knihovny kvůli vypnuté funkci. |

Před přidáním projektu zkontrolovat vyhodnocené reference. Preferovat existující vrstvu Models pro údaje o provideru a neutrální kontrakt pro rozhodovací typy. Katalog vydá hodnoty přes čtecí port, volající z nich připraví neměnný vstup. Služba rozhodování nepotřebuje přístup k EF Galerie. Vystavit samostatné rozhraní jen tam, kde jde o jinou implementaci, oprávnění nebo životnost.

## Kontrakt rozhodnutí

| Část | Návrh |
|---|---|
| Zadání | Verze formátu, ID operace a revize, seřazená data (text, JSON, podporovaný obrázek), jedna či více otázek se stabilními ID. Pokyny a kritéria tvoří oddělená pole. Rozměry, délky a počet otázek ověřit před frontou. |
| Otázka | Uzavřená množina typů `Predicate` s popisem pravdy a nepravdy, `Choice` s popsanými možnostmi, `Score` s uspořádanými úrovněmi. Při překladu do protokolu zachovat význam i pořadí a uložit mapu ID. |
| Cíl | Přesný profil, identita modelu a operace nebo verze lokální metody, kompatibilní vstupy, efektivní parametry, čas a kvóta. Dostupnost ceny a právo předání jsou oddělené kontroly. |
| Kontext | Server dodá ověřeného volajícího, profil s generací, původ, účel, rozsah projektu a vazbu na původní operaci. Tyto údaje nelze získat z textu ani převzít jako důvěryhodná pole veřejného požadavku. |
| Odpověď | Pro každé ID právě jedna odpověď správného typu, případně vědomé „nelze rozhodnout“. Pravděpodobnost v [0,1], povolené ID volby nebo konečné číslo v rozsahu úrovní. Volitelně rozdělení, stupnice, původ a kalibrace. |
| Ukončení | Rozlišit platný výsledek, nejistotu, odmítnutí providerem, neúplný nebo neplatný obsah, nepodporovanou úlohu, překročení limitu, nedostupnost, zrušení a neznámý stav po odeslání. Zvlášť pokusy, cena, tokeny a doby. |

Při neznámém, chybějícím či duplicitním ID, nepovolené volbě, hodnotě mimo škálu nebo nekonzistentním rozdělení vrátit chybu kontraktu. Kontrolovat i duplicity při čtení JSON před převodem na slovník. Toleranci součtu pravděpodobností stanovit podle přesnosti protokolu. Nepřijímat první řádek volného textu. V první verzi odmítnout celý nekonzistentní výsledek více otázek. Porovnání se stejnými otázkami nad jedním vstupem není dávkou nezávislých vstupů.

### Cíle a protokoly ověřené pro návrh

| Cíl | Překlad a omezení |
|---|---|
| [Ollama Decision](https://docs.ollama.com/capabilities/decision) | `POST /v1/systemone`, `state` a slovník `questions`, kritéria, případně `images`. `noul` odpovídá pravděpodobnosti, `choice` výběru, `score` váženému indexu. Číst odpovědi podle klíče, zachovat distribuční údaje a spotřebu. Ověřit podporu obrázků pro konkrétní model. |
| [OpenAI Decisions](https://developers.openai.com/api/docs/guides/decisions) | `POST /v1/decisions`, `input` a seznam pojmenovaných otázek `predicate`, `choice`, `score`. Odpovědi párovat podle jména, nezávisle na pořadí. Text, JSON a obrázky podle kontraktu. Dokumentace v době návrhu uvádí `gpt-6-luna`. Dostupnost na účtu se musí ověřit zvlášť. |
| [Strukturovaný chat](https://developers.openai.com/api/docs/guides/structured-outputs) | Explicitní další kandidát přes [ILlmInvocationPort](../../../src/MAF/Common/CanDoItAll.AgentFramework.Llm.Abstractions/LlmInvocationContracts.cs), samostatná instrukce, datová zpráva a omezené schéma. Doplnit důkaz úplného ukončení a odmítnutí tam, kde se dnes ztrácí. Sebehodnocení modelu nesmí nahradit kalibrované skóre. |
| Lokální metoda | Jednoduchá deterministická pravidla a základní klasifikátor jako měřítko, Semantic a vektorové prototypy jako další kandidáti, vlastní natrénovaný model přes explicitní verzi artefaktu a mapy tříd. Oddělit trénink od provozu. |

V kontrolovaném prostředí `ollama list`, `ollama show` a lokální `/api/show` potvrdily Ollama 0.40.24, `nemotron-3.5-decision:8b`, krátké ID `a01f9cae4622`, 8,9 GB na disku a schopnost `decision`. [Karta modelu](https://registry.ollama.com/library/nemotron-3.5-decision%3A8b) uvádí textový vstup. Tato zjištění slouží pouze k přípravě ověřovacího scénáře. Nebyl načten model, změřena spotřeba VRAM ani provedena inference. Žádný název modelu nesmí podmiňovat obchodní logiku.

### Výběr modelu a ochrana existujících profilů

1. Zachovat registr [profilů](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/Administration/DatabaseProviderProfileRegistry.cs), [modely](../../../src/MAF/Common/CanDoItAll.AgentFramework.Models/Providers/ProviderModels.cs) a [vyjednání parametrů](../provider-model-parameter-negotiation.md). Doplnit podporované operace u konkrétní dvojice profil a model včetně původu, protokolu, vstupů, času ověření a revize. Oddělit nativní rozhodnutí, chat se schématem, obrázek na vstupu i generování obrázku. Model může zvládat několik operací.
2. Zpětná kompatibilita znamená žádnou novou rozhodovací volbu pro neověřený starý záznam. Stávající chatové vazby nepřepsat. Při zjištění neslučitelnosti zobrazit dotčené použití, vyžádat opravu a zabránit nesprávnému volání. Nepřevádět celý profil na jediný účel.
3. [Ollama driver](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/OllamaProviderDriver.cs) dnes získává seznam přes `api/tags`. Na vyžádání dohledat metadata vybraných modelů přes `api/show` s omezeným souběhem a cache podle serveru, identity modelu a digestu. Změna základní adresy, modelu, přihlašovacího kontextu či publikace invaliduje nález. Neprovádět nákladný test při startu.
4. Ruční zákaz vždy platí. Ruční volba typu a protokolu umožní neznámý kompatibilní model ověřit. Známé modely v aktualizovatelném katalogu pouze napovídají. Při rozporu vyžádat explicitní test, nezvyšovat práva, nepovolit protokol nepodporovaný ovladačem. Uložit výsledek testu pro konkrétní operaci.
5. Vynutit [publikovanou podmnožinu](../../shared-providers.md) a její revizi. Chybí-li vyjednaný protokol u importovaného cíle, označit nativní rozhodování jako nedostupné. Případné rozšíření relay vydat jako samostatně verzovanou schopnost s kompatibilitou starých klientů, schváleným předáním a účtováním. Lokální proxy může mít vzdálený cíl, viz [cloud přes Ollama](https://docs.ollama.com/capabilities/decision). Loopback ani značka providera nejsou dostačující důkaz lokálního zpracování.
6. Pro nativní volání přidat samostatnou operaci do provider runtime včetně protokolu, limitů, [cen](../../provider-capability-and-pricing.md), historie, rušení a měření. Neposílat chatové parametry, streaming nebo nástroje. Pro strukturovaný chat prověřit existující [opakování prázdné odpovědi](../../../src/MAF/Common/CanDoItAll.AgentFramework.Llm.ProviderRuntime/ProviderBackedLlmInvocationAdapter.cs). Pro měření nastavit explicitní počet pokusů a zachytit každý z nich.

### Semantic, ML a levnější postupy

Sousední `CanDoItAll.AgentFramework.SemanticCompletion` v revizi `644da9e` má `SemanticClassifier<TLabel>` s výčtovými třídami, katalogem frází, prahem, odstupem a kontrolními pravidly. Třídy původního posuzování dokončení práce mají odlišný význam. Pro první pokus použít pevné třídy firewallu. Ověřit rozdíl dvou nejlepších frází i pokud patří stejné třídě, náklady porovnání všech kandidátů a vliv jazyka. Ze slabé shody neodvozovat bezpečnost.

[Architektonický test CP001](../../../tests/Memory/CanDoItAll.Memory.Tests/HostCompositionDependencyRemovalTests.cs) brání přímé vazbě základního hostu na tento ovladač. Prověřit volitelný adaptér na hranici Integration s kompatibilní vydanou verzí balíčku a kontrolou závislostí publikovaného hostu. Pokud nelze udržet čistý základ, provozovat adaptér odděleně jako explicitně nakonfigurovanou službu. Žádné automatické stažení, změna sousedního repozitáře nebo oslabení testu.

Pro vektory uložit verzi embeddingu, předzpracování, dimenzi, metriku a prototypy pouze z trénovacího oddílu. Pro lehký učený model začít reprodukovatelnou textovou klasifikací na CPU. Export → trénink mimo webový proces → revize artefaktu a původu → ověření formátu, limitů a mapy tříd → kalibrace → porovnání → explicitní aktivace. Nepřijímat spustitelný kód v sadě. Kaskáda smí mít nejdříve dva výslovně povolené stupně, pravidlo eskalace, jeden společný deadline a strop ceny. Měřit i případy mylně ukončené levnou metodou.

## Veřejné rozhraní enginu

Navrhované skupiny v hlavním [mapování API](../../../src/App/CanDoItAll.Web/Api/ApiEndpointRouteBuilderExtensions.cs) jsou předmětem návrhu. Nemění dnešní kontrakt.

| Oblast | Navržené operace | Zvláštní podmínka |
|---|---|---|
| `/api/prompt-gallery` | Podzdroje pro otázky, sady, vydání, soubory, náhled importu, potvrzení a export | Stránkování, omezení velikosti, původní revize a ID operace. Oddělit přístup ke klíči. |
| `/api/evaluations` | Zkontrolovat plán, spustit, číst stav a stránku výsledků, přerušit, pokračovat, porovnat, vydat nové hodnocení | Start vrací 202 a odkaz na stav. Čtení souhrnu, obsahu, export a utrácení mají vlastní pravidla. |
| `POST /api/decisions` | Synchronní inference vrátí 200 a pojmenované odpovědi s metadaty, čtení výsledku přes ID operace. Pro víc vstupů asynchronní `/api/decisions/jobs` nad stejnou frontou. | Vlastní právo k inferenci a cíli. Výslovně omezit jednorázové otázky. Žádná volná URL, API klíč, přepínač důvěry či právo upravovat firewall. |
| `/api/prompt-firewall` | Čtení oprávněné konfigurace, koncept, náhled shod, test, vydání a obnova jako nová revize, audit | Samostatná správa. Test s modelem má jiná práva i cenu než výpočet shod. Žádný veřejný parametr pro přeskočení kontroly. |

Příklad přijetí `POST /api/decisions`. Klient pošle ID operace, zvolený povolený cíl a revizi definice „Třídění podání“ s datovým polem `text`. Odpověď pro otázku `category` vrátí jednu z voleb `billing` a `support` a pro `urgent` pravděpodobnost. Workflow mapuje hodnoty na existující hrany. Tatáž služba přes API nespustí žádný navazující krok.

- Nejprve autentizace, autorizace operace, objektu, dat a cíle. Poté ověřit již přijatou operaci podle původní identity, oddílu a otisku. Stejnou odpověď číst pouze při stále platném přístupu. Jiný obsah pod stejným ID znamená konflikt. U nového požadavku validovat, uplatnit firewall, vyhradit rozpočet a spustit. Neurčitý výsledek po timeoutu vyžaduje dohledání, pak vědomé nové zadání.
- U nových tras použít 400 pro formát, 401/403 či skryté 404 podle dnešní autority, 409 pro konflikt, 413 pro velikost, 422 pro neslučitelný vstup, 429 pro kvótu, 502 pro chybnou odpověď upstream a 503/504 pro nedostupnost nebo deadline. Rozlišit kódy i při stejném HTTP stavu. Pro stávající proudy použít jejich chybovou obálku.
- Ve [Shared hostu](../../../src/App/CanDoItAll.Web/Collaboration/SharedWebEndpoints.cs) se hlavní API nemapuje automaticky. Zachovat uzavřený seznam. Správce používá oprávněné hostitelské služby. Pokud nabízí samostatnou rozhodovací inferenci klientům Shared, vystavit výslovně povolenou operaci se samostatným scope a kontrolou publikace, otestovat vypnutý i zapnutý stav. Správu z běžné provider publikace nikdy neodvozovat.
- Popsat kontrakt pomocí stávajícího mechanismu metadat [OpenAPI](../api-documentation.md). Testovat serializaci, skutečné mapování a oprávnění. Při implementaci připravit navazující aktualizaci snímku a klientů SharedInfo zvlášť.

## Workflow a procesy

**Workflow.** Dnes [editor](../../../src/UI/CanDoItAll.AgentFramework.WorkflowAuthoring.UI/WorkflowCanvasSurface.razor) již umožňuje přepsat profil i model u `LlmCall`. [Katalog větvení](../../../src/UI/CanDoItAll.AgentFramework.WorkflowAuthoring.UI/WorkflowCanvasModels.cs) připravuje Triage a StrictLogic. Zachovat obě funkce.

1. Přidat volitelné typované nastavení rozhodovacího volání do [definice komponenty a jejího použití](../../../src/MAF/Common/CanDoItAll.AgentFramework.Models/Workflows/WorkflowModels.cs). Při absenci pole zachovat přesně starý přenos, otisk a chování. Výchozí nové pole při serializaci staré definice vynechat, i přidané `null` mění otisk JSON. Kombinaci režimu se starým nekompatibilním přepsáním odmítnout. Rozšířit kontrolu [kompatibility](../../../src/MAF/Workflows/CanDoItAll.AgentFramework.Workflows.Core/WorkflowProviderCompatibilityService.cs) o operaci, cílový model, přílohy, cenu a přesný výstup.
2. Připnout vydané otázky, vybrané vstupní cesty, účinný model a výstupní mapování při publikaci. Při náhledu vytvořit samostatný neměnný snímek konceptu. Pro rozhodnutí nepoužít automatický výběr prvního chatu ani `BuildPrompt` nad celým payloadem v [invokeru](../../../src/MAF/Workflows/CanDoItAll.AgentFramework.Workflows.Runtime/WorkflowLlmComponentInvoker.cs).
3. [Ověření předání](../../../src/MAF/Workflows/CanDoItAll.AgentFramework.Workflows.Runtime/WorkflowProviderInputAdmission.cs) kontroluje původní `PayloadJson`, definici, výskyt uzlu a zdroj. Zachovat je před výběrem částí pro konkrétní cíl, včetně detektoru. Přidat samostatné oprávnění cíle, znovu ověřit po čekání. Chybějící původ nebo zakázané předání jsou důvod k zastavení.
4. Vrátit malý typovaný výstup a explicitně povolené odkazy. Nad ním využít současné podmínky a switch. Před vydáním ověřit úplnost, nepřekrývání intervalů a chování hraničních hodnot. Nejistota smí vést jen na výslovnou větev, chyba nesmí skončit ve výchozí větvi. Nákladné pokračování získá původní data jen schválenou vazbou.

**Proces.** `ProcessDefinitionStepKind.Decision` je již význam kroku. `DecisionDataPolicy` řídí konzistenci podkladů. [Stávající chráněný kontrakt](../../../src/Processes/CanDoItAll.Processes.Application/ProcessDecisionSingleActivityAdmission.cs) nepovoluje větve ani artefakty. Model k němu nelze prostě připojit.

1. Navrhnout volitelnou vykonávací vazbu pro čisté rozhodnutí s konkrétní metodou, vstupem, verzí otázky a mapou výsledků. Zachovat současnou lidskou, agentní a workflow variantu. Zatím odmítnout kombinaci s povinným nástrojem, schválením, artefaktem, podprocesem či neslučitelným kontraktem konzistence. Vysvětlit konflikt při editaci i kontrole před spuštěním.
2. Vytvořit krok včetně vazby jediným `ProcessAuthoringCanvasPatch` přes `ProcessCanvasAuthoringAdapter`. Pozdější editace využije `ProcessStepAuthoringAdapter`. Obě cesty musí zachovat vazbu přes `ProcessAuthoringCodec` a `ProcessExecutableDefinitionResolver` až do přiřazení běhu. Respektovat [autoritu definice](../processes-authoring-pc3.md) a [výběr při spuštění](../processes-integration-pc4.md) v HTTP, Workbenchi i podprocesu.
3. V `RuntimeIntegration` obsloužit explicitní vazbu až po přidělení práva vykonat krok. Vynechat automatické přesměrování agenta přes [stávající pravidla volby providera](../../../src/Modules/CanDoItAll.Modules.Processes/Services/RuntimeIntegration/ProcessExecutionProviderSelectionPolicy.cs). Vrátit řádný výsledek kroku, vyžadovat [právě jeden shodný výsledek větve](../../../src/Modules/CanDoItAll.Modules.Processes/Services/RuntimeIntegration/ProcessBranchOutcomeResolver.cs). Samotný text modelu nestačí. Při neplatném výsledku nepokračovat.
4. Před dokončením ověřit dosud platné přidělení, stav rodiče a zrušení. Zachovat účetnictví, důkaz výsledku, obnovu a jediný zápis větve. Schválení člověkem je stále oddělená akce. Více uzlů lze provést přes existující [workflow krok](../../../src/Modules/CanDoItAll.Modules.Processes/Services/RuntimeIntegration/WorkflowProcessStepExecutor.cs) pouze s úplným vloženým `ProcessStepOutcome`. Tento adaptér odmítá zkrácený nebo externí výsledek, procesní artefakt, podproces i potvrzení nástroje. Artefakt nebo schválení svěřit samostatnému navazujícímu kroku.

## Kritická revize výkonu a provozu

| Riziko v návrhu | Opatření a podmínka přijetí |
|---|---|
| Dvojí čekání na tentýž slot providera | [Balancer](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Batching/ProviderBatchJobBalancer.cs) a běžné runtime volání mohou každý držet slot. Jediný vlastník rezervace, žádné vnořené vyvolání stejného poolu. Ověřit souběh 1 i zrušení čekajícího. |
| Chybná interpretace dávky | Balancer rozděluje práci mezi cíle. Nejprve rozvinout matici případ × kandidát × opakování, potom seskupit shodný cíl, operaci, účel, datovou hranici a parametry. Balancer klíčuje výběr podle ID profilu a vytváří úlohu na každou položku. Pro dva modely stejného profilu použít oddělené omezené bloky. Nedržet úlohu v paměti pro každý řádek. |
| Záměna paralelismu za nativní batch | [Lokální dispatcher](../../../src/MAF/Common/CanDoItAll.AgentFramework.ProviderPipelines/ProviderLocalBatchDispatcher.cs) použít jen s ověřenou dávkovou schopností ovladače. Jinak řízené jednotlivé požadavky. U nativní dávky limit položek, tokenů, paměti a čekání podle nejbližšího deadline. Hub ukládá první pravidla a callback pro daný klíč. Zahrnout generaci a datovou hranici, nezachytit uživatele do společného callbacku a vyřadit neplatné fronty. Neslepovat různé prompty do jednoho vstupu. |
| Asynchronní placená dávka zdržuje uživatele | [OpenAI Batch](https://developers.openai.com/api/docs/guides/batch) je pro offline práci. Ve výčtu podporovaných tras v době návrhu chybí `/v1/decisions`. Začít podporovanou trasou běžné inference. Uložit ID úlohy, souboru a položky, párovat mimo pořadí, načíst dílčí úspěchy a expirace, uklidit vzdálené soubory. Neslibovat úsporu bez ceny konkrétní operace. |
| Jeden GPU obsluhuje několik profilů | [Dnešní klíč](../../../src/MAF/Common/CanDoItAll.AgentFramework.Models/Providers/ProviderDispatchModels.cs) nekryje sdílenou fyzickou paměť. Přidat volitelnou skupinu zdrojů podle skutečného backendu. Na 16GB stroji začít jedním náročným voláním, odděleně měřit střídání a souběh. Zohlednit KV cache, délku kontextu, ostatní služby a první token hlavní práce. |
| Zahlcení serveru, front nebo blokovaných spojení | Omezená fronta dle profilu a aktéra, rezervovaná interaktivní kapacita a férové minimum offline. Žádné držení DB transakce, oprávnění k zápisu nebo slotu hlavního modelu přes čekání na detektor. Vynutit společné pořadí rezervací, timeout od zařazení, uvolnění při zrušení a omezenou reakci na 429. |
| Restart a opakovaná platba | Použít trvalý PostgreSQL záznam pozice, vlastníka práce s expirací a pokusu před odesláním. Potvrdit výsledek před posunem kontrolního bodu. Po ztrátě odpovědi dohledat stav, jinak nechat neznámý. Žádný příslib právě jednoho vzdáleného odeslání bez podpory providera. |
| Úzké hrdlo [historie](../../provider-request-history.md) a cen | Při dnešních výchozích hodnotách má projekce přes outbox teoretický strop 25 položek/s celkem a 5/s na zdroj. Sledovat stáří, délku a dopad dávky na interaktivní historii. Omezit přísun nebo upravit projekci na základě měření. Trvalý začátek pokusu nenahrazovat asynchronním logem. |
| Náklady při opakování a kaskádě | Vyhradit horní mez před platbou, započíst každý pokus i při poruše a uvolnit až po vypořádání. Tvrdý finanční limit s neznámou cenou znamená zákaz startu. U lokální metody účtovat její vlastní zdroje. |
| Růst tabulek, payloadů a náhledů | Indexovat profil, sadu a revizi, běh a stav práce, unikátní pozici a aktivní pravidla. Stránkovat kurzorem, načítat náhledy na vyžádání, výsledky agregovat postupně. Porovnat plán dotazů a paměť při 1k a 100k položkách, obnovit agregáty z položek. |
| Únik dat přes měření nebo sdílenou cache | Minimum dat, explicitní cíle a oddělená práva. Cache metadat a kompilovaných pravidel se váže na profil a generaci. V první verzi žádná sdílená cache verdiktů nad textem. Ověřit záměnu dvou profilů a únik v chybách. |
