# 3. Editory, průvodce a oprávnění

[Zpět k návrhu](README.md) · [Zjišťování dostupnosti](02-detekce.md) · [Zápis a ověření](04-realizace.md)

## V místě, kde uživatel pracuje

U každého relevantního pole zobrazit uloženou hodnotu i tehdy, když zmizela z nabídky. Pod polem uvést stav, důvod, poslední ověření a dostupnou akci. Stejný výsledek kontroly se musí pro daný profil, použití a revizi zobrazit v průvodci i v editoru. Při změně hodnoty výsledek původní kontroly zahodit.

| Příklad | Co má uživatel vidět | Primární akce |
|---|---|---|
| Agent dědí chat z profilu | „Používá výchozí model profilu. Změna profilu ovlivní další použití.“ | Zkontrolovat profil, případně vybrat model jen pro tohoto agenta. |
| Zapnutá syntéza na veřejném OpenAI | „Přehrávání odpovědí · gpt-4o-mini-tts · podpora končí 6. 1. 2027. Doporučená náhrada vyžaduje nový způsob přehrávání.“ | Porovnat povolené firemní HTTP a dostupnou Realtime trasu. Neověřený přechod neprovést. |
| Přepis je vypnutý | „Před zapnutím zkontrolujte model přepisu.“ | Prověřit při aktivaci. Žádné blokování chatu. |
| Model chybí na serveru Ollama | „Na vybraném serveru jsme tento model nenašli. Poslední úspěšná kontrola …“ | Ověřit znovu nebo vybrat kompatibilní instalovaný model. |
| Kontrola selhala | „Dostupnost nelze ověřit. Připojení k poskytovateli vypršelo.“ | Opakovat kontrolu, ponechat rozepsané změny. |
| Uživatel může jen spouštět | „Tuto funkci nyní nelze použít. Obraťte se na správce.“ | Zavřít nebo zkopírovat bezpečný identifikátor problému. Názvy neveřejných profilů vynechat. |

V editoru použít **Vybrat náhradu → Porovnat → Použít v návrhu**. Poslední krok mění pouze otevřený formulář. Stávající Uložit, Zrušit a kontroly konfliktu zůstávají funkční. Umožnit ruční zadání vlastního ID u podporovaných konektorů. Ověřený zákaz neobcházet ručním zadáním. Při neověřené dostupnosti zachovat stávající konfiguraci a přiznat nejistotu. Úpravu nesouvisejícího údaje zbytečně neblokovat, pokud ji vlastník dovoluje.

