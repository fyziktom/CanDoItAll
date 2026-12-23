# SB07 · Ověřované chování

- Invariant ID: Q01–Q04
- Source raw note: N01, N06 v [matici zadání](../../traceability/01-requirement-traceability.md)
- Expected behavior: Lokální index může zpracovat současné kompatibilní vektory jedním průchodem. Odebrání jediného vstupu zbývající výsledky nezmění.
- Disallowed shallow implementation: Zaměnit chybějící vlastnosti za nulové riziko nebo spojit nekompatibilní rozsahy.
- Failing-first test: `Live_similarity_separates_scopes_revisions_priorities_and_untrusted_channels` je cílený negativní případ. Původní neúspěšné běhy jsou odlišené v [záznamu ověření](../../reviews/01-execution-report.md).
- Passing test: `Live_similarity_scans_once_for_waiting_compatible_rows_and_keeps_each_result_independent`. Skutečný stav jednotlivých běhů uvádí [protokol](../runs.md).
- Changed source files: [PromptSimilarityQueue.cs](../../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptSimilarityQueue.cs)
- Production assertions: [PromptDetectorEvidenceTests.cs](../../../../../tests/Unit/CanDoItAll.Tests.Unit/Prompts/PromptDetectorEvidenceTests.cs) a průřezový výběr v [plánu](../../architecture/04-csharp-testability-plan.md).
- Red-team negative case: Zaměnit chybějící vlastnosti za nulové riziko nebo spojit nekompatibilní rozsahy. Očekávaný pozorovatelný stav uvádí test `Live_similarity_separates_scopes_revisions_priorities_and_untrusted_channels`.
- Downstream dependency check: U Galerie porovnat pořadí, prahy a význam výsledku s živou i simulační cestou. Tato invarianta neposuzuje přesnost detektoru na zákaznických datech.
