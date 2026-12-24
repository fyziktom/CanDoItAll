# SB12 · Ověřované chování

- Invariant ID: P05, P06, S07, S10
- Source raw note: N05, N06 v [matici zadání](../../traceability/01-requirement-traceability.md)
- Expected behavior: Přijetí staré revize zachová její význam. Obnova ze zálohy probíhá bez současného přístupu původního hosta.
- Disallowed shallow implementation: Vyvozovat z průchodu prázdné databáze bezpečný návrat binárky nebo úplnost řešení rozpracovaných případů.
- Failing-first test: `Restart_needs_proven_isolation_of_the_exact_expired_lease_and_permanently_fences_its_host_id` je cílený negativní případ. Původní neúspěšné běhy jsou odlišené v [záznamu ověření](../../reviews/01-execution-report.md).
- Passing test: `Concurrent_publishers_commit_once_and_replay_recovers_that_revision_after_a_later_change`. Skutečný stav jednotlivých běhů uvádí [protokol](../runs.md).
- Changed source files: [20261222225803_AddPromptPolicyEpochs.cs](../../../../../src/Foundation/CanDoItAll.Migrations.PostgreSql/Migrations/20261222225803_AddPromptPolicyEpochs.cs)
- Production assertions: [PromptPolicyEpochTests.cs](../../../../../tests/Integration/CanDoItAll.Tests.Integration/PromptPolicyEpochTests.cs) a průřezový výběr v [plánu](../../architecture/04-csharp-testability-plan.md).
- Red-team negative case: Vyvozovat z průchodu prázdné databáze bezpečný návrat binárky nebo úplnost řešení rozpracovaných případů. Očekávaný pozorovatelný stav uvádí test `Restart_needs_proven_isolation_of_the_exact_expired_lease_and_permanently_fences_its_host_id`.
- Downstream dependency check: Před nasazením musí provozovatel uzavřít podmínky izolace a položit proti sobě nároky, historii a audit účinků.
