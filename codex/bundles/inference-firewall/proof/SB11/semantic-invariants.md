# SB11 · Ověřované chování

- Invariant ID: L01, L02, L09, Q05, A07
- Source raw note: N04, N06 v [matici zadání](../../traceability/01-requirement-traceability.md)
- Expected behavior: Oddělit přípustnost výsledků, počty skutečných přenosů, dostupnost služby a započtené částky.
- Disallowed shallow implementation: Považovat nulový počet chyb na několika podobných vstupech za způsobilost modelu.
- Failing-first test: `Wilson_upper_bound_requires_independent_families_even_with_zero_observed_errors` je cílený negativní případ. Původní neúspěšné běhy jsou odlišené v [záznamu ověření](../../reviews/01-execution-report.md).
- Passing test: `Reference_matrix_counts_unique_submissions_despite_two_rules_and_separates_technical_denials`. Skutečný stav jednotlivých běhů uvádí [protokol](../runs.md).
- Changed source files: [PromptEffectAudit.cs](../../../../../src/Modules/CanDoItAll.Modules.Prompts/Persistence/PromptEffectAudit.cs)
- Production assertions: [PromptFirewallQualificationTests.cs](../../../../../tests/Integration/CanDoItAll.Tests.Integration/PromptFirewallQualificationTests.cs) a průřezový výběr v [plánu](../../architecture/04-csharp-testability-plan.md).
- Red-team negative case: Považovat nulový počet chyb na několika podobných vstupech za způsobilost modelu. Očekávaný pozorovatelný stav uvádí test `Wilson_upper_bound_requires_independent_families_even_with_zero_observed_errors`.
- Downstream dependency check: Výběr vstupů a kritéria platí pouze pro uvedenou verzi a rozhraní. Výsledky průběžného zatížení vyžadují samostatnou kvalifikaci.
