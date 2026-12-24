# SB03 · Ověřované chování

- Invariant ID: S01, S04
- Source raw note: N01, N04 v [matici zadání](../../traceability/01-requirement-traceability.md)
- Expected behavior: Aktivní stará generace doběhne, nové požadavky už na ni nesmějí vstoupit. Změna cíle neudělí oprávnění jinému modelu.
- Disallowed shallow implementation: Převzít profil z přechodné projekce relay nebo proměnit prázdný seznam cílů v právo k chatu.
- Failing-first test: `Stale_profile_is_rejected_before_lookup_and_again_after_waiting_for_a_lane` je cílený negativní případ. Původní neúspěšné běhy jsou odlišené v [záznamu ověření](../../reviews/01-execution-report.md).
- Passing test: `Replacing_configuration_allows_an_active_call_to_finish_without_admitting_more_work_to_its_generation`. Skutečný stav jednotlivých běhů uvádí [protokol](../runs.md).
- Changed source files: [ProviderRuntimePool.cs](../../../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderRuntimePool.cs)
- Production assertions: [ProviderRuntimeProfileLifetimeTests.cs](../../../../../tests/Unit/CanDoItAll.Tests.Unit/AgentFramework/Providers/ProviderRuntimeProfileLifetimeTests.cs) a průřezový výběr v [plánu](../../architecture/04-csharp-testability-plan.md).
- Red-team negative case: Převzít profil z přechodné projekce relay nebo proměnit prázdný seznam cílů v právo k chatu. Očekávaný pozorovatelný stav uvádí test `Stale_profile_is_rejected_before_lookup_and_again_after_waiting_for_a_lane`.
- Downstream dependency check: Správce poskytovatelů, lokální chat a služba relay musejí zachovat stejné omezení po druhém uložení.
