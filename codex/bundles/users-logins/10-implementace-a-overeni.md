# Implementace sdílené instance

## Co může uživatel vyzkoušet

Na osobní instalaci může vlastník dál otevřít běžné portfolio a upravovat projekt bez přihlášení. Na samostatné sdílené instalaci vede kořenová adresa na `/team`. Správce zde založí projekt a přidá uživatele. Čtenář uvidí přidělené projekty a jejich úkoly. Editor navíc může upravit popis projektu. Dva editoři mohou otevřít stejnou revizi. Pozdější pokus uložit zastaralou změnu vyžaduje znovu otevřít aktuální verzi.

Členství patří účtu, konkrétnímu projektu a jeho životnímu cyklu. Manažer může spravovat členy tohoto projektu. Projekce úkolu zveřejní jméno řešitele konkrétnímu členovi až se souhlasem správce CRM pro tuto osobu a projekt. Tuto pravomoc má v první verzi správce instance. Bez souhlasu se zobrazí „Assigned“. Po odebrání členství se současně odstraní jeho souhlasy. Kontrola příštího čtení i zápisu probíhá na serveru. Otevřená obrazovka obnovuje oprávnění a projekci úkolů v desetisekundovém intervalu.

Správce může jednotlivému členovi povolit stažení konkrétní přílohy. Povolení platí pro příslušný uzel, vazbu na soubor a schválené bajty. Další požadavek na stejnou adresu po změně obsahu nebo odebrání členství skončí bez vydání souboru. Podporovány jsou přílohy do 8 MiB na místním výchozím souborovém úložišti projektu.

Člen projektu může zobrazit názvy jeho uzlů typu workflow a proces. Jméno pochází z projektového uzlu. Tato projekce vydává jen typ a projektový popisek po stránkách po 50. Definice v katalogu, kroky procesu, konfigurace workflow a oprávnění ke spuštění mají samostatný rozsah.

Obě instance mohou výslovně zapnout přípravu a příjem balíčků. Autor osobního projektu na `/team` stáhne vybraný projekt a pod svým firemním účtem jej předloží správci cíle. Obsah se do přezkoumání ukládá v databázové karanténě. Správce vidí soupis souborů, velikosti, SHA-256, upozornění na skripty či neznámý obsah a odpovídající záznamy na cíli. Cíl porovná graf s inventurou. Zkontroluje rodiče a vazby uzlů, přílohy a skutečná přiřazení osob. Chybějící cíl vazby, cyklus rodičů nebo soubor bez vazby zabrání schválení projektu. Schválení vyžaduje aktuální revizi, výsledek skeneru a vypořádání nalezeného konfliktu. Projekt po schválení zůstává v karanténě a původní projekt se dá nadále upravovat.

Přenos řešitelů vyžaduje samostatný souhlas místního autora. Nese jméno, primární veřejný e-mail a aktuální primární firmu. Při stejném jménu nebo e-mailu uvidí správce cílové kandidáty a rozdíl firem. Může žádost vrátit nebo potvrdit oddělené uchování návrhu. Opětovné porovnání před uložením rozhodnutí zachytí mezitím změněného kandidáta. Soukromý kontakt, poznámka k přiřazení či přímá vazba na konkrétní afiliaci do tohoto rozsahu nespadají.

U workflow se porovnávají také SHA-256 nativního JSON definice na obou stranách. Zdroj uvádí otisk konkrétní místní revize a cíl spočítá vlastní otisk svého záznamu. Oba se mohou lišit i kvůli identifikátorům uvnitř definice. Tento údaj pomáhá správci rozpoznat odlišné verze. Schvalování dál váže rozhodnutí na skutečné bajty archivu, cílové kandidáty a samostatnou volbu vytvořit koncept.

## Nastavení hostitele

| Nastavení | Význam |
| --- | --- |
| `WebHost:Collaboration:Mode` | Výchozí `Personal`. Pro sdílení použít `Shared` na samostatné, nové databázi s vlastním úložištěm, adresářem control plane a ochranou klíčů. |
| `WebHost:Collaboration:InstanceId` a `ProfileId` | Trvalé GUID nasazení a skutečného cílového profilu. Při aktivaci se ověřuje zaregistrovaný režim, identita i fyzický kořen. Změna přepínače nepřemění existující osobní profil na firemní. |
| `Api:BootstrapAdmin:PasswordHash` | Správce musí mít podporovaný hash se současnou náročností. Tlačítko „Manage user accounts“ ve sdílené instanci otevírá stávající editor účtů, hesel a scopes. Oprávnění správce se kontroluje také při každé správní operaci. Správa účtů musí být povolena v konfiguraci. Pro volání správního API nakonfigurovat také autentizaci a autorizaci API. |
| `WebHost:Collaboration:OpenIdConnect` | Volitelná sekce s `Authority`, `ClientId`, `ClientSecret` a slovníkem `Accounts` mapujícím přesný OIDC `sub` na GUID interního účtu. Zaregistrovat HTTPS callback `/team/oidc-callback`. Pro interní certifikační autoritu lze přidat `TrustedRootCertificatePath`. |
| `WebHost:Collaboration:Transfers:Enabled` | Na osobním hostu zpřístupní volbu zdroje, na sdíleném karanténu a kontrolu. Člen potřebuje `api.transfers.submit`. Správce rozhoduje z jiné relace. |
| `WebHost:Collaboration:Transfers:LocalClamAvPort` | TCP port místního clamd. Nedostupný skener ponechá žádost ke kontrole. Nález vede k zamítnutí. |
| `WebHost:Collaboration:Transfers:EnableWorkflowDrafts` | Samostatný přepínač pro vytvoření soukromého konceptu z přezkoumané definice workflow. Pro každý požadavek na model se vybírá kompatibilní poskytovatel na cíli. |

