# 9. Kde inference běží a co funguje při výpadku internetu

[Rozhodnutí](README.md) · [UX](02-ovladani.md) · [Architektura](03-architektura.md) · [API](05-api.md) · [Sdílení](06-sdileni.md) · [Testování](07-testovani.md)

## Co je k dispozici v první verzi

V **Providers → Connection** označuje **Private provider** důvěru uživatele. Platí i pro vzdálená firemní připojení. **Execution location** popisuje provoz na hostiteli aplikace, v jeho místní síti nebo u vzdálené služby. Neznámé umístění ponechte jako **Unknown**. Veřejná služba OpenAI a známé cloudové varianty modelů Ollama vyžadují internet i při nastavené důvěře.

1. Ověřte zvolený model a konkrétní operaci bez přístupu k internetu, včetně všech jejich závislostí. U syntézy řeči ověřte i zvolený hlas.
2. U přímo spravovaného připojení zvolte umístění, operaci a model. Tlačítkem **Confirm offline test** zaznamenáte vlastní potvrzení. Uložte připojení. Neproběhne další inference. Změní-li se váhy, šablona nebo jiná závislost mimo aplikaci, odstraňte potvrzení a test zopakujte.
3. V katalogu agentů, chatu nebo workflow zvolte **This host only** nebo **Without internet** a stiskněte **Check availability**. Kontrola pracuje s potvrzenými cíli z oprávněných katalogů. U Ollamy čte `/api/tags` a `/api/show`, u vložené šablony ComfyUI kontroluje uzly a váhy v `/object_info`. Bezpečné čtení metadat neposílá klíče, nepoužívá přesměrování ani proxy a je omezené na loopback, `localhost` a adresy privátních sítí zadané přímo jako IP. U serverů s přihlášením, jinými DNS jmény či chybějícím protokolem pro metadata může stav zůstat neověřený. Samotné přidání připojení ani zobrazení seznamu žádnou kontrolu nevyvolá.
4. Bez výchozí trasy hostitele se volba **Automatic** omezí na ověřené a aktuálně dostupné cíle. Má-li počítač stále výchozí trasu přes směrovač bez internetu, zvolte **Without internet** ručně. Detekce používá informace systému o síťových adaptérech a jejich změnách. Nekontaktuje veřejné kontrolní servery. Pro izolované spuštění lze na hostiteli nastavit `Inference__OfflineMode=true`.

**Vynucený režim hostitele** (`Inference__OfflineMode=true`) navíc kontroluje požadavky při vstupu do fronty inference i po čekání. Platí také pro uložené volby, konkrétní ID a streamovaný chat. Povoluje jen přímo spravované služby na loopbacku, `localhost` nebo privátní IP s potvrzením pro danou adresu, operaci, model a případný hlas. První volání po restartu může využít uložené potvrzení. Čerstvé zjištění, že Ollama tento model přeposílá, má přednost. Dokud nelze doložit celou cestu, importované služby se v tomto režimu nepoužijí. Samotná detekce chybějící brány i volby v nabídce upravují zobrazení. Úplnou síťovou izolaci včetně proxy, dalších nástrojů a provozu samotného serveru zajišťujte na úrovni infrastruktury.

Kontrola rozlišuje konkrétní model, operaci, případnou variantu, revizi připojení, databázi, síť a uživatelskou relaci. Výsledek úspěšného ověření platí 60 sekund. Neúspěšné ověření platí 15 sekund nebo déle podle `Retry-After`. Po vypršení je třeba dostupnost obnovit. U hlasových služeb lze použít také krátkodobé pozorování skutečně dokončené operace. Samotný úspěch nepřiděluje označení **Private** ani nepotvrzuje provoz bez internetu. Místní výpočet na sdílejícím serveru se u příjemce nepovažuje za výpočet na jeho hostiteli.

Filtr vyžaduje dostupný základní chat agenta a všechny členy zobrazovaného týmu. U Simple Chatů respektuje oprávnění a uložený model. U aktivních workflow s backendem `InProcess` ověřuje známé inferenční uzly. Workflow s neověřitelnou závislostí, např. HTTP požadavkem, dalším workflow nebo neznámým executorem, ze zúžené nabídky vyřazuje. Uložené vazby zůstávají beze změny. Volba nabídky nezajišťuje síťovou izolaci při provádění dalších nástrojů a nemění oprávnění. Podrobnější cílové chování a další rozšíření popisuje návrh níže.

