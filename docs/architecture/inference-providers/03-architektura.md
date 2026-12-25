# 3. Architektura připojení, služeb a jejich použití

[Rozhodnutí](README.md) · [Analýza](01-analyza.md) · [Průchod uživatele](02-ovladani.md) · [Plán](04-plan.md)

Názvy nových kontraktů jsou pracovní. Návrh ponechává provozovatelům možnost nezávisle kombinovat klasické HTTP, vlastní servery a Realtime. Nové typy nemají záviset na SDK ani typech konkrétního výrobce.

## 1. Kdo vlastní které údaje

| Vlastník | Závazné údaje | Co do něj nepatří |
|---|---|---|
| Konektor a ovladače | Podporované operace, protokoly, povolené adresy, pravidla ID, formáty, limity, způsob zjištění modelů a zkoušky. | Uživatelské povolení a výběr konkrétního agenta. |
| Připojení poskytovatele | Identita profilu ve workspace, účet, kořen API, síťová politika, odkaz na pověření, revize, výchozí popis nasazení, místní volba důvěry a povolené služby. | Kopie tajemství v dílčích službách, nastavení agentů. |
| Výsledek načtení | Zdroj, okamžik, rozsah, úplnost, identita připojení, model ID, případný digest, datum ukončení a doložené vlastnosti. | Zápis souhlasu, cen, výchozího modelu nebo cíle agenta. |
| Povolená služba | Jedna operace na konkrétním protokolu, povolené modely, volitelné výchozí ID a omezení parametrů po modelech. | Rozhodnutí, který agent službu použije. |
| Publikace na zdroji | Veřejná identita, revize, vybrané služby a rozsah přístupu konkrétního pověření. | Místní důvěra spotřebitele a tajemství poskytovatele v katalogu. |
| Import | Zdrojová instance, publikace, ověřený snímek nabídky, místní podmnožina a vlastní rozhodnutí o důvěře. | Vzdálený klíč výrobce a právo měnit zdroj. |
| Provádějící hostitel | Ověřená lokalita operace, závislosti a krátkodobá pozorování dostupnosti podle účtu a modelu. | Změny oprávnění, důvěry, výsledky ze staré repliky a automatický zápis do cen či revize profilu. |
| Pracovní prostor | Výchozí výběry pro dědění a vynucené bezpečnostní meze. | Vynucená volba stejného poskytovatele pro všechny agenty. |
| Agent, definice či krok | Povolení funkce, vlastní nebo zděděný výběr, jazyk a parametry daného použití, případně přísnější pravidla. | Endpointy, klíče, rozhodování o oprávnění volajícího. |
| Runtime | Krátkodobé ověřené rozhodnutí pro konkrétního volajícího a konkrétní operaci, revize a zrušení. | Trvalé změny volby na základě chvilkového selhání. |

### Identita připojení

Pro nové připojení použít stávající `ProviderProfile.Id`. Jedno připojení může mít několik služeb, pokud sdílejí účet, jednoho vlastníka pověření, síťovou politiku a schválenou rodinu cílových adres. Ze stejného účtu lze například použít Responses, přepis přes HTTP a autorizované Realtime spojení. Převod HTTPS na WSS nebo odlišná cesta jsou součástí kontrolovaného adaptéru. Nikdy nepředávat stejný klíč na libovolnou adresu přijatou z modelového katalogu.

