# 2. Průchod uživatele

[Rozhodnutí](README.md) · [Analýza](01-analyza.md) · [Architektura](03-architektura.md) · [Plán](04-plan.md)

Návrh chování k připomínkám. Názvy v angličtině jsou pracovní popisky pro stávající anglické rozhraní. Příklady ukazují obsah a rozhodnutí, nikoli finální grafiku.

## 1. Přidávám poskytovatele

V **Agents → Providers** vyberu **Add provider**. Zvolím OpenAI, zadám jméno účtu a jednou vyberu nebo uložím klíč. U vlastní služby zvolím konkrétní konektor, adresu a způsob přihlášení. U připojení s jiným účtem přidám další kartu.

| Část editoru | Co potřebuji vidět |
|---|---|
| **Connection** | Jméno, druh služby, cílový server, ověření, správce připojení, síťová omezení a stav připojení. Test připojení neznamená funkční hlas. |
| **Services & models** | Podporované funkce, povolené modely po operacích, výchozí model v rámci dané funkce, poslední zjištění a test. Zde nastavím i hlasy. |
| **Usage** | Kde se používá právě vybraná služba. Rozlišení vlastního nastavení a dědění. Akce k otevření oprávněného editoru a průvodce kontrolou. |

**Private provider** přesunout z ceníku do **Connection**. Nápověda má říct „Této službě důvěřuji pro zpracování obsahu označeného jako privátní. Poskytovatel může využívat další služby.“ U nové Ollamy a ComfyUI je předvoleno Privátní i při adrese mimo localhost. U ostatních přímých připojení je předvoleno Externí. Uživatel smí obě hodnoty změnit u každého typu, včetně veřejného OpenAI. Předvolba se použije jen při založení. U starého odvozeného stavu zobrazit původ a nabídnout potvrzení. Změna důvěry ukáže dopad na použití s omezením **Pouze privátní**. Změna ceny, měny nebo výchozího modelu důvěru nezmění.

Ceny, historie, sdílení a pokročilé parametry se nastavují podle potřeby. Změna záložky stejného připojení zachová návrh a chyby validace. Změna účtu vyžádá vyřešení neuložené práce.

Pod důvěrou uvést samostatný údaj **Umístění výpočtu**. U vlastního serveru správce popíše očekávané umístění. V přehledu se ukáže skutečně doložený stav po službách. U smíšeného profilu např. „2 modely na tomto hostiteli, 1 vzdálený“. V detailu každé operace zobrazit i požadavek na internet, čas kontroly a nejbližší nápravu. Nezaměňovat „server odpověděl“ s „model připraven“.

### Příklad karty OpenAI

**OpenAI · firemní účet** · `api.openai.com` · klíč uložen · poslední načtení dnes v 10.21

| Služba | Volba v příkladu | Co otevřu v detailu |
|---|---|---|
| Chat | Povoleno, 2 modely | Výchozí model, povolené protokoly, nástroje a další parametry dle modelu |
| Decisions | Povoleno, 1 model | Protokol, omezení pouze pro rozhodování, test a pravidla přenosu dat |
| Voice | Dvě ze čtyř operací | Samostatně nahrávka, živý mikrofon, syntéza HTTP a syntéza Realtime |
| Images | Povolena pouze analýza | Analýza, generování a editace mají vlastní výběr i test |

Video se zobrazí jako volitelná funkce až s ovladačem a funkčním zpracováním výsledku. U profilu pouze pro Piper uvidím rovnou předčítání. Nebudu muset vyplnit model chatu, nástroje ani ceny.

### Pohled podle modelů

V **Services & models** přepnu z přehledu po službách na výpis modelů. Oba pohledy upravují stejný návrh. Každá buňka rozlišuje podporu ovladače, dostupný důkaz a moje povolení. Příklad kombinuje vybrané řádky různých připojení pro porovnání.

| Model | Chat | Rozhodování | Analýza obrázku | Tvorba obrázku | STT | TTS |
|---|---|---|---|---|---|---|
| Multimodální model | Povoleno | Možno nastavit | Povoleno | Nepodporováno | Nepodporováno | Nepodporováno |
| Generátor obrázků | Nepodporováno | Nepodporováno | Nepodporováno | Povolit | Nepodporováno | Nepodporováno |
| Whisper na interním serveru | Nepodporováno | Nepodporováno | Nepodporováno | Nepodporováno | Povoleno po zastavení | Nepodporováno |
| Piper | Nepodporováno | Nepodporováno | Nepodporováno | Nepodporováno | Nepodporováno | Povoleno přes HTTP |

