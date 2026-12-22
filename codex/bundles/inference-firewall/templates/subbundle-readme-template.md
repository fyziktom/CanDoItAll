# Vzor předání a důkazů pro další etapu

Vycházet ze struktury [SB01](../subbundles/01-baseline/README.md). Každý nový krok musí mít svůj cíl, vstupy, přesné zdroje, předpoklady, změny, dopady, testovací výběr a samostatné rozhodnutí o postupu. Udržovat sekce pro architekturu, hranice, závislosti, volbu řešení, testovatelnost a pravidla partial tříd. Níže je smlouva pro budoucí důkazy, žádné výsledky nejsou předvyplněné.

## Smlouva ověření

Před změnou založit pro příslušné číslo etapy `proof/SBxx/semantic-invariants.md`. Každý ověřovaný invariant opatřit poli `Invariant ID`, `Source raw note`, `Expected behavior`, `Disallowed shallow implementation`, `Failing-first test`, `Passing test`, `Changed source files`, `Production assertions`, `Red-team negative case` a `Downstream dependency check`. Použít minimálně jeden přímý a jeden negativní důkaz. U charakterizace SB01 doložit, že porušený kontrolní případ skutečně neprojde.

## Manifest po provedení

- Do `proof/SBxx/manifest.md` uvést odpovědnou revizi, přesné cesty `repo://` a `bundle://`, SHA256 vstupů před i po změně, použité filtry, přepisy s `Command`, `ExitCode`, časem a skutečnými výsledky včetně identifikátorů invariantů a názvů testů.
- Zapsat vazbu tvrzení → produkční soubor a symbol → místo odstraněné logiky → spotřebitel → pozitivní i negativní test → výsledek. U uložených a přenášených artefaktů doložit tvůrce, čtenáře, životnost, obnovu a chybný vstup. Prověřit nepoužité, prázdné a pouze testovací implementace.
- V závěrečné zprávě pro každé SB uvést pole `Raw note owned`, `Shipped behavior`, `Source proof`, `Test proof`, `Shallow-pass trap`, `Adversarial negative proof`, `Semantic positive proof` a `Anti-stub audit`. Dodržet aktuální formát validátoru v režimu dokončení.
- Přiložit ověření následníků, způsob úklidu prostředků a nezávislé rozhodnutí. Uložit trvalé anonymizované podklady bez tokenů, textů, audia a soukromých údajů.
