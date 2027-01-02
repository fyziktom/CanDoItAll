# Soukromé konverzace v osobním a sdíleném pracovním prostoru

Tento záznam popisuje implementovanou část [návrhu E1 až E9](collaboration-conversations-plan.cs.md#plan).
Přehled rolí, návrhy rozhraní a mezery pokrývají [podnikové scénáře Collaboration](collaboration-enterprise-ux.cs.md).
Pro ověření použijte [testovací sady Collaboration](../testing.md#collaboration-ui-slice).

## Kdo může číst a zapisovat

Organizační diskuse na `/collaboration` mají vlastní pravidla. [Kontrola původního zadání](collaboration-agent-chat-review.cs.md) popisuje společné funkce i zbývající rozdíly.
Na `/conversations` pracuje buď ověřený místní operátor aktivního profilu, nebo
přihlášený uživatel sdíleného pracovního prostoru. Místní operátor může založit
skupinu pouze s agenty. V tomto režimu nejsou k dispozici pozvánky, udělování
přístupu jiné osobě ani soukromé HTTP API.
Web ověřuje aktivní uživatelskou relaci a identitu při každé operaci. Správcovská
relace, API klíč ani přístup k projektu samy o sobě soukromou schránku neotevřou.
Původní přispěvatelé se při migraci nestávají členy konverzací.

- Pro dvojici účtů vznikne jediná přímá konverzace. Oba účty v ní mohou číst hned.
- Skupina pojme nejvýše 50 lidí včetně vlastníka a dosud nepřijatých pozvánek.
  Vlastník zve a odebírá členy. Příjemce pozvánky může přijmout nebo odmítnout.
  Bez výslovného zahrnutí historie vidí zprávy až od přijetí. Přístup k předchozím zprávám může nabídnout vlastník při pozvání.
- Opuštění i odebrání ukončí konkrétní členství. Nové přijetí založí nový rozsah
  čtení. Ověření identifikátoru a stavu členství chrání také změny ze staré karty.
- Každý člen má vlastní hranici přečtení a archiv. Tlačítko pro přečtení potvrzuje
  konkrétní poslední zprávu. Nová zpráva vrátí archivovanou diskusi do schránky.
  Lokální ikona Conversations shrnuje oba počty, tlačítko Work inbox ukazuje organizační část.
- Stránka kontroluje změny po pěti sekundách. Historii čte po 50 zprávách
  a podporuje přímý odkaz na zprávu. Rozpracovaný text i pozice při přepínání
  zůstávají v paměti stránky pro konkrétní členství. Obnovení celé stránky je zahodí.

## Sdílení bez změny členství

V nabídce **Share** zvolte podle toho, co příjemce potřebuje udělat.

| Potřeba | Postup | Hranice přístupu |
| --- | --- | --- |
| Předat text ke čtení | **Read-only link**, vybrat účet, zkontrolovat kód účtu a dobu 1, 7 či 30 dnů. Odkaz předejte sami. | Odkaz vyžaduje přihlášení vybraného uživatele. V původním vlákně nevznikne zpráva, pozvánka ani záznam nového účastníka. |
| Zpřístupnit pokračování | Před vytvořením odkazu zapnout **Include new messages**. | Standardně je poslední zpráva pevně určena při vytvoření. Volba přidá i další příspěvky do expirace či odvolání. |
| Zkontrolovat čtenáře | **My links** ukazuje platnost a první otevření. Přístup lze odvolat. | Znovu se kontroluje identita, platnost a členství autora. Odvolání nezabrání použití textu dříve zkopírovaného mimo aplikaci. |
| Přizvat kolegu k odpovědi | **Invite person**, kontrola historie a přijetí pozvánky. | U dvojice vzniká nová skupina s převzatým textem a vybranými přílohami. Soukromá dvojice zůstává samostatná. Z původního chatu se dál automaticky nic nekopíruje. |
| Soukromě požádat agenta | Vyberte agenta, poslední zprávu rozsahu, počet zpráv a otázku. Zkontrolujte náhled. | Agent dostane vybraný text v mezích 10 zpráv a 4 000 znaků. Pro běžné společné odpovědi jej přidejte jako účastníka skupiny. |

Čtecí odkaz zahrnuje text dostupný sdílejícímu. Neuděluje přístup k původním souborům ani k cílům pracovních odkazů.
Odkaz na skupinu nebo konkrétní zprávu otevřený před přihlášením zachová cíl i při opravě hesla.
Po přihlášení se znovu ověří členství. Cílem může být pouze známá cesta s platnými identifikátory.
**Excerpts** spravuje dřívější výřezy. Přidělení práva číst celé vlákno a odeslání kontextu modelu jsou dvě nezávislé operace.
V osobní instanci není dostupné sdílení dalším účtům.

### Osobní konverzace a historie

V **New conversation** vyberte **Agents** pro diskusi s účastníky ve vlákně
nebo **Simple Chats** pro samostatné konverzace s vybranými definicemi.
Najednou lze otevřít až tři okna. Každé dostane vlastní historii a rozepsanou
zprávu. Otevření okna samo neodesílá žádný obsah modelu.

V **Floating chats** přepněte mezi **Agents** a **Simple Chats**. Historie se
načítá po stránkách až při otevření. Z náhledu lze pokračovat přímo v původním
okně. Seznam Simple Chats zahrnuje osobní konverzace založené v aplikaci.
Konverzace jiných účtů a volání z API se zde nezobrazují.
Každá záložka si při přepnutí pamatuje filtr, počet načtených položek, vybraný
náhled i posun. Po návratu se obsah znovu ověří. Zavření průvodce nové konverzace
vrátí původní historii. V průvodci lze mezi záložkami přepínat bez ztráty výběru
Simple Chats a rozepsaného tématu.

### Přechod ze soukromého chatu do skupiny

Při přizvání člověka nebo agenta zkontrolujte číslo poslední zprávy a výběr v **Include all chat files**.
Výchozí výběr zahrnuje všechny přílohy v kopírovaném rozsahu, i na starších stránkách.
Stejnojmenné verze rozlišíte podle čísla zprávy, autora a velikosti.
Jedním potvrzením lze zkopírovat až 128 MiB. Další dávku lze přidat po založení skupiny.
Do skupiny se přenesou samostatné kopie včetně náhledů. U vynechaných souborů se skryje i jméno.
Přidání agenta samo neodesílá soubory modelu. Tagy a odkazy na pracovní objekty zůstávají v původní diskusi.

V dříve vytvořené skupině může její vlastník otevřít **Share → Group files**. Nabídka se objeví,
pokud se přes uložený záznam o založení podaří dohledat chybějící přílohy původních zpráv.
Zkontrolujte seznam účastníků a pozvánek, označte potřebné verze a potvrďte **Share selected files**.
Kopie se doplní do odpovídajících zpráv a mohou je číst všichni s přístupem k těmto zprávám.
Změna okruhu příjemců vyžaduje opětovnou kontrolu. Samotná shoda názvu souboru k obnově nestačí.

V existující skupině lze v **Participants** i **Share** zvolit rozsah pozvánky.
Přístup k historii zahrnuje přílohy i zprávy odeslané během čekání na přijetí.
Bez historie jsou dostupné pouze zprávy a soubory odeslané po přijetí.
Přijetím zaniknou dosavadní čtecí odkazy tohoto příjemce do stejné skupiny.
Odchod ani nové přijetí jejich platnost neobnoví. Odmítnutí pozvánky je ponechá v platnosti.

### Kdo uvidí odpověď agenta

**Ask AI** vedle zprávy slouží ke společné diskusi. Vyberte jednoho až tři své agenty,
rozsah 0 až 10 posledních zpráv a samostatně zaškrtněte až pět příloh chatu.
Kopírování přílohy do skupiny samo o sobě nedává pokyn odeslat ji modelu.
Volbou **Find earlier chat files** najdete i starší soubory před načtenou historií.
Při **No recent messages** zůstanou vybrané soubory součástí žádosti.
Zkontrolujte náhled včetně autorů a čísel zpráv. **Post and ask** vloží otázku
a následné odpovědi do skupiny. Každý vybraný agent dostane stejné podklady.

Všichni aktivní členové musí mít přístup ke zdrojovým zprávám. Přijal-li někdo
pozvánku bez historie, vynechte při společném dotazu starší přílohy i citace,
které nevidí. Pokud se před potvrzením změní diskuse nebo členství, otevřete
náhled znovu a zkontrolujte aktuální výběr.

V dialogu **Share → Agent** přidá volba **Add to conversation** agenta
mezi účastníky. Volbou **Ask privately** se můžete jednorázově poradit
s jedním agentem bez jeho přidání. Vyberte úsek zpráv a v náhledu zaškrtněte
přílohy z tohoto úseku, které má agent přečíst. Odpověď uvidíte jen vy.

Pro soukromou konzultaci otevřete v postranním panelu **Agents → Add to request**.
Můžete vybrat až tři agenty, úsek až pěti zpráv a samostatně až pět souborů
z načtené historie. Automatické názvy příloh se do citací nevkládají.
Názvy, které někdo napsal přímo do textu zprávy, v citacích zůstávají. Po načtení další
historie použijte **Refresh sources**. Soubory, které jsou nadále na stránce,
zůstanou zaškrtnuté. Výsledek se do skupiny automaticky nevloží.
**Add suggestion to draft** vloží odpověď do konceptu, který před odesláním můžete upravit.

## Odpovědnost modulů

Modul Collaboration vlastní členství, pořadí zpráv, potvrzení operací a tagy.
Jeho session koordinuje čtení, zápisy a rušení opožděných požadavků.
Projekt Collaboration.UI přijímá typované rozhraní pro zobrazení a uživatelské akce.
Web připojuje adresář, ověřenou identitu, cílové moduly, předání agentům a hlas.
Žádný odkaz nepřenáší oprávnění svého autora.

| Funkce | Chování a omezení |
| --- | --- |
| E3 Odkazy | Vyhledejte projekt nebo zadejte `název projektu / položka`. Karta nese druh a identitu cíle včetně generace projektu. Při zobrazení i otevření se znovu ověřuje přístup. Text napsaný autorem zůstane společný všem členům. |
| E3 Navigace | Struktura otevírá konkrétní uzel včetně již dostupného souboru, úkolu a projektových uzlů definic. U naplánovaného úkolu lze zvolit Gantt. Označení řádku neotevírá editor a nemění plán. Při novém vytvoření projektu původní odkaz nevybere stejnojmennou položku. |
| E4 Tagy | Ikona štítku otevře výběr posledních 1, 2, 3 nebo 5 zpráv končících právě touto zprávou. Vlastní počet může být až 50. Napište vlastní tag, vyberte dříve použitý nebo si vyžádejte návrh přes **Suggest with AI**. Kliknutím na uložený tag se otevřou výsledky v přístupné historii. Výsledek otevírá okolí přesné zprávy. |
| E4 Úkoly | **Draft with AI** vychází z kontrolovaného výběru posledních zpráv. Neposlaný koncept vyžaduje samostatnou volbu. **Assign details** otevře stejný editor jako v Ganttu. Až potvrzení úkolu provede kontrolu oprávnění a zápis. Pokud selže odkaz, opakujte jen vložení odkazu. Při nejistém výsledku ověřte projekt. |
| E7 Hlas | Mikrofon vedle vstupního pole spustí diktování podle nastavení pracovního prostoru. Zastavení připojí přepis ke konceptu, zrušení ponechá koncept beze změny. Reproduktor u zprávy spouští a zastavuje čtení jejího textu. Skrytí stránky a opuštění konverzace uvolní zvukové prostředky. |
| E8 Agenti v chatu | Zvolte **New agent chat** nebo **New conversation → Chat with agents**. Každý aktivní člen skupiny spravuje až tři vlastní agenty přes počet účastníků. **Send** pouze uloží zprávu. U **Ask AI** se do 4 000 znaků počítá otázka, seznam zaškrtnutých souborů a celé citované zprávy včetně instrukcí. Odpovědi se zobrazí ve skupině s označením AI. |
| E7 a E8 Návrhy | V panelu **Agents** vybíráte soukromý dotaz, souhrn, tagy nebo název úkolu. Výchozí výběr zpráv i souborů je prázdný. Text žádosti včetně instrukcí smí mít 4 000 znaků. Každý agent má vlastní výsledek a vykázané využití. Další žádost vyžaduje nový výběr agentů. |
| E3 Přílohy | **This chat** odešle po kontrole samostatnou zprávu s přílohou. Koncept ponechá beze změny. **Save to project** uloží soubor do Workbenche a přidá do konceptu odkaz. Příjemce odkazu potřebuje oprávnění k souboru v projektu. |
| E3 Katalog | V dialogu odkazu vyberte zdroj v poli Look in. Přímé hledání podporuje také předpony `contact:`, `account:`, `opportunity:`, `interaction:`, `workflow:`, `process:`, `workflow-run:` a `process-run:`. Adresář nabízí necitlivé osoby. Další karty CRM vyžadují oprávnění operátora. Odkazy na běhy respektují přístup k definici a časové okno aktivit 30 dní. Prohlížení samo nespouští běh. |
| E5 Procesy | Žádost o přepracování nese identitu běhu, kroku, pokusu a dvojice operátorů. Žadatel si může v aktivním požadavku zobrazit posledních 20 doporučení. Změna pokusu či ztráta přístupu uzavře předchozí vazbu. Rozhodnutí zůstává v Processes. |
| E6 Historie | Vlastník může pokračovat ve své původní relaci, přenést zkontrolovaný výňatek do konceptu nebo zpřístupnit nejvýše deset po sobě jdoucích výměn. Odvolatelný odkaz je vázán na konkrétního příjemce, členství a revizi. Příjemce čte jen schválenou část po ověření práv k agentovi a kontextu. Odvolání neodstraní už odeslanou textovou kopii. |
| E7 Návrhy | Uživatel předem vidí podklad. U Simple Chatu zvolí definici a vytvoří soukromou relaci. U krátkého souhrnu v chatu může zvolit také dostupného agenta. Uložení do projektu, tagování a odeslání zprávy mají vlastní potvrzení. |
| E8 Zapojení agentů | Pro každý požadavek se vede stav, výsledek, zpětná vazba a spotřeba. Obnovení seznamu nevolá poskytovatele. Přihlášení agenta k tématu je dobrovolné. Shoda slov nad sloučenými zprávami proběhne místně. Model dostane podklady až po výslovném potvrzení. |
| E9 Přenos | Export JSON do 8 MiB obsahuje citlivé texty. Verze 2 pojme až deset konverzací. Import podporuje také verzi 1, kontroluje obsah proti autorizované historii a neumožní zkrátit uloženou kopii. Opakování nevytváří duplicitní kopie ani zprávy. |
| E9 Odstranění | Vlastník může přesunout svoji kopii do koše, obnovit ji nebo ji po potvrzení trvale odstranit. Ztráta členství zablokuje čtení a obnovu. Zůstane možnost odstranit vlastní kopii a omezený záznam o operaci. Původní konverzaci a kopie ostatních uživatelů tyto operace nemění. |
| E9 Klienti | [Popis API a odběru změn](../private-conversation-api.md) uvádí přesná oprávnění přihlášeného uživatele, omezení, identifikátory operací a chování při přerušení SSE. |

### Publikace do projektu

Ve struktuře projektu lze otevřít výběr konverzace od kořene, fáze nebo běžného bloku.
V konverzaci lze také nejdříve napsat návrh a potom vybrat projekt a rodiče.
Publikace znovu ověří členství, životnost projektu, rodiče a oprávnění k zápisu.
Každá schválená verze je samostatný blok. Čtenáři projektu získají jen schválený
název a text. Vazba na zprávy zůstává v soukromé evidenci operací.

Každý návrh přes Simple Chat zakládá vlastní soukromou relaci a vyžaduje oprávnění
ke čtení, správě i spouštění Simple Chats. Ruční návrh na těchto právech nezávisí.
Výběr pro souhrn může zahrnovat nejvýše 8 000 po sobě jdoucích viditelných zpráv
a dva miliony znaků. Náhled dělí text po celých zprávách na části po nejvýše
50 zprávách a 12 000 znacích. Jednu delší zprávu nelze do tohoto souhrnu zahrnout.
U každé části se zvlášť schvaluje předání modelu nebo se napíše vlastní text.
Dokud nejsou potvrzeny všechny části, nelze zveřejnit společný výsledek.
Novější příchozí zprávy nemění už vybraný rozsah. Samostatný požadavek na
tag či název úkolu vychází z jednoho okna viditelných zpráv.
Pro krátký souhrn v panelu **Review** lze zvolit agenta do limitu deseti zpráv a 4 000 znaků včetně instrukcí.

Pokud není jisté, zda zápis proběhl, zopakujte kontrolu stejné operace
a ověřte stav v cílovém projektu nebo v Simple Chats. Nový požadavek může
vytvořit další blok nebo způsobit další účtování. Uživatelské rozhraní při
neznámém výsledku automaticky neodesílá podklady znovu.

### Souhrn a navazující úkoly přes workflow

V **Review** nastavte první a poslední zprávu. Pro starší historii zadejte číslo
první zprávy. **Summary and tasks with workflow** uzamkne tento rozsah včetně
zpráv mimo aktuální stránku. Nová zpráva ani rozepsaná odpověď do výběru nevstoupí.
V seznamu vyberte až pět přímých textových příloh nebo sešitů XLSX. Stejnojmenné
soubory rozliší odesílatel a číslo zprávy. Nezaškrtnuté soubory se v náhledu pro
model neobjeví. Zpráva, do které člověk sám napsal název souboru, zůstane textem.
Pro snímky a další netextové podklady použijte nejprve agenta s příslušnou podporou.

Sdílený účet potřebuje čtení a spouštění workflow i přímé oprávnění číst a spustit
danou definici. Nabídka obsahuje podporované aktivní textové definice s posledním
voláním modelu před koncem. Povinný vstup může být pouze text v `$.text`.
**Run workflow** spustí vybranou verzi po další kontrole přístupu a souborů.
Náhled včetně pokynů a výtahů musí mít nejvýše 8 000 znaků. Delší výběr zkraťte
nebo využijte postupné shrnutí přes Simple Chat. Obsah náhledu dostane poskytovatel
a může se uchovat v historii běhu. Nejasný výsledek nejprve prověřte v historii.

Workflow vrací JSON s textem `summary` a polem `tasks` pro nejvýše osm návrhů.
Přesný tvar je v náhledu. Zkontrolujte text a zvolte **Save to Project Structure**.
Schválení bloku samo nevytvoří žádný úkol. Každý návrh otevřete samostatně,
zkontrolujte termín a přiřazení v **Assign details** a potvrďte. Úkol vznikne
v hlavním backlogu stejného projektu s odkazem na blok. V konverzaci uvidí čtenáři
s přístupem k úkolu jeho aktuální název a odkaz. Ostatní dostanou u samotného odkazu
vysvětlení bez názvu. Kopírování originálů pod konkrétní úkol se zapíná zvlášť pro každý návrh.
Neschválené návrhy jsou součástí otevřené kontroly a po jejím zahození je nelze
obnovit z uloženého bloku.

## Projekty a výběr cíle

Úkoly, publikace souhrnů a uložení souboru používají stejný seznam projektů. Filtr podle stavu a hledání názvu se uplatní před stránkováním.
Karta zobrazuje stav, roli a fázi. Chybějící oprávnění se projeví už při výběru. Zápis znovu ověří oprávnění i identitu projektu.
V panelu **Review** lze vybrat kořen nebo otevřít mapu vhodných fází a bloků. Vyhledávání zachovává cestu od kořene ke shodám.
Jde o omezený pohled na dostupné cíle zápisu. Přesuny a změny struktury patří do editoru projektu.

## Návrh úkolu z konverzace

V **Text ending at** vyberte konec úseku a až pět zpráv. Nezávisle na textu lze z načtené historie
vybrat nejvýše pět souborů z různých zpráv, včetně příloh převzatých z původního chatu.
Změna délky textu zachová vybrané soubory. Po změně načtené historie zvolte **Refresh sources** a podklady znovu zkontrolujte.
U každého souboru zkontrolujte jeho zařazení v náhledu. AI dostane obrazová data nebo obsah textu.
U sešitu XLSX se připraví text s listy, údaji o pozici a hodnotami buněk.
Pokud sešit přesáhne 20 listů, 500 řádků, 64 sloupců nebo celkový textový limit 24 000 znaků, připravte menší výřez.
Návrh nepoužívá zkrácené čtení bez upozornění. Přístup k souboru projektu pro model se kontroluje zvlášť.
Při změně obsahu mezi náhledem a odesláním se vyžaduje nová kontrola.

Volba **Copy original files under this task** určuje publikaci originálů jako podřízených souborů úkolu.
Projekt tak může poskytnout kopii dalším oprávněným čtenářům. Při výpadku ukládání pokračujte v témže návrhu.
Potvrzený úkol a již uložené soubory se při opakování znovu nevytvářejí.


Agent může navrhnout název, popis, kritéria dokončení, začátek v UTC, délku práce a jméno řešitele.
Adresář pracovníků se modelu neposílá. Přiřazení vyžaduje jednoznačnou shodu s dostupným aktivním pracovníkem.
Zkontrolujte údaje doplněné aplikací, pokud některé hodnoty ve zprávách chyběly.
Při ručním zadání se model nevolá. V editoru **Assign details** použijte **Apply to draft**.
Tím se změny přenesou do návrhu. **Create task and link** vytvoří úkol v hlavním backlogu a vloží odkaz do konverzace.

## Tagy vybraných zpráv a hledání

V **Chats** má každá nalezená konverzace jeden řádek s počtem odpovídajících
zpráv v celé přístupné historii. Kliknutí otevře konverzaci. **Messages**
ukazuje jednotlivé shody a kliknutí zvýrazní přesnou zprávu. Obě záložky sdílejí
filtr a každá si pamatuje svou stránku až do změny filtru.
Příchod nové zprávy během čtení historie zachová rozepsanou
odpověď a místo v historii. Po odeslání se konverzace vrátí k nejnovějším zprávám.

Nástroj **Tags** umožňuje změnit poslední zprávu, počet předcházejících zpráv ve výběru a použít rychlé značky.
Například vlajku uloženou jako `marker:flag` najdete opět kliknutím na stejnou ikonu v hledání. Výsledek otevře a zvýrazní přesnou zprávu.

Při psaní se v editoru i v hledání rozbalí nabídka tagů ze zpráv, které smíte číst.
Návrh lze vybrat myší nebo šipkami a klávesou Enter. Escape zavře nabídku.
Enter a čárka přidávají vlastní tag. Kliknutím na křížek odeberete tag z návrhu
nebo filtru. Dříve uložené tagy na zprávách tím zůstávají zachované.
Lze vybrat až 12 různých tagů včetně ikon. **All** hledá zprávy se všemi vybranými
tagy, **Any** stačí jeden z nich. Každá odpovídající zpráva se zobrazí jednou.

Výsledky zůstávají otevřené při procházení chatů, zpráv i účastníků. Pomocí
**Chats** přejdete do konverzace, pomocí **Messages** přímo na označenou zprávu.
Každá záložka si drží vlastní stránku. Tlačítky Zpět a Vpřed lze obnovit i předchozí
kombinaci tagů, režim shody a otevřenou zprávu. Křížek zavře hledání ve stejné složce.
Obnovení stránky načte příslušnou stránku výsledků znovu. Rozepsané filtry,
pozice posuvníku a koncepty zpráv se do adresy neukládají.

Hodnota `tagFilter` je chráněná pro konkrétní účet a databázový profil.
Odkaz na hledání nedává jinému uživateli právo číst konverzaci. Pro zpřístupnění
vlákna použijte **Share**. Nové tagy z jiné relace se mohou projevit až po uplynutí
platnosti výsledků. **Refresh** si vynutí nové hledání hned.
Podrobnosti popisuje [návrh navigace a testů](collaboration-tag-search-navigation.md).

**Suggest with AI** připraví náhled instrukcí a vybraných zpráv do 12 000 znaků.
Při změně počtu zpráv se předchozí náhled zneplatní. Z první stránky přístupných
tagů se do návrhu přidá nejvýše šest názvů nalezených v textu. Toto hledání zatím
nerozpoznává synonyma. Nastavení `WebHost:Collaboration:Conversations` umožňuje
správci určit výchozí počet zpráv `TagMessages` a definici Simple Chatu `TagDefinitionId`.

Teprve **Send preview to Simple Chat** odešle náhled vybrané definici. Vznikne
soukromá relace a poskytovatel může požadavek účtovat. AI navrhuje zpravidla dva až
pět krátkých témat v jazyce zpráv. Návrhy se vloží přímo do editoru vedle ručních tagů.
Teprve **Save tags** uloží celý výběr najednou pro čtenáře označených zpráv.
Ručně lze přidat tagy i bez oprávnění k modelu. Stejný editor nabízí **Review** při
volbě **Topic tags**. Návrhy agentů lze pro souvislý rozsah zpráv zkontrolovat před
uložením v dialogu **Tags**.

## Diktování a předčítání

Nový profil OpenAI nabízí živý přepis `gpt-live-transcribe` a čtení `gpt-realtime-2.1-mini`.
Přístup k poskytovateli a k hlasovým funkcím musí být povolen. Sdílený účet vyžaduje práva pro čtení i spouštění agentů. Bez nich zůstává dostupný textový chat. Mikrofon vedle editoru zobrazí průběžný text.
Zastavení vloží výsledek do návrhu, zrušení ponechá původní text. Konverzace zprávu sama neodešle.
Spouštěč sdílené ukázky jednorázově aktualizuje původní ukázkové volby, pokud stále odpovídají původní konfiguraci.
Ručně vybraná lokální služba i vypnutý hlas zůstávají zachovány.

V ozubeném kolečku **Conversation settings** spravujete hlasy lidí ze svých aktivních konverzací.
**Notifications** nastavuje přesný počet nebo jen indikaci nepřečtených zpráv v seznamu. **Display** skrývá čas a tlačítka čtení.
Zobrazení se ukládá pod identitou účtu v daném prohlížeči, hlas osoby v databázi pro dvojici posluchač a mluvčí.


V rozhovoru mezi lidmi se používá hlasové nastavení pracovního prostoru.
Diktování ani předčítání zprávy člověka nespouští agenta. Sdílený účet potřebuje
oprávnění ke čtení a spouštění agentů. Tlačítko **Voice** umožní vybrat hlas aktivního
účastníka ze seznamu podporovaného poskytovatelem. Volba se ukládá pouze pro
dvojici posluchač a mluvčí a platí pro všechny jejich konverzace. **Workspace default**
osobní volbu odstraní. Při čtení odpovědi agenta se místo osobní volby ověřuje
oprávnění k danému agentovi a používá se jeho vlastní hlasový profil.

Zvuk z mikrofonu nebo text zprávy může opustit aplikaci a poskytovatel může
službu účtovat. Živý režim mikrofonu posílá zvuk během diktování. Při odepření
mikrofonu nebo nedostupné hlasové službě lze pokračovat psaním.

## Centrální nastavení

Správce hostu nastaví v sekci `WebHost:Collaboration:Conversations` hodnoty pro oba režimy.
Při použití proměnných prostředí odpovídá například `WebHost__Collaboration__Conversations__SummaryMessages=10` deseti posledním zprávám.
Po změně restartujte host. Rozsahy i neprázdnost vyplněných identifikátorů ověřuje při spuštění.

| Akce | Výchozí počet zpráv | Přípustné nastavení | Volitelná předvolba |
| --- | --- | --- | --- |
| Úkol | `TaskMessages` 5 | 1–5 | `TaskAgentId` |
| Souhrn | `SummaryMessages` 5 | 1–50 | `SummaryDefinitionId` |
| Tag | `TagMessages` 1 | 1–50 | `TagDefinitionId` |

Předvolba pracuje s identifikátorem agenta či definice Simple Chatu. Sama neudělí přístup ani nespustí placený požadavek.
Pro každé prostředí zvolte existující cíle dostupné daným uživatelům. Samostatný administrační formulář pro tyto volby zatím chybí.
Hlas se nadále spravuje v nastavení pracovního prostoru, v profilu agenta a v osobních volbách posluchače.

### Hledání podle tagů

Ve **Settings → Workspace → Conversation search** může místní vlastník nebo správce sdílené
instance upravit dobu platnosti výsledků i počet uchovaných stránek. Hodnoty jsou společné
pro celou instanci. Každá otevřená relace má vlastní výsledky a při příštím použití zaznamená
změnu limitů. Platnost stránky se počítá od načtení a dalším zobrazením se neprodlouží.

| Klíč v sekci `WebHost:Collaboration:Conversations` | Výchozí hodnota | Rozsah |
| --- | --- | --- |
| `TagSearch:LifetimeSeconds` | 90 sekund | 1–300 |
| `TagSearch:MaxPages` | 12 stránek | 1–50 |

Například `WebHost__Collaboration__Conversations__TagSearch__LifetimeSeconds=60` nastaví
minutovou platnost po restartu hostu. Tlačítko **Save search limits** má přednost před
konfigurací a změnu provede bez restartu. **Use configured limits** vrátí oba parametry
ke konfiguraci načtené při spuštění. Soubor `conversation-search.json` v adresáři Control Plane
uchovává nastavení správce i po restartu. Neobsahuje vyhledávané tagy ani zprávy.

### Kontrola souborů

Pro kontrolu souborů nastavte `WebHost:Collaboration:Transfers:LocalClamAvPort` na port místního démona ClamAV.
Při nedostupnosti kontroly se soubor neuloží. Maximální velikost je 8 MiB. U obrázků se navíc ověřuje formát a limit 24 megapixelů.

## Nasazení a ověření

Pro zachované předběžné profily nejprve projděte
[postup přechodu na beta baseline](../operations/postgresql-beta-baseline.md).
Migrace `20261231160557_PrivateConversations` přidává šest tabulek za migraci historie E1.
Migrace `20261231172347_ConversationContinuity` přidává sedm tabulek pro sdílení,
agentní účast, přenosy a potvrzení operací. Nepřepisuje dosavadní zprávy.
Migrace `20261231211334_ConversationAgentChats` přidává vazby mezi členstvím a agentem,
původní výběr agentů u potvrzení založení a identitu agenta u odpovědi.
Migrace `20270101052143_PrivateConversationReadGrants` přidává tabulku `Collaboration_ThreadShares` a volitelný rozsah historie členství.
Stávajícím uživatelům sama nic nezpřístupňuje. Při nasazení použijte standardní migrace aplikace po záloze profilu.

Migrace `20261231222809_ConversationExperience` přidává přílohy, osobní volby hlasu a kontrolní otisk detailů úkolu.
Úplný návrhový model zůstává v projektu CanDoItAll.Migrations.PostgreSql.
Na kopii databáze ověřte nejprve aktualizaci, opakovaný start a oprávnění účtů.
Před nasazením vytvořte zálohu. Po zahájení provozu by návrat migrace přes
`Down` odstranil soukromá data. Při problému zastavte zápisy a zachovejte data
pro opravu či řízenou obnovu. Původní instance ani její databáze nejsou testovací prostředí.

Automatizované scénáře používají dočasné databáze, oddělené profily prohlížeče,
lokální odpovědi modelu a syntetický zvuk. [Živý test](../testing.md#collaboration-ui-slice)
je samostatný a vyžaduje výslovné povolení. Používá skutečné poskytovatele pro
syntetické textové zprávy. Pro skutečnou hlasovou službu je třeba samostatně ověřit
nastavení poskytovatele, oprávnění mikrofonu a účtování.

### Kontrola stránkování

`CollaborationLoadTests` naplní izolovaný PostgreSQL, zachytí dotazy EF a ověří
skutečné plány přes `EXPLAIN ANALYZE`. V měření z 31. 12. 2026 v konfiguraci Release
oba dotazy na poslední zprávy vrátily 50 řádků indexovým průchodem při obou
velikostech historie. Počet dotazů zahrnuje otevření celého detailu. Velikost je
počet bajtů serializovaného výsledku v UTF-8 před přenosem přes SignalR.

| Detail | Zpráv v historii | Dotazů | Velikost v bajtech |
|---|---:|---:|---:|
| Organizační | 10 000 | 8 | 16 574 |
| Organizační | 100 000 | 8 | 16 626 |
| Soukromý | 10 000 | 6 | 17 437 |
| Soukromý | 100 000 | 6 | 17 438 |

Seznam soukromých konverzací i počet nepřečtených zpráv používají každý
jeden samostatný dotaz. Měření hodnotí růst velikosti odpovědi a počet dotazů.
Čas na konkrétním počítači může ovlivnit souběžná práce.

## Provozní hranice

- Přenos projektů mezi databázemi nepřenáší soukromé chaty. Před importem i pod
  zámkem se v cíli kontrolují odkazy na projekty, záznamy o vytvoření úkolů
  a publikování do Project Structure. Na zdroji brání exportu nedokončené zápisy,
  včetně úkolu, u kterého se ještě nepotvrdilo připojení odkazu. Běžná konverzace
  ani samotný návrh souhrnu přenos neblokují.
- Prvním podporovaným druhem eskalace je požadavek na přepracování. Přenos od operátora
  je výslovný. Správu čekajících běhů i formální rozhodnutí nadále zajišťují Processes.
- Přímé obrázkové přílohy mají v časové ose zmenšený náhled. Při otevření ve FileTools a stažení se kontroluje viditelnost zprávy i členství. Projektový odkaz vede do Resources.
- Rozhraní pro odstranění se týká osobních importovaných kopií. Plošné mazání původní
  historie více uživatelů a dobu jejího uchování musí určit provozovatel.
- Mimo etapy E1 až E9 zůstávají tajné konverzace, hovory a příjem zpráv z externích sítí.
