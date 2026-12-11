# Adresné tickety pro transport

## Od porady ke sdílenému workflow

1. Autor v osobní instanci na `/team` stáhne ZIP prezentované revize. Ovládací prvek **Calculate SHA-256 of the downloaded ZIP** na stejné stránce vypočítá otisk vybraného souboru. Autor předá název, typ a otisk manažerovi při prezentaci nebo jiným ověřeným kanálem. Další export může dát jiné bajty. K odeslání použije uložený ZIP.
2. Na cílové instanci manažer otevře **Transfer requests → New transfer ticket**. Vybere typ, zadá uživatelské jméno příjemce, název návrhu a dohodnutý otisk. **Send ticket** doručí pozvánku do přihlášeného pracovního prostoru adresáta. Otevřená stránka načte pozvánku tlačítkem **Refresh requests**.
3. Adresát uvidí vystavitele, platnost, očekávaný otisk a ovládací prvek pro tento balíček. Server ověří účet a atomicky rezervuje pokus ještě před otevřením proudu se souborem. Ověří přesný SHA-256 původního ZIPu, název, typ a inventář. Teprve poté uloží bajty do karantény.
4. Vystavitel otevře přijatou žádost. Vidí přiložené soubory, velikosti, otisky, upozornění na skripty a odpovídající záznamy na cíli. Případný konflikt musí vypořádat. Schválení se váže k aktuální revizi, výsledku skeneru a aktuálním kandidátům. Nález žádost zamítne, nedostupný skener ji ponechá k dalšímu pokusu o kontrolu.
5. U podporovaného workflow může vystavitel po schválení ručně vytvořit soukromý koncept, pokud správce zapnul `EnableWorkflowDrafts`. Publikace a spuštění mají vlastní postup. U projektu je výsledkem schválený obsah v karanténě. Aktivace sdíleného projektu a zámek původní kopie vyžadují samostatné ověření identity zdrojové instance.

## Rozsah oprávnění

| Kdo | Co smí provést |
| --- | --- |
| Registrovaný uživatel s `api.transfers.submit` | Vidí vlastní žádosti. Jednou odešle soubor do svého platného ticketu. |
| Pověřený účet s `api.transfers.manage` | Vystaví ticket jinému uživateli s právem odesílat, může ho vzít zpět a jako jeho vystavitel rozhoduje o přijatém balíčku. V jeho kontrole se mohou objevit shody ze sdílených katalogů, včetně jména, pracovního e-mailu a firmy odpovídajícího kontaktu CRM. Právo proto přiděluje správce jmenovitě. |
| Správce cílové instance | Může vystavovat vlastní tickety, vidí souhrn fronty a může zastavit i cizí otevřenou žádost. K dokončení cizího případu po změně odpovědnosti vystaví nový ticket. |
| Vedoucí projektu | Samotná projektová role spravuje členství daného projektu. Pro firemní transport potřebuje výslovné pověření na cíli. |

Osobní instalace může mít v `WebHost:Collaboration:Transfers:DestinationOrigin` nastavenou HTTPS adresu sdíleného serveru, například `https://team.example`. V nabídce **Prepare transfer** otevře tlačítko **Open shared workspace** kořenovou adresu serveru v nové kartě. Po přihlášení přejde uživatel z Dashboardu do **Transfer requests** (`/team/requests`) a vybere svůj ticket. Přihlášení a upload proběhnou na cíli pod samostatnou relací.

Odkaz nebo identifikátor žádosti slouží k vyhledání. Server vyžaduje ověřenou identitu konkrétního příjemce a zvlášť kontroluje vystavitele. Obě transportní práva jsou určena lidským účtům. Změna revize oprávnění kterékoli z těchto osob zneplatní původní souhlas, i po pozdějším opětovném přidělení práv. Výchozí správce je identita spravovaná konfigurací nasazení. Jeho vlastní rozhodnutí vyžaduje platnou správcovskou relaci.

## Výpadky, odvolání a upgrade

