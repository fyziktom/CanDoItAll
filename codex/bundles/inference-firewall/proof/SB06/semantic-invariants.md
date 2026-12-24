# SB06 · Ověřované chování

- Invariant ID: P01–P04
- Source raw note: N03, N05 v [matici zadání](../../traceability/01-requirement-traceability.md)
- Expected behavior: Publikace čeká na potvrzenou změnu epochy. Vypršení pronájmu samo nestačí k vyřazení procesu.
- Disallowed shallow implementation: Vyřešit výpadek vypnutím ochrany nebo považovat neznámou revizi za nulu.
- Failing-first test: `Persisted_revision_zero_is_corrupt_and_cannot_authorize_as_an_empty_table` je cílený negativní případ. Původní neúspěšné běhy jsou odlišené v [záznamu ověření](../../reviews/01-execution-report.md).
- Passing test: `PostgreSql_waits_for_another_host_and_rejects_stale_authorization_even_after_reopening`. Skutečný stav jednotlivých běhů uvádí [protokol](../runs.md).
- Changed source files: [PromptPolicyCoordinator.cs](../../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptPolicyCoordinator.cs)
- Production assertions: [PromptPolicyEpochTests.cs](../../../../../tests/Integration/CanDoItAll.Tests.Integration/PromptPolicyEpochTests.cs) a průřezový výběr v [plánu](../../architecture/04-csharp-testability-plan.md).
- Red-team negative case: Vyřešit výpadek vypnutím ochrany nebo považovat neznámou revizi za nulu. Očekávaný pozorovatelný stav uvádí test `Persisted_revision_zero_is_corrupt_and_cannot_authorize_as_an_empty_table`.
- Downstream dependency check: U obnovené databáze ověřit přesnou identitu a izolaci všech starých procesů před aktivací nových pravidel.
