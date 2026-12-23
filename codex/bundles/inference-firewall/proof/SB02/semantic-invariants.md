# SB02 · Ověřované chování

- Invariant ID: D01–D08
- Source raw note: N01, N05 v [matici zadání](../../traceability/01-requirement-traceability.md)
- Expected behavior: Doručení po zrušení původního pokusu nikdy neukončí novou práci se stejnou korelací.
- Disallowed shallow implementation: Pouhá kontrola tokenu bez držení místa po předání těla klientovi.
- Failing-first test: `Reusing_correlation_after_cancellation_keeps_each_result_with_its_attempt` je cílený negativní případ. Původní neúspěšné běhy jsou odlišené v [záznamu ověření](../../reviews/01-execution-report.md).
- Passing test: `Delivered_relay_body_owns_the_lane_until_disposed`. Skutečný stav jednotlivých běhů uvádí [protokol](../runs.md).
- Changed source files: [ProviderRuntimeContracts.cs](../../../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderRuntimeContracts.cs)
- Production assertions: [ProviderRuntimeAttemptLifetimeTests.cs](../../../../../tests/Unit/CanDoItAll.Tests.Unit/AgentFramework/Providers/ProviderRuntimeAttemptLifetimeTests.cs) a průřezový výběr v [plánu](../../architecture/04-csharp-testability-plan.md).
- Red-team negative case: Pouhá kontrola tokenu bez držení místa po předání těla klientovi. Očekávaný pozorovatelný stav uvádí test `Reusing_correlation_after_cancellation_keeps_each_result_with_its_attempt`.
- Downstream dependency check: Proxy i proud po zrušení dokončí úklid přes vlastníka. Náklady se odvozují od přenosu, nikoli od počtu čtenářů.