Při neznámé schopnosti uvést „Neověřeno“ s možností zadat údaje nebo provést zkoušku. U známé nepodporované kombinace nepovolit zaškrtnutí. V detailu rozlišit editaci obrázku, nahrávku a živý přenos, včetně modelů použitelných jen v jednom režimu. Na úzké obrazovce zobrazit seznam služeb po rozbalení řádku modelu. Stav je čitelný i bez barev.

### Načtení modelů

1. **Find models** řekne, jaký server se bude kontaktovat, a načte nabídku. Při načítání ponechá současné hodnoty, zobrazí postup a umožní zrušení. Pokud služba nemá katalog, zobrazí **Enter model ID** a popis podporovaného protokolu.
2. Výsledek odliší povolené, nové a nerozpoznané položky. Zvlášť ukáže dříve používané modely, které se tentokrát nenašly. Jeden model smí být v několika skupinách služeb. U každého je uveden původ informace. Ceník je samostatný údaj.
3. **Enable** přidá vybraný model pouze k určené operaci v návrhu. **Use by default** určí výchozí model pro tuto operaci na tomto připojení. Ani jedna akce nezmění uložené agenty s vlastní volbou.
4. **Test transcription** a **Test speech** jsou samostatné akce. Před skutečnou zkouškou se zobrazí příjemce, model, posílaný vzorek a možné náklady. U mikrofonu je potvrzení před zachycením zvuku. Uživatel může zkoušku odmítnout a uložit ruční ID jako neověřené, dovoluje-li to protokol a politika.
5. **Review changes** zobrazí dopad na připojení, dědící volby, nekompatibilní hlasy a případnou změnu příjemce. **Save provider** mění jedno připojení. Přechod k jinému poskytovateli u agenta má vlastní potvrzení.

Při chybě rozlišit například „Účet nemá právo načíst katalog“, „Server je nedostupný“, „Načtena jen část nabídky“ a „Služba seznam neposkytuje“. Žádný z těchto stavů nevymaže uložené modely. Úspěšné načtení seznamu nezobrazí zelenou značku ověřeného přepisu.

### Připojuji firemní instanci

1. Ze stávající správy zdrojů vyberu nebo přidám instanci. Uvedu pověření pro daný zdroj pouze jednou. Vidím katalog, který mi vydavatel zpřístupnil.
2. U publikace zvolím konkrétní služby a modely. V poli **Důvěra na této instanci** vyberu **Převzít od vydavatele**, **Privátní** nebo **Externí**. Předvolené převzetí ukáže aktuální výsledek, například „Privátní · převzato z Centrály“. Při místním přepsání zůstane vidět i údaj vydavatele. Vzdálené ceny a parametry jsou ke čtení. Místní omezení a volba důvěry mají vlastní uložení.
3. U nabídky s přístupem jen ke katalogu se zobrazí důvod, proč chybí možnost použití. U staré verze zdroje oznámit, že sdílení audia vyžaduje novější protokol. Nepožadovat po uživateli vzdálený klíč výrobce.
4. Při další synchronizaci vidím přidané možnosti, zrušená oprávnění a dotčená nastavení. Novou schopnost mohu schválit. Zrušené oprávnění nejde vrátit místním přepínačem. [Pravidla přenosu a oprávnění](06-sdileni.md) platí i při otevření starého odkazu.

## 2. Nastavuji agenta

V **Agent settings** vyberu chat, rozhodování, obrázky a hlas nezávisle. Pokud jeden účet zvládá více činností, akce **Use this provider for…** ukáže přehled kompatibilních možností a dopad před potvrzením. Předem nezaškrtne další placené funkce ani nezmění dosavadní individuální volbu. Stejný účet se u jedné operace objeví jednou a pod ním zvolím model a případný protokol.

V **Agent settings → Voice** zůstane přístup k hlasu. Technické parametry serveru a klíč se tu neupravují.

| Ovládání | Příklad interního agenta |
|---|---|
| Hlas | Zapnutý |
| Nastavení hlasu | Vlastní výběr |
| Připojení | Místní hlas |
| Mikrofon | Po zastavení · Faster Whisper · cs |
| Předčítání | Piper · Jirka · WAV |
| Pokročilé volby | Pro nahrané soubory použít stejný přepis. Zobrazit přesné modely a volitelné parametry. |

