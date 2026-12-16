# Uživatelé, sdílené projekty a přenos mezi instancemi

Větev `users-logins`, 8. prosince 2026. Výchozí revize návrhu je `42e826806b9423e720ab8e1513854ae185dc150f`. Původní měření pochází z revize `36f36347f`. Rozsah sdílené instance popisuje [implementace a ověření](10-implementace-a-overeni.md). Pro přijímání balíčků platí [postup s adresným ticketem](11-adresne-tickety.md).

## Podklady pro implementaci

- [Přílohy, kalendář, plánovač a vyúčtování dvou projektů](24-prilohy-kalendar-a-uctovani.md)
- [Oprávnění, historie a náklady v obou režimech včetně ručního ověření](23-chaty-opravneni-a-spotreba.md)
- [Ruční nálezy ve struktuře projektu, Workforce a konverzacích](22-rucni-nalezy.md)

- [Pořadí prací, předpoklady a výstup každé etapy](plan/architecture-checkpoints.md)
- [Cílová architektura, datový model a transakce](architecture/01-csharp-boundary-map.md)
- [Dnešní vlastníci kódu a místa prvních změn](architecture/00-csharp-current-state-inventory.md) a [směr závislostí](architecture/02-csharp-dependency-direction.md)
- [Rozhodnutí o lokálním režimu, revokaci a předání](architecture/03-csharp-pattern-selection-records.md)
- [Plán testů, společná sestava dvou instancí a kritéria vydání](architecture/04-csharp-testability-plan.md)
- [Kontrola návrhu, pokrytí požadavků a podmínky pilotu](reviews/csharp-architecture-gate.md)

## Doporučení

**Nový týmový projekt zakládat přímo na sdílené instanci.** Člen týmu může mít vlastní CanDoItAll pro osobní práci. Týmový projekt otevírá v hlavním Blazoru pod svým účtem. Sdílený host může ověřovat heslo nebo použít OpenID Connect pro firemní Keycloak či Microsoft Entra ID. Členství a oprávnění spravuje CanDoItAll. V lokální aplikaci stačí odkaz „Otevřít sdílený projekt“. Server zůstává jediným místem, které přijímá změny projektu, spouští jeho automatizace a rozhoduje o přístupu. Tento způsob práce má hodnotu ještě před vývojem přenosu.

**Rozpracovaný projekt předat jednou, se souhlasem správce cíle.** Autor vybere projekt a před odesláním ověří, co může firmě vydat. Správce sdílené instance posoudí soubory, konflikty i budoucí členství. Po potvrzeném převzetí původní položka otevře firemní projekt. Dostupnost sítě je pak podmínkou další práce na něm. Odebrání přístupu zastaví další výdej dat. Dříve vydanou kopii na cizím počítači už server neodvolá.

**Stejný příjem návrhů využít k publikaci workflow.** Autor předloží konkrétní revizi včetně jejích závislostí. Správce ji může po kontrole přijmout jako soukromý koncept. Zveřejnění pro firemní publikum vyžaduje vlastní oprávnění. Autor může na lokální verzi dál pracovat.

**Čtení projektu má zahrnout jen údaje potřebné k pochopení jeho vazeb.** Externista může na úkolu vidět schválené zobrazované jméno řešitelky. Otevření její CRM karty, výběr další osoby, čtení projektové přílohy a spuštění navázaného procesu jsou samostatná rozhodnutí. Plošné `api.crm-hr.read` by kvůli jedinému jménu zpřístupnilo i samostatné čtecí operace CRM/HR. Pro sdílení je potřeba omezit současně operaci, konkrétní projekt a rozsah vydaných dat.

Základ už existuje. HTTP API má účty, přihlášení a odvolatelné relace. V hlavním Blazoru chybí odpovídající přihlášení pro celý web a u portfolia chybí výběr projektů podle členství člověka. Dnešní projektový balíček zase předpokládá přenos všech projektů do neaktivního profilu bez projektových dat. Tyto rozdíly určují rozsah práce. [Zjištění a zdroje v repozitáři](01-soucasny-stav.md)

**Lokální provoz musí mít vlastní cestu bez čtení účtů a členství.** Nejdřív rozlišit volajícího v nativním uložení a obnově práce. Pro Files oddělit úzký výběr projektu od načtení celého portfolia s CRM. Stav předání zůstává součástí životního cyklu i při práci offline. Výchozí výkon chráněného zápisu je změřený na této větvi. [Lokální režim a výsledky měření](08-lokalni-rezim-a-vykon.md) · [Rizika a pořadí refaktoringu](09-rizika-a-refaktoring.md)

## Kde najít podrobnosti

- [Standardní pracovní prostředí sdílených účtů – rozbor, uživatelské příběhy, návrh a akceptace](12-standardni-pracovni-prostredi.md)
- [Projektová oprávnění a editory](13-projektova-opravneni-a-editory.md)
- [Jeden editor a rozsah oprávnění](14-jeden-editor-a-rozsah-prav.md)

