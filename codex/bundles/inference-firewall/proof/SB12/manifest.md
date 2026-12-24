# SB12 · P05, P06, S07, S10

Výchozí revize `12d786fc4a2f9660f836183db6073219dbc2f18d`. Kandidát je určen obsahem [vstupů](../inputs.tsv) z indexu Git. Přesné filtry, časy a kódy běhů jsou v [protokolu](../runs.md). Jednotlivé případy jsou v [přehledu testů](../tests.tsv).

## Rozsah

- Zadání N05, N06 · [podmínky ověření](semantic-invariants.md)
- `AddPromptPolicyEpochs` · Nová verze naváže na uloženou revizi, změny jsou aditivní. Starší nároky nezískávají falešná oprávnění.
- Odstraněné nebo kontrolované chování — Předpoklad prázdné DB a přejímka na základě pouhého kompilování.
- Následné dopady — Provozní obnova, import a zablokování neznámé verze
- Pozitivní kontrola `Concurrent_publishers_commit_once_and_replay_recovers_that_revision_after_a_later_change`
- Negativní kontrola `Restart_needs_proven_isolation_of_the_exact_expired_lease_and_permanently_fences_its_host_id`
- Související běhy j1, j2, j4, j7, EF

## SHA256

V každé dvojici je první původní obsah a druhý kandidát. Pomlčka znamená, že soubor v revizi neexistoval.

- `repo://src/Foundation/CanDoItAll.Migrations.PostgreSql/Migrations/20261222225803_AddPromptPolicyEpochs.cs`
  - `-`
  - `3fbf5864e61adf4d39cbea18b811ac0f415a0a8ba08bb5653e2e7759741f74f4`
- `repo://tests/Integration/CanDoItAll.Tests.Integration/PromptPolicyEpochTests.cs`
  - `-`
  - `bbbc2fdb5feb82fb9c1d1bd6f367f668eee5c57aa6bab3f72c5983a3248bc1f8`
- `bundle://proof/SB12/semantic-invariants.md` · `8166eb04071ccbbd47d5a74cf14c05cb1e5c9edfb452ba5b7baa3cea395273d7`
- `bundle://proof/inputs.tsv` · `2f6713224bcd4fc28ae725951b21a2ec4a90ad760f4a391ebdd19c3ca1789726`
- `bundle://proof/runs.md` · `4d98dc46d95ae6ab55d97c4538394ab1c5d24301e4332cb31b422003926d0caa`
- `bundle://proof/tests.tsv` · `588d674ed40578e6cd90c9267db120b8f1f8e52a138d6e46d67a1ba89a0b0e55`

Závěr a hranice přenositelnosti výsledku uvádí [zpráva o provedení](../../reviews/01-execution-report.md).
