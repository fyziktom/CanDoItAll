# Rozšíření původního výběru testů

Na sestaveních Release pro .NET 11 bylo přes `--list-tests` nalezeno dalších **449 Unit a 465 Integration** v 51 třídách. Počty byly zkontrolovány podle výpisu jmen, bez překryvu s třídami v [původním výběru](04-csharp-testability-plan.md). Výběr je vázaný na projekt, nikoli na výskyt slova Integration v názvu třídy. Původních 597 a 193 spolu s doplněním dává **1 046 a 658 případů**, celkem 1 704. Ověřena byla dostupnost, testy v této revizi plánu neběžely.

Použít stejnou skladbu filtru a rozdělení na dva projekty jako v původním výběru. Pro každou třídu přidat výraz `FullyQualifiedName~.NázevTřídy.` do skupiny spojené logickým součtem. Oba výběry vylučují LiveProcess a Quarantined. Nové procesní zkoušky dvou hostů, výpadků, bezpečnosti a zátěže evidovat a provést samostatně. Názvy skupin slouží jen k výběru v tomto balíku.

| Skupina | Účel | Počet | Třídy a počty |
|---|---|---:|---|
| U9 | Životnost operace a konverzace | 63 | `AgentChatBackgroundExecutionTests` (17), `FileLlmConversationStoreTests` (17), `LlmConversationServiceTests` (29) |
| U10 | Náklady, rozpočet a historie | 166 | `AgentProviderUsageObservationAssemblerTests` (2), `AgentProviderUsageProjectionSourceTests` (2), `DecisionBudgetTests` (28), `FileProviderUsageWindowTests` (16), `ProviderHistoryCaptureTests` (28), `ProviderHistoryIdentityTests` (17), `ProviderHistoryPolicyTests` (10), `ProviderHistoryQueryTests` (23), `ProviderUsageAggregationTests` (7), `ProviderUsageNormalizationTests` (5), `ProviderUsageWindowTests` (28) |
| U11 | Autorita, předání a cíl spojení | 72 | `CanonicalAgentExecutionAuthorityResolverTests` (40), `SharedProviderSourceUriPolicyTests` (26), `UnknownSourceExecutionAuthorityBaselineTests` (2), `WorkflowProviderDisclosureInMemoryTests` (4) |
| U12 | Nástroje, protokol a vydání | 148 | `CrmPlanningToolAdmissionTests` (18), `HrSimpleChatResultDisclosureTests` (18), `MafSkillResultDisclosureTests` (16), `MafToolInvocationArgumentFormatterTests` (11), `MafToolInvocationConcurrencyPolicyTests` (3), `MafToolPolicyContextFactoryTests` (6), `MafToolProtocolCompressionTests` (6), `MafToolRequestDigestTests` (4), `MafToolResultCheckpointCodecTests` (8), `WorkspaceToolResultDisclosureTests` (58) |
| I5 | Historie a uložení nákladů | 124 | `ProcessDecisionBudgetPersistenceTests` (19), `ProviderHistoryAuthorizationIntegrationTests` (22), `ProviderHistoryCaptureIntegrationTests` (14), `ProviderHistoryOwnerPersistenceTests` (9), `ProviderHistoryPersistenceIntegrationTests` (23), `ProviderHistoryQueryIntegrationTests` (14), `ProviderHistorySourceProjectionIntegrationTests` (22), `ProviderUsageWindowPostgreSqlTests` (1) |
| I6 | Schválení, plánování a oprávnění | 165 | `AgentApprovalCheckpointRecoveryTests` (8), `AgentPlanningStepAdmissionTests` (6), `AgentToolAdmissionJournalIntegrationTests` (14), `MafGenericToolAdmissionIntegrationTests` (75), `MafPlanningStepRuntimeTests` (13), `MafToolAdmissionNativeLoopIntegrationTests` (27), `ProcessExecutionAuthorityPersistenceTests` (22) |
| I7 | Výsledky nástrojů, pracovního prostoru a workflow | 176 | `MafHrResultDisclosureIntegrationTests` (10), `MafImageGenerationResultDisclosureIntegrationTests` (15), `MafMemoryResultDisclosureIntegrationTests` (2), `MafStorageResultDisclosureIntegrationTests` (5), `MafWorkspaceToolResultDisclosureIntegrationTests` (34), `ProjectStructureResultDisclosureIntegrationTests` (49), `WorkflowFileProviderDisclosureIntegrationTests` (32), `WorkflowProviderDisclosurePersistenceTests` (29) |

## Samostatná kontrola obnovy a hostu

Po porovnání s odkazy z kapitol 19–22 doplnit nad rámec tabulky ještě dvě samostatně evidované třídy. Zjištění seznamu stejným postupem potvrdilo 6 dalších integračních případů. Celý inventář tedy zahrnuje 1 046 jednotkových a 664 integračních případů ve 114 třídách. **Celkem 1 710**, stále bez nových scénářů. Skupinu vyhodnocovat samostatně kvůli prostředí hostu.

