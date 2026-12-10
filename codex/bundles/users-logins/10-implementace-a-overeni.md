# Implementace sdílené instance

## Co může uživatel vyzkoušet

Na osobní instalaci může vlastník otevřít běžné portfolio a upravovat projekt bez přihlášení. Na sdílené instalaci se po přihlášení heslem nebo přes firemní identitu otevře **Dashboard** na `/`. Oba režimy používají stejný Blazor shell, navigaci, toolbar a nastavení vzhledu. Starý odkaz `/team` vede ve sdílené instanci na Dashboard.

| Kdo se přihlásí | Co může otevřít |
| --- | --- |
| Správce instance | Stejný dashboard, projekty, editory a nastavení jako v osobním běhu. Navíc má **Project access** pro členství a přílohy, **User accounts** pro účty a při zapnutých přenosech **Transfer requests**. |
| Vedoucí s oprávněním **Operate the organization-wide workspace** | Firemní prostředky a spolupráci. Pro plné editory Workflows, Processes a Agents potřebuje také čtení, zápis a spuštění daného modulu. S těmito třemi sadami se otevře běžný provozní dashboard s vlastními týmovými projekty. CRM a Prompt Gallery vyžadují vlastní čtení i zápis. Plánovač a Test Lab vyžadují úplná práva k workflow i procesům. |
| Autor s **Read Workflows** nebo **Read Processes** | Pod příslušnou běžnou položkou nabídky otevře přehled aktivních workflow povolených pro API nebo katalog publikovaných globálních procesů a spustitelných výchozích šablon. Rozpracované verze zůstávají mimo přehled. Zápis a spuštění vyžadují další oprávnění. |

Správce přiděluje provozní oprávnění výslovně v **User accounts**. Opravňuje k práci s firemními daty napříč projekty. Členství **Manager** opravňuje spravovat jeden projekt. **Manage transfer tickets** samostatně opravňuje k vystavení a kontrole ticketu. Změna rozsahů účtu zneplatní jeho otevřené relace a tickety vázané na dřívější oprávnění. Pro nové předložení vystaví vedoucí nový ticket.

V **Projects** (`/projects`) čtenář otevře projekt, jehož je členem, a vidí jeho úkoly. Editor může upravit popis. Dva editoři mohou otevřít stejnou revizi. Pozdější pokus uložit zastaralou změnu vyžaduje znovu otevřít aktuální verzi. Správce může založit projekt a v **User accounts** (`/team/accounts`) spravovat účty. **Transfer requests** (`/team/requests`) mají vlastní stránku pro příjemce ticketů, jejich vystavitele a správce. Přístup vyžaduje zapnuté přenosy a odpovídající oprávnění při otevření odkazu i při každé operaci.

Členství patří účtu, konkrétnímu projektu a jeho životnímu cyklu. Manažer může spravovat členy tohoto projektu. Projekce úkolu zveřejní jméno řešitele konkrétnímu členovi až se souhlasem správce CRM pro tuto osobu a projekt. Tuto pravomoc má v první verzi správce instance. Bez souhlasu se zobrazí „Assigned“. Po odebrání členství se současně odstraní jeho souhlasy. Kontrola příštího čtení i zápisu probíhá na serveru. Otevřená obrazovka obnovuje oprávnění a projekci úkolů v desetisekundovém intervalu.

Správce může jednotlivému členovi povolit stažení konkrétní přílohy. Povolení platí pro příslušný uzel, vazbu na soubor a schválené bajty. Další požadavek na stejnou adresu po změně obsahu nebo odebrání členství skončí bez vydání souboru. Podporovány jsou přílohy do 8 MiB na místním výchozím souborovém úložišti projektu.

Člen projektu může zobrazit názvy jeho uzlů typu workflow a proces. Jméno pochází z projektového uzlu. Tato projekce vydává jen typ a projektový popisek po stránkách po 50. Definice v katalogu, kroky procesu, konfigurace workflow a oprávnění ke spuštění mají samostatný rozsah.

Obě instance mohou výslovně zapnout přípravu a příjem balíčků. Autor osobního projektu na `/team` stáhne vybraný projekt. Aktuální příjem vyžaduje předem vystavený [adresný ticket na konkrétní ZIP](11-adresne-tickety.md). Obsah se do přezkoumání ukládá v databázové karanténě. Správce vidí soupis souborů, velikosti, SHA-256, upozornění na skripty či neznámý obsah a odpovídající záznamy na cíli. Cíl porovná graf s inventurou. Zkontroluje rodiče a vazby uzlů, přílohy a skutečná přiřazení osob. Chybějící cíl vazby, cyklus rodičů nebo soubor bez vazby zabrání schválení projektu. Schválení vyžaduje aktuální revizi, výsledek skeneru a vypořádání nalezeného konfliktu. Projekt po schválení zůstává v karanténě a původní projekt se dá nadále upravovat.

