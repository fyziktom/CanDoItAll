# 10. Použití služeb jednoho providera

[Architektura a původní návrh](README.md) · [Dostupnost](09-lokalita-a-dostupnost.md) · [Hlasové API](../../agent-voice-api.md) · [Sdílené služby](../../shared-providers.md)

## Jak nastavit dvě různé hlasové konfigurace

1. V **Providers** vytvořte připojení OpenAI s odkazem na uložený klíč. V **Models & decisions** vyberte **Choose services**. Zvolte operaci, model z nabídky nebo přesné ID a přidejte ho. U každé služby vyberte výchozí model. Katalog a ceny lze načíst bez povolení celého seznamu. Výpis výrobce nemusí uvádět, ke kterým operacím lze model použít.
2. U tohoto připojení můžete současně povolit chat, analýzu, tvorbu a úpravu obrázků, přepis a syntézu. Přepis souboru přes HTTP a živý mikrofon jsou samostatné operace. Pro volbu Realtime použijte podporované modely nainstalovaného ovladače. Pro rozhodování se nadále vybírá model s odpovídajícím protokolem v **Models & decisions**.
3. Vytvořte místní připojení typu Voice HTTP pro přepis (například Whisper) a syntézu (například Piper). Jestliže jsou služby na odlišných adresách nebo mají různá pověření, uložte je jako dvě připojení. U každého vyplňte jen službu, kterou skutečně poskytuje. Profil pouze pro přepis se nenabízí k předčítání ani k chatu.
4. V nastavení prvního agenta na kartě **Voice** nastavte mikrofon, soubory a přehrávání na místní služby. U druhého nastavte živý mikrofon a přehrávání na OpenAI. Pro soubory můžete zachovat místní přepis. Agent bez vlastních tras používá dosavadní nastavení pracovního prostoru. Po změně znovu otevřete nastavení obou agentů a zkontrolujte výběr.
5. U důvěrného agenta zkontrolujte i cíl chatu, rozhodovací model, obrázky a další nástroje. Místní přepis sám o sobě nechrání text následně odeslaný vzdálenému modelu.

U obrázků povolte přesně ty operace, které má uživatel spouštět. Tvorba obrázků ve workflow dostává nabídku pro generování. Samostatné povolení chatu nebo analýzy obrazu k tomu nestačí. Jeden profil může být současně v nabídce pro chat i pro obrázky. U ComfyUI se model řídí nastavenou šablonou.

## Co se změní bez internetu

| Situace | Jak se rozhodnout |
|---|---|
| Firemní server s Ollamou je dosažitelný přes Wi-Fi bez internetu. | Zvolte LAN, ověřte provoz bez internetu a potvrďte konkrétní službu a model. Označení **Private provider** je samostatná volba. |
| Důvěryhodný účet na vzdálené veřejné službě má smluvní ochranu dat. | Lze ho označit jako privátní. Potřeba internetu tím zůstává zachována. |
| V prohlížeči chybí síťové spojení. | Stav poskytovatelů se vyhodnocuje z hostitele aplikace. Prohlížeč musí mít spojení s aplikací. |
| Hostitel má výchozí bránu, která ztratila spojení s internetem. | Zvolte **Without internet** a obnovte dostupnost. Automatická detekce reaguje na ztrátu výchozí trasy a nevysílá kontrolní dotazy na veřejnou službu. |

Přesný postup ověření, životnost výsledků a pravidla pro agenty, týmy, Simple Chat a workflow jsou v [návodu k dostupnosti](09-lokalita-a-dostupnost.md). Zúžení nabídky nezmění uložené definice. Samostatný filtr **Private providers** omezuje důvěru. **This host only** omezuje výpočet na hostitele aplikace.

Pro vynucený režim nastavte hostiteli před startem `Inference__OfflineMode=true`. V tomto režimu vyžaduje společná fronta inference ověřenou operaci s daným modelem a případně hlasem na místním nebo LAN připojení. Stejná kontrola proběhne po čekání ve frontě. Uznávají se adresy zpětné smyčky, localhost a přímo uvedené privátní IP adresy. Nepotvrzené cíle, internetové aliasy modelů a import bez ověření obou konců se zamítnou. Katalog pracuje s krátkodobou dostupností, takže bez čerstvé kontroly může být po restartu prázdný. Vynucení pro inferenci nenahrazuje pravidla sítě pro nástroje, proxy, synchronizaci a jiné služby hostitele.

## Přístup a aktualizace

