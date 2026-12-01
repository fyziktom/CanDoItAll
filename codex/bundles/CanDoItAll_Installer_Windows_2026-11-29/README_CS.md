# CanDoItAll: podklady pro Windows instalátor

**Balík pro Codex GPT-6.2 Astra s maximální úrovní reasoning.**
Připraveno 29. 11. 2026. Cílový repozitář: fyziktom/CanDoItAll. Cílová větev: **installer**.

Balík obsahuje návrh, aktuální zdrojový audit, integrační mapu a implementační zadání. Neobsahuje hotový instalátor ani tvrzení, že popsaná implementace prošla runtime testy.

## Jak jej použít

1. Otevři v Codexu checkout CanDoItAll s větví installer a zpřístupni celý rozbalený adresář.
2. Vyber GPT-6.2 Astra a maximální úroveň reasoning.
3. Jako zadání vlož celý obsah [PROMPT_FOR_CODEX.md](PROMPT_FOR_CODEX.md).
4. Codex začne v [START_HERE.md](START_HERE.md), ověří aktuální repozitář a pokračuje samostatně přes implementaci až k instalačnímu kandidátu a závěrečné GitHub CI.

Není potřeba přikládat historický shared bundle ani vytvářet nové schvalované podbalíky. České dokumenty slouží pro rychlé zadání a přehled; hlavní technické podklady jsou anglicky a zachovávají skutečné názvy tříd a kontraktů. Komentáře ve zdrojových kódech mají být anglicky.

## Doporučené řešení

Navrhuji **vlastní MAUI Blazor Hybrid wizard**, který používá samostatnou Razor knihovnu. Samotnou instalaci a údržbu provádí nezávislý lifecycle proces s CLI pro diagnostiku a obnovu.

MAUI dobře odpovídá současnému pořadí priorit: Windows teď, macOS později. Linuxová grafická aplikace není podmínkou. Výhodou je možnost použít C#/Razor pro wizard a zachovat oddělené nativní hosty. MAUI ale samo neřeší migraci PostgreSQL, konzistenci záloh ani fallback; to je vlastní aplikační logika.

Hlavní CanDoItAll zůstává současnou webovou aplikací otevíranou v prohlížeči. Instalační WebView obsahuje důvěryhodné přibalené UI, ne celou běžící aplikaci. Obnova musí zůstat dostupná i bez funkčního MAUI, WebView2 nebo hlavní DB.

Pro instalaci a aktualizaci binárek wizardu je navržen **Velopack**. Ten má jinou odpovědnost než naše správa aplikace a dat. Dlouhé migrace nesmějí běžet v jeho instalačních callbackách a jeden adresář nesmějí současně spravovat dva updatery.

Podrobnosti a primární zdroje: [Windows distribuce](architecture/03_windows_distribution.md), [architektura projektů](architecture/02_solution_and_runtime.md), [katalog zdrojů](reference/11_sources.md).

## Rozsah první implementace

| Oblast | V této práci |
| --- | --- |
| Windows | Funkční a ověřený x64 instalátor, wizard, maintenance/recovery CLI a instalační kandidát |
| macOS | Oddělené platformní kontrakty a návrh pro pozdější Mac Catalyst host; bez balení a tvrzení o ověření |
| Linux | Zachovat běžný build/server CI, připravit přenositelný core/CLI; bez grafického instalátoru |
| PostgreSQL | Vlastní nativní instance, vlastní Docker instance a připojení externího serveru s odlišným ownership |
| Vlastní IPFS | Volitelná komponenta, pouze skutečně ověřené operace a formáty |
| Aplikace | Nová instalace, adopce dnešního setupu, oprava, přeinstalace se zachováním dat a podporované aktualizace |
| Zálohy a obnova | Konzistentní recovery jednotka; přenositelnost secrets musí být skutečně doložená |
| Repozitář | Samostatné projekty uvnitř CanDoItAll, použitelné později jako architektonický vzor |
| Testy | Dotčené testy a požadované statické kontroly lokálně; plná pipeline na konci v GitHub CI |

Projektový návrh vychází ze šesti odpovědností: Core, Infrastructure, Windows adaptér, Razor Ui, MAUI Desktop a CLI. Názvy i slučování drobných částí jsou otevřené kvalitnějšímu řešení. Windows MAUI build nesmí rozbít Linux restore běžné aplikace; proto je součástí návrhu vlastní installer solution/build vstup.

## Co má wizard skutečně nastavovat

### Jednoduchá doporučená instalace

