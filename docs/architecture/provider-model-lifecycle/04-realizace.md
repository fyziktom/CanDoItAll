# 4. Plán změn a kritéria přijetí

[Zpět k návrhu](README.md) · [Mapa vazeb](01-inventar.md) · [Detekce](02-detekce.md) · [UX a práva](03-pruvodce.md)

Tato kapitola zachycuje původní plán. Viz [aktuální rozsah implementace](07-overeni.md). Názvy nových datových typů jsou pracovní. Tabulka testů popisuje očekávané výsledky pro budoucí ověření.

## Nejmenší použitelná architektura

| Odpovědnost | Kde ji rozšířit | Co vrací |
|---|---|---|
| Identita cíle a schopnosti | Stávající neutrální smlouvy v AgentFramework.Models, u ovladačů použít dnešní druhy operací a protokolů. | `ModelTarget` složený z ID profilu, identity služby a příjemce, přesného ID nebo směrovacího ID, operace, odpovídajícího transportu a případného rozhodovacího protokolu. U hlasu přidat způsob přenosu a pro syntézu i účinný hlas. Samostatná identita varianty či digestu, pokud je známa. |
| Zjištění stavu | Ovladače v AgentFramework.Providers, katalogové konektory v ProviderManagement a existující pravidla pro sdílené zdroje. Parsování odpovědi využít společně se správou modelů. | `ModelObservation` s identitou zdroje, datem, úplností seznamu, rozsahem platnosti, dostupností a podporovanými schopnostmi. Důkaz z výpisu, dokumentace, nastavení a volání držet odděleně. |
| Inventura | Každý vlastník čte jen své povolené definice a vazby. Registrace v Composition. Společný kontrakt potřebují jen skuteční přispěvatelé z více modulů. | `ModelUse` nese typovaný druh pole, ID vlastníka, revizi, ID uzlu nebo kroku, uloženou a efektivní volbu, zdroj dědění, stav použití a podmínky běhu. Stabilní ID místo pořadí v kolekci nebo JSON cesty. |
| Posouzení a náhled | Aplikační koordinátor spojí podklady. Čisté porovnání požadavků využije stejné rozhodování jako runtime. | `ModelFinding` s důvodem a silou důkazu. `ModelChangePlan` sdružuje navržené změny dle vlastníka, očekávané revize, závislosti a nepřímé dopady. Nepřenáší celou konfiguraci ani přístupové údaje. |
| UI a uložení | [Rozhraní komponent](../ui-component-seams.md), [správa providerů](../provider-profiles-ui-pp1.md) a stávající editační služby. | Pohled dostane povolený stav a předá záměr. Výsledek obsahuje přijatou revizi nebo konkrétní další krok pro původní úložiště. |

Nevytvářet nový modelový server ani další kopii všech konfigurací. Začít stránkovaným průchodem po aktivních definicích a dosažitelných revizích. V jednom průchodu vést navštívené dvojice objekt a verze kvůli opakovaným referencím a cyklům. Uchovat různé cesty použití a odlišné požadavky na stejný model. Dlouhé čtení rozdělit po modulech a hlídat změny revizí. Nedržet databázovou transakci při síťové operaci nebo čekání na souhlas. Případný index zavést až podle měření. Musí jít znovu sestavit z autoritativních dat.

**Kontrola musí být skutečně bez změn.** Před použitím čtecí metody ověřit, zda při načtení nepouští normalizaci se zápisem, opravu katalogu, import, přepočet cen nebo aktualizaci diagnostiky. Původní reprezentaci číst přes nemutující projekci vlastníka. Normalizovanou kopii použít jen pro výpočet chování běhu. U starších dat, kde chybí původ hodnoty, označit jistotu jako neznámou.

## Pravidla pro výchozí profily a dřívější instalace

Oddělit předvolbu při založení, spravovaný návrh katalogu, explicitní uživatelskou volbu, import z cizího zdroje a údaj zjištěný při běhu. Neslučovat je do jediného příznaku „managed“.