- Ticket umožňuje jediný pokus během 24 hodin. Překročení kapacity nebo povolené velikosti odmítne server před rezervací. Záměna ZIPu, chybný manifest nebo přerušené čtení po rezervaci pokus spotřebují. Uživatel si pro opravený balíček vyžádá nový ticket.
- Dva požadavky na tentýž ticket soutěží o jedinou atomickou změnu stavu v PostgreSQL. Odvolání platí i během čtení. Po skončení přenosu se znovu kontrolují oba účty, revize rezervace a čas. Při neshodě se do karantény neuloží žádné bajty. Po pádu serveru obsazený pokus zůstane nepoužitelný. Vystavitel jej může odvolat nebo nechá uplynout platnost.
- Hostitel přijímá dva ZIPy současně a každý může mít nejvýše 8 MiB. Pro jednoho příjemce připadá osm míst pro pozvánky a uchované balíčky, celá instance má 32 míst. Stažení pozvánky s prázdným archivem místo uvolní. Do vypršení platnosti se stažení započítává do historie, která pojme 16 záznamů na příjemce a 64 na instanci. Přijatý obsah má sedmidenní retenci. Také rezervace tvorby konceptu má sedmidenní lhůtu k obnově. Již zapsaný nativní koncept si ponechá svou identitu i po vyčištění karantény.
- Migrace `20261209102519_SharedTransferInvitations` ponechá dokončené historické výsledky a rozpracované staré žádosti označí `LegacyClosed`. Původní bajty zůstanou v karanténě do konce retence. Existující koncept má nadále vlastní životní cyklus. K pokračování předkladatel dostane nový ticket. Pro návrat k původnímu hostiteli po použití ticketů se obnoví předmigrační záloha.
- Spojení s důvěryhodným účtem a shoda dohodnutého otisku prokazují oprávnění podat konkrétní bajty. Pokud byl počítač kompromitovaný již při prezentaci, může odpovídat i otisk škodlivého souboru. Z toho důvodu jsou kontrola obsahu, skener, kontrola vazeb a lidské rozhodnutí samostatné podmínky i pro přesně padnoucí ZIP.
- Osobní instalace má funkci ve výchozím nastavení vypnutou. Běžné otevření a úprava osobního projektu nevyžadují službu ticketů, kontrolu účtu ani spojení se sdíleným serverem. Výpočet otisku spouští uživatel výběrem souboru.

## Ověření

Při starším přenosu celého projektového modulu se kontrolují také členství, návazná souborová oprávnění a oprávnění ke jménům přiřazených osob z CRM. Tento formát neumí zachovat vazbu na identitu účtu cílové instance. Záznamy proto blokují hromadný přenos při kontrole zdroje i při kontrole cíle pod zámkem. Adresný návrh projektu má vlastní exportér a předává jen výslovně zahrnuté podklady. O členství v cílovém projektu rozhoduje vedoucí ve sdílené instanci.

První CI na `development` odhalila chybějící registraci těchto tabulek v zámcích přenosu a dva zastaralé výčty tabulek v testech. Po opravě prošlo na Windows všech 12 971 stabilních jednotkových testů. Dalších 52 integračních testů ověřilo shodu modelů a kontrolu přenosu na PostgreSQL, včetně samostatně uloženého oprávnění CRM bez projektového záznamu v cíli.

Přenos historie souborů ověřuje existenci vlastníka prostřednictvím projektového databázového kontextu. Po rozšíření modelu měl pro tuto operaci neúplný seznam tabulek. Kontrola referencí a zámky nyní čerpají z jedné deklarace v `ProjectsDbContext`. Test porovnává deklaraci se skutečně mapovanými entitami EF. Samostatný test na dvou databázích ověřuje, že se historie přenese i při rozdílné roli stejného účtu v obou projektech. Cílovému účtu přitom zůstane původní role čtenáře a žádné zdrojové oprávnění k souboru se nepřenese.

Na revizi `2a4a68190` prošlo 7 browserových E2E scénářů, 61 integračních a 78 jednotkových testů. Přihlášení proběhlo proti skutečnému Keycloaku a simulátoru Microsoft Entra ID. Kontrola použila skutečný ClamAV s neškodnou testovací signaturou a PostgreSQL 18.6. EF potvrdil shodu modelu s migracemi.

Před sloučením s `development` prošlo rozšířené ověření na Windows v konfiguraci Release. Na PostgreSQL 18.6 prošlo 222 integračních testů, dále 86 jednotkových a osm scénářů v Chromiu. Nový scénář používá dva běžné účty, souběžné úpravy popisu, ruční sloučení změn a snížení role v otevřeném editoru. Osobní export workflow otevřel přihlášení na nastaveném sdíleném hostiteli. Statická brána potvrdila všech 16 240 existujících nálezů beze změny a registr renderování ověřil 1 347 vstupů.

PostgreSQL testy kontrolují oprávnění před otevřením proudu, konkrétního adresáta a vystavitele, končící platnost, obě revize účtů, souběh, odvolání během čtení, záměnu obsahu, odmítnutí při nefunkčním skeneru a migraci ze skutečného předchozího schématu. Browserový scénář používá dvě samostatné instance, skutečný export z osobního hostitele, samostatné účty a kontrolu stavu výsledného konceptu v databázi. Výsledek běhu a přesné filtry obsahuje [záznam ověření](proof/transfer-tickets.json).

Chromium v rozlišení 1920 × 1080 zobrazilo adresátovi vystavitele, termín a celý očekávaný otisk vedle projektového portfolia. V kontrole záměrně neúplného zkušebního projektu jsou vidět skript v inventáři, chybějící definice a obě možnosti rozhodnutí. [Pohled adresáta](proof/workflow-ticket.png) · [Kontrola projektu vystavitelem](proof/ticket-file-review.png)