- Přímou inferenci povoluje `api.providers.invoke`. Připojení musí mít výslovně vybrané služby nebo jít o profil Voice HTTP. `GET /api/inference/options?operation=GenerateImage` čte seznam v rozsahu volajícího. Lze přidat `privateOnly`, `hostOnly`, `withoutInternet` a `readyOnly`. Při omezení podle dostupnosti se hlasy jednoho modelu mohou vrátit v různých skupinách. Tento dotaz nevyvolá placenou inferenci.
- Editor agenta čte `GET /api/agents/{agentId}/inference-options` s parametrem `operation` a oprávněním k úpravě agenta. Volby editoru neudělují přístup k přímému spuštění přes API.
- Správa a kontrola uloženého připojení používá `api.providers.manage`. Kontrola dostupnosti a načtení seznamu modelů jsou oddělená volání pod `/api/agents/providers/{providerId}/`. Změna nebo výpadek katalogu automaticky nenahradí model v agentovi či workflow.
- Při omezení služeb nebo změně cíle zkontrolujte přehled dopadu. Uživatel může vidět jen jemu přístupná použití. Při omezeném rozsahu nemusí být výčet úplný. Změna návrhu po otevření potvrzení vyžaduje novou kontrolu. Opravy jednotlivých vazeb provádějte v příslušném editoru nebo přes kontrolu modelů. Po nejasném výsledku placené operace zkontrolujte historii před opakováním.
- U sdílené instance nejprve vytvořte publikaci a přidělte službu konkrétnímu strojovému pověření. Na straně příjemce ověřte zdroj a potvrďte vybrané služby. Důvěru lze převzít nebo přepsat. Podrobné kroky a rozsahy uvádí [návod ke sdílení](../../shared-providers.md).

## Přechod instalace

Před změnou zazálohujte databázi a odpovídající chráněné úložiště. Pro dřívější databáze nejprve ověřte [výchozí migraci PostgreSQL](../../operations/postgresql-beta-baseline.md). Migrace `20261225040624_UnifiedProviderServices` přidává dva volitelné sloupce pro přidělení publikací a místní výběr importů. Staré publikace nezískají nová oprávnění.

Profily bez oddílu `inferenceServices` si ponechají dosavadní účel. Explicitní výběr provádějte až po aktualizaci všech zapisujících hostitelů. Zkontrolujte dosud používané modely mimo seznam návrhů a závislosti hlasu. Uložte přesnou sadu služeb, ověřte po opětovném načtení a proveďte samostatný test každé operace. Samotné odebrání sloupců nevrátí staré konfigurace agentů a poskytovatelů. Pro návrat po uložení nových nastavení obnovte odpovídající zálohu včetně konfigurací a vazeb. Video a nové samostatné zvukové kroky ve workflow zůstávají mimo rozsah.

## Co prošlo na vývojovém počítači

Použili jsme izolované profily a databáze PostgreSQL. Při těchto zkouškách jsme neměnili nastavení běžné instance na portu 5032.

| Scénář | Ověřený výsledek |
|---|---|
| Jeden profil v prohlížeči | Po uložení a načtení zůstalo vybráno všech šest služeb. Tato zkouška editoru používá testovací klíč. |
| Dva agenti v prohlížeči | Současně uložené místní a Realtime trasy fungovaly s vypnutým globálním hlasem. Vstupem byla česká nahrávka přivedená do simulovaného mikrofonu Chromium. U místního přepisu se v jednom běhu změnilo první písmeno slova „Dnes“. |
| Místní HTTP a OpenAI Realtime | Piper s hlasem Jiří a Whisper small, zvlášť `gpt-realtime-2.1-mini` a `gpt-live-transcribe`. Syntéza a zpětný přepis české věty prošly přímo i mezi dvěma instancemi. Pokus o další použití spotřebované relace byl odmítnut. Sdílený mikrofon přenáší PCM a vrací finální text. |
| Obrázky | Na jednom připojení s chatem model `gpt-image-2` vytvořil červený hrnek a upravil jej na modrý. Oba výstupy jsme zkontrolovali vizuálně. Mezi dvěma instancemi prošla tvorba i úprava s ověřením formátu PNG. Analýza přes sdílený chat s vizí určila červenou barvu původního hrnku. |
| Rozhodování | Přes dvě instance prošel textový dotaz na místní `nemotron-3.5-decision:8b` v Ollamě. V2 vyžaduje přidělení modelu a nativní protokol. Sdílené rozhodování s přílohami a převod na běžný chat jsou vyloučeny. |
| Bez internetu | `qwen3:4b` odpověděl přes loopback i z odděleného kontejneru bez výchozí trasy přes dosažitelný bod v LAN. Prohlížeč zobrazil místní položky v agentech, Simple Chat a workflow a zachoval uložené vzdálené vazby. |

Živé zkoušky nepouštějte automaticky nad klíči zákazníka. [Integrační testy](../../../tests/Integration/CanDoItAll.Tests.Integration) obsahují oddělené skupiny `LiveInferenceImagesTests`, `LiveVoiceRoutesTests`, `LiveInferenceAvailabilityTests` a `SharedMediaIntegrationTests`. Poslední skupina zahrnuje i neplacené kontraktové testy. Pro skutečné volání zvolte konkrétní test a jeho vstupní proměnné včetně `CANDOITALL_RUN_LIVE_PROVIDER_TESTS=1`. Zkoušky přímého a sdíleného zpracování obrázku a OpenAI Realtime mohou být účtovány.