### Opakování ověření

- Běžné testy `InferenceAvailabilityTests` ověřují příslušnost k hostiteli, vazbu na nastavení, vypršení pozorování a reakci na omezení frekvence bez skutečné inference.
- Pro živé testy nastavte `CANDOITALL_RUN_LIVE_PROVIDER_TESTS=1` a `CANDOITALL_LIVE_OFFLINE_OLLAMA_MODEL` na přesné jméno nainstalovaného modelu s podporou chatu. Test `LiveInferenceAvailabilityTests.OfflineHostConfirmsInstalledModelAndCompletesRealLoopbackChat` používá loopback na portu 11434 nebo adresu z `CANDOITALL_TEST_OLLAMA_ROOT`. Po kontrole metadat odešle krátkou syntetickou zprávu.
- Na izolovaném hostiteli bez výchozí trasy nastavte navíc `CANDOITALL_TEST_OFFLINE_LAN_OLLAMA_ROOT` na dostupnou privátní IPv4 adresu Ollamy včetně schématu a portu. Spusťte jen `LiveInferenceAvailabilityTests.HostWithoutDefaultRouteCanUseVerifiedLanModel`. Tento případ nepoužívá přepis detekce. Ověřuje dostupnost přes LAN, vyloučení soukromě označeného cloudu a skrytí LAN při volbě **This host only**. Pro zkoušku s `qwen3:4b` běžel klient v kontejneru Docker se sítí `--internal` a jedinou trasou do lokální podsítě. Pevně cílený relay zprostředkoval lokální Ollamu na počítači. Izolace zde platila pro klienta, síť hostitelského počítače se nezměnila.
- Test `OfflineInferenceBrowserTests` používá vlastní webový host s vynuceným offline režimem, Chromium a samostatnou databázi na [izolovaném testovacím serveru](../../testing.md). Scénář porovnává místní a cloudové vazby ve správě agentů, definicích Simple Chat a workflow.

## Návrh cílového chování

Štítek **Local** znamená „výpočet probíhá na hardwaru tohoto hostitele aplikace“. Prostřednictvím jediného přepínače u poskytovatele se to spolehlivě určit nedá. Jediná Ollama může mít místní model i model volaný v cloudu. V jedné instalaci ComfyUI mohou dvě obrazové šablony potřebovat odlišné zdroje.

## Čtyři různé otázky

| Otázka | Možné odpovědi | Kdo odpovídá |
|---|---|---|
| Smím této službě svěřit privátní data? | Privátní, externí, nevyřešený původní stav | Oprávněný uživatel, u importu může převzít označení vydavatele. |
| Kde se provádí výpočet? | Tento hostitel, jiný stroj v síti, vzdálená služba, nezjištěno | Konfigurace nasazení a informace ovladače pro danou operaci a model. |
| Potřebuje dokončení internet? | Ano, ověřeno bez internetu, nezjištěno | Ovladač, správce nasazení a doklad o použitelných závislostech. Vyhodnotit celou cestu od hostitele až k výsledku. |
| Je daná volba právě použitelná? | Připraveno, omezeno, nedostupné, neověřeno | Čerstvý stav na provádějícím hostiteli. Součástí je čas, rozsah, zdroj a důvod. |

**Místo je relativní k hostiteli, který provádí požadavek.** U desktopové instalace to často bude počítač uživatele. U webové aplikace na serveru je místní právě tento server, i když uživatel drží mikrofon na notebooku. U plánovaných úloh rozhoduje vykonavatel. Ověřený kontejner na témže stroji lze uvést jako místní. Loopback uvnitř kontejneru, tunel na localhost nebo soukromá IP samotné fyzické umístění nedokládají. Pokud ho nelze určit, zobrazit „Nezjištěno“.

### Příklady se stejným filtrem

Předpokladem v tabulce je povolená operace včetně oprávnění, funkční místní síť a odpojený internet hostitele B. Sloupce filtrů popisují nabídku aktuálně použitelných voleb.

