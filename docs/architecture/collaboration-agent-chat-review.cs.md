# Collaboration od původního návrhu po současnou aplikaci

Kontrola [původních bodů M04 až M54](collaboration-conversations-plan.cs.md) vychází z funkcí dostupných v UI a jejich vlastníků. Zahrnuje také omezení, která původní návrh označoval jako budoucí směr. Postup nasazení a přesné meze shrnuje [provozní dokument](collaboration-private-conversations.md).

## Kudy vstoupit

- V osobním profilu otevřete **Conversations**. Tlačítko **Floating chats** teprve při otevření načte posledních dvacet dostupných relací. **Load more** přidá další stránku. Do zprávy se přenese jen vybraný text. Při návratu zůstane zachován rozepsaný koncept.
- **Work inbox** slouží ke schválení a eskalacím. **New item** otevře formulář a následnou kontrolu před uložením. Počet účastníků otevře karty přispěvatelů. Příspěvek ve společné frontě neposkytuje soukromí členského chatu.
- **Conversations** nabízí zprávy, tagy a práci nad konkrétní diskusí. V záhlaví Work inbox otevře průvodce tlačítko **New AI chat**. Z nabídky Conversations vyberte v osobním profilu **New agent chat**, ve sdíleném **New conversation → Chat with agents**. V prvním kroku vyhledejte jednoho až tři agenty, ve druhém zvolte název. Ve sdílené instanci můžete přizvat další účty. Při pozvání lze výslovně zahrnout historii.
- **Send** zveřejní běžnou zprávu. **Ask AI** ukazuje text posílaný vybraným agentům a počet lidí v diskusi. Žádost se spouští až po potvrzení. Odpověď rozlišuje jméno a označení AI. **Agents** na pravém okraji slouží také k soukromé práci s historií a návrhy.
- **Review** připraví výběr pro souhrn. Po kontrole zdrojových částí a výsledného textu zvolte projekt a cílový blok. Čtenáři projektu mohou mít širší přístup než členové diskuse. Přenášejte pouze text určený jim.

## Co vyzkoušet při běžné práci

