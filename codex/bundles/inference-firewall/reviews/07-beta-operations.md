# Provozní ověření inference před aktualizací bety

Tento postup navazuje na [nálezy R01 až R19](05-beta-review.md) a [přejímku](06-beta-work.md). Platí pro web s PostgreSQL 18. Stav testů a modelů je oddělený od podmínek nasazení.

## Životnost placené práce

| Událost | Jak číst záznam | Co dělat |
|---|---|---|
| Nelze ani předat požadavek ovladači | Stav NotSent vyžaduje důkaz o nepředání, například selhání přípravy historie v řízeném obalu. | Zkontrolovat vrácení rezervace a nulový počet přenosů. |
| Přenos se mohl uskutečnit, konečná spotřeba chybí | Případ je nevyrovnaný, částka není známá. Samotné odpojení ani časový limit nic nedokazují o ceně. | Zastavit automatické opakování. Porovnat pokus a přenos s dokladem poskytovatele. |
| Obsah neprošel, protokol potvrdil konečné jednotky | Cenu při známém tarifu započítat jednou. Obsah, skóre ani zvuk nelze vydat. | Prověřit shodu operace, pokusu, fáze vydání a účetního dokladu. Neodvozovat cenu z počtu kontrol ani posluchačů. |
| Dva doklady nesou odlišnou částku | Spor zůstává otevřený. | Zachovat původní i rozdílný doklad a minimální vazbu na přenos. Při úklidu odstranit obsah podle retence. |
| Odvolání přístupu během zpracování | Dříve udělený souhlas nezaručuje vydání. | Ověřit poslední kontrolu před zápisem a před vydáním. Oddělit dokončení výpočtu od potvrzení převzetí klientem. |

Při vyšetřování pracovat jen s oprávněným přístupem k dotčenému datasetu. Pro účely porovnání používat ID operace, inspekce a fyzického pokusu. Nezapisovat výzvy, přepisy, přístupové údaje ani binární přílohy do provozních protokolů. Při výpočtu ceny odlišit známé jednotky od potvrzené peněžní částky. Pro konečné vyúčtování ověřit také měnu, tarif a doklad dodavatele.

## Shoda požadavků a přístup

- Běžná volání `POST /api/decisions` bez hlavičky představují samostatné záměry. Pro jeden záměr může klient vygenerovat neprázdný UUID formátu D a poslat jedinou hlavičku `Idempotency-Key`. Opakování v rámci téhož ověřeného přihlašovacího údaje a kanálu nezahájí další kontrolu ani další placený krok. Při změně přihlašovacího údaje vzniká jiný rozsah. Neopakovat nevyrovnaný požadavek s jiným účtem ani s novým klíčem.
- Odpověď při opakování klíče je stavová chyba 409. Rozlišit `decisions.in-progress`, `decisions.already-completed`, `decisions.idempotency-conflict`, `decisions.result-withheld` a `decisions.reconciliation-required`. Server nearchivuje odpověď k pozdějšímu vydání. Také po 503 s neznámým předáním, ztrátě spojení nebo neúplném auditu nejprve dořešit původní pokus. Nikdy neusuzovat z pouhého HTTP statusu, že lze bezplatně opakovat.
- Volitelné sdílení v C# přes `DecisionHttpClient` a `shareInFlight` platí po dobu běžícího přenosu v jedné instanci klienta. Použít samostatný transport pro jeden důvěryhodný endpoint, přihlašování řídit v transportu, aktuální identitu a oprávnění odvodit z důvěryhodného zdroje. Neměnit hlavičky jiného uživatele na sdíleném HttpClientu. Klíč obsahuje úplné serializované tělo, identitu, záměr a revize. Nic se neořezává, nepřekládá ani nepřerovnává. Čas příchodu mimo tělo nehraje roli. Každý čekající ověří oprávnění samostatně a dostane vlastní deserializovanou odpověď. Odpojení jednoho klienta neruší práci pro ostatní.
- Záznamy přijetí nejsou krátkodobou cache. Časový limit probíhajícího záměru přepne interpretaci na potřebu došetření, neuvolní identitu k opakování. Před kapacitním nasazením sledovat růst tabulky `Prompts_InferenceAdmissions`. Plošným mazáním se ruší ochrana před opakováním. Všechny repliky stejné instance musí mít stejný bezpečně sdílený klíčový okruh ASP.NET Core Data Protection a stejný identifikátor aplikace. Ztráta možnosti ověřit otisk se projeví konfliktem.
- U agentů zachovat ID aktivity, u Simple Chatu ID operace. Ověřit stav původní operace i při chybě SSE. U nástrojů a vedlejších účinků nikdy neslučovat podle podobnosti textu.

