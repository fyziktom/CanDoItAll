# Protokol běhů

Větev `codex/firewall-decision-review`, výchozí revize `12d786fc4a2f9660f836183db6073219dbc2f18d`. [Kontrolní součty](inputs.tsv) jsou SHA256 obsahu z Git před úpravou a po ní. Jde o pracovní větev během vývoje. Běhy nepředstavují jediný binární obraz. Ke každé metodě jsou v [tests.tsv](tests.tsv) z TRX sečteny případy bez datových argumentů. [Naměřené hodnoty](measurements.txt) jsou vybrané řádky testovacího výstupu. Výpis neobsahuje konverzace, média, hlavičky ani parametry připojení.

## Command a výsledky

Windows, čas v UTC−04, .NET SDK 11.0.101, runtime 11.0.1, konfigurace Release. PostgreSQL 18.6 v izolovaném dočasném kontejneru. Naměřené doby zahrnují sdílení stroje s ostatními testy. Počet očekávaných případů vychází z výběru tříd, datových řádků a kontroly přes `--list-tests`. Při nesouladu se nejprve porovnává výčet. Dvě části i7a a i7b mají společný výčet int7 o 758 případech. Kód 1 označuje neúspěch celého běhu i při jediné chybě. Při zastavení pouze zjišťování testů nevzniká TRX a řádek zde není.

| Běh | Start | Konec | Výčet | Celkem | Prošlo | Selhalo | Přeskočeno | ExitCode |
|---|---|---|---:|---:|---:|---:|---:|---:|
| ref | 2026-12-22T18:39:33 | 18:39:42 | 37 | 37 | 37 | 0 | 0 | 0 |
| red2 | 2026-12-22T18:42:42 | 18:42:52 | 26 | 26 | 4 | 22 | 0 | 1 |
| agentred | 2026-12-22T18:41:57 | 18:43:13 | 12 | 12 | 11 | 1 | 0 | 1 |
| pred | 2026-12-22T18:43:13 | 18:43:22 | 6 | 6 | 1 | 5 | 0 | 1 |
| iref | 2026-12-22T18:41:22 | 18:43:43 | 6 | 6 | 6 | 0 | 0 | 0 |
| unit4 | 2026-12-22T19:13:52 | 19:14:39 | 323 | 323 | 319 | 4 | 0 | 1 |
| comp1 | 2026-12-22T19:18:24 | 19:18:29 | 8 | 8 | 2 | 6 | 0 | 1 |
| int3 | 2026-12-22T19:10:41 | 19:20:07 | 122 | 122 | 113 | 7 | 2 | 1 |
| comp2 | 2026-12-22T19:19:43 | 19:20:54 | 8 | 8 | 8 | 0 | 0 | 0 |
| unit6 | 2026-12-22T19:22:28 | 19:25:45 | 1362 | 1362 | 1356 | 6 | 0 | 1 |
| live7 | 2026-12-22T19:29:55 | 19:31:16 | 3 | 3 | 3 | 0 | 0 | 0 |
| unit8 | 2026-12-22T19:33:29 | 19:37:07 | 1370 | 1370 | 1369 | 1 | 0 | 1 |
| i7a | 2026-12-22T19:28:37 | 19:45:34 | 204 | 204 | 199 | 1 | 4 | 1 |
| live7b | 2026-12-22T19:46:22 | 19:48:02 | 2 | 2 | 2 | 0 | 0 | 0 |
| unit10 | 2026-12-22T19:49:15 | 19:52:45 | 1376 | 1376 | 1376 | 0 | 0 | 0 |
| pw10 | 2026-12-22T19:51:05 | 19:54:10 | 7 | 7 | 7 | 0 | 0 | 0 |
| comp11 | 2026-12-22T19:58:07 | 19:59:35 | 155 | 155 | 155 | 0 | 0 | 0 |
| unit11 | 2026-12-22T19:55:58 | 19:59:36 | 1380 | 1380 | 1380 | 0 | 0 | 0 |
| pw11 | 2026-12-22T20:00:06 | 20:03:15 | 7 | 7 | 7 | 0 | 0 | 0 |
| stop12 | 2026-12-22T20:05:46 | 20:06:51 | 2 | 2 | 2 | 0 | 0 | 0 |
| comp12 | 2026-12-22T20:11:15 | 20:12:44 | 155 | 155 | 155 | 0 | 0 | 0 |
| unit12 | 2026-12-22T20:09:31 | 20:13:07 | 1387 | 1387 | 1387 | 0 | 0 | 0 |
| pw12 | 2026-12-22T20:13:01 | 20:15:57 | 7 | 7 | 7 | 0 | 0 | 0 |
| i7b | 2026-12-22T19:28:37 | 20:24:22 | 554 | 554 | 522 | 32 | 0 | 1 |
| j6 | 2026-12-22T20:27:15 | 20:31:20 | 39 | 39 | 38 | 1 | 0 | 1 |
| j4 | 2026-12-22T20:25:54 | 20:31:41 | 56 | 56 | 56 | 0 | 0 | 0 |
| j1 | 2026-12-22T20:25:54 | 20:32:54 | 75 | 75 | 73 | 0 | 2 | 0 |
| j3 | 2026-12-22T20:25:54 | 20:33:02 | 67 | 67 | 65 | 0 | 2 | 0 |
| j5 | 2026-12-22T20:31:34 | 20:33:43 | 5 | 5 | 5 | 0 | 0 | 0 |
| j2 | 2026-12-22T20:25:54 | 20:34:21 | 80 | 80 | 80 | 0 | 0 | 0 |
| j7 | 2026-12-22T20:35:31 | 20:37:43 | 23 | 23 | 23 | 0 | 0 | 0 |
| j8 | 2026-12-22T20:35:58 | 20:38:24 | 34 | 34 | 34 | 0 | 0 | 0 |