Jednoduchá volba jednoho připojení předvyplní pouze kompatibilní řádky. Pokud nabízí jen předčítání, bude viditelně vyžadovat dokončení nebo vypnutí přepisu. Nesmí k němu mlčky ponechat původní cloudový mikrofon. Zvolení OpenAI samo nezapne živé streamování.

V pokročilém režimu má každá funkce volby **Use workspace default**, **Choose service** a **Off**. „Výchozí z pracovního prostoru“ ukazuje i skutečný výsledek, například „Místní hlas → Piper → Jirka“. U volby služby lze připnout přesný model nebo vědomě sledovat její výchozí model. Uložený nedostupný model zůstane vidět včetně důvodu a akce **Choose replacement**.

- **Mikrofon** má režim po zastavení nebo živě. Živý režim nezmění přepis nahraného souboru.
- **Nahrané soubory** vybírají operaci nad dokončenou nahrávkou. Je možné je vypnout i při aktivním živém mikrofonu.
- **Předčítání** má vlastní službu a hlas. HTTP a Realtime jsou dvě možnosti syntézy. Tlačítko mikrofonu tedy může být dostupné i bez reproduktoru a naopak.
- Po změně modelu se zobrazí pouze jeho platné hlasy a formáty. Nekompatibilní stará volba se zobrazí jako problém, dokud ji uživatel výslovně neopraví nebo funkci nevypne. Nepoužívat automaticky první hlas.
- **Test with these settings** použije aktuální návrh po kontrole oprávnění. Test nesmí přepsat nastavení jiného agenta ani spustit jeho konverzaci.

### Co se stane se současnou záložkou Voice

Doporučuji nahradit samostatnou technickou záložku odkazem **Workspace defaults → Voice** v Providers. Obsahuje výchozí volby, jazyk, ukázkový text a sdělení o syntetickém hlasu. Ovládání výchozích hodnot má vlastní oprávnění a samostatné uložení. Uživatel s právem na nastavení hlasu musí odkazu dosáhnout i bez práva spravovat poskytovatele.

