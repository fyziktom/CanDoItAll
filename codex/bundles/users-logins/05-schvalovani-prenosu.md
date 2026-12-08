# Příjem návrhů na sdílené instanci

**Uživatel předkládá návrh. Sdílená instance ho přijme až na základě výslovného rozhodnutí svého správce.** Stejný postup se hodí pro předání projektu i pro nabídnutí lokálně vyladěného workflow. Liší se význam dokončení. Projekt pak žije na serveru, zatímco autor workflow může dál měnit svou lokální verzi a později předložit další revizi.

## Dohoda mezi žadatelem a správcem

| Aktér | Co mu dovoluje přidělené právo |
| --- | --- |
| Autor na zdroji | Připravit schválený obsah, vidět odchozí seznam souborů a vydat určená data konkrétnímu příjemci. Souhlas s vydáním je nutný už před nahráním do cílové karantény |
| Žadatel na cíli | Odevzdat návrh určeného druhu a rozsahu a vidět vlastní stav. Právo může správce přidělit trvale vybraným účtům nebo jednou pro konkrétní předání. Pozvánka se uplatní až pod určeným ověřeným účtem, s cílovým profilem, expirací a limitem objemu |
| Správce příjmů cílové instance | Prohlédnout povolený obsah návrhu, vyžádat opravu, zamítnout nebo schválit přesně vymezený plán. Pro první firemní režim doporučuji odlišný cílový účet žadatele a schvalovatele. Jediný oprávněný správce může stačit k celému rozhodnutí |
| Vlastník CRM, správce definic nebo bezpečnostní posuzovatel | Vyřešit konkrétní vazbu nebo riziko v rozsahu vlastních práv, pokud je správce příjmů nemá. Správce vidí stav a výsledek posouzení. Citlivé údaje zůstávají v pohledu příslušného vlastníka |
| Správce katalogu | Uvolnit konkrétní revizi workflow nebo procesu pro vybrané publikum. Správce příjmů s oběma právy může zvolit „Přijmout a zveřejnit“. Záznam zachytí obě rozhodnutí. Oprávnění k vykonání definice se přiděluje zvlášť |

Autor v lokální aplikaci vybere cíl. Na jeho ověřené HTTPS adrese se přihlásí a požádá o předání, případně použije předchozí dohodu se správcem. Pro automatický přenos může cíl udělit zdroji krátkodobé pověření omezené na odeslání právě této verze a kontrolu stavu jejího doručení. Cookie správce ani firemní ID token k lokálnímu enginu putovat nemají. Dnešní vzdálený klient je omezený čtecí JSON kontrakt. Pro soubory je vhodný samostatný řízený přenos s limity, pokračováním po přerušení a opakovaným ověřením rozpracované zásilky. [Registr vzdálených instancí](../../../src/Foundation/CanDoItAll.SharedKernel/RemoteInstances/RemoteInstanceRegistry.cs) · [Současný čtecí klient](../../../src/Integration/CanDoItAll.SharedProviders.Http/RemoteInstanceJsonReader.cs)

**Dnešní ruční import má jiná oprávnění.** Projektová stránka umí vyvolat profilový import a editor workflow umí stáhnout vzdálenou šablonu po ověření práva zapisovat do katalogu a komponent. Na sdílené instanci je profilový import provozní obnova. Právo podat návrh má otevřít pouze karanténu. Ruční výběr zásilky může založit stejnou žádost jako odeslání ze zdroje. Existující cestu k přímému importu definice ve sdíleném režimu podmínit pravidly příjmu i ve službě. Oprávněný autor může dál vytvářet místní koncepty. Každé vydání pro firemní publikum musí projít kontrolou oprávnění a verze také při použití dosavadního ovládání katalogu. [Import na projektové stránce](../../../src/Modules/CanDoItAll.Modules.Projects/Pages/ProjectsPage.razor) · [Příjem šablony z editoru workflow](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Pages/WorkflowsPage.razor.cs) · [Ovládání publikace](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Pages/Components/RemoteWorkflowSharingControl.razor)

## Od odevzdání k převzetí