- [AgentFrameworkExecutionRecoveryIntegrationTests](../../../../tests/Integration/CanDoItAll.Tests.Integration/AgentFrameworkExecutionRecoveryIntegrationTests.cs) · 2 případy. Zařadit jako výchozí regresi k D08 v SB01, SB08, SB10–12. Dvouhostitelský souběh dokázat navíc novým řízeným testem.
- [AgentsUsageApiTests](../../../../tests/Integration/CanDoItAll.Tests.Integration/AgentsUsageApiTests.cs) · 4 případy s označením HostPlatform. Zařadit k A07 a S03 v SB06, SB08, SB11–12 na podporovaném hostu. Ověřit skutečné provedení každého případu ve výsledcích běhu.
- [LlmChatOperationTests.cs](../../../../tests/Unit/CanDoItAll.Tests.Unit/LlmChatOperationTests.cs) obsahuje více tříd již zahrnutých v U8. Nepočítat podle jména souboru podruhé.

## Kontrola součtů při plánování

Následující tabulka je směrodatná pro kombinaci původních a doplňujících tříd. Pro úzkou změnu z ní vybrat přesný odpovídající filtr podle pravidel repozitáře. Znovu sestavit aktuální stav a před skutečným spuštěním odvodit počet z aktuálních deklarací včetně parametrů. Vyžadovat, aby nová a přesunutá chování měla odpovídající testy. Nepokládat celý seznam za testovací sadu vhodnou pro každou změnu.

| Etapa | Doplnit | Navíc U / I | Kombinace U / I | Vyžadované nové důkazy vedle původních |
|---|---|---:|---:|---|
| [SB01 · Referenční průchod a měřitelné předání](../subbundles/01-baseline/README.md) | U9 U10 U11 U12 I5 I6 I7 | 449 / 465 | 723 / 512 | M01–08 · D01–08 · A01 · O01 · S01–04 |
| [SB02 · Identita, doručení a životnost pokusu](../subbundles/02-attempts/README.md) | U9 U10 I5 I6 | 229 / 289 | 574 / 414 | M01, M04 · D01–08 · A01 · O02, O04 · S01, S05 |
| [SB03 · Profil, výpůjčky a dostupnost modelů](../subbundles/03-profile-lifetime/README.md) | U10 U11 I5 I6 | 238 / 289 | 645 / 383 | M02 · D04–05, D07 · A01 · O05, O07 · S01, S04 |
| [SB04 · Jedno řízení kapacity fyzického zdroje](../subbundles/04-dispatch/README.md) | U9 U10 U11 I5 | 301 / 124 | 782 / 270 | M03–04 · D06–07 · A02 · O03 · S05–06 |
| [SB05 · Sestavování dávek a samostatné offline úlohy](../subbundles/05-batching/README.md) | U10 U12 I5 I6 | 314 / 289 | 695 / 414 | M03–04 · D06 · A03 · O03, O07 · S01, S05–06 |
| [SB06 · Platnost politiky a audit na hranici předání](../subbundles/06-policy/README.md) | U10 U11 I5 I6 | 238 / 289 | 476 / 430 | M05, M07 · D03–06, D08 · A04 · O01–02, O04 · S03, S07, S09 |
| [SB07 · Jediný význam výsledku metody a Decision](../subbundles/07-detectors/README.md) | U10 U12 I5 I6 | 314 / 289 | 581 / 336 | M06 · D04–06 · A04 · O01, O06 · S02, S05, S08 |
| [SB08 · Vstupy, sestavený obsah a jedinečnost chatu](../subbundles/08-ingress/README.md) | U9 U10 U11 U12 I5 I6 I7 | 449 / 465 | 703 / 658 | M05, M07–08 · D01–05, D08 · A05 · O01–02, O04–06 · S01–03, S07, S09 |
| [SB09 · Hlas, média a přílohy](../subbundles/09-voice-media/README.md) | U10 U12 I5 I7 | 314 / 300 | 779 / 462 | M01, M07 · D04, D06 · A05 · O08 · S02, S06, S09 |
| [SB10 · Galerie, účtování a obnova](../subbundles/10-experiments/README.md) | U10 U11 I5 I7 | 238 / 300 | 512 / 347 | M04, M08 · D06–08 · A06 · O04, O07 · S04–05, S08 |
| [SB11 · Ověření kvality a kapacity](../subbundles/11-qualification/README.md) | U9 U10 U11 U12 I5 I6 I7 | 449 / 465 | 1046 / 658 | M01–08 · D01–08 · A01–07 · O01–08 · S01–10 |
| [SB12 · Přechod instalací a závěrečná revize](../subbundles/12-rollout/README.md) | U9 U10 U11 U12 I5 I6 I7 | 449 / 465 | 1046 / 658 | M08 · D07–08 · A07–08 · O04, O08 · S01–10 |

Počty se napříč etapami překrývají. První etapu použít k vymezení referenčních případů a zjištění začátku a konce účinku, včetně mezer v dosavadním pokrytí. SB11 ověřuje integrovaný výsledek. SB12 posuzuje celé vydání podle aktuální CI. Nezaměnit dosavadní testy používající vlastní úložiště či dvojníky za důkaz pořadí reálného předání.

[Izolované funkce M](05-isolation-and-measurement.md) · [Návaznosti požadavků a důkazů](../traceability/01-requirement-traceability.md)