Hesla, klíče a client secret patří do správy tajných údajů konkrétní instalace. Web používá HTTPS, antiforgery při přihlášení i odhlášení a zabezpečenou cookie odkazující na odvolatelnou relaci. Firemní účet se hledá podle ověřeného vydavatele a subjektu. Přístupové tokeny pro API mají vlastní ověření a scopes. Stávající projektové API osobního režimu zůstává u původního hostitele. Ve sdíleném režimu je pro týmové čtení a zápis vyčleněna skupina `/api/team/projects`.

## Rozsah a otevřené podmínky

| Oblast | Implementovaný výsledek | Podmínka pro další rozšíření |
| --- | --- | --- |
| P0–P2 · režim, identita a členství | Režim zaregistrovaný v PostgreSQL, heslo a OIDC v Blazoru, filtrované portfolio, role Reader / Editor / Manager, existující protokol revizí a opětovné ověření oprávnění pod projektovým zámkem. | V produkčním IDM samostatně změřit dobu do odebrání přístupu po deaktivaci u poskytovatele. |
| P3 · týmová práce | Popis projektu, souběžné úpravy, stránkované úkoly, kontextové zveřejnění jména osoby a odvolatelné čtení schválených příloh. | Zbývají úplný sdílený editor uzlů, další poskytovatelé úložiště, oznámení projektu a delegované spouštění workflow či procesu. Běžné osobní vstupy do těchto modulů jsou na sdíleném hostiteli uzavřené. |
| P4 · podání | Schéma manifestu v1, limit 8 MiB, nejvýše 8 žádostí jednoho autora a 32 celkem, sedmidenní retence, kontrola obsahu a rozhodnutí správce. Základní export podporuje 128 uzlů, 512 vazeb, 32 příloh z výchozího úložiště a 16 řešitelů. | Pro další druhy vazeb přidat vlastní výběr, validaci obsahu a kontrolu na cíli. Pro konkrétní nasazení kvalifikovat firemní signatury a jejich aktualizaci. |
| P5 · změna vlastníka projektu | Schválená revize je uložená na cíli. Zdroj může dále pracovat. | Chybí transakce vytvoření cílového projektu s grafem a členstvím, potvrzení mezi hostiteli, blokace všech zdrojových zápisů a přesměrování původního editoru. Původní `ProjectPackageService.ImportAllAsync` předpokládá neaktivní prázdný profil. Jeho použití pro převzetí ve firemní databázi by porušilo tuto podmínku. |
| P6 · workflow | Individuální návrh, porovnání identit, názvů a otisků, samostatný soukromý koncept a mapování modelů na cíli. Opakování po ztraceném potvrzení dohledá stejný koncept. | Publikace firemnímu publiku má vlastní oprávnění. Vnořené vazby na lokálního agenta či podworkflow vyžadují samostatný adaptér. |
| P7–P8 · závislosti a provoz | Výslovný souhlas s přenosem lidí, rozlišení kandidátů podle firmy, kontrola přiřazení v grafu a opětovné ověření kandidátů při rozhodnutí. | Zbývají zápis detailně vypořádaných osob a afiliací, grafy procesů, obnova nedokončeného převzetí projektu a provozní kvalifikace kombinovaných projektů. |

Pro dokončení P5 potřebuje cíl spolehlivě určit, která zdrojová instance smí potvrdit uzamčení vybraného životního cyklu. GUID v archivu může uvést kterýkoli předkladatel. Otevřené rozhodnutí je, zda správce ověří a spáruje identitu osobní instance při prvním předání, nebo ji musí registrovat předem. Na tuto důvěru naváže jednorázové potvrzení vázané na příjemce, konkrétní žádost a otisk schválených bajtů. Teprve transakce cíle vytvoří živý projekt, členství a trvalé potvrzení pro obnovu po výpadku.

## Reprodukce ověření

Testy `SharedWorkspaceBrowserTests` spouštějí běžící produkční web v konfiguraci Release, Chromium a oddělené databázové lease PostgreSQL. Osobní a sdílená instance používají různá jména hostitelů a samostatné klíče. Skutečný Keycloak se zapíná proměnnou `CANDOITALL_TESTS_KEYCLOAK=1`. Entra má vlastní HTTPS simulátor discovery, autorizace a výměny kódu. Test ověřuje také zamítnutí druhého subjektu se stejným přihlašovacím jménem. Sestavení, migrace a PostgreSQL používají [repozitářový postup](../../../docs/testing.md).

Skener lze při lokálním vývoji zastoupit TCP testovacím serverem. Při nastavení `CANDOITALL_TESTS_CLAMD_PORT` stejný test ověří formát INSTREAM, otisk přeneseného archivu a předá původní bajty skutečnému loopback démonu ClamAV. Kvalifikační běh používá ClamAV 1.4.7, rozbalování archivu a vlastní neškodnou signaturu pro řetězec `CanDoItAllFixtureMarkerForScanner`. V souboru `fixture.ndb` má záznam tvar `CanDoItAllFixture:0:*:<hexadecimální ASCII bajty řetězce>`. Tím lze opakovat přijetí čistého projektu a odmítnutí jiného archivu s nálezem uvnitř ZIP. [Kontejner ClamAV](https://docs.clamav.net/manual/Installing/Docker.html) · [Formát NDB](https://docs.clamav.net/manual/Signatures/ExtendedSignatures.html)
