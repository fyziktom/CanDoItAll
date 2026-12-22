# 4. Firewall promptů a hranice ochrany

[Plán](README.md) · [Architektura](03-architecture.md) · [Ovládání](05-ux.md) · [Testy a nasazení](06-delivery.md)

## Bezpečnostní cíl

Rozpoznat pokus změnit závazné instrukce, získat chráněný kontext nebo přimět systém k nepovolené akci. Posuzovat i legitimní citace. Útok může přicházet v přímé zprávě, v souboru či ve výsledku čtení z jiného systému. Přesnost modelu je omezená. Autorizace, oddělení dat od pokynů, rozsah nástrojů, schvalování, izolace pracovního prostoru a kontroly před vydáním dat platí i po kladném verdiktu. Viz [OWASP pro prevenci prompt injection](https://cheatsheetseries.owasp.org/cheatsheets/LLM_Prompt_Injection_Prevention_Cheat_Sheet.html) a [práva nástrojů enginu](../../agent-runtime-tool-surface.md).

První dodávka chrání vybrané vstupy před jejich využitím. Neřeší obecně závadný obsah, antivirovou kontrolu ani filtr všech odpovědí modelu. Ochrana přímého textu sama nepokrývá vzdálenou stránku, obrázek, předchozí tahy ani nově načtený výsledek nástroje. UI a audit ukážou přesně, které zdroje byly kontrolovány. Neimplementovaný bod nelze zaškrtnout.

## Konfigurace a vyhodnocení shod

**Výchozí nastavení je vypnuto** pro novou instalaci i existující profily. Žádná aktivní pravidla, automatické vyhledávání modelu, stahování, zahřívání ani odeslání telemetrie promptu. Experimenty a samostatná rozhodovací inference fungují nezávisle.

| Rozměr pravidla | Možnosti a původ |
|---|---|
| Rozsah | Instance a aktivní databázový profil, režim Personal / Shared, případně povolený konkrétní projekt a jeho životnost. |
| Vstup | Typované ID operace a původní kanál, například agentní zpráva přes HTTP, plovoucí agent Shared, Simple Chat, spuštění workflow, krok procesu, publikovaný relay. Běžný přenos a proud sdílejí logickou operaci. |
| Kdo | Ověřený účet, spravovaná identita klienta nebo konkrétní vydané pověření podle možností hostu. Bez ověřené identity nejsou takové selektory dostupné. |
| Co | ID agenta, workflow, procesu, jejich publikované verze, případně uzel, krok, cílová operace a publikace. Rozlišit kořenový i aktuální kontext a nový výskyt v cyklu. |
| Data | Povinná uživatelská část, volitelně explicitně vybrané části historie, souborů a odvozených vstupů. Vymezit, zda jsou nezkontrolované přílohy zakázané, nebo mimo dokumentovaný rozsah. |
| Metoda | Připnutá definice, přesný povolený cíl či místní algoritmus, druh skóre a kalibrace, prahy, rozhodovací tabulka, rozpočet, deadline a případný druhý stupeň. |
| Režim | Sledování nebo vynucení, vlastník, očekávaná revize, důvod, účinnost, omezení odchozích dat a identita vydávajícího. Koncept nemá provozní účinek. |

1. Aktivace je samostatná operace správce. Bez zapnutí se vrátit okamžitě. Odlišit potvrzený vypnutý stav od nedostupné konfigurace. Za provozu používat zkompilovaný neměnný snímek pro aktivní profil. Přepnutí profilu zneplatní starou generaci.
2. Mezi různými rozměry platí AND, uvnitř explicitního výběru OR. „Vše“ je vědomá volba, prázdný výběr je chyba. „Bez projektu“ je samostatná možnost. Rozlišit prokazatelnou nepřítomnost a chybu zjištění kontextu. Neznámý povinný údaj pro potenciální shodu ve vynucení nesmí způsobit obejití.
3. Vyhodnotit všechna odpovídající pravidla. Projekt může přidat ochranu, nesmí oslabit pravidlo instance. Sledování nemění akci. U vynucení má přednost potvrzená blokace, dále nedokončená povinná kontrola a nejistota. Povolit pouze při úspěchu všech povinných kontrol. Žádná implicitní výjimka podle pořadí nebo konkrétnosti.
4. Před vydáním upozornit na překryvy, nesplnitelná pravidla, konflikty lokality a součet nákladů. Zakázat cyklus či cestu odporující právům. Shodnou analýzu v jedné operaci sdílet pouze při stejné identitě a oprávnění, vstupních bajtech, revizi pokynů, metodě, cíli, parametrech a rozsahu. Rozdílné prahy pak vyhodnotit zvlášť. Při jistém zákazu lze další placená volání ukončit a označit neprovedená pravidla.
5. Při změně pravidel použít očekávanou revizi a atomické vydání. Vynucení musí mít důvěryhodně aktuální stav i při restartu a více hostech. Navrhuji verzovaný ukazatel pro profil, oznámení změny a potvrzení načtení všemi obsluhujícími procesy nebo vyřazení neaktuálního procesu z obsluhy. Ztráta platnosti oprávnění obsluhovat aktivní profil nesmí ponechat starý stav „vypnuto“. Ověřit možnosti stávajícího profilu v P0. Při nedostupnosti zdroje stavu nikdy nepředstírat první instalaci.
6. Při změně během čekání znovu ověřit před předáním dat. Při změně obsahu, cíle, práv, profilu či účinných pravidel zneplatnit dřívější souhlas. Nová kontrola musí být pod stejným rozpočtem a časem, jinak přerušit. Již odeslané požadavky nelze vzít zpět. Odmítnutý pokus se po uvolnění pravidla nespouští automaticky.

### Příklady pro náhled správce a integrační testy

| Výběr | Má se použít | Musí zůstat mimo toto pravidlo |
|---|---|---|
| API + agentní zpráva + pověření K | POST chat i jeho stream pro K | Stejný agent z UI, jiné pověření téhož účtu, pouhé čtení událostí |
| Shared + plovoucí agent | Okno přiděleného agenta s projektem i bez projektu | HTTP dotaz týmovému asistentovi, plovoucí Simple Chat, osobní instalace |
| Projekt A + workflow B + všechny kanály | B spuštěné v A z editoru, API, procesu nebo plánovače s ověřeným původem | Samotný projekt A, B v jiném projektu, později vytvořená kopie A |
| Projekt A vynucuje, konkrétní agent pouze sleduje | Obě pravidla pro daného agenta v A, zákaz projektu platí | Sledování nesmí odblokovat zprávu |
| Všechna workflow + souborová data + pouze místní zpracování | Ověřený lokální cíl s podporou skutečného typu | Přenos k externímu detektoru včetně vzdáleného backendu za místní proxy |

## Vstupní body a jejich vlastníci

Jediný HTTP middleware nevidí nativní UI a vnitřní volání. Zachycení pouze u providera by zase proběhlo příliš pozdě a ztratilo by původ. Každý vlastník níže volá stejnou aplikační politiku v bodě, kdy již zná oprávněný vstup a ještě může odmítnout jeho použití.

| Vstup | Kde navázat a co ošetřit |
|---|---|
| [AgentsApi](../../../src/App/CanDoItAll.Web/Api/AgentsApi.cs) a [AgentEventsApi](../../../src/App/CanDoItAll.Web/Api/AgentEventsApi.cs) | Pokrýt chat, execution run s agentem v cestě i těle a jejich streamované varianty. Přenést serverem určený původ do [společného vstupu běhu](../../../src/MAF/Common/CanDoItAll.AgentFramework.Core/Execution/AgentFrameworkWorkspaceExecutionService.ExecutionRuns.cs). Ověřit alternativy ze stejného zdroje, následné nové vstupy a plánování. `RequestedBy` ani `MetadataJson` od klienta nejsou autorita. |
| [Nativní chat agenta](../../../src/Modules/CanDoItAll.Modules.AgentFramework/Services/AgentChatOperationExecutor.cs) | Zachovat původní text oddělený od výsledku skládání kontextu. Zmrazit pozorovaný kontext a identitu okna při odeslání. Prověřit běžné odeslání, plánování a připojené soubory. Kontrolovat před publikací uživatelského tahu, spuštěním úlohy či nástroje. Aktivitu přípravy lze ukázat. [Obnova okna](../agent-chat-execution-lifetime.md) nemá spustit nový běh. |
| [SharedAgentWindowContent](../../../src/App/CanDoItAll.Web/Components/Collaboration/SharedAgentWindowContent.razor), [SharedProjectAssistant](../../../src/App/CanDoItAll.Web/Collaboration/SharedProjectAssistant.cs), [týmové API](../../../src/App/CanDoItAll.Web/Collaboration/SharedWebEndpoints.cs) | Samostatná cesta přes `AskWithProofAsync` a `AskWithoutProjectAsync`. `AskAsync` z HTTP musí nést jiný původ. Prověřit automatický výběr dokumentů, navazující konverzaci, sdílený výstup i další explicitní akce. Znovu ověřit obsah a práva souborů. Kontrolu přímé zprávy umístit před potenciální modelovou přípravu, druhou dle pravidla až po oprávněném načtení dat. |
| [Simple Chat](../../../src/App/CanDoItAll.Web/Api/LlmChatOperationsApi.cs) | Odeslání tahu z UI i API má jiného vlastníka než Agent. [Přijetí operace](../../../src/MAF/SimpleChats/CanDoItAll.AgentFramework.Llm.SimpleChats.Application/Application/LlmChatOperationAdmissionService.cs) drží transakci a zámek konverzace. Oddělit ověření a rezervaci ID, samotné posouzení mimo zámek a potvrzení s novým ověřením. Zachovat 202 a opakované čtení výsledku pro přijaté operace. |
| [Workflow](../../../src/App/CanDoItAll.Web/Api/WorkflowsApi.cs), [externí odpovědi](../../../src/App/CanDoItAll.Web/Api/WorkflowExternalResponseEndpoints.cs) | Kontrola vstupu startu, testu i nové externí odpovědi po ověření volajícího. Na uzlu posoudit nová nedůvěryhodná data až po [ověření zdrojů](../workflow-provider-disclosure-boundary.md), před jejich odesláním modelu či agentovi. Zahrnout dílčí workflow, agenta, mediální pokyn, čekání, obnovu, HTTP a soubory podle dostupné podpory. |
| [Procesy](../../../src/App/CanDoItAll.Web/Api/ProcessesApi.cs), Workbench, úlohy a plánovač | Získat identitu z přijatého plánu. Pokrýt nový vstup při spuštění, opakovaném zpracování a delegování agentovi, workflow či rozhodovacímu kroku. Předběžná kontrola spuštění sama nic placeného nevyvolá. Respektovat původ i při asynchronním předání. |
| [Sdílený provider](../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/SharedProviderRelayApplicationService.cs) | Po ověření publikace a tvaru požadavku před upstream voláním a obsahem streamu. Rozlišit Responses, Chat Completions a obrazovou operaci. Všechny klientem řízené části včetně deklarovaných rolí považovat za data. Relay nemůže důvěřovat vzdálenému ID projektu. Zachovat formát jeho chyb. |
| Diagnostika, nové API a experimenty | Explicitní cíle pro testovací chat providera včetně streamu a samostatnou rozhodovací inferenci. Běžný klient nemá přístup k internímu vyhodnocení. Oprávněný experiment pracuje s izolovaným účelem pouze v povoleném rozsahu, bez nástrojů a působení v produkci. Neudělit obecnou výjimku pro všechny testy. |
| Hlas, výběr promptu, schvalování a obnova | Přepis kontrolovat při jeho použití jako zprávy. Pouhý výběr, vytvoření konceptu, hlasová syntéza, čtení, zrušení, opakované sledování ani potvrzení beze změny nejsou nové prompty. Dodaný nový text je nový vstup. |

## Pořadí a stav

1. Ověřit velikost, formát, identitu, oprávnění k operaci, objektu a zdroji. Při nedostatku oprávnění nesmí ani detektor obdržet data. U opakování najít původní operaci a vyloučit dvojí platbu. Změněný vstup pod shodným ID odmítnout.
2. Určit skutečný původ, cílový model, minimální data a jejich verzi. Nepřipojovat tajné systémové instrukce, celý kontext projektu ani klíče. U vícedílné zprávy pokrýt části i jejich společný význam. Chybějící schopnost nebo limit znamená nepokrytý vstup. Zkrácení nesmí změnit nepokrytý vstup na bezpečný.
3. Vyhodnotit shody. Při shodě ověřit právo vydat data **také detektoru** včetně lokality. Omezení dědí oba stupně kaskády. Zákaz předání nezmění ani režim sledování. Vyhradit ID a rozpočet. Nedržet při inferenci zámky původního vlastníka.
4. Vyvolat přesně připnutou metodu bez paměti, nástrojů a schopnosti pokračovat v uživatelské úloze. Účel interní kontroly může vydat jen tento vlastník. Veřejné DTO a hlavičky jej neumí vytvořit. Zakázat zpětné trasování na vlastní chráněný relay a cykly vzdálených kontrol. Při neověřitelné trase ji nepovolit.
5. Aplikovat pravidla a zaznamenat minimální důkaz. Před původním účinkem znovu potvrdit oprávnění, verze, neshodu či verdikt a neprovedení práce. Důkaz platí jen pro tuto operaci a obsah. Změna souboru, kontextu nebo příjemce vyžaduje nové posouzení dotčené části.
6. Odeslat původní požadavek jen při povolení. Odmítnutí ukončí rezervaci a uvolní prostředky. U běžícího workflow či procesu zachovat skutečně vykonané předchozí kroky a zastavit dotčený krok před jeho účinkem. Nepředstírat vrácení již provedené práce.

| Stav kontroly | Sledování | Vynucení |
|---|---|---|
| Vypnuto nebo žádná shoda | Původní průchod bez inference | Původní průchod bez inference |
| Všechny povinné otázky bezpečné | Pokračovat | Pokračovat po ověření |
| Riziko nad hranicí | Evidovat hypotetickou blokaci | Zastavit s kódem blokace |
| Pásmo nejistoty, slabá podobnost | Zaznamenat výsledek případného druhého stupně | Jen schválený druhý stupeň, jinak zastavit jako nerozhodnuté |
| Timeout, vadná odpověď, vyčerpaný rozpočet, chybějící schopnost nebo důkaz | Ohlásit nevyhodnocení, původní požadavek smí pokračovat jen podle svých běžných práv | Zastavit s technickým či kapacitním důvodem. Nikdy nevykázat jako rozpoznaný útok. |
| Odvolané právo k původní operaci, zrušení | Původní práci neprovést | Původní práci neprovést |

U pravděpodobnosti rizika nastavit dvě hranice `L < H`. Hodnota pod L je bezpečná, od L včetně do H bez H nerozhodnutá a od H včetně riziková. Víc otázek vyhodnotit explicitní tabulkou, například libovolná riziková odpověď zastaví práci a povolení vyžaduje všechny bezpečné. U tříd použít úplné mapování. Hranice musí mít vazbu na metodu, definici a kalibrační zprávu.

## Provoz, chyby a soukromí

- Pro budoucí hlavní API navrhuji 422 pro blokaci a nerozhodnutý vstup s odlišnými kódy, 429 pro kapacitu a 503 pro neproveditelnou kontrolu. U existujících tras zachovat formát vlastníka a zdokumentovat mapování. Před začátkem streamu vrátit běžnou chybu, po odeslání hlaviček jedinou koncovou událost podle původního protokolu. Žádné tokeny cílového modelu ani výsledky nástrojů před souhlasem.
- Do auditu patří neprůhledná korelace, autorita a oddíl, čas, verze pravidel a metody, druhy pokrytých částí, stav, důvod, časování a náklad. Nezapisovat dotaz, soubory, výstup detektoru, interní prompt, tajemství ani celé výjimky. Pro vazbu uvnitř operace použít chráněný otisk s omezenou životností. Omezit čtení detailů a agregace mezi účty.
- I při Detailed v [historii](../../provider-request-history.md) prosadit metadata v obou směrech až u zapisovatele, včetně [chatového driveru historie](../../../src/MAF/Common/CanDoItAll.AgentFramework.Maf/Runtime/History/HistoryChatDriver.cs), nového protokolu, průběhu, událostí a diagnostických výpisů. Zvlášť prověřit vstup předem uložený frontou a proxy logy. Obnovení konceptu je lokální, odmítnutí nemá vytvářet novou kopii v historii chatu.
- Sledování má také cenu a může předat citlivá data. Použít omezenou kapacitu a vlastní krátký deadline. Bez explicitně schválené retence neukládat těla do dodatečné asynchronní fronty. Při výpadku auditu evidovat zdravotní stav a nevyhodnocený pokus, vynucený vstup bez požadovaného důkazu odmítnout.
- Provozní souhrn rozlišuje shody, výsledek modelu a akci. Falešně pozitivní či negativní výsledek v produkci lze určit až po nezávislém posudku. Reportovat pokrytí anotacemi a výběrové zkreslení. Vlastníci konfigurace mohou z jiného prostředí obnovit předchozí vydání bez volání vadného detektoru. Administrativní přístup musí i tehdy vyžadovat současná práva a audit.