Při jiné základní adrese, účtu, klíči, tenantovi, regionálním omezení nebo původu připojení zachovat samostatné profily. Zobrazení pod nadpisem „OpenAI“ je možné bez sdílení údajů. [Koordinace mutací tajemství](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/Persistence/ProviderProfileSecretMutationScope.cs#L34) dnes počítá s původním a novým pověřením profilu. Nepřidávat další tajemství uvnitř JSON.

### Identita služby a modelu

- `ProviderOperationKey` tvoří identita profilu, stabilní místní ID služby a existující `AgentProviderOperationKind`. Protokol a adaptér jsou typované vlastnosti služby. U přímého profilu připustit jednu konfiguraci dané operace a protokolu. Dva chatové protokoly jsou dvě služby i se stejným názvem modelu. U importu mohou mít obě meziserverový protokol v2. Rozlišit je přes vazbu na veřejné ID služby v dané publikaci. ID po smazání znovu nepoužít. Přechod mezi protokoly nebo na novou publikaci vyžaduje nový výběr.
- `ProviderOperationBinding` ukládá povolení, konečný výčet povolených ID a případný výchozí model. U každého modelu mohou být další údaje pro danou operaci. Pro rozhodování využít `DecisionModelBinding`, pro syntézu povolené hlasy, formáty a podporu instrukcí. Hlasy se identifikují v rozsahu služby a modelu. Pokud je vybírá server, explicitně povolit serverovou volbu. Prázdná množina povolených modelů nic nepovoluje.
- `InferenceSelection` rozliší **vypnuto**, **dědit z pracovního prostoru** a **vlastní výběr služby**. U vlastní služby je model buď **výchozí této služby**, nebo **konkrétní ID**. Žádný volný název modelu bez kontextu profilu. Pracovní prostor nedědí od agenta. Zakázaná funkce má vždy přednost.
- `ResolvedInferenceTarget` je výsledek pro právě probíhající použití. Obsahuje konkrétní operaci, protokol, model, ověřené parametry, původ výběru a serverové revize potřebné pro opakovanou kontrolu. Do UI se vrací jen povolená projekce. Klient nesmí tímto objektem sám udělit oprávnění.

V externích dokumentech používat stabilní verzované identifikátory s výslovným převodem. Neměnit číselná pořadí existujících enumů. Žádný klíč podle přeloženého popisku, pořadí v seznamu nebo složeného řetězce. Jména modelů porovnávat přesně podle protokolu. Například přidání `:latest` u místního modelu musí být viditelná změna. Změna digestu pod stejným tagem zneplatní důkaz o předchozí zkoušce.

### Převod z nabídky na operace

Názvy v levém sloupci jsou seskupení v editoru. Prostřední sloupec používá [současné operace](../../../src/MAF/Common/CanDoItAll.AgentFramework.Models/Providers/ProviderDispatchModels.cs#L16). Uvedené podmínky musí platit i při přímém volání mimo editor.

| Nabídka | Operace | Co ověřit při použití |
|---|---|---|
| Chat | `CompleteChat` | Povolený textový model, protokol, obsah zprávy a nástroje. U obrázku ve zprávě ověřit i oprávnění k analýze. |
| Decisions | `Decide` | Výslovná vazba rozhodovacího modelu, protokol, schéma a povolený druh vstupu. Strukturovaný chat uvnitř adaptéru nedává právo použít model pro běžný rozhovor. |
| Images · analýza | `AnalyzeImage` | Přečtení obrázku přes vybraný multimodální model. Lze ho povolit i bez generování obrázků. |
| Images · tvorba a úpravy | `GenerateImage`, `EditImage` | Dvě samostatná povolení. Při úpravách navíc přístup ke zdrojovému obrázku a podporovaný formát. |
| Voice · nahrávka | `TranscribeSpeech` | Hotový zvuk → text. Soubor a mikrofon po zastavení mohou zvolit stejnou službu i různé služby. |
| Voice · živý mikrofon | `TranscribeRealtimeSpeech` | Proud zvuku → dílčí a konečný přepis. Jen konečný výsledek může přejít do chatu. |
| Voice · předčítání | `SynthesizeSpeech`, `SynthesizeRealtimeSpeech` | Text → zvuk. Povolení, model a hlas ověřit zvlášť pro každou variantu. |
| Správa a dávky | `ListModels`, `TestHealth`, `CreateOrUpdateModel`, `RemoteBatch` | Výpis, kontrola spojení, změna modelu na serveru a vzdálená dávka mají různé dopady. Žádné automatické odvození práv mezi nimi. U dávky ověřit i každý zařazený úkon. |

Veřejný výběr vychází ze smyslu operace a skutečného obsahu požadavku. Technické použití chatového ovladače pro analýzu obrázku nemá uživateli otevřít volné textové dotazy. Obráceně nesmí jít obejít vypnutou analýzu vložením přílohy do běžného textového volání.

## 2. Co nabídnout a co skutečně spustit

`AgentProviderDriverRegistry.ListCapabilities` dnes popisuje možnosti druhu ovladače. Použít ho jako horní hranici a doplnit omezení konkrétní konfigurace. Příkladem je rozlišení dvou operací Voice HTTP od protokolu, který zvládne jen jednu. Dekorátor historie musí zachovat informace o schopnostech včetně Realtime. Úplnost ověřit kompozičním testem nad skutečnou sestavou.

**Možnost použití** je průnik technické podpory ovladače a protokolu, pravidel pro model a parametry, aktivního připojení, schválené konfigurace, oprávnění ke zdroji i spotřebiteli, síťových omezení a politiky práce s obsahem. Nalezení v katalogu dokládá viditelnost ID v konkrétním čase. Samo o sobě není podmínkou pro provoz ručně zadaného interního modelu bez katalogu ani oprávněním k použití.

| Případ | Co se nabídne a provede |
|---|---|
| Ovladač chybí nebo neumí protokol | Nevybíratelné. Existující neplatný odkaz vidí oprávněný editor s důvodem. |
| Model objeven, nepovolen | Správce ho vidí v návrzích. Běžný uživatel ho nemůže vybrat ani vynutit přes API. |
| Model povolen, katalog chybí | Ruční ID může fungovat s implementovaným protokolem. Označit jako ruční a uvést poslední ověření. Zpřísnění může vyžadovat úspěšnou zkoušku. |
| Úspěšný výpis, ale chybí ID | Uvést „nenalezeno v tomto účtu“, hlídat alias, stránkování, rozsah účtu a verzi. Nevymazat nastavení. U důvěryhodně úplného výpisu nevybírat jako nový cíl bez vyřešení. |
| Nedostupný, zpožděný nebo neúplný výpis | Nevyvozovat zrušení. Zachovat předchozí pozorování označené stářím. Nepřepínat na jinou službu. |
| Ohlášené vyřazení | Ukázat datum, zdroj a kompatibilní náhrady z [politiky životního cyklu](../provider-model-lifecycle/02-detekce.md). Rozlišit datum od prokázaného odmítnutí endpointem. |
| Potvrzené zrušení nebo odebrané povolení | Důvod u existující vazby, zákaz nového odeslání k tomuto cíli, ruční náprava. Žádný pokus s defaultem jiného profilu. |

### Stejné rozhodnutí pro výběr i provedení

Uživatel má při konfiguraci vidět pouze volby, které smí přiřadit. Při použití schváleného agenta nemusí mít samostatné právo jeho model volat přímo. U obou rozhodnutí se použije stejný popis a stejná pravidla kompatibility, s různou kontrolou oprávnění podle účelu.

| Krok | Vstup a výstup | Co se nesmí stát |
|---|---|---|
| Popsat službu | Konektor a konkrétní profil dodají podporované protokoly, druh vstupu, výstup, práci s proudem, limity a možnost výběru modelu. | Z ovladače podporujícího dvě operace odvodit, že konkrétní server musí poskytovat obě. |
| Sestavit nabídku | Průnik implementovaných funkcí, povolené podmnožiny profilu a případné publikace, přidělení a importu. Vložit přesnou identitu modelu s parametry pro danou službu. | Připojit obecnou vlastnost všech modelů k modelu, pro který není doložená. |
| Filtrovat použití | Identita, vlastník, účel, vyžadovaný typ výstupu, operace, omezení dat a důvěry. Výsledkem je nabídka nebo bezpečný důvod nedostupnosti. | Nabídnout neplatné alternativy. Správci se mohou samostatně zobrazit návrhy k opravě. |
| Potvrdit výběr | Stejný výpočet opakovat nad aktuálním stavem při uložení, vydání a startu. U zděděného výběru zaznamenat, čeho se dědění týká. | Z uloženého odkazu učinit trvalé oprávnění nebo přepsat společnou předvolbu změnou jednoho agenta. |
| Provést | Oprávnění skutečného vykonavatele, ověření požadavku včetně příloh a kontroly přímo na hranici ovladače. U sdílení se vydavatel rozhodne znovu pro svůj účet. | Po kontrole zaměnit profil, použít druhý protokol nebo zopakovat operaci s jiným příjemcem. |

Například poskytovatel povolí STT i TTS, vydavatel obě služby zveřejní, pověření oddělení dovolí pouze STT. Nabídka ani vykonání TTS nesmí projít přes toto připojení. Místní příznak Privátní rozsah nezmění. Opačný případ má platné přidělení obou služeb, uživatel ale při importu zvolí pouze STT. Výsledek je stejný, náprava patří jinému správci.

### Jeden způsob zjišťování, několik čtenářů

Sjednotit technické čtení v ProviderManagement. Adaptér dodává seznam a volitelné podrobnosti pro vybrané ID. Editor, průvodce i zobrazení cen mohou požadovat jinou projekci. Vždy odlišit úplný seznam od filtrovaného pohledu. Výpis u uloženého profilu navázat na jeho revizi a oprávnění. U nového připojení nabídnout bezpečný test návrhu, případně nejdřív uložit neaktivní připojení. Nezaměňovat test návrhu se svolením použít cizí uložený klíč na změněném URL.

1. Na explicitní žádost provést omezený katalogový dotaz. Pro veřejné OpenAI zpracovat všechny stránky, pro Ollamu získat tagy a podrobnosti načítat líně s omezením souběhu. U jiných serverů pouze deklarované čtecí operace. Nikdy samovolně model nestahovat, nenačítat do serveru ani neprovádět generování.
2. Přiložit doložené schopnosti z detailu nebo verzovaného katalogu konkrétního konektoru. Pravidlo pro veřejný OpenAI model nepřenášet na cizí server podle shody ID. Neznámou kompatibilitu přiznat.
3. Přidat lokální pravidla životního cyklu, ruční údaje a odděleně evidenci zkoušek. Zkouška musí být svázaná s účtem, operací, protokolem, modelem, případným digestem a podstatnými parametry. Ověřený chat nedokládá funkční zvuk.
4. Zobrazení rozlišuje původ, schválení a stav. Rozpracované změny cen a výchozích voleb uchovat. Výsledek pro starou generaci editace zahodit. Sdílenou mezipaměť dělit minimálně podle pracovního prostoru, oprávnění účtu, připojení, revize a rozsahu dotazu. Do klíče ani logu neukládat tajemství.
5. Zkouška inference může mít náklady. U nejistého výsledku neprovádět automatické opakování. U obrázků a dalších artefaktů nejprve dohledat již přijatý výsledek. Oddělit odhad ceny od účtování hlášeného poskytovatelem.

## 3. Kam patří konfigurace

| Místo | Doporučená změna |
|---|---|
| [ProviderManagement](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/Persistence/ProviderProfile.cs) | První krok uložit typovaný, verzovaný oddíl povolených operací do stávajícího `ExtraSettingsJson` pod `ConcurrencyToken`. Využít [projekci do runtime](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/RuntimeProjection/PersistedProviderProfileMapper.cs). Vynutit striktní validaci a omezení počtu, velikosti a duplicit. Oddělit pozorování od vlastní konfigurace. |
| [Publikace a import](06-sdileni.md) | Přidat verzovaný rozsah publikace a importu, místní rozhodnutí a samostatné přiřazení práv k publikaci. Zajistit revize a integritu vazeb v databázi. Synchronizace zapisuje jen vzdálená data. |
| [Doménové modely](../../../src/MAF/Common/CanDoItAll.AgentFramework.Models/Providers/ProviderDispatchModels.cs) | Malé kontrakty a čistá pravidla kompatibility. Nový oddíl je autoritativní pro převedenou operaci. Dosavadní `Purpose`, `Transport`, `DefaultModel` a specializovaná pole jsou pro ni pouze kompatibilní projekce. Neudržovat dvě editovatelné kopie. |
| [Nastavení pracovního prostoru](../../../src/MAF/Common/CanDoItAll.AgentFramework.Models/Voice/AgentVoiceModels.cs#L156) | Zachovat vlastníka `WorkflowSettings` a posunout hlasový dokument na v3, až když jsou potřeba nové výběry. Výchozí volby pro mikrofon, nahrané soubory a syntézu, jazyk, ukázka a povinné sdělení. Editor ukládá změny u stejného vlastníka. |
| [Katalog agentů](../../../src/MAF/Common/CanDoItAll.AgentFramework.Core/Agents/AgentDefinitionFactory.cs#L30) | Zachovat `voiceAccess` jako oprávnění. Přidat samostatný verzovaný oddíl směrování hlasu s výše uvedenými volbami. Při dočasném vypnutí neztratit výběr. Bez přístupu se nesmí vykonat. Zachovat identitu a revizní kontrolu při ukládání. |
| Workflow, Simple Chat a procesy | Vlastní výběr zůstane v definici daného vlastníka. Publikovaná verze zachovává schválený cíl nebo výslovně povolenou dynamickou volbu. Rozběhnuté a historické verze nepřesměrovávat. |

Zachovat **jedno místo zápisu pro každou hodnotu**. Například konfigurace Voice HTTP stále určuje protokol a ověření. Jakmile je seznam modelů převeden do nového oddílu, adaptér dostane ověřený model pro konkrétní volání. Nesmí jej současně porovnávat s jinou starou kopií výchozího modelu. Totéž platí pro `decisionModels` a pravidla `DecisionOnly`. Při rozporu odmítnout změnu. Nepřevádět profil na falešný Chat jen proto, aby existující editor dovolil hlas nebo obrázky bez textového modelu.

[Registrace úložiště agentů](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Services/AgentFrameworkModuleServiceCollectionExtensions.cs#L130) používá [souborový katalog](../../../src/MAF/Common/CanDoItAll.AgentFramework.Persistence/Storage/FileSandboxWorkspaceStore.cs#L162). Profily a globální nastavení mají vlastní databázové zápisy. Nelze slíbit jednu transakci přes všechny tyto zdroje. U operace s více vlastníky zobrazit jednotlivé potvrzené změny, zkontrolovat aktuální revize a při konfliktu zastavit pokračování.

### Identita, revize a životnost

| Změna | Co zůstává | Co přepočítat |
|---|---|---|
| Změna popisku nebo ceny | Identita připojení i služby, místní volba důvěry, účetní údaje staršího běhu. | Zobrazení a budoucí odhad. Jestliže má výdaj vlastní schválený strop, ověřit ho před předáním. |
| Jiný výchozí model dané služby | Připnutý model a již schválený běh, pokud jsou stále povolené. | Nové použití dědícího odkazu vyhodnotí aktuální výchozí hodnotu. Neplatný připnutý odkaz nepřepínat na výchozí. |
| Vypnutí konkrétní operace nebo odebrání modelu | Ostatní povolené operace, identity vazeb a historie. | Zneplatnit jen dotčená rozhodnutí. U pozdějšího zapnutí znovu vyžadovat platné oprávnění a aktuální výběr. |
| Oprava tokenu, změna účtu nebo adresy | Identita profilu může v databázi zůstat stejná. | Obnovit klienta, ukončit stará rozhodnutí a prověřit platnost důvěry i příjemce. Samotná shoda GUID nestačí. |
| Nová revize importu | Místní ID zachovat jen pro tutéž instanci, publikaci a veřejné ID služby. | Přepočítat průnik práv a vlastností jednotlivých modelů. Stejné názvy a nové veřejné ID vyžadují nové mapování. |

Pro souběžný zápis použít revizi vlastníka. Při provedení kontrolovat změny skutečně použitých závislostí. Po změně celého profilu znovu vyřešit původní přesný cíl a porovnat jeho podstatné vlastnosti. To umožní například dokončit přepis během úpravy nabídky obrázků, aniž se připustí změna účtu. Rozpracovaný příkaz po konfliktu nesmí použít nově vypočítaného náhradníka.

Vydanou definici workflow ve výchozím režimu svázat se schváleným cílem. Pokud autor výslovně povolil dynamické dědění, vyřešit ho jednou při startu běhu. Do záznamu běhu uložit skutečnou identitu a revizi. Při pokračování ověřit původní výběr proti dnešním oprávněním. Po odebrání přístupu pozastavit další provedení. Změna pravidel se tím nevztáhne na obsah historického záznamu.

### Zachování hranic modulů

- `Models` vlastní typy bez SDK. `Providers` popisuje a vykonává protokoly. [VoiceHttpAdapters](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/VoiceHttpAdapters.cs) zůstávají oddělené od [společného HTTP transportu](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/VoiceHttpProviderDriver.cs#L70). Vlastní SDK s jinou životností patří do příslušného ovladače.
- ProviderManagement vlastní katalog, správu oprávněných profilů a bezpečný provozní pohled. Vlastník spotřebitele dodává identitu, kontext a povolenou volbu. Jeden společný výpočet vybere cíl. Služba Voice nepřistupuje k UI ani přímo k databázi ProviderManagement.
- Ověření při běhu je závazné i pro přímé API, interní nástroje, dávky, plánované běhy, náhledy a již uložené hodnoty. [ProviderDispatchQuery](../../../src/MAF/Common/CanDoItAll.AgentFramework.Models/Providers/ProviderDispatchModels.cs#L36) sám nemá kompletní kontext uživatele. Přidat kontrolu před načtením citlivého obsahu a znovu na hranici skutečného odeslání. Testovat i cesty mimo tuto třídu.
- V Blazoru využít [hostitele poskytovatelů](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Pages/Components/AgentProviderProfilesPanel.razor.cs), [stávající povrch](../../../src/UI/CanDoItAll.AgentFramework.Providers.UI/ProviderProfilesSurface.razor) a [hranice UI](../ui-component-seams.md). Host drží kontext, načítání, revize a mutace. Renderer dostává typované volby a předává záměry. Nezavádět další registr poskytovatelů v UI.

### Rozšíření o další protokol

Přidání druhého ovladače pro přepis má vyžadovat registraci popisu jeho schopností, konfiguraci s validací a implementaci přepisu. Výpis modelů, kontrola zdraví a zkouška jsou volitelné schopnosti. Registrace musí odlišit dvě implementace stejné operace i tehdy, když obě dnes používají `ProviderKind.VoiceHttp`. Volbu podle klíče konektoru a protokolu vlastní registr a továrna adaptéru. Editor agenta, workflow a HTTP klient neobsahují seznam konkrétních ovladačů. Nepodporovaný protokol po odebrání balíčku zůstane viditelný k opravě, žádný jiný ovladač jej nepřevezme.

Nový **druh operace** může vyžadovat novou smlouvu. U budoucího videa je potřeba životní cyklus úlohy, oprávnění k artefaktům a cena v jiných jednotkách. Už při návrhu obrázků proto zachovat kromě okamžitého výsledku i možnost identifikovat přijatou vzdálenou úlohu, zjistit stav a samostatně vyzvednout výsledek. Nezavádět nyní operaci videa, ovladač, datové sloupce ani prázdné API. K nasazení je potřeba i příslušný editor, provedení, případný meziserverový adaptér a důkaz funkčnosti. Samotný nález názvu v katalogu funkci nezpřístupní.

## 4. Jak služba vybere příjemce za běhu

1. **Oprávnění.** Server sestaví aktuální kontext uživatele, workspace, databázového profilu, agenta nebo konkrétního kroku a příslušných revizí. Zamítnutí je konečné. ID od klienta není přístupový doklad.
2. **Původ.** Zkontrolovat povolení funkce a operace, vybrat vlastní službu nebo výslovné dědění. U explicitního vypnutí, smazaného profilu nebo neplatné vazby skončit. Požadavek bez agenta smí použít pouze výchozí volbu určenou pro tento samostatný účel.
3. **Výběr.** Získat model, protokol, hlas a parametry z přesného cíle. Zkontrolovat podporu, oprávnění a kompatibilitu. Přepis hotového souboru nepoužije živý protokol. Živý přepis nezapne Realtime syntézu a neznamená plně obousměrný hlasový rozhovor.
4. **Příjemci.** Vyhodnotit povolené příjemce celé předvídatelné cesty. Zahrnout přepis, klasifikátor firewallu, textový model, následnou kontrolu a předčítání. Nástroje a další dynamické kroky ověřit před každým předáním. Pokud povinná kontrola vyžaduje zakázaný externí cíl, operaci zastavit ještě před touto kontrolou. Firewall nikdy neobcházet.
5. **Zachycení volby.** Před zobrazením potvrzení a spuštěním mikrofonu navázat serverovou operaci na vlastníka okna, uživatele a přidělení, revizi agenta, skutečně použitou výchozí volbu, platné zásady, cílové modely a [klíč runtime](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderRuntimeContracts.cs#L98). Doplnit efektivní verzi pověření a generaci připojení. Samotné ID ani uložený odkaz na tajemství nezachytí změnu pod stejnou identitou.
6. **Opakovaná kontrola.** Po souhlasu, před čtením nahrávky, těsně před každým přenosem, při pokračování streamu, před odesláním přepisu i přehráním další části ověřit platnost. Změna ruší jen dotčený běh, nevybírá nového příjemce. Zrušit i čekající části, zavřít otevřený přenos a zahodit pozdní výsledek. Dříve odeslaná data nelze odvolat.
7. **Dokončení.** Finální přepis předat pouze původnímu vlastníkovi. Při ručním odeslání provést nové rozhodnutí pro aktuální text a přílohy. Automatické předčítání musí odpovídat původně schválenému cíli. Nové ruční přehrání je nový požadavek s novou kontrolou. Zachovat [požadavek na shodu finálního textu Realtime syntézy](../provider-model-lifecycle/07-overeni.md).

## 5. Soukromí a práva

### Kdo určuje důvěru připojení

Oprávněná osoba na dané instanci zvolí **Privátní** nebo **Externí**, u importu může rovněž zvolit **Převzít od vydavatele**. V instalaci bez účtů je to místní operátor. Při více uživatelích správce profilu ve svém rozsahu, u importu správce jeho místních voleb. Uživatel přiděleného agenta nemůže přepsat společnou důvěru. Volba platí pro všechny schválené služby tohoto připojení. Pokud má organizace odlišná pravidla pro dvě služby téhož výrobce, použije oddělené profily. Místní důvěra může být udělena i vzdálené bráně zpracovávající obsah přes další poskytovatele.

Při založení přímého profilu předvolit Privátní pro Ollamu a ComfyUI bez ohledu na síťové umístění. U ostatních předvolit Externí. Je to výchozí hodnota formuláře, kterou lze změnit. Vlastní volba platí i po normalizaci, změně ceny, restartu, novém načtení anebo změně výchozího modelu. Vhodné smluvní podmínky mohou být důvodem označit za privátní i veřejně provozovaný účet. Umožnit to bez seznamu povolených výrobců i budoucímu konektoru, například pro Anthropic. Štítek nevyjadřuje ověření SLA aplikací.

U přímého připojení uložit volbu s revizí, aktérem, časem a identitou schváleného účtu. U [importu](06-sdileni.md) uložit způsob určení důvěry vedle místního výběru služeb a držet ho odděleně od publikovaného údaje. V převzatém režimu je výsledkem platná klasifikace vydavatele. Bez doložitelné hodnoty nelze splnit požadavek Pouze privátní. U místního přepsání je výsledkem výslovná volba správce importu. `IsPrivateProvider` u převedeného profilu vyjadřuje až tento výsledek. Starý vynucený údaj neslouží jako doklad výslovného rozhodnutí. V ceníku nebude další zdroj pravdy.

| Příklad | Pouze privátní | Vyžadováno lokální rozhodování |
|---|---|---|
| Přímá Ollama s doloženým místním rozhodováním, správce ji označil jako externí | Ne | Ano, pokud je zvolena platná lokální vazba |
| Firemní publikace z druhé instance, místně potvrzená jako privátní | Ano | Ne |
| Privátní přímý účet OpenAI | Ano | Ne |
| Dosud nepotvrzený profil po převodu | Ne | Posoudit samostatným pravidlem lokality |
| Místně potvrzená privátní Ollama se způsobilou lokální vazbou | Ano | Ano |

Tabulka hodnotí jen dvě uvedené podmínky za předpokladu dostupné operace. Jsou-li aktivní obě, musí projít obě. Privátní účet může být placený, vzdálený a používat Realtime. Neblokuje oznámení o vyřazení modelu ani nezískává výjimku ze síťových pravidel. Lokální adresa, druh ovladače, výrobce, živý katalog, cena, zdrojový příznak důvěry a úspěšná zkouška nemění místní volbu.

**Pouze privátní** je omezení inferencí, které tato instance sama vybírá. Kontroluje se u chatu, přepisu, předčítání, obrázků, rozhodování, povinných kontrol i další inference vyvolané nástrojem. U importu je příjemcem vybraná firemní služba. Vydavatel vynucuje vlastní pravidla pro svoji část. Nedovozovat, kam služba uvnitř předává práci. Nástroje s jiným účelem, běžné síťové přenosy, přístup ke zprávám, telemetrie a uchování historie mají vlastní omezení. Neoznačovat tuto politiku jako záruku, že nic neopustí počítač.

- Pravidla nasazení, prostoru, přidělení a vlastníka se skládají průnikem. Žádný požadavek či vložený krok nesmí rozšířit rozsah nadřazeného omezení. Při přechodu mezi agenty či spuštění podřízeného workflow se omezení přenáší. U samostatného nového použití se vyhodnocuje znovu.
- Při změně identity cíle, účtu, zdroje či publikace pozastavit původní souhlas. Při rotaci klíče pod doloženě stejným účtem zneplatnit rozběhnutá rozhodnutí. Pokud totožnost nelze doložit, vyžádat nové potvrzení. Přejmenování, cena a aktualizace katalogu samy o sobě souhlas nezruší.
- Pokud se mění jen výchozí model, prověřit použití, která ho dědí. Při změně příjemce nebo důvěry zneplatnit dotčená potvrzení. Změna důvěry nikdy sama nespustí placené volání.

### Místo provedení a krátkodobá dostupnost

Ponechat čtyři nezávislé informace podle [návrhu lokality a dostupnosti](09-lokalita-a-dostupnost.md). Uložení druhého příznaku `IsLocal` vedle `IsPrivateProvider` na profilu by nedokázalo popsat rozdíly mezi dvěma modely ani změnu hostitele po přenosu.

| Pracovní kontrakt | Účel | Vlastník |
|---|---|---|
| `ProviderTrustMode` | Převzatá nebo místní klasifikace s kontrolou původu. Převzetí platí jen u importu. | ProviderManagement |
| `InferencePlacement` | Doložené umístění daného výpočtu vůči hostiteli. Odlišit fyzické provedení od síťové adresy. | Popis konkrétního nasazení a ovladač |
| `InternetRequirement` | Potřebuje internet, ověřeno bez internetu nebo zatím neznámé. Zahrnuje vstup, autentizaci, závislosti a získání výsledku. | Vyhodnocení konkrétní služby a zvolených parametrů |
| `InferenceAvailability` | Časově omezený stav, rozsah důkazu, důvod a čas platnosti. Dostupný katalog je slabší důkaz než připravená operace. | Provádějící hostitel |
| `InferenceExecutionConstraints` | Podmínky skutečného běhu. Požadavek na privátní službu, provedení na tomto hostiteli a nezávislost na internetu lze kombinovat. | Vlastník požadavku, který smí pravidla pouze zpřísnit |

Rozšířit existující výpočet nabídky o údaje ze stejného vyhodnocení. V první fázi preferovat pozorování z provozu. Doplnit pouze volitelný, výslovně bezpečný způsob ověření bez inference u ovladačů, které ho umějí. Krátkodobý stav uložit v omezené paměti hostitele odděleně od revizí konfigurace a historie schválení. Změna dostupnosti sama nevyvolá `ProviderHealthChangedAsync`, zápis profilu, novou publikaci ani zastavení funkčního přenosu.

Při výběru použít nejprve oprávnění a omezení, pak filtr pohledu. Před spuštěním zkontrolovat skutečný model a nutné části na konkrétním hostiteli. Do pokračování přenést omezení běhu, nikoli snímek dostupnosti z editoru. Nedostupnost a vypršení důkazu řešit podle zvoleného omezení. V běžném režimu samotné neověření nemá zablokovat ručně konfigurovanou službu. Pro povinný omezený běh vyžadovat splnění podmínek. Při odpojení po přijetí úlohy ověřit dokončení, nezačínat druhou úlohu.

### Administrace, výběr a vykonání

| Činnost | Minimální pravidlo |
|---|---|
| Změna klíče, cíle nebo služeb | Oprávnění ke správě daného profilu, kontrola revize i vlastníka tajemství. Změna hranice příjemce zneplatní předchozí schválení dotčených užití. |
| Přidělení služby agentovi | Právo upravit konkrétního agenta a přiřadit konkrétní službu v daném pracovním prostoru. Zobrazit jen povolený název, modely a nutné informace o příjemci. |
| Zapnutí hlasu přiřazeného agenta | [Omezený editor identity](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Pages/Components/AgentDetailsDialog.Identity.cs#L86) a [kontrola při zápisu](../../../src/App/CanDoItAll.Web/Collaboration/SharedProjectAssistant.cs#L135) zůstávají omezené na příznak, pokud je vůbec dostupný. Vypnutí nebo zapnutí nesmí vymazat ani změnit skryté vazby. |
| Zkouška a provedení | Znovu ověřit identitu, oprávnění vykonat operaci, aktivní přidělení a politiku. Právo editovat ani právo vidět nabídku samo nestačí k placenému testu. |
| Průřezový přehled | Zachovat [samostatná oprávnění](../../../src/App/CanDoItAll.Web/Api/WebEditingUiAccess.cs#L119) operátora či správce a jednotlivých oblastí. Nezveřejňovat cizí názvy, identifikátory ani skryté počty. Neúplné čtení neoznačit za nulový dopad. |

Odlišit sdíleného agenta v aplikaci a naimportovaného poskytovatele. U prvního hostitel znovu zkontroluje [oprávnění skutečného volajícího](../../../src/App/CanDoItAll.Web/Collaboration/SharedProjectAssistant.cs#L631) a verzi konfigurace. Druhý smí vykonat jen operace výslovně publikované zdrojem. Přidání hlasu na původní připojení nesmí rozšířit již existující publikaci. Nové [sdílení v2](06-sdileni.md) používá omezené meziserverové operace. Token zdroje nelze použít přímo v ovladači výrobce.

### API a kompatibilita

- Zachovat [stávající samostatné API](../../agent-voice-api.md). Pro nahrávky přidat adresu vázanou na agenta, navrženě `POST /api/agents/{agentId}/voice/transcriptions`. Zachovat stávající tělo multipart a přesné limity. Pro syntézu využít existující `agentId`. Obě cesty ověří oprávnění, dostupnost agenta a výběr serverem. Nepřijímat URL ani klíč v požadavku.
- Přímá operace bez agenta je samostatná služba pracovního prostoru. Před převodem profilu vyřešit dosavadní klienty podle [návrhu API](05-api.md). Na instalaci s omezenými přiřazeními může správce tuto cestu zakázat samostatně. Interní volání z chatu nesmí zahodit kontext agenta a použít ji po zamítnutí.
- Explicitní `voiceId` z API je přípustný jen mezi povolenými hlasy vybraného modelu a v rozsahu daného agenta. Neplatný hlas nikdy nenahrazovat jiným. Rozlišit chybějící právo, neplatnou volbu, souběžnou změnu a nedostupnou službu bez prozrazení cizích profilů.
- Při práci přes [workflow settings](../../../src/App/CanDoItAll.Web/Api/WorkflowsApi.cs#L341) zachovat redakci hlasu, práva workflow i dodatečná práva agentů, původní revizi a význam vynechaného hlasu. Všechny vstupní cesty musí procházet stejnou kontrolou jako UI. Samotný přesun formuláře do Providers nesmí vyžadovat klíč správce profilu.
- Pro nové volby vracet úzkou, oprávněními omezenou nabídku podle konkrétního kontextu. Katalogový dotaz nesmí vracet tajemství ani odkrýt ostatní služby profilu. Změny smluv zahrnout do OpenAPI a kontroly starých klientů. Nic z návrhu nyní nemění publikované API.