- **Providers** zobrazí oddělené akce pro kontrolu používaných modelů, import seznamu do návrhu, synchronizaci sdíleného zdroje a placenou zkoušku. Nepojmenovávat všechny „Refresh“.
- **Agent** rozliší chat, obrazový nástroj, rozhodovací nástroj a případnou změnu volby hlasu. [Výběr v editoru](../../../src/UI/CanDoItAll.AgentFramework.Editor.UI/AgentEditorCoreSurface.razor#L258-L275) ponechá možnost dědit, kde je přípustná.
- **Voice** oddělí [nahrávky, živý přepis a volbu syntézy](05-hlas.md). U každé volby ukáže příjemce dat, protokol a rozsah ověření. Pro uživatele se zákazem veřejných služeb nenabídne přechod do cloudu. Ověření vlastního HTTP cíle nevyžaduje cloudový klíč. Náhled vzorku bude vyžadovat oprávnění ke spuštění, informaci o ceně a nulový zápis do nastavení. Přepnutí pouze syntézy musí zachovat obě konfigurace STT.
- **Workflow a proces** označí problém v nastavení konkrétního uzlu či kroku, v souhrnu dokumentu a před jeho publikací. Odkaz otevře odpovídající záložku a vybere uzel. Změna komponenty umožní samostatně projít kopie v uložených grafech.
- **Simple Chat** ukáže v editoru dopad na nově zahájené chaty a ve stávající konverzaci dostupnou cestu k nové revizi. Bez výslovné akce nic nekopírovat do nové konverzace.

## Průvodce v Providers

Navrhuji akci **Zkontrolovat používané modely** v záhlaví katalogu. Z profilu ji otevřít s přednastaveným filtrem. Použít velký dialog se stabilním záhlavím, krokem, posuvným obsahem a trvale dostupnými tlačítky. Umožnit zvětšení, klávesové ovládání, zřetelné textové stavy a návrat na přesnou položku po zavření editoru. Prohlídka nesmí zahodit rozepsanou konfiguraci. Při neuloženém návrhu jasně uvést, že celková kontrola vychází z uložené verze.

| Krok | Obsah a ochrany | Dokončení |
|---|---|---|
| 1. Rozsah | Aktivní profil dat a pracovní prostor. Vše dostupné uživateli nebo vybraný provider. Lokální kontrola jako výchozí, samostatná volba ověření u oprávněných poskytovatelů. Popsat, co bude odesláno. | Spustit kontrolu. |
| 2. Kontrola | Postup po modulech a profilech. Během zjišťování rozsahu použít neurčitý průběh. Zobrazit dílčí výsledky, stáří dat, selhání a možnost zrušit. Žádný zápis do nastavení. | Pokračovat s výsledky. Při neúplnosti uvést přesné omezení v povoleném rozsahu. |
| 3. Dopady | Seskupit podle problému, účelu a profilu. Druhý pohled podle objektu. Sloupce obsahují umístění, uložený a efektivní model, zdroj volby, důvod, termín a možnost opravy. Filtry pro aktivní, budoucí, neověřené a připnuté. | Vybrat konkrétní položky nebo otevřít editor. Nic předem nezaškrtnout. |
| 4. Náhrady | Nabídky pro každý odlišný soubor požadavků. Zobrazit cílového příjemce, změnu způsobu připojení, ceny, limitů, hlasu, dat a požadovaných souhlasů. Vysvětlit, proč některá možnost není použitelná. | Připravit náhled. Ruční případy oddělit a nabídnout bezpečný odkaz. |
| 5. Kontrola změn | Skutečné zápisy a nepřímé dopady ukázat zvlášť. Zobrazit před a po včetně parametrů, nových revizí a zbylých starých vazeb. U volitelné zkoušky ukázat rozsah a cenu. Znovu ověřit práva a aktuálnost. | Potvrdit jen uvedené úpravy. Změny trasy, odstranění či publikace vyžadují vlastní souhlas a editory. |
| 6. Výsledek | Pro každý povolený objekt uvést uloženo, čeká na publikaci, neprovedeno, konflikt, ověřit výsledek nebo vyřešit ručně. Nabídnout novou kontrolu a shrnutí bez citlivých dat. | Dokončit, otevřít problém nebo ověřit stav. Neopakovat úspěšné položky. |

Při prvním vydání bez dávkového zápisu krok 5 sestaví seznam editorů a umožní postupné ruční uložení. V kroku 6 stav potvrdit z nově načtených dat. Nepředstírat úspěch jen proto, že uživatel navštívil editor.

### Příklad náhledu pro oprávněného správce

Ilustrační údaje slouží k testu počítání a srozumitelnosti.

| Výskyt | Změna | Výsledek |
|---|---|---|
| Výchozí chat v profilu P | 1 změna profilu | Dva běžní agenti s prázdným modelem ji převezmou. Jejich definice zůstanou beze změny. |
| Agent A s vlastním modelem | 1 změna agenta | Jeho obrazový model zůstane původní. |
| Knihovní komponenta K | 1 změna komponenty | V závislosti na promptu může vyžadovat samostatnou revizi Galerie. |
| Dva uzly jednoho workflow s uloženou kopií | 1 nová verze grafu | Naplánované spuštění připnuté na dosavadní verzi se nepřesměruje. |
| Jedna definice Simple Chat | 1 nová revize | Dosavadní konverzace zůstane na staré revizi. |
| Přehrávání hlasu přes veřejné OpenAI | Volba mezi schváleným firemním HTTP a Realtime zatím chybí. | Vyžádat samostatné rozhodnutí v editoru Voice. |

V příkladu je pět zamýšlených zápisů při již kompatibilním promptu, dva dědící agenti bez zápisu a tři samostatné problémy k dořešení. Pokud nový profil nevyhovuje potřebám byť jediného dědícího agenta, návrh změny profilu nelze schválit bez vyřešení tohoto rozporu.

## Práva od vstupu až po výsledek

Pravidla se vyhodnocují na serveru. [WebEditingUiAccess](../../../src/App/CanDoItAll.Web/Api/WebEditingUiAccess.cs#L40-L153) řeší otevření, aktéra a přístup k modulu. [AccountResourceAccess](../../../src/Modules/CanDoItAll.Modules.Workspace/ApiAccess/AccountResourceAccess.cs#L13-L89) pro přiřazené objekty omezuje práva podle profilu, druhu a ID. [Navigace ve sdíleném režimu](../../../src/App/CanDoItAll.Web/Collaboration/SharedWorkspaceNavigation.cs#L46-L121) zpřístupňuje užší povrchy. Samotné zobrazení tlačítka, vlastnictví API klíče ani znalost ID není oprávnění.

| Oblast | Existující hranice | Dopad na průvodce |
|---|---|---|
| Host bez účtů | [Rozlišení místního operátora a vzdáleného aktéra](../../../src/App/CanDoItAll.Web/Api/WebCurrentPrincipalResolver.cs#L59-L121) | Použít původní identitu interaktivní relace. Vypnutá autorizace HTTP nesmí vytvořit novou anonymní dálkovou správu. |
| Provider, agent a hlas | [Pravidla editorů](../../../src/App/CanDoItAll.Web/Api/WebEditingUiAccess.cs#L144-L153) používají `ReadAgents` a `WriteAgents`. Náhled hlasu používá `ExecuteAgents`. [Údržba modelu na serveru](../../../src/App/CanDoItAll.Web/Api/ProviderModelMaintenanceHttpAccess.cs#L15-L47) vyžaduje oprávnění spouštět a zapisovat. | Místní kontrola dat, živé čtení katalogu, placená zkouška, změna vazby a údržba serveru jsou oddělené operace. Zachovat [kontrolu práva upravit profil u dnešní akce načtení modelů](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Pages/Components/AgentProviderProfilesPanel.razor.cs#L235-L244) a síťovou politiku. |
| Delegovaný agent | [Sdílený asistent](../../../src/App/CanDoItAll.Web/Collaboration/SharedProjectAssistant.cs#L53-L75) a [omezená editace](../../../src/App/CanDoItAll.Web/Collaboration/SharedProjectAssistant.cs#L96-L152) nezpřístupňují plnou konfiguraci. | `Edit` identity nebo hlasu nedává právo změnit model, číst údaje o poskytovateli nebo globální Voice. `Delegate` samo nestačí k úpravě. |
| Workflow a proces | `ReadWorkflows` a `WriteWorkflows` či `ReadProcesses` a `WriteProcesses` a práva konkrétního cíle. [Sdílené workflow](../../../src/App/CanDoItAll.Web/Collaboration/SharedAutomationReader.cs#L163-L231) chrání schválené vazby. [Sdílený proces](../../../src/App/CanDoItAll.Web/Collaboration/SharedAutomationReader.cs#L320-L345) omezuje rozhodovací kroky. | V omezeném editoru nepovolit libovolný nový model ani nahrazení kroku. Přesměrování či publikace patří původním vlastníkům. |
| Simple Chat | U konkrétní definice vyžaduje editor `ReadLlmChats` a `ManageLlmChats` již při otevření. [Konverzace](../../../src/App/CanDoItAll.Web/Collaboration/SharedConversationScope.cs#L10-L22) mají vlastní rozsah. | Správce definice automaticky nezíská přehled cizích konverzací. Jejich uživatel dostane vlastní upozornění. |
| Projekty, plánovač, Galerie, firewall a sdílení | Kontrola původního modulu, projektu a příslušného přidělení. [HTTP správa firewallu](../../../src/App/CanDoItAll.Web/Api/PromptFirewallApiGate.cs) vyžaduje otevřené časové okno a relaci správce nebo strojové pověření s [vyhrazeným oprávněním](../../../src/Modules/CanDoItAll.Modules.Workspace/ApiAccess/ApiAccessScopeNames.cs#L11). | V první verzi odkázat do specializovaného editoru. Bez oprávnění k citlivé politice neposkytnout její jméno ani konfigurační detaily. |

### Pravidla pro částečný přístup

1. Nabídnout jen schválené oblasti. Úplný katalog napříč moduly v první verzi vyhradit oprávněnému správci nebo místnímu operátorovi. Ostatní používají kontrolu v povolených editorech. Jakmile má konkrétní modul bezpečný omezený výpis, lze do něj přidat „Zkontrolovat moje položky“ se stejnou logikou.
2. Filtrovat už při čtení u vlastníka, před spojením dat, vyhledáváním, seskupením, stránkováním a exportem. Nepřenášet do klienta zakázané řádky ani skryté názvy, ID, počty, rozložení chyb či odkazy. Pro omezený výpis vždy uvést „Výsledek platí pro dostupné položky“. Nepřítomnost práv se nesmí prozradit odlišným počtem skrytých položek.
3. Pro jednotlivou změnu vyžadovat právo přečíst a upravit konkrétní pole, použít cílový profil a zachovat pravidla dané trasy. Bez oprávnění k průřezovému posouzení nepovolit v průvodci změny se sdíleným dopadem vůbec. Nezjišťovat jejich povolení pomocí pokusných dotazů na existenci cizích objektů.
4. Před výdejem chráněného výsledku, externí operací, zápisem a potvrzením znovu ověřit totožnost, platnost přihlášení, původní dataset, generaci, projekt a grant. Po změně ukončit rozpracovanou kontrolu, vyprázdnit citlivé projekce a neumožnit pokračování pod jiným uživatelem.
5. Nový kanál nesmí obejít [oddělení sdíleného hostu](../../../src/App/CanDoItAll.Web/Program.cs#L313-L328). Přímá adresa, změna ID v požadavku i znovupoužití dřívějšího plánu musí vést ke stejnému rozhodnutí jako otevření původního editoru. Shrnutí pro audit a export mají vlastní autorizaci při každém čtení.
