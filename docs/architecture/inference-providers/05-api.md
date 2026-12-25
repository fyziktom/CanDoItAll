# 5. API pro správu, výběr a provedení inference

[Rozhodnutí](README.md) · [Architektura](03-architektura.md) · [Sdílení](06-sdileni.md) · [Testování](07-testovani.md)

Statická revize `8da0b798c`. Názvy nových operací, cest, práv a polí jsou návrh k revizi. Stávající API se touto dokumentací nemění.

## 1. Co dnes klient skutečně může volat

[Registrace HTTP API](../../../src/App/CanDoItAll.Web/Api/ApiEndpointRouteBuilderExtensions.cs#L34) se řídí konfigurací hostitele. Při vypnuté autorizaci se například vůbec nemapují `/api/decisions`, správa firewallu, testovací sady promptů a katalogy vzdálených šablon. [Pravidla sekcí](../../../src/App/CanDoItAll.Web/Api/ApiSectionAuthorization.cs) odlišují čtení, zápis a výslovně určené vykonání. Při posouzení přístupu je třeba číst i filtr, službu a kontrolu konkrétního zdroje. Například komentář o libovolném platném tokenu u seznamu providerů není spolehlivým popisem dnešního mapování.

V tabulce je vynechán společný začátek `/api`. Výčet zachycuje vstupy, na kterých záleží při změně příjemce dat.

| Oblast | Současná cesta a význam | Dopad změny |
|---|---|---|
| Správa připojení | [Providers](../../../src/App/CanDoItAll.Web/Api/AgentsApi.cs#L157) nabízí `GET/POST /agents/providers`, `GET /agents/providers/{id}/editor`, `DELETE /agents/providers/{id}` a `POST /agents/providers/mutations/verify`. Seznam vrací i vypnuté profily, importy a podrobnou konfiguraci. Zápis celého formuláře používá `expectedConcurrencyToken`. Importovaný profil nelze běžným zápisem upravit. | Široký seznam není bezpečná nabídka pro každý editor. Oddělit správu a zúžené volby. Zápis starého formuláře nesmí zahodit služby nebo změnit důvěru. |
| Diagnostika | `POST /agents/providers/{id}/test`, `test-chat` a [`chat-completions/stream`](../../../src/App/CanDoItAll.Web/Api/AgentProviderEventsApi.cs#L19) vyžadují při autorizaci `api.agents.execute`. SSE zde přenáší stav a konečný výsledek. [`ollama-modelfile`](../../../src/App/CanDoItAll.Web/Api/ProviderModelMaintenanceHttpAccess.cs) kontroluje také právo zápisu. | Test chatu přímo předává obsah. Test spojení nedokládá funkční řeč. Vytvoření modelu na serveru nelze zaměnit za načtení seznamu. |
| Definice agentů | [`/agents`](../../../src/App/CanDoItAll.Web/Api/AgentsApi.cs#L31), `bootstrap`, detail, klonování, šablona, export, import, [`import-package`](../../../src/App/CanDoItAll.Web/Api/AgentPackageImportApi.cs#L67), [`by-external-key`](../../../src/App/CanDoItAll.Web/Api/AgentExternalProvisioningApi.cs) a [politika rozhodování](../../../src/App/CanDoItAll.Web/Api/AgentDecisionPolicyApi.cs). | Zachovat výběr služby, vlastnictví, omezení a revize přes všechny zápisy. Balíček dnes může vypustit nevyřešený odkaz. U nové vazby musí zůstat stav „vyžaduje přiřazení“, jinak by se mohlo spustit dědění. |
| Agent za běhu | [`POST /agents/{id}/chat`](../../../src/App/CanDoItAll.Web/Api/AgentsApi.cs#L296), `execution-runs` s ID agenta i bez něj, [varianty se streamem](../../../src/App/CanDoItAll.Web/Api/AgentEventsApi.cs), pokračování po schválení a obnova. [`/agents/attachments/images`](../../../src/App/CanDoItAll.Web/Api/AgentAttachmentsApi.cs) připravuje přílohu. | Cíl odvodit ze skutečného agenta běhu. Zkontrolovat obrázek ve zprávě i nástroj generování. Právo uložit přílohu nedovoluje odeslat ji k analýze. |
| Samostatný hlas | [`POST /agents/voice/transcriptions` a `speech`](../../../src/App/CanDoItAll.Web/Api/AgentVoiceApi.cs#L25) mají právo vykonání agentů. Přepis nezná agenta, syntéza volitelně načte jeho hlasové oprávnění a preferenci. Žádná z těchto cest nespouští rozhovor. | Zachovat klienty bez agenta, přidat adresný přepis. Nahraný soubor se nesmí přepnout na živou relaci podle režimu mikrofonu. |
| Workflow | [`GET/POST /workflows/settings`](../../../src/App/CanDoItAll.Web/Api/WorkflowsApi.cs#L341) chrání hlas navíc právy agentů. [`GET /workflows/provider-options`](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Persistence/PersistentWorkflowStores.cs#L578) filtruje účel Chat včetně vypnutých profilů. [Komponenty, definice a běhy](../../../src/App/CanDoItAll.Web/Api/WorkflowsApi.cs#L68) mají samostatnou validaci, import, export, publikování, test a start. | Starou odpověď zachovat pro chat. Novou nabídku svázat s operací konkrétního uzlu. Ověřit také kopie v komponentách, definici při publikování, spuštěnou verzi a obnovení. |
| Simple Chat | [`GET /llm-chats/provider-options`](../../../src/App/CanDoItAll.Web/Api/LlmChatDefinitionEndpoints.cs#L92) vrací povolené chatové volby včetně parametrů uvažování. [`POST /llm-conversations/{id}/turns`](../../../src/App/CanDoItAll.Web/Api/LlmChatOperationsApi.cs#L21) zahajuje operaci sledovanou přes `/llm-chat-operations`. | Zachovat oddělená práva čtení, správy, vykonání, zrušení a vypořádání. Původní konverzaci při změně šablony nepřesměrovat. |
| Rozhodnutí, firewall a zkoušky | [`POST /decisions`](../../../src/App/CanDoItAll.Web/Api/PromptProtectionApi.cs#L125) vyžaduje `api.llm-chats.execute`. [Klasifikátor](../../../src/App/CanDoItAll.Web/Api/PromptProtectionApi.cs#L70) vyžaduje lokální cíl. [`/prompt-gallery/test-suites/experiments`](../../../src/App/CanDoItAll.Web/Api/PromptTestSuiteApi.cs#L59) má vlastní nabídku `targets`, provedení a pokračování. | Zapojit přímé volání, simulaci, zkoušku i dávku. Zachovat časově omezenou správu firewallu a oprávnění galerie. |
| Procesy a vykazování | [`/processes/launch/check`, `launch` a `runs/{id}/dispatch`](../../../src/App/CanDoItAll.Web/Api/ProcessesApi.cs#L37) mohou vést k dalším operacím. [`GET /agents/usage`](../../../src/App/CanDoItAll.Web/Api/AgentsUsageApi.cs#L10) odlišuje pokrytí zdrojů i práva. | Zohlednit kontrolu před spuštěním, následné kroky, výběr agenta a plánované běhy. Zachovat původní identitu účtovaných volání a odlišit neznámou spotřebu od nuly. |
| Publikace a import | [Katalog](../../../src/App/CanDoItAll.Web/Api/SharedProviderCatalogApi.cs#L19) má nativní a kompatibilní výpis modelů. [Přímé sdílené volání](../../../src/App/CanDoItAll.Web/Api/SharedProviderInferenceApi.cs#L44) dnes mapuje Responses, Chat Completions a tvorbu obrázků. | [Sdílení v2](06-sdileni.md) řeší i zvuk a rozhodování. Oprávnění pro meziserverovou inferenci je oddělené od místní správy, přiděleného agenta a načtení šablony. |

V mapování není univerzální místní API pro zjištění všech modelů připojení ani samostatná obecná místní tvorba obrázku odpovídající sdílenému rozhraní. `/agents/capabilities` spravuje dovednosti agenta. `/memory-providers` zůstává samostatnou oblastí.

## 2. Navržené smlouvy

### Správce připojení

Využít [vlastníka správy profilů](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/Administration/ProviderRuntimeAdministrationService.cs) a jeden zápis připojení. Nová verze formuláře pod `/api/agents/providers` ponese explicitní `schemaVersion`, typované operace, povolené modely s parametry, jejich výchozí volby a místní označení **Privátní**. Důvěru stanoví oprávněný uživatel dané instance, bez odvozování z protokolu, adresy, jména modelu nebo deklarace vzdáleného vydavatele. U importu se tyto místní volby zapisují pouze přes samostatnou politiku.

| Navržená cesta | Smlouva |
|---|---|
| `POST /api/agents/providers/{id}/model-discovery` | Na výslovnou žádost načte nabídku pro uloženou revizi. Vrátí úplnost, původ, čas, ID, podložené operace, neznámé vlastnosti a případný termín ukončení. Nezmění profil. Pro import použije jen povolený katalog vydavatele. |
| `POST /api/agents/providers/{id}/service-tests` | Vyžaduje správu a oprávnění provést zkoušku. Přesná operace, revize, vybraný model a omezený vzorek. Vlastní test pro přepis, hlas či obrázek. Návrh před uložením smí použít jen již oprávněné připojení. |
| `GET/PUT /api/agents/providers/{id}/import-policy` | Režim důvěry a omezení importu s vlastní revizí. Změna se nedotkne vydavatele. Nová operace, kterou přidal vydavatel, se tím sama nepovolí. |

### Výběr při konfiguraci a informace při používání

Navrhuji oddělená čtení `GET /api/agents/{id}/inference-options`, `GET /api/workflows/definitions/{id}/inference-options` a `GET /api/llm-chats/{id}/inference-options` se společným typem výsledku a požadovanou operací. Nové definice bez ID použijí odpovídající cestu kolekce s právem založit definici. U existujícího workflow ověřit také uzel a verzi. V rozpracovaném návrhu lze filtrovat možnosti přísněji. Rozšíření proti uloženým omezením vyžaduje samostatné oprávnění a validaci změny.

Příklad výřezu odpovědi pro `GET /api/agents/{id}/inference-options?operation=transcribeSpeech` po místním schválení sdíleného přepisu.

```json
{
  "schemaVersion": 1,
  "operation": "transcribeSpeech",
  "options": [
    {
      "providerProfileId": "a0000000-0000-4000-8000-000000000001",
      "displayName": "Firemní přepis",
      "origin": "shared",
      "isPrivateProvider": true,
      "trustOrigin": "publisher",
      "protocol": "sharedV2",
      "serviceId": "c0000000-0000-4000-8000-000000000071",
      "models": [
        {
          "id": "speech-cs",
          "placement": "networkHost",
          "internetRequirement": "verifiedOffline",
          "availability": {
            "state": "ready",
            "checkedAtUtc": "2026-12-24T09:12:00Z",
            "validUntilUtc": "2026-12-24T09:13:00Z"
          }
        }
      ],
      "revision": "opaque-server-revision"
    }
  ]
}
```

`serviceId` je stabilní místní identita služby. U importu ji příjemce mapuje na konkrétní zdroj, publikaci a veřejné ID služby. Odliší tak i dvě služby se stejnou operací a protokolem. ID modelu je platné jen uvnitř vybrané služby. Nové přímé volání uvede `serviceId`, model a očekávanou revizi. Stejně pojmenovaný model na jiné službě požadavek nesplní.

Při dotazu na `synthesizeSpeech` tento profil chybí, pokud nabízí pouze Whisper. Výsledek nevrací klíč, síťovou adresu, `configurationJson` ani další nepřístupné účty. Prázdný úspěšný seznam a nedostupná služba mají odlišný výsledek. Uživatel přiděleného agenta bez práva změny uvidí v detailu rozhovoru pouze jeho výsledné funkce a bezpečné popisky příjemců.

Editor uloží výběr v dokumentu příslušného vlastníka s jeho původní revizí a očekávanou revizí vybrané služby. Identifikátor ani revize nejsou důkaz přístupu. Server znovu ověří dostupnost, oprávnění, pravidla modelu a důvěru. Další platné změny revize řeší při novém použití, bez trvalého zablokování nastavení po nesouvisející změně.

### Důvěra, místo provedení a dostupnost

Příklad zachycuje okamžik mezi kontrolou a vypršením její platnosti. Uvedený přepis je privátní díky převzaté klasifikaci. Poběží na jiném počítači v síti. Při výpadku internetu může být dostupný, ale nesplní podmínku provedení na hostiteli spotřebitele.

- **Zápis konfigurace.** U přímého připojení připustit `trustMode` s hodnotami `private` a `external`, u importu také `inheritPublisher`. U nových přímých profilů aplikovat předvolby jedině při založení, pokud oprávněný klient nezadal hodnotu. Starý klient nesmí změnit režim vynecháním pole. `isPrivateProvider` je kompatibilní projekce. Při neznámém výsledku u převedeného profilu vrátit pro starý příznak false a v novém pohledu stav `unresolved`. Explicitní false u Ollamy musí přežít zápis i načtení.
- **Čtení nabídky.** U cest `inference-options` umožnit volitelně `privateOnly`, `hostOnly`, `withoutInternet` a `readyOnly`. Filtry lze kombinovat. Vynechání zachová nabídku povolenou vlastníkem. Například `?operation=transcribeSpeech&hostOnly=true&withoutInternet=true&readyOnly=true` je přísný pohled při výpadku. Dostupnost se vztahuje na kombinaci operace, modelu a vstupních podmínek. Při různé dostupnosti hlasů nebo obrazových variant ji upřesnit v detailu varianty. Nelze-li ji určit, přiznat stav `unknown`.
- **Čerstvost.** Stav nese bezpečný důvod, čas pozorování, čas platnosti a případně doporučené další ověření. Výchozí GET nemění konfiguraci a nevykoná inferenci. U živého pohledu nepoužít revizi formuláře jako jediný klíč odpovědi. Pro první verzi vracet autorizovanou nabídku s `Cache-Control: private, no-store`. Při čtení mezipaměti hostitele zohlednit identitu volajícího.
- **Bezpečná kontrola.** Pro jednotlivý povolený cíl navrhuji `POST /api/agents/providers/{id}/availability-checks` včetně ID služby, modelu, varianty a revize, přístupný správci v jeho rozsahu. Smí vyvolat pouze nezpoplatněné ověření bez inference podle [pravidel měření](09-lokalita-a-dostupnost.md). Při chybějící podpoře vrátit neověřeno s důvodem. U běžného uživatele využít kontextovou nabídku bez přístupu k technickým adresám. Žádný skrytý přechod na `service-tests`.
- **Požadavek na provedení.** U nových příkazů oddělit `executionConstraints` od filtrů čtení. Klient může přidat `privateOnly`, `hostOnly` a `withoutInternet`. Vlastník omezení znovu uplatní serverově na skutečném vykonavateli včetně pokračování a nástrojů. Pole `readyOnly` patří výlučně do nabídky. Klient nesmí zapisovat pozorovaný stav ani měnit výsledek kontroly odesláním `placement`. Staré `allowExternal=false` a `RequireLocal` si zachovají původní význam.
- **Nedostupný cíl.** Změna revize vyžaduje nové načtení, trvalý rozpor s požadovanou lokalitou opravu výběru a dočasně neověřitelná dostupnost nové ověření. Rozlišit tyto výsledky stabilním kódem. Odepřené právo nesmí prozradit stav služby. U již přijatého úkonu vrátit jeho známé ID a stav v rozsahu oprávnění. Po návratu sítě nic samo neopakovat.

### Volání jménem agenta a samostatná inference

- Přidat `POST /api/agents/{agentId}/voice/transcriptions`. [Dostupnost agenta pro API](../../../src/App/CanDoItAll.Web/Api/AgentApiAvailability.cs) a přístup k hlasu ověřit před čtením nahrávky. Zachovat `multipart/form-data`, jedno `file` nebo 1 až 12 `chunks`, dohromady do 25 MiB. Vrátit přepis až po posledním úspěšném dílu.
- Zachovat `POST /api/agents/voice/speech`. Požadavek `{"agentId":"b0000000-0000-4000-8000-000000000001","text":"Dobrý den."}` použije syntézu daného agenta a vrátí audio. Bez agenta jde o samostatné použití workspace. Tento režim lze omezit nezávisle a nelze na něj přejít po zamítnutí agentovy operace.
- Klient oprávněný používat připojení přímo získá nabídku pro samostatné použití přes `GET /api/inference/options?operation=generateImage`. Pro spuštění navrhuji `POST /api/inference/{providerId}/` s koncovkami `chat/completions`, `images/analysis`, `images/generations`, `images/edits`, `audio/transcriptions` a `audio/speech`. Každá má samostatné typy vstupu, výstupu a limity. JSON pro text a generování, řízený odkaz na artefakt nebo omezený soubor pro vstupní média, autorizované vyzvednutí výsledného obrázku. Pro rozhodnutí zachovat `/api/decisions`. Nové cesty nepřijímají libovolnou adresu, klíč či podvržený kontext agenta.
- U živého hlasu navrhuji `POST /api/agents/{id}/voice/realtime/sessions` a samostatnou variantu `POST /api/inference/{providerId}/realtime/sessions`. Po schválení konkrétní operace vydat krátkodobé jednorázové připojení k místnímu hostiteli. Omezit formát, délku, počet rámců, souběh a dobu nečinnosti. Před prvním rámcem i během spojení kontrolovat identitu, oprávnění a cíl. Klient neobdrží pověření poskytovatele. [Spojení mezi instancemi](06-sdileni.md) má vlastní autorizaci.

## 3. Oprávnění a stávající klienti

Dnes [pravidla editorů](../../../src/App/CanDoItAll.Web/Api/WebEditingUiAccess.cs#L158) sdružují správu agenta a profilu pod stejná práva. Po zavedení **Pouze privátní** by možnost libovolně přeznačit vlastní cílový server znehodnotila toto omezení. Navrhuji následující rozdělení.

1. V autorizovaném API zavést samostatné přesné právo `api.providers.manage` pro správu připojení, důvěry a výpis od výrobce. Ověřovat je i při změně cíle, tajemství, služby, údržbě modelu a přímém zápisu starší cestou. Bez správy nemá klient získat úplný editor ani konfiguraci z původního širokého výpisu. Totéž zkontrolovat v odpovědích `bootstrap` a detailu agenta. Publikace má vlastní oprávnění. Uživatel bez správy může vybrat schválený profil v rozsahu svého editoru.
2. Agent, workflow a Simple Chat zachovají původní práva příslušné oblasti a kontrolu konkrétního zdroje. Každé nové samostatné volání inference, i u služby zdarma, vyžaduje `api.providers.invoke` a přidělení služby. Dosavadní samostatný přepis, syntéza, rozhodnutí či test nesmí u převedeného profilu obejít stejné omezení. Výslovně zachovat původní dodatečná práva dané cesty. Použití agenta nedává volný přístup k jeho providerovi.
3. Před zapnutím nové politiky ukázat správci dotčené role, integrace a starší klienty. Přidělit schválená oprávnění řízeně. Nepřidávat je automaticky stávajícím uživatelům nebo tokenům. Pro lokální UI bez účtů zachovat místního operátora. Nové samostatné HTTP vstupy pro správu důvěry a samostatnou inferenci bez autorizace standardně nezveřejňovat. Původní otevřené HTTP zápisy musí také odmítnout změnu chráněných hodnot. Zvlášť vyhodnotit staré lokální automatizace.
4. [`allowExternal=false`](../../../src/App/CanDoItAll.Web/Api/DecisionHttpExecution.cs#L81) dodnes znamená `RequireLocal`. Zachovat to. Vzdálený firemní účet označený **Privátní** splňuje filtr důvěry. K provedení tohoto stávajícího rozhodovacího požadavku mimo hostitele vyžaduje ještě `allowExternal=true` a platnou vazbu. Povolení přenosu samo nezruší omezení **Pouze privátní**. Stejně vyhodnotit výslovné podmínky rozhodovacího nástroje a vzdálených dávek.

### Přenos, obnova a chybové stavy

- U agentů, workflow a šablon přenášet požadované operace a omezení. Identitu poskytovatele mapovat v cílovém prostoru. Místní důvěru ani tajemství nepřevádět z exportu. Přechod k jinému příjemci ukázat před uložením. Při odeslání starším klientem rozlišit nezměněné pole, výslovné vypnutí a nekompatibilní přepis. Zejména u `/workflows/settings` vynechané nebo nulové `voiceSettings` zachovají původní data. Pokud starý klient neumí bezpečně zapsat nový formát, vrátit konflikt s pokynem k aktualizaci.
- Před [odstraněním profilu](../../../src/App/CanDoItAll.Web/Api/AgentsApi.cs#L1261) ověřit revizi i dopady na spotřebitele. Zachovat zákaz odstranění importovaného nebo dříve publikovaného profilu. U nových vazeb smazáním nezměnit explicitní výběr na dědění. Naléhavé zastavení provozu řešit okamžitým vypnutím služby.
- Před předáním obsahu a před vrácením výsledku opakovat kontrolu identity, databázového profilu, revize cíle, oprávnění, zásad a přidělení. Při odvolání zastavit další přenos. U zahájeného SSE poslat koncovou chybu bez obsahu. U zvuku ukončit proud. Po odpojení nevytvářet druhý běh. Skutečně proběhlou operaci započítat i při zadržení odpovědi.
- Zachovat [výsledky mutací](../../../src/App/CanDoItAll.Web/Api/ProviderApiResults.cs). Při uloženém zápisu s nedokončenou návaznou prací znovu číst stav. Při `409 agents.provider-write-unconfirmed` předat původní potvrzení ověřovací cestě. Na zápis konfigurace se nesmí použít pravidlo opakování placeného požadavku ani obráceně.
- U nových přímých HTTP operací, které mohou mít náklady, před předáním dat vyžadovat `Idempotency-Key` v rozsahu přihlašovacího údaje a pracovního prostoru. Svázat jej s operací, původním cílem a chráněným otiskem vstupu. Zajistit atomické přijetí i při souběhu. Opakování stejného úmyslu nespustí další volání. Nabídnout oprávněné čtení stavu podle ID operace. Nejasné dokončení vyžaduje ověření. U původního [rozhodovacího API](../../../src/App/CanDoItAll.Web/Api/DecisionHttpExecution.cs#L17) zůstává klíč volitelný a opakovaný klíč vrací `409` bez přehrání výsledku.
- U nových operací rozlišovat `400` neplatný tvar, `401/403` identitu a oprávnění, `404` skrytý či neexistující zdroj, `409` konflikt revize nebo rozpracovaný úmysl, `413/415` velikost a formát, `422` neslučitelnou službu či odmítnutí obsahu, `429` kapacitu a `503` nedostupnost. Vedle stavu vracet stabilní kód a informaci, zda požadavek odešel, byl potvrzen nebo je výsledek nejistý. Zachovat odlišné obálky a význam `412` stávajících klientů. Do chyb a logů nevracet obsah cizího profilu, zvuk, text ani odpověď výrobce.

## 4. Kontrola vydávané smlouvy

[Plán testů](07-testovani.md) doplnit o porovnání cest a oprávnění ve vypnutém, otevřeném a autorizovaném profilu API. Pro každou operaci porovnat nabídku, zápis a skutečná volání z UI, HTTP, obnovy i sdíleného klienta. Dokázat, že uživatel s právem vykonat přiděleného agenta neuspěje přímým voláním stejného modelu, pokud na to nemá zvláštní oprávnění.

Při realizaci aktualizovat dokumentaci OpenAPI včetně parametrů, hlaviček, binárních médií, SSE a chybných odpovědí. Pro živé spojení doplnit popis rámců a změn stavu. Porovnat `/openapi/v1.json` a `/swagger/v1/swagger.json` a dokumenty na Linuxu a Windows s výjimkou `servers`. Referenční manifest v `CanDoItAll.SharedInfo` při revizi odkazoval na `2ff384ffad13`. Před zveřejněním obnovit snímek, podmíněné operace a návody klientů ze skutečně schválené verze. Starší snímek nenahrazuje kontrolu aktuálního mapování hostitele.