Stávající `/agents?tab=voice` a odkazy průvodce nejdříve otevřou stejné výchozí volby. Odstranit druhý vstup v hlavní navigaci až po ověření všech odkazů a práv. Ve starém editoru agentů rozšířit [existující sekci Voice](../../../src/UI/CanDoItAll.AgentFramework.Editor.UI/AgentEditorCoreSurface.razor#L404).

## 3. Používám chat

U mikrofonu má být stručně vidět „Po zastavení · Firemní STT · privátní“ nebo „Živě · OpenAI“. Detail **Where data goes** ukáže příjemce zvuku, přepisu, potřebné kontroly a předčítaného textu. Upozorní i na uchování historie. Informace se odvozují ze stejného rozhodnutí jako skutečné volání.

| Stav | Navrhované chování |
|---|---|
| Nahrávám, poté přepisuji | Viditelně odlišit záznam, přenos a přepis. Uživatel může zrušit operaci. U živého zvuku uvést, že již odeslané části nelze vzít zpět. |
| Pole je prázdné a cíl schválen | Zachovat současné chování automatického odeslání v rámci schválené cesty, pokud je povoleno. Nabídnout režim „Vždy nejdřív zkontrolovat přepis“. |
| Koncept obsahuje text či přílohu nebo se mezitím změnil | Připojit konečný přepis a ponechat jej k revizi. Dílčí text nikdy neodesílat. |
| Přepis je privátní a následující krok externí | Vyžádat odeslání potvrzením po přepisu. Totéž platí pro první předání privátní odpovědi externí syntéze. Kontrola smí být sama externí jen po povolení před jejím voláním. |
| Agent nebo profil se během operace změnil | Zastavit operaci, neodesílat dalšímu příjemci, nepřenášet koncept mezi agenty. „Nastavení se změnilo. Zkontrolujte příjemce a nahrajte zprávu znovu.“ |
| Syntéza selhala | Ponechat textovou odpověď. Nabídnout opakování samotného předčítání při známém výsledku a platném cíli. Nevytvářet další odpověď modelu. |

Nastavení **Pouze privátní** patří do pravidel agenta. Uplatní se na chat, hlas, obrazové služby i inferenci použitou nástrojem nebo firewallem. Externí cíle jsou v tomto režimu zakázané i po potvrzení. Pokud je cílem vzdálená služba, které správce důvěřuje, zobrazit třeba „Podniková brána · privátní · sdílená“. Štítek „Lokální“ použít pouze tam, kde existuje samostatný doklad místního provedení. Nástroje pro přenos dokumentů, sdílení konverzací a retence mají vlastní pravidla. Uživatel s právem používat přiřazeného agenta uvidí jen bezpečné názvy schválených příjemců. Právo zapnout hlas mu samo neumožní změnit službu nebo otevřít klíč.

### Při výpadku internetu

Pokud server zjistí potíže s připojením, nabídne nenápadný pruh „Některé služby mohou být nedostupné. Zobrazit dostupné na tomto hostiteli“. Výběr je možné změnit i ručně v době, kdy internet funguje. Samotná změna stavu nesmí skákat mezi řádky rozepsaného formuláře.

| Prvek | Co dělá |
|---|---|
| **Všechny povolené** | Běžná nabídka účtu pro danou operaci. Zachovat i informaci o momentálně omezených cílech. |
| **Na tomto hostiteli** | Nabídne připravené modely na hardwaru provádějícího serveru. U vzdáleného webového přístupu ukázat bezpečné jméno serveru, aby se nepletl s notebookem uživatele. |
| **Bez internetu** | Zahrne také dostupné služby v LAN, které mohou dokončit celou operaci bez internetu. Model za VPN se ztracenou trasou v nabídce nebude. |
| **Pouze privátní** | Nezávislý filtr. Pokud ho vynucuje agent nebo správce, uživatel ho nemůže vypnout. |
| **Ověřit dostupnost** | Bezplatná kontrola příslušného cíle bez generování. Není-li implementována, nabídnout zvlášť ruční test s popisem předávaných dat a nákladů. |

Při výpadku předvolit v nabídnutém pohledu podmínku **Bez internetu** spolu s omezením **Na tomto hostiteli**. Po rozšíření na LAN zůstane podmínka Bez internetu. Filtry nemění výchozí hodnoty pracovního prostoru. Zvolená položka, která přestala vyhovovat, zůstane v poli s vysvětlením. Nedostupná a neověřená připojení budou dohledatelná ve správě. Při prázdném výsledku nabídnout zrušení uživatelského filtru nebo ověření konkrétního cíle.

**Příklad.** Přepis přes Whisper funguje a chat v LAN odpovídá. Předčítání přes cloud není dostupné. V chatu zůstane funkční mikrofon i psaní a u reproduktoru se objeví vysvětlení. U obrázků se může nabízet lokální generování, zatímco vzdálená editace bude nedostupná. Agent s povinným externím kontrolním modelem musí uvést, proč ani lokální model pro chat nestačí. Po návratu spojení nepřehrát mezitím vzniklé odpovědi ani neodeslat koncept bez nové akce.

Pracovní filtr upravuje viditelnost možností. Volba **Omezit toto spuštění** uplatní vybraná omezení i při skutečném provedení podle [pravidel dostupnosti](09-lokalita-a-dostupnost.md). Uživatel vždy uvidí, zda právě mění seznam, konkrétní běh, nebo trvalé nastavení agenta.

## 4. Vybírám službu ve workflow a řeším změnu modelu

Krok pro analýzu obrázku ukáže pouze modely pro analýzu. Krok pro generování zobrazí generátory. Při přepnutí na editaci zkontroluje podporu editace a vstupní formát. Rozhodovací krok nabídne jen schválené kombinace modelu a protokolu. Běžný krok s agentem automaticky nespustí mikrofon ani předčítání.

Budoucí hlasové kroky budou přijímat zvukový artefakt nebo text. Budou mít výslovně vybranou službu a výstup. Živý mikrofon v otevřeném chatu není vstupem dávkového workflow.

V **Check models in use** vidím například „Předčítání → jeden společný výchozí model → agenti, kteří dědí“ a zvlášť agenty s připnutým modelem. Úprava společného nastavení je jediný zápis s náhledem dopadu. Pro vlastní volbu otevřu konkrétního agenta. Pokud nemám přístup, průvodce neodhalí jeho jméno ani počet skrytých vazeb. Změna poskytovatele nebo překročení hranice soukromí není součástí rychlé hromadné opravy.