## Režimy, hlas a dávkování

Vypnutý firewall nepřidává čekání na dávku detektoru. Zůstává kontrola přístupu, vlastnictví a ceny. Při vynucování se předávání váže k platné revizi. U zadrženého výstupu vyžadovat doložitelné rozhodnutí o vydání. Sledujte zvlášť počet přijatých požadavků, čekání na kontrolu, velikost kompatibilní dávky, počet fyzických přenosů, čas k prvnímu povolenému výstupu, počet odmítnutých a zůstatek nedokončených operací.

Lokální detektor podobnosti umí společné zpracování. Test s A v 500 ms a C ve stejném okně ověřuje, že nečekají na B v 2 s. Testy dalších 1 024 vstupů prověřují rozdělení po 128 a mapování výsledků. Protokoly s jedním vstupem se spouštějí bez umělého okna. Přímé víceotázkové rozhodnutí hodnotí jeden vstup. Texty různých uživatelů se nespojují do jednoho promptu.

U audia odpovídá jeden soubor jedné relaci MediaRecorderu. Zastavení musí převzít i poslední fragment. Nezávislé nahrávky mají vlastní hlavičku a pořadí. U hlasového testu oddělit zamítnutí mikrofonu, chybu média před předáním, placený přepis, kontrolu přepisu, výpočet odpovědi, zamítnutí výstupu a syntézu. Při změně identity se nesmí přehrát ani dříve získané audio.

## Nasazení a návrat

1. Zastavit příjem nových operací na všech replikách a vyčkat na fyzické ukončení přenosů včetně starších generací ovladačů. Došetřit rezervace, inventarizovat revize politiky a zkontrolovat fronty. Nemíchat staré a nové hosty, starý host nezná rezervaci nového záměru.
2. Ověřit [historii a zálohu PostgreSQL](../../../../docs/operations/postgresql-beta-baseline.md), uložit odpovídající binární soubory, profil, workspace a klíče. Na oddělené obnově ověřit zachování profilů, politik a starých dokladů. Migrace `20261223223833_PreserveInferenceAdmissionsAndReceipts` přidává tabulku identit a možnost uchovat minimální údaje pro vyrovnání pokusu.
3. Zkontrolovat smlouvu OpenAPI, zejména povinné `expectedRevision`, `enabled` a protokol cíle. Nepublikovat implicitní vypnutí při neúplném DTO. Okno pro správu se povoluje samostatně. Po jeho zavření, znovuotevření nebo odvolání tokenu nevracet rozpracované čtení.
4. V izolované skupině zapnout dohled. U každé verze modelu, otázky a pravidla určit vlastní hranici pro bezpečné případy. Před vynucením použít nezávislou přejímku s ručně posouzenými rodinami. Známé syntetické dvojice slouží k regresi. Neprohlašovat úspěšný HTTP přenos za důkaz bezpečného chování modelu.
5. Zastavit rozšiřování při úniku výsledku, chybném účtování, nevysvětlených prodlevách nebo chybných rozhodnutích nad dohodnutou mez. Změnu pravidla vrátit novou autorizovanou revizí. Při návratu aplikace odstavit hosty, zachovat důkazy i novější zápisy a obnovit související zálohu po vyrovnání rozdílů. Nesnižovat schéma pod běžícím provozem.