| Konkrétní varianta | Privátní | Umístění z pohledu B | Na tomto hostiteli | Bez internetu |
|---|---|---|---|---|
| Ollama na B, nainstalovaný místní model, ověřené závislosti | Ano | B | Ano | Ano |
| Tentýž profil, model vyžadující cloud | Ano | Vzdálená služba | Ne | Ne |
| Jiná Ollama na B, správce vypnul Privátní, ověřený místní model | Ne | B | Ano | Ano |
| Firemní Ollama na GPU serveru A, sdílená přes funkční LAN, ověřený běh bez internetu | Převzato ano | Jiný stroj v síti | Ne | Ano |
| Stejný server za VPN vyžadující ztracené připojení | Převzato ano | Jiný stroj v síti | Ne | Ne |
| Veřejná služba OpenAI označená firmou jako privátní | Ano | Vzdálená služba | Ne | Ne |
| Lokální ComfyUI s nedostupnou šablonou na síťovém disku | Ano | B | Ne | Ne |
| Whisper s připravenými vahami, Piper zatím bez požadovaného hlasu | Ano | B | Jen přepis | Jen přepis |

Samotný štítek umístění se při poruše nemění. Při zjištěném výpadku internetu nabídka místních voleb současně vyžaduje možnost dokončení bez internetu. Samostatný filtr umístění při běžném připojení může zahrnout i místní model, který potřebuje vzdálené ověření licence. Proto může být u odpojeného generátoru uvedeno „Na tomto hostiteli · chybí šablona“. V běžném nastavení zůstane viditelný. Se zapnutým omezením nabídky bude jen mezi volbami vyžadujícími opravu. Omezení **Pouze privátní** se přidává ke každému filtru samostatně.

## Z čeho lze vycházet dnes