| Původ hodnoty | Při nové verzi aplikace |
|---|---|
| Nový objekt | Vytvořit z aktuální předvolby pro daný účel a podporovaný transport. Před aktivací ověřit, že ji daný poskytovatel nabízí. |
| Vazba skutečně dědí | Zachovat dědění. Před změnou rodiče přepočítat dopady pro všechny relevantní odpovědnosti a uvést je v náhledu. |
| Spravovaná hodnota s doloženou verzí předlohy | Porovnat poslední použitou předlohu, uloženou hodnotu a novou předlohu po jednotlivých polích. Automaticky obnovovat lze neúčinná popisná metadata. Model, příjemce dat, oprávnění, ceny či parametry s dopadem na běh potvrdit. I změna nabídky může změnit výběr providera. |
| Lokální úprava, shoda s dřívějším defaultem bez známého původu, explicitní instalace či import | Zachovat a navrhnout rozdíl. Návrat ke spravované předvolbě je samostatná výslovná akce. Rozlišit „zachovat tuto hodnotu“ a „připomenout později“. |
| Sdílená publikace | Udržovat identitu a původ dle vlastníka. Lokální výběr opravovat jen v rámci dostupného rozsahu. Změna publikace či odebrání modelu vyžaduje posouzení dopadu pro odběratele. |

U nových spravovaných hodnot uložit identitu předlohy, její revizi a původ pole tam, kde tento údaj vlastník skutečně potřebuje. Ruční změna přebírá vlastnictví pole i při shodě hodnot. U existujících konfigurací nejdříve porovnat s doloženými záznamy importu a předchozí správy. Neodvozovat souhlas z textu, času posledního zápisu ani shody názvu profilu. Opravenou hodnotu chránit proti pozdější reinstalaci, synchronizaci i automatické opravě spravovaných agentů.

První lokální inventura nemusí přidávat tabulky ani měnit schéma. Trvalé důkazy o změnách, původu polí, odložení a obnovení dávky mohou vyžadovat nové úložiště. Preferovat existující revize a potvrzení operací. Případnou migraci přidat za [PostgreSQL baseline](../../operations/postgresql-beta-baseline.md) v úplném návrhovém modelu. Zachovat načtení starších souborových katalogů, starších záloh i konfigurací bez nových polí. Při přenosu na jiný počítač zahodit dřívější platnost ověření přístupů a lokálních modelů.

## Jak provést schválený plán

1. **Sestavit.** Vázat plán na původní identitu, aktivaci databáze, pracovní prostor, oprávnění, čas platnosti, revizi pravidel, otisk profilu a vybraný soubor změn. Klient vrací jen identitu návrhu a výběr povolených možností. Na serveru dopočítat ověřený rozdíl včetně nepřímých změn trasy, parametrů a ceny. Všechny změny jednoho objektu připravit společně.
2. **Před potvrzením přepočítat.** Znovu načíst původní revize, dostupnost, oprávnění, publikace a relevantní množinu závislostí. Nový dědící agent, změna projektu, jiný digest nebo přesun na jiný profil zneplatní příslušnou část plánu. U sdíleného dopadu, pro který nelze ochránit úplnost ani v okamžiku zápisu, vyžádat vlastní řízenou operaci mimo dávku. Nepoužívat nově načtený token jako náhradu původního souhlasu.
3. **Připravit nový cíl.** Ověřit povolenou dostupnost, cenu, parametry, případnou způsobilost pro rozhodování a kompatibilitu promptu. Pokud doplnění katalogu samo mění implicitní směrování, nejdříve vyžádat vyřešení těchto vazeb. Původní cíl ponechat do vyřešení závislostí. Neprovádět skryté vytvoření profilu ani kopii tajemství.
4. **Ukládat po vlastnících.** Každému kroku přiřadit stálé ID operace a otisk záměru, před zahájením trvale zaznamenat pokus. Použít původní autorizaci a podmíněný zápis. Po úspěchu uložit přijatou revizi, vyhodnotit vedlejší účinky a ověřit uloženou hodnotu. Další závislé kroky smějí pokračovat jen při očekávaném výsledku. Při konfliktu předložit nový rozdíl. Při ztrátě oprávnění zastavit, bez výdeje chráněných výsledků.
5. **Publikovat zvlášť.** Je-li potřeba draft, nová verze, přesměrování plánu nebo nové schválení přenosu, vyžádat příslušný krok. U politik firewallu zachovat [kvalifikaci](../decision-models-prompt-firewall/16-model-qualification.md) a [životní cyklus publikace](../decision-models-prompt-firewall/17-policy-lifecycle.md). Žádné automatické vypnutí ochrany nebo přepnutí na cloud.
6. **Přepočítat výsledky.** Porovnat nový průchod se schváleným očekáváním. Rozlišit „uloženo“, „účinné pro nová spuštění“, „stará vazba stále dosažitelná“ a „ověřeno skutečným voláním“. Případné odebrání původní hodnoty z nabídky bude nové rozhodnutí po kontrole platných referencí a publikací. Historii ponechat.

