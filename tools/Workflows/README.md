# Ukázkové workflow s rozhodovacím modelem

`CreateDecisionExamples.cs` vytvoří na zvolené místní instanci koncept workflow a jeho
opakovaně použitelnou LLM komponentu. Uložením se model nespouští. Ukázky pouze třídí
zprávy. Nevracejí peníze, nezakládají schůzky ani nepředávají zprávy operátorovi.

## Výběr profilu a modelu

Z kořene repozitáře se sadou .NET 11 SDK vypište dostupné cíle. Příklady používají port 5032.
Na instanci se zapnutým ověřováním předejte přístupový token přes proměnnou prostředí
`CANDOITALL_EXAMPLE_TOKEN`. Pro výpis potřebujete `api.workflows.read`, pro vytvoření
navíc `api.workflows.write`.

```text
dotnet run --file tools/Workflows/CreateDecisionExamples.cs -- http://localhost:5032
```

Každý řádek obsahuje název profilu, GUID, model a protokol. Prázdný výpis znamená,
že žádný povolený profil nenabízí rozhodovací model. Ověřte nastavení modelů v aplikaci.
Nástroj přijímá jen místní adresu HTTP nebo HTTPS bez cesty a odmítá přesměrování.

## Vytvoření konceptů

Pro každou ukázku vyberte GUID a přesný název modelu ze stejného řádku výpisu.
Pro porovnání můžete například použít Ollamu pro `refund` a OpenAI pro `meeting`.

```text
dotnet run --file tools/Workflows/CreateDecisionExamples.cs -- http://localhost:5032 refund "<GUID profilu>" "<model>"
dotnet run --file tools/Workflows/CreateDecisionExamples.cs -- http://localhost:5032 meeting "<GUID profilu>" "<model>"
```

Každá ukázka má stálé ID. Opakované spuštění se stejným cílem vypíše odkaz a zachová
uložené úpravy. Při kolizi klíče nebo změně cíle nástroj skončí chybou. Pokud se podařilo
uložit jen komponentu, po odstranění příčiny spusťte stejný příkaz znovu. Nástroj před
jejím použitím zkontroluje profil, model, protokol a otázku.

## Ověření rozhodnutí

Otevřete vypsaný odkaz a na kartě **History** vložte do **Input JSON** jeden řádek
z tabulky. Volba **Run test** pošle text vybranému modelu a může být zpoplatněna.
Používejte syntetické zprávy. Stejný vstup můžete zadat v editoru přes **Run preview**.

| Ukázka | Vstup | Očekávaná větev |
| --- | --- | --- |
| `refund` | `{"message":"Prosím o vrácení celé částky za tuto objednávku."}` | `yes` – Žádost o refundaci |
| `refund` | `{"message":"Kdy mi dorazí objednávka?"}` | `no` – Jiný požadavek |
| `meeting` | `{"message":"Domluvte mi prosím na pátek schůzku s účetní."}` | `yes` – Návrh nové schůzky |
| `meeting` | `{"message":"Pošlete mi zápis ze včerejší schůzky."}` | `no` – Bez nové schůzky |

V historii otevřete příslušný běh a zkontrolujte dokončení kroků `start` → `judge` →
očekávaná větev → `end`. Výsledek **Succeeded** dokládá dokončení běhu. Správnost
rozhodnutí ověříte podle skutečně provedené větve.

Model čte řetězec z `$.message`. Uzel `judge` vybere podle `$.outcome` větev `yes`
při pravděpodobnosti alespoň 0,75 a `no` při pravděpodobnosti nejvýše 0,25.
Mezilehlé hodnoty vedou přes `uncertain` do kroku **K ručnímu posouzení**.
