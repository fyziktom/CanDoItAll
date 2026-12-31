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
  Po přijetí vidí jen zprávy následující po aktuálním konci historie.
- Opuštění i odebrání ukončí konkrétní členství. Nové přijetí založí nový rozsah
  čtení. Ověření identifikátoru a stavu členství chrání také změny ze staré karty.
- Každý člen má vlastní hranici přečtení a archiv. Tlačítko pro přečtení potvrzuje
  konkrétní poslední zprávu. Nová zpráva vrátí archivovanou diskusi do schránky.
  Soukromé počty v navigaci jsou oddělené od organizačního přehledu.
- Stránka kontroluje změny po pěti sekundách. Historii čte po 50 zprávách
  a podporuje přímý odkaz na zprávu. Rozpracovaný text i pozice při přepínání
  zůstávají v paměti stránky pro konkrétní členství. Obnovení celé stránky je zahodí.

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
| E4 Tagy | Jeden tag lze přidat až k 50 viditelným zprávám končícím vybranou zprávou. Našeptávání a hledání pracují jen s aktuálně přístupnou historií. Kliknutím na tag se otevřou výsledky ve schránce. Výsledek otevírá okolí přesné zprávy. |
| E4 Úkoly | Uživatel kontroluje projekt, název, začátek v UTC a délku. Workbench před zápisem vyžaduje oprávnění ke struktuře i plánu. Po potvrzení vytvoření se při chybě odkazu opakuje jen vložení odkazu. Při nejistém výsledku vytvoření je nutné zkontrolovat projekt. |
| E7 Hlas | Aktivace vyžaduje dostupný hlasový profil agenta. Uživatel vybírá nahrávání nebo potvrzuje přečtení konkrétní zprávy. Diktování upravuje pouze koncept. Skrytí stránky a opuštění konverzace uvolní zvukové prostředky. |
| E8 Agenti v chatu | Zvolte **New agent chat** nebo **New conversation → Chat with agents**. Každý aktivní člen skupiny spravuje až tři vlastní agenty přes počet účastníků. **Send** pouze uloží zprávu. **Ask AI** zobrazí otázku a posledních nejvýše deset celých zpráv do limitu 4 000 znaků. Po potvrzení dostanou vybraní agenti stejný text. Nové odpovědi se zobrazí všem oprávněným členům s označením AI. |
| E7 a E8 Návrhy | Uživatel vybírá jednoho až tři agenty, účel a případně poslední zprávy. Výchozí rozsah je prázdný, maximum je pět zpráv. Celá žádost včetně instrukcí smí mít 4 000 znaků. Každý agent má vlastní výsledek a vykázané využití. Odeslání další žádosti vyžaduje nový výběr. |
| E3 Přílohy | Soubor se nejprve zkontroluje a uloží do Workbenche. Do konceptu se vloží odkaz. Otevření v Resources znovu ověří přístup. Příjemce potřebuje vlastní oprávnění k souboru. |
| E3 Katalog | V dialogu odkazu vyberte zdroj v poli Look in. Přímé hledání podporuje také předpony `contact:`, `account:`, `opportunity:`, `interaction:`, `workflow:`, `process:`, `workflow-run:` a `process-run:`. Adresář nabízí necitlivé osoby. Další karty CRM vyžadují oprávnění operátora. Odkazy na běhy respektují přístup k definici a časové okno aktivit 30 dní. Prohlížení samo nespouští běh. |
| E5 Procesy | Žádost o přepracování nese identitu běhu, kroku, pokusu a dvojice operátorů. Žadatel si může v aktivním požadavku zobrazit posledních 20 doporučení. Změna pokusu či ztráta přístupu uzavře předchozí vazbu. Rozhodnutí zůstává v Processes. |
| E6 Historie | Vlastník může pokračovat ve své původní relaci, přenést zkontrolovaný výňatek do konceptu nebo zpřístupnit nejvýše deset po sobě jdoucích výměn. Odvolatelný odkaz je vázán na konkrétního příjemce, členství a revizi. Příjemce čte jen schválenou část po ověření práv k agentovi a kontextu. Odvolání neodstraní už odeslanou textovou kopii. |
| E7 Návrhy | Uživatel předem vidí přesný podklad, instrukci, definici a model. Každý potvrzený požadavek používá nový osobní Simple Chat. Uložení do projektu, tagování a odeslání zprávy mají vlastní potvrzení. Při ztrátě spojení lze zkontrolovat původní operaci v Simple Chats. |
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

Pokud není jisté, zda zápis proběhl, zopakujte kontrolu stejné operace
a ověřte stav v cílovém projektu nebo v Simple Chats. Nový požadavek může
vytvořit další blok nebo způsobit další účtování. Uživatelské rozhraní při
neznámém výsledku automaticky neodesílá podklady znovu.

## Nasazení a ověření

Pro zachované předběžné profily nejprve projděte
[postup přechodu na beta baseline](../operations/postgresql-beta-baseline.md).
Migrace `20261231160557_PrivateConversations` přidává šest tabulek za migraci historie E1.
Migrace `20261231172347_ConversationContinuity` přidává sedm tabulek pro sdílení,
agentní účast, přenosy a potvrzení operací. Nepřepisuje dosavadní zprávy.
Migrace `20261231211334_ConversationAgentChats` přidává vazby mezi členstvím a agentem,
původní výběr agentů u potvrzení založení a identitu agenta u odpovědi.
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

- Prvním podporovaným druhem eskalace je požadavek na přepracování. Přenos od operátora
  je výslovný. Správu čekajících běhů i formální rozhodnutí nadále zajišťují Processes.
- Sdílené soubory používají náhled v Resources. Časová osa sama nestahuje náhledy.
- Rozhraní pro odstranění se týká osobních importovaných kopií. Plošné mazání původní
  historie více uživatelů a dobu jejího uchování musí určit provozovatel.
- Mimo etapy E1 až E9 zůstávají tajné konverzace, hovory a příjem zpráv z externích sítí.