- ref a iref zachycují původní produkční chování. red2, pred a agentred jsou negativní kontroly před opravami.
- comp1 ukázal chybějící izolované připojení. comp2 již použil testovací server. unit4 až unit11, int3 a i7a sloužily k odhalení regresí životnosti, čekání a ověřování oprávnění. U i7a zbyla chyba náhrady ovladače, která neprovedla ověření před předáním.
- i7b pokrývá širší dopady na starším sestavení. Po opravě spuštění obnovy politiky v newebovém hostu se opakují dotčené třídy. stop12 opakuje obě varianty reálného hlasového hosta po opravě souběžného ukončování.
- unit12 je široká sada běhu, protokolů, rozhodování a vlastníků. comp12 pokrývá komponenty, pw12 prohlížeč. j1 zahrnuje také negativní případy vydání odpovědi. j2 ověřuje chaty, agenty a newebový host. j3 ověřuje hlas, Galerie a vzdálené úlohy. j4 kontroluje workflow a veřejné smlouvy. j6 doplňuje soukromí a chování API konverzací. Původní odhad 42 případů nahradil výčet 39 ze všech šestnácti zamýšlených tříd. Jediná chyba j6 byla kontrola starého počtu deseti tabulek. j7 opakuje všech pět případů této třídy a osmnáct kontrol úplného modelu, vlastníků a migrací. j8 opakuje ostatních 34 případů z j6. Mezi těmito dvěma sestaveními se změnila jen tři místa v testech schématu.
- Živé testy jsou v běžném výběru vypnuté. live7, live7b a j5 používají pouze konkrétní místní testy Ollama přes loopback. Ze čtyř podmíněných testů j1 a j3 patří tři do j5. Další dva testy v j5 ověřují rozhodovací nástroj a chat. Externí placený test OpenAI zůstává vypnutý.

## Reprodukce

Po obnově připnutých závislostí a inicializaci izolovaného PostgreSQL podle [testovací příručky](../../../../docs/testing.md) nastavit `CANDOITALL_TESTS_POSTGRES_CONNECTION` v prostředí procesu. Buildy sdílející výstupy běží postupně. Proměnné prostředí živého běhu platí pouze pro j5. Přesné vstupy pro jednotlivé příkazy jsou níže, názvy metod pro předchozí průběžné verze v [tests.tsv](tests.tsv). Změna třídy, členských dat, kontraktu nebo výchozího profilu zneplatní příslušný výčet i měření.

