# Zadání pro implementujícího

Doplň původní výběr o [dotčené vlastníky](../architecture/06-regression-impact.md). Připrav přímý test a měření podle [M01–M08](../architecture/05-isolation-and-measurement.md). Po každé změně pořadí předání nebo zpracování odpovědi zkontroluj původce, příjemce, historii a cenu včetně odpojení. Bez potvrzeného záznamu o uvolnění neoznačuj výsledek za doručený.

Použít až po pokynu k implementaci. V [plánu](../plan/01-phase-plan.md) vyber první výslovně zadanou nezablokovanou etapu. Porovnej výchozí kód s revizí review a otevři [zprávu](../reviews/01-execution-report.md). Uveď dotčený invariant, konkrétní uživatelský důsledek a vlastníka opravy. Při neplatném předpokladu obnov návaznosti ještě před změnou.

1. Přečti zadání etapy, [kontrolní body](../plan/architecture-checkpoints.md), zdrojové odkazy a příslušné kapitoly návrhu. Připrav negativní test reprodukující závadu a pozorování na fyzickém předání. Ulož původní výsledek.
2. Uprav nejmenší odpovědnou část. Převzatou logiku odstraň. Nezaváděj paralelní autoritu, přepínač vypínající kontrolu v produkci, další frontu ani novou část partial jako cílové řešení.
3. Ověř opravu přímo, v reálné kompozici a na dotčených spotřebitelích. Dodrž [výběr testů](../architecture/04-csharp-testability-plan.md), přepočítej očekávání a zaznamenej výsledky. Nepoužívej běžící uživatelskou instanci ani placený provoz pro syntetické pokusy.
4. Dolož [důkazy](../templates/subbundle-readme-template.md), úklid a rozhodnutí o následnících. Před postupem ověř nezávislou kontrolu. Bez rozhodnutí o nasazení žádný rollout ani publikace pravidel.
