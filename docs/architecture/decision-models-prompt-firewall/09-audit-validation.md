# 9. Ověření auditu, přenosu a průvodce

[Plán dodávky](06-delivery.md) · [Požadavky správce](08-audit-and-overviews.md) · [Ovládání a API](../../../src/Modules/CanDoItAll.Modules.Prompts/README.md#overview-and-change-history)

## Rozsah

Dílčí dodávka navazuje na `a8e8a1b14` a požadavky z `c4debebab`. Zasahuje P1, textovou část P2 a vyhodnocení dodaných odpovědí z P3.

- V **Change history** správce otevře záznamy celé Galerie nebo přejde z editoru přímo na konkrétní prompt. Historie obsahuje čas UTC, druh operace, verzi, identitu aktéra a otisky. Zobrazuje aktuální název položky. Přejmenování nezmění identitu položky. Tělo promptu ani klíč se do protokolu nekopírují. Soukromá sada má samostatný pohled omezený na vlastníka.
- Web určuje identitu z ověřené relace. Operace chatu na pozadí dostane spolu s identitou vlastníka pouze údaje pro připsání změny. Při návratu ke schválení se použije totožnost právě přijaté operace. Po jejím skončení se informace odstraní i při zrušení. Přenesená identita nedává oprávnění. Migrace bez aktivního okruhu Blazor je systémová operace. Odhlášený nebo neplatný okruh nesmí získat tuto výjimku.
- **Overview** ukazuje celou aktivní knihovnu nezávisle na filtrech běžného seznamu. Počet vynechaných archivovaných položek je uveden zvlášť. Agregace a stránkování probíhají v databázi. Jedna stránka zobrazí nejvýše deset skupin nebo položek. Štítky se překrývají, takže součet podílů může překročit 100 %. Obnovení načte nový stav. Testy s 1 001 a 10 001 aktivními položkami ověřují věcnou správnost a hranice stránek. Neurčují garantovanou latenci.
- Vydanou textovou sadu lze přenést v JSON. Vývoz vstupů vynechá řešení. Klíč se přenese jen výslovnou volbou. Import po kontrole a náhledu vytvoří nový neuložený koncept bez vazeb na lokální prompty. SHA-256 odhalí poškození souboru, původ autora neověřuje.
- Průvodce zobrazuje absolutní počty a podíly celé verze vedle aktuálního výběru. Upozorňuje na rozdělení přesně shodných zadání. Hodnotí ručně dodané odpovědi, výsledky dělí podle kategorií a umožní přejít na jednotlivé chyby. Při dvou dodaných odpovědích z 24 případů zůstane 22 chybějících. Průměr se počítá jen z hodnocených odpovědí. Opuštěním průvodce se výsledky zahodí.

## Ověření

Windows, systémový .NET SDK 11.0.101, Release, PostgreSQL 18.6 na izolovaném portu 57657. Nová aditivní migrace `20261221142039_AddPromptChangeHistory` odpovídá úplnému modelu podle `dotnet ef migrations has-pending-model-changes`. Stávající migrační historie zůstává zachována.

Každému běhu předcházelo zjištění počtu testů přes `--list-tests` se stejným filtrem. Počet spuštěných a úspěšných testů vychází z TRX. Uvedeny jsou jedinečné scénáře cílených běhů bez započítání jejich předchozích opakování.

| Projekt | Očekáváno | Nalezeno | Prošlo | Filtr |
|---|---:|---:|---:|---|
| Unit | 143 | 143 | 143 | `FullyQualifiedName~CanDoItAll.Tests.Unit.Prompts.\|FullyQualifiedName~PromptsDbContextTests\|FullyQualifiedName~AgentChatBackgroundExecutionTests` |
| Components | 148 | 148 | 148 | `FullyQualifiedName~CanDoItAll.Tests.Components.Prompts.\|FullyQualifiedName~AgentChatOwnerProviderTests` |
| Integration | 49 | 49 | 49 | `FullyQualifiedName~PromptGalleryOverviewIntegrationTests\|FullyQualifiedName~PromptTestSuiteApiIntegrationTests\|FullyQualifiedName~PromptTestSuitePersistenceTests\|FullyQualifiedName~PromptsOwnerPersistenceTests.Runtime_model_matches_complete_schema\|FullyQualifiedName~ProjectTransferOwnerInspectionTests.All_twelve_areas\|FullyQualifiedName~MigrationBootstrapIntegrationTests\|FullyQualifiedName~ApiDocumentationCoverageTests\|FullyQualifiedName~SharedPromptAuditIdentityTests` |
| Playwright | 8 | 8 | 8 | `FullyQualifiedName~PromptGalleryBrowserTests` |

V databázi byly ověřeny změny dvou přihlášených uživatelů v jednom promptu, identifikace strojového přístupu, ochrana cizí sady, ztráta práv, konfliktní zápis a dvojí archivace. Odmítnutí zápisu do `Prompts_Changes` zrušilo i nové vydání sady a změnu revize. Testy sdílené instance rozlišují chybějící interaktivní okruh od neplatné nebo odhlášené relace. Samostatný test hlídá odstranění identity při zrušeném schválení agenta.

V prohlížeči je zahrnut přechod ze skupiny do seznamu, otevření historie nad editorem, návrat do něj, historie soukromé sady, průvodce, filtr chyb i vývoz s klíči a ověření nové kopie po importu. Výsledky byly ověřeny pro dané scénáře. Skutečná relace se vzdáleným poskytovatelem identity ani živý běh kurátora s modelem nebyly součástí testů.

Statické kontroly zahrnují registr vykreslování, validaci dokumentace a `portability-static`. Osm nových záznamů odpovídá stejným metadatům jako v předchozí migraci. Devátý zachycuje ordinální porovnání bez rozlišení velikosti písmen při hledání v zadáních. Pravidla skeneru se nezměnila.

Z celkem 348 cílených testů prošlo všech 348 bez přeskočení. Registr pokrývá 1 390 vstupů. Konečná kontrola bez přepisu evidence potvrdila 16 425 posouzených nálezů. Ověření rozložení v šířce 780 px kontroluje, že se seznam přesune pod graf. Na ploše 1 600 × 1 000 je vidět vedle sebe 24 vstupů a výběr 12 případů jedné třídy.

Po skončení běhů zůstaly na vyhrazeném serveru jen systémové databáze. Kontejner `cda-gallery-audit-a8e8a1b14` bez trvalých svazků byl odstraněn, port 57657 byl uvolněn a dočasný nástroj EF byl odinstalován. Běžná instance na portu 5032 zůstala mimo ověření.

## Hranice

Změny před migrací nemají zpětně přiřazené autory. Správce s přímým přístupem do databáze může upravit i auditní tabulku. Sledování změn aktivních pravidel, připnutí produkční verze, výstup mimo databázi a případné druhé schválení náleží do P8. Firewall se touto změnou nezapíná.

Jedna soukromá sada má nejvýše 200 případů. Dělení na trénink, kalibraci a nezávislý test, detekce významově podobných případů, přílohy, volání poskytovatelů, trvalé běhy a metriky ceny či chyb rozhodovacího modelu teprve následují. Současná podmnožina vydání nemá význam nezávislé validační sady. Úplná kvalifikace P10 před sloučením zůstává otevřená.
