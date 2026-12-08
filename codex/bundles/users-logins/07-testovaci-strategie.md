# Jak otestovat oprávnění, schválení a konflikty

Testování má odpovědět na tři otázky. **Kdo směl rozhodnout? O jakém přesně obsahu rozhodl? Co po rozhodnutí skutečně existuje na obou instancích?** Pouhý úspěšný HTTP status všechny tři neprokazuje. Níže je návrh budoucích produktových testů a konkrétní matice pro jejich výběr.

## Úplné pokrytí pravidel, u nichž chyba zpřístupní data

Pro příkaz **Schválit** zafixovat stav „Čeká na správce“ a v čistém testu vyzkoušet všech 64 kombinací těchto šesti podmínek. Předpokladem je doporučený režim s jiným žadatelem a schvalovatelem.

| Podmínka pro kladné rozhodnutí | Záporný případ |
| --- | --- |
| Platná lidská relace patří ke správné cílové instanci a profilu | Relace vypršela, byla odvolána, chybí nebo je strojová. Jednotlivé důvody navíc pokryjí testy adaptéru identity |
| Účet má právě nyní oprávnění přijímat tento druh návrhu | Původní správce o roli přišel při otevřeném dialogu |
| Ověřený schvalovatel je odlišný od ověřeného žadatele | Stejný účet přišel jinou relací či způsobem přihlášení |
| Všechna doménová rozhodnutí jsou oprávněná pro požadované publikum | Správce příjmů může číst žádost, chybí však oprávnění potvrdit navrhovanou vazbu CRM |
| Povinné vazby jsou vyřešené a bezpečnostní pravidla povolují zahrnutý obsah | Chybí afiliace nebo kontrola souboru. Zvlášť prověřit i tvrdý zákaz a nedostupný skener |
| Shoduje se verze žádosti, schválený obsah, mapování, cílové verze a aktuální pravidla | Změnil se hash, údaj cílové strany nebo závazné bezpečnostní pravidlo |

Přesně jedna kombinace připouští přechod do „Schváleno“. U ostatních nesmí vzniknout souhlas ani obchodní zápis. Rozlišit odepření, zastaralý plán a nedostupné podklady bez vydání skrytých údajů. Nad stavovým modelem příjmu projít všechny dovolené dvojice stav–příkaz a záporné protějšky. Především po zamítnutí či vypršení už nesmí být žádost přijata.

Pro uživatele bez samostatného přístupu do CRM ověřit zvlášť čtení jména řešitele přes úkol. Čtyři podmínky jsou platná relace, aktuální právo číst tento projekt, existující vazba úkolu na danou osobu a povolení CRM zveřejnit její jméno tomuto publiku. Všech 16 kombinací lze levně projít na úrovni pravidla. Jen při všech splněných podmínkách se v projektové odpovědi objeví jméno. Při chybějícím členství nesmí přijít ani úkol. Při skrytém jménu ověřit schválený neutrální popisek nebo vynechání pole. Samostatně ověřit účet se skutečným přístupem do CRM, který se do adresáře dostane nezávisle na členství v projektu.

Pro opakování příkazů, změnu pořadí událostí a restarty generovat krátké posloupnosti. Platí nejvýše jedno cílové převzetí, žádné zveřejnění před schválením, žádné nové vydání chráněných dat ani nový zápis po účinném odvolání oprávnění a žádné znovuotevření zdroje při nejasném výsledku. U samostatné publikace musí jít po odevzdání dál upravovat lokální definici. Po převzetí projektu musí být v aplikaci právě jeden zapisovatelný autoritativní projekt. Zaznamenat první selhávající posloupnost a její reprodukovatelný seed.

## Devět scénářů pro vzájemně kombinovatelné vlastnosti

Zde je cílový profil podporovaný, předkontrola hotová, oba účty mají potřebná práva a schvalovateli je stále dostupná stejná revize. Doručení znamená doručení **příkazu správce**. Při opakování i po ztrátě odpovědi se použije stejná identita příkazu. Tabulka může běžet jako aplikační či HTTP kontrakt proti kontrolovanému OIDC poskytovateli s profilem claims zvolené integrace.

| Scénář | Předmět | Přihlášení správce | Rozhodnutí | Doručení |
| --- | --- | --- | --- | --- |
| P1 | Projekt | Heslo | Schválit | Jednou |
| P2 | Projekt | Keycloak | Zamítnout | Opakovat |
| P3 | Projekt | Entra ID | Vrátit | Ztracená odpověď |
| P4 | Workflow | Heslo | Zamítnout | Ztracená odpověď |
| P5 | Workflow | Keycloak | Vrátit | Jednou |
| P6 | Workflow | Entra ID | Schválit | Opakovat |
| P7 | Proces | Heslo | Vrátit | Opakovat |
| P8 | Proces | Keycloak | Schválit | Ztracená odpověď |
| P9 | Proces | Entra ID | Zamítnout | Jednou |

