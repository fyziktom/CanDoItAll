# Kontrola připravenosti návrhu

**Výsledek pro plánování.** Je možné zahájit P0 a přípravu osobní a sdílené testovací konfigurace. Zprovoznění každé schopnosti má vlastní podmínky vydání. Dosavadní měření na této větvi charakterizuje stávající implementaci.

Následná implementace na `d6cefda05` ověřila osobní a sdílený host, projektové role, oddělené projekce a správní příjem návrhů. Podmínka P5 o jediném živém vlastníkovi projektu zůstává otevřená. Rozsah všech dílčích dodávek včetně výsledků, podporovaných vazeb a omezení je v [záznamu implementace](../10-implementace-a-overeni.md).

| Požadavek | Odpovědný vlastník a rozhodnutí | Rozhodující zkouška |
| --- | --- | --- |
| Osobní instalace bez uživatelů a s volitelným API | Composition vybere důvěryhodnou osobní cestu, Projects zachová dotaz bez členství. | P0/P1, nulové dodatečné čtení registru, profily neotevřou cizí data. |
| Firemní IDM, práva v Blazoru a spolupráce | Web ověří identitu, ControlPlane spravuje vazbu na účet, Projects členství. | P1–P3, SSR, přímý odkaz, dva souběžní editoři, odebrání přístupu. |
| Vazby přes CRM, Files, workflow a proces | Datový modul určí rozsah projekce a přípustný účinek. Projects určí přístup k hraně. | P3/P7, všech 16 variant zobrazení, chráněný download a samostatné spuštění. |
| Přesun existujícího projektu na server | Zdroj ručí za oprávněný výdej a zmrazení, cíl za jediné atomické převzetí. | P4/P5, jiný schvalovatel, skutečné restarty a jediný aktivní cílový projekt pro původ. |
| Přehled souborů, rizik a duplicit | Správní host zobrazí úplný manifest a cílová rozhodnutí. Adaptéry vlastní význam shody. | P4/P7, shodné e-maily u jiné firmy, jiný hash téže šablony, nevyřešená kontrola souboru. |
| Lokálně připravené workflow pro firmu | Příjem vytvoří soukromý koncept vázaný na přesnou verzi. | P6, lokální autor smí psát dál, publikace i spuštění vyžadují vlastní právo. |
| Udržitelný vývoj s více instancemi | Jednou sestavený obraz, dvě izolované identity a data, společná řízená testovací sestava. | P8, skutečný stav po restartu, naměřené využití prostoru a ověřený úklid fixture. |

Kontrola respektuje existující dokumentový bundle. Jeho dřívější analýzy mají jmenné odkazy a žádná etapa ještě neprovedla produktový zásah. Proto se připravenost posuzuje přes [plán se závislostmi](../plan/architecture-checkpoints.md), [vlastníky](../architecture/00-csharp-current-state-inventory.md) a [ověřitelné výsledky](../architecture/04-csharp-testability-plan.md). Při realizaci přibude důkaz pro konkrétní SHA každé etapy. Před pilotem dosadit vlastníka obnovy, skutečnou retenci karantény, zákaznickou lhůtu pro IDM a schválené publikum CRM. Do té doby zůstává širší zobrazování a automatické založení identity vypnuté.

## Kapacita vývojového stroje po úklidu 8. prosince 2026

| Měření | Před | Po | Co se změnilo |
| --- | ---: | ---: | --- |
| Volno na svazku C: podle Windows | 27,47 GiB | 52,11 GiB | Naměřený přírůstek 24,64 GiB. |
| Build cache v Docker Desktop | 53,74 GB | 41,55 GB | Odebrány čtyři konkrétní vrstvy restore/publish webu a šest uvolněných záznamů staré CI sestavy. Docker používá desetinné GB. |
| Lokální obrazy Dockeru | 59 | 57 | Oba odstraněné obrazy patřily ukončené říjnové CI sestavě Shared Providers. Jejich revize je v Gitu a žádný kontejner je nepoužíval. |
| Obsah adresáře `.artifacts`, logická délka souborů | 45,84 GiB | 44,91 GiB | Odstraněna rozbalená kopie instalačních binárek PostgreSQL. ZIP pro budoucí sestavení zůstal dostupný. |
| Obsah adresáře `artifacts`, logická délka souborů | 6,99 GiB | 0,15 GiB | Odstraněn obsah pěti pracovních adresářů `package` a 15 binárních distribucí interních kandidátů. Kontrolní součty, metadata vydání a existující validační zprávy jsou zachované. |

Dalších 2 089 historických výsledků testů a 404 starších snímků CodeAnalytics bylo zkomprimováno přímo na NTFS. V součtu zabírají přibližně o 16,98 GiB méně. U všech 2 493 souborů souhlasil SHA-256 před kompresí a po ní. Logická délka souborů v tabulce tuto úsporu nezachycuje. Úbytek cache uvnitř Docker Desktop se k volnému místu naměřenému ve Windows nepřičítá.

Před úklidem i po něm měl Docker stejných 34 kontejnerů, z nich šest běželo, 60 svazků a 22 sítí. Dvě existující ruční instance hlásily zdravý stav a sdílely stejný obraz o velikosti 1,39 GB. To dokládá možnost opětovného využití vrstev při plánování. Pro novou sestavu teprve změřit špičku při sestavení, růst databází, příloh a karantény. Instalace MCP, vydané beta soubory a podklady používané ručními instancemi byly při úklidu zachovány.