Přenos řešitelů vyžaduje samostatný souhlas místního autora. Nese jméno, primární veřejný e-mail a aktuální primární firmu. Při stejném jménu nebo e-mailu uvidí správce cílové kandidáty a rozdíl firem. Může žádost vrátit nebo potvrdit oddělené uchování návrhu. Opětovné porovnání před uložením rozhodnutí zachytí mezitím změněného kandidáta. Soukromý kontakt, poznámka k přiřazení či přímá vazba na konkrétní afiliaci do tohoto rozsahu nespadají.

U workflow se porovnávají také SHA-256 nativního JSON definice na obou stranách. Zdroj uvádí otisk konkrétní místní revize a cíl spočítá vlastní otisk svého záznamu. Oba se mohou lišit i kvůli identifikátorům uvnitř definice. Tento údaj pomáhá správci rozpoznat odlišné verze. Schvalování dál váže rozhodnutí na skutečné bajty archivu, cílové kandidáty a samostatnou volbu vytvořit koncept.

## Nastavení hostitele

| Nastavení | Význam |
| --- | --- |
| `WebHost:Collaboration:Mode` | Výchozí `Personal`. Pro sdílení použít `Shared` na samostatné, nové databázi s vlastním úložištěm, adresářem control plane a ochranou klíčů. |
| `WebHost:Collaboration:InstanceId` a `ProfileId` | Trvalé GUID nasazení a skutečného cílového profilu. Při aktivaci se ověřuje zaregistrovaný režim, identita i fyzický kořen. Změna přepínače nepřemění existující osobní profil na firemní. |
| `Api:BootstrapAdmin:PasswordHash` | Správce musí mít podporovaný hash se současnou náročností. Tlačítko „Manage user accounts“ ve sdílené instanci otevírá stávající editor účtů, hesel a scopes. Oprávnění správce se kontroluje také při každé správní operaci. Správa účtů musí být povolena v konfiguraci. Pro volání správního API nakonfigurovat také autentizaci a autorizaci API. |
| `WebHost:Collaboration:OpenIdConnect` | Volitelná sekce s `Authority`, `ClientId`, `ClientSecret` a slovníkem `Accounts` mapujícím přesný OIDC `sub` na GUID interního účtu. Zaregistrovat HTTPS callback `/team/oidc-callback`. Pro interní certifikační autoritu lze přidat `TrustedRootCertificatePath`. |
| `WebHost:Collaboration:Transfers:Enabled` | Na osobním hostu zpřístupní volbu zdroje, na sdíleném karanténu a kontrolu. Pro příjem musí mít předkladatel `api.transfers.submit` a jednorázový ticket. Vystavuje a rozhoduje správce nebo pověřený účet s `api.transfers.manage`. |
| `WebHost:Collaboration:Transfers:LocalClamAvPort` | TCP port místního clamd. Nedostupný skener ponechá žádost ke kontrole. Nález vede k zamítnutí. |
| `WebHost:Collaboration:Transfers:EnableWorkflowDrafts` | Samostatný přepínač pro vytvoření soukromého konceptu z přezkoumané definice workflow. Pro každý požadavek na model se vybírá kompatibilní poskytovatel na cíli. |

Hesla, klíče a client secret patří do správy tajných údajů konkrétní instalace. Web používá HTTPS, antiforgery při přihlášení i odhlášení a zabezpečenou cookie odkazující na odvolatelnou relaci. Firemní účet se hledá podle ověřeného vydavatele a subjektu. Přístupové tokeny pro API mají vlastní ověření a scopes. Stávající projektové API osobního režimu zůstává u původního hostitele. Ve sdíleném režimu je pro týmové čtení a zápis vyčleněna skupina `/api/team/projects`.

## Rozsah a otevřené podmínky prvního ověření

