# SB10 · Ověřované chování

- Invariant ID: A06, T12
- Source raw note: N02, N05 v [matici zadání](../../traceability/01-requirement-traceability.md)
- Expected behavior: Ztracené potvrzení vzdálené úlohy není důvod pro nový placený pokus ani vrácení rezervace.
- Disallowed shallow implementation: Ověřit pouze lokální řádek po výjimce bez kontroly skutečného uploadu a odeslání.
- Failing-first test: `Unknown_submission_is_not_replayed_or_refunded_by_advance_or_cancel` je cílený negativní případ. Původní neúspěšné běhy jsou odlišené v [záznamu ověření](../../reviews/01-execution-report.md).
- Passing test: `Export_checks_each_operation_once_and_never_submits_with_a_stale_revision`. Skutečný stav jednotlivých běhů uvádí [protokol](../runs.md).
- Changed source files: [PromptRemoteExecution.cs](../../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptRemoteExecution.cs)
- Production assertions: [PromptRemoteBatchApiIntegrationTests.cs](../../../../../tests/Integration/CanDoItAll.Tests.Integration/PromptRemoteBatchApiIntegrationTests.cs) a průřezový výběr v [plánu](../../architecture/04-csharp-testability-plan.md).
- Red-team negative case: Ověřit pouze lokální řádek po výjimce bez kontroly skutečného uploadu a odeslání. Očekávaný pozorovatelný stav uvádí test `Unknown_submission_is_not_replayed_or_refunded_by_advance_or_cancel`.
- Downstream dependency check: Před podepsáním exportu znovu ověřit identitu, vlastníka a výslednou množinu položek.
