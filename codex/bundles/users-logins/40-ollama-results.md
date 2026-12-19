# Ověření přenosu a Ollamy před sloučením

Dne 18. 12. 2026 proběhla zkouška v prohlížeči proti trvalým testovacím profilům Personal a Shared. Obě databáze byly před aktualizací zálohovány. Adresy a identifikátory platí jen v této laboratoři. Výsledky nejsou souhlasem ke sloučení ani k vydání.

## Přenos projektu a nákladů

- Osobní instance používala veřejný certifikát vydavatele, ověření jména hostitele a HTTPS. Přístup na soukromou adresu se povoluje i pro HTTPS. Autorizace využila vyhrazený strojový token pouze pro katalog a volání. Server mapoval jeho identifikátor z registru na účet odesílatele.
- V Pilotní zakázce zůstal ukázkový soubor PS1. Náhled správně umožnil jen kontrolu. Nepodporované uzly další ukázky vedly k výslovnému odmítnutí. Žádný soubor ani uzel se při exportu potichu neztratil.
- Na Orionu jsme zaškrtli žádost o spárování. Nový tiket s dohodnutým SHA-256 převzal jiný účet, nahrál ZIP a správce ověřil obsah, shodu názvů a nezávislou kopii. Skutečný ClamAV povolil příjem. Ve stejné databázi už existoval jiný Orion.
- První náhled nesprávně vrátil nulu. Proměnná prostředí s pomlčkami nepřežila vstupní shell. I po použití 32 číslic v názvu ponechalo automatické načtení konfigurace prázdný slovník s klíči typu Guid. Explicitní načtení sekce přijímá formáty N a D a odmítá konfliktní nebo prázdné identifikátory. Opětovná revize téhož schváleného ZIP po restartu správně nabídla dva požadavky.
- Po výslovném zahrnutí měla nová kopie v přehledu Manager Summary dva dřívější požadavky, dohromady 18 976 tokenů a známou cenu 0 USD. Počty souhlasily se záznamy vydavatele. Samostatné workflow se do výpočtu nedostalo. Živý chat nad kopií se přidal jako nová úspěšná aktivita. Cenu placených požadavků, neznámou cenu a ochranu před dvojím přiřazením ověřují samostatné testy se známými částkami.

## Procesy a historie workflow

Přenos testovaný v Playwrightu zahrnul šablonu agenta, jednoduchý proces i složený proces s importovanou rolí, lokálně ověřenou konfigurací spuštění a podprocesy. Změněný otisk závislosti zabránil vytvoření kopie. Oprava role v definici .NET kroku ponechává validaci procesů obecnou. Před přijetím definice zkontrolujte instalované verze. Kopie zůstává konceptem.

V profilech 5251 a 5252 nebyl starší tiket s kopií workflow ani importované workflow s externím jmenným prostorem, které by vyžadovalo změnu práv. U původních definic jsme příznaky publikace neměnili. Kontrola oprávnění nově přeneseného workflow a soukromé verze po úpravě běží také jako integrační test. Závěr o existujících datech platí pouze pro tyto dva profily.

## Ollama v uživatelském rozhraní

| Kde a jak | Pozorování |
|---|---|
| Personal, přímý poskytovatel | Plovoucí chat s přístupem ke čtení našel úkol Připravit podklady. |
| Personal, připojený vydavatel | Chat použil nástroj a vysvětlil rozdíl mezi osmihodinovou projekcí a uloženým termínem. U Orionu zjistil oba úkoly. |
| Shared, Společná zakázka | Agent vrátil správný projekt, 5 úkolů a 4 vazby. |
| Shared, přenesený Orion | Gantt i agent potvrdili návaznost přípravy a revize smluv a celkem 16 hodin. Výběr práv rozlišuje stejnojmenné projekty podle ID. |
| Dvě workflow na Personal | Výběr poskytovatele před vznikem snímku promptu, validace, náhled a záznam výsledku. Přímé i přenesené volání vrátilo 17 a správnou kontrolní značku. Vydavatel zaznamenal skutečný model. |

## Zápis do Ganttu a další dotaz ve stejném vlákně

Pro tento postup sloužila osobní kopie Orionu. Přenesenou kopii na serveru jsme ponechali se dvěma úkoly. Právo na úpravu úkolů dovolilo přidat dvouhodinovou kontrolu předání. Samotné pořadí řádků a navazující čas nevytvořily závislost. Pro nástroj, který zapisuje vazby, dostal dočasný agent oprávnění k celé struktuře jen v Orionu. Po testu jsme mu odebrali všechna projektová oprávnění, vypnuli nástroje a automatické schvalování a ověřili archivaci.

Při přímém volání se po přidání vazby odpověď zastavila na hranici okna 32 768. Model dostal 32 697 tokenů a stihl vygenerovat dalších 70. Agent ohlásil chybu, ale po opětovném otevření projektu byly uloženy tři úkoly a dvě závislosti. Dva dřívější požadavky přes vydavatele vrátily HTTP 400. Přesnou příčinu těchto dvou odmítnutí nelze ze záznamu vydavatele určit.

Pro další práci s celou strukturou jsme zvolili okno 65 536. U obou testovacích poskytovatelů jsme nastavili 240 sekund pro vyřízení požadavku. V osobní instanci totéž platí pro importy díky volitelnému nastavení `AgentFramework__Providers__ImportedInferenceTimeoutSeconds`. Požadavek přes vydavatele se studeným modelem trval 140 sekund. Agent vytvořil Předávací zápis 39 od 06.00 do 07.00 UTC dne 19. prosince 2026 a připojil závislost na Kontrole předání 39 bez prodlevy. Běh trval 5 minut 12 sekund, navazující kontrola 2 minuty 25 sekund. Po znovunačtení Gantt zobrazil čtyři úkoly a tři závislosti.

Integrační testy s řízenými odpověďmi poskytovatele samostatně pokrývají dostupnost zápisu při automatickém schválení. Pokud Ollama nepodporuje požadované interaktivní schválení a automatické schválení je vypnuté, zápis se nenabídne. Oprávnění uživatele a agenta se vyhodnocují i při automatickém schválení.

[Měření a Modelfile](../../../docs/operations/ollama-thinkingcap/README.md) · [Postup pro správce](../../../docs/operations/personal-and-shared.md)