| Oblast | Implementovaný výsledek | Podmínka pro další rozšíření |
| --- | --- | --- |
| P0–P2 · režim, identita a členství | Režim zaregistrovaný v PostgreSQL, heslo a OIDC v Blazoru, filtrované portfolio, role Reader / Editor / Manager, existující protokol revizí a opětovné ověření oprávnění pod projektovým zámkem. | V produkčním IDM samostatně změřit dobu do odebrání přístupu po deaktivaci u poskytovatele. |
| P3 · týmová práce | Popis projektu, souběžné úpravy, stránkované úkoly, kontextové zveřejnění jména osoby a odvolatelné čtení schválených příloh. | Zbývají úplný sdílený editor uzlů, další poskytovatelé úložiště, oznámení projektu a delegované spouštění workflow či procesu. Běžné osobní vstupy do těchto modulů jsou na sdíleném hostiteli uzavřené. |
| P4 · podání | Schéma manifestu v1, limit 8 MiB, nejvýše 8 žádostí jednoho autora a 32 celkem, sedmidenní retence, kontrola obsahu a rozhodnutí správce. Základní export podporuje 128 uzlů, 512 vazeb, 32 příloh z výchozího úložiště a 16 řešitelů. | Pro další druhy vazeb přidat vlastní výběr, validaci obsahu a kontrolu na cíli. Pro konkrétní nasazení kvalifikovat firemní signatury a jejich aktualizaci. |
| P5 · změna vlastníka projektu | Schválená revize je uložená na cíli. Zdroj může dále pracovat. | Chybí transakce vytvoření cílového projektu s grafem a členstvím, potvrzení mezi hostiteli, blokace všech zdrojových zápisů a přesměrování původního editoru. Původní `ProjectPackageService.ImportAllAsync` předpokládá neaktivní prázdný profil. Jeho použití pro převzetí ve firemní databázi by porušilo tuto podmínku. |
| P6 · workflow | Individuální návrh, porovnání identit, názvů a otisků, samostatný soukromý koncept a mapování modelů na cíli. Opakování po ztraceném potvrzení dohledá stejný koncept. | Publikace firemnímu publiku má vlastní oprávnění. Vnořené vazby na lokálního agenta či podworkflow vyžadují samostatný adaptér. |
| P7–P8 · závislosti a provoz | Výslovný souhlas s přenosem lidí, rozlišení kandidátů podle firmy, kontrola přiřazení v grafu a opětovné ověření kandidátů při rozhodnutí. | Zbývají zápis detailně vypořádaných osob a afiliací, grafy procesů, obnova nedokončeného převzetí projektu a provozní kvalifikace kombinovaných projektů. |

Adresný ticket řídí vstup do karantény. Pro dokončení P5 potřebuje cíl spolehlivě určit, která zdrojová instance smí potvrdit uzamčení vybraného životního cyklu. GUID v archivu může uvést kterýkoli předkladatel. Otevřené rozhodnutí je, zda správce ověří a spáruje identitu osobní instance při prvním předání, nebo ji musí registrovat předem. Na tuto důvěru naváže jednorázové potvrzení vázané na příjemce, konkrétní žádost a otisk schválených bajtů. Teprve transakce cíle vytvoří živý projekt, členství a trvalé potvrzení pro obnovu po výpadku.

## Reprodukce ověření

Testy `SharedWorkspaceBrowserTests` spouštějí běžící produkční web v konfiguraci Release, Chromium a oddělené databázové lease PostgreSQL. Osobní a sdílená instance používají různá jména hostitelů a samostatné klíče. Skutečný Keycloak se zapíná proměnnou `CANDOITALL_TESTS_KEYCLOAK=1`. Entra má vlastní HTTPS simulátor discovery, autorizace a výměny kódu. Test ověřuje také zamítnutí druhého subjektu se stejným přihlašovacím jménem. Sestavení, migrace a PostgreSQL používají [repozitářový postup](../../../docs/testing.md).

