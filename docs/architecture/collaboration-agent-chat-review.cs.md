# Collaboration od původního návrhu po současnou aplikaci

Kontrola [původních bodů M04 až M54](collaboration-conversations-plan.cs.md) vychází z funkcí dostupných v UI a jejich vlastníků. Zahrnuje také omezení, která původní návrh označoval jako budoucí směr. Postup nasazení a přesné meze shrnuje [provozní dokument](collaboration-private-conversations.md).

## Kudy vstoupit

- **Collaboration** slouží ke schválení a eskalacím. **New item** otevře formulář a následnou kontrolu před uložením. Počet účastníků otevře karty přispěvatelů. Příspěvek ve společné frontě neposkytuje soukromí členského chatu.
- **Conversations** nabízí zprávy, tagy a práci nad konkrétní diskusí. V záhlaví Collaboration otevře průvodce tlačítko **New AI chat**. Z nabídky Conversations vyberte v osobním profilu **New agent chat**, ve sdíleném **New conversation → Chat with agents**. V prvním kroku vyhledejte jednoho až tři agenty, ve druhém zvolte název. Ve sdílené instanci můžete přizvat další účty. Pozvaný vidí obsah až od přijetí.
- **Send** zveřejní běžnou zprávu. **Ask AI** ukazuje text posílaný vybraným agentům a počet lidí v diskusi. Žádost se spouští až po potvrzení. Odpověď rozlišuje jméno a označení AI. **Agents** na pravém okraji slouží také k soukromé práci s historií a návrhy.
- **Review** připraví výběr pro souhrn. Po kontrole zdrojových částí a výsledného textu zvolte projekt a cílový blok. Čtenáři projektu mohou mít širší přístup než členové diskuse. Přenášejte pouze text určený jim.

## Kontrola pokrytí

| Body | Co dnes může uživatel udělat | Hranice a otevřené body |
| --- | --- | --- |
| M04–M06 | Diktovat a přehrát vybranou zprávu při dostupném hlasovém profilu. | Živé audio a video hovory zůstávají výhledem. |
| M07–M09 | Rozlišit interní schránku a soukromý chat. | Příjem zpráv z externí sítě přes plugin a jeho karanténa nejsou dostupné. |
| M10, M14 | Založit trvalý chat s jedním nebo několika agenty bez druhého člověka v obou režimech. | Nabídku určuje aktivní profil, stav agenta, model, poskytovatel a oprávnění. |
| M11–M13, M15 | Vést přímý rozhovor nebo skupinu. Skupina může spojit více lidí a jednoho či více agentů. | Přímý chat zůstává dvojicí lidí. K přidání agentů slouží skupina. Historie před přijetím pozvánky se novému členovi nezpřístupní přes čtení. |
| M16–M18 | Zachovat oddělená členství, historii, kontroly přístupu a evidenci žádostí v příslušných modulech. | Přehled spotřeby pracuje s dostupnými údaji poskytovatele. Sdílení odpovědi neuděluje cizímu účtu přístup k agentovi. |
| M19–M21 | Načíst konec, doplnit starší zprávy, vrátit se ke značce nebo k cíli odkazu. | Seznam i okna historie jsou stránkovaná. Při práci se starší stránkou vyžaduje nová žádost přechod na poslední zprávy. |
| M22–M24 | Archivovat, obnovit, exportovat několik chatů a spravovat importované kopie. Sdílené účty mají [API a odběr událostí](../private-conversation-api.md). | Trvalé smazání se týká vlastní kopie. Hromadné mazání společné historie, placené volání z API a jednotné přenosy mezi všemi typy chatů nejsou hotové. |
| M25–M29 | Připojit soubor, projekt, uzel, naplánovaný úkol nebo jeho pohled v Ganttu. | Cíl ověřuje oprávnění. Nahrání souboru závisí na funkční kontrole obsahu. |
| M30–M32 | Vyhledat záznam CRM, definici a běh workflow či procesu. | Dostupnost a přesnost otevření závisí na podporovaných cílech daného modulu. Odkaz na běh sám nespouští další workflow. |
| M33–M35 | Zkontrolovat vlastní historii, použít výňatek nebo zpřístupnit vybrané výměny konkrétnímu členu. | Obnovení plného původního rozložení plovoucího chatu nad každým editorem není univerzální. |
| M36–M39 | Tagovat zprávu nebo souvislý úsek, najít označené místo a připravit návrh přes chat. | Hledání pracuje s dostupnými tagy. Správa firemních aliasů a sémantická normalizace napříč zdroji zůstávají otevřené. |
| M40–M41 | Připravit název úkolu a po kontrole cíle a času jej uložit do projektu. | Úplné řízení řešitelů a závislostí patří do editoru úkolu. |
| M42–M44 | Vybrat zdroj od konverzace či Project Structure, zpracovat jednotlivé části přes Simple Chat a publikovat zkontrolovaný blok. Lze také použít ručně schválený text. | Automatické předání rozsahu do libovolného workflow včetně obnovení přerušeného běhu není implementované. |
| M45–M46 | Čtení a zápis omezuje členství. | Koncové šifrování tajných chatů není implementované. Vybraný poskytovatel dostane schválený text. |
| M47–M48 | Otevřít eskalaci, zobrazit souvislosti a podat doporučení u podporovaného přepracování. | Konečné rozhodnutí drží Processes. Jiné druhy procesních zásahů nemají stejnou integraci. |
| M49–M51 | Vybrat agenty, upravit sestavu a potvrdit konkrétní dotaz. Soukromé návrhy podle tématu jsou samostatné. | Výběr podle názvu, popisu a témat má omezený dosah. Plnohodnotné sémantické přidělování slova čeká na další práci. |
| M52–M54 | Ohodnotit návrhy, pracovat s dávkou rychlých zpráv a přidat své oprávněné agenty. | Hodnocení návrhů není hlasování nad každou zprávou. Rychlé zprávy samy nespustí žádné placené požadavky. |