```mermaid
sequenceDiagram
    participant L as Lokální instance
    participant C as Sdílená instance
    participant A as Správce příjmů
    L->>C: Odevzdání oprávněné revize do karantény
    C->>A: Seznam souborů, rizika, rozdíly a cílové publikum
    A->>C: Rozhodnutí pro přesný plán
    alt Schválené předání projektu
        C-->>L: Plán připravený k převzetí
        L->>L: Uzavření zápisů a porovnání schválené revize
        L->>C: Pověření pro shodný obsah a cíl
        C->>C: Kontrola práv a transakční převzetí
        C-->>L: Potvrzení pro přesměrování originálu
    else Schválená samostatná definice
        C->>C: Přijetí připnuté revize podle schváleného publika
        C-->>L: Potvrzení, autor může dál upravovat lokální definici
    else Vrácení nebo zamítnutí
        C-->>L: Důvod dostupný žadateli
    end
```

1. **Odevzdání revize.** Zdroj uloží neměnný snímek, účel, původ, příjemce a otisky. Cíl založí jednu žádost s verzí a uloží bajty do neveřejného prostoru. Neúplné nahrání je možné dokončit či ukončit. Dostupná metadata a oprávnění k nahrání se před každým pokračováním znovu ověří. Změněný obsah vytvoří novou revizi žádosti.
2. **Kontrola na cíli.** Cíl nezávisle přečte manifest, ověří soubory, rozpozná podporované typy, vyhodnotí rizika a vyhledá kandidáty na duplicitu. Výsledkem je verzovaný plán, například „vytvořit projekt, navázat dva řešitele, založit soukromou variantu workflow, vynechat nepovinnou přílohu“. Povinné položky bez rozhodnutí brání přijetí. Změnu, která zasahuje do účelu předání nebo pozměňuje jeho obsah, musí před provedením potvrdit také zdroj.
3. **Rozhodnutí správce.** Správce dostane pohled na přesnou revizi žádosti a vyřeší konflikty. „Vrátit k doplnění“ zachová historii a umožní další revizi. „Zamítnout“ žádost uzavře. „Schválit“ se váže na otisk manifestu, schválené položky, přesná cílová mapování a očekávané verze, publikum, výsledky prohlídky a verzi relevantních pravidel. Změna rozhodného vstupu vyžaduje nový náhled a schválení. Nové kolo nemůže zdědit podpis starého plánu.
4. **Dokončení podle účelu.** Během lidského posuzování lze na zdroji dál pracovat. Při předání projektu zdroj až nyní zastaví nové zápisy, vypořádá rozpracované účinky a porovná **všechny** části původního snímku včetně Files a cizích vazeb. Při shodě vydá pověření k převzetí. Při změně vrátí návrh k aktualizaci. U samostatné publikace se přijímá předložená revize, souběžně rozepsaná další lokální verze jí nepřekáží. V obou případech cíl znovu ověří práva a schválený plán před zápisem.
5. **Zápis výsledku.** Cílová transakce spojí schválený účinek, vazby na připravené soubory a potvrzení pro dané ID operace. Oznámení a zpřístupnění souborů se řídí potvrzením. Stejný příkaz po restartu vrátí stejný výsledek oprávněnému volajícímu. Přijatý projekt získá schválené členství, přijatá samostatná definice nejprve soukromý koncept nebo výslovně schválené vydání. Rozesílání událostí ani úklid nesmějí zpětně změnit úspěšné převzetí v neúspěch. [Obnova zdroje při ztrátě potvrzení](03-transport-projektu.md)

Stav žádosti musí být čitelný i po pádu obou hostů. Použitelné stavy jsou **Nahrávání → Kontrola → Čeká na správce → Schváleno → Převzato** a odbočky **K doplnění**, **Zamítnuto**, **Zrušeno** a **Vypršelo**. Po opravě se žádost vrací ke kontrole nové revize. Nový nález u již schválené revize vrací rozhodnutí ke kontrole a blokuje převzetí. Zrušení, vypršení a převzetí musí být vzájemně výlučný zápis nad stejnou verzí žádosti. Zdroj po vydání pověření čeká na konečný výsledek cíle. Nedostupný server nebo vypršení lokálního časovače nemůže být dokladem, že cíl projekt nepřevzal.

## Co má správce vidět před schválením

