# 4. Plán realizace, přechodu a návratu

[Rozhodnutí](README.md) · [Architektura](03-architektura.md) · [API](05-api.md) · [Sdílení](06-sdileni.md) · [Testování](07-testovani.md) · [Spotřebitelé](08-spotrebitele.md)

**Stav k revizi.** Větev `feature/unified-inference-providers` obsahuje návrh. Implementace, provozní změny, merge do `development` a CI teprve čekají na další fáze. Každá etapa musí prokázat i odmítnutí neoprávněného použití. Funkce v editoru zpřístupnit až s funkční cestou od uložení po provedení.

## Pořadí a podmínky dokončení

| Etapa | Závisí na | Dokončený výsledek | Důkaz podle [matice](07-testovani.md) |
|---|---|---|---|
| 0. Zachytit dnešní chování | Schválení | Ověřené příklady starých dat, volání a smluv | T01, T14 |
| 1. Určit službu a důvěru | 0 | Jeden výpočet a kompatibilní čtení, nezávislé ceny, původ a lokalita | T02–T04, T17, T18 |
| 2. Providers a oprávnění | 1 | Editor služeb, nedestruktivní nabídka, přímé profily a správa přes API | T02, T05, T06, T17, T19 |
| 3. Přímá inference | 1, 2 | Všechny současné druhy inference s jedním připojením a kontrolou odeslání | T04, T06–T09, T20, T21 |
| 4. Spotřebitelé | 2, 3 | Agenti s různými hlasy, workflow, Simple Chat, procesy a ostatní volající | T07–T10, T22, T23 |
| 5. Sdílení | Návrh po 1, provedení po 3 | Výběr při publikaci i importu, ověřené meziserverové přenosy včetně hlasu | T06, T11–T13, T17, T18, T24 |
| 6. Převod a životní cyklus | 4, 5 | Přenosy, průvodce, starší klienti, záloha a návrat | T01, T10, T12–T15, T17, T23 |
| 7. Ověření a integrace | 6 | Výsledky na skutečných službách, schválený stav větve, následně merge a celé CI | T01–T24 |

**První průchozí scénáře po schválení mají být obraz a hlas.** V každém z nich ověřit celý postup od přidání poskytovatele po skutečnou odpověď. Začít přímým připojením s více službami a dvěma jednotlivými hlasovými servery. V dalším kroku ověřit tutéž volbu přes sdílenou instanci. Lokalitu zapojit do společného výpočtu od počátku. Výpadek nesmí uživatele nutit přepisovat výchozí nastavení. Video není součástí žádné realizační etapy.

V rámci jedné větve lze po dohodě kontraktu oddělit práci na editoru připojení, oprávněních HTTP a publikačním protokolu. Sdílení a přímá inference mají společná pravidla pro výběr. Opravy modelů plánovat už při zavedení nových identit. Jejich úplnost ověřit po zapojení posledního spotřebitele.

### 0 · Zachycení smluv

- Zmapovat kontroly `ProviderProfilePurpose` a `ProviderTransportKind` v editoru, validaci, sestavení runtime profilu, nástrojích, publikaci, cenách, běhu a historii. Zahrnout volání, která konstruují požadavek mimo běžnou továrnu. Zvlášť zaznamenat závislosti přímých klientů API.
- Připravit samostatné vzorky nastavení starého OpenAI HTTP, novějšího HTTP, kombinace live a lokálního souboru, nativních serverů, profilu bez katalogu, sdíleného zdroje a dvou účtů se stejnou URL. U každého zachytit skutečný výběr bez ukládání či volání výrobce.
- Použít dva nezávislé přijímače testovacích požadavků. Počítat volání a druh přenesených dat, včetně nulového počtu na zakázaném cíli. Zvlášť kontrolovat katalog, skutečnou inferenci, kontrolní model a následné předčítání.
- Zmrazit i příklady importu v1, katalogu se dvěma různými cenovými reprezentacemi, starého zápisu celého profilu, vydané verze workflow a přerušeného běhu. Zaznamenat dnešní vynucené příznaky důvěry a automatické náhrady zvlášť od cílového chování. Ověřit přesný rozsah současného OpenAPI pro jednotlivé režimy hostitele.

### 1 · Základ výběru