Skener lze při lokálním vývoji zastoupit TCP testovacím serverem. Při nastavení `CANDOITALL_TESTS_CLAMD_PORT` stejný test ověří formát INSTREAM, otisk přeneseného archivu a předá původní bajty skutečnému loopback démonu ClamAV. Kvalifikační běh používá ClamAV 1.4.7, rozbalování archivu a vlastní neškodnou signaturu pro řetězec `CanDoItAllFixtureMarkerForScanner`. V souboru `fixture.ndb` má záznam tvar `CanDoItAllFixture:0:*:<hexadecimální ASCII bajty řetězce>`. Tím lze opakovat přijetí čistého projektu a odmítnutí jiného archivu s nálezem uvnitř ZIP. [Kontejner ClamAV](https://docs.clamav.net/manual/Installing/Docker.html) · [Formát NDB](https://docs.clamav.net/manual/Signatures/ExtendedSignatures.html)

## Výsledky na větvi users-logins

Ověřený zdroj je commit `d6cefda05`. Všechny níže uvedené testy doběhly v Release. Kvalifikace pokrývá týmový pracovní prostor a přezkoumání návrhů. Převzetí vlastnictví projektu vyžaduje samostatný test dvou hostitelů po dokončení P5.

| Sada | Výsledek | Ověřené chování |
| --- | --- | --- |
| Chromium, produkční hostitelé a PostgreSQL | 7 ze 7 | Osobní obnova rozpracovaného zápisu, účet založený v Blazoru, oddělení účtů, projektový zápis a odvolání, skutečný Keycloak, simulovaný Entra ID, předložení projektu a workflow mezi dvěma instancemi. |
| Integrační testy | 48 ze 48 | Životnost relací, scopes, oddělení administrace, aktivace datového profilu a start se stávajícími i novými migračními historiemi. |
| Testy projektových balíčků | 72 ze 72 | Původní export a import, integrita nového archivu, validace grafu, vlastnictví příloh a vazba zveřejněných osob ke konkrétním úkolům. |
| Produkční model a statické kontroly | Prošly | EF nezjistil změnu mimo migrace. Úplný sken všech 10 944 souborů spadajících do kontroly prošel vůči 16 232 přezkoumaným výskytům. Registr vykreslování ověřil 1 347 vstupů. |

Čtyři nezávislé podmínky u úkolu vytvořily 16 případů ověřených HTTP požadavkem. Další scénář přidělil konkrétnímu účtu tři projekty v portfoliu o 1 000 projektech. Dvě spojení s PostgreSQL vynutila kolizi zápisu s odebráním členství. Test přenosu workflow obnovil požadavek po uložení workflow a ztrátě potvrzení a našel tentýž soukromý koncept.

Pro opakování použít oddělený PostgreSQL podle repozitářového postupu, nastavit `CANDOITALL_TESTS_POSTGRES_CONNECTION`, `CANDOITALL_TESTS_KEYCLOAK=1` a `CANDOITALL_TESTS_CLAMD_PORT`. Po sestavení webu a Playwright projektu v Release lze spustit následující příkaz. Obsažený filtr zahrnuje také nativní osobní obnovu.

```powershell
dotnet test tests/Playwright/CanDoItAll.Tests.Playwright/CanDoItAll.Tests.Playwright.csproj -c Release --no-build --no-restore --filter 'FullyQualifiedName~SharedWorkspaceBrowserTests|FullyQualifiedName~ProjectsPendingRecoveryBrowserTests'
```

[Výsledky a verze služeb](proof/verification.json) · [Srovnání výkonu osobního režimu](proof/personal-performance.json) · [Pohled člena projektu](proof/project-reader.png) · [Správní kontrola obsahu archivu](proof/transfer-review.png)

### Výkon osobní instance

Na témže hostiteli s PostgreSQL 18.6 proběhlo nejprve měření výchozí revize `bacbeee0b`, potom této implementace. Každá varianta provedla 2 400 pokusů o uložení, z toho 1 851 uspělo a 549 skončilo očekávaným konfliktem. Měření rozlišuje postupné zápisy do různě velkých projektů, nezávislé projekty a souběh nad týmž projektem při osmi či 32 zapisujících.

Medián hodnot p95 ze tří vzorků se podle scénáře změnil od −11,1 % do +10,6 %. Propustnost zápisů do nezávislých projektů se změnila o +0,3 % při osmi zapisujících a −0,6 % při 32. Plán připouštěl nárůst p95 do 15 % a pokles propustnosti nezávislých projektů do 10 %. Počet příkazů EF na zápis bez kolize zůstal v obou variantách 24. Jde o měření chráněné operace uložení projektu na Windows.

### Prostor po ověření

Před zastavením testovacího PostgreSQL v něm zbývalo nula pronajatých databází. Testovací kontejnery PostgreSQL, Keycloaku a ClamAV byly odebrány. Dočasný obraz ClamAV a samostatný referenční pracovní strom byly uvolněny. Při odebrání stromu přibylo na svazku C přibližně 6,01 GiB.

Komprese 522 nepoužívaných binárek v listopadovém výstupu `dotnet publish` ušetřila dalších 298 MiB. Dva třítýdenní záznamy Docker cache z hlavního Dockerfilu mají každý navazující vrstvu. Dvě cílená čištění podle ID uvolnila 0 B. Docker vykázal 41,55 GB cache všech projektů, z toho celkově 10,14 GB označených k možnému uvolnění. Předchozí úklid je evidován v [záznamu o kapacitě vývojového stroje](reviews/csharp-architecture-gate.md).
