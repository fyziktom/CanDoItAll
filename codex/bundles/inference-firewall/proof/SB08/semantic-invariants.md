# SB08 · Ověřované chování

- Invariant ID: T03–T05, P04
- Source raw note: N01, N03 v [matici zadání](../../traceability/01-requirement-traceability.md)
- Expected behavior: Dvě služby nad jednou databází připustí jednu placenou kontrolu stejného příkazu. Změna obsahu nebo identity není stejné opakování.
- Disallowed shallow implementation: Založit nový tah po ztrátě potvrzení nebo poškozený otisk automaticky opravit přepočtem.
- Failing-first test: `LlmChatPromptAdmissionPostgreSqlTests` je cílený negativní případ. Původní neúspěšné běhy jsou odlišené v [záznamu ověření](../../reviews/01-execution-report.md).
- Passing test: `LlmChatPromptAdmissionTests`. Skutečný stav jednotlivých běhů uvádí [protokol](../runs.md).
- Changed source files: [LlmChatOperationAdmissionService.cs](../../../../../src/MAF/SimpleChats/CanDoItAll.AgentFramework.Llm.SimpleChats.Application/Application/LlmChatOperationAdmissionService.cs)
- Production assertions: [LlmChatPromptAdmissionPostgreSqlTests.cs](../../../../../tests/Integration/CanDoItAll.Tests.Integration/LlmChatPromptAdmissionPostgreSqlTests.cs) a průřezový výběr v [plánu](../../architecture/04-csharp-testability-plan.md).
- Red-team negative case: Založit nový tah po ztrátě potvrzení nebo poškozený otisk automaticky opravit přepočtem. Očekávaný pozorovatelný stav uvádí test `LlmChatPromptAdmissionPostgreSqlTests`.
- Downstream dependency check: Při přenosu databáze se nároky uchovávají. Neznámý výsledek vyžaduje ověření stavu.