| Zdroj | Co dokládá | Co z něj nelze odvodit |
|---|---|---|
| [Obnova spojení Blazoru](../../../src/App/CanDoItAll.Web/Components/Layout/ReconnectModal.razor.js#L11) a [hlas v prohlížeči](../../../src/MAF/Common/CanDoItAll.AgentFramework.Components/BrowserVoiceCapture.cs#L89) | Stav spojení prohlížeče s aplikací a konkrétní nahrávky. | Ztrátu přístupu serveru k internetu. Bez spojení s hostitelem nelze v prohlížeči dál používat jeho mikrofonní službu. |
| [Přehled kontroly modelů](../../../src/UI/CanDoItAll.AgentFramework.Providers.UI/ModelReviewPresentation.cs#L41) | `ModelCheck.Offline` znamená kontrolu uloženého nastavení bez živého dotazu. | Síťový stav stroje, použitelnost modelu nebo možnost místní inference. |
| [Uložení diagnostiky](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/Administration/ProviderDiagnosticPersistence.cs#L46) a [ruční test](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/Administration/ProviderRuntimeAdministrationService.cs#L59) | Poslední výsledek a čas pro připojení jako celek, s uložením a následnou aktualizací. | Čerstvé potvrzení konkrétního modelu, hlasu či šablony. Časté automatické ukládání by zasahovalo do editace a sdílení. |
| [OpenAI](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/OpenAiProviderDriver.cs#L135), [Azure](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/AzureOpenAiProviderDriver.cs#L33) a [Ollama](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/OllamaProviderDriver.cs#L52) | `TestHealthAsync` může odeslat skutečný chat. U [obrázků OpenAI](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/OpenAiProviderDriver.cs#L162) kontroluje katalog. | Bezplatné průběžné měření. Tuto metodu nespouštět změnou filtru, po návratu sítě ani časovačem. |
| [ComfyUI](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/ComfyUiProviderDriver.cs#L29) | `/system_stats` ověří dosažitelnost služby. [Generování](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/ComfyUiProviderDriver.cs#L47) vyžaduje další samostatné kroky. | Připravenost šablony, všech uzlů, vah a vyzvednutí obrázku. |
| [Lokální rozhodnutí](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/DecisionTransport.cs#L45) | Přímá kontrola přes `/api/show` odmítá vzdálené varianty a vyžaduje schopnost rozhodování. | Lokalitu chatu, zvuku, obrázků a jiných modelů. Stávající kontrolu `RequireLocal` zachovat přesně pro její účel. |
| [Klasifikace selhání sdílení](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/SharedProviderSourceSyncService.cs#L371) a [zápis stavu](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/SharedProviderSourceService.cs#L318) | I odpověď 429 nebo 503 může skončit v kategorii `Connectivity` a následně `SourceOffline` pro zdroj i jeho importy. | Plošný výpadek internetu. Ani úspěšné stažení katalogu nedokládá funkční audio za vydavatelem. |

## Co konfigurujeme a co zjišťujeme za běhu

1. **Trvalý údaj o důvěře** zůstane v připojení či importu podle [architektury](03-architektura.md). Nikdy jej nemění detekce sítě.
2. **Popis nasazení** vlastní připojení. Pro spravované vlastní servery dovolí uvést očekávané umístění a zda jsou vyžadované prostředky předem připravené. Služba, model, hlas nebo zvolená šablona mohou mít jinou závislost. Technický rozpor má přednost před obecným prohlášením. Správce nemůže zaškrtnutím proměnit veřejnou cloudovou službu v místní výpočet.
3. **Doklad o možnosti dokončení bez internetu** musí mít konkrétní rozsah a původ. Přijmout ověřený popis instalace od správce se zkouškou v izolované síti nebo odpovídající ověřitelné informace ovladače o všech potřebných prostředcích. U sdíleného modelu kombinovat popis cesty k vydavateli s jeho údajem o dané službě. Prosté tvrzení „lokální“, úspěch za běžného připojení a přítomnost ID v katalogu nestačí. Pokud je jediným dokladem ruční ověření, uvést kdo a kdy ho provedl. Po změně nasazení, modelu, hlasu, šablony či závislosti ho přezkoumat.
4. **Krátkodobý stav** patří provádějícímu hostiteli. Oddělit dosažitelnost serveru, důkaz přípravy modelu a výsledek konkrétní operace. Klíč zahrnuje hostitele, generaci databáze a připojení, oprávněný účet, službu, protokol, model a podstatné parametry. U importu i konkrétní zdroj a revizi služby. Nesdílet pozorování mezi účty stejné URL. Po restartu, změně sítě či vypršení platnosti je živý stav neověřený. Stálý doklad o nasazení zůstává, pokud se podstatné vstupy nezměnily.
5. **Výsledný stav v nabídce** je výpočet pro daný kontext. Použít tentýž výsledek pro UI i HTTP. Před výpočtem odstranit nepovolené možnosti. Informace o přístupném, ale dočasně nedostupném vlastním cíli má zůstat u jeho volby. Čtečka nemá obdržet interní topologii, seznam jiných uživatelů ani adresy jejich serverů.

Pro první verzi stačí malé typované popisy u stávajících služeb, volitelná schopnost ovladače provést bezpečné čtení a omezená paměť posledních pozorování. Nevytvářet všeobecný monitor sítě, nový server nebo historii každého krátkého výpadku v databázi.

## Jak poznat zhoršené spojení

**Pozorujeme konkrétní cesty z hostitele aplikace.** Prohlížeč může mít internet a server být v izolované síti nebo naopak. [MDN k `navigator.onLine`](https://developer.mozilla.org/en-US/docs/Web/API/Navigator/onLine) popisuje omezení při připojení pouze k LAN, virtualizaci a VPN. [Síťový příznak .NET](https://learn.microsoft.com/en-us/dotnet/api/system.net.networkinformation.networkinterface.getisnetworkavailable?view=net-10.0) sleduje aktivní rozhraní. Ani jeden údaj nedokládá přístup konkrétního modelu k jeho prostředkům.

| Pozorování | Odezva systému |
|---|---|
| Žádné nové informace, první otevření | Neověřeno. Nabídka bez filtru funguje jako dosud. Nevyžadovat internet při startu. |
| Změna rozhraní, adresy, trasy nebo připojení VPN | Zneplatnit dotčená pozorování. Obnovit jen nezbytné důkazy pro skutečně používané volby. I při odpojeném síťovém adaptéru může být dostupný loopback. |
| Selže pouze jedna služba nebo jedna doména | Zobrazit problém u konkrétní služby a důvod, pokud je znám. Ostatní cíle ponechat beze změny. |
| HTTP 401, 403, 429, 5xx, nedostupný model nebo chyba certifikátu | Rozlišit přístup, omezení frekvence, chybu služby, model a problém důvěryhodnosti spojení. Respektovat `Retry-After`. Žádný z těchto výsledků sám nedokazuje výpadek internetu. |
| Hostitel ztratil cestu mimo stroj nebo opakovaně selhávají nezávislé běžně používané internetové cíle | Nabídnout filtr s hláškou „Část služeb nemusí být dostupná“. Neodpojovat jiné uživatele. Neslibovat přesnou znalost rozsahu výpadku. V izolované síti umožnit zapnout filtr trvale bez detekce. |
| Internet je nedostupný, vydavatel v LAN odpovídá | Samostatně vyhodnotit cestu k vydavateli a provoz jeho služby. Ověřený firemní model nabídnout pod Bez internetu. |
| Spojení se obnovuje | Po novém úspěšném ověření obnovit stav příslušného cíle. Nabídnout návrat k úplnému seznamu. Záměrně zvolený filtr nevypínat. Staré operace ani čekající zvuk samočinně neodesílat. |

### Meze měření

- Nejprve využít výsledky uživatelem vyvolaných čtení a operací. Neposílat zkušební provoz na obecný veřejný server. Nepoužívat samotnou dostupnost DNS jako důkaz provozuschopnosti. U jediného poskytovatele bez dalších důkazů zůstane stav internetu neznámý.
- Volitelné **Ověřit dostupnost** může pouze číst známou, povolenou a omezenou cestu autorizovaného připojení. Ovladač musí garantovat absenci inference, stahování vah, spouštění úlohy a změny nastavení. Pokud takovou možnost nemá, nabídnout samostatnou ruční zkoušku s informací o přenosu a ceně. Samotné otevření editoru, skrytí řádku a přepnutí filtru nesmějí spustit placenou akci.
- Pro první měření navrhuji platnost kladného pozorování 60 s, krátkou síťovou chybu na 15 s a časový limit bezpečného čtení 3 s. Jde o počáteční hodnoty pro testování, nikoli interval periodického dotazování. U poskytovatele respektovat delší omezení. Souběžná čtení stejného rozsahu sloučit, počet paralelních dotazů omezit a po opuštění pohledu ukončit nepotřebná čtení. Neobnovovat každý model velkého katalogu. Změna stavu během běhu nepřeruší funkční přenos jen kvůli vypršení časového údaje.
- Ve filtrech „Bez internetu“ a „Na tomto hostiteli“ zobrazit jako připravené jen ověřené kombinace s čerstvou dostupností. Prostý úspěch připojení bez důkazu o modelu je částečný výsledek. Nedoložené volby seskupit pod „Vyžaduje ověření“. Je-li k dispozici jen přímá zkouška, uvést její stáří a ponechat možnost ji vědomě zopakovat.
- Pro sdílení při odvolání oprávnění vždy rozhoduje aktuální stav u vydavatele. Časová platnost čtení neuděluje právo volat. U více serverů znovu posoudit volbu na vykonavateli. Živé pozorování z jiné repliky nesmí potvrdit dostupnost vlastního zařízení.

## Co přesně musí ověřit ovladač

| Cíl | Co se musí posoudit před označením |
|---|---|
| Ollama | U konkrétního modelu zkontrolovat odpovídající identitu a digest a vyloučit známé vzdálené modely. [Ollama může zprostředkovat cloud](https://docs.ollama.com/cloud) a [umožňuje jej vypnout](https://docs.ollama.com/faq). Chybějící informace ve starší verzi nejsou důkaz místního běhu. Přihlédnout k místu nasazení a případnému přeposílání. |
| Whisper a Piper | [Protokol a režim přihlášení](../../../src/MAF/Common/CanDoItAll.AgentFramework.Models/Providers/VoiceHttpConfiguration.cs#L23), nainstalované váhy, konkrétní hlas, jazyk a vstupní formát. Ověřený WAV nedokládá příjem WebM. [Síťové omezení Voice HTTP](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/VoiceHttpProviderDriver.cs#L97) platí nezávisle na důvěře. U nedostupného hlasu ponechat funkční mikrofon a text. |
| ComfyUI | [Šablona](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/ComfyUiProviderDriver.cs#L100) může být uložena v souboru. [Dosazení zadání](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/ComfyUiProviderDriver.cs#L126) samo nepřepíná použité váhy podle `request.Model`, přestože se ID [vrací ve výsledku](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/ComfyUiProviderDriver.cs#L73). Svázat nabízenou variantu s konkrétní šablonou, jejím otiskem, uzly a [potřebnými modely](../../../src/MAF/Common/CanDoItAll.AgentFramework.Models/Providers/ComfyUiProviderDefaults.cs#L60). U neznámých uzlů přiznat neověřené závislosti. Po přijetí úlohy uchovat ID a při chybě získání výsledku nejprve dohledat původní obrázek. |
| OpenAI a další veřejné služby | U přímého internetového endpointu zůstává požadavek na síť i po udělení důvěry. U firemního serveru se stejným protokolem zkoumat jeho skutečné nasazení. Placenou zkoušku neprovádět kvůli obnově ikony. |
| Sdílený zdroj | Použitelnost konkrétní operace u vydavatele a dostupnost potřebných cest od spotřebitele, včetně hlasových rámců a vyzvednutí artefaktu. Přístup ke katalogu přes HTTP nemusí znamenat funkční WebSocket. |

Při jakémkoli vyžadovaném omezení místa zohlednit i použitou síťovou cestu. [Běžní klienti a klient místního rozhodování](../../../src/MAF/Common/CanDoItAll.AgentFramework.Maf/Runtime/Providers/MafProviderRuntimeGateway.cs#L323) mají různá nastavení proxy a přesměrování. Doklad o místním endpointu nevypovídá o souborech na síťovém disku, externím uzlu šablony nebo platnosti přihlášení při odpojení.

## Co se stane s celým agentem

Filtr nabídky je pomoc uživateli. Nemění trvalá oprávnění, nevypíná cloud v celé instanci a sám neposkytuje síťovou izolaci. Pokud chce uživatel použít jen zobrazené možnosti i při spuštění, nabídnout samostatnou volbu **Omezit toto spuštění**. Server ji zúží o platná pravidla agenta, přidělení a organizace. U režimu „Na tomto hostiteli“ vyžadovat místní výpočet všech potřebných inferencí. U režimu „Bez internetu“ prověřit všechny nutné závislosti včetně dostupné LAN. Kombinaci vyžadovat při volbě obou omezení. Tvrdou izolaci od vnější sítě může vynucovat pouze odpovídající infrastruktura.

1. Před mikrofonem ukázat samostatně přepis, povinnou kontrolu, chat a předčítání. V přehledu agentů hodnotit spuštění základního chatu a uvést případné nedostupné doplňky. Například „Chat a přepis fungují, předčítání není dostupné“. Nepřipravit o běžný textový chat uživatele, jehož volitelný obrazový nástroj má výpadek.
2. Pokud je povinný chat nebo kontrola mimo dostupnou cestu, nenabízet automatické pokračování. Samostatný přepis do konceptu lze nabídnout jen při splnění všech podmínek této samostatné operace. Neobejít kontrolu obsahu. Sdílený agent s jedinou povolenou trasou nedostane náhradní nepřidělený účet.
3. Při dodatečném volání nástroje, delegaci nebo navázání workflow posoudit jeho skutečné požadavky a zděděná omezení. Nepodloženou cestu v omezeném běhu nevyvolat. U neověřitelné povinné závislosti vysvětlit, co brání provedení. Už přijaté výsledky zůstávají ve vlastnictví oprávněného uživatele.
4. Výpadek uprostřed práce nesmí vybrat jiného příjemce. Uchovat koncept, pokud zůstává platná identita a kontext. Při odpojení prohlížeče ukončit místní záznam a čekající přehrávání, nepřenášet zvuk do nové relace. Po obnovení spojení ověřit stav předchozího úkonu a nabídnout vědomé pokračování. Při neznámém výsledku znovu negenerovat.