Uživatel zvolí umístění dat, dostane vlastní lokální PostgreSQL a může přeskočit volitelné AI/IPFS nastavení. Instalace nevyžaduje zdrojové kódy, .NET SDK, Node.js ani vývojové MCP nástroje.

Doporučená konfigurace má malý počet voleb; rozšířené možnosti se ukážou až podle zvoleného režimu. Instalace bez nakonfigurovaného placeného AI provideru musí být platným výsledkem.

### Rozšířená konfigurace

Wizard zahrnuje:

- Výběr přesné instance a režimu: nová instalace, převzetí stávající, oprava, aktualizace nebo obnova.
- Datové cesty, porty, informace o prostoru a volitelný start po přihlášení do Windows.
- PostgreSQL Native / Docker / External a odpovídající možnosti údržby.
- Volitelný vlastní IPFS uzel nebo externí endpoint podle skutečně podporovaných schopností.
- Základní nastavení workspace přes existující služby.
- Cloudové či lokální providery, bezpečné uložení secrets, dostupné modely a skutečný stav připojení.
- Výběr agentů a týmových šablon včetně závislostí, požadavků a následné konfigurace.
- Volitelnou existující správu API uživatelů/tokenů s pravdivým popisem jejího rozsahu.
- Politiku kontrol aktualizací, záloh a jejich uchování.
- Konkrétní přehled změn před provedením a obnovitelné zobrazení průběhu.

Plný návrh je v [05_wizard.md](product/05_wizard.md). Vazby na reálné služby, endpointy a souběhové kontrakty jsou v [06_onboarding_and_ownership.md](product/06_onboarding_and_ownership.md).

## Důležité poznatky promítnuté do zadání

### Výběr šablon vyžaduje změnu skutečného seedování

Dnešní inicializace a normalizace umí doplnit celý agent pack. Samotné checkboxy v instalátoru by proto nestačily: odmítnuté položky by se mohly po restartu vrátit.

Codex má zavést persistentní politiku výběru před prvním čtením katalogu. Musí rozlišit interní potřebné definice, volitelné starter šablony a demonstrační historii. Zachování uživatelských úprav týmů a jejich historie je výslovným požadavkem. Přesné zdroje jsou v integrační mapě.

### API účty nejsou přihlášení do celého webového UI

Repozitář už má API accounts, tokeny a schopnosti. Jejich zapnutí ale nepředstavuje ochranu všech SSR/Blazor stránek. Wizard proto nemá vydávat zapnutí JWT za hotový víceuživatelský login.

Per-user procesy, ACL, DPAPI a instalační IPC patří konkrétnímu Windows účtu. Samotný loopback webový port tím není izolovaný proti jinému lokálnímu OS uživateli. První verze zachovává skutečný trusted-local kontrakt; nový plnohodnotný login není skrytým předpokladem dokončení instalátoru.

### Uživatelova data nejsou jen PostgreSQL

Recovery zahrnuje správně vymezenou kombinaci databáze, workspace/souborů, control plane, vaultů, potřebných historických klíčů a případného IPFS/NodeControl stavu.

Lokální checkpoint pod stejným Windows účtem je jiný produktový slib než přenosná šifrovaná záloha. Zašifrování ZIPu s DPAPI soubory samo nezajistí obnovu pod jiným účtem. V podkladech je konkrétní požadavek na ověření tohoto rozdílu.

### Fallback má jasnou hranici

Dokud nová verze nepovolí normální zápisy a externí efekty, lze při selhání obnovit odpovídající předchozí recovery jednotku. Jakmile uživatel pokračuje v práci, automatický návrat ke staré DB by mohl novou práci zahodit.

Po této hranici je možný návrat pouze kompatibilních binárek, nebo explicitní obnova starších dat s vysvětlením časového cutoffu a zachováním aktuálního stavu. Záloha navíc nevrátí odeslaný e-mail či jiný externí efekt.

### Vlastní IPFS potřebuje přesný kontrakt pro bezpečné upgrady

Zdrojový audit odhalil automatickou migraci při startu, nedostatečně průkazné ověřování repozitáře a další migrační/downgrade mezery. Balík proto obsahuje [samostatný technický handoff](reference/12_ipfs_dependency_handoff.md).

Čerstvé vytvoření nebo restart konkrétního ověřeného formátu lze podpořit podle skutečné evidence. Z toho ale neplyne obecná bezpečnost upgradu. Nepodporovaná operace se má v UI projevit jasným stavem, nikoliv přepsáním dat nebo výměnou za prázdný uzel.

