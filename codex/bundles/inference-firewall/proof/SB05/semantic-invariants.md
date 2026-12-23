# SB05 · Ověřované chování

- Invariant ID: T01, A03
- Source raw note: N02, N04 v [matici zadání](../../traceability/01-requirement-traceability.md)
- Expected behavior: Povolené kompatibilní A a C mohou jít společně i při nehotovém B. Cizí identita zneplatní odpověď před vydáním.
- Disallowed shallow implementation: Počítat tři jednotlivá volání jako jeden vícevstupový přenos.
- Failing-first test: `Unrequested_result_is_rejected_before_any_consumer_can_receive_a_response` je cílený negativní případ. Původní neúspěšné běhy jsou odlišené v [záznamu ověření](../../reviews/01-execution-report.md).
- Passing test: `ReadyItemsReachOnePhysicalBatchBeforeSlowInspection`. Skutečný stav jednotlivých běhů uvádí [protokol](../runs.md).
- Changed source files: [ProviderLocalBatchDispatcher.cs](../../../../../src/MAF/Common/CanDoItAll.AgentFramework.ProviderPipelines/ProviderLocalBatchDispatcher.cs)
- Production assertions: [InferenceTransferTraceTests.cs](../../../../../tests/Unit/CanDoItAll.Tests.Unit/AgentFramework/Providers/Pipelines/InferenceTransferTraceTests.cs) a průřezový výběr v [plánu](../../architecture/04-csharp-testability-plan.md).
- Red-team negative case: Počítat tři jednotlivá volání jako jeden vícevstupový přenos. Očekávaný pozorovatelný stav uvádí test `Unrequested_result_is_rejected_before_any_consumer_can_receive_a_response`.
- Downstream dependency check: Samostatná obnova offline úloh nesmí zopakovat výpočet při selhání zápisu historie. Trvalost přes pád procesu závisí na úložišti.
