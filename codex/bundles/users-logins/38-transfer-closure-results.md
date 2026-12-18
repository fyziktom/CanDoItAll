# Ověření předání a samostatného provozu

Dne 18. prosince 2026 jsem ověřila [rozšířený plán](37-transfer-closure-plan.md) ve vývojové pracovní kopii nad `38d04d01b`. Tento záznam doplňuje [předchozí zkoušku dvou instancí](36-transfer-results.md). Pro obsluhu slouží [návod pro dvě instalace](../../../docs/operations/personal-and-shared.md), v Demos složka `dotnet/src/collaboration/local-to-team` a v SharedInfo skill `candoitall-local-to-team`.

## Co se změnilo

| Oblast | Kontrola | Výsledek a hranice důkazu |
|---|---|---|
| Přílohy a lidé | `Accounts_see_only_their_projects_and_revocation_reaches_an_open_editor` | Dvě izolované instalace a PostgreSQL. V prohlížeči jsem ověřila výslovný výběr člověka a kopírování souborů, zamítnutí při druhé kontrole, oprávněné stažení shodných bajtů a odmítnutí autora bez přístupu ke kopii. Odpovědi skeneru řídila testovací služba. |
| Workflow | `Reviewed_workflow_creates_a_separate_private_draft_and_preserves_the_company_template` | Zachovaný originál, obnova potvrzení, žádný přístup přes samotné schválení, samostatné přidělení práv a nové přihlášení. Následovala kontrola uložené verze, aktivace, spuštění Start → End a dokončená historie. Kontrola dostupnosti přes API i sdílení šablony před spuštěním a po něm. |
| Soukromí konceptu | `RemoteWorkflowSharingIntegrationTests` | Před opravou běžný import přiděloval výchozí značku API také přenosu přes pozvánku. To bránilo aktivaci soukromého návrhu. U přenosu se teď obě volby vypnou ve stejné transakci. Ověřeno odvolání před zápisem, souběžné opakování importu a následná editace. Obvyklé stažení publikované šablony zůstalo beze změn. U starších kopií je nutné ověřit nastavení sdílení. |
| Náklady procesu | `Managed_artifact_conflict_retries_once_only_when_safe_and_keeps_the_result_after_reload` | Po bezpečném konfliktu dva pokusy jediného kroku. Záznam i kontext odeslaný z chatu správce obsahovaly 300 tokenů a 0,037 USD. U nebezpečného opakování jen jeden pokus. Pro reprodukovatelnost jsou odpověď modelu i ceny připravené ve fixture. |
| Souhlas pro běh | `Ui_definitions_real_setup_assignment_and_MCP_runtime_preserve_explicit_approval` | V UI proběhlo jednotlivé schválení, zamítnutí i odebrání přístupu před prvním a po prvním volání v rámci běhu. Ověření podle počtu fyzických volání vlastního MCP. Souhlas nepřekonal odebrání práv. |
| Výběr upravené dovednosti | `Planner_selects_the_edited_inline_skill_from_a_business_question` | Playwright vytvořil, přidělil a upravil dovednost. Delivery Manager s živým OpenAI v nové konverzaci odpověděl aktuálním náhodným kódem. Otázka neobsahovala kód ani název dovednosti. |
| Zkouška nasazení | Demos a SharedInfo | Ukázkový klient sestavil projekt se třemi úkoly přes vydaný strojový token se dvěma právy. Na osobním hostu se v prohlížeči zobrazila nabídka ke stažení. Kontrola ZIP potvrdila totožnost projektu, tři úkoly a způsobilost pro koncept. Čtení katalogu ověřují smluvní testy. Offline vzor cen nepředstavuje platbu. |

## Společný poskytovatel a cena projektu

Původní sdílený host neregistroval rozhraní pro katalog a volání modelů. Samotné přiřazení tokenu ani zapnutí přenosů tedy nemohlo zajistit dřívější historii na tomto serveru. Nyní se na něm dá samostatně zapnout `WebHost__Collaboration__EnableSharedProviderApi`. Výchozí hodnota je vypnuto. Osobní host dále používá své obvyklé rozhraní.

- `Team_publisher_requires_opt_in_and_separate_catalog_and_inference_credentials` ověřil vypnutí, restart se zapnutím a opětovné vypnutí. Omezení platí i při přihlášeném správci v prohlížeči. Pět cest vyžaduje správný rozsah přístupu. Chybně označená reference na projekt byla odmítnuta. Obecná správa tokenů i cesta projektů zůstaly nedostupné.
- `Published_project_call_is_linked_once_after_review_and_combined_with_live_team_chat` použil dva nové hosty v Release. V UI jsem publikovala poskytovatele. První živý požadavek na katalogem vybraný model šel z testovacího HTTP klienta s ID skutečného osobního projektu a s tokenem předávajícího. V prohlížeči následoval export, pozvánka, kontrola, přijetí nákladů a vznik projektu s novou identitou. Test ověřil shodu ID požadavku v registru, původního ID projektu a ceny. Součástí kontroly bylo ověření, že autor automaticky nezískal přístup. Příprava členství čtenáře proběhla ve fixture, agent byl přidělen v UI. Po novém přihlášení uživatel položil dotaz v plovoucím chatu a načetl Manager Summary.
- Při tomto běhu s OpenAI použila aplikace testovací tarif a skutečné počty tokenů. Původní požadavek měl 15 tokenů za 0,000016 USD, nový chat 2 128 tokenů za 0,002172 USD. Souhrn zobrazil 0,002188 USD. Jde o ověření výpočtu v aplikaci. Účet poskytovatele může používat jiný tarif. Výběr zdroje v lokálním editoru a jeho synchronizace nebyly součástí tohoto živého běhu.
- `Reviewed_project_rekeys_tasks_and_counts_only_verified_provider_charges_once` ověřil dva souběhy. Změna částky po kontrole vynutila nové potvrzení. Při opakování stejné pozvánky i při dvou různých pozvánkách zůstala jedna cílová kopie a dvě jedinečné dřívější položky se 70 tokeny. Z nich jedna byla bez ceny. Pouze známá část 0,3750 USD a následná položka 0,1250 USD přispěly do 0,5000 USD. Po znovuotevření potvrzení se počet nezměnil.