- Předejte třetímu účtu odkaz pro čtení. Ověřte nesprávný účet, první otevření, hranici dalších zpráv a odvolání při otevřené stránce. [Rozhodování mezi odkazem, pozvánkou a agentem](collaboration-private-conversations.md#sdílení-bez-změny-členství) zahrnuje i viditelnost souborů.
- Pošlete obrázek a sešit s rozdílnými počty ze dvou účtů. Před vytvořením návrhu zkontrolujte skutečné podklady. Po potvrzení ověřte hodnoty v popisu, řešitele a oba originály pod úkolem.
- V **Review** vyhledejte cílový projekt přes kartu, najděte v mapě dříve uložený blok a ověřte umístění souhrnu. V **Tags** označte starší zprávu vlajkou a otevřete ji po obnovení stránky přes hledání.

- V osobní instanci otevřete **Conversations**. Nejnovější dostupný aktivní chat se vybere bez označení za přečtený. Po výběru chatu jsou vpravo nástroje pro dané vlákno. **Floating chats** je dostupné i před založením první konverzace. Pokračování otevře původní relaci v aktuálním pracovním prostoru. **Add to draft** ponechá odeslání na vás.
- V rozhovoru s Borisem zvolte **Voice**, vyberte jeho hlas a otevřete s ním další vlákno. Volba patří jen vašemu účtu. Vyzkoušejte také **Workspace default**. U agenta zkontrolujte jeho hlasový profil v nastavení agenta.
- Přes **Attach → This chat** pošlete obrázek bez projektu. Příjemce jej otevře kliknutím na kartu. Při volbě **Save to project** se soubor uloží do zvoleného projektu a vznikne odkaz v konceptu. Ověřte, kdo jej smí otevřít.
- Po dohodě o termínu otevřete **Task → Draft with AI**. Vyberte projekt, zkontrolujte podklad a nechte agenta připravit návrh. Přes **Assign details** ověřte řešitele, kapacitu a odhad. Až **Create task and link** zapíše úkol. V chatu se objeví odkaz.
- U poslední relevantní zprávy otevřete štítek, vyberte rozsah a zkontrolujte návrh v **Suggest with AI**. Pro předání do projektu otevřete **Review**, vyberte začátek a konec, zkontrolujte části a před zveřejněním odstraňte neveřejné informace.

## Kontrola pokrytí

| Body | Co dnes může uživatel udělat | Hranice a otevřené body |
| --- | --- | --- |
| M04–M06 | Diktovat přímo u konceptu a přehrát zprávu reproduktorem. Ve Voice lze zvolit hlas konkrétního člověka i pro další vlákna. | Agenti používají vlastní profily. Živé audio a video hovory zůstávají výhledem. |
| M07–M09 | Rozlišit interní schránku a soukromý chat. | Příjem zpráv z externí sítě přes plugin a jeho karanténa nejsou dostupné. |
| M10, M14 | Založit trvalý chat s jedním nebo několika agenty bez druhého člověka v obou režimech. | Nabídku určuje aktivní profil, stav agenta, model, poskytovatel a oprávnění. |
| M11–M13, M15 | Vést přímý rozhovor nebo skupinu. Při přechodu do skupiny lze vybrat přílohy a dříve vynechané verze později doplnit. | Přímý chat zůstává dvojicí lidí. Rozsah historie včetně souborů určuje pozvánka. Čtecí odkaz umožňuje jen čtení textu. |
| M16–M18 | Zachovat oddělená členství, historii, kontroly přístupu a evidenci žádostí v příslušných modulech. | Přehled spotřeby pracuje s dostupnými údaji poskytovatele. Sdílení odpovědi neuděluje cizímu účtu přístup k agentovi. |
| M19–M21 | Načíst konec, doplnit starší zprávy, vrátit se ke značce nebo k cíli odkazu. | Seznam i okna historie jsou stránkovaná. Při práci se starší stránkou vyžaduje nová žádost přechod na poslední zprávy. |
| M22–M24 | Archivovat, obnovit, exportovat několik chatů a spravovat importované kopie. Sdílené účty mají [API a odběr událostí](../private-conversation-api.md). | Trvalé smazání se týká vlastní kopie. Hromadné mazání společné historie, placené volání z API a jednotné přenosy mezi všemi typy chatů nejsou hotové. |
| M25–M29 | Poslat soubor přímo do chatu, otevřít jej nebo stáhnout. Volitelně uložit do projektu a připojit odkaz. Sdílet lze i projekt, uzel, úkol nebo jeho pohled v Ganttu. | Zobrazení souboru z projektu vyžaduje oprávnění k cíli. Nahrání vyžaduje kontrolu obsahu. |
| M30–M32 | Vyhledat záznam CRM, definici a běh workflow či procesu. | Dostupnost a přesnost otevření závisí na podporovaných cílech daného modulu. Odkaz na běh sám nespouští další workflow. |
| M33–M35 | V osobním profilu otevřít **Floating chats**, procházet i starší relace, pokračovat v původním chatu nebo použít výňatek. Ve sdíleném profilu zpřístupnit vybrané výměny konkrétnímu členu. | Pokračování v osobní relaci neobnoví původní rozložení všech editorů. Výňatek vložený jako text zůstane po odeslání ve vlákně. |
| M36–M39 | Označit až 50 zpráv končících zvolenou zprávou. Vyhledat tag, požádat Simple Chat o návrh s příklady a po úpravě jej uložit. | Hledání pracuje s dostupnými tagy. Správa firemních aliasů a rozpoznání synonym napříč zdroji zůstávají otevřené. |
| M40–M41 | Připravit s agentem úkol ze zpráv, vybraných souborů a případně z konceptu, upravit zadání, čas a řešitele v editoru z Ganttu. Úkol lze zadat i ručně. | Zápis do hlavního backlogu vyžaduje oprávnění ke struktuře a plánu. Z načtené historie lze zvolit až pět souvislých zpráv a samostatně až pět souborů. Podrobné závislosti řeší Gantt. |
| M42–M44 | Začít v chatu nebo ve struktuře projektu, zkontrolovat rozsah a části souhrnu, upravit výsledek a publikovat nový blok. V chatu lze pro krátký souhrn použít i agenta. | Pro dlouhá vlákna slouží Simple Chat nebo vlastní text po částech. Automatické předání do libovolného workflow včetně obnovení přerušeného běhu chybí. |
| M45–M46 | Čtení a zápis omezuje členství. | Koncové šifrování tajných chatů není implementované. Vybraný poskytovatel dostane schválený text. |
| M47–M48 | Otevřít eskalaci, zobrazit souvislosti a podat doporučení u podporovaného přepracování. | Konečné rozhodnutí drží Processes. Jiné druhy procesních zásahů nemají stejnou integraci. |
| M49–M51 | Vybrat agenty, upravit sestavu a potvrdit konkrétní dotaz. Soukromé návrhy podle tématu jsou samostatné. | Výběr podle názvu, popisu a témat má omezený dosah. Plnohodnotné sémantické přidělování slova čeká na další práci. |
| M52–M54 | Ohodnotit návrhy, pracovat s dávkou rychlých zpráv a přidat své oprávněné agenty. | Hodnocení návrhů není hlasování nad každou zprávou. Rychlé zprávy samy nespustí žádné placené požadavky. |

## Co má největší dopad v podniku

1. **Správa předvoleb.** Počty zpráv, preferovaného agenta a definice Simple Chatu nastaví správce v [konfiguraci hostu](collaboration-private-conversations.md#centrální-nastavení). Chybí editor s ověřením cíle pro konkrétní role a možností vysvětlit, proč se předvolba jednotlivci nenabízí.
2. **Předávání práce mezi týmy.** Uživatel dnes kontroluje každou část a publikuje nový blok. U opakovaných předání by pomohlo vybrat schválený workflow, uložit průběh, pokračovat po přerušení a vyžádat kontrolu příjemce. Odkaz na workflow tuto operaci neprovádí.
3. **Dohledatelnost.** Projekt má obsah schváleného bloku. Soukromé zprávy zůstávají za kontrolou členství. Pro další revize chybí porovnání s předchozí verzí souhrnu a zvýraznění nových zpráv od poslední publikace. Při sdílení původního floating chatu zůstává otevřený návrat na přesné místo ve všech editorech.
4. **Slovník a účast agentů.** Pro firemní taxonomii je důležité sjednocovat aliasy s náhledem dopadu na dostupné zprávy. Automatický výběr agentů by vyžadoval pravidla pro cenu, viditelnost podkladů a vysvětlení doporučení. Dnes si člověk vybírá a potvrzuje konkrétní podklad.

## Ověření před nasazením

V osobním režimu ověřte po obnovení stránky obě karty agentů, tag přes dvě zprávy a zrušení náhledu se zachováním konceptu. Ve sdíleném režimu otevřete dva izolované prohlížeče, přizvěte druhý účet a ověřte neviditelnost zprávy z doby před přijetím. Před potvrzením zkontrolujte hranici deseti zpráv. Po odpovědích ověřte u obou účtů autory a u třetího účtu zamítnutí přístupu. Výsledek souhrnu porovnejte s obsahem cílového bloku i po opětovném načtení.

Pro ruční vývojovou zkoušku slouží `tools/Collaboration/Start-SharedConversations.ps1`. Používá samostatnou databázi a síťovou adresu na tomto počítači. Parametr `-Action Stop` zachová data. Přihlašovací údaje zůstávají mimo repozitář.

### Ruční zkouška se dvěma účty

Otevřete `https://127.0.0.1:5242/conversations` ve dvou oddělených profilech prohlížeče. Vývojový server používá vlastní místní certifikát. Přihlaste se jako `alice` a `boris` podle souboru `accounts.md` v adresáři, který vypíše spouštěcí skript. Zkopírujte heslo z bloku kódu a stiskněte Enter. V JSON mohou být některé znaky zapsány jako únikové sekvence. Účet správce nemá soukromou schránku.

1. Alice vybere **Chat with agents**, oba agenty a ve druhém kroku přizve Borise. Boris přijme pozvánku. Pro vlastní dotazy přidá své agenty přes počet účastníků a **Manage my agents**.
2. Pošlete si několik zpráv o společném úkolu. Označte související zprávy stejným tagem. Vložte dohodnutý termín a přes **Ask AI** nechte oba agenty navrhnout další krok. V náhledu je nejvýše deset posledních zpráv do 4 000 znaků. Potvrzený požadavek na vzdálený model může čerpat kredit.
3. Pro delší předání použijte **Review**. Zkontrolujte rozsah zpráv, každou část souhrnu, cílový projekt i text, který uvidí lidé s přístupem k projektu. Po uložení otevřete odkaz na vzniklý blok.
4. V dalším profilu se jako `observer` pokuste otevřít přímý odkaz do skupiny. Bez členství se její zprávy nesmí zobrazit.

### Ověření v izolovaných profilech

- `PersonalConversationBrowserTests` ověřil dva vybrané agenty, zachování chatu po obnovení, tagy a zrušení dotazu bez volání poskytovatele.
- `PersonalAgentSummaryLiveBrowserTests` ověřil výběr zdrojů, odpověď OpenAI a přesnou shodu potvrzeného textu se znovu načteným blokem.
- `PrivateConversationProjectLiveBrowserTests` ověřil 57 lidských zpráv, omezení historie při přijetí pozvánky, skutečné odpovědi GPT-6 Luna a Ollama qwen3:4b a uložení dvou schválených částí souhrnu do Project Structure. Po uložení zůstaly na obrazovce záhlaví, zprávy, editor a odkaz na uložený blok.
- `PersonalFloatingChatBrowserTests` ověřil přechod na starší stránku relací a zpráv, přidání výňatku do konceptu i otevření původní relace.
- `PrivateConversationTaskLiveBrowserTests` ověřil návrh přes OpenAI, vyloučení dřívější zprávy i soukromého konceptu, úpravu přes editor Ganttu a vytvoření jednoho propojeného úkolu.
- `Live_private_tag_previews_only_the_chosen_range_and_saves_only_the_edited_suggestion` ověřil výběr dvou zpráv, nabídku dřívějšího tagu přes OpenAI a uložení až po úpravě.
- `PrivateConversationAttachmentBrowserTests` ověřil odeslání dokumentu a obrázku bez projektu, zachování konceptu, kontrolu obsahu, náhled a stažení druhým účtem.
- `PrivateConversationAgentBrowserTests` použil pro diktování syntetický mikrofon. Volba hlasu se uložila a znovu načetla. Test nepokrývá kvalitu přepisu konkrétního mluvčího ani poslech hlasu u vzdáleného poskytovatele.
