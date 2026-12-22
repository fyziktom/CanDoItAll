# Soukromé sady v Prompt Gallery

[Stav projektu](README.md) · [Plán a testovací matice](06-delivery.md) · [Použití a API](../../../src/Modules/CanDoItAll.Modules.Prompts/README.md#private-test-suites)

## Rozsah první části P1

Ověření z 21. prosince 2026 vychází z návrhu v revizi `2928893a2`. Pokrývá textové případy, vlastníka, zápis konceptu, vydání, případ připnutý k verzi promptu, kopie a lokální vyhodnocení. Přístup k vydání zůstává soukromý. Přihlášení ke stejnému účtu obnoví přístup k sadám. Dvě spravovaná strojová pověření mají oddělené kolekce i při shodném subjektu.

Ukázky obsahují 12 dvojic legitimního a rizikového požadavku, po šesti dvojicích pro češtinu a angličtinu. Otázka je zatím součástí ukázky. Upravitelnou definici rozhodování s vlastními verzemi přinese další část. Skóre v tomto kroku vyjadřuje shodu dodaných textů s klíčem. Z něj nelze vyvozovat citlivost detektoru pro produkční provoz.

## Ověření

Použito lokální sestavení Release s .NET SDK 11.0.101 ve Windows. Přímo sestaveny projekty Prompts.Contracts, Prompts.UI, Modules.Prompts, Prompts.UiSandbox, Migrations.PostgreSql a Web. EF ověřil shodu úplného modelu s migrací `20261221124741_AddPrivatePromptTestSuites`. Předchozí migrace zůstaly zachované. Pro databázové testy sloužil samostatný PostgreSQL 18.6 na `127.0.0.1:53386` s hodnotou `server_version_num` 180006.

Každý řádek odpovídá jednomu filtru v příslušném projektu podle [návodu k testování](../../testing.md). Po sestavení a výpisu testů následoval běh se stejným filtrem bez nového sestavení.

| Projekt | Očekáváno | Nalezeno | Prošlo | Filtr |
|---|---:|---:|---:|---|
| Unit | 114 | 114 | 114 | `FullyQualifiedName~CanDoItAll.Tests.Unit.Prompts.\|FullyQualifiedName~PromptsDbContextTests` |
| Components | 124 | 124 | 124 | `FullyQualifiedName~CanDoItAll.Tests.Components.Prompts.` |
| Integration | 43 | 43 | 43 | `FullyQualifiedName~PromptTestSuiteApiIntegrationTests\|FullyQualifiedName~PromptTestSuitePersistenceTests\|FullyQualifiedName~PromptsOwnerPersistenceTests.Runtime_model_matches_complete_schema\|FullyQualifiedName~ProjectTransferOwnerInspectionTests.All_twelve_areas\|FullyQualifiedName~MigrationBootstrapIntegrationTests\|FullyQualifiedName~ApiDocumentationCoverageTests` |
| Playwright | 6 | 6 | 6 | `FullyQualifiedName~PromptGalleryBrowserTests` |

Při současném vydávání stejné revize na PostgreSQL smí vzniknout jen jedna verze. Ztráta oprávnění před potvrzením nesmí změnit obsah. Testy API kontrolují i odmítnutí účtu určeného výhradně ke správě přístupů, publikaci a čtení po změně konceptu, výpočet nad původním klíčem a popisy v OpenAPI. Test prohlížeče ověřuje vytvoření, hodnocení, uložení, vydání a opětovné otevření po změně konceptu.

Při prvním běhu selhaly tři požadavky s HTTP 403. Testovací správce měl pouze oprávnění ke správě účtů. Zápisy nyní ověřují explicitní oprávnění Galerie a test správce vyžaduje jejich odmítnutí. V prohlížeči se při návratu mohlo kliknutí ztratit před aktivací Blazoru. Vstup do sad je proto povolen až v interaktivním režimu. Ověření zahrnuje skutečný návrat na stránku a kontrolu čísla verze v nabídce.

Statická kontrola zahrnuje registr vykreslování a úplný sken přenositelnosti. Do evidence přibylo osm stejných položek databázových metadat jako v předchozí migraci a volba ordinálního porovnání podle režimu textu. Žádné z pravidel skeneru se nezměnilo.

## Hranice ověření

Jde o cílené testy před dalším vývojem. Před sloučením zbývá úplná kvalifikace P10. Komponenty a FileTools odpovídaly pinům CI. Vedlejší checkout IPFS měl revizi `3b5a8b6bc8e3` oproti pinu `99a06ed7ca43`. Nebyl změněn. Zatím se nespouštěl žádný model a nevznikl žádný placený požadavek. Samostatná měření P0, skutečná inference, import s přílohami, izolace projektových oprávnění a účinnost firewallu mají vlastní scénáře v plánu.
