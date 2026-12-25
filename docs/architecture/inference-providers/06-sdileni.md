# 6. Sdílené instance a poskytovatelé

[Rozhodnutí](README.md) · [Architektura](03-architektura.md) · [API](05-api.md) · [Testování](07-testovani.md)

**Podklad k revizi.** První část popisuje revizi `8da0b798c`. V2 níže je návrh pro společnou dodávku. Žádná z nových cest zatím není dostupná.

## Co se dnes skutečně sdílí

Rozlišujeme tři různé vazby mezi lidmi, instancemi a modely.

| Situace | Kdo odpovídá za provedení | Rozhodující identita |
|---|---|---|
| [Import poskytovatele](../../shared-providers.md) | Spotřebitel sestaví požadavek. Vydavatel smí zavolat vlastní službu. | Připojení ke zdroji, identita vzdálené instance, veřejná publikace a směrovací ID modelu. Pověření zdroje zůstává na serveru spotřebitele, klíč výrobce na serveru vydavatele. |
| [Import šablony agenta, Simple Chatu nebo workflow](../remote-instance-connections.md) | Vzniká samostatná místní definice. Její vlastník řeší další běh a výběr modelu. | Identita šablony a vydavatele, konkrétní vazby potvrzené při importu. Oprávnění číst šablonu nedává právo k inferenci. |
| [Přiřazený agent ve sdíleném pracovním prostoru](../../../src/App/CanDoItAll.Web/Collaboration/SharedProjectAssistant.cs) | Hostitel spravuje agenta i přístup ke konverzaci. Může sám používat importovaný profil. | Přihlášený uživatel, životnost projektu, aktuální přiřazení a oprávnění. Na další instanci se uživatel nepřihlašuje automaticky pod stejnou identitou. |

[Registr vzdálených instancí](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/RemoteInstanceRegistry.cs) a dialog zdrojů využívají stejný záznam. Založení spojení, výběr publikace, povolení služby a přidělení agenta zůstanou samostatné akce.

### Dnešní hranice v1

