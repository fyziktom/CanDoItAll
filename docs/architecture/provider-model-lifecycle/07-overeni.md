# 7. Hlas a kontrola modelů v aplikaci

[Mapa a plán](README.md) · [Smlouva hlasového API](../../agent-voice-api.md) · [Původní akceptační matice](06-lokalni-overeni.md)

Stav místních změn na větvi **codex/firewall-decision-review** nad revizí `2ff384ffad13`, 24. 12. 2026. Ověření používá izolované testovací databáze. Neprovádí aktualizaci jiné instalace.

## A · Nastavení hlasu

1. Pro vlastní službu v **Agents → Providers** založte profil **Voice HTTP**. Zadejte kořen API včetně případného `/v1`. Pro Speaches vyberte **OpenAI-compatible Audio**. Aplikace pak připojí `audio/transcriptions` nebo `audio/speech`. U nativních serverů zvolte příslušný [protokol a jeho kořen](../../agent-voice-api.md#local-http-protocols). Nastavte přesné ID modelu pro jeden nebo oba účely. U syntézy vyplňte povolené hlasy, případně ponechte volbu službě, pokud to umožňuje. Profil nepotřebuje chat ani katalog.
2. Přístup bez pověření je jen pro loopback. Pro vzdálený server použijte HTTPS s platným certifikátem a odkazem na uložené tajemství Bearer. Dvě služby s různým příjemcem nebo klíčem patří do dvou profilů.
3. V **Agents → Voice** vyberte zvlášť souborový přepis, režim mikrofonu a syntézu. Soubor i HTTP klient používají souborovou trasu i při zapnutém živém mikrofonu. Pro živý přepis přes veřejné OpenAI zvolte `gpt-live-transcribe`. Pro syntézu přes Realtime je zde ověřená kombinace `gpt-realtime-2.1-mini`, `marin` a WAV. Místní HTTP syntéza rovněž vyžaduje WAV. Stará nastavení HTTP zůstanou čitelná. Automatické přesměrování na jinou službu není povoleno.
4. Před uložením vyzkoušejte příslušnou trasu. Potvrzení uvádí příjemce a model. Zkouška přenáší skutečný vzorek a může být účtována. Nastavení zůstane beze změny. Pro chat, proces a sdíleného agenta platí také oprávnění konkrétního vlastníka. Dílčí přepis nesmí odeslat zprávu.
5. U Realtime syntézy sbírá server zvuk závěrečné odpovědi a porovnává její přepis se zadaným textem, se sjednocením mezer a Unicode NFC. Předběžnou řeč nehraje. Neshoda ukončí pokus. Nejde o ověření skutečné výslovnosti, pro předepsané doslovné čtení tuto možnost nepoužívejte.

### Skutečné zkoušky

Windows x64, Linux kontejner Speaches na CPU, obraz `ghcr.io/speaches-ai/speaches@sha256:21e3df06d842fb7802ab470dd77c25f0e8c0d22950e8d8c6ae886e851af53ef8`. Po stažení vah běžel nový hlasový server v interní síti Dockeru s `HF_HUB_OFFLINE=1`. Testovací aplikace se připojovala přes lokální přeposílání. Veřejné služby byly vyhrazeny pro samostatně zapnuté testy. Jde o izolaci hlasového serveru. Úplný síťový audit hostitelského PC ani certifikace celého firemního nasazení neproběhly.

| Zkouška | Pozorování |
|---|---|
| Lokální syntéza přes API aplikace | Piper `speaches-ai/piper-cs_CZ-jirka-medium`, revize `950f091fcaf581ae9136f3ca386da98d2acf1c9b`, hlas `jirka`. Jeden teplý běh vrátil 168 492 bajtů WAV za 834 ms. |
| Lokální přepis | `Systran/faster-whisper-small`, revize `536b0662742c02347bc0e980a01041f333bce120`. Česká věta „Dnes je středa. Zelené kolo stojí před domem.“ se při tomto průchodu přepsala přesně za 2 449 ms. U samostatné věty o schůzce byla chybná některá slova. |
| Dva samostatné profily | Každý měl vlastní lokální HTTPS bránu Kestrel s důvěryhodným vývojovým certifikátem, jiný port, jedinou operaci a jiný Bearer. Obě brány volaly reálné modely ve stejném Speaches. Po vypnutí brány syntézy přepis uspěl. |
| Realtime syntéza a živý přepis | Syntéza přes API aplikace vrátila 151 244 bajtů za 2 241 ms. Živý přepis přes aplikační službu s 24kHz PCM po 100 ms trval 4 892 ms včetně podávání zvuku. Dorazilo 17 dílčích událostí. Místní souborový přepis byl stále použitelný. V jednom opakování obě služby chybovaly na začátku věty. |
| Chromium s Blazorem | Samostatný syntetický český WAV vstup místo fyzického mikrofonu. Ověřen místní přepis a přehrání místní syntézy, živý přepis s místní syntézou i přepnutí náhledu na Realtime syntézu. Přehrávač dokončil přehrávání. Test přečetl uložená nastavení a zkontroloval, že náhled nic neuložil. |

Časy odpovídají jednotlivým měřením. Testy přepisu kontrolují klíčová slova. Procento chybovosti z nich nelze určit. Při vývoji Realtime syntézy služba přidala úvodní komentář. Oddělení závěrečné fáze a kontrola textu proto patří k podmínkám přehrání. Skutečné použití GPU, poslech člověkem, fyzický mikrofon, neveřejná podniková certifikační autorita a každé možné souběžné odpojení vyžadují další kvalifikaci.

## B · Kontrola a opravy modelů

**Agents → Providers → Check models in use** otevře průvodce. Výchozí kontrola porovnává uložené nastavení a lokální pravidla. Živou kontrolu spouští uživatel. Na zvolených způsobilých profilech načte katalog OpenAI a nainstalované tagy Ollamy. Nekontaktuje vlastní HTTP hlasové služby kvůli seznamu modelů, nespouští inferenci ani nepublikuje změny. Na tomto PC odpovědělo OpenAI 95 modely, z toho 37 s datem ukončení. Místní Ollama vrátila 14 tagů s digestem. Tato čísla se mohou lišit podle účtu a instalace.

- Výsledek rozlišuje ukončení podpory, nepřítomnost v úplném katalogu, chybějící přístup, nedostupnou či neúplnou odpověď a neověřenou schopnost. Přítomnost v seznamu sama nepotvrzuje podporu operace. Pravidla veřejného OpenAI se na vlastní cíle stejného jména nepřenášejí.
- Inventura zahrnuje výchozí modely, hlas, chat agentů, jejich obrázky a rozhodování, komponenty a uzly workflow, aktuální definice Simple Chat, globální rozhodování procesů, plánovaná workflow a procesy a rozhodování firewallu. Práva se ověřují po oblastech. Nepřístupná část se uvádí souhrnně. Sdílené profily nepovolují místní přepis publikace. Sjednocený průvodce je určen místnímu operátorovi a oprávněnému správci. Ostatní používají své povolené editory.
- Samostatnou revizi stále potřebují rozběhnutá historická spuštění, starší konverzace, další projektové kopie mimo pokryté plány, galerie a vlastní executory. Kontrola nezaručuje nalezení každého odkazu v libovolném JSON. Nová definice chatu nepřepíše historii. U sdílení a firewallu zůstává publikování a schvalování v původních modulech.
- Přímé potvrzení jedné či více změn se vztahuje na chatové modely aktivních místních agentů na jednom profilu. Vyžaduje úplný katalog a povolenou volbu v konfiguraci. Náhled ukazuje původní model, dědění, ceny podle nastavení a známé závislosti. Správce musí posoudit nástroje, kontext a cenu. Pro ostatní položky použijte příslušný editor. Změnu protokolu hlasu a příjemce dat proveďte samostatně.
- Před každým zápisem proběhne nová kontrola oprávnění, revizí, katalogu, pravidel a vazeb na workflow. Po zápisu se uložená revize znovu přečte. Konflikt, nejasný výsledek nebo varování zastaví pokračování. Úspěšně uložené položky zůstanou zachovány.
- Chráněná historie v adresáři řídicí vrstvy odděluje databázi, organizaci a aktéra. Záznam vzniká pro každou zahájenou změnu před zápisem. Obsahuje minimální rozdíl a revize. Uchovává nejvýše 100 uzavřených výsledků, navíc neuzavřené a nepotvrzené pokusy. Nad 1 MiB se zápis zastaví. Klíče ochrany dat musí přežít restart. Po přerušení spusťte kontrolu znovu a ověřte nejasné výsledky ručně. Zbývající kroky se samy nespustí.
- **Review restore** vyžaduje novou živou kontrolu, nezměněnou přijatou revizi a původní explicitní model dostupný na stejném profilu se shodnými záznamy katalogu a pravidly. Návrat podléhá novému potvrzení. Historie nezajistí obnovu po ztrátě klíčů nebo přenosu na jiný počítač.

### Ověření průvodce

V izolované databázi vznikli tři testovací agenti se stejným místním profilem. Chromium načetlo skutečné tagy Ollamy, vybralo dva agenty a zobrazilo přechod z `gemma4:12b` na `qwen3:4b`. Před potvrzením byla změněna nula agentů, po potvrzení přesně dva. Po znovunačtení stránky se objevily dvě dostupné možnosti návratu. Po samostatném potvrzení jedné z nich zůstal na novém modelu jeden agent. U všech tří zůstaly původní instrukce a profil. Tento test obnovil relaci UI. Nové otevření úložiště ověřuje samostatný jednotkový test.

### Údržba předvoleb a pravidel

Při spuštění host zachová ruční nastavení stávajících profilů. U dřívějších instalací samotná shoda jména nebo modelu nedokládá souhlas s přepsáním. U nových spravovaných profilů je dostupná informace o původu předlohy. Tato změna nevyžaduje migraci PostgreSQL.

Základem je [verzovaný soubor pravidel](../../../src/MAF/Common/CanDoItAll.AgentFramework.Models/Providers/ProviderLifecycle.json). Pro aktualizace mezi vydáními může správce nastavit `ProviderLifecycle:Directory` na existující absolutní soukromý adresář a `ProviderLifecycle:PublicKey` na důvěryhodný veřejný klíč ECDSA P-256 ve formátu SubjectPublicKeyInfo v Base64. Do adresáře se atomicky dodává `candidate.json` se dvěma poli. Pole `payload` obsahuje v Base64 přesné bajty UTF-8 souboru pravidel. Pole `signature` obsahuje v Base64 podpis těchto bajtů pomocí SHA-256 ve formátu IEEE P1363. Privátní klíč patří mimo instalaci.

Pravidla musí mít vyšší revizi, platná data a projít kontrolou formátu a vazeb. Aplikace zapisuje ověřený `accepted.json` a znovu ho kontroluje při načtení. Při chybě zobrazí upozornění a nepovolí přímé změny z neověřeného návrhu. Přístup k souborům i ke konfiguraci klíče omezte na důvěryhodného správce a účet služby.

Volitelné `ProviderLifecycle:LocalReviewMinutes` v rozsahu 15 až 10 080 zapíná průběžnou místní kontrolu při otevřeném panelu Providers. Odklad o den platí pro aktivní relaci, uživatele a pracovní prostor. Automatické dotazy do veřejných služeb jsou vypnuté.

### Opakování zkoušek

Použijte [izolované testovací prostředí](../../testing.md) a běžné sestavení Release. Živé testy jsou úmyslně oddělené a mohou účtovat službu. Do protokolů a repozitáře neukládejte hodnoty klíčů ani uživatelské nahrávky.

| Test | Nastavení pro explicitní spuštění |
|---|---|
| [LiveVoiceRoutesTests](../../../tests/Integration/CanDoItAll.Tests.Integration/LiveVoiceRoutesTests.cs) | `CANDOITALL_RUN_LIVE_PROVIDER_TESTS=1`, místní kořen `CANDOITALL_TEST_SPEACHES_ROOT` včetně `/v1`. Pro dvě brány také `CANDOITALL_TEST_VOICE_HTTPS=1` a důvěryhodný certifikát pro localhost. Pro Realtime zvlášť `CANDOITALL_TEST_REALTIME=1` a `OPENAI_API_KEY`. |
| [LiveVoiceBrowserTests](../../../tests/Playwright/CanDoItAll.Tests.Playwright/LiveVoiceBrowserTests.cs) | Stejné příznaky pro hlas. Navíc `CANDOITALL_TEST_CZECH_WAV` s českou větou uvedenou výše a tichem do délky přes 4 sekundy. Pro průvodce `CANDOITALL_TEST_OLLAMA_ROOT` s místními tagy `gemma4:12b` a `qwen3:4b`. |
| [Plánovač](../../../tests/Integration/CanDoItAll.Tests.Integration/ScheduledModelReviewTests.cs) a [pravidla a historie](../../../tests/Unit/CanDoItAll.Tests.Unit/AgentFramework/ModelReviewPolicyTests.cs) | Bez veřejného API. Zahrnout i `ModelReviewSurfaceTests`, `LifecycleCatalogTests`, `AgentVoiceTests`, `AgentVoiceApiIntegrationTests` a `node --test tests/MAF/agent-framework-voice.lifecycle.test.cjs`. |


## Výsledek cíleného ověření

V průběhu práce bylo ověřeno 670 různých testů .NET. Pro každý je započítán poslední výsledek v cílených bězích. Všechny prošly. Celkem jde o 272 jednotkových, 171 komponentových, 220 integračních a 7 prohlížečových testů. Prošlo rovněž 10 testů hlasového JavaScriptu, 17 testů validačních nástrojů a kontrola přenositelnosti včetně nových souborů. Kontrola registru vykreslování zahrnula 1 408 vstupů. Sestavení bylo lokální v konfiguraci Release. Vzdálené CI nebylo spuštěno.

Zůstává provozní riziko u velmi velkých katalogů agentů. Během živého přenosu probíhají opakované kontroly aktuálního oprávnění. Jejich cenu při vysokém souběhu a velkém počtu agentů tento test neměřil.