Čtyři osy po třech hodnotách dávají 81 úplných kombinací. Pro šest dvojic os existuje 54 dvojic hodnot. Těchto devět řádků pokrývá všech 54, každou právě jednou. Po změně dimenzí nebo omezení znovu spočítat pokrytí vůči přípustným hodnotám. Schválení musí mít jediný dohledatelný záznam a umožnit jen následný předepsaný účinek. Zamítnutí uzavře žádost, vrácení dovolí další revizi. Po zamítnutí i vrácení zůstane počet živých projektů a definic stejný. Řádky pro proces označit jako plánované do vzniku jeho adaptéru. Kvalifikaci skutečných poskytovatelů pokrývá samostatná vrstva níže. [NIST SP 800-142, kombinatorické testování](https://csrc.nist.gov/pubs/sp/800/142/final)

## Kombinace s vyšším rizikem potřebují vlastní test

| Situace | Co přesně musí test ověřit |
| --- | --- |
| Stejný e-mail ve dvou vydavatelích, existující účet s heslem a později nový klient Entra | Identita se nepřevezme podle e-mailu. Připojení provede oprávněný správce, zachová správné interní ID a zruší stará pověření podle změny. Chybějící skupiny v claims nepřidají oprávnění |
| Dvě různé osoby, dva projekty, otevřený editor, soubor a stream. Správce odebere členství během práce | První HTML, dotazy a počty ukážou jen povolené projekty. Po odebrání členství server odmítne zápis i další chráněná data v události, nepoužije dříve vydaný souborový přístup a neuvolní současný obsah v odpovědi na konflikt. Oprávněný kolega dál pracuje. Ověřit opětovné připojení okruhu a odhlášení |
| Odesílatel má právo nahrát, příjemce má právo schválit, oba postrádají detail cizí CRM osoby | Odesílatel se nedozví kandidátovo jméno, kontakty ani rozdíl v počtech výsledků. Správce může požádat oprávněného vlastníka o řešení. Bez něj nevznikne živá vazba. Totéž platí při přímém volání služby či API |
| Stejné jméno a e-mail, různé firmy, osoba dvakrát v jedné dávce a změna afiliace během posuzování | Jeden schválený výběr lze použít pro oba odkazy pouze při shodném kontextu. Správné osoby i afiliace ověřit v uložených projektových přiřazeních. Zastaralé mapování se znovu posoudí. Počty osob, zaměstnavatelů a uživatelských účtů se bez samostatného práva nezmění |
| Stažené workflow má lokálně změněný prompt, firemní revize stojí. Poté na cíli upravit pouze závislou komponentu, nakonec obě strany rozdílně | První případ navrhne variantu či novou revizi. Druhý zneplatní posouzení i při stejném ID hlavní definice. Třetí ukáže obě změny. Ověřit otisky, cílové vazby, neměnnost starého vydání, viditelnost soukromého konceptu i počet spuštěných běhů (nula) |
| Proces změní pořadí kroků, řešitele nebo schvalovací podmínku, případně se neshoduje major verze formátu | Změna významu se neztratí při kanonizaci. Starší dokument bez prokazatelného základu se neaktualizuje podle názvu. Nepodporovaná povinná část zastaví přijetí před první viditelnou mutací |
| Čtenář projektu vidí účel workflow, editor může změnit úkol a třetí účet má právo spouštět schválenou revizi | První dva účty nezaloží běh ani prostřednictvím agenta. Třetí může založit běh jen pro daný projekt, revizi a povolené vstupy. Odebrání delegace mezi zařazením a provedením zabrání dalšímu chráněnému kroku. Dříve dokončený účinek zůstane v auditu |
| Běžný soubor, inertní vzorek skriptu, nepovolený obsah, neprověřitelná příloha, nedostupný skener a změna bajtů po kontrole | Pro každý stav ověřit důvod v přehledu správce a odpovídající možnost rozhodnout. Běžný člen soubor v karanténě neotevře. Náhled nic nespustí. Schválení jednoho otisku nikdy nezpřístupní jiné bajty. Zkontrolovat i soubor uložený pouze ve Files a dvě vazby na stejné bajty |
| Žadatel má pouze právo podat návrh a použije dosavadní ruční import, vzdálený katalog nebo požádá o zveřejnění přijatého konceptu | Živý projekt ani firemní vydání nevznikne bez platného rozhodnutí pro tuto cestu. Ověřit přes aplikační službu i podporované uživatelské vstupy, že se nezměnila dostupnost přes API nebo sdílený katalog. Kontrolní uživatel s právy může samostatně vytvořit místní koncept |
| Dva správci rozhodnou současně, žadatel odvolá souhlas, nebo se změní pravidla po schválení | Na skutečném PostgreSQL se dvěma nezávislými připojeními se schválení, zrušení a převzetí jednoznačně seřadí. Opakovaný příkaz se stejnou identitou a jiným obsahem skončí konfliktem. Na starý plán nepřejde nové oprávnění |
| Zdroj se při čekání na správce změnil, dojde k pádu před cílovou transakcí nebo ke ztrátě odpovědi po potvrzení | Pro stejná data porovnat zdrojový stav zápisů, cílové ID, počet obchodních záznamů, potvrzení a dostupných souborů před/po obnově. Převzatý projekt se podruhé nezaloží. Rozpracovanou publikaci dál lokálně editovat lze. Úklid osiřelého souboru nesmí poškodit převzatý soubor, jiný projekt ani záznam potřebný pro obnovu |

## Kde test běží a co může nahradit testovací dvojník

| Vrstva | Reálné části a rozsah | Čím měřit výsledek |
| --- | --- | --- |
| Unit a kontrakty vlastníků | Čistá pravidla pro rozhodnutí, stav žádosti, CRM a rozdíly zdroj–základ–cíl. Řízené hodiny, vracený stav skeneru a malé verzované vstupy. Před přesunem společných částí zachytit dnešní chování účtů v1/v2, ZIP v2/v3 a opakovaného stažení workflow | Logická rozhodnutí, přesný důvod a pole vrácená příjemci. U otisků ověřit nezávislost na technických ID a pořadí vlastností objektu i citlivost na významné pořadí, obsah, oprávnění a vazby. [Šablony procesů](../../../tests/Unit/CanDoItAll.Tests.Unit/ProcessTemplateGitFoundationTests.cs) · [Archiv projektu](../../../tests/Unit/CanDoItAll.Tests.Unit/ProjectPackageHardeningTests.cs) |
| HTTP, persistence a soubory | Reálný server, PostgreSQL, skutečné dočasné bajty, ZIP, registry účtů a transakce příslušných modulů. Dvojník řídí jen čas výpadku, odpověď skeneru nebo IdP. Synchronizační bariéra určí pořadí závodu bez náhodného čekání | Počet cílových účinků a odkazů, rozhodnutí a revize v databázi, práva při čtení obsahu a chování po otevření nového procesu. [Relace API](../../../tests/Integration/CanDoItAll.Tests.Integration/ApiUserSessionIntegrationTests.cs) · [CRM preflight](../../../tests/Integration/CanDoItAll.Tests.Integration/PartyMergePreflightIntegrationTests.cs) · [Workflow import](../../../tests/Integration/CanDoItAll.Tests.Integration/RemoteWorkflowSharingIntegrationTests.cs) · [Výsledek importní transakce](../../../tests/Integration/CanDoItAll.Tests.Integration/ProjectTransferHistoryPersistenceTests.ImportCommit.cs) |
| Nativní Blazor přes Playwright | Oddělené prohlížečové kontexty žadatele a správce, třetí účet bez přístupu. Obě instance provozovat s vlastní databází, registrem a úložištěm. Hlavní cesty jsou projekt s Files a CRM, nezávislé zveřejnění upraveného workflow a vědomé odmítnutí rizikového přenosu | DOM i přímo vydané HTML/odpovědi, nepřítomnost zakázaných údajů, chování starého odkazu, souboru a rozepsaného editoru. Ve výchozím lokálním režimu prověřit práci bez účtů i se stávajícím strojovým API. [Existující fixture dvou instancí](../../../tests/Playwright/CanDoItAll.Tests.Playwright/SharedProviderTwoInstanceUiAcceptanceTests.cs) · [Nasazení API za TLS](../../../tests/Playwright/CanDoItAll.Tests.Playwright/ApiAccessDeploymentTests.cs) |
| Ověření konkrétního IDM | Automatický OIDC poskytovatel pro běžné PR ověří callback, podpis, publikum, expiraci, odhlášení a nové klíče. Samostatně projít skutečný Keycloak s testovacím realmem a skutečnou registraci ve vyhrazeném Entra tenantovi, včetně proxy, návratu po odhlášení a zvoleného pravidla pro hosty a deaktivaci | Přihlášení a revokace v hlavním Blazoru, druhá relace a zamítnutí na cizím projektu. Chybí-li testovací tenant nebo firemní signál pro vyřazení účtu, uvést přesně kterou integraci či garanci zatím nešlo kvalifikovat |

**Podmínky pro postup.** Sdílený režim lze otevřít pilotní skupině až po důkazu izolace přes UI, API, Files i události a po regresi lokálního režimu. Předání projektu navíc vyžaduje úspěšné zotavení mezi dvěma instancemi včetně prohraného souběhu. Každý další druh publikace přidává smluvní testy svého vlastníka a jednu celou uživatelskou cestu. Při změnách v repozitáři sestavit dotčené projekty v Release, potvrdit nenulový počet objevených testů, spustit odpovídající výběr a dokončit závaznou kontrolu portability. Izolovaný PostgreSQL server lze sdílet mezi testy, každá instance dostane vlastní databázi a řídicí adresář. [Postup repozitáře a práce s fixture](../../../docs/testing.md#development-build-and-fixture-reuse) · [Portability static gate](../../../docs/testing.md#portability-static-gate)

Pro ověření nákladů lokálního režimu byly na této větvi změřeny chráněné zápisy se souběhem a ověřeny stávající testy identity a plátna. Před vydáním porovnat tyto cesty také s kandidátem v lokálním a sdíleném režimu. [Výchozí měření, počty dotazů a kritéria regrese](08-lokalni-rezim-a-vykon.md)
