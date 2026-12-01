# Zadání pro Codex GPT-6.2 Astra max

Implementuj Windows instalátor a správce lokální instance CanDoItAll podle tohoto balíku. Pracuj v repozitáři `fyziktom/CanDoItAll` na mnou vytvořené větvi **installer**. Balík je podklad a doporučená architektura; máš prostor samostatně volit jednodušší a kvalitnější implementační detaily.

Začni souborem `START_HERE.md`, potom přečti navrženou architekturu, lifecycle/recovery a wizard. Přečti aktuální `AGENTS.md`, `.github/copilot-instructions.md`, relevantní README, `docs/testing.md` a CI. Ověř skutečný checkout a stav větve. Při přípravě balíku nebyla installer viditelná přes GitHub API, takže může být zatím lokální. Použij existující větev; neresetuj rozpracované změny a nevytvářej její náhradu z odhadnutého základu.

Cíl je funkční Windows x64 produkt: nový setup, převzetí současné instalace, oprava/reinstalace se zachováním dat, záloha/obnova, podporované aktualizace aplikace a závislostí. PostgreSQL musí umět vlastní nativní instanci, vlastní Docker komponentu a připojení externí DB. IPFS je volitelné a musí respektovat skutečně ověřené možnosti našeho vlastního CanDoItAll.IPFS. Nejde automaticky o Kubo.

Preferovaný wizard je **MAUI Blazor Hybrid** s vlastní čistou Razor knihovnou. Recovery/maintenance proces musí fungovat bez MAUI, WebView2 i hlavní databáze. Hlavní aplikaci spouštěj jako dnešní web host a otevírej v prohlížeči. Projekt je určen CanDoItAll, ale vytvoř samostatné projekty/knihovny v solution a zdokumentuj hranice tak, aby mohly později sloužit jako vzor pro jiný projekt.

Nyní implementuj a ověř Windows. macOS připrav architektonicky, Linux může později využít CLI. Není potřeba nyní vytvářet Mac/Linux balíčky. Zachovej funkční cross-platform build hlavní aplikace; nový MAUI workload nesmí rozbít stávající Linux CI.

Wizard musí opravdu řídit přijatá nastavení: identity/cesty instance, DB, volitelné IPFS, providery a secrets, výchozí model podle skutečných možností provideru, selektivní import agentů/týmů a další vhodná základní nastavení. Volby nesmějí být kosmetické. Oprav nezbytné seed/import integrační body tak, aby se nevybrané packy po restartu znovu neobjevily a aktualizace nepřepisovala uživatelské úpravy nebo historii. Bez provideru lze setup dokončit a provider doplnit později.

Správu uživatelů navrhni podle existujícího auth kontraktu. Neoznačuj zapnutí API účtů/JWT za přihlašování do celého SSR UI. Procesy, soubory, secrets a instalační IPC vázej na aktuálního OS uživatele; samotný loopback webový port ale neověřuje Windows účet návštěvníka a neizoluje UI před jinými lokálními účty. Plnohodnotný nový sdílený login systém není skrytým předpokladem dokončení instalátoru.

Zachovej ownership prostředků, stávající dobře řešené bezpečnostní vlastnosti skriptů a kanonickou správu dat. Migrace a zálohy řiď přes obnovitelný journal. Automatický návrat nesmí zahodit zápisy nebo externí efekty provedené po otevření nové verze. Běžná oprava a odinstalace nemažou data. Nepřístupná DB nebo Docker nesmějí vést k nové prázdné instanci.

Pracuj autonomně bez čekání na souhlas po jednotlivých etapách. Nedělej další shared bundle, podbalíky ani povinné review dokumenty po každém kroku. Materiální odchylky od návrhu stručně zdůvodni. Nezbytné změny souvisejícího repozitáře popiš jako konkrétní handoff; implementuj je pouze tehdy, pokud už pro tento repozitář a větev existuje výslovná autorizace. Nepřepisuj jeho main, nepublikuj neověřenou dependency verzi a neblokuj nesouvisející část instalátoru.

**Testování:** průběžně build změněných projektů a pouze dotčené, konkrétně vybrané testy. Ověř discovery vybraných testů. Nepouštěj lokálně celý Stable ani všechny suites. Pro chráněné změny proveď požadovaný portability-static postup. Na konci pushni implementaci do installer, spusť plnou GitHub CI pipeline nad finálním commitem, vyřeš relevantní selhání a dolož přesný run/SHA. Současný workflow má `workflow_dispatch` s `platform-scope=full`; samotný push do installer stávající CI nespouští. Veškeré zásahy do CI mají být aditivní a zachovat stávající pokrytí.

Připrav Windows instalační kandidát a stručný závěrečný report: co funguje, jak uživatel instaluje/opravuje/obnovuje, které migrační cesty byly skutečně ověřeny, dotčené testy a final CI, přesné zbývající limity. Chybějící podpisový certifikát není důvod přestat implementovat a testovat; odděl interní nepodepsaný kandidát od veřejného podepsaného releasu. Neprováděj merge do main/development ani veřejné vydání bez samostatného zadání.

Odpovídej mi česky. Komentáře ve zdrojových kódech musí být anglicky.