Ve frontě potřebuje žadatele, ověřený zdroj a cíl, účel, velikost, počet souborů a otevřených konfliktů, stav kontroly a datum konce platnosti. Detail má ukázat také lidi, kterým se obsah zpřístupní, rozdíl proti předchozí revizi a přehled plánovaných změn existujících dat. Přidání nové firmy nebo přesměrování workflow v používaném projektu je pro posouzení důležitější než počet záznamů v archivu.

**Každý soubor má vlastní řádek.** Zobrazit projekt nebo uzel, bezpečně zobrazenou relativní cestu, původní název, velikost, očekávaný a zjištěný typ, SHA-256, způsob uložení, výsledek kontroly s důvodem a zamýšlenou akci. Seznam zahrnuje i soubory uložené přímo ve Files a externí či neměnné odkazy. Shodná data použitá na dvou místech mají dvě viditelné vazby, byť se fyzicky uloží jen jednou. Filtrovat podle rizika, chybějícího rozhodnutí a vazby na projekt. Dnešní balíček už poskytuje názvy, délky, otisky a kontrolu cest. Cílové posouzení obsahu a schvalovací fronta jsou nová práce. [Manifest dnešního balíčku](../../../src/Modules/CanDoItAll.Modules.Projects/ProjectPackageContracts.cs) · [Kontroly archivu](../../../src/Modules/CanDoItAll.Modules.Workbench/DatabaseTransfer/ProjectPackageArchive.cs)

| Výsledek cílové kontroly | Dopad na schválení |
| --- | --- |
| Povolený soubor s ověřenou integritou a splněnými kontrolami | Lze zahrnout. Správce stále přijímá celý plán a jeho publikum |
| Rozpoznaný skript, spustitelná komponenta, dokument s makry nebo aktivní obsah definice | Ukázat konkrétní důvod a dotčené uzly. Podle firemní politiky zablokovat, vyžádat odborné posouzení, nebo povolit uložení výhradně jako neaktivní artefakt. Spuštění vyžaduje vlastní pozdější rozhodnutí |
| Neznámý typ, nesoulad deklarovaného a zjištěného typu, neprohlédnutelný vnořený obsah, chybějící výsledek povinného skeneru | Zobrazit jako neprověřené. Nad povinnou položkou se přijetí zastaví. U volitelné lze předložit novou revizi bez ní. Obnovená kontrola musí pracovat se stejnými bajty |
| Porušená integrita, nepřípustná cesta, překročené limity, zjištěná hrozba či nepovolené tajemství | Blokovat příslušnou revizi. Běžné tlačítko správce takový zákaz nepřekoná. Vrátit žadateli bezpečný důvod a neprověřený obsah držet mimo běžné soubory aplikace |

Inspekce čte bajty v omezeném prostředí bez jejich spuštění. Rozpoznání typu využije více signálů, včetně obsahu. Samotná přípona, deklarovaný MIME typ i shoda otisku mají omezený význam pro posouzení nebezpečnosti. Náhled skriptu smí být nejvýše inertní text pro oprávněného posuzovatele. Během revize nevykreslovat aktivní dokument na originu aplikace ani automaticky neotvírat externí odkazy. Stejnému přezkumu podléhá i workflow bez jediného souboru, pokud přidává výkonný nástroj nebo předání dat třetí straně. Volitelný firemní antimalware uvést jménem, verzí pravidel, časem a výsledkem. Nedostupnost povinné kontroly musí být odlišitelná od úspěchu. [OWASP, přijímání a kontrola souborů](https://cheatsheetseries.owasp.org/cheatsheets/File_Upload_Cheat_Sheet.html)

**Audit a soukromí.** Zaznamenat aktéra a čas podání či rozhodnutí, revizi plánu, změněnou položku, důvod, výsledek a cílové potvrzení. Citlivé detaily patří do omezeného pohledu žadatele nebo vlastníka dat. Do běžného provozního logu stačí ID žádosti, stav a bezpečný kód důvodu. Přijaté bajty mají cílové řízení přístupu už v karanténě. Vypršení nebo odmítnutí uklidí výhradně privátní data dané žádosti podle nastavené retence. Potvrzení nezbytné pro obnovu předání musí přežít tento úklid. Odebrání přístupu k projektu zabrání budoucímu výdeji dat, neodvolá kopii již vydanou na počítač.