- Zavést úzké typy pro operaci, službu, povolený model a výběr. Stávající profily číst přes kompatibilní adaptér. Na vybraných vzorcích porovnat původní a nový výpočet bez druhého síťového volání.
- Sjednotit ověření nad schopnostmi ovladače, protokolu a profilem. Výběr musí fungovat i pro službu pouze se syntézou nebo pouze s přepisem. Zachovat oddělené příznaky podpory Realtime a limity vstupů.
- Nejprve opravit okamžik zachycení cíle nezávisle na novém UI. Navázat mikrofon, živé potvrzení, test návrhu, ukázku po zápisu i přehrávání na rozhodnutí pro danou operaci. Vynutit kontrolu před síťovým přenosem. Uprostřed hovoru nikdy nezačít používat později zvolený profil.
- Přidat kontroly přepnutí účtu, profilu databáze, uživatele, okna a zrušení operace. Při nejednoznačném výsledku operaci znovu automaticky nespouštět.
- Oddělit výpočet skutečného původu a protokolu od důvěry a cen. Zahrnout katalog, Realtime, veřejná pravidla životního cyklu, normalizaci profilu, výběr kontrolního modelu a přípravu běhu. Použít oddělené souhlasy pro důvěru a případný přenos mimo hostitele. Změny vynucovat i po vyjmutí z fronty.
- Připravit datové smlouvy revizí a převodu před zpřístupněním zápisu. U schopností zprostředkovaných zdrojem rozhoduje adaptér sdíleného protokolu, typ vzdáleného dodavatele se na spotřebiteli nepředstírá.
- Popsat skutečné umístění a závislosti konkrétní služby podle [návrhu dostupnosti](09-lokalita-a-dostupnost.md). Oddělit krátkodobé pozorování od trvalé konfigurace. Využít řízený čas pro vypršení a souběh. Na začátku nespoléhat na automatické síťové kontroly. Neznámý údaj nesmí získat značku místního výpočtu.

### 2 · Správa připojení a nabídka

- Rozdělit dnešní **Load models** na čtení nabídky a výslovné přijetí jednotlivých změn. Společný adaptér pro katalog a průvodce musí zachovat omezení každého spotřebitele. Přidat načtení detailu modelu na vyžádání a oddělit ceny od povolených ID.
- Zpracovat první sadu operací nad existujícími OpenAI a Voice HTTP profily. Povolit více přesných modelů, kde protokol skutečně přijímá ID v požadavku. U pevně načteného modelu nepředstírat výběr dalších modelů.
- Oddělit ověření spojení, dostupnost katalogu, test nahrávky, živé spojení a test předčítání. Žádný test nesmí změnit výchozí profil. Kontakt s externí službou nebo práce s mikrofonem musí být vědomá akce.
- Před uložením nabídnout náhled dopadu. Při vypínání použité služby ukázat důsledky v rozsahu práv. Nouzové vypnutí musí být možné i s neúplným přehledem. Závislé položky budou viditelně nedostupné. Výchozí volby zachovat pro dosavadní agenty.
- Zapojit správu účtu, lokálního označení Privátní, služeb a parametrů podle [průchodu uživatele](02-ovladani.md). Upravit i správu modelů na serveru, aby sama nepovolovala nové využití. Oddělit role pro čtení, změny, test a samostatnou inferenci. Doložit, že původní široké volání nemůže přidat důvěru ani odhalit cizí konfiguraci.
- Při založení ponechat u Ollamy a ComfyUI upravitelnou předvolbu Privátní na libovolné povolené adrese. Zkontrolovat klienty, kteří posílají false nebo pole vynechávají. Doplnit nezávislé filtry, zobrazení původu a možnost ověření dostupnosti bez běžného testu chatu.

### 3 · Přímá volání

- Po jedné operaci nahradit závislost na jediném `Purpose` od ovladače přes validaci a historii až k [veřejnému API](05-api.md). Zkontrolovat také přímá volání mimo běžný výběr a v doplňcích. Ověřit předání jen schválených parametrů a doklad o dokončení či nepředání.
- Chat a Decisions mohou používat stejný model. Každé použití musí mít vlastní povolení. Přenést explicitní rozhodovací vazby a jejich omezení. `DecisionOnly` vyloučit z chatu včetně přímého volání. Prověřit také připojení nabízející pouze přepis.
- Pro obrázky oddělit analýzu, generování a editaci. Vedle obrázkového nástroje a workflow ověřit multimodální chat, práci s artefakty, původní formáty a náklady. Na rozhraní pro analýzu nesmí jít bez schválení zavolat generátor.
- Hlas otestovat zvlášť po směrech a protokolech. Změna režimu mikrofonu nesmí změnit předčítání ani příjemce souboru. Vyhodnotit i odmítnutí výstupu syntézy po dokončení placené operace.
- ComfyUI svázat s konkrétní šablonou a jejími závislostmi. Odlišit připravenost vytvoření, úprav a analýzy obrázků. Prověřit zotavení po přijetí úlohy bez nového zadání. U hlasu vyhodnotit i dostupnost jednotlivých hlasů, formátů a případného převodu vstupu. Doložit provoz bez přístupu k internetu až po získání výsledku.

