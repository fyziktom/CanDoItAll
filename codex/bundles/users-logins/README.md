# Uživatelé, sdílené projekty a přenos mezi instancemi

Architektonická analýza hlavního CanDoItAll k 8. prosinci 2026. Výchozí revize větve `users-logins` je `42e826806b9423e720ab8e1513854ae185dc150f`. Popsané změny jsou návrhy k rozhodnutí.

## Doporučení

**Nový týmový projekt zakládat přímo na sdílené instanci.** Člen týmu může mít vlastní CanDoItAll pro osobní práci. Týmový projekt otevírá v prohlížeči na serveru pod svým firemním účtem. V lokální aplikaci stačí odkaz „Otevřít sdílený projekt“. Server zůstává jediným místem, které přijímá změny projektu, spouští jeho automatizace a rozhoduje o přístupu. Tento způsob práce má hodnotu ještě před vývojem přenosu.

**Pro rozpracovaný lokální projekt doporučuji jednorázové předání.** Uživatel předem vidí, co se přenese, co musí spárovat a co přenos blokuje. Po potvrzeném převzetí se z původní položky stane odkaz na firemní projekt. Dostupnost sítě je pak podmínkou další práce na něm. U různých lokálních kopií by odebrání práv zastavilo pouze další přenosy. Obsah, který už někdo obdržel, má nadále k dispozici.

**Čtení projektu má zahrnout jen údaje potřebné k pochopení jeho vazeb.** Externista může na úkolu vidět schválené zobrazované jméno řešitelky. Otevření její CRM karty, výběr další osoby, čtení projektové přílohy a spuštění navázaného procesu jsou samostatná rozhodnutí. Plošné `api.crm-hr.read` by kvůli jedinému jménu zpřístupnilo i samostatné čtecí operace CRM/HR. Pro sdílení je potřeba omezit současně operaci, konkrétní projekt a rozsah vydaných dat.

Základ už existuje. HTTP API má účty, přihlášení a odvolatelné relace. V hlavním Blazoru chybí odpovídající přihlášení pro celý web a u portfolia chybí výběr projektů podle členství člověka. Dnešní projektový balíček zase předpokládá přenos všech projektů do neaktivního profilu bez projektových dat. Tyto rozdíly určují rozsah práce. [Zjištění a zdroje v repozitáři](01-soucasny-stav.md)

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
| 1. Volitelný sdílený režim | Přihlášený čtenář otevře povolený projekt. Sdílený host zpřístupňuje pouze prověřené stránky a služby. Lokální instalace může dál fungovat samostatně | Dva účty se stejným právem ke čtení projektů, každý s jiným členstvím, dostanou různá portfolia. Stejné omezení platí v HTML při prvním načtení, po připojení Blazoru, na přímé adrese i v HTTP API |
| 2. Týmová editace | Dva členové upraví projekt na jednom serveru. Úkol zobrazí povolený údaj o řešiteli, souborový přístup respektuje členství | Při souběhu se zachová existující ochrana změn. Odebrání členství zasáhne otevřený editor, oznámení i dříve vydaný přístup k souboru. Skryté vazby přežijí uložení jiného pole úkolu |
| 3. Předání jednoduchého projektu | Lokální projekt s podporovanými uzly a soubory lze přidat do obsazené sdílené instance | Výpadek po převzetí vytvoří přesně jeden cílový projekt. Původní editor, API ani automatizace už do originálu nezapíší. Jiný projekt na obou stranách zůstane použitelný |
| 4. Složené projekty a automatizace | Přibudou potvrzená mapování CRM a verzí workflow/procesů, následně explicitní oprávnění ke spuštění | Shoda jména nespojí dvě osoby. Import sám nespustí úlohu. Změna cílové definice nebo odebrání práva mezi přípravou a spuštěním vede k novému rozhodnutí |

Kroky 3 a 4 mohou mít odlišné pořadí podle prvních zákazníků. Tým zakládající projekty na serveru může potřebovat spouštění procesů dříve než přenos. Neznámá povinná závislost má v každé etapě skončit srozumitelným odmítnutím a zachováním zdroje. Podrobné podmínky jsou v [návrhu přístupu](02-pristup-k-projektum.md) a v [návrhu předání projektu](03-transport-projektu.md).

Při pozdější implementaci sestavit dotčené produkční projekty v běžné konfiguraci Release. Stávající chování relací lze ověřit přes `dotnet test tests/Solutions/CanDoItAll.Tests.Integration.slnx -c Release --list-tests --filter "FullyQualifiedName~ApiUserSessionIntegrationTests" /m:1` a po ověření počtu stejným filtrem s `--no-build --no-restore` místo `--list-tests`. Nové scénáře výše vyžadují také dva nezávislé prohlížečové kontexty a pro přenos dvě izolované instance. Změny zdrojů podléhají repozitářové kontrole `portability-static`. [Postup validace](../../../docs/testing.md#portability-static-gate)

## Rozhodnutí pro první nasazení

- **Komu se smějí ukázat jména řešitelů?** Doporučuji firemně určit, které osoby či projektové role lze zobrazit členům projektu a které také externistům. U ostatních postačí „Obsazená role“. Tuto volbu má vlastnit správce příslušných dat.
- **Potřebuje první zákazník firemní SSO?** Vnitrofiremní pilot může využít stávající účty. Pokud zákazník vyžaduje centrální vyřazení zaměstnance a vícefaktorové ověření spravované firmou, přesunul by se OpenID Connect do prvního kroku. Model projektových oprávnění funguje pro oba způsoby přihlášení.
- **Kolik původních lokálních dat má zůstat po předání?** Doporučuji zobrazovat jen přesun a odkaz. Retenci již existujících souborů a záloh musí firma rozhodnout samostatně. Předání samo nesmí smazat soubor, který využívá další lokální projekt.
- **Kdo má vlastnit dlouhé běhy?** Výchozí volbou je delegace konkrétního člověka. Pro nepřetržité firemní procesy má smysl výslovně schválená provozní identita s vlastním rozsahem, odpovědným správcem a možností zastavení.