- [Současný stav API, Blazoru, účtů, práv agentů a exportu](01-soucasny-stav.md)
- [Projektová členství, práva k operacím a zobrazení navázaných dat](02-pristup-k-projektum.md)
- [Jednorázové předání projektu, řešení výpadku a původní lokální položka](03-transport-projektu.md)
- [Přihlášení do Blazoru přes Keycloak nebo Microsoft Entra ID](04-firemni-prihlaseni.md)
- [Příjem návrhu, obrazovka správce a kontrola importovaných souborů](05-schvalovani-prenosu.md)
- [Duplicity CRM, rozdílné revize definic a hranice C# modulů](06-konflikty-a-architektura.md)
- [Testovací strategie, pokrytí kombinací a podmínky pro vydání](07-testovaci-strategie.md)
- [Lokální a smíšený provoz, rozpočty režie a měření zápisu](08-lokalni-rezim-a-vykon.md)
- [Rizika podle částí kódu, způsob ověření a pořadí refaktoringu](09-rizika-a-refaktoring.md)

## Varianty práce

| Varianta | Co získá uživatel | Cena a podmínky | Doporučení |
| --- | --- | --- | --- |
| Projekt vznikne na sdíleném serveru | Okamžitá spolupráce, aktuální vazby na firemní data, odebrání přístupu na jednom místě | Připojení k serveru. Pro osobní práci má uživatel vlastní projekty | Výchozí cesta pro firmy |
| Existující projekt se jednou předá | Tým naváže na lokálně rozpracovanou strukturu a soubory | Inventura závislostí, souhlas s jejich vydáním a dohledatelný výsledek předání | Doplnit postupně podle podporovaných typů uzlů |
| Lokální aplikace přímo ovládá vzdálený projekt přes API | Jedno uživatelské prostředí, data stále spravuje server | Vzdálený kontrakt pro každý editor, soubory, události a obnovu spojení. Přímá volání služeb z dnešního Blazoru se tím sama nezpřístupní | Nejprve odkaz do sdíleného webu. Samostatný klient až podle poptávky |
| Obousměrná synchronizace s offline editací | Editace projektu i při delším výpadku | Konflikty struktur, souborů a navázaných objektů, rozdílné verze definic, trvalé lokální kopie po odebrání práv | Vyhradit případnému budoucímu požadavku na přesně vymezená offline data |

## Pořadí a podmínky pro vydání

| Krok | Nejmenší smysluplný výsledek | Co musí prokázat akceptace |
| --- | --- | --- |
| 1. Volitelný sdílený režim | Hlavní Blazor získá lokální relaci nad heslem nebo firemním OpenID Connect. Čtenář otevře projekt podle členství. Vlastní instalace může fungovat samostatně | Dva účty se stejnou rolí a různým členstvím dostanou různá portfolia v prvním HTML, v otevřeném Blazoru, na přímé adrese i v API. Keycloak a Entra ID projdou samostatnou kvalifikací |
| 2. Týmová editace | Dva členové upraví projekt na jednom serveru. Úkol zobrazí povolený údaj o řešiteli, souborový přístup respektuje členství | Při souběhu se zachová existující ochrana změn. Odebrání členství zasáhne otevřený editor, oznámení i dříve vydaný přístup k souboru. Skryté vazby přežijí uložení jiného pole úkolu |
| 3. Příjem jednoduchého projektu | Autor nahraje projekt s podporovanými uzly a soubory do karantény. Správce cíle zkontroluje seznam a schválí jeho přijetí do obsazené instance | Před schválením jsou projekt a soubory mimo sdílené portfolio. Po pádu vznikne přesně jeden cílový projekt. Původní editor, API i automatizace respektují stav předání |
| 4. Samostatné vydání workflow, poté další závislosti | Společná fronta přijme vybranou revizi workflow. CRM doplní párování s afiliací a Processes posouzení rolí, kroků a vnořených definic | Nová lokální úprava nezmění schválené firemní vydání. Stejný e-mail automaticky nesloučí osoby. Přijetí žádosti samo nespustí workflow ani proces |

Tým zakládající projekty přímo na serveru může potřebovat řízené spouštění procesů dříve než předání. Pro přenos doporučuji nejdříve ověřit jeden jednoduchý projekt a jedno samostatné workflow. Každý další typ závislosti musí umět své vazby vyjmenovat, navrhnout řešení konfliktu a doložit výsledek při výpadku. Neznámá povinná vazba předání zastaví a zdroj zůstane uživateli k dispozici.

Při pozdější implementaci sestavit dotčené produkční projekty v běžné konfiguraci Release. Stávající chování relací lze ověřit přes `dotnet test tests/Solutions/CanDoItAll.Tests.Integration.slnx -c Release --list-tests --filter "FullyQualifiedName~ApiUserSessionIntegrationTests" /m:1` a po ověření počtu stejným filtrem s `--no-build --no-restore` místo `--list-tests`. Nové scénáře výše vyžadují také dva nezávislé prohlížečové kontexty a pro přenos dvě izolované instance. Změny zdrojů podléhají repozitářové kontrole `portability-static`. [Postup validace](../../../docs/testing.md#portability-static-gate)

## Rozhodnutí pro první nasazení

- **Komu se smějí ukázat jména řešitelů?** Doporučuji firemně určit, které osoby či projektové role lze zobrazit členům projektu a které také externistům. U ostatních postačí „Obsazená role“. Tuto volbu má vlastnit správce příslušných dat.
- **S jakým IDM a za jak dlouho musí firma odebrat přístup?** Rozhraní pro přihlášení navrhnout pro OpenID Connect od první etapy. Pro konkrétního zákazníka ověřit jeho Keycloak realm nebo Entra tenant a požadovanou prodlevu při deaktivaci účtu. Tu samotné úspěšné přihlášení nezaručí. Projektová oprávnění zůstávají v CanDoItAll.
- **Kolik původních lokálních dat má zůstat po předání?** Doporučuji zobrazovat jen přesun a odkaz. Retenci již existujících souborů a záloh musí firma rozhodnout samostatně. Předání samo nesmí smazat soubor, který využívá další lokální projekt.
- **Kdo má vlastnit dlouhé běhy?** Výchozí volbou je delegace konkrétního člověka. Pro nepřetržité firemní procesy má smysl výslovně schválená provozní identita s vlastním rozsahem, odpovědným správcem a možností zastavení.