### 4 · Výběr v aplikaci

- Rozšířit definici agenta, její serializaci, validaci, klonování, externí vytvoření i opětovné načtení. [AgentDetailsDialog](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Pages/Components/AgentDetailsDialog.razor.cs#L77) dnes filtruje samostatné hlasové profily z dosavadní nabídky. Doplnit specifický výběr pro hlas, aby se tyto profily nezačaly nabízet pro chat. Změna hlasového cíle aktualizuje nabídku hlasů v návrhu.
- Zapojit [hlavní chat](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Pages/Components/AgentChatPanel.razor.cs#L1937), [plovoucí okno](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Pages/Components/AgentFloatingConversationContent.razor), [kontextové okno](../../../src/MAF/Common/CanDoItAll.AgentFramework.Components/ContextualAgentWorkspaceWindows.razor#L1662), [správce procesu](../../../src/Modules/CanDoItAll.Modules.Processes/Components/ProcessWorkspaceShell.razor#L1934) a [sdílené okno](../../../src/App/CanDoItAll.Web/Components/Collaboration/SharedAgentWindowContent.razor.cs#L106). U kontextového okna ověřit, kde je v dané sestavě skutečně osazené. U procesu a sdíleného chatu zachovat také identitu projektu, běhu, vlákna a přiřazení.
- Rozšířit API podle [návrhu](05-api.md). Kontrolovat oprávnění před načtením audia. Zkoušet přístupové politiky zapnuté i vypnuté. Přímý požadavek na přepis nebo předčítání nesmí provést chat.
- Přímo v chatu promítnout, co je skutečně možné. Nefunkční mikrofon nesmí blokovat psaní ani funkční předčítání. Nedostupný hlas nesmí vyvolat opakované vytvoření již přijaté odpovědi.
- Podle [mapy spotřebitelů](08-spotrebitele.md) zapojit workflow, Simple Chat, procesy, plánovač, pracovní plochu projektů, avatary, CRM/HR, experimenty, firewall, dávky a pokračování po schválení. U podřízených běhů přenášet omezení. Nepřesměrovat spuštěnou úlohu změnou šablony, výchozí volby či pořadí registrace.
- Zpřístupnit výchozí hodnoty a odkazy ze starého Voice. Doložit, že dva různí agenti mohou současně fungovat bez přepnutí nastavení pracovního prostoru.
- Nabídnout při potížích s připojením pohled na dostupné inferenční služby. Ověřit ruční filtry, stav při prázdném výsledku a zachování rozepsaných voleb. Omezení běhu přenést k vykonavateli. Prohlížeč, webový server a vykonavatel plánu mohou mít rozdílné připojení.

### 5 · Vydavatel a spotřebitel

- [Podle návrhu sdílení](06-sdileni.md) nejprve implementovat vydání omezené projekce a oprávnění pověření. Potom synchronizaci, místní výběr a důvěru. Použít skutečný pár aplikací. Ověřit rozšíření katalogu bez rozšíření pravomocí, přímé odebrání přístupu u zdroje, zastaralé čtení a změnu identity instance.
- Ověřit po pořadě text a rozhodování, obrázky, nahrávky, syntézu, živý přepis i syntézu Realtime. S každou cestou dodat omezení vstupu, zrušení, protokol výsledku, účtování a kontrolu zveřejněných schopností. V2 aktivovat jen po ověření na obou stranách. Zachovat funkční starý protokol bez rozšíření rozsahu.
- Otestovat i složený případ. Přiřazený agent na spotřebiteli používá dvě služby jedné vzdálené publikace, třetí získává přímo. Ověřit místního uživatele, práva k agentovi a projektu, přidělení zdrojového tokenu a skutečné cíle na obou stranách.
- Doplnit dědění klasifikace a obě místní přepsání. Opravit rozlišení omezení frekvence požadavků od výpadku sítě. U importu v2 posoudit nutnost internetu na obou stranách. U v1 nezavést domnělou dostupnost pouhým převzetím příznaku Privátní.

### 6 · Řízená změna a existující instalace

- Rozšířit [inventuru](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Services/ModelReview/ModelReferences.cs) o každou povolenou službu, výchozí i vlastní volby, hlas a skutečně zděděné závislosti. Identifikátorem použití bude vlastník, jeho revize a konkrétní pole. Sledujeme i vypnuté vazby, ale nezahrnujeme je do počtu právě dotčených aktivních použití.
- Rozlišit věcnou příčinu „model skončil“, „účet ho nevidí“, „odebráno povolení“, „změnil se příjemce“, „neplatný hlas“ a „katalog nelze potvrdit“. U nových hlasových vazeb nejdřív nabídnout přechod na konkrétní pole editoru. Povolit rychlé hromadné opravy pouze pro již podporované případy s ověřením [revizí a původního výběru](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Services/ModelReview/ModelReviewService.Repair.cs#L90).
- Ukázat dopad zvlášť pro vydavatele, importy v dosahu místní instance, šablony, výchozí hodnoty, vlastní volby a aktivní běhy. Vydavatel nemusí znát agenty odběratelů. Uvést omezený rozsah zjištění. Vzdálená oprava nesmí změnit místní důvěru.
- Rozšířit cestu přenosu, obnovení a průkaznost přijatých zápisů. Provést nácvik návratu před povolením zápisu nového formátu uživatelům.

## Přechod již používaných instalací

Při prvním otevření provést jen převod do pohledu v paměti. Bez zápisu, načtení z internetu, generování zvuku nebo změny výchozího účtu. Uloženou hodnotu nelze označit za systémovou jen proto, že se shoduje s dnešní předvolbou.

| Původní data | Výsledek kompatibilního čtení |
|---|---|
| Hlas v1 | Zachovat původní HTTP chování, stav přepínačů, jazyk, profil, model, hlas a výstup. Živý režim nezapínat. |
| Hlas v2 | Ze `SpeechToText` odvodit přepis souborů i mikrofonu po zastavení. Živý mikrofon použije `LiveSpeechToText`. Zachovat `MicrophoneMode`, `TextToSpeech`, výslovné vypnutí i neaktivní předvolby. Změna režimu nesmí bez potvrzení změnit příjemce nahraných souborů. |
| Agent bez hlasového přístupu | Hlas vypnutý. Nový profil ani výchozí hodnota jej nezapnou. |
| Agent s povolením a bez vlastních tras | Dědění dosavadních tras. Stávající preferovaný hlas aplikovat na syntézu jen při kompatibilitě. Neplatnou preferenci zobrazit k opravě. |
| Upravený agent s vypnutou službou | Výslovné vypnutí přežije obnovu, změnu výchozího modelu i pozdější načtení katalogu. |
| Starší OpenAI profil Chat | Zachovat původní textový protokol, stávající povolená použití a původní hlasové vazby. Při převodu pod nová pravidla vyžádat kontrolu odvozeného rozsahu. Nepovolit celý katalog podle druhu poskytovatele. |
| Obrazový profil, Voice HTTP nebo účet bez katalogu | Zachovat původní identitu, protokol, dostupné operace a vlastní ID. Nevynucovat přidání chatu ani živý test. |
| Původní údaj Private | Uchovat původní údaj a označit jeho původ, pokud jde rozlišit. Nové omezení Pouze privátní nespouštět automaticky. Při jeho prvním použití potvrdit důvěru, pokud není doložena výslovná místní volba. |
| Dřívější diagnostika a adresa | Zachovat poslední ruční výsledek. Nepřevádět jej na čerstvé potvrzení ani na údaj o místním provedení. Po přesunu na jiný stroj přehodnotit vazbu na hardware a všechny síťové závislosti. |
| Automatický výběr podle názvu, řazení nebo chybějícího klíče | Ukázat dosavadní pravidlo a navržený konkrétní výběr. U nejasného příjemce nepokračovat automaticky. |
| Naimportovaný poskytovatel | Výhradně stávající publikovaná omezení a identita v1. Ponechat převzatou informaci, při schválení režimu nabídnout převzetí i místní přepsání. Převod na v2 vyžaduje potvrzení a odpovídající přidělení. |
| Původní široké oprávnění API | Seznam dopadů a samostatné schválení nových oprávnění. Bez udělení zůstane příslušný nový přístup uzavřen. |
| Stejný výrobce a URL u více účtů | Zachovat samostatné profily. Případné spojení vyžaduje schválené přemapování po službách, ověřené klíče, publikace, náklady a opětovné načtení všech výsledků. |
| Profil neexistuje nebo se změnil účet | Zobrazit nevyřešený odkaz. Nehledat náhradní profil podle jména, typu, ceny, pořadí nebo URL. |

### Ochrana starších klientů a návrat

1. Nejprve nasadit čtení všech podporovaných verzí a ochranu starého zápisu. [Současná kontrola](../../../src/MAF/Common/CanDoItAll.AgentFramework.Models/Voice/AgentVoiceModels.cs#L177) rozlišuje v1 a aktuální schéma. Pouhé zvýšení konstanty by mohlo zneplatnit v2. Zavést explicitní převody a testy obousměrného načtení.
2. U původních profilů bez nového oddílu zachovat dosavadní omezení v přechodovém režimu. Při prvním výslovném převodu sestavit návrh ze skutečných použití a nastavení. Ručně potvrdit nejasné případy včetně volně přepsatelných modelů. Původní klient nesmí vymazat nová pravidla ani je nechtěně rozšířit. Chybějící oddíl v částečném zápisu zachovat, neslučitelnou kompletní náhradu odmítnout. Neznámá či poškozená verze neznamená původní režim.
3. Před první změnou pořídit ověřitelnou zálohu konfigurace v mezích příslušného úložiště. U zápisu porovnat výchozí revizi vlastníka a závislostí. Po potvrzení znovu přečíst výsledek. Při nejasném výsledku využít existující ověření mutace, u jiného vlastníka nejprve porovnat přijatou revizi. Po přerušení zobrazit, které změny byly přijaty.
4. V instalaci s více hostiteli povolit zápis nového formátu až po nasazení kompatibilní verze na všechny zapisující hostitele. Ověřit start, restart a přenos na oddělené kopii. U přenosu mezi pracovními prostory provést autorizované mapování identity zdroje a cíle. Neexportovat klíče uvnitř definice agenta.
5. **Návrat před prvním zápisem** může vypnout novou prezentaci. **Po zápisu** použít kompatibilní čtečku nebo řízené obnovení zálohy s kontrolou revizí. Rozdílná nastavení dvou agentů nelze bezztrátově složit do jediného v2 dokumentu. Pokud návrat vyžaduje ztrátu nastavení, zastavit a vyžádat rozhodnutí správce. Nevypínat bezpečnostní pravidla za účelem návratu.

Přímé nastavení profilu může využít typovaný verzovaný oddíl stávajícího dokumentu. Pro nový rozsah publikací, přidělení práv, místní volbu importu a případné nové záznamy přijetí počítat s navazující migrací podle [pravidel PostgreSQL](../../operations/postgresql-beta-baseline.md). Ověřit kompletní návrhový model, přechod z existující databáze a novou instalaci. Původní baseline neměnit. Při návratu verze vydavatele nejprve zablokovat přístup staršího hostitele k přísnějším publikacím, které neumí interpretovat. Nemůže-li zajistit stejné omezení, ponechat publikaci vypnutou.

## 7 · Ověření, sloučení a CI

1. Uzavřít [testovací plán](07-testovani.md) nad přesným kandidátem ve větvi. Prověřit změny mezitím přidané do `development`. Převzaté změny posoudit stejně jako vlastní. Znovu validovat ovlivněné části na výsledném kandidátu.
2. Před sloučením provést lokální kontroly dle [Testing](../../testing.md) včetně stabilní sady pro uzavření merge, přenositelnosti bez zápisu baseline, dokumentace a platnosti API. Zaznamenat konkrétní chybějící důkazy. Nevydávat vynechanou živou variantu za úspěšnou.
3. Teprve po dokončené implementaci a přijetí výsledků sloučit do `development`. Podle [CI](../../../.github/workflows/ci.yml) běžný push do této větve spouští dělený rozsah. Pro požadované celé CI nad totožnou výslednou revizí navíc spustit `workflow_dispatch` s `platform-scope=full`. Ověření instalátoru je samostatná volba `verify-installer`, pro úplné ověření včetně přenosu ji zapnout. Prověřit skutečně provedené úlohy, platformy, vynechání a výsledky. Případné opravy doložit na poslední revizi.
4. Po ověření kandidáta a před vydáním obnovit smlouvy a návody z odpovídajícího sestavení. Zachovat běžnou instalaci a její data. Případný ruční průchod na 5032 provést odděleně od automatických testů.

### Další rozšíření k samostatnému rozhodnutí

Pro nové kroky workflow nad soubory STT a TTS určit typ artefaktu, právo číst vstup, příjemce výsledku, retenci a limity. Pro budoucí video pouze přezkoumat, zda smlouva pro média umožní doplnit dlouhotrvající úlohu, vzdálené ID, průběh, zrušení, vyzvednutí více artefaktů, odlišné jednotky ceny a obnovu po výpadku. Nyní nezavádět nefunkční volby ani obecnou infrastrukturu jen kvůli této možnosti. Rozhodnutí o těchto rozšířeních neblokuje sjednocení dnešních funkcí.