## CRM a změny oprávnění

Na ruční sdílené instanci 5252 jsem přes Playwright založila dvě fiktivní firmy se stejným kontaktem. Hovor na druhé kartě se před spojením nezobrazil u první firmy. Další změna v samostatné kartě způsobila odmítnutí starého náhledu. Po nové kontrole a sloučení zůstal jediný záznam „Přístav Sever 37“ se dvěma aktivitami i po načtení stránky. Omezený autor nezískal data přes přímou adresu. Příklad zůstává pro kontrolu v této instanci. V oddělené zkoušce delegovaný vedoucí přidělil z CRM konkrétní workflow. Autor je mohl spustit a upravit a současně neměl přístup k jinému workflow.

## Hranice použití

Přenášíme samostatný návrh. Stávající data, členství, tajné hodnoty, automatické spouštění a oprávnění zůstávají oddělené. Přiřazení vyžaduje současnou shodu aktivní osoby a rozhodnutí kontrolujícího. U příloh se vyžaduje úložiště, které umožňuje bezpečné odstranění nedokončeného zápisu. Pro přenos s videem, soukromými poznámkami, specifickými vazbami na fáze nebo nepodporovaným typem uzlu platí omezení popsaná v návodu.

Před nasazením v konkrétní firmě proveďte celý postup s jejím skenerem, obnovou přístupu, nastavením certifikátů a vyhrazeným přihlašovacím prostředkem poskytovatele. Neověřenou cenu nelze považovat za nulovou.

## Kontroly kandidáta

| Kontrola | Výsledek |
|---|---|
| Aplikace | Sestavení a místní `dotnet publish` webu v Release s lokálními knihovnami. Výběr 231 jednotkových testů, 35 integračních pro přenosy a související změny a 106 integračních pro poskytovatele prošel. Poslední skupina zahrnuje předání projektového kontextu přes SDK a synchronizaci zdroje. |
| Prohlížeč | Po opravách prošlo devět případů společného výběru, samostatná delegace z CRM a živý přenos s OpenAI. Poslední výběr tří případů zahrnul samostatné zapnutí poskytovatele a obě varianty souběhu. Výběry se částečně překrývají. Testy hostů používaly PostgreSQL 18. |
| Statické kontroly | `portability-static` prošla se započítáním nových souborů ve sledovaném i úplném skenu. Závěrečná kontrola bez zápisu do baseline potvrdila 16 398 posouzených nálezů. Registr vykreslování prošel pro 1 381 vstupů. Prošlo také 6 testů vynucení pravidel, 4 kontroly detekce tajných údajů a 7 testů registru. |
| [Components](https://github.com/fyziktom/CanDoItAll.Components/actions/runs/50375994495) | Vývojová revize `c8bdae4b`, 660 lokálních testů, sestavení balíčků a úspěšná CI. Místní build běžel s vypnutou AOT kompilací sandboxu kvůli rozdílné verzi instalovaných nástrojů. |
| [FileTools](https://github.com/fyziktom/CanDoItAll.FileTools/actions/runs/50376006586) | Vývojová revize `ce672c5`, 602 lokálních testů, kontrola formátu, sestavení balíčků a úspěšná CI. |
| Závislosti | Kontrola NuGet včetně tranzitivních závislostí u obou knihoven a webového hostu nehlásila se zadanými zdroji žádné zranitelné balíčky. Verze veřejných balíčků se neměnily. |
| SharedInfo a Demos | Kontrola 48 skillů, 4 testy nástrojů, validace obou nových skillů, katalog tří ukázek a 4 testy klienta. Generátor konfigurace prošel s výchozími hodnotami i při zapnutí volitelných funkcí a odmítl osm neplatných vstupů. Stav kompatibility `LocalChanges` odpovídá pracovní kopii aplikace. |

## Před sloučením

Zde ověřené sestavení není nasazené na trvalých profilech 5032, 5251 a 5252. Samostatná CI obou knihoven nezastupuje plný průchod aplikace nad zvolenou konečnou revizí. Před vydáním zopakovat kombinaci osobního klienta a sdíleného serveru s důvěryhodnými certifikáty, skutečným skenerem a přiřazením vyhrazeného strojového tokenu. Po ustálení revize aktualizovat stav ověření v Demos. Starší kopie workflow zkontrolovat samostatně. Rozšířené procesy s podprocesy nebo automatickými spouštěči zůstávají mimo rozsah základního přenosu.
