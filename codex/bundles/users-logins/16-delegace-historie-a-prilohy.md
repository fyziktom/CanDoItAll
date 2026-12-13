# Delegace, běhy a přílohy ve společném pracovním prostředí

## Analýza a akceptační scénáře

1. Vedoucí vidí agenta v katalogu, ale v CRM nemůže nabídnout žádného. Katalog vyžaduje čtení. Předání vyžaduje také oprávnění k delegaci na účtu i konkrétním agentovi. Rozhraní má vysvětlit chybějící oprávnění na obou stranách. Správce nastaví tento strop v Settings. Vedoucí pak v CRM zvolí tým nebo štítek, zkontroluje počet a upozornění na závislosti a jednou operací přidá přístup k výběru i přes více stránek. Nezná ani nepředá skryté členy. Další členové týmu se neschválí automaticky.
2. Pracovník na plátně i v Ganttu potřebuje položit dotaz přidělenému agentovi bez ztráty pozice nebo rozpracovaného uzlu. AppShell podporuje spuštění z paty menu. Dnes chybí callback, Gantt vylučuje každého člena a plátno odkazuje na jinou stránku. Znovu použít katalog a hostitele oken. Člen dostane jen průnik projektu, konkrétní platnosti projektu, práv k agentovi a povolených nástrojů. Cizí vlákna z globálního úložiště se nesmí načíst.
3. Operátor hledá běh napříč povolenými definicemi. Potřebuje stav, čas, cenu, případně tokeny a možnost projít výsledek s agentem. V lokálním běhu a u správce už existují detailní projekce. Katalog procesů je neodkazuje, workflow schovává historii uvnitř dashboardu. Členská větev vypíná aktivitu. Katalog i detail musí nabízet společné vstupy, zachovat editor při přepnutí a nerozšířit práva k sestavám, vstupům ani výstupům.
4. Editor přidá přílohu k projektu a otevře přesně tentýž soubor z Resources i z uzlu. Čtenář se soubory může obsah vidět, po vyloučení ho nenajde v náhledu ani u agenta. Výběr přílohy pro model je výslovný. Externí objekt vyžaduje schválení konkrétní vazby i obsahu. Vytváření souboru nesmí umožnit zadat cestu serveru.

## Rozhodnutí a rizika

| Riziko | Hranice a kontrola |
| --- | --- |
| Nechtěná eskalace dávkou | Znovu načíst verzi účtu a členy při zápisu, ověřit každý cíl před jediným zápisem. Dávka přidává, jeden konkrétní cíl může i odebrat. Delegaci přiděluje správce. |
| Člen získá globální náklady, identifikátory, chat nebo instrukce | Před zobrazením i před otázkou ověřit přímá práva. Filtrovat zdroj běhu, účet, profil a instanci před stránkováním a součty. Samotný odkaz z projektu neopravňuje číst běhy. Strukturovaná provozní metadata bez surových vstupů, logů a tokenů relace. |
| Přístup agenta obejde omezení člověka | Registrovaná vazba projektu, živé oprávnění číst soubory a samostatné oprávnění agenta číst příslušné úložiště. Ověření při výběru, před odesláním a před vrácením odpovědi. Změna oprávnění nemůže odvolat již odeslaná data. |
| Rozdvojení UX a náklady lokálního režimu | Zachovat standardní komponenty, doplnit sloty a předat omezené prezentace. Lokální režim nepoužívá účty. Provozní data načíst až na žádost, zachovat nativní diagnostiku a původní trasy. |

## Postup a ověření

Nejdříve pravidla a společný modal, pak okno a propojení souborů, následně navigace a zdroje běhů. Ověřit běžný i zamítnutý případ na skutečném hostu se samostatnou databází. Pro agentní test porovnat tělo požadavku kontrolovaného poskytovatele se syntetickými značkami a zopakovat povolený scénář s OpenAI. Ověřit místní navigaci, vláknové rozhraní, Gantt, vyhledávání a odebrání během otevřené obrazovky. Součástí uzávěrky je registr komponent, kontrola přenositelnosti a test stejné revize po nasazení.

## Realizace a hranice přístupu

- Správce v **Settings → API access** povolí příjemci čtení agentů a pro rozhovor i spuštění. Účet vedoucího potřebuje delegaci a na konkrétních agentech **Read**, **Delegate** a každé právo, které smí předat. V **CRM / HR → Workforce → Assign access → Agents** vedoucí vybere tým nebo štítek a použije **Select all**. Počet zahrnuje i další stránky aktuálního filtru. Hromadná změna přidává práva. K odebrání jednotlivého práva slouží karta agenta. Obě vstupní místa kontrolují verzi účtu i výběr ze stejného katalogu.
- Plovoucí okno používá ShellUtilitiesSurface, ConversationOverlay a ConversationFloatingWindow. SharedAgentConversation předává zprávy do AgentChatSurface. Lokální režim a správce nadále používají ConversationShellHost. Členská relace drží konverzaci pouze v otevřené komponentě. Model dostane nejvýše poslední čtyři výměny a omezený kontext. Změna agenta, souboru, projektu nebo běhu založí nové vlákno. Bez zvoleného projektu se obsah úložiště agentovi nepředává. Tyto rozhovory nepovolují volné spouštění nástrojů.
- Oba katalogy zpřístupní historii i analýzu přímo. Lokální procesy otevřou stávající průřezové panely. Prohlížeč RunActivitySurface v lokální historii workflow umožní otevřít původní detail běhu. Člen dostane metadata svých globálních spuštění přímo přidělených definic. Operátor uvidí i další uživatelská spuštění svých definic v téže instanci a profilu. Projektové běhy, běhy z nepřidělených rodičovských procesů, vstupy, výstupy a události s citlivými údaji se do členského přehledu nepřenášejí.
- Správcem běhu v členském chatu může být přiřazený aktivní agent s právem pozorování a nastaveným modelem. U procesů musí mít také oprávnění číst danou definici. Kontrola běhu a agenta se opakuje před odesláním a před zobrazením odpovědi. Prohlížeč rozlišuje nedostupné a nulové náklady. Hledá podle názvu, stavu a ID za 1, 7 nebo 30 dní. Ve velkém provozu je třeba měřit počet kandidátů v tomto okně. Původ se nyní ověřuje při čtení metadat před agregací a stránkováním.
- Resources i struktura projektu používají SharedProjectUploads a existující zápis do projektu. Nutné je právo upravovat strukturu a přístup k souborům, výchozí spravované úložiště a funkční lokální skener. Limit je 8 MiB. Výběr přílohy pro model je dobrovolný, zahrnuje pouze text v UTF-8 do 32 KiB a vyžaduje také právo agenta číst úložiště.

## Důkazy

SharedAccountAssignmentBrowserTests otevírá v Chromiu oddělené relace nad izolovaným PostgreSQL. Pokrývá předání z administrace přes vedoucího v CRM, změnu týmu během výběru, historii workflow a procesu i návrat k rozpracovanému editoru. V obou směrech kontroluje dostupnost souboru. Kontrolovaný poskytovatel ověřuje data dotazu s přílohou, bez projektu a o běhu bez soukromého vstupu. Varianta s OpenAI používá syntetické hodnoty. Kontrola přenositelnosti zahrnuje osm porovnání bez ohledu na velikost písmen, kontrolu zakázaných znaků v názvu a shodu vzoru pro /proc s uzavírací značkou ProcessCatalogSurface.
