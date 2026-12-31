# Soukromé konverzace ve sdíleném pracovním prostoru

Tento záznam popisuje implementovanou část [návrhu E1 až E9](collaboration-conversations-plan.cs.md#plan).
Pro ověření použijte [testovací sady Collaboration](../testing.md#collaboration-ui-slice).

## Kdo může číst a zapisovat

Organizační diskuse na `/collaboration` mají vlastní pravidla. Přístup ke stránce
`/conversations` vyžaduje přihlášeného uživatele sdíleného pracovního prostoru.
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
| E4 Tagy | Jeden tag lze přidat až k 50 viditelným zprávám končícím vybranou zprávou. Našeptávání a hledání pracují jen s aktuálně přístupnou historií. Výsledek otevírá okolí přesné zprávy. |
| E4 Úkoly | Uživatel kontroluje projekt, název, začátek v UTC a délku. Workbench před zápisem vyžaduje oprávnění ke struktuře i plánu. Po potvrzení vytvoření se při chybě odkazu opakuje jen vložení odkazu. Při nejistém výsledku vytvoření je nutné zkontrolovat projekt. |
| E5 Procesy | U aktuálního požadavku na přepracování může oprávněný operátor požádat jiného operátora o doporučení. Identita běhu, kroku a pokusu vylučuje záměnu i duplicitní žádost stejné dvojice. Doporučení je samostatný druh zprávy. Formální rozhodnutí a obnovení běhu ponechává aplikace v Processes. |
| E6 Historie agenta | Nabídka obsahuje vlastní přístupné relace vybraného agenta. Z posledních deseti odpovědí lze jednu přesunout do konceptu po ověření revize zdroje. Odeslaná kopie se stane součástí soukromé konverzace. |
| E7 Hlas | Aktivace vyžaduje dostupný hlasový profil agenta. Uživatel vybírá nahrávání nebo potvrzuje přečtení konkrétní zprávy. Diktování upravuje pouze koncept. Skrytí stránky a opuštění konverzace uvolní zvukové prostředky. |
| E7 a E8 Návrhy | Uživatel vybírá jednoho až tři agenty, účel a případně poslední zprávy. Výchozí rozsah je prázdný, maximum je pět zpráv. Celá žádost včetně instrukcí smí mít 4 000 znaků. Každý agent má vlastní výsledek a vykázané využití. Odeslání další žádosti vyžaduje nový výběr. |
| E9 Přenos | Export JSON do 8 MiB může obsahovat citlivé texty. Import porovná archiv s historií stejného členství a po potvrzení umožní dočasné čtení po 20 zprávách. Zavření dialogu ukončí náhled. Původní záznamy, členství i počty přečtení zůstanou beze změny. |

## Nasazení a ověření

Pro zachované předběžné profily nejprve projděte
[postup přechodu na beta baseline](../operations/postgresql-beta-baseline.md).
Migrace `20261231160557_PrivateConversations` přidává šest tabulek za migraci historie E1.
Úplný návrhový model zůstává v projektu CanDoItAll.Migrations.PostgreSql.
Na kopii databáze ověřte nejprve aktualizaci, opakovaný start a oprávnění účtů.
Před nasazením vytvořte zálohu. Po zahájení provozu by návrat migrace přes
`Down` odstranil soukromá data. Při problému zastavte zápisy a zachovejte data
pro opravu či řízenou obnovu. Původní instance ani její databáze nejsou testovací prostředí.

Automatizované scénáře používají dočasné databáze, oddělené profily prohlížeče,
lokální odpovědi modelu a syntetický zvuk. Pro skutečnou hlasovou službu je třeba
samostatně ověřit nastavení poskytovatele, oprávnění mikrofonu a účtování.

## Zbývající rozsah návrhu

- Samostatné přílohy, samostatné karty CRM a úplný katalog definic a běhů mimo projekt.
- Další důvody eskalace a doručování při výpadku. Procesní doporučení dnes vyžaduje výslovnou akci operátora.
- Odvolatelný přístup ke konkrétní agentní historii a stránkování u vlastníka uložených přepisů.
- Samostatné transformace přes Simple Chat, uložení verzovaného souhrnu do projektu, návrhy relevance a zpětná vazba agentům.
- Trvalá obnova archivů, pravidla uchování a odstranění, samostatná oprávnění externího API a odběr změn přes SSE.