```powershell
dotnet build $project -c Release --no-restore /m:1 -v:q
dotnet test $project --configuration Release --no-restore /m:1 --filter $filter --no-build --list-tests -v:q
dotnet test $project --configuration Release --no-restore /m:1 --filter $filter --no-build --logger "console;verbosity=normal" --logger "trx;LogFileName=$run.trx" --results-directory '.artifacts/inference-12d786fc4'
```

V případech se sestavením přímo při výčtu je místo prvních dvou řádků použit druhý příkaz bez `--no-build`. Po třech úpravách schématových kontrol v testech se při výčtu j7 navíc použilo `-p:BuildProjectReferences=false`. Produkční závislosti už byly sestavené.

```powershell
node --test tests/MAF/agent-framework-voice.lifecycle.test.cjs
dotnet ef migrations has-pending-model-changes --project src/Foundation/CanDoItAll.Migrations.PostgreSql --context AppDbContext --configuration Release --no-build
```

Kontrola přenositelnosti odpovídá [předepsanému postupu](../../../../docs/testing.md#portability-static-gate) s výsledky uvedenými ve [zprávě](../reviews/01-execution-report.md). U opravených chyb je rozhodující opakovaný běh nad změněným sestavením. Součty řádků nejsou počtem unikátních testů.

### unit12

```powershell
$run = 'unit12'
$project = 'tests/Unit/CanDoItAll.Tests.Unit/CanDoItAll.Tests.Unit.csproj'
$filter = 'FullyQualifiedName~.InferenceTransferTraceTests.|FullyQualifiedName~.DecisionInvocationTests.|FullyQualifiedName~.ProviderLocalBatchDispatcherTests.|FullyQualifiedName~.ProviderRuntimeAttemptLifetimeTests.|FullyQualifiedName~.ProviderStreamingDispatchTests.|FullyQualifiedName~.ProviderBackedLlmStreamingInvocationAdapterTests.|FullyQualifiedName~.ProviderHistoryCaptureTests.|FullyQualifiedName~.OllamaChatResponseResilienceHandlerTests.|FullyQualifiedName~.OpenAiChatCompletionsRealClientWireTests.|FullyQualifiedName~.ProviderDispatchLaneGateTests.|FullyQualifiedName~ProviderRuntimeProfileLifetimeTests|FullyQualifiedName~Mixed_profile_withdraws_only_the_dedicated_decision_route|FullyQualifiedName~Profile_with_only_a_dedicated_decision_model|FullyQualifiedName~.PromptDetectorEvidenceTests.|FullyQualifiedName~.PromptFirewallTests.|FullyQualifiedName~.PromptSemanticTests.|FullyQualifiedName~.PromptExperimentTests.|FullyQualifiedName~.PromptTestSuiteServiceTests.|FullyQualifiedName~.ProviderBatchJobBalancerTests.|FullyQualifiedName~.PromptsDbContextTests.|FullyQualifiedName~.PromptBatchExecutionTests.|FullyQualifiedName~.AgentVoiceTests.|FullyQualifiedName~.RemoteChatBatchTests.|FullyQualifiedName~.MafAgentRuntimeProviderHealthTests.|FullyQualifiedName~LlmChat|FullyQualifiedName~.ProviderRuntimeLifecycleTests.|FullyQualifiedName~.MafProviderAgentFactoryEmptyCompletionCompositionTests.|FullyQualifiedName~.EmptyCompletionRetryChatClientTests.|FullyQualifiedName~.MafRuntimeArchitectureServicesTests.|FullyQualifiedName~.SharedProviderPublicationAndCatalogTests.|FullyQualifiedName~.GraphModelDecisionTests.|FullyQualifiedName~.ProviderBackedLlmInvocationAdapterTests.|FullyQualifiedName~.ProviderStreamingDriverTests.|FullyQualifiedName~.AgentProviderCredentialDispatchScopeTests.|FullyQualifiedName~.ProviderHistoryLifecycleTests.|FullyQualifiedName~.ProviderRuntimeProfileSnapshotServiceTests.|FullyQualifiedName~.MafProviderTransportBoundaryChatClientTests.|FullyQualifiedName~.ProviderRuntimeContractOwnershipTests.|FullyQualifiedName~.LlmInvocationPortCompositionTests.|FullyQualifiedName~.SharedProviderRelayPolicyTests.|FullyQualifiedName~.ConcreteProviderDriverTests.|FullyQualifiedName~.ProviderRuntimeImageAnalysisServiceTests.|FullyQualifiedName~.ProviderRuntimeImageGenerationServiceTests.|FullyQualifiedName~.WorkflowExternalResponseServiceTests.|FullyQualifiedName~.WorkflowLlmLightweightPathTests.|FullyQualifiedName~.AgentChatBackgroundExecutionTests.|FullyQualifiedName~.FileLlmConversationStoreTests.|FullyQualifiedName~.LlmConversationServiceTests.|FullyQualifiedName~.AgentProviderUsageObservationAssemblerTests.|FullyQualifiedName~.AgentProviderUsageProjectionSourceTests.|FullyQualifiedName~.DecisionBudgetTests.|FullyQualifiedName~.FileProviderUsageWindowTests.|FullyQualifiedName~.ProviderHistoryIdentityTests.|FullyQualifiedName~.ProviderHistoryPolicyTests.|FullyQualifiedName~.ProviderHistoryQueryTests.|FullyQualifiedName~.ProviderUsageAggregationTests.|FullyQualifiedName~.ProviderUsageNormalizationTests.|FullyQualifiedName~.ProviderUsageWindowTests.|FullyQualifiedName~.CanonicalAgentExecutionAuthorityResolverTests.|FullyQualifiedName~.SharedProviderSourceUriPolicyTests.|FullyQualifiedName~.UnknownSourceExecutionAuthorityBaselineTests.|FullyQualifiedName~.WorkflowProviderDisclosureInMemoryTests.|FullyQualifiedName~.CrmPlanningToolAdmissionTests.|FullyQualifiedName~.HrSimpleChatResultDisclosureTests.|FullyQualifiedName~.MafSkillResultDisclosureTests.|FullyQualifiedName~.MafToolInvocationArgumentFormatterTests.|FullyQualifiedName~.MafToolInvocationConcurrencyPolicyTests.|FullyQualifiedName~.MafToolPolicyContextFactoryTests.|FullyQualifiedName~.MafToolProtocolCompressionTests.|FullyQualifiedName~.MafToolRequestDigestTests.|FullyQualifiedName~.MafToolResultCheckpointCodecTests.|FullyQualifiedName~.WorkspaceToolResultDisclosureTests.|FullyQualifiedName~.ProviderRuntimeDisconnectLoadTests.'
```

### comp12

```powershell
$run = 'comp12'
$project = 'tests/Components/CanDoItAll.Tests.Components/CanDoItAll.Tests.Components.csproj'
$filter = 'FullyQualifiedName~Transcript_firewall_sees_the_final_title_and_effective_notes_before_provider_dispatch|FullyQualifiedName~Manager_transcription_preserves_existing_text_and_attachment_for_review|FullyQualifiedName~Transcription_appends_to_the_current_draft_and_waits_for_review|FullyQualifiedName~.AgentDecisionPolicyDialogTests.|FullyQualifiedName~.AgentVoiceSettingsOwnershipTests.|FullyQualifiedName~.AgentDecisionPolicyRecoveryTests.|FullyQualifiedName~.BrowserAgentDecisionPolicyPendingTests.|FullyQualifiedName~.PromptGallery'
```

### pw12

```powershell
$run = 'pw12'
$project = 'tests/Playwright/CanDoItAll.Tests.Playwright/CanDoItAll.Tests.Playwright.csproj'
$filter = 'FullyQualifiedName~.ProcessVoiceBrowserTests.|FullyQualifiedName~.PromptFirewallApiWindowBrowserTests.|FullyQualifiedName~.PromptGalleryBrowserTests.Gallery_evaluates_a_local_batch_with_a_zero_budget|FullyQualifiedName~.PromptGalleryBrowserTests.Gallery_previews_runs_and_rescores_a_decision_against_a_loopback_provider|FullyQualifiedName~.PromptGalleryBrowserTests.Administrator_simulates_a_rule_before_activation_and_retires_it_with_a_reason|FullyQualifiedName~.PromptGalleryBrowserTests.Gallery_reviews_suite_changes_grades_a_batch_and_imports_an_export_as_a_new_draft'
```

### i7a

```powershell
$run = 'i7a'
$project = 'tests/Integration/CanDoItAll.Tests.Integration/CanDoItAll.Tests.Integration.csproj'
$filter = '(FullyQualifiedName~.PromptFirewallBaselineTests.|FullyQualifiedName~.AgentDecisionToolTests.|FullyQualifiedName~.SharedProviderNativeRelayCompositionTests.|FullyQualifiedName~.PromptPolicyEpochTests.|FullyQualifiedName~.PromptFirewallManagementTests.|FullyQualifiedName~.PromptDetectorEvidenceIntegrationTests.|FullyQualifiedName~.PromptFirewallIntegrationTests.|FullyQualifiedName~.PromptTestSuiteApiIntegrationTests.|FullyQualifiedName~.AgentVoiceApiIntegrationTests.|FullyQualifiedName~.PromptRemoteBatchApiIntegrationTests.|FullyQualifiedName~.PromptFirewallQualificationTests.|FullyQualifiedName~.DecisionApiIntegrationTests.|FullyQualifiedName~.LlmChatDecisionApiTests.|FullyQualifiedName~.PromptFirewallHttpTests.|FullyQualifiedName~.AgentEventsApiIntegrationTests.|FullyQualifiedName~.SharedProviderFirewallIntegrationTests.|FullyQualifiedName~.MafHostedToolJournalIntegrationTests.|FullyQualifiedName~.LlmChatPromptAdmissionPostgreSqlTests.|FullyQualifiedName~.LlmChatsApiPostgreSqlIntegrationTests.|FullyQualifiedName~.LlmChatReceiptMigrationAndTransferIntegrationTests.)'
```

### i7b

```powershell
$run = 'i7b'
$project = 'tests/Integration/CanDoItAll.Tests.Integration/CanDoItAll.Tests.Integration.csproj'
$filter = '(FullyQualifiedName~.SharedProviderStreamingIntegrationTests.|FullyQualifiedName~.SharedProviderRuntimeProjectionIntegrationTests.|FullyQualifiedName~.SharedProviderRuntimePathCharacterizationTests.|FullyQualifiedName~.SharedProviderPremergeRelayTests.|FullyQualifiedName~.ProviderHistoryRuntimeIntegrationTests.|FullyQualifiedName~.ProcessDecisionBudgetPersistenceTests.|FullyQualifiedName~.ProviderHistoryAuthorizationIntegrationTests.|FullyQualifiedName~.ProviderHistoryCaptureIntegrationTests.|FullyQualifiedName~.ProviderHistoryOwnerPersistenceTests.|FullyQualifiedName~.ProviderHistoryPersistenceIntegrationTests.|FullyQualifiedName~.ProviderHistoryQueryIntegrationTests.|FullyQualifiedName~.ProviderHistorySourceProjectionIntegrationTests.|FullyQualifiedName~.ProviderUsageWindowPostgreSqlTests.|FullyQualifiedName~.AgentApprovalCheckpointRecoveryTests.|FullyQualifiedName~.AgentPlanningStepAdmissionTests.|FullyQualifiedName~.AgentToolAdmissionJournalIntegrationTests.|FullyQualifiedName~.MafGenericToolAdmissionIntegrationTests.|FullyQualifiedName~.MafPlanningStepRuntimeTests.|FullyQualifiedName~.MafToolAdmissionNativeLoopIntegrationTests.|FullyQualifiedName~.ProcessExecutionAuthorityPersistenceTests.|FullyQualifiedName~.MafHrResultDisclosureIntegrationTests.|FullyQualifiedName~.MafImageGenerationResultDisclosureIntegrationTests.|FullyQualifiedName~.MafMemoryResultDisclosureIntegrationTests.|FullyQualifiedName~.MafStorageResultDisclosureIntegrationTests.|FullyQualifiedName~.MafWorkspaceToolResultDisclosureIntegrationTests.|FullyQualifiedName~.ProjectStructureResultDisclosureIntegrationTests.|FullyQualifiedName~.WorkflowFileProviderDisclosureIntegrationTests.|FullyQualifiedName~.WorkflowProviderDisclosurePersistenceTests.)'
```

### j1

```powershell
$run = 'j1'
$project = 'tests/Integration/CanDoItAll.Tests.Integration/CanDoItAll.Tests.Integration.csproj'
$filter = 'FullyQualifiedName~.PromptFirewallBaselineTests.|FullyQualifiedName~.PromptDetectorEvidenceIntegrationTests.|FullyQualifiedName~.PromptFirewallIntegrationTests.|FullyQualifiedName~.PromptPolicyEpochTests.|FullyQualifiedName~.PromptFirewallManagementTests.|FullyQualifiedName~.PromptFirewallQualificationTests.|FullyQualifiedName~.PromptDecisionReleaseTests.|FullyQualifiedName~.PromptFirewallHttpTests.|FullyQualifiedName~.DecisionApiIntegrationTests.|FullyQualifiedName~.SharedProviderFirewallIntegrationTests.'
```

### j2

```powershell
$run = 'j2'
$project = 'tests/Integration/CanDoItAll.Tests.Integration/CanDoItAll.Tests.Integration.csproj'
$filter = 'FullyQualifiedName~.LlmChatDecisionApiTests.|FullyQualifiedName~.LlmChatPromptAdmissionPostgreSqlTests.|FullyQualifiedName~.LlmChatReceiptMigrationAndTransferIntegrationTests.|FullyQualifiedName~.LlmChatsApiPostgreSqlIntegrationTests.|FullyQualifiedName~.TestApplicationPromptPolicyTests.|FullyQualifiedName~.SharedProviderNativeRelayCompositionTests.|FullyQualifiedName~.AgentDecisionToolTests.|FullyQualifiedName~.MafHostedToolJournalIntegrationTests.|FullyQualifiedName~.AgentEventsApiIntegrationTests.'
```

### j3

```powershell
$run = 'j3'
$project = 'tests/Integration/CanDoItAll.Tests.Integration/CanDoItAll.Tests.Integration.csproj'
$filter = 'FullyQualifiedName~.AgentVoiceApiIntegrationTests.|FullyQualifiedName~.PromptRemoteBatchApiIntegrationTests.|FullyQualifiedName~.PromptTestSuiteApiIntegrationTests.'
```

### j4

```powershell
$run = 'j4'
$project = 'tests/Integration/CanDoItAll.Tests.Integration/CanDoItAll.Tests.Integration.csproj'
$filter = 'FullyQualifiedName~.WorkflowFileProviderDisclosureIntegrationTests.|FullyQualifiedName~.ApiDocumentationCoverageTests.|FullyQualifiedName~.PluginCatalogIntegrationTests.Runtime_package_assembly_registers_executor_without_packaged_descriptor'
```

### j5

```powershell
$run = 'j5'
$project = 'tests/Integration/CanDoItAll.Tests.Integration/CanDoItAll.Tests.Integration.csproj'
$env:CANDOITALL_RUN_LIVE_PROVIDER_TESTS = '1'
$env:CANDOITALL_LIVE_OLLAMA_DECISION_MODEL = 'nemotron-3.5-decision:8b'
$filter = 'FullyQualifiedName~AgentDecisionToolLiveTests.Ollama_evaluates_agent_tool_predicates|FullyQualifiedName~LlmChatDecisionLiveTests.Ollama_predicate_turns|FullyQualifiedName~PromptTestSuiteApiIntegrationTests.Gallery_issues_a_suite_and_scores_Ollama_live|FullyQualifiedName~PromptFirewallHttpTests.Local_decision_firewall_checks_inbox_messages_at_the_authenticated_http_boundary|FullyQualifiedName~SharedProviderFirewallIntegrationTests.Ollama_on_the_publisher_inspects_an_imported_test_chat_and_stream_before_dispatch'
```

### j6

```powershell
$run = 'j6'
$project = 'tests/Integration/CanDoItAll.Tests.Integration/CanDoItAll.Tests.Integration.csproj'
$filter = 'FullyQualifiedName~.LlmChatApiValidationIntegrationTests.|FullyQualifiedName~.LlmChatApiPrivacyIntegrationTests.|FullyQualifiedName~.LlmChatApiMetadataIntegrationTests.|FullyQualifiedName~.LlmChatsDefinitionApiIntegrationTests.|FullyQualifiedName~.LlmChatsConversationApiIntegrationTests.|FullyQualifiedName~.LlmChatsSecurityApiIntegrationTests.|FullyQualifiedName~.LlmChatsTurnApiIntegrationTests.|FullyQualifiedName~.LlmChatsIdempotencyApiIntegrationTests.|FullyQualifiedName~.LlmChatsCancellationApiIntegrationTests.|FullyQualifiedName~.LlmChatOperationAuditApiIntegrationTests.|FullyQualifiedName~.LlmChatsRecoveryApiIntegrationTests.|FullyQualifiedName~.LlmChatScopeRetirementTests.|FullyQualifiedName~.LlmChatBoundedReadModelIntegrationTests.|FullyQualifiedName~.SimpleChatsOwnershipIntegrationTests.|FullyQualifiedName~.SimpleChatKnownCommitApiTests.|FullyQualifiedName~.RemoteSimpleChatIntegrationTests.'
```

### j7

```powershell
$run = 'j7'
$project = 'tests/Integration/CanDoItAll.Tests.Integration/CanDoItAll.Tests.Integration.csproj'
$filter = 'FullyQualifiedName~.SimpleChatsOwnershipIntegrationTests.|FullyQualifiedName~.MigrationBootstrapIntegrationTests.|FullyQualifiedName~.PromptsOwnerPersistenceTests.|FullyQualifiedName~.ProjectTaskPlanMigrationTests.|FullyQualifiedName~.MigrationAuthorityIntegrationTests.'
```

### j8

```powershell
$run = 'j8'
$project = 'tests/Integration/CanDoItAll.Tests.Integration/CanDoItAll.Tests.Integration.csproj'
$filter = 'FullyQualifiedName~.LlmChatApiValidationIntegrationTests.|FullyQualifiedName~.LlmChatApiPrivacyIntegrationTests.|FullyQualifiedName~.LlmChatApiMetadataIntegrationTests.|FullyQualifiedName~.LlmChatsDefinitionApiIntegrationTests.|FullyQualifiedName~.LlmChatsConversationApiIntegrationTests.|FullyQualifiedName~.LlmChatsSecurityApiIntegrationTests.|FullyQualifiedName~.LlmChatsTurnApiIntegrationTests.|FullyQualifiedName~.LlmChatsIdempotencyApiIntegrationTests.|FullyQualifiedName~.LlmChatsCancellationApiIntegrationTests.|FullyQualifiedName~.LlmChatOperationAuditApiIntegrationTests.|FullyQualifiedName~.LlmChatsRecoveryApiIntegrationTests.|FullyQualifiedName~.LlmChatScopeRetirementTests.|FullyQualifiedName~.LlmChatBoundedReadModelIntegrationTests.|FullyQualifiedName~.SimpleChatKnownCommitApiTests.|FullyQualifiedName~.RemoteSimpleChatIntegrationTests.'
```
