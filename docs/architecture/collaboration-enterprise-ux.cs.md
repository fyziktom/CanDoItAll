# Collaboration pro podnikové týmy

**Nejčastější úkol je najít správnou diskusi, přečíst souvislosti a bezpečně odpovědět.** Už z hlavičky musí být jasné, komu se odpovídá. V největší části pracovní plochy zůstává rozhovor. Nástroje pro práci s jeho obsahem se otevírají až na vyžádání.

Dokument zachycuje výchozí stav k 31. 12. 2026 a cílovou podobu 85 scénářů pro velký desktop. Začíná [inventářem potřeb](#inventar), pokračuje [rozborem obrazovek](#obrazovky), [návrhem pracovní plochy](#plocha) a [návrhy po scénářích](#navrhy). Na konci jsou [vazby na původní zadání](#pokryti) a [postup ověření](#overeni).

<a id="inventar"></a>

## 1. Kdo co potřebuje

Zdrojem jsou [původních 51 poznámek](collaboration-conversations-plan.cs.md#uplnost), [rozdělení práce do E1–E9](collaboration-conversations-plan.cs.md#plan), [organizační diskuse](collaboration-ui-boundary.md), [soukromé konverzace](collaboration-private-conversations.md), [soukromé API](../private-conversation-api.md), kód a snímky obrazovek. Nad jejich rámec přidávám potřeby zaměstnanců, vedoucích směn, správců, podpory a integrátorů. Jde o návrh k ověření s budoucími uživateli. Četnost a závažnost dosud neměříme v provozu.

**Stav popisuje dosažitelnost výsledku dnes.** Navazující návrh ovládání a podmínky přijetí jsou cílové. Dostupná funkce může mít nevyhovující rozložení nebo vyžadovat oprávnění či konfiguraci. Počet scénářů nepředstavuje počet úspěšných testů.

| Stav | Scénářů | Význam |
|---|---:|---|
| Dostupné | 47 | Uvedený výsledek má v produktu konkrétní cestu. |
| Částečné | 15 | Část cesty funguje. U návrhu je uvedena mezera. |
| Chybí | 18 | Ucelenou cestu jsem v Collaboration nenašel. |
| Odložené | 5 | Před zavedením je třeba produktové rozhodnutí, ověření přínosu nebo nový bezpečnostní režim. |

**P0** chrání každodenní práci, správnost zápisu nebo citlivá data. **P1** pomáhá při souběžné práci více lidí a týmů. **P2** označuje výhled. Jde o navržené pořadí podle dopadu. Priorita žádnou funkci automaticky nepovoluje. Štítek „Podnik“ označuje doplněnou potřebu. Kódy M odkazují na poznámky a kódy E na etapy původního plánu.

### Mapa odpovědností

| Kdo | Co si potřebuje vyjasnit před akcí | Kdo rozhoduje |
|---|---|---|
| Operátor, vedoucí směny | Kdo již zprávu zpracoval a co je třeba předat další směně? | Organizační fronta má společný stav přečtení. Na sdíleném hostiteli ji otevírá správce nebo operátor splňující podmínky pro práci napříč projekty. |
| Zaměstnanec, vlastník skupiny, pozvaný | Kdo uvidí zprávu, odkdy má přístup a kdo může změnit členství? | Aktivní osobní relace ve sdíleném prostoru a konkrétní členství. Přispěvatel organizačního vlákna se nestává soukromým členem. |
| Projektový vedoucí, plánovač, obchodník | Mohu záznam otevřít a co se zveřejní mimo tuto skupinu? | Projekt, Workbench, CRM nebo vlastník běhu kontroluje zdroj i cíl. Čitelný doprovodný text už má publikum celé diskuse. |
| Žadatel a rádce | Radím, přijímám práci, nebo provádím formální rozhodnutí? | Odborná rada zůstává oddělená od oprávnění k akci v Processes. |
| Zadavatel práce agenta | Kdo dostane jaké podklady, kdo zaplatí a čí je výsledek? | Zvolená osobní služba, aktuální přidělení agenta či definice, skutečný rozsah schváleného vstupu a samostatná volba zveřejnění. |
| Podpora, správce dat, auditorka, integrátor | Jak vyšetřit chybu bez převzetí identity nebo skrytého rozšíření publika? | Diagnostické, provozní a integrační přístupy se posuzují jednotlivě. Administrace účtu sama neotevírá osobní obsah. |

### Seznam scénářů

Odkaz v prvním sloupci vede na konkrétní chování, výjimky a podmínku přijetí. Jeden scénář popisuje jeden ucelený uživatelský výsledek. Společné stavy jsou uvedeny jednou v oddílu 3.

| Oblast | Potřeby | Podrobnosti |
|---|---|---|
| Organizační schránka a předání směny | [O01–O10](#potreba-O01) | [Ovládání a ověření](#navrh-O01) |
| Soukromí, pozvánky a správa lidí | [S01–S10](#potreba-S01) | [Ovládání a ověření](#navrh-S01) |
| Každodenní čtení a psaní | [Z01–Z12](#potreba-Z01) | [Ovládání a ověření](#navrh-Z01) |
| Předání vazeb, dokumentů a kontextu | [P01–P08](#potreba-P01) | [Ovládání a ověření](#navrh-P01) |
| Znalosti, úkoly a výstupy projektu | [K01–K10](#potreba-K01) | [Ovládání a ověření](#navrh-K01) |
| Procesní rada a rozhodnutí | [R01–R04](#potreba-R01) | [Ovládání a ověření](#navrh-R01) |
| Agenti, soukromá historie a asistovaná práce | [A01–A12](#potreba-A01) | [Ovládání a ověření](#navrh-A01) |
| Hlas, schůzky a přístupnost zvuku | [H01–H03](#potreba-H01) | [Ovládání a ověření](#navrh-H01) |
| Archiv, osobní kopie a správa dat | [D01–D09](#potreba-D01) | [Ovládání a ověření](#navrh-D01) |
| Integrace, dohled a provoz | [I01–I07](#potreba-I01) | [Ovládání a ověření](#navrh-I01) |

#### O · Organizační schránka a předání směny

| ID | Potřeba a přínos | Stav | Priorita | Zdroj |
|---|---|---|---|---|
| <a id="potreba-O01"></a>[O01](#navrh-O01) | Jako vedoucí směny chci odlišit společnou frontu od své schránky, abych neodpověděl za tým soukromě. | Dostupné | P0 | E1 M07 M17 |
| <a id="potreba-O02"></a>[O02](#navrh-O02) | Jako operátor potřebuji rychle rozlišit nové podněty, všechna vlákna a eskalace. | Dostupné | P0 | E1 M19 M20 |
| <a id="potreba-O03"></a>[O03](#navrh-O03) | Jako dispečer chci založit oznámení nebo eskalaci se srozumitelným důvodem. | Dostupné | P0 | E1 M22 M47 |
| <a id="potreba-O04"></a>[O04](#navrh-O04) | Jako řešitel potřebuji přejít od upozornění ke zdrojové práci bez hledání podle jména. | Dostupné | P0 | E1 M16 M25 |
| <a id="potreba-O05"></a>[O05](#navrh-O05) | Jako operátor potřebuji odpovědět ve správném vlákně a odlišit druh záznamu. | Dostupné | P0 | E1 M21 M22 |
| <a id="potreba-O06"></a>[O06](#navrh-O06) | Jako člen směny chci vědět, kdy se přijatý podnět přestane ukazovat jako nový kolegům. | Dostupné | P0 | E1 M19 M21 |
| <a id="potreba-O07"></a>[O07](#navrh-O07) | Jako operátor chci bezpečně rozpoznat, zda se má práce uložila po výpadku. | Dostupné | P0 | E1 M18 |
| <a id="potreba-O08"></a>[O08](#navrh-O08) | Jako vedoucí potřebuji uzavřít vyřešené téma a zachovat možnost pozdější kontroly. | Částečné | P1 | E1 M22 |
| <a id="potreba-O09"></a>[O09](#navrh-O09) | Jako vedoucí potřebuji určit vlastníka, termín a zástup při předání směny. | Chybí | P1 | Podnik |
| <a id="potreba-O10"></a>[O10](#navrh-O10) | Jako koordinátor chci sloučit opakované signály stejné události a vysvětlit jejich původ. | Chybí | P1 | Podnik |

#### S · Soukromí, pozvánky a správa lidí

| ID | Potřeba a přínos | Stav | Priorita | Zdroj |
|---|---|---|---|---|
| <a id="potreba-S01"></a>[S01](#navrh-S01) | Jako zaměstnanec chci zahájit soukromý rozhovor s kolegou a navázat na minulou domluvu. | Dostupné | P0 | E2 M07 M11 |
| <a id="potreba-S02"></a>[S02](#navrh-S02) | Jako pracovník velké firmy potřebuji rozeznat dva kolegy stejného jména ještě před pozváním. | Částečné | P0 | E2 M11 M13 |
| <a id="potreba-S03"></a>[S03](#navrh-S03) | Jako vedoucí projektu chci přizvat konkrétní tým a předem ověřit seznam příjemců. | Dostupné | P0 | E2 M13 |
| <a id="potreba-S04"></a>[S04](#navrh-S04) | Jako pozvaná chci znát důsledek vstupu a mít možnost pozvání odmítnout. | Dostupné | P0 | E2 M13 |
| <a id="potreba-S05"></a>[S05](#navrh-S05) | Jako vlastník potřebuji zkontrolovat členy a odvolat pozvání nebo přístup. | Dostupné | P0 | E2 M13 |
| <a id="potreba-S06"></a>[S06](#navrh-S06) | Jako odcházející člen potřebuji odejít ze skupiny a znát dopad případného návratu. | Dostupné | P0 | E2 M13 |
| <a id="potreba-S07"></a>[S07](#navrh-S07) | Jako zaměstnanec chci mít jistotu, že na sdíleném počítači nezůstane přístup po změně účtu. | Dostupné | P0 | E2 M17 |
| <a id="potreba-S08"></a>[S08](#navrh-S08) | Jako vlastník skupiny chci před změnou pozice předat vlastnictví a upravit název týmu. | Chybí | P1 | Podnik |
| <a id="potreba-S09"></a>[S09](#navrh-S09) | Jako koordinátor chci spolupracovat s dodavatelem v předem omezeném prostoru. | Chybí | P1 | Podnik |
| <a id="potreba-S10"></a>[S10](#navrh-S10) | Jako školitel chci nováčkovi předat schválené starší podklady bez otevření celé minulosti. | Odložené | P2 | E2 M13 |

#### Z · Každodenní čtení a psaní

| ID | Potřeba a přínos | Stav | Priorita | Zdroj |
|---|---|---|---|---|
| <a id="potreba-Z01"></a>[Z01](#navrh-Z01) | Jako čtenář dlouhé diskuse chci vidět poslední zprávy, pokračovat do minulosti a neztratit řádek. | Dostupné | P0 | E1 E2 M19 M20 M21 |
| <a id="potreba-Z02"></a>[Z02](#navrh-Z02) | Jako kolegyně potřebuji otevřít přesné místo z výsledku hledání nebo odkazu. | Dostupné | P0 | E1 E2 M21 M36 |
| <a id="potreba-Z03"></a>[Z03](#navrh-Z03) | Jako člen více skupin chci rychle zjistit, co jsem ještě nečetl. | Dostupné | P0 | E2 M11 M13 M22 |
| <a id="potreba-Z04"></a>[Z04](#navrh-Z04) | Jako účastník potřebuji napsat delší odpověď, zkontrolovat adresáta a odeslat ji právě jednou. | Dostupné | P0 | E2 M11 M13 M22 |
| <a id="potreba-Z05"></a>[Z05](#navrh-Z05) | Jako vedoucí chci přepínat mezi rozpracovanými odpověďmi bez záměny obsahu. | Dostupné | P0 | E1 E2 M18 M21 |
| <a id="potreba-Z06"></a>[Z06](#navrh-Z06) | Jako uživatel s nestabilním připojením potřebuji odlišit čekající zprávu od potvrzené. | Částečné | P0 | E2 M18 |
| <a id="potreba-Z07"></a>[Z07](#navrh-Z07) | Jako operátor potřebuji pracovat celý den klávesnicí i s asistivní technologií. | Částečné | P0 | E1 E2 M22 |
| <a id="potreba-Z08"></a>[Z08](#navrh-Z08) | Jako člen rušného týmu chci odpovědět na konkrétní výrok a odkázat kolegu na jeho místo. | Chybí | P1 | Podnik |
| <a id="potreba-Z09"></a>[Z09](#navrh-Z09) | Jako zaměstnanec chci oslovit vybranou kolegyni a bez zahlcení potvrdit, že jsem informaci vzal na vědomí. | Chybí | P1 | Podnik |
| <a id="potreba-Z10"></a>[Z10](#navrh-Z10) | Jako účastník potřebuji opravit překlep nebo požádat o stažení omylem zveřejněných údajů. | Chybí | P1 | Podnik |
| <a id="potreba-Z11"></a>[Z11](#navrh-Z11) | Jako zaměstnanec chci připnout důležité rozhovory, uložit si zprávu a připomenout si ji později. | Chybí | P1 | Podnik |
| <a id="potreba-Z12"></a>[Z12](#navrh-Z12) | Jako pracovník na směny chci sledovat důležité změny a mimo službu dostávat jen povolené výjimky. | Částečné | P1 | E2 M22 |

#### P · Předání vazeb, dokumentů a kontextu

| ID | Potřeba a přínos | Stav | Priorita | Zdroj |
|---|---|---|---|---|
| <a id="potreba-P01"></a>[P01](#navrh-P01) | Jako člen projektu chci přidat odkaz bez nechtěného zveřejnění názvu nebo udělení práv. | Dostupné | P0 | E3 M16 M17 M25 M27 |
| <a id="potreba-P02"></a>[P02](#navrh-P02) | Jako projektant potřebuji otevřít přesný blok, uzel nebo úkol bez procházení stromu. | Dostupné | P0 | E3 M28 |
| <a id="potreba-P03"></a>[P03](#navrh-P03) | Jako plánovačka potřebuji rozlišit odkaz na celý harmonogram od odkazu na naplánovanou činnost. | Částečné | P1 | E3 M29 |
| <a id="potreba-P04"></a>[P04](#navrh-P04) | Jako obchodník chci sdílet konkrétní kontakt, firmu, příležitost nebo interakci. | Částečné | P1 | E3 M25 M30 |
| <a id="potreba-P05"></a>[P05](#navrh-P05) | Jako analytik chci rozlišit definici workflow a procesu od jejich jednotlivých běhů. | Částečné | P1 | E3 M31 M32 |
| <a id="potreba-P06"></a>[P06](#navrh-P06) | Jako pracovník projektu chci bezpečně přiložit místní dokument nebo obrázek. | Dostupné | P0 | E3 M26 |
| <a id="potreba-P07"></a>[P07](#navrh-P07) | Jako příjemce potřebuji bezpečně poznat soubor a otevřít jeho náhled. | Částečné | P1 | E3 M26 |
| <a id="potreba-P08"></a>[P08](#navrh-P08) | Jako kolega bez přístupu chci požádat vlastníka o zpřístupnění podkladu bez pátrání v adresáři. | Chybí | P1 | Podnik |

#### K · Znalosti, úkoly a výstupy projektu

| ID | Potřeba a přínos | Stav | Priorita | Zdroj |
|---|---|---|---|---|
| <a id="potreba-K01"></a>[K01](#navrh-K01) | Jako zapisovatel chci označit rozhodnutí v jedné zprávě nebo souvislém úseku. | Dostupné | P0 | E4 M36 M38 |
| <a id="potreba-K02"></a>[K02](#navrh-K02) | Jako technik chci přes tag najít staré rozhodnutí a dočíst okolní argumentaci. | Dostupné | P0 | E4 M36 M37 |
| <a id="potreba-K03"></a>[K03](#navrh-K03) | Jako správce slovníku potřebuji sjednotit varianty tagů a zachovat rozdílné odborné významy. | Částečné | P1 | E4 E7 M38 M39 |
| <a id="potreba-K04"></a>[K04](#navrh-K04) | Jako vedoucí znalostní báze chci připravit ověřený poznatek odděleně od celé diskuse. | Chybí | P1 | Podnik M37 |
| <a id="potreba-K05"></a>[K05](#navrh-K05) | Jako zaměstnanec potřebuji kromě tagů hledat text, autora, období, přílohy a rozhodnutí. | Chybí | P1 | Podnik |
| <a id="potreba-K06"></a>[K06](#navrh-K06) | Jako projektová manažerka chci z domluvy vytvořit skutečný úkol bez ztráty konceptu. | Dostupné | P0 | E4 M40 M41 |
| <a id="potreba-K07"></a>[K07](#navrh-K07) | Jako vedoucí chci z rozepsané věty nebo vybraných zpráv připravit zadání pro jiného řešitele. | Částečné | P1 | E4 E7 M41 |
| <a id="potreba-K08"></a>[K08](#navrh-K08) | Jako garant rozhodnutí chci převést výběr diskuse do čitelného projektového bloku. | Dostupné | P0 | E7 M42 M43 |
| <a id="potreba-K09"></a>[K09](#navrh-K09) | Jako autor struktury chci začít od konkrétní fáze či bloku a teprve pak vybrat diskusi. | Dostupné | P0 | E7 M42 M43 |
| <a id="potreba-K10"></a>[K10](#navrh-K10) | Jako metodik chci pro opakované souhrny předem daný postup s kontrolou a druhým schválením. | Odložené | P2 | E7 M44 |

#### R · Procesní rada a rozhodnutí

| ID | Potřeba a přínos | Stav | Priorita | Zdroj |
|---|---|---|---|---|
| <a id="potreba-R01"></a>[R01](#navrh-R01) | Jako operátor potřebuji požádat kolegu o radu k určitému vrácenému kroku procesu. | Dostupné | P0 | E5 M47 M48 |
| <a id="potreba-R02"></a>[R02](#navrh-R02) | Jako oslovený odborník chci odpovědět doporučením bez neúmyslného schválení. | Dostupné | P0 | E5 M47 M48 |
| <a id="potreba-R03"></a>[R03](#navrh-R03) | Jako žadatel potřebuji před rozhodnutím porovnat doporučení přímo u kroku. | Dostupné | P0 | E5 M48 |
| <a id="potreba-R04"></a>[R04](#navrh-R04) | Jako manažer procesu chci eskalovat i jiné typy překážek a hlídat převzetí týmem. | Částečné | P1 | E5 M47 M48 |

#### A · Agenti, soukromá historie a asistovaná práce

| ID | Potřeba a přínos | Stav | Priorita | Zdroj |
|---|---|---|---|---|
| <a id="potreba-A01"></a>[A01](#navrh-A01) | Jako uživatel chci pokračovat v osobním rozhovoru s agentem, aniž bych jej ukázal kolegům. | Dostupné | P0 | E6 M14 M33 |
| <a id="potreba-A02"></a>[A02](#navrh-A02) | Jako autor chci předat vybranou odpověď kolegovi jako upravitelný text. | Dostupné | P0 | E6 M33 M34 |
| <a id="potreba-A03"></a>[A03](#navrh-A03) | Jako autor potřebuji dát jedinému kolegovi odvolatelný náhled části rozhovoru. | Dostupné | P0 | E6 M33 M34 |
| <a id="potreba-A04"></a>[A04](#navrh-A04) | Jako příjemkyně potřebuji ověřit podklady a jako autorka potřebuji sdílení ukončit. | Dostupné | P0 | E6 M33 M34 |
| <a id="potreba-A05"></a>[A05](#navrh-A05) | Jako analytik potřebuji porovnat sdílený úsek s projektem, Ganttem nebo workflow v nové kartě. | Částečné | P1 | E6 M35 |
| <a id="potreba-A06"></a>[A06](#navrh-A06) | Jako zapisovatelka potřebuji dostat návrh souhrnu, tagu nebo názvu úkolu s kontrolou podkladů. | Dostupné | P0 | E7 M38 M41 M43 |
| <a id="potreba-A07"></a>[A07](#navrh-A07) | Jako autor chci porovnat názory více agentů a vědomě vybrat použitelnou odpověď. | Dostupné | P0 | E7 E8 M10 M49 M50 |
| <a id="potreba-A08"></a>[A08](#navrh-A08) | Jako člen pracovního týmu chci zapojit svého agenta a bezpečně porovnat návrhy s kolegy. | Částečné | P0 | E8 M12 M15 M49 M54 |
| <a id="potreba-A09"></a>[A09](#navrh-A09) | Jako zaměstnanec chci, aby několik rychlých vět nevyvolalo opakované placené požadavky. | Dostupné | P0 | E8 M50 M53 |
| <a id="potreba-A10"></a>[A10](#navrh-A10) | Jako specialista potřebuji zjistit, proč se mi nabízí určitý agent, a možnost nabídky vypnout. | Částečné | P1 | E8 M51 M54 |
| <a id="potreba-A11"></a>[A11](#navrh-A11) | Jako uživatel potřebuji ohodnotit vhodnost doporučení nezávisle na kvalitě hotové odpovědi. | Dostupné | P1 | E8 M52 |
| <a id="potreba-A12"></a>[A12](#navrh-A12) | Jako zadavatel potřebuji po ztrátě spojení ověřit stav žádosti a cenu bez další platby. | Dostupné | P0 | E7 E8 M18 |

#### H · Hlas, schůzky a přístupnost zvuku

| ID | Potřeba a přínos | Stav | Priorita | Zdroj |
|---|---|---|---|---|
| <a id="potreba-H01"></a>[H01](#navrh-H01) | Jako uživatel chci nadiktovat zprávu, opravit ji a sám ji odeslat. | Dostupné | P1 | E7 M04 M05 |
| <a id="potreba-H02"></a>[H02](#navrh-H02) | Jako člověk se zrakovým omezením chci přehrát jen zvolený text. | Dostupné | P1 | E7 M04 M05 |
| <a id="potreba-H03"></a>[H03](#navrh-H03) | Jako vedoucí chci svolat jednotlivce nebo skupinu k hovoru. | Odložené | P2 | Výhled M04 M06 |

#### D · Archiv, osobní kopie a správa dat

| ID | Potřeba a přínos | Stav | Priorita | Zdroj |
|---|---|---|---|---|
| <a id="potreba-D01"></a>[D01](#navrh-D01) | Jako účastník chci uklidit neaktivní konverzaci a vrátit se, až se ozve kolega. | Dostupné | P0 | E2 E9 M22 M23 |
| <a id="potreba-D02"></a>[D02](#navrh-D02) | Jako pracovník potřebuji stáhnout jednu nebo více vlastních konverzací pro předání podkladů. | Dostupné | P0 | E9 M23 |
| <a id="potreba-D03"></a>[D03](#navrh-D03) | Jako vlastník potřebuji zkontrolovat obsah přeneseného souboru před obnovením osobní kopie. | Dostupné | P0 | E9 M23 |
| <a id="potreba-D04"></a>[D04](#navrh-D04) | Jako vlastník kopie ji chci přesunout do koše, obnovit nebo trvale odstranit. | Dostupné | P0 | E9 M23 |
| <a id="potreba-D05"></a>[D05](#navrh-D05) | Jako správce informací potřebuji určit uchování původních dat a řídit úplné odstranění. | Chybí | P0 | Podnik M23 |
| <a id="potreba-D06"></a>[D06](#navrh-D06) | Jako pověřená auditorka potřebuji vyšetřit sdílení bez běžného přístupu k soukromým textům. | Chybí | P1 | Podnik M18 |
| <a id="potreba-D07"></a>[D07](#navrh-D07) | Jako bezpečnostní správce potřebuji omezit předání důvěrných dat externímu modelu či do souboru. | Chybí | P0 | Podnik |
| <a id="potreba-D08"></a>[D08](#navrh-D08) | Jako vedoucí oddělení potřebuji zavést a ukončit účty bez úniku týmové práce. | Chybí | P1 | Podnik |
| <a id="potreba-D09"></a>[D09](#navrh-D09) | Jako člen citlivého týmu chci před prvním příspěvkem znát dostupnost koncového šifrování a omezení služeb. | Odložené | P2 | Výhled M45 M46 |

#### I · Integrace, dohled a provoz

| ID | Potřeba a přínos | Stav | Priorita | Zdroj |
|---|---|---|---|---|
| <a id="potreba-I01"></a>[I01](#navrh-I01) | Jako správce integrací potřebuji přidělit jen nezbytná práva aktivnímu uživateli. | Dostupné | P0 | E9 M24 |
| <a id="potreba-I02"></a>[I02](#navrh-I02) | Jako autor podnikové aplikace chci procházet vlastní schránku a odeslat zprávu bez duplicit. | Dostupné | P0 | E9 M24 |
| <a id="potreba-I03"></a>[I03](#navrh-I03) | Jako uživatel dalšího klienta chci po přerušení spojení bezpečně navázat na poslední událost. | Dostupné | P0 | E9 M19 M24 |
| <a id="potreba-I04"></a>[I04](#navrh-I04) | Jako správce provozu chci zjistit, proč se nedoručuje událost nebo roste spotřeba. | Chybí | P1 | Podnik M18 |
| <a id="potreba-I05"></a>[I05](#navrh-I05) | Jako pracovnice chci nahlásit obtěžování nebo nevyžádanou komunikaci a znát další postup. | Chybí | P1 | Podnik |
| <a id="potreba-I06"></a>[I06](#navrh-I06) | Jako operátor chci jednou přijímat zprávy z externí sítě bez smíchání s ověřenými účty. | Odložené | P2 | Výhled M08 M09 |
| <a id="potreba-I07"></a>[I07](#navrh-I07) | Jako vedoucí více týmů potřebuji dlouhodobý pracovní prostor pro témata s řízeným členstvím. | Chybí | P1 | Podnik |

<a id="obrazovky"></a>

## 2. Co zabíralo místo před úpravou

Výchozí snímky z běhů Playwright v `output/playwright/collaboration-review` jsou lokální pracovní podklady. Názvy níže určují stav scénáře před úpravou. Při novém běhu se mohou přepsat. Souřadnice jsou orientační odečet v pixelech od horní hrany okna.

| Výchozí snímek | Pozorování | Rozhodnutí a dopad |
|---|---|---|
| `private-conversation.png`, 1920 × 1080 | Dvě krátké zprávy zabírají dvě široké karty mezi y ≈ 272 a 572. U každé je velké tlačítko Tag. Samotný editor a nástroje zabírají přibližně dalších 320 px. Pod Odeslat jsou tři řádky akcí, ve dvou je jediná volba. | Krátká zpráva má šířku podle obsahu. Tag i odkaz patří do bubliny. Jeden řádek pro psaní, ostatní nástroje vedle rozhovoru. Dvě zprávy ve vzorku neprokazují kapacitu dlouhého přepisu. |
| `private-live-agents.png`, 1680 × 1050 | Po otevření nástroje je horní část konverzace odrolovaná. Dvě výsledkové oblasti začínají až za editorem, sedmi volbami a výběrem agenta. Technické ID zabírá samostatný řádek. | Název, stav, použitelný výsledek a cena mají přednost před diagnostikou. Panel má vlastní posun. Na původní text i pole pro odpověď se lze podívat bez zavírání výsledku. |
| `private-live-summary.png`, 1280 × 720 | V zachycené poloze zabírá formulář celou viditelnou výšku a ze seznamu i zpráv zmizí kontext. | Snímek vysvětluje problém dlouhých formulářů. Pro velký desktop držet vedle návrhu viditelné zdrojové zprávy i název cíle. Menší okno zde neurčuje samostatný produktový režim. |
| `production-initial.png`, 1600 × 1000 | Dvě prázdné oblasti vpravo říkají totéž. Nulové počty se opakují, stav přenosu nevede k žádnému úkolu. | Jeden prázdný detail, jedna další užitečná volba. Provozní stav zobrazit pouze při problému. |
| `production-deep-link.png` a `production-history-link.png`, 1600 × 1000 | Nad zprávami jsou název, řádek tří karet a vysvětlení přepisu. U 10 001 zpráv začíná oblast čtení až u y ≈ 534. V hledaném místě jsou plně vidět jen tři sousední krátké zprávy. Pole pro odpověď je mimo výřez. | Sloučit identitu a stav do záhlaví vlákna. Počty přispěvatelů a kontext přesunout na jeden řádek. Zaměřit odkazovanou zprávu přímo v přepisu se souvislostmi a trvale dostupným editorem. |
| `production-retained-reply.png`, 1600 × 1000 | Úspěch je v horní větě i v oznámení překrývajícím koncept. Dlouhý formulář založení zaplnil levou stranu. | Úspěch oznámit jednou u akce. Trvalý důvod výběru mimo filtr nechat u vlákna. Založení držet odděleně od odpovědi. |
| `sandbox-closed.png`, 1600 × 1000 | Ve scénáři uzavřeného vlákna zůstává velký formulář s neaktivními poli. | Klidový stav „Uzavřeno“ má vysvětlit další možnosti. Pokud existuje koncept, zpřístupnit kopírování a vymazání. Scénář ze sandboxu slouží k ověření stavu editoru. |

### Co se změnilo v aplikaci

Srovnání používá Chromium při běžném zvětšení, ve světlém motivu se sbaleným hlavním menu a se stejnými syntetickými vstupy. Rozměry jsou odečtené ze snímků. Výška plochy pro čtení zahrnuje i volné místo nad krátkou konverzací. U dlouhého vlákna počítáme pouze úplné zprávy včetně autora.

| Scénář a snímek | Před úpravou | Po úpravě |
|---|---|---|
| [O02](#navrh-O02), [O05](#navrh-O05) · `production-history-tail.png` · 1600 × 1000 | Na konci vlákna s 10 000 krátkými zprávami jsou vidět tři celé příspěvky. Odpověď je pod oknem. | Vidět je devět celých příspěvků, od 9992 do 10 000. Druh odpovědi, text, vymazání i odeslání jsou v jedné řadě. Historie začíná kolem y ≈ 264. |
| [Z04](#navrh-Z04), [K01](#navrh-K01), [K02](#navrh-K02) · `private-conversation.png` · 1920 × 1080 | Zprávy se štítkem mají k dispozici přibližně 300 px výšky. | Pro čtení je k dispozici přibližně 790 px. Štítek otevře hledání. Ikona u zprávy otevře označení jedné zprávy nebo souvislého rozsahu. Pod odpovědí nezůstal žádný řádek tlačítek. |
| [P04](#navrh-P04), [K06](#navrh-K06), [K08](#navrh-K08) · `private-contact.png`, `private-task.png`, `private-summary.png` · 1920 × 1080 | Nástroje pod ostatními akcemi soupeří s přepisem o výšku. | Uživatel si při hledání odkazu vybere typ zdroje. Změna zdroje zruší předešlé výsledky. Úkol a souhrn se otevírají po jednom vedle zpráv. Jméno adresáta i editor zůstávají vidět. |

U [porovnání dvou agentů](#navrh-A07) ukazuje `private-live-agents.png` při 1680 × 1080 obě odpovědi, jejich původ, využití tokenů a možnost převzetí do konceptu vedle původních zpráv. Identifikátor žádosti se rozbalí na vyžádání. Při živém ověření dostali agenti OpenAI GPT-6 Luna a Ollama qwen3:4b ke zpracování pouze schválený výběr ze syntetické konverzace. Pro ověření zobrazení nákladů slouží testovací ceník. U lokálního modelu bez sazby se zobrazuje nedostupná cena.

Soukromý chat rozlišuje vlastní a přijaté zprávy podle účtu. Organizační přepis poskytuje jméno autora. Podle shody jmen nelze bezpečně poznat vlastní příspěvek, proto se zde všechny zprávy řadí k levému okraji a nesou iniciály i jméno.

<a id="plocha"></a>

## 3. Pracovní plocha pro velký desktop

**Základem je klidný rozhovor uvnitř pracovního okna.** Vlevo se rozhoduje, s kým pracovat. Uprostřed se čte a odpovídá. Vpravo se podle potřeby kontrolují podklady a provádějí samostatné operace. Navigační cesty a pravidla přístupu zůstávají rozdílná pro `/collaboration` a `/conversations`.

### Soukromá konverzace

```text
Konverzace                                                        + Nová    Obnovit
┌──────────────────────────┬────────────────────────────────────────┬───────────────┐
│ Doručené  Archiv  Hledat │ Tým dodávky · 4 členové      Členové ⋯ │ Nástroje      │
│                          ├────────────────────────────────────────┤               │
│ Tým dodávky       2 nové │ Pavla   9.24                           │ Soubor        │
│ Jana                9.15 │ ┌──────────────────────────────────┐   │ Hlas          │
│ Kontrola          Pozvání│ │ Platí úterní termín?             │   │ Úkol          │
│                          │ │ #termín    Otevřít úkol          │   │ Revize        │
│                          │ └──────────────────────────────────┘   │ Agenti        │
│                          │                         Vy   9.27      │ Sdílení       │
│                          │                ┌────────────────────┐  │ Přenosy       │
│                          │                │ Ano, do 14 hodin.  │  │               │
│                          │                └────────────────────┘  │               │
│                          │                                        │               │
│                          ├────────────────────────────────────────┤               │
│                          │ Odkaz     Napsat zprávu…       Odeslat │               │
└──────────────────────────┴────────────────────────────────────────┴───────────────┘
```

Pravý svislý pruh má krátké popisky i ikony. Soubor a hlas slouží při psaní, úkol a revize převádějí domluvu do práce. Následují agenti, správa sdílení a přenosy. Rada se objeví jen při platné procesní žádosti. Název, členství i rozepsaný text zůstanou při práci s nástrojem viditelné.

- **Vedle přepisu** se otevře vždy jeden pracovní panel s vlastním názvem, posunem a možností zavření. Vybraný nástroj má viditelný i programově čitelný stav. U operace s dopadem mimo rozhovor se odděluje kontrola od potvrzení.
- **Dialog** slouží k výběru členů, přidání tagu a výběru cíle odkazu z editoru. Soubor a přenosy mají vlastní dialog s kontrolou dopadu. Po zavření se obnoví původní fokus. Nerozbalovat další formulář pod editorem.
- **Tag uvnitř bubliny** je přímo ovladatelný. Aktivace otevře výsledky pro daný tag. Ikona štítku vedle času označuje přidání tagu ke zprávě či úseku. Jde o dvě různé akce s odlišnými přístupnými názvy.

### Organizační diskuse

```text
Spolupráce · organizační fronta                             Plánovač   Obnovit
┌────────────────────────────────┬─────────────────────────────────────────────┐
│ Doručené   Vlákna   Eskalace   │ Kontrola dodávky  ·  Eskalace  ·  Otevřeno  │
│ Jen nepřečtené     + Nová      │ Zdroj  2 autoři    Označit přečtené pro tým │
├────────────────────────────────┼─────────────────────────────────────────────┤
│ Kontrola dodávky       2 nové  │ Pracovník směny     8.12                    │
│ Čeká na podklady               │ Podklady potřebujeme nejpozději do 10 hodin.│
│                                │                                             │
│ Potvrzení expedice       7.35  │ Operátorka         8.14                     │
│                                │ Ověřuji dostupnost.                         │
│                                ├─────────────────────────────────────────────┤
│                                │ Druh zprávy   Odpovědět…   Přidat odpověď   │
└────────────────────────────────┴─────────────────────────────────────────────┘
```

Zarovnání zprávy vpravo vyžaduje spolehlivou informaci „moje“. U organizačních záznamů bez tohoto údaje zarovnat příspěvky vlevo a zachovat autora, typ a čas. Shoda zobrazeného jména ani druh „uživatel“ k určení identity nestačí.

### Rozměry a hierarchie

Jde o návrhové cíle pro kontrolu výsledku. Záměrně ponechávají prostor pro skutečné rozměry společných komponent.

| Oblast | Výchozí cíl | Chování v obtížném stavu |
|---|---|---|
| Pracovní okno | Posuzovat 1600 × 1000 a 1920 × 1080 při běžném zvětšení, se skutečnou horní a boční navigací. Využít zbývající výšku. | Při zvětšení písma se nejprve zkrátí vedlejší popisky a méně časté akce se přesunou do nabídky. Zachovat čitelná jména a ovládání klávesnicí. |
| Seznam | Přibližně 320–380 px. Jednoznačný výběr, iniciály, jméno, čas a jeden stav. Dva řádky na položku, doplňkové údaje až po otevření. | Dlouhý název lze přečíst i klávesnicí. Pozvánka nikdy nepoužije tělo zprávy jako náhled. Posun levé části nemění čtenou zprávu. |
| Záhlaví | Název, informace o publiku a hlavní akce v přibližně 56–76 px. Stav uvést jednou. | Při konfliktu zobrazit důvod a jedinou bezpečnou další akci. Nezmenšovat text zpráv kvůli stavovým štítkům. |
| Přepis | Při zavřených nástrojích a jednořádkovém konceptu cíl alespoň 65 % viditelné výšky detailu. Přepis vyplní i krátkou konverzaci. | Měřit skutečnou plochu pro čtení uvnitř detailu po odečtení překryvů. Žádný druhý svislý posun celé stránky kvůli historii. |
| Zpráva | Krátká bublina obepíná obsah. U souvislého textu preferovat řádek přibližně 65–85 znaků. Uvnitř držet autora, čas, text, oprávněné odkazy a malé tagy. | Dlouhý identifikátor zalomit. Další tagy sbalit pod „Další (n)“. Akce dostupné i při fokusu. Přidání akce při najetí nesmí posunout sousední zprávy. |
| Editor | Jedna horizontální řada s přidáním odkazu, textem a primární akcí. Mazání konceptu až po úpravě. Další nástroje mimo spodní hranu. | Při více řádcích omezit růst editoru a zachovat čitelný přepis. Přiložený odkaz, diktování nebo nejistý zápis mohou přidat jeden účelový řádek. |
| Vedlejší práce | V klidu úzký sloupec pojmenovaných nástrojů vpravo. Otevřený panel přibližně 340–440 px podle obsahu. | Odchod od neukončené operace výslovně řešit. Okno si pamatuje vybranou zprávu. Po zavření vrátit fokus na spouštěč a zachovat koncept. |

Vzhled navazuje na [bublinu](../../src/UI/CanDoItAll.Conversations.Components/ConversationMessageBubble.razor) a [kompaktní editor plovoucích chatů](../../src/UI/CanDoItAll.Conversations.Components/ConversationComposer.razor). Sdílené vizuální principy nezavádějí pro lidskou zprávu role modelu, formátování odpovědi agenta ani simulaci průběžného generování. Používat stávající písmo, barvy tématu a pojmenované ovládací prvky. Jedna barva zvýrazní výběr a hlavní akci. Varování a destruktivní operace mají vlastní text a symbol.

### Pravidla společná všem scénářům

| Situace | Odezva a bezpečný další krok |
|---|---|
| První návštěva | Jedna prázdná plocha s vysvětlením a relevantní volbou. V soukromé schránce bez výběru se automaticky neotevře cizí poslední detail. V organizační frontě respektovat výběr určený relací stránky. |
| Probíhá čtení | Zachovat stabilní rozměry a oznámit načítání. Při přepnutí okamžitě skrýt obsah předchozí konverzace. Opožděný výsledek nesmí nahradit novou volbu. |
| Prázdný filtr nebo nedostupná služba | U prázdného filtru „Zrušit filtr“. Při chybě „Načíst znovu“. Nedostupný model, hlas či adresář nemají zablokovat dostupné psaní. |
| Ukládání a nejistota | Uzamknout jen související příkaz. Rozlišit neprovedený, nejasný a potvrzený zápis. Po úspěchu s chybou obnovení opakovat pouze čtení. U externího účinku ověřit výsledek u vlastníka. |
| Odepřený přístup | Odstranit chráněný obsah i odvozené náhledy. Pro cizí a zaniklý objekt použít stejnou neutrální odpověď. Podpora dostane údaj o operaci bez textu zprávy. |
| Přístupnost | Tab prochází logickým pořadím. Enter aktivuje vybranou akci, v editoru respektuje aktuální nastavení. Escape zavírá nejvyšší vrstvu. Čas má i plný údaj. Novinky oznámit bez přesunu fokusu. |
| Změna publika | Před předáním souboru, výňatku, cíle, exportu nebo podkladů k modelu uvést příjemce a rozsah. Dopad vysvětlit ještě před akcí. Odvolatelný odkaz a vlastní kopie textu mají odlišný význam. |

<a id="navrhy"></a>

## 4. UX, UI a podmínky přijetí po scénářích

Každý řádek spojuje návrh viditelného ovládání a způsob, jak ověřit výsledek. Odkaz vede zpět k potřebě a jejímu aktuálnímu stavu. U nedostupných scénářů jsou akce návrhem do budoucna. V běžné aplikaci je nezobrazovat jako funkční.

### O · Organizační schránka a předání směny

| ID | Průchod a rozhraní | Ověřitelný výsledek |
|---|---|---|
| <a id="navrh-O01"></a>[O01](#potreba-O01) | V navigaci oddělit Organizační diskuse a Konverzace. V první hlavičce vyznačit „Sdíleno s operátory“. Počet nepřečtených uvést u správné položky. | Účet s oběma přístupy vidí dva nezávislé stavy. Běžný člen neotevře organizační URL a správce bez osobní relace nepřečte soukromé zprávy. |
| <a id="navrh-O02"></a>[O02](#potreba-O02) | Vlevo tři záložky s počty. V doručených přepínač „Jen nepřečtené“. Řádek ukazuje předmět, stáří a krátký náhled či kontext. Zvláštní označení má jen eskalace, stav a nové zprávy. | Po vyřízení poslední položky filtr ukáže „Vše přečteno“ a akci „Zobrazit vše“. Při chybě zůstane viditelná možnost opakovat načtení. |
| <a id="navrh-O03"></a>[O03](#potreba-O03) | „Nová položka“ otevře formulář s jediným výběrem druhu, předmětem a první zprávou. Kontext a interní cesta jsou rozbalitelné. Před akcí označit příjemce jako organizační frontu. | Neplatný vstup označí konkrétní pole. Uložená eskalace se objeví i v eskalacích. Nejasný výsledek zamkne opakované vytvoření do kontroly historie. |
| <a id="navrh-O04"></a>[O04](#potreba-O04) | Zobrazit kontext v řádku pod předmětem. Nabídnout „Otevřít zdroj“ jen pro platný cíl. Kalendář plánovače ponechat jako samostatnou akci prostředí. | U vlákna bez cesty zůstane popis. Chybějící oprávnění nedovolí otevřít chráněný cíl. Návrat zachová přesné vlákno. |
| <a id="navrh-O05"></a>[O05](#potreba-O05) | Editor pevně pod přepisem. Druh zprávy v jednom kompaktním výběru vedle „Přidat odpověď“. Jméno určuje relace. Druh systémového záznamu nesmí činit z člověka systémového původce. | Po návratu A → B → A se vrátí správný koncept i druh. Pozdní výsledek v A nevymaže rozepsanou odpověď B. |
| <a id="navrh-O06"></a>[O06](#potreba-O06) | U konce přepisu uvést „Označit vlákno za přečtené pro tým“. Ve starší části nabídnout nejdříve skok na konec. Odlišit potvrzení přečtení od vyřešení incidentu. | Pokud před zápisem přijde nová zpráva, zůstane nepřečtená. Odpověď z částečného okna nesmí potvrdit neviděný konec. |
| <a id="navrh-O07"></a>[O07](#potreba-O07) | U formuláře rozlišit „Uloženo, obnovit seznam“ a „Výsledek neznámý, zkontrolovat vlákna“. U druhého ponechat text jen ke kontrole a oddělit nový koncept. | Opakování po potvrzeném uložení provede pouze čtení. Po nejasném výsledku nevznikne druhá zpráva automaticky ani změnou záložky. |
| <a id="navrh-O08"></a>[O08](#potreba-O08) | Dnes lze číst uzavřená vlákna. Pro doplnění nabídnout oprávněnému vedoucímu „Uzavřít“ s důvodem a samostatné „Znovu otevřít“. Stav u názvu, koncept ke kopírování nebo smazání. | Při uzavření z jiné karty se odpověď neodešle. Kopie konceptu je dostupná jen původnímu autorovi. Změny stavu mají viditelného autora a čas. |
| <a id="navrh-O09"></a>[O09](#potreba-O09) | Detail eskalace doplnit o „Převzít“, „Předat“ a termín s časovým pásmem. Ve frontě ukázat řešitele, čekání a překročení termínu textem. Převzetí nesmí udělit práva procesu. | Při souběžném převzetí uspěje jeden operátor, druhý uvidí aktuální stav. Odchod zaměstnance zanechá dohledatelnou nepřidělenou položku. |
| <a id="navrh-O10"></a>[O10](#potreba-O10) | Nabídnout „Související výskyty“ se zdrojem, časem a odkazem. Automaticky spojovat jen opakování téhož identifikátoru události. Ruční vazbu mezi incidenty lze zrušit. | Dva běhy se shodným jménem zůstanou oddělené. Opakovaný signál téže události nezahlcuje frontu a původní záznam zůstává dohledatelný. |

### S · Soukromí, pozvánky a správa lidí

| ID | Průchod a rozhraní | Ověřitelný výsledek |
|---|---|---|
| <a id="navrh-S01"></a>[S01](#potreba-S01) | „Nová konverzace“ otevře hledání kolegů. Výběr jednoho jména ukáže jednoznačné „Otevřít rozhovor“. Při výpadku adresáře ponechat čtení existujících rozhovorů. | Když oba kolegové začnou současně, otevřou jedinou konverzaci. Třetí účet se znalostí odkazu neobdrží ani její název. |
| <a id="navrh-S02"></a>[S02](#potreba-S02) | Dnes se hledá podle zobrazovaného jména. Doplnit schválený rozlišovací údaj, například oddělení či pracovní identifikátor, také ve výběrovém souhrnu. Nikdy nezobrazovat nepovolené údaje adresáře. | Dva jmenovce lze odlišit klávesnicí i čtečkou. Nejednoznačný dotaz nikoho sám nezvolí. Zneplatněný účet nelze přidat ze starého výsledku. |
| <a id="navrh-S03"></a>[S03](#potreba-S03) | Přepnutí na „Skupina“ vyžádá název a ukáže vybrané lidi s odebráním a čítačem do 50 včetně vlastníka a pozvaných. „Vytvořit skupinu“ odlišit od odeslání zprávy. | Při návratu na přímý chat nezůstane skrytý vícenásobný výběr. Padesátý první člověk se nepřidá ani při souběhu. |
| <a id="navrh-S04"></a>[S04](#potreba-S04) | Řádek „Pozvání“ otevře pouze schválené údaje, vysvětlení „Uvidíte až nové zprávy od přijetí“ a volby Přijmout či Odmítnout. Bez editoru, náhledů zpráv a souborů. | Zpráva odeslaná před přijetím se neobjeví ani po otevření odkazu či hledání. Odmítnuté pozvání zmizí bez zpřístupnění obsahu. |
| <a id="navrh-S05"></a>[S05](#potreba-S05) | Dialog „Členové“ rozlišuje vlastníka, aktivní a čekající členy. Pouze vlastník vidí „Pozvat“, „Zrušit pozvání“ a „Odebrat“. Potvrzení jmenuje osobu a sdělí, že starší zprávy zůstanou. | Běžný člen nemůže odebrat jiného ani přímým voláním. Opožděný příkaz pro staré členství nezruší novou pozvánku. |
| <a id="navrh-S06"></a>[S06](#potreba-S06) | „Opustit skupinu“ vyžaduje potvrzení ztráty přístupu. Nové pozvání výslovně označit jako nový vstup. Vlastníkovi bez nástupce nenabízet odchod. | Po odchodu se vyčistí chráněný detail. Opětovným vstupem se neobnoví staré zprávy, rozepsaný text, rozpracované nástroje ani odkazy na dřívější sdílení. |
| <a id="navrh-S07"></a>[S07](#potreba-S07) | Při ztrátě oprávnění zavřít obsah, náhledy a výběry. Nabídnout návrat k dostupné schránce. Odlišit výpadek čtení od zániku relace, bez údajů o skryté konverzaci. | Druhá karta po zneplatnění při nejbližší kontrole neukáže obsah ani ho neodešle. Přihlášení jiného uživatele nepřevezme osobní návrhy. |
| <a id="navrh-S08"></a>[S08](#potreba-S08) | V nastavení skupiny nabídnout způsobilého nástupce, potvrzení převzetí, zrušení žádosti a historii změny názvu. Do přijetí zůstává původní vlastník. | Zrušené členství kandidáta zastaví převod. Skupina nezůstane bez vlastníka a přejmenování nemění adresu. |
| <a id="navrh-S09"></a>[S09](#potreba-S09) | Samostatný vstup „Externí host“ až po schválení pravidel. Před přizváním uvést organizaci, dobu, rozsah čtení a zakázané akce. Ve vlákně trvale označit externí účast. | Host neprochází firemní adresář, nevstoupí do jiné skupiny a po vypršení ztratí přístup. Běžné členství jej nesmí nahradit. |
| <a id="navrh-S10"></a>[S10](#potreba-S10) | Ponechat výchozí historii od přijetí. Případný výběr historického úseku vyžaduje samostatné právo, kontrolu počtu, autorů a citlivosti i adresné potvrzení. | Bez schválení zůstane starší historie skrytá. Po povolení konkrétního úseku nelze zobrazit jeho okolí ani vytvořit falešnou vlnu nových zpráv. |

### Z · Každodenní čtení a psaní

| ID | Průchod a rozhraní | Ověřitelný výsledek |
|---|---|---|
| <a id="navrh-Z01"></a>[Z01](#potreba-Z01) | Otevřít poslední stránku, při horním okraji přidat starší s dostupnou ruční akcí. „Novější“ a skok na konec nabídnout podle polohy. Přijaté sdělení nesmí posunout rozečtenou historii. | U historie s 10 000 i 100 000 zprávami se načte nejvýše 50 na požadavek. Po přidání předchozí stránky je první viditelná zpráva na stejném místě. |
| <a id="navrh-Z02"></a>[Z02](#potreba-Z02) | Vybranou zprávu zvýraznit v přepisu jemným okrajem a textem „Odkazovaná zpráva“. Umožnit oběma směry dočíst okolí. Pro nedostupný cíl nabídnout návrat do povolené části. | Přímý odkaz mimo seznam otevře správný úsek. Cizí identifikátor neprozradí, do které jiné konverzace patří. |
| <a id="navrh-Z03"></a>[Z03](#potreba-Z03) | U názvu vložit jediný osobní počet. V záhlaví detailu „Označit přečtené“ až při dostupném konci. Zobrazit nejnovější stav bez přeskakování mezi vlákny. | Samotné otevření nemění soukromou hranici. A potvrdí poslední viděnou zprávu, mezitím doručená zůstane nová. B má vlastní počet. |
| <a id="navrh-Z04"></a>[Z04](#potreba-Z04) | Vodorovný editor pod přepisem, zřetelná akce Odeslat. Více řádků roste do omezené výšky. U limitu 16 000 ukázat zbývající kapacitu. Prázdný text nebo nedokončený výběr cíle blokuje odeslání. | Dvojklik ani opakování stejné soukromé operace nevytvoří druhou zprávu. Víceřádkový text i znaky připomínající HTML se zobrazí bezpečně jako text. |
| <a id="navrh-Z05"></a>[Z05](#potreba-Z05) | V seznamu označit vlastní rozpracovaný koncept. Při návratu v téže stránce obnovit text, cíl a místo čtení. Při odchodu z aplikace upozornit na neuloženou práci. Nepředstírat uložení do další relace. | Rychlé A → B → A nepromíchá vstup. Před obnovením stránky je zřejmé, že údaje jsou pouze v paměti. Zrušené členství původní koncept neobnoví. |
| <a id="navrh-Z06"></a>[Z06](#potreba-Z06) | Dnes existuje ochrana opakování zápisu. Při výpadku doplnit jednoznačné „Ověřit odeslání“ s původním požadavkem, stav posledního obnovení a možnost zkopírovat svůj text. Vynechat nedoložené „Přečteno příjemcem“. | Po přerušení těsně po zápisu se po ověření objeví jediná zpráva. Změněná data se neodešlou pod původní identitou. |
| <a id="navrh-Z07"></a>[Z07](#potreba-Z07) | Pojmenovat seznam, historii, pole a ikony. Nabídky otevřít Enterem, Escape zavře jen horní vrstvu a vrátí fokus. Viditelně uvést skutečné chování Enteru, volitelnou změnu odesílání přidat až s nastavením. | Klávesnicí lze vybrat, otevřít historii, přidat tag, zavřít a napsat odpověď. Příchozí zpráva neodebere fokus. Čtečka nečte po každé změně celý přepis. |
| <a id="navrh-Z08"></a>[Z08](#potreba-Z08) | V nabídce zprávy „Odpovědět“ a „Kopírovat odkaz“. Nad editorem jedna zrušitelná citace s autorem. Vybrat původní zprávu lze až po ověření její viditelnosti. | Nově přijatý člen neuvidí citovaný text z doby před vstupem. Zrušení vazby nezahodí rozepsanou odpověď. |
| <a id="navrh-Z09"></a>[Z09](#potreba-Z09) | Nabídka po @ vybírá jen aktivní členy. Jednoduché reakce pod zprávou se jménem a možností odebrání, bez nové bubliny. Oddělit lidskou reakci od hodnocení agenta a schvalovacího úkonu. | Zmínka neudělí členství. Změna reakce nepřidá druhý hlas, neprovede rozhodnutí a nespustí agenta. |
| <a id="navrh-Z10"></a>[Z10](#potreba-Z10) | Vlastní zpráva má podle pravidel „Opravit“ nebo „Požádat o odstranění“. Ukázat změnu s časem, upozornit na pořízené kopie. Zásah do úředního záznamu řešit jiným oprávněním. | Oprava cizí zprávy je zakázána. Schválené podklady pro výstup se po změně zdroje vyžádají znovu, odkaz zachová identitu. |
| <a id="navrh-Z11"></a>[Z11](#potreba-Z11) | Osobní „Připnuté“, „Uložené“ a „Připomenout“ s časovým pásmem. Sdílené připnutí celé skupině odlišit právem i názvem. Čas a zrušení připomínky patří do seznamu vlastních položek. | Připnutí nezmění pořadí ostatním. Po odchodu ze skupiny připomínka neodešle ukázku a uložený text se nezpřístupní. |
| <a id="navrh-Z12"></a>[Z12](#potreba-Z12) | K dnešnímu počítadlu a průběžné aktualizaci doplnit „Ztlumit“, režim zmínek, klidové hodiny, časovou zónu a ukázku upozornění bez obsahu. Organizační pohotovost nastavit zvlášť. | Ztlumení nezmění stav čtení. Na zamčené obrazovce neunikne název ani text. Zrušené členství zastaví odběr. |

### P · Předání vazeb, dokumentů a kontextu

| ID | Průchod a rozhraní | Ověřitelný výsledek |
|---|---|---|
| <a id="navrh-P01"></a>[P01](#potreba-P01) | Tlačítko odkazu u editoru otevře dialog. U konceptu jedna odebratelná položka s typem, cílem a upozorněním, že vlastní doprovodný text přečtou všichni členové. V přepisu se nabídne jen povolená akce. | Člen bez projektového přístupu nevidí cílové údaje. Po změně práv se nabídka při obnovení přepočítá. Stejnojmenný obnovený projekt nemůže převzít starý odkaz. |
| <a id="navrh-P02"></a>[P02](#potreba-P02) | Ve výsledcích rozlišit projekt, typ a oprávněnou cestu uzlu. Otevřít strukturu se zaměřením konkrétního záznamu. Na cíli nabídnout návrat k diskusi. | Přejmenovaný či přesunutý uzel se najde podle trvalé identity. U zaniklého cíle se neotevře podobně pojmenovaný objekt. |
| <a id="navrh-P03"></a>[P03](#potreba-P03) | Pro naplánovanou úlohu je k dispozici „Otevřít v Ganttu“. Doplnit samostatný cíl pro celý pohled a při zakrytí řádku „Zobrazit přes filtr“ s možností obnovit původní filtr. | Příslušný úkol je označen bez změny plánu. Uživatel bez práva Ganttu jej neotevře oklikou. Změna filtru neuloží změnu jiné osobě. |
| <a id="navrh-P04"></a>[P04](#potreba-P04) | Dnes výběr rozlišuje předpony dotazu. Zpřístupnit přímo volby typu CRM, poté hledání. U stejně pojmenovaných položek nabídnout jen povolené rozlišení. Citlivé osoby do obecného našeptávače nezařazovat. | Běžný adresář nepřenese skrytou CRM kartu. Příjemce bez vyžadovaného oprávnění nezíská její název ani cestu. |
| <a id="navrh-P05"></a>[P05](#potreba-P05) | Výběr rozdělit na Workflow a Procesy, každý nabízí Definice a Běhy. U běhu ukázat čas a stav. Dnešní omezení na dostupnou aktivitu 30 dní vysvětlit už u hledání. Historii verzí řešit u vlastníka. | Vyzkoušet všechny čtyři cíle. Otevření nic nespustí. Starý běh se nepromění v poslední běh nebo v aktuální definici. |
| <a id="navrh-P06"></a>[P06](#potreba-P06) | Vpravo volba „Soubor“ otevře „Nahrát do projektu“. Ukázat projekt, název, 8 MiB, povinnou kontrolu a rozdíl mezi uložením souboru a odesláním odkazu. Zrušení konceptu nevydávat za odstranění již uloženého souboru. | Při selhání kontroly nevznikne odeslaný odkaz. Po úspěchu zůstane odkaz v konceptu do výslovného odeslání, příjemce musí mít přístup. |
| <a id="navrh-P07"></a>[P07](#potreba-P07) | Dnes se soubor otevře v Resources. Pro ikony PDF a DOCX a drobné náhledy obrázků doplnit autorizovaný zdroj, vyhrazené rozměry a alternativní popis. Aktivní obsah neprovádět v přepisu. | Odebrání přístupu zablokuje i miniaturu. Chybný formát nabídne bezpečný návrat a načtení obrázku neposune čtenáře. |
| <a id="navrh-P08"></a>[P08](#potreba-P08) | Pouze u záměrně zveřejnitelné existence cíle nabídnout „Požádat o přístup“. Vlastník cílového modulu uvidí důvod a omezený rozsah. Jinak ponechat neutrální stav bez akce. | Žádost nemění práva. Skrytý objekt nevytvoří žádnou žádost a ani po odmítnutí se neprozradí chráněná metadata. |

### K · Znalosti, úkoly a výstupy projektu

| ID | Průchod a rozhraní | Ověřitelný výsledek |
|---|---|---|
| <a id="navrh-K01"></a>[K01](#potreba-K01) | Ikona štítku u zprávy otevře dialog s autorem, časem a koncem výběru. Nabídnout poslední 1, 2, 3, 5 nebo vlastní počet do 50 končící zde, ukázat začátek a konec a ponechat ruční vstup. Značku vykreslit uvnitř zprávy. | Po přijetí další zprávy zůstane koncová identita stejná. Rozsah před vstupem člena je zamítnut. Návrh sám nic neuloží. |
| <a id="navrh-K02"></a>[K02](#potreba-K02) | „Najít podle tagu“ v seznamu nebo přímo vybrat tag v bublině. Výsledek ukáže dostupný název a krátký výňatek. Kliknutí otevře místo s návratem na stejný dotaz. Odlišit „Žádné výsledky“ od chyby. | Po ztrátě přístupu zmizí výsledek i našeptávání. U více stejných značek se otevře právě zvolená zpráva. |
| <a id="navrh-K03"></a>[K03](#potreba-K03) | K dnešnímu našeptávání doplnit správu preferovaného názvu, aliasů a náhled dopadu sloučení. Před návrhem vybrat jen dostupné kandidáty. Význam zkratky MCU vyžaduje oborový kontext. | Řízený test odliší mikrokontrolér od jiného významu MCU. Nepovolený slovník se neodešle modelu. Uživatel může přepsat nevhodný návrh. |
| <a id="navrh-K04"></a>[K04](#potreba-K04) | „Navrhnout poznatek“ připraví výrok, původ a cílové publikum. Recenzent ověří rozsah a verzi, vlastník báze vydá výsledek. Rozlišit řízeně publikovaný text od dynamického náhledu zdroje. | Odkaz na soukromou diskusi nezpřístupní její obsah čtenářům článku. Ztráta přístupu vyřadí nepublikované podklady z hledání. |
| <a id="navrh-K05"></a>[K05](#potreba-K05) | Vyhledávací pole se zvoleným rozsahem „V této konverzaci“ či „V mých konverzacích“. Filtry v jednom řádku s možností vymazání. Organizační index otevřít zvlášť. | Neoprávněné shody se neprojeví ani v počtech. Návrat z výsledku zachová dotaz a polohu a odstraněné členství už nenabídne text. |
| <a id="navrh-K06"></a>[K06](#potreba-K06) | „Projektový úkol“ otevře projekt, název, začátek v UTC a délku. U potvrzení uvést „Vytvořit úkol a přidat odkaz“. Oddělit zobrazení vytvoření úkolu a výsledku vložení odkazu. | Bez práv ke struktuře a plánu se nezapíše nic. Po potvrzeném vytvoření se při výpadku opakuje jen odkaz. Při nejistotě nejprve zkontrolovat projekt. |
| <a id="navrh-K07"></a>[K07](#potreba-K07) | Návrh názvu je dostupný. Doplnit volby „Z konceptu“ a „Z výběru“, údaje sdílené v projektu, dostupné řešitele a jejich kapacitu. Zveřejní se jen potvrzené zadání. | Změna řešitele v průběhu kontroly vyžádá nové ověření. Původní koncept se neodešle a řešitel automaticky nezíská přístup do diskuse. |
| <a id="navrh-K08"></a>[K08](#potreba-K08) | „Zkontrolovat zprávy“ ukáže rozsah, návrh k úpravě a oddělené volby „Přidat do konceptu“ a „Zveřejnit v projektu“. Před zápisem ukázat projekt, rodiče, titulek a viditelné znění. | Blok obsahuje přesně schválený text, bez nevybraných zpráv a skryté historie. Kontrola sama nic nevytvoří a publikace neodešle chatovou zprávu. |
| <a id="navrh-K09"></a>[K09](#potreba-K09) | Na kořeni, fázi a podporovaném bloku „Z konverzace“. Přenést a při výběru uzamknout projekt a rodiče. Doložit cíl v hlavičce kontroly a nabídnout návrat do struktury. | Při smazání rodiče, změně oprávnění či nové životnosti projektu potvrzení zmizí. Nesmí nastat náhradní zápis do kořene. |
| <a id="navrh-K10"></a>[K10](#potreba-K10) | Až po porovnání se současnou ruční kontrolou nabídnout verzovaný postup, výběr zdrojů, čekající recenzi, zrušení a návrat k poslednímu potvrzenému kroku. | Přerušený běh nevytvoří dva bloky. Změna podkladů vyžaduje novou recenzi. Postup musí prokázat přínos proti kratší cestě. |

### R · Procesní rada a rozhodnutí

| ID | Průchod a rozhraní | Ověřitelný výsledek |
|---|---|---|
| <a id="navrh-R01"></a>[R01](#potreba-R01) | V detailu požadavku na přepracování zobrazit běh, krok, pokus a způsobilé operátory. Akce „Požádat o radu“ předá cílený požadavek do přímé soukromé konverzace. | Opakování stejnému kolegovi tentýž požadavek neduplikuje. Dva různé běhy mají dvě různá propojení i při stejném názvu. |
| <a id="navrh-R02"></a>[R02](#potreba-R02) | U platného požadavku nabídnout vpravo „Rada“ s konkrétním krokem a pokusem. Doporučení vizuálně oddělit od žádosti a nepřidávat na něj opět akci pro žádost. Rozhodovací tlačítka zůstávají v Processes. | Odpověď sama neschválí, neobnoví ani nespustí proces. Při změně pokusu či přístupu stará vazba odmítne zápis. |
| <a id="navrh-R03"></a>[R03](#potreba-R03) | „Zobrazit doporučení“ označí právě platný pokus, autora a čas. Uvést omezení na 20 posledních a skutečnost, že jde o vlastní soukromé žádosti. | Jiný operátor neprohlíží cizí soukromé odpovědi. Po změně stavu zůstane nové rozhodování oddělené od starého pokusu. |
| <a id="navrh-R04"></a>[R04](#potreba-R04) | Dnes ruční eskalace ve frontě a soukromá rada k přepracování existují odděleně. Navrhnout schválený souhrn pro frontu, důvod, roli řešitele a lhůtu pro reakci. Soukromá doporučení nepřenášet automaticky. | Opakování události nevytvoří další incident. Starší pokus se označí jako překonaný a oprávnění uzavřít běh se znovu ověří v Processes. |

### A · Agenti, soukromá historie a asistovaná práce

| ID | Průchod a rozhraní | Ověřitelný výsledek |
|---|---|---|
| <a id="navrh-A01"></a>[A01](#potreba-A01) | U přiděleného agenta otevřít „Moje historie“, vybrat relaci a „Otevřít původní chat“. Plovoucí okno musí pojmenovat agenta i původní kontext. V lidské konverzaci nemá vzniknout zpráva. | Vrátí se stejná relace oprávněného uživatele. Po odebrání agenta či projektu se nepoužije jiná dostupná relace. |
| <a id="navrh-A02"></a>[A02](#potreba-A02) | „Zkopírovat do konceptu“ s náhledem jediného textu a upozorněním, že odeslanou kopii nelze odvolat zrušením přístupu k historii. Přidat k rozepsanému textu bez přepsání. | Před běžným Odeslat se nic nesdílí. Předchozí otázky, instrukce a neveřejné podklady se do textu nepřidají. |
| <a id="navrh-A03"></a>[A03](#potreba-A03) | „Sdílet pouze pro čtení“ ukáže konkrétního příjemce, první a poslední z nejvýše deseti souvislých výměn a přesný obsah před odesláním odkazu. | Jiný člen téže skupiny ani příjemce po opětovném vstupu náhled neotevře. Budoucí výměny se samy nepřidají. |
| <a id="navrh-A04"></a>[A04](#potreba-A04) | Náhled jasně označit „Pouze pro čtení“, bez editoru a přístupu k celé relaci. V „Sdílené odkazy“ uvést příjemce, možnost zopakovat jen vložení odkazu a „Odvolat přístup“. | Při odebrání oprávnění k agentovi, kontextu nebo samotnému sdílení další čtení selže. Potvrzení netvrdí, že smaže dříve pořízenou kopii. |
| <a id="navrh-A05"></a>[A05](#potreba-A05) | Dnes lze otevřít vlastní relaci a dostupný projektový kontext. Pro další cíle nabídnout „Otevřít vedle“ se zachovaným výběrem a jasným odlišením čtecího panelu od soukromého plovoucího chatu. | Nová karta neodhalí cizí historii, nezaloží požadavek ani nepřepíše původní editor. Zaniklý cíl se neotevře podle podobného názvu. |
| <a id="navrh-A06"></a>[A06](#potreba-A06) | „Zkontrolovat zprávy“ vede od obou mezí přes náhled, účel, upravitelnou instrukci, definici Simple Chatu a model k vědomému odeslání. Upozornit na osobní relaci a možnou cenu. Ruční úprava funguje i bez modelu. | Model dostane právě schválený výběr. Změna vstupu vyžádá nový náhled. Samotný návrh neuloží tag, nevytvoří úkol ani nezveřejní souhrn. |
| <a id="navrh-A07"></a>[A07](#potreba-A07) | V nástroji vybrat 1 až 3 oprávněné agenty, účel a podklady. Začít bez historie, připustit posledních 5 zpráv a celkem 4 000 znaků. Zřetelně ukázat počet volání a náhled. | Žádný agent nezačne při otevření panelu. Jeden nedostupný agent nezruší zobrazení ostatních výsledků. Do konceptu se přidá jen zvolená odpověď. |
| <a id="navrh-A08"></a>[A08](#potreba-A08) | Každý pracuje s vlastními přidělenými agenty a sdílí výsledek vědomě. Pro případné společné kolo navrhnout jméno zadavatele, schválené publikum, cenu, původ jednotlivých odpovědí a konec kola. | Členové A a B nemohou vyvolat cizího agenta bez oprávnění. Odebrání práva zabrání novému volání a žádný výsledek nevyvolá řetěz odpovědí. |
| <a id="navrh-A09"></a>[A09](#potreba-A09) | Přihlášení k návrhům je výslovné. Místně seskupit zprávy po dvou sekundách klidu, nejvýše deset sekund. Nabídnout nenápadnou volbu „Přidat do žádosti“ nebo „Skrýt“. | Při rychlých vstupech A a B se vyhodnotí jeden celek. Současná jiná konverzace nečeká. Dokud člověk nepotvrdí předání, nevznikne volání modelu. |
| <a id="navrh-A10"></a>[A10](#potreba-A10) | Dnes pracuje místní shoda slov. Ukázat důvod doporučení a přepínač pro konkrétní rozhovor. Sémantické porovnání nejprve vyhodnotit nad povolenými popisy schopností. | Při nulové shodě zůstane ruční výběr. Nepřidělený agent nedostane kontext a vypnutí ukončí další doporučování. |
| <a id="navrh-A11"></a>[A11](#potreba-A11) | U příslušné položky dvě pojmenované ikony „Užitečné“ a „Neužitečné“ s viditelnou volbou a „Zrušit hodnocení“. Stav nezávisí jen na barvě. | Hlas lze změnit i odstranit klávesnicí. Hlas k návrhu nehodnotí samotnou odpověď a nevyžádá nové volání. |
| <a id="navrh-A12"></a>[A12](#potreba-A12) | „Moje poslední žádosti“ ukáže u každé služby průběh, výsledek, dostupné tokeny a cenu nebo „Cena není k dispozici“. Technické ID až v podrobnostech. Oddělit kontrolu původní operace od nové žádosti. | Opětovné zobrazení a kontrola stavu nespustí poskytovatele. Chybějící cena neznamená nulu. Cizí účet neuvidí obsah historie. |

### H · Hlas, schůzky a přístupnost zvuku

| ID | Průchod a rozhraní | Ověřitelný výsledek |
|---|---|---|
| <a id="navrh-H01"></a>[H01](#potreba-H01) | Nástroj Hlas vedle přepisu otevře dostupný hlasový profil a informaci o zpracování. Výrazný běžící stav, „Zastavit a vložit“ a „Zrušit“. Při zamítnutí ponechat textový editor. | Přepis zachová původní koncept. Nic automaticky neodejde. Při změně konverzace nebo skrytí stránky skončí snímání a opožděný přepis nepřejde jinam. |
| <a id="navrh-H02"></a>[H02](#potreba-H02) | V panelu Hlas vybrat jedinou zprávu a zpřístupnit „Přečíst nahlas“. Před odesláním hlasové službě ověřit vybranou zprávu, profil a soukromí poslechu. Během přehrávání dostupné „Zastavit“. | Přehraje se jediná vybraná zpráva. Při nedostupnosti služby zůstává text dostupný čtečce. Odchod přehrávání zastaví. |
| <a id="navrh-H03"></a>[H03](#potreba-H03) | Teprve s podporou hovorů nabídnout zvuk či video, kontrolu zařízení, soukromý náhled, pozvání, odmítnutí a opuštění. Záznam a přepis vyžadují vlastní pravidla i indikaci. | Bez přijetí se nezapne přenos. Odchod či ztráta oprávnění přenos ukončí. Současné diktování se nevydává za hovor. |

### D · Archiv, osobní kopie a správa dat

| ID | Průchod a rozhraní | Ověřitelný výsledek |
|---|---|---|
| <a id="navrh-D01"></a>[D01](#potreba-D01) | V detailu „Archivovat pro mě“, v archivu „Obnovit“. Vysvětlit návrat po další zprávě. Viditelně oddělit archiv živé diskuse od importovaných kopií a koše. | Archivace nezmění seznam jinému účtu, nesmaže obsah ani členství. Nová zpráva vrátí diskusi do doručených. |
| <a id="navrh-D02"></a>[D02](#potreba-D02) | „Exportovat“ nabídne aktuální diskusi nebo výběr z doručených a archivu. Ukázat počet do deseti, společný limit 8 MiB a upozornění na citlivý čitelný obsah JSON. | Výběr přes stránky zůstane přehledný. Ztráta členství nebo nadlimitní velikost přenos zastaví s jasným důvodem bez vydání neúplné kopie. |
| <a id="navrh-D03"></a>[D03](#potreba-D03) | „Importovat“ ukáže soubor, ověřené konverzace a dotčené kopie. Až „Potvrdit import“ vytvoří místní kopii pouze ke čtení, bez nástrojů pro odpověď. | Starší verze jednoho exportu i dávková verze se ověří proti přístupné historii. Pozměněný obsah se odmítne a opakovaný import nevytvoří duplicitu ani nezkrátí kopii. |
| <a id="navrh-D04"></a>[D04](#potreba-D04) | V názvu každé příslušné akce uvést „moji kopii“. Pro trvalé odstranění samostatné potvrzení dopadu. Po zániku členství neutrální označení bez původního názvu. | Po ztrátě přístupu nelze kopii číst ani obnovit, vlastní kopii lze odstranit. Živá konverzace a kopie kolegů zůstanou nedotčené. |
| <a id="navrh-D05"></a>[D05](#potreba-D05) | Před plošným mazáním stanovit pravidla pro zprávy, kopie, soubory, odvozené výstupy a zálohy. Nabídnout přehled dopadu, výjimky, pozastavení mazání, oddělené schválení a výsledek po kategoriích. | Pozastavená položka se nesmaže. Selhání jedné oblasti zůstane viditelné a obnovitelné. Rozhraní nepotvrdí úplné smazání, pokud část dat zůstala. |
| <a id="navrh-D06"></a>[D06](#potreba-D06) | K existujícím dílčím záznamům doplnit řízený přehled kdo, kdy, co, výsledek a důvod. Případné zpřístupnění obsahu jen samostatně pověřené roli pro vymezený případ a dobu. | Samotné oprávnění zobrazit audit neumožní čtení zpráv. Přístupy k případu se zaznamenají, vypršení uzavře zobrazení i export. |
| <a id="navrh-D07"></a>[D07](#potreba-D07) | Před potvrzením zobrazit klasifikaci, příjemce, skutečný rozsah a rozhodnutí pravidel organizace. Blokovaný krok nabídne úpravu rozsahu nebo žádost o výjimku. Kontrolu vynutit i na serveru. | Zákaz se nedá obejít jinou obrazovkou. Do protokolů se nezapíše obsah ani přihlašovací údaje. Bez povolení nevznikne placené volání ani export. |
| <a id="navrh-D08"></a>[D08](#potreba-D08) | V přehledu odchodu zaměstnance ukázat skupiny bez nástupce, otevřené úkoly, aktivní sdílení a stav revokace relací. Nástupci předat pracovní odpovědnost, osobní schránku nepřevádět. | Zrušený účet ztratí čtení i přihlášení. Nově založený účet se stejným jménem nedostane staré členství, přenosy ani koncepty. |
| <a id="navrh-D09"></a>[D09](#potreba-D09) | Dokud samostatný režim neexistuje, nezobrazovat příslib koncového šifrování. Návrh odděleně řeší ověření zařízení, ztrátu přístupu a dostupnost serverového hledání, agentů, hlasu, exportu a náhledů. | Režim nesmí potichu přejít na jiné zpracování. Nepovolené serverové funkce zůstanou vypnuté a člen rozumí následkům před založením. |

### I · Integrace, dohled a provoz

| ID | Průchod a rozhraní | Ověřitelný výsledek |
|---|---|---|
| <a id="navrh-I01"></a>[I01](#potreba-I01) | U klienta vysvětlit samostatné čtení, zápis a správu členů včetně požadavku dvou práv pro založení skupiny. V diagnostice nabídnout jen uživatelský kontrakt OpenAPI a srozumitelnou příčinu odmítnutí. | Cookie sama, strojový klíč, obecné oprávnění a administrátorská relace neotevřou soukromé API. Host bez autorizace tuto skupinu cest nevystaví. |
| <a id="navrh-I02"></a>[I02](#potreba-I02) | Klient ukáže aktuální účet, stránkované zprávy a stav zápisu. Při výpadku vyhledá výsledek podle identifikátoru podání a případně opakuje jen stejnou žádost. Nezobrazovat domnělé přílohy. | Obsah neobsahuje neveřejné cíle ani agentní přílohy. Stejná žádost vrátí stejný výsledek, změněná pod stejným klíčem konflikt. Neplatné členství nemůže zapisovat. |
| <a id="navrh-I03"></a>[I03](#potreba-I03) | U klienta rozlišit „Připojeno“, „Obnovuji“, „Načíst znovu“ a „Přihlásit se“. Uchovávat potvrzenou pozici změn pro konkrétní konverzaci a členství. Při mezeře načíst platný výřez. | Po přerušení SSE se nepřeskočí zpráva. Při zániku členství nebo relace odběr skončí. Nové členství nepoužije starou pozici. |
| <a id="navrh-I04"></a>[I04](#potreba-I04) | Navrhnout omezený přehled doby posledního úspěchu, chyb, front, počtu volání a dostupných nákladů. Podpora smí zkopírovat korelační údaj bez citlivého textu. U chybějící ceny uvést neznámou část. | Z přehledu nelze přejít do cizí soukromé diskuse. Obnovení statistik nespustí další model. Neúplná cena se nevydává za celkovou. |
| <a id="navrh-I05"></a>[I05](#potreba-I05) | U konkrétní zprávy „Nahlásit“ s výběrem důvodu, náhledem předávaného úseku a oprávněným příjemcem. Odlišit osobní ztlumení, blokaci dalších kontaktů a zásah moderátora. | Odesílá se jen schválený podklad. Hlášení nedá moderátorovi právo procházet další konverzace. Oznamovatel dostane číslo případu a stav. |
| <a id="navrh-I06"></a>[I06](#potreba-I06) | Samostatná vstupní fronta s původem, ověřením, omezením frekvence a karanténou. Akce Přijmout, Zamítnout a Blokovat zdroj až po zavedení izolovaného příjmu. Nezaměnit za dnešní uživatelské API. | Neznámá identita nevystupuje jako zaměstnanec. Nepřijatá zpráva nevyvolá agenta, čtení přílohy ani interní notifikace celé firmy. |
| <a id="navrh-I07"></a>[I07](#potreba-I07) | Zvážit samostatné týmové kanály s vlastníky, účelem, tematickými odpověďmi, pravidly vstupu a archivací. Před přesunem rozhodnutí z uzavřené skupiny schválit konkrétní výňatek. | Přidání do týmu samo neotevře přímé rozhovory ani dřívější diskuse omezené skupiny. Dohledatelný je zdroj i povolené publikum výsledku. |

<a id="pokryti"></a>

## 5. Vazby na původní zadání a otevřená rozhodnutí

Poznámky M04–M54 tvoří osm původních větví. M01–M03 a M55 označují projektovou strukturu. Jeden původní bod může zahrnovat více samostatných potřeb a jedna potřeba může zasahovat více etap.

| Etapa | Dnešní ověřitelná hranice | Co je třeba dále rozhodnout |
|---|---|---|
| E1 | Organizační stránkování, návrat do historie, koncepty, společné přečtení | Jak vyznačit převzetí práce vedle stavu přečtení. |
| E2 | Osobní schránka, přímá dvojice, skupiny, nové období členství, soukromé počty | Jmenovci, předání vlastnictví, případný historický rozsah, hosté. |
| E3 | Typované odkazy s opakovanou kontrolou, projektové soubory, katalog, cílený Gantt | Výběr bez znalosti předpon, miniatury, odkazy na celý plán a konkrétní verze. |
| E4 | Ruční tagy, vyhledání místa a tvorba plánovaného úkolu | Správa slovníku a aliasů, jiný řešitel, vyhledávání napříč povolenými zdroji. |
| E5 | Výslovná žádost mezi operátory u kroku k přepracování | Další důvody žádostí, vazba na týmovou frontu, termín a odpovědnost. |
| E6 | Osobní historie, předání textu nebo odvolatelného úseku | Bezpečné otevření různých kontextů vedle původního rozhovoru. |
| E7 | Vstup z projektu i rozhovoru, upravitelný výsledek, Simple Chat, diktování a čtení | Dlouhé výběry, porovnání workflow s kratším ručním postupem. |
| E8 | Explicitní žádosti až třem agentům, místní doporučování, hodnocení a spotřeba | Podmínky společné viditelnosti výsledků a přínos sémantického porovnání. |
| E9 | Osobní archivace, přenosy a koš kopií, uživatelské HTTP API a SSE | Limity uchování původních dat, dohled, schvalování exportů a odchod pracovníka. |

### Dohledání původních bodů

U každého bodu je odkaz na jeden či více konkrétních návrhů. Nadřazené větve označují společné záměry.

| Původní bod | Význam v mapě | Návrhy |
|---|---|---|
| M04 | Audio a video | [H01](#navrh-H01), [H02](#navrh-H02), [H03](#navrh-H03) |
| M05 | Využít hlasové zadávání a čtení | [H01](#navrh-H01), [H02](#navrh-H02) |
| M06 | Budoucí individuální a skupinové audio/video hovory | [H03](#navrh-H03) |
| M07 | Hlavní komunikační scénáře | [O01](#navrh-O01), [S01](#navrh-S01) |
| M08 | Příjem zpráv přes plugin connection | [I06](#navrh-I06) |
| M09 | Obava ze spamu a útoků | [I06](#navrh-I06) |
| M10 | Jeden uživatel a více agentů | [A07](#navrh-A07) |
| M11 | Přímý chat dvou lidí | [S01](#navrh-S01), [S02](#navrh-S02), [Z03](#navrh-Z03), [Z04](#navrh-Z04) |
| M12 | Více lidí a jeden agent | [A08](#navrh-A08) |
| M13 | Skupina uživatelů | [S02](#navrh-S02), [S03](#navrh-S03), [S04](#navrh-S04), [S05](#navrh-S05), [S06](#navrh-S06), [S10](#navrh-S10), [Z03](#navrh-Z03), [Z04](#navrh-Z04) |
| M14 | Jeden uživatel a agent | [A01](#navrh-A01) |
| M15 | Více uživatelů a více agentů | [A08](#navrh-A08) |
| M16 | Vazby mezi moduly | [O04](#navrh-O04), [P01](#navrh-P01) |
| M17 | Oddělení modulů s rozumným sdílením | [O01](#navrh-O01), [S07](#navrh-S07), [P01](#navrh-P01) |
| M18 | Sdílení historie, ukládání, trasování a nákladů | [O07](#navrh-O07), [Z05](#navrh-Z05), [Z06](#navrh-Z06), [A12](#navrh-A12), [D06](#navrh-D06), [I04](#navrh-I04) |
| M19 | Načítání | [O02](#navrh-O02), [O06](#navrh-O06), [Z01](#navrh-Z01), [I03](#navrh-I03) |
| M20 | Nenačítat všechny konverzace a zprávy najednou | [O02](#navrh-O02), [Z01](#navrh-Z01) |
| M21 | Otevřít konec a při scrollování doplňovat minulost | [O05](#navrh-O05), [O06](#navrh-O06), [Z01](#navrh-Z01), [Z02](#navrh-Z02), [Z05](#navrh-Z05) |
| M22 | Společné funkce chatů | [O03](#navrh-O03), [O05](#navrh-O05), [O08](#navrh-O08), [Z03](#navrh-Z03), [Z04](#navrh-Z04), [Z07](#navrh-Z07), [Z12](#navrh-Z12), [D01](#navrh-D01) |
| M23 | Archivace, odarchivování, úplné odstranění, export a import jedné i více konverzací | [D01](#navrh-D01), [D02](#navrh-D02), [D03](#navrh-D03), [D04](#navrh-D04), [D05](#navrh-D05) |
| M24 | Externí API | [I01](#navrh-I01), [I02](#navrh-I02), [I03](#navrh-I03) |
| M25 | Odkazy na místní zdroje | [O04](#navrh-O04), [P01](#navrh-P01), [P04](#navrh-P04) |
| M26 | FileTools, obrázkové miniatury, ikony PDF/DOCX a otevření FileView | [P06](#navrh-P06), [P07](#navrh-P07) |
| M27 | Odkaz na projekt | [P01](#navrh-P01) |
| M28 | Přesný uzel projektu | [P02](#navrh-P02) |
| M29 | Gantt projektu a konkrétní úkol | [P03](#navrh-P03) |
| M30 | Odkaz na CRM | [P04](#navrh-P04) |
| M31 | Workflow nebo proces | [P05](#navrh-P05) |
| M32 | Definice nebo konkrétní běh workflow a procesu | [P05](#navrh-P05) |
| M33 | Odkaz na konkrétní konverzaci s agentem | [A01](#navrh-A01), [A02](#navrh-A02), [A03](#navrh-A03), [A04](#navrh-A04) |
| M34 | A předá B odkaz na floating chat vedený nad projektem | [A02](#navrh-A02), [A03](#navrh-A03), [A04](#navrh-A04) |
| M35 | Nová karta, původní struktura, fokus a floating chat také nad Ganttem či workflow | [A05](#navrh-A05) |
| M36 | Přidat tag na určité místo | [Z02](#navrh-Z02), [K01](#navrh-K01), [K02](#navrh-K02) |
| M37 | Tagy pro hledání a znalostní databázi | [K02](#navrh-K02), [K04](#navrh-K04) |
| M38 | Modal, vlastní tagy, našeptávání, posledních 1/2/3/5/vlastní a Simple Chat | [K01](#navrh-K01), [K03](#navrh-K03), [A06](#navrh-A06) |
| M39 | Nastavení, opakované používání tagů, aliasy, MCU a sémantika bez celého slovníku v promptu | [K03](#navrh-K03) |
| M40 | Přidání úkolu do konverzace | [K06](#navrh-K06) |
| M41 | Uvědomění při psaní, ručně či agentem, rozsah zpráv, projekt a jiný řešitel | [K06](#navrh-K06), [K07](#navrh-K07), [A06](#navrh-A06) |
| M42 | Sumarizace diskuse do uzlu | [K08](#navrh-K08), [K09](#navrh-K09) |
| M43 | Začít v Project Structure, nový blok, picker diskuse, agent nebo Simple Chat, připravená instrukce | [K08](#navrh-K08), [K09](#navrh-K09), [A06](#navrh-A06) |
| M44 | Možná vhodnější sumarizace přes workflow | [K10](#navrh-K10) |
| M45 | Šifrování | [D09](#navrh-D09) |
| M46 | Volitelné E2E a komplikace s agenty či hledáním | [D09](#navrh-D09) |
| M47 | Eskalace | [O03](#navrh-O03), [R01](#navrh-R01), [R02](#navrh-R02), [R04](#navrh-R04) |
| M48 | Manažer procesu založí vlákno konkrétního běhu, vysvětlí důvody a vyžádá radu | [R01](#navrh-R01), [R02](#navrh-R02), [R03](#navrh-R03), [R04](#navrh-R04) |
| M49 | Konverzace s více agenty | [A07](#navrh-A07), [A08](#navrh-A08) |
| M50 | Zabránit spontánním reakcím agentů | [A07](#navrh-A07), [A09](#navrh-A09) |
| M51 | Semantic driver pro porovnání schopností a tématu, přihlášení a udělení prostoru | [A10](#navrh-A10) |
| M52 | Snadné hodnocení přínosu, například ikonami | [A11](#navrh-A11) |
| M53 | Sloučení rychlých zpráv uživatelů A a B | [A09](#navrh-A09) |
| M54 | Každý může přidat své oprávněné agenty | [A08](#navrh-A08), [A10](#navrh-A10) |

<a id="overeni"></a>

## 6. Jak posoudit další verzi

### První průchod od otevření po výsledek

1. **Předání směny.** Operátor vybere starší eskalaci, přečte okolí odkazu, rozepíše odpověď, změní filtr a vrátí se. Druhý operátor současně přidá zprávu. Zkontrolovat O02, O05–O07 a Z01–Z02.
2. **Zaměnitelná jména.** Vedoucí zakládá skupinu, dvě osoby odpovídají stejnému dotazu. Pozvaná osoba vstoupí až po prvním příspěvku. Znovu otestovat po odebrání a novém vstupu. Zkontrolovat S02–S07 a Z03.
3. **Od zprávy k úkolu.** Autor sdílí projekt, druhá osoba k němu nemá přístup. Po přidělení práv otevře stejný cíl. Při zápisu úkolu přerušit spojení před vložením odkazu. Zkontrolovat P01–P03 a K06.
4. **Výstup do projektu.** Ze struktury vybrat konkrétního rodiče, v diskusi dvě zprávy, upravit návrh. Poté změnit přístup k cíli a porovnat s platným zápisem. Zkontrolovat K08–K09 a A06.
5. **Soukromá rada.** Dva operátoři projdou žádostí a doporučením u dvou pokusů téhož kroku. V soukromé konverzaci, ve frontě i v Processes ověřit, kde se obsah opravdu objevil. Zkontrolovat R01–R04.
6. **Model a sdílení.** Dva lidé s odlišnými přiděleními použijí osobní agenty. Porovnat náhled s přeneseným vstupem, odvolat sdílení a zkontrolovat cenu po obnovení. Zkontrolovat A02–A04 a A06–A12.
7. **Životní cyklus.** Exportovat dvě dostupné konverzace včetně archivované, zopakovat import, odebrat člena během odběru a obnovit starou kartu. Zkontrolovat D01–D04 a I01–I03.

Scénáře označené jako chybějící či odložené se nejprve ověřují na návrhu s příslušnými rolemi. Prototyp nebo předpoklad má v záznamu vlastní označení. Teprve implementovanou cestu lze hodnotit jako chování produktu.

### Vizuální kontrola před uzavřením úpravy

| Zachytit ve skutečném hostiteli | Při rozboru porovnat |
|---|---|
| Prázdná schránka, úzký filtr, první přijatá pozvánka | Počet opakovaných prázdných hlášek, správná další akce a nepřítomnost textu před přijetím. |
| Krátký přímý chat a hustá skupina s více autory | Umístění prvního a posledního viditelného řádku, počet plně čitelných stejných vzorových zpráv, viditelnost odeslání i bez posunu stránky. |
| Dlouhá historie a otevření z odkazu | Posun při doplnění stránky, zřetelnost cíle, čas a autor po přidání či rozbalení tagů. |
| Dlouhé české názvy, několik tagů, URL bez mezer, víceřádkový koncept | Přetékání, zarovnání, srozumitelnost zkrácení, dostupnost všech akcí klávesnicí v obou barevných tématech. |
| Otevřený výběr, sdílení, hlas, dva výsledky agentů a souhrn | Název konverzace, viditelnost vybraného zdroje, jasné publikum, přesná cena nebo její nedostupnost, snadné zavření bez ztráty textu. |
| Uzavření, odebrání, selhání kontroly souboru a nejistý zápis | Zda je další krok dostupný, text nezakrytý oznámením a chráněný obsah po ztrátě práv odstraněný. |

U každého srovnání zaznamenat velikost okna, zvětšení, téma, stav boční navigace, výšku viditelného přepisu a detailu, počet řad tlačítek pod editorem a případné překrytí. Porovnat stejné množství a délky syntetických zpráv. Výsledky připojit ke konkrétnímu scénáři. Nové snímky nezveřejňovat s provozními daty, přístupovými údaji nebo názvy zákazníků.

### Kde ověřovat skutečný stav

- [Organizační plocha](../../src/UI/CanDoItAll.Collaboration.UI/CollaborationWorkspaceSurface.razor), [přepis](../../src/UI/CanDoItAll.Collaboration.UI/CollaborationTranscript.razor) a [relace stránky](../../src/Modules/CanDoItAll.Modules.Collaboration/Pages/CollaborationWorkspaceSession.cs) určují výběr, koncepty, potvrzení a chování při nejistém zápisu.
- [Soukromá plocha](../../src/UI/CanDoItAll.Collaboration.UI/PrivateConversationsSurface.razor), [přepis](../../src/UI/CanDoItAll.Collaboration.UI/PrivateConversationTranscript.razor), [výběr](../../src/UI/CanDoItAll.Collaboration.UI/PrivateConversationPicker.razor) a [relace stránky](../../src/Modules/CanDoItAll.Modules.Collaboration/Pages/PrivateConversationSession.cs) určují obsluhu osobního rozhovoru. Oprávnění vycházejí z [účtu](../../src/App/CanDoItAll.Web/Collaboration/SharedConversationAccounts.cs), [organizačních pravidel](../../src/Modules/CanDoItAll.Modules.Workspace/ApiAccess/AccountResourceAccess.cs) a [členství](../../src/Modules/CanDoItAll.Modules.Collaboration.Contracts/PrivateConversations.cs).
- [Nástroje agenta a úkoly](../../src/App/CanDoItAll.Web/Components/Collaboration/PrivateConversationTools.razor), [kontrola výstupu](../../src/App/CanDoItAll.Web/Components/Collaboration/PrivateConversationSummaryTools.razor), [žádost o radu](../../src/App/CanDoItAll.Web/Components/Collaboration/ProcessAdviceRequest.razor), [hlas](../../src/App/CanDoItAll.Web/Components/Collaboration/PrivateConversationVoice.razor), [nahrávání](../../src/App/CanDoItAll.Web/Components/Collaboration/PrivateConversationUpload.razor) a [přenosy](../../src/App/CanDoItAll.Web/Components/Collaboration/PrivateConversationArchive.razor) mají vlastní průchody.
- [Zásady rozdělení odpovědností](ui-component-seams.md) a [testovací postupy Collaboration](../testing.md#collaboration-ui-slice) popisují ověření ve vykreslovací komponentě, cvičném prostředí, produkčním hostiteli a izolované databázi.

Při změně funkce aktualizovat chování, prioritu a případné omezení u jejího stávajícího ID. Nový výsledek dostane nové ID. Před změnou stavu ověřit oprávněnou i zakázanou cestu, u vizuální změny porovnat i snímek. Změna vzhledu sama neuzavírá chybějící podnikové chování.
