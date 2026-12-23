# SB06 · Obnova oprávnění hostů po pádu

## Rozsah důkazu

[P01 až P04 v návrhu](../../../../../docs/architecture/decision-models-prompt-firewall/17-policy-lifecycle.md) rozlišují konec platnosti oprávnění a potvrzené zastavení běhu. Pozastavený proces mohl projít posledním ověřením a čekat na další přidělení CPU. Samotné vypršení patnáctisekundové platnosti proto nikdy nedovolí odebrat tohoto účastníka při publikaci. Volba chrání i při rozdělení sítě.

[Úložiště](../../../../../src/Modules/CanDoItAll.Modules.Prompts/Persistence/PromptPolicyStore.cs) řadí připojení, obnovy a obě fáze publikace v PostgreSQL zámkem jediného řídicího řádku. [Koordinátor](../../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptPolicyCoordinator.cs) vytváří pro každý start náhodné ID, do provozního logu zapisuje toto ID spolu s identitou dat a číslem procesu. Na hostu platí oprávnění nejvýše 13 sekund od začátku obnovy. Obnova běží po 4,5 až 5,5 sekundy. Při přechodu se host uzavře, potvrdí jeho ID a znovu ověří stav po 250 ms. Místní kontroly nad platnou vypnutou revizí neotvírají kontext EF.

- Řádné zastavení odebere oprávnění aktuální epochy. Nový proces získá vlastní ID.
- Pád vydavatele před zápisem revize zanechá časově omezený přechod. Po 20 sekundách jej další synchronizace pod zámkem uzavře. Zůstane předchozí účinná revize a nepotvrzený účastník zůstává evidovaný.
- Pád po úspěšném zápisu nemění účinnost revize. Při ztrátě odpovědi ověřit historii a případné opakování poslat pod stejným `publicationId`, se stejnou identitou vydavatele a stejným tělem. Jiný obsah pod tímto ID způsobí konflikt.
- Bez potvrzení všech účastníků nebo doloženého vyřazení vrátí pokus po vypršení přechodu HTTP 503. Nedokončená publikace nepřidá revizi.

## Provozní postup správce

1. V provozním záznamu incidentu určit původní proces podle ID běhu, datové sady a zdroje logů. Číslo procesu se může opakovat. Zabránit jeho automatickému obnovení. Doložit ukončení procesu včetně pracovníků, případně technickou izolaci od **všech** navázaných přenosů i vedlejších účinků. Odpojení vstupního směrování nestačí. Uchovat doklad pod jedinečným ID incidentu.
2. Na zdravém hostu otevřít časové okno správy firewallu. S přihlášením správce načíst `GET /api/prompt-firewall/expired-hosts`. Strojový token nedostane seznam ani oprávnění schválit izolaci. Každou nalezenou položku porovnat s provozním důkazem. Nepotvrzené procesy nevyřazovat.
3. Načíst aktuální politiku přes `GET /api/prompt-firewall`. Připravit kompletní požadovanou revizi včetně očekávaného čísla, důvodu a nového stabilního `publicationId`. Při pouhé obnově zachovat nastavení i pravidla. V poli `isolations` předat pro každý doložený běh `host` jako nezměněný objekt ze seznamu, `kind` odpovídající `ProcessStopped` nebo `AllEffectsIsolated` podle serializace popsané v OpenAPI a `evidenceId` jako UUID externího dokladu. Nepřidávat text důkazu, tajemství ani obsah požadavků.
4. Odeslat `POST /api/prompt-firewall`. Obě fáze porovnají datovou sadu, ID hostu, epochu, přesné pořadí obnovy a databázovou dobu platnosti s předloženým dokladem. Aktivní, obnovené či cizí oprávnění vyvolá konflikt. Po HTTP 409 znovu ověřit stav procesu a načíst čerstvý seznam. Před zápisem se znovu kontroluje osoba i původní časové okno.
5. Přes `GET /api/prompt-firewall/history` doložit právě jednu účinnou revizi s vydavatelem, časem, důvodem a odkazy na všechna použitá potvrzení izolace. Schválení, změna epochy a audit jsou jediný commit. Řádek izolovaného běhu zůstává ve staré epoše. Jeho ID se už neúčastní dalších publikací a opětovná obnova pod ním je zakázána. Ověřit registraci náhradního běhu s novým ID. Neodstraňovat řádky ručně.

## Ověřovací scénáře a omezení

- [PromptPolicyEpochTests](../../../../../tests/Integration/CanDoItAll.Tests.Integration/PromptPolicyEpochTests.cs) měří 1 000 vypnutých vstupů bez dalšího vytvoření kontextu, simuluje pozdní obnovu a skok hodin, ztracené oprávnění správce, souběžné publikace a načtení již potvrzeného výsledku. Dva koordinátory nad skutečnou PostgreSQL a třetí přistupující během změny prověřují uzavření předchozí revize.
- Scénář restartu používá řízené hodiny a paměťové úložiště. Vyžaduje 503 bez důkazu, 409 pro jinou obnovu, 400 pro chybějící odkaz na doklad a úspěch jen s přesnou vazbou. Po úspěchu ověří audit, odmítnutí probuzeného starého běhu, nový start a další publikaci. [PromptFirewallManagementTests](../../../../../tests/Integration/CanDoItAll.Tests.Integration/PromptFirewallManagementTests.cs) ověřují 403 i pro strojový token s oprávněním správy firewallu.
- Služba dokáže ověřit totožnost správce a přesnou vazbu na řádek. Obsah externího dokladu a skutečný stav odstavených procesů ověřuje správce. Test simuluje zastavení účastníka, nezahrnuje vypnutí OS ani fyzické přerušení sítě.
- Kontrola revize těsně před zavoláním transportu zatím nemá atomickou vazbu na samotné předání. Testy prokazují odmítnutí dřívějšího souhlasu při další kontrole. Nepokrývají pozastavení procesu mezi poslední kontrolou a zahájením přenosu.
- [Aditivní migrace](../../../../../src/Foundation/CanDoItAll.Migrations.PostgreSql/Migrations/20261222225803_AddPromptPolicyEpochs.cs) přebírá nejvyšší existující revizi. Podle [postupu pro zachované instalace](../../../../../docs/operations/postgresql-beta-baseline.md) před změnou odstavit všechny starší zapisovatele a ověřit obnovu zálohy. Kopie s odlišným provozem vyžaduje samostatnou identitu datové sady a oddělení původních hostů.
