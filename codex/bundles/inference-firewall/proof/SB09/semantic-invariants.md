# SB09 · Ověřované chování

- Invariant ID: V01–V06
- Source raw note: N01, N04 v [matici zadání](../../traceability/01-requirement-traceability.md)
- Expected behavior: Rozpočet audio obsahu platí před nákladným zpracováním. Pozdní odpověď se po zavření nepřenese do jiného konceptu.
- Disallowed shallow implementation: Ověřit jen běžný přepis a nezkoušet zamítnutý mikrofon, ztrátu oprávnění nebo více částí.
- Failing-first test: `Transcription_rejects_invalid_or_ambiguous_forms_before_dispatch` je cílený negativní případ. Původní neúspěšné běhy jsou odlišené v [záznamu ověření](../../reviews/01-execution-report.md).
- Passing test: `Native_manager_voice_handles_denial_and_retires_late_media_for_same_agent_reopening`. Skutečný stav jednotlivých běhů uvádí [protokol](../runs.md).
- Changed source files: [AgentVoiceInputCapacity.cs](../../../../../src/MAF/Common/CanDoItAll.AgentFramework.Voice/AgentVoiceInputCapacity.cs)
- Production assertions: [AgentVoiceApiIntegrationTests.cs](../../../../../tests/Integration/CanDoItAll.Tests.Integration/AgentVoiceApiIntegrationTests.cs) a průřezový výběr v [plánu](../../architecture/04-csharp-testability-plan.md).
- Red-team negative case: Ověřit jen běžný přepis a nezkoušet zamítnutý mikrofon, ztrátu oprávnění nebo více částí. Očekávaný pozorovatelný stav uvádí test `Transcription_rejects_invalid_or_ambiguous_forms_before_dispatch`.
- Downstream dependency check: Workbench kontroluje finální název a poznámky, hlasový host předává přepis uživateli ke kontrole.