## Ověření před nasazením

V osobním režimu ověřte po obnovení stránky obě karty agentů, tag přes dvě zprávy a zrušení náhledu se zachováním konceptu. Ve sdíleném režimu otevřete dva izolované prohlížeče, přizvěte druhý účet a ověřte neviditelnost zprávy z doby před přijetím. Před potvrzením zkontrolujte hranici deseti zpráv. Po odpovědích ověřte u obou účtů autory a u třetího účtu zamítnutí přístupu. Výsledek souhrnu porovnejte s obsahem cílového bloku i po opětovném načtení.

Pro ruční vývojovou zkoušku slouží `tools/Collaboration/Start-SharedConversations.ps1`. Používá samostatnou databázi a síťovou adresu na tomto počítači. Parametr `-Action Stop` zachová data. Přihlašovací údaje zůstávají mimo repozitář.

### Ruční zkouška se dvěma účty

Otevřete `https://127.0.0.1:5242/conversations` ve dvou oddělených profilech prohlížeče. Vývojový server používá vlastní místní certifikát. Přihlaste se jako `alice` a `boris` podle souboru `accounts.json` v adresáři, který vypíše spouštěcí skript. Účet správce nemá soukromou schránku.

1. Alice vybere **Chat with agents**, oba agenty a ve druhém kroku přizve Borise. Boris přijme pozvánku. Pro vlastní dotazy přidá své agenty přes počet účastníků a **Manage my agents**.
2. Pošlete si několik zpráv o společném úkolu. Označte související zprávy stejným tagem. Vložte dohodnutý termín a přes **Ask AI** nechte oba agenty navrhnout další krok. V náhledu je nejvýše deset posledních zpráv do 4 000 znaků. Potvrzený požadavek na vzdálený model může čerpat kredit.
3. Pro delší předání použijte **Review**. Zkontrolujte rozsah zpráv, každou část souhrnu, cílový projekt i text, který uvidí lidé s přístupem k projektu. Po uložení otevřete odkaz na vzniklý blok.
4. V dalším profilu se jako `observer` pokuste otevřít přímý odkaz do skupiny. Bez členství se její zprávy nesmí zobrazit.

### Ověření v izolovaných profilech

- `PersonalConversationBrowserTests` ověřil dva vybrané agenty, zachování chatu po obnovení, tagy a zrušení dotazu bez volání poskytovatele.
- `PersonalAgentSummaryLiveBrowserTests` ověřil výběr zdrojů, odpověď OpenAI a přesnou shodu potvrzeného textu se znovu načteným blokem.
- `PrivateConversationProjectLiveBrowserTests` ověřil 57 lidských zpráv, omezení historie při přijetí pozvánky, skutečné odpovědi GPT-6 Luna a Ollama qwen3:4b a uložení dvou schválených částí souhrnu do Project Structure. Po uložení zůstaly na obrazovce záhlaví, zprávy, editor a odkaz na uložený blok.