### Původní hranice zápisů

| Vlastník | Zachovat |
|---|---|
| Profil | [ProviderEditorCommands](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Services/ProviderEditorCommands.cs#L58-L68), [registr](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/Administration/DatabaseProviderProfileRegistry.cs#L118-L149), `ExpectedConcurrencyToken`, odmítnutí přepisu importu a [ověření nepotvrzené mutace](../provider-concurrent-editing.md). |
| Agent | [Otevření](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Services/AgentConfigurationOpening.cs#L35-L61), [příkaz](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Services/AgentEditorCommands.cs#L31-L54), [katalog](../../../src/MAF/Common/CanDoItAll.AgentFramework.Core/Catalog/AgentFrameworkWorkspaceCatalogService.Agents.cs#L38-L94) a `ExpectedUpdatedAtUtc`. Ověřit i zachování nesouvisejících práv nástrojů, instrukcí a rozšíření. |
| Hlas | [Původní session](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Pages/Components/AgentVoiceSettingsSession.cs#L138-L160) a [AgentVoiceService](../../../src/MAF/Common/CanDoItAll.AgentFramework.Voice/AgentVoiceService.cs#L22-L39). `UpdatedAtUtc` patří společnému nastavení. Konflikt jiného pole se nesmí obejít načtením novějšího data. |
| Workflow, komponenta | [WorkflowDocumentOwner](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Pages/Authoring/WorkflowDocumentOwner.cs#L35-L63), [verze definice](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Persistence/PersistentWorkflowStores.cs#L196-L233) a [revize komponenty](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Persistence/PersistentWorkflowStores.cs#L625-L747). Zachovat `ExpectedVersionId` a `ExpectedRevision`. |
| Proces | [Připuštění změny](../../../src/Modules/CanDoItAll.Modules.Processes/Services/ProcessAuthoringAdmissionPolicy.cs#L38-L59), [příkaz nad krokem](../../../src/Processes/CanDoItAll.Processes.Application/ProcessStepAuthoringAdapter.cs#L11-L60), [úložiště](../../../src/Processes/CanDoItAll.Processes.Persistence/EfProcessAuthoringStore.cs#L109-L145). `ExpectedVersionToken`, `OperationId`, zděděná revize a životnost projektu. |
| Simple Chat | [Webový přístup](../../../src/App/CanDoItAll.Web/Composition/WebLlmChatEditing.cs#L15-L65) a [služba definic](../../../src/MAF/SimpleChats/CanDoItAll.AgentFramework.Llm.SimpleChats.Application/Application/LlmChatDefinitionApplicationService.cs#L148-L214). Pozorovaný token, nová revize a původní historie. |

Pozor na [ProviderEditingWrites](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/Administration/ProviderEditingWrites.cs#L21-L36), [WorkflowChanges](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Services/WorkflowChanges.cs#L38-L45) a [LlmChatWriteAdmission](../../../src/MAF/SimpleChats/CanDoItAll.AgentFramework.Llm.SimpleChats.Application/Application/LlmChatWriteAdmission.cs#L21-L42). Při absenci kontextu se některé kontroly editoru neprovedou. Průvodce musí odmítnout zápis bez platného kontextu, i kdyby vnitřní služba zvládla operaci technicky provést. Nevolat vlastníky přímo z neautorizovaného procesu na pozadí.

### Přerušení a návrat

Příklad se dvěma úspěšnými kroky a konfliktem u třetího. Zachovat oba přijaté výsledky, zastavit závislé kroky a ukázat aktuální revizi třetího objektu. Zbývající nezávislé položky dokončit jen v mezích původní volby. Po zavření okna reprojektovat výsledek z trvalého záznamu a vlastníků. Přerušené potvrzení nemá znamenat druhé spuštění.

- Rozlišit zamítnutí před zápisem, konflikt, potvrzený zápis s chybou následné aktualizace a nepotvrzený výsledek. V posledním případě nejdřív ověřit původní pokus. Kde vlastník nemá ověřitelný záznam, ponechat ruční kontrolu. Neposuzovat výsledek jen podle dnešní shody řetězce.
- Audit nese aktéra, čas, bezpečnou identitu cíle, předchozí a přijatou revizi, schválenou změnu polí, důvod, verzi pravidel a výsledek. Nepřenášet celé JSON, klíče, texty promptů, přepisy ani nahrávky. Pro návrat použít autorizovanou původní revizi nebo minimální chráněný rozdíl.
- Návrat je nová podmíněná operace nad stále platným výsledkem. Znovu ověřit dostupnost, oprávnění, návaznosti a způsobilost původního modelu. Po odstavení původního API nabídnout jiné řešení. Přepsat mezitím upravený objekt nebo automaticky opakovat zpoplatněnou akci je nepřípustné.

## Dvě souběžné větve plánu

Nejdřív sladit typovanou identitu cíle a pravidla ověření. Poté mohou obě větve postupovat současně. Písmena A a B označují oblasti práce. Nevyžadují konkrétní uspořádání Git větví ani vydání celé funkcionality najednou.

| Společné minimum | Větev A poskytuje | Větev B používá |
|---|---|---|
| Cíl | ID profilu, vlastník služby a pravidel, ověřený příjemce, účel, hlasový protokol, přesné ID modelu a případně hlas | Katalog, pravidla náhrad, rozsah platnosti pozorování a náhled změny trasy |
| Schopnost | Rozlišení souboru, živého vstupu, HTTP výstupu a Realtime výstupu. Podporované hlasy, formáty, parametry a druh ověření. | Kandidáty filtrované podle operace. Neověřená schopnost vyžaduje kontrolu. Změna protokolu či příjemce vyžaduje samostatné schválení. |
| Vlastnictví | Nemutující popis vazeb, původní revize, samostatná autorizovaná zkouška kandidáta a podmíněný zápis přes službu hlasu | Průvodce smí nabídnout náhled nebo odkaz na editor pouze pro podporované, povolené kroky. Nikdy nezískává klíč ani nepřebírá audio. |

### A · Hlasové služby

| Etapa | Rozsah | Kritérium dokončení |
|---|---|---|
| A0 · Ochrana existujících instalací | Zmapovat stávající adresy, oddělit veřejné OpenAI od firemní kompatibility. Prioritně řešit upozornění na 6. leden 2027 a zachování starých HTTP nastavení. | Chování platných místních instalací se nezmění. Žádný automatický přechod do cloudu nebo na jiný protokol. |
| A1 · Samostatné HTTP | Zajistit STT a TTS v samostatném hlasovém profilu, vlastní adresy a pověření, ruční konfiguraci bez katalogu, formáty, perzistenci a historii. | Ověřeno skutečné HTTP na místním PC, oba směry i oddělené profily, bez internetové závislosti. |
| A2 · Realtime syntéza | Izolovaná relace, ochrana výstupu, posouzení věrnosti řeči, bezpečné dokončení, cena a storno. Začít už po A0 paralelně s A1 kvůli termínu OpenAI. | Doložená syntéza přes nový protokol na podporovaném účtu, platný výsledek v přehrávači a přes API. Nevyhovující čtení nenabízet pro úlohy vyžadující doslovnost. |
| A3 · Živý přepis | Samostatný vstup pro živý mikrofon, pořadí částí, konečný přepis, zachování souborového režimu. | Živé diktování i nahrávky fungují nezávisle. Dílčí výsledek nikdy nevyvolá akci. |
| A4 · Společná akceptace hlasu | Editory, náhled bez zápisu, oprávnění, upgrade, restart, výpadek, oba směry v různých kombinacích. | Splněná [místní matice](06-lokalni-overeni.md) pro deklarované režimy, samostatně doložený lokální i vzdálený provoz. |

### B · Dostupnost a řízené aktualizace modelů

| Etapa | Rozsah | Kritérium dokončení |
|---|---|---|
| B1 · Pozorování | Nezávislé čtení katalogu, stav a zdroje, OpenAI a Ollama, řízené, vlastní i sdílené profily, původ předvoleb. | Rozlišit ohlášený konec, chybějící přístup, výpadek a neslučitelnost. Kontrola nic nezmění. |
| B2 · Inventura | Profil, hlas, agent, workflow a Simple Chat, dále procesy, projekty, plánovač, Galerie, sdílení a firewall. Započítat připnuté verze a dědění. | U každé oblasti doložit pokrytí a oprávnění. Nepokryté oblasti nezobrazit jako bezchybné. |
| B3 · Editory a průvodce | Společný stav, podpora jednotlivé opravy, průvodce s náhledem a navigací do editorů. | Shodné důvody i cíle, ověřené dopady bez úniku dat, žádný nevyžádaný zápis. |
| B4 · Řízené změny | Trvalé potvrzení po vlastnících, konflikt, restart, návrat a následná kontrola. | Každá cesta prokáže ochranu proti opakování a ztrátě práv. Citlivé změny zůstávají u specializovaných editorů. |
| B5 · Průběžná údržba | Aktualizace pravidel, správcem povolená pravidelná kontrola, odklad upozornění a přenos mezi instalacemi. | Aktualizace bez nového sestavení. Offline režim, odebrání oprávnění a neplatný balíček nepoškodí konfiguraci. |

**Společná kontrola před vydáním.** Po A0 a B1 ověřit dva profily se stejným ID modelu a různou autoritou. Po A1 a B2 potvrdit offline inventuru. Po A2 a B3 zkontrolovat nabídku nové syntézy a odmítnutí nevhodného hlasu. Po A3 a B4 ověřit změnu během přepisu a zásah starého klienta. Po A4 a B5 zopakovat upgrade a návrat s novou revizí pravidel. Dokud příslušný ovladač nebo zkouška chybí, průvodce může pouze vysvětlit dostupné možnosti. Připravenost jednotlivých režimů vykazovat odděleně.

## Ověření pro budoucí implementaci

| Scénář | Co musí prokázat |
|---|---|
| Dvě verze aplikace a starý profil | Instalovaný host s vypnutými seedy i běžný host se zapnutými. Prázdný údaj, vlastní hodnota rovná staré předvolbě, rozhodovací katalog, explicitní import, upravený agent. Opakovaný upgrade i restart zachovají úpravy. |
| Katalog | OpenAI s datem, bez atributu, s `null`, přesným snapshotem, druhou stránkou, neúplnou odpovědí, 401/403/404/429/5xx a rozdílem dvou účtů. Stejně pojmenovaný model na jiné službě nedostane chybný termín. Ollama s odlišným digestem, smazaným tagem, offline serverem a modelem jen pro embeddingy. |
| Operace | Samostatně agent s funkcemi, workflow se schématem, Simple Chat, decision, přepis, syntéza a obraz. Ověřit reálný odeslaný model, parametry, transport, rozpočet a ochranu dat. U testů s živými poskytovateli mít schválenou cenu a izolovaná data. |
| Graf vazeb | [Příklad pěti změn](03-pruvodce.md), cyklus odkazů, podworkflow, naplánovaná stará verze, sdílená kopie, implicitní přepnutí poskytovatele a změna s vedlejším vydáním promptu. Původní revize, historie a běžící úlohy beze změn. |
| Přístup | Místní operátor, správce s omezeným rozsahem, uživatel pouze ke čtení, člen s dílčí editací, cizí projekt a odvolané přiřazení. Ověřit i počty, stránkování, export, přímý odkaz a znovupoužití plánu v jiném datasetu. Nula úniků a nepovolených zápisů. |
| Souběh a přerušení | Dvě okna upraví tentýž objekt. Nový dědící objekt po náhledu. Ztráta odpovědi po uložení, změna pověření, pád mezi souborovým a SQL zápisem a restart. Žádná duplicitní revize ani dvojí účtování. |
| Rozhraní a výkon | Skutečný prohlížeč, klávesnice, velké i zúžené okno, dlouhé ID, pozdní odpověď po přepnutí profilu, zrušení a návrat do rozepsaného editoru. Změřit objem dat, čas do prvních výsledků a počet dotazů na profil. Žádná inference při prosté kontrole. |

Navázat zejména na [testy ovladačů](../../../tests/Unit/CanDoItAll.Tests.Unit/AgentFramework/Providers/ConcreteProviderDriverTests.cs), [hlasu](../../../tests/Unit/CanDoItAll.Tests.Unit/AgentVoiceTests.cs), [spravovaných agentů](../../../tests/Unit/CanDoItAll.Tests.Unit/ManagedSeedProviderFallbacksTests.cs), [obnovení katalogu](../../../tests/Components/CanDoItAll.Tests.Components/ProviderCatalogRefreshTests.cs), [oprávnění přiřazených účtů](../../../tests/Playwright/CanDoItAll.Tests.Playwright/SharedAccountAssignmentBrowserTests.cs), [dvou instalací](../../../tests/Playwright/CanDoItAll.Tests.Playwright/SharedProviderTwoInstanceUiAcceptanceTests.cs) a [živých volání](../../../tests/Playwright/CanDoItAll.Tests.Playwright/LiveProviderObservationTests.cs). Při budoucích změnách zdrojů dodržet [postup testování](../../testing.md) a [pravidla souběhu](../concurrent-mutations/README.md).