1. [Publikace](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/ProviderSharePublicationConfiguration.cs) má unikátní vazbu na profil, veřejné ID, příznak zveřejnění a revizi zápisu. Nemá vlastní seznam povolených úkonů. [Výběr publikovatelných modelů](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/SharedProviderPublicationEligibilityPolicy.cs) čte metadata profilu a stejnou sadu schopností připojí ke každému způsobilému modelu. Vyřadí modely určené jen pro rozhodování, importované profily a nepodporované kombinace.
2. [Produkční adaptéry](../../../src/Integration/CanDoItAll.SharedProviders.Http/SharedProviderRelaySupportCatalog.cs) dovolují OpenAI pro chat nebo generování, Ollamu pro chat, ComfyUI pro generování. Vision je vlastnost podporovaného chatového požadavku. Sdílená Ollama ji dnes v adaptéru nemá. Chybí samostatné rozhodování, editace obrázků i zvuk. [Pravidlo rozhodování](../../../src/MAF/Common/CanDoItAll.AgentFramework.Models/Providers/DecisionModelPolicy.cs#L101) importované profily navíc odmítá.
3. [Katalog 1.1 a kompatibilní cesty](../../../src/Integration/CanDoItAll.SharedProviders.Abstractions/SharedProviderProtocol.cs) používají [směrovací ID `sp1.`](../../../src/Integration/CanDoItAll.SharedProviders.Abstractions/SharedProviderRoutingModelIdCodec.cs) podle publikace a modelu. [Projekce](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/SharedProviderCatalogProjection.cs#L169) vybírá první způsobilý model jako výchozí. [Synchronizace](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/SharedProviderSourceSyncService.cs) sleduje instanci a ETag. [Import](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/SharedProviderImport.cs) nese jediný účel, přenos, výchozí model a uloženou podobu publikace.
4. [Sestavení profilu](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/SharedProviderRuntimeProfileMaterializer.cs#L128) používá pro import společnou kompatibilní podobu OpenAI a část příznaků vyžaduje u všech modelů. [Mapování](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/SharedProviderProfileMapper.cs) omezí modely na import, nastaví síťovou politiku a token zdroje. Rozšíření jediného příznaku na celém profilu by ztratilo rozdíly mezi modely.
5. [Osobní hostitel](../../../src/App/CanDoItAll.Web/Api/ApiServiceCollectionExtensions.cs#L191) při zapnuté autorizaci připouští také obecné `api`. [Sdílený hostitel](../../../src/App/CanDoItAll.Web/Collaboration/SharedWebEndpoints.cs#L98) vyžaduje `EnableSharedProviderApi`, zapnuté autorizované API, HTTPS a zvláštní rozsahy `api.shared-providers.catalog.read` nebo `api.shared-providers.invoke`. Přihlášení do webu nestačí. Publikování a výběr importů jsou aplikační operace. Do těchto pěti veřejných cest nepatří vzdálená správa ani čtení historie.

## Návrh důvěry a oprávnění

**Privátní** znamená, že uživatel s právem spravovat důvěru na této instanci danému poskytovateli důvěřuje. Firemní služba může uvnitř používat jiného dodavatele. Aplikace se nepokouší dovodit důvěru z adresy, druhu ovladače ani směrování za firemní bránou.

Dnes se `IsPrivateProvider` přenáší z vydavatelovy [konfigurace](../../../src/MAF/Common/CanDoItAll.AgentFramework.Models/Providers/ProviderPricingModels.cs#L238) přes katalog do importovaného profilu. V nové správě zobrazit **označení od vydavatele**, **místní volbu** a **výslednou klasifikaci**. Uložit režim, aktéra, čas, revizi a vazbu na konkrétní zdroj, instanci a publikaci. Synchronizace smí měnit údaj vydavatele. Místní režim zůstává stejný.

| Místní volba | Zdroj je privátní | Zdroj je externí | Zdroj neuvádí klasifikaci |
|---|---|---|---|
| Převzít od vydavatele | Privátní | Externí | Nevyřešeno |
| Privátní | Privátní | Privátní | Privátní |
| Externí | Externí | Externí | Externí |

Tabulka předpokládá platnou identitu a oprávnění. Chybějící spojení, odebraná publikace či neplatné pověření nadále omezují použití bez ohledu na klasifikaci. Uživatel s právem importu uvidí předvolenou možnost Převzít od vydavatele. Oprávněný správce ji potvrdí jednou při schválení této publikace, bez ručního nastavování každého modelu.

- Staré označení zachovat pro zobrazení a historii. Před použitím převzatého údaje pro nové omezení **Pouze privátní** potvrdit důvěru v klasifikaci této publikace nebo zvolit místní hodnotu. Dosavadní běhy bez tohoto omezení tím nejsou podmíněny.
- Při převzetí respektovat změny zdroje oběma směry. Přechod na Externí nebo nevyřešený stav ihned po zjištění vyloučí službu z omezených voleb. Ve v2 musí vydavatel před zpracováním ověřit očekávanou revizi klasifikace i u staršího pohledu spotřebitele. Přechod na Privátní může službu zařadit do filtru, sám nic neaktivuje. V1 neumí vynutit čerstvou klasifikaci pro již zahájený přenos. Tam, kde je nutné vynucení přímo na zdroji, vyžadovat v2.
- Změna názvu, cen nebo pořadí důvěru neruší. Při změně cílové adresy, účtu či identity zdroje pozastavit použití a vyžádat nové ověření. Rotace tokenu zruší stará oprávnění běžících požadavků. Obnovení stejné identity nesmí rozšířit povolený výběr.
- **Pouze privátní** připouští schválenou firemní publikaci. Stávající výslovný požadavek na provedení přímo na místním hostiteli (`RequireLocal`) vzdálená publikace nesplňuje. [Povolení cílové sítě](../../../src/Integration/CanDoItAll.SharedProviders.Http/SharedProviderSourceUriPolicy.cs), autentizace a pravidla pro přístup k obsahu zůstávají samostatné.
- Spotřebitel hlídá příjemce, které sám volá, včetně vlastních kontrolních modelů. Uvnitř důvěryhodné služby uplatňuje vydavatel vlastní pravidla. Uživateli neslibovat fyzické umístění výpočtu. Přiřazený uživatel smí použít schválenou službu v rozsahu přidělení. Nemůže změnit důvěru, síťovou politiku ani získat token.

## V2 od publikace po výběr služby

**Příklad.** Firemní instance povolí na jednom účtu chat, analýzu obrázků, STT a TTS. Oddělení zveřejní jen STT a analýzu. Na druhém počítači vlastník importuje obě služby a označí poskytovatele jako privátní. Agent i workflow jej nabídnou pro analýzu. Agent může použít firemní přepis a pro předčítání vybrat vlastní Piper. Pozdější přidání TTS vyžaduje změnu publikace, oprávnění a místní povolení. Uložená volba Piper se nezmění.

1. **Vydavatel.** Zachovat jednu publikaci a její `PublicId`. Přidat verzovaný výběr po službách, operacích, protokolech a modelech. Omezit i hlasy, formáty, režim přenosu a limity. Povolovat jen průnik platného profilu a dostupného přenosového adaptéru. Zabránit opětovnému publikování importu. Každá změna ukáže dosah před potvrzením.
2. **Pověření.** Pro v2 ponechat přesný `api.shared-providers.catalog.read` a navrhuji nový přesný `api.shared-providers.v2.invoke`. Vyžadovat zapnutou autorizaci na obou typech vydavatele. Viditelnost a spuštění omezit i přiřazením publikace a povolených služeb a modelů konkrétní spravované identitě. Starý obecný i původní vyvolávací token v2 sám neotevře. Ověřit také vydání, obnovu a odvolání tokenů. Katalog určený jen ke čtení nezpřístupní test.
3. **Katalog.** Vrátit pouze dostupnou projekci s identitou instance, publikace, veřejnou revizí, stabilním veřejným ID služby a neprůhledným ID modelu uvnitř služby. Pro každý model uvést podporované parametry, veřejný stav, známé ceny a případné vyřazení. Výchozí model je volitelný pro jednotlivou službu. Zakázat odvození z pořadí. Zahrnout verzi reprezentace a oprávnění do oddělení mezipaměti i kontroly ETag. Nevystavovat místní ID, URL výrobce ani klíče.
4. **Spotřebitel.** Uložit vzdálenou projekci a místní povolenou podmnožinu odděleně. Synchronizace může okamžitě zúžit použití. Novinky pouze nabídne. [Zachovat identitu importu](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/SharedProviderReconciliationPlanner.cs) a lokální ID profilu. Neúplný výpis nepoužívat jako důkaz smazání. Zneplatněná operace zůstane viditelná v editoru vlastníka a průvodci opravami.
5. **Výběr.** Společný výběr postupuje podle [pravidel služeb](03-architektura.md). Importovaný ovladač používá typovaný meziserverový protokol. Ovladač výrobce a rozhodnutí o použití jeho protokolu zůstávají u vydavatele. U šablon přenášet požadavky po funkcích a veřejnou preferenci bez oprávnění, klíčů či místního příznaku důvěry. Při chybějící službě umožnit ruční náhradu nebo výslovné vypnutí volitelné funkce. Před uložením znovu ověřit vazby každého kroku.

### Co se stane při změně služby

| Změna | Dopad na spotřebitele |
|---|---|
| Stejný model nově podporuje další funkci | Po synchronizaci nabídnout novou položku k povolení. Původní oprávnění a volby zůstávají stejné. |
| Uživatel v místní správě vypne přepis | Ukončit dotčené přenosy, ostatní služby téhož připojení ponechat aktivní. Změna se nepropíše vydavateli ani jiným odběratelům. |
| Vydavatel odebere oprávnění ke konkrétnímu modelu | Zastavit další použití přímo na vydavateli i před další synchronizací klienta. Příští požadavek se starou revizí odmítnout. Neprozradit názvy dalších modelů. |
| Zdroj vrátí jinou identitu instance | Zachovat původní import a jeho vazby jako nedostupné. Novou instanci zavést odděleně a její nabídku znovu schválit. |
| Model přestane být dostupný | Průvodce otevře místní výběr kompatibilní náhrady. Příčinu ve zveřejněné konfiguraci opravuje oprávněná osoba u vydavatele. |

### Když internet vypadne jen na jedné straně

Z pohledu B je A vždy samostatný cíl. „Na tomto hostiteli“ u A se při importu do B nepřebírá. Při doložené místní trase a dostupnosti cíle A bez internetu může B nabídnout službu v režimu Bez internetu. Pokud B dosáhne na A přes LAN, ale A předává zpracování veřejnému výrobci, výpočet nadále vyžaduje internet. To platí i tehdy, když A sama internet právě má. Značka Privátní přitom může být zcela správná.

- Oddělit možnost spojení B → A, schopnost dokončení A → model a získání výsledku A → B. U audia rozlišit HTTP a spojení WSS. U obrázků zahrnout stažení výstupu. Katalogový údaj o umístění je vztažený k vydavateli a u spotřebitele vyžaduje přepočet.
- V1 zachovat [současný formát revize](../../../src/Integration/CanDoItAll.SharedProviders.Abstractions/SharedProviderCanonicalRevision.cs#L71) včetně zdravotního stavu. Bez údajů o konkrétní službě uvést neověřeno. Ve v2 zahrnout do revize konfigurace oprávnění, klasifikaci a prohlášení o nasazení. Krátkodobá dostupnost se mění odděleně. Úspěch `304` potvrzuje aktuálnost katalogu, jeho platnost se nevztahuje na připravenost modelu.
- Opravit [rozlišení selhání synchronizace](09-lokalita-a-dostupnost.md). Při 429 evidovat omezení frekvence a čas dalšího pokusu. Nepřepsat všechny importy na offline. Stárnoucí stav nikdy nerozšiřuje oprávnění. Při nesouladu identity nebo odvolání oprávnění okamžitě zastavit dotčenou cestu.
- Pro požadavek bez internetu ve v2 přenést požadovanou podmínku k vydavateli a ověřit ji u něj před spuštěním. Pokud ji nezná, nemůže doložit nebo by ji porušila povinná kontrola, operaci nepřijmout. Požadavek na hostitele B nelze splnit přenesením požadavku na hostitele A.

## Nové meziserverové cesty k posouzení

Cesty vůči `/api/shared-providers/v2` zachovají předponu reverzní proxy. Vedle identity pověření kontroluje vydavatel konkrétní publikaci, službu, model a očekávanou veřejnou revizi. URL ke službě sestaví klient z povolené operace. Katalog mu neposílá adresu, na kterou má přeposlat token.

| Cesta | Přenos a mez použití |
|---|---|
| `GET /catalog` | Nativní dokument v2. Podmíněné čtení pouze po nové kontrole práv. |
| `GET /services/{serviceId}/availability` | Časově omezené čtení známého stavu povolených modelů dané služby. Stejný rozsah viditelnosti jako u katalogu. Bez spouštění inference, volání výrobce či vracení adres a detailů hardwaru. |
| `POST /chat/completions` a `POST /responses` | Omezený textový kontrakt, případně SSE. Obrázek ve zprávě vyžaduje i povolení analýzy daného modelu. |
| `POST /decisions` | Vymezené vstupy, schéma a výsledek rozhodnutí. Zachovat `DecisionOnly` i při vnitřním použití chatového protokolu. |
| `POST /images/analysis`, `/images/generations` a `/images/edits` | Samostatná práva. Omezené binární vstupy nebo podporovaná reprezentace obrázku. Odmítnout libovolné vzdálené URL a odkazy na lokální soubory. |
| `POST /audio/transcriptions` | Multipart s nahrávkou, jazykem a dovolenými parametry. Výstupem je finální přepis. |
| `POST /audio/speech` | Text, povolený hlas, formát a případné instrukce. Ověřený zvukový výstup. |
| `POST /realtime/sessions` a WSS `/realtime` | Jedna relace pro živý přepis nebo živou syntézu. Vyžaduje zvlášť povolenou operaci. Žádné obecné přeposílání zpráv výrobce. |

U Realtime předá server spotřebitele jednorázové krátce platné oprávnění v hlavičce při navázání spojení. Vázat na pověření, službu, revizi a relaci. Nikdy je nevkládat do URL ani prohlížeče. Sjednat formát zvuku, mez rámce, celkové trvání, dobu nečinnosti a velikost fronty. Ověřovat pořadí i směr zpráv. Zrušení, odvolání nebo překročení mezí ukončí obě spojení a uvolní rezervaci. Po přerušení žádné automatické pokračování. Částečný přepis nesmí spustit další krok. U syntézy zachovat kontrolu shody finálního textu před přehráním.

## Ochrana provedení a doložení výsledku

- Pro v2 rozšířit [zpracování na vydavateli](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/SharedProviderRelayApplicationService.cs#L103) včetně kontroly `ProviderRelay` pro nové druhy vstupů. Pokud povinná kontrola neumí zpracovat dané médium, zastavit přenos k dodavateli. Vyhodnotit také kontrolu výsledného přepisu. Spotřebitel i vydavatel kontrolují své oprávnění před příjmem obsahu, skutečným předáním, dalším přenosem a zpřístupněním výsledku.
- [Dosavadní omezení JSON](../../../src/Integration/CanDoItAll.SharedProviders.Abstractions/SharedProviderPorts.cs#L126) činí nejvýše 16 MiB, [místní audio](../../../src/MAF/Common/CanDoItAll.AgentFramework.Voice/AgentVoiceInputCapacity.cs#L6) až 25 MiB a 12 částí. Zavést samostatné omezené čtení multimédií s rezervací kapacity. Uplatnit menší ze všech příslušných mezí. Nepřevádět velké nahrávky na text v běžném chatovém požadavku.
- Obě instance evidují vlastní pokus. Spojení záznamů přes `CanDoItAll-Request-Id` a neprůhledný kontext neuděluje práva. Uložit čas, výsledek, skutečnou identitu volajícího na příslušné straně, použitou operaci, revizi a doloženou spotřebu v původních jednotkách. Rozlišit cenu výrobce a cenu služby pro spotřebitele. Neznámá hodnota nesmí být vykázána jako nula. Nepočítat oba záznamy jako dva nákupy. Standardně neukládat obsah médií.
- Rozlišit odmítnutí, vyčerpání kapacity, změnu revize, nedostupnost, zrušení a nepotvrzený výsledek. Po zahájení proudu vyžadovat platnou koncovou událost. Při výpadku zachovat dostupné důkazy a dokončit účetní záznam i po restartu podle [obnovy pokusů](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/SharedProviderInvocationRecoveryService.cs). Neopakovat automaticky placené volání.

## Přechod a podmínky přijetí

Zachovat původní formát v1 včetně `sp1.`, přísného čtení, volitelného ceníku obrázků a původních pravidel přístupu. Při převodu zachytit dosavadní zveřejněný rozsah. V1 nadále vystaví pouze jeho stále povolenou kompatibilní část. Zúžení vynutit i při přímém volání se starým ID. Nové služby a samostatná přidělení pouze pro v2 nesmějí být dosažitelné přes v1. Při požadavku omezit dosud obecně zveřejněnou službu na konkrétní identity upozornit na nutnost současně ukončit její původní zveřejnění.

Staré připojení zůstane na v1 do výslovného přechodu. Porovnat obě reprezentace a nabídnout mapování potvrzené vydavatelem. Při odmítnutí, změně identity nebo poškozené v2 nesnižovat verzi automaticky. U chybějící vazby zachovat odkaz k opravě. Pro nové záznamy oprávnění, rozsahy publikace a místní volby importu naplánovat navazující migraci PostgreSQL. Zachovat [ochranu přenosu databáze](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/SharedProviderDatabaseTransferGuard.cs) a ověřit návrat bez rozšíření přístupu starším hostitelem.

[Před sloučením](07-testovani.md) ověřit starý i nový protokol ve všech čtyřech dvojicích verzí, osobní a sdílený režim vydavatele, dva stejně pojmenované zdroje, oddělená pověření, hlas pouze v jednom směru a změnu práv během přenosu. U každého zakázaného případu doložit nulový počet předání za zakázanou hranici. Rozšířit [zkoušky dvojice instancí](../../../tests/Playwright/CanDoItAll.Tests.Playwright/SharedProviderTwoInstanceUiAcceptanceTests.cs) a porovnat výsledky s reálnou nahrávkou, přehráním, obrázkem a auditním záznamem na obou stranách.
