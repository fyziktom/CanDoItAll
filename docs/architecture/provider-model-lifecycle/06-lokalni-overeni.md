# 6. Místní ověření STT a TTS

[Návrh a priority](README.md) · [Architektura hlasu](05-hlas.md) · [Pořadí práce](04-realizace.md)

**Původní plán z 24. 12. 2026.** Výsledky po implementaci, použité verze modelů a rozsah ověření jsou v [protokolu z místního PC](07-overeni.md).

## Co je k dispozici

Místní vývojový PC má Windows 11 x64, přibližně 64 GB operační paměti, RTX 4090 Laptop se 16 GB videopaměti, dostupný Docker Engine pro linux/amd64, Docker Compose, FFmpeg a FFprobe. V lokálním seznamu obrazů a kontejnerů jsem podle názvu nenašel Speaches ani běžné alternativy pro test hlasu. Přístup ke GPU uvnitř kontejneru a kompatibilita konkrétních vah zatím ověřeny nejsou.

Pro první opakovatelnou zkoušku navrhuji [Speaches](https://speaches.ai/) v [lokálním kontejneru](https://speaches.ai/installation/) v režimu CPU. GPU vyzkoušet zvlášť pro porovnání odezvy. Služba podporuje obě rozhraní. Je to kandidát pro zkoušku kompatibility, žádná závislost produkční instalace na Dockeru nebo Speaches z toho neplyne.

| Účel | Kandidát k místnímu ověření | Co zjistit před použitím |
|---|---|---|
| Přepis | [faster-whisper v Speaches](https://speaches.ai/usage/speech-to-text/), vícejazyčný `Systran/faster-whisper-small` | Ověřit dostupné ID u připnuté verze, český jazyk, skutečně přijímané formáty a odpověď JSON. |
| Česká syntéza | [Piper pro Speaches, cs_CZ Jirka](https://huggingface.co/speaches-ai/piper-cs_CZ-jirka-medium) a [HTTP syntéza](https://speaches.ai/usage/text-to-speech/) | Doložit kombinaci ID modelu, hlasu, podporované verze enginu a kvality WAV. Nevydávat název repozitáře automaticky za ID hlasu. |
| Dostupnost | [Katalog Speaches](https://speaches.ai/usage/model-discovery/) | Rozlišit online registr dostupných balíčků a skutečně stažené modely na serveru. Pro test offline využít jen místní inventář. |
| Realtime | [Přepis](https://developers.openai.com/api/docs/guides/realtime-transcription) a [zvukový výstup](https://developers.openai.com/api/docs/guides/realtime-conversations) | Samostatná zkouška přes server CanDoItAll na tomto PC. U externí služby předem odsouhlasit cíl a náklady. Výsledek vykázat odděleně od provozu bez internetu. |

## Průběh zkoušky

1. **Připravit izolované prostředí.** Podle [místních pravidel](../../testing.md#development-build-and-fixture-reuse) znovu použít vhodný izolovaný host a databázovou zápůjčku. Před založením dalších prostředků zaznamenat vlastníka. Běžnou instanci na 5032, její nastavení a uživatelské kontejnery neměnit. Pro oddělený testovací profil nezpřístupnit klíče běžné instalace.
2. **Připravit službu.** Zaznamenat verzi a digest obrazu, identitu a revizi vah, licenci každého artefaktu a použité zvukové formáty. Zpřístupnit pouze na loopbacku nebo privátní testovací síti. Váhy připravit před offline částí. Zkontrolovat i chování při prvním volání po restartu se zakázaným stahováním.
3. **Ověřit službu přímo.** Samostatně předat známý soubor ke STT a text k TTS. Zaznamenat skutečné odpovědi bez obsahu a tajemství. Prověřit velikost, dekódování, dobu a přehratelnost audia. Tím se odliší problém serveru od chyby integrace. Žádné čtení uživatelského mikrofonu bez souhlasu.
4. **Ověřit aplikaci.** S produkčními ovladači provést stejné úlohy přes [HTTP API CanDoItAll](../../agent-voice-api.md) i Blazor. UI používá [BrowserVoiceInput](../../../src/MAF/Common/CanDoItAll.AgentFramework.Voice/BrowserVoiceInput.cs) a služby přímo. Samotný úspěch REST proto nestačí. Použít nahrávku jako řízený vstup prohlížeče a skutečný přehrávač. Prověřit [chat agenta](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Pages/Components/AgentChatPanel.razor.cs#L1936-L1999), [kontextové okno](../../../src/MAF/Common/CanDoItAll.AgentFramework.Components/ContextualAgentWorkspaceWindows.razor#L1661-L1690), [proces](../../../src/Modules/CanDoItAll.Modules.Processes/Components/ProcessWorkspaceShell.razor#L1927-L1974) i [přiřazeného agenta](../../../src/App/CanDoItAll.Web/Components/Collaboration/SharedAgentWindowContent.razor.cs#L139-L181).
5. **Prokázat lokálnost.** Po přípravě vah zablokovat veřejný odchod pouze izolovaným účastníkům zkoušky. Evidovat povolené i odmítnuté cíle z aplikace a z hlasového serveru včetně katalogu. Výsledek vyžaduje nulový pokus o cizí přenos v hlasové cestě a funkční přepis i přehrání po studeném startu. Nedotýkat se systémové politiky ostatních aplikací. Odděleně vyzkoušet firemní HTTPS s ověřením certifikátu a Bearer.
6. **Uzavřít.** Pořídit redigované výsledky kontrol, snímky UI a evidenci izolace. Zastavit a odstranit jen vlastní dočasné prostředky, uvolnit zápůjčky a ověřit stav podle [pravidel úklidu](../../testing.md#bundle-resource-cleanup).

## Akceptační matice

Matice popisuje cílový rozsah zkoušek. První dva a offline kontrola jsou podmínkou pro tvrzení o funkčním firemním režimu. Každý z dalších podporovaných režimů má vlastní důkaz.

| Případ | Vstup | Očekávaný výsledek |
|---|---|---|
| H01. Vlastní HTTP oběma směry | Jedna místní služba, dvě různá ID modelů, bez klíče | Funkční čeština, žádný Authorization, žádná veřejná služba. Restart serveru i aplikace zachová volbu. |
| H02. Nezávislé HTTP služby | Oddělené profily a různé adresy STT a TTS. Jeden poskytuje pouze přepis, druhý pouze syntézu. | Každý obdrží jen příslušný vstup a odpovídající vlastní pověření. Výpadek jednoho nezablokuje druhý. |
| H03. Omezený katalog | Chybí `/models`, vlastní ID, vlastní hlas, odlišná cena, shoda jména s vyřazeným cloudovým modelem | Administrátor nastaví a ověří povolenou operaci přímo. Žádný falešný termín, sazba, přepnutí nebo požadavek do OpenAI. |
| H04. Nezávislá STT a TTS data | Česká nahrávka z jiného zdroje a samostatný text „Schůzka není v úterý. Začíná ve středu v osm třicet.“ | Potvrdit negaci, den a čas poslechem i kontrolou přepisu. Doplnit jména, čísla a citované pokyny. Vlastní TTS → STT je doplňující test, nevylučuje vzájemně zakrytou chybu. |
| H05. Web a API | WebM či MP4 z prohlížeče, WAV přes API, dva odlišné samostatné soubory, neplatný formát, hraniční délky | Správné pořadí, žádné dílčí vydání po chybě. API zachová 1–12 souborů, součet 25 MiB a 4 096 znakových jednotek UTF-16 u řeči. UI spojí fragmenty jednoho kontejneru před přepisem. |
| H06. Selhání a práva | Prázdná URL, neplatný certifikát, změna adresy, 401/403, timeout, chybné JSON nebo zvuk při HTTP 200, odvolaný grant | Srozumitelná bezpečná chyba, žádné opakované účtování či cizí příjemce. Odebrané právo zastaví nový přenos i vydání výsledku. |
| H07. Realtime po jednom směru | HTTP STT + Realtime TTS, Realtime STT + HTTP TTS, nakonec Realtime oběma směry. Pouze výslovně povolená kombinace. | Úspěch každé zkoušky doložit jednotlivě. Zamítnutá kombinace se zastaví před přenosem. Souborový klient dál funguje dle vlastní konfigurace. |
| H08. Chování v čase | Zpožděné nebo duplicitní události, změna účtu a textu, dvě okna, Stop uprostřed, ztráta spojení po první části | Nejvýše jeden úplný přepis, žádný povel z dílčího výsledku, žádný zvuk v cizím okně. Uvolněné zařízení, fronty a rezervace. |
| H09. Přechod ze starší verze | Uložený HTTP profil, agent s vlastním hlasem, nezapsaný náhled nové trasy, souběžná změna workflow a zápis starého klienta | Náhled nezmění nastavení. Konflikt nepřepíše nové hodnoty. Návrat k dostupnému HTTP je možný samostatným rozhodnutím. Ovladač, aplikace i průvodce zobrazí stejný účinný cíl. |

## Co měřit a čemu už dnes odpovídají testy

Pro každý pokus zaznamenat datum, revizi aplikace, typ zdroje, požadovaný model, poskytovatelem potvrzené ID nebo „nepotvrzeno“, hlas, protokol, cestu UI/API, typ pověření bez hodnoty, délku vzorku, čas přepisu, dobu do prvního zvuku a konec přehrání. Rozlišit studený start a opakovaný běh. U živého přepisu přidat čas do první hypotézy a konečného textu. Uvést spotřebu a skutečnost, zda jde o vykázanou hodnotu nebo odhad.

- [Stávající integrační náhrady](../../../tests/Integration/CanDoItAll.Tests.Integration/AgentVoiceApiIntegrationTests.Harness.cs#L60-L80) pokrývají smlouvu API. [Živý test](../../../tests/Integration/CanDoItAll.Tests.Integration/LiveVoiceRoundTripTests.cs#L102-L126) konfiguruje přímo veřejné OpenAI. Pro místní službu je třeba samostatný profil a skutečný ovladač.
- [Test hlasového editoru](../../../tests/Components/CanDoItAll.Tests.Components/AgentSettingsSessionTests.cs#L179-L207) pracuje s uložením před přehráním. Přidat odlišnou zkoušku s nulovým počtem zápisů nastavení a stejnou revizí před i po.
- [Test v Chromium](../../../tests/Playwright/CanDoItAll.Tests.Playwright/ProcessVoiceBrowserTests.cs#L10-L60) a [životní cyklus JS](../../../tests/MAF/agent-framework-voice.lifecycle.test.cjs#L143-L273) jsou základem pro zkoušky mikrofonu a fronty. U MediaRecorder počkat na více neprázdných událostí, v testu délky alespoň na tři. Ověřit délku dekódovaného spojeného zvuku. První událost může obsahovat jen hlavičku.
