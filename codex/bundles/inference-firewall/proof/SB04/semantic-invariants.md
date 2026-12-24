# SB04 · Ověřované chování

- Invariant ID: L02, T01
- Source raw note: N02, N04 v [matici zadání](../../traceability/01-requirement-traceability.md)
- Expected behavior: Limit prostředku platí pro všechny aliasy, uvolnění vrací místo právě jednou.
- Disallowed shallow implementation: Vynásobit počet přenosů šířkou dávky nebo odečíst odmítnutí z počtu příchodů.
- Failing-first test: `L02_four_full_endpoints_refuse_a_fifth_until_a_slot_is_released` je cílený negativní případ. Původní neúspěšné běhy jsou odlišené v [záznamu ověření](../../reviews/01-execution-report.md).
- Passing test: `L02_measured_arrivals_include_every_rejection_and_drain_before_reuse`. Skutečný stav jednotlivých běhů uvádí [protokol](../runs.md).
- Changed source files: [ProviderDispatchLaneGate.cs](../../../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderDispatchLaneGate.cs)
- Production assertions: [ProviderDispatchLaneGateTests.cs](../../../../../tests/Unit/CanDoItAll.Tests.Unit/AgentFramework/Providers/ProviderDispatchLaneGateTests.cs) a průřezový výběr v [plánu](../../architecture/04-csharp-testability-plan.md).
- Red-team negative case: Vynásobit počet přenosů šířkou dávky nebo odečíst odmítnutí z počtu příchodů. Očekávaný pozorovatelný stav uvádí test `L02_four_full_endpoints_refuse_a_fifth_until_a_slot_is_released`.
- Downstream dependency check: Při výměně profilu kontrolovat společný strop a odděleně měřit čekání na jiný proces. Použité stropy platí pro jedinou bránu.