## Jak je balík méně rigidní

Pevné jsou uživatelský cíl, ochrana dat, ownership, bezpečná obnova a pravdivé výsledky. Názvy projektů, tvar interních rozhraní, pořadí implementace a rozdělení obrazovek jsou návrhy.

Codex nemusí čekat po etapách na schválení, vytvářet dokument pro každý krok, dodržovat umělé počty testů ani připravovat další bundles. Očekává se samostatná implementace a krátké zdůvodnění materiálních odchylek.

Ověřovací matice pokrývá rizika nově přidávané funkce. Neznamená opakovat vše po každé změně ani spouštět veškeré dosavadní produktové suites. Lokálně se ověřují dotčené oblasti; závěrečné široké ověření patří GitHub CI.

## CI a větev installer

Při přípravě nebyla installer dostupná přes vzdálený GitHub branch lookup. Může být založená lokálně. Zadání říká použít tvoji existující větev, ověřit skutečný checkout a nic neresetovat ani nevytvářet z odhadnutého základu.

Aktuální CI se automaticky spouští pro push do main/development, nikoli samotným pushem do installer. Balík uvádí závěrečné workflow_dispatch s platform-scope=full a ověření přesného finálního SHA.

Povinné portability-static kontroly z aktuálních repozitářových pravidel zůstávají. Při chybějícím podpisovém certifikátu lze připravit interní instalační kandidát a přesně popsat další produkční krok; Codex kvůli tomu nemá ukončit implementaci.

## Mapa obsahu

| Soubor / adresář | Obsah |
| --- | --- |
| [PROMPT_FOR_CODEX.md](PROMPT_FOR_CODEX.md) | Hotové české implementační zadání |
| [START_HERE.md](START_HERE.md) | Rozsah, autonomie, větev, baseline a význam dokončení |
| [architecture/01_scope_and_decisions.md](architecture/01_scope_and_decisions.md) | Rozhodnutí a hranice práce |
| [architecture/02_solution_and_runtime.md](architecture/02_solution_and_runtime.md) | Projekty, procesy, platformní oddělení a produktový bridge |
| [architecture/03_windows_distribution.md](architecture/03_windows_distribution.md) | MAUI, Velopack, WebView2, publish, budoucí macOS |
| [architecture/04_lifecycle_recovery.md](architecture/04_lifecycle_recovery.md) | Ownership, journal, migrace, DB, adopce, zálohy a fallback |
| [product/05_wizard.md](product/05_wizard.md) | Uživatelské kroky a doporučené volby |
| [product/06_onboarding_and_ownership.md](product/06_onboarding_and_ownership.md) | Konkrétní existující služby, seedování a auth kontrakty |
| [implementation/07_execution_strategy.md](implementation/07_execution_strategy.md) | Souvislý postup implementace bez schvalovacích etap |
| [implementation/08_validation_and_ci.md](implementation/08_validation_and_ci.md) | Cílené testy, fault injection, statické kontroly a finální CI |
| [implementation/09_release_and_operations.md](implementation/09_release_and_operations.md) | Artefakty, důvěra/podpis, podpora a odinstalace |
| [reference/10_repository_evidence.md](reference/10_repository_evidence.md) | Zdrojový audit a mapa míst změn |
| [reference/11_sources.md](reference/11_sources.md) | Repozitářové permalinky a primární dokumentace |
| [reference/12_ipfs_dependency_handoff.md](reference/12_ipfs_dependency_handoff.md) | Přesné omezení a návrh úprav vlastního IPFS |
| [examples/README.md](examples/README.md) | Ilustrační kontrakty a neprodukční JSON příklady |
| [review/PACKAGE_REVIEW.md](review/PACKAGE_REVIEW.md) | Kontrola tohoto zadávacího balíku, nikoli test nové aplikace |
| PACKAGE_MANIFEST.json / SHA256SUMS.txt | Soupis a kontrolní součty souborů balíku |

## Omezení této dodávky

Jde o podklady pro následnou implementaci. V balíku nejsou skutečné release adresy, podpisové klíče, databázové přihlašovací údaje ani vykonatelné migrační skripty. Ilustrační JSON není schválené produkční schéma.

Nebyl změněn zdrojový repozitář ani vytvořen commit/PR. Kontrola balíku ověřuje konzistenci zadání, soubory, odkazy, JSON a ZIP; není náhradou budoucího Windows smoke, datové obnovy ani GitHub CI.
