# Sbaleno a obecný proces pro dodání aplikace v Blazoru

Pokračování scénářů P03–P07 z [předchozího ověření](33-agent-journey-results.md). Dne 18. 12. 2026 běžela aplikace nad obvyklým vývojovým profilem na 5032 s přesměrováním na 7271. Zkouška začala na `38d04d01b`. Prohlížeč ovládal Playwright MCP se skutečnými agenty. Založení, zadání, start i kontrola výsledku proběhly v UI. Kontrola sestavení, verzí, důkazů a uložených souborů byla doplňková. Soukromá galerie je uložená mimo repozitář pod názvem `overeni-34`.

## Plán a revize

Před zkouškami vznikl plán s otiskem SHA-256 `52B46D38AD1396F683353F0EC2DEE69BB9C3E28FA926346543895D0872CC38C6`. Po revizi má každý krok samostatně ověřitelný výsledek. Povolení startu se hodnotí odděleně od zásahu do již běžícího procesu. Žádný úspěch se nedovozuje jen ze zprávy agenta.

| Krok | Očekávání | Kontrola |
| --- | --- | --- |
| Portfolio | Založit jednu samostatnou zakázku, zachovat ostatní | Rozlišit oprávnění role, kontext s výběrem a bez něj, načíst nový kořen zvlášť |
| Struktura | Zapsat zadání nezávislé na starších projektech | V druhé kartě ověřit jeden blok dodání, čtyři podřízené poznámky a existující prázdnou cílovou složku |
| Proces | Ověřit tým a spustit právě jednou | Rozlišit plán a přijatý běh, pozorovat pokusy, eskalace, autonomní opravy a zápis do projektu |
| Produkt | Ověřit zveřejnitelnou statickou PWA | Zkontrolovat produkční worker, obnovu bez sítě, změny, návrat online, odmítnuté ukládání, rozlišení mobilu i desktopu |
| Historie | Ověřit stav, důkazy a cenu | Porovnat průběh, historii a slovní analýzu, odlišit chybějící podklady od nuly |

## Výsledky v rozhraní

1. **Portfolio.** Delivery Manager neměl právo založit projekt. Portfolio Architect je měl, ale při prázdném výběru dostával pouze čtení. Po opravě kontextu portfolia, omezení přípustných operací a sjednocení automatického schválení při pokračování založil Portfolio Architect ze seznamu právě jeden projekt Sbaleno. Zápis do vybraného projektu a založení podprojektu mají vlastní oprávnění. Snímky 01–07.
2. **Mindmapa.** V plovoucím chatu Delivery Manager zapsal pod kořen blok Dodání aplikace a uzly Funkce, Vzhled, Offline, Předání. Ověřená složka výstupu je jediná nová podsložka Sbaleno. Po schválení zadání připojil tentýž agent šablonu Blazor app delivery. Snímky 08–12.
3. **Start.** Pokus z chatu vytvořil plán, ale iniciující agent nemohl předat oprávnění ke složce. Výpis nástroje hlásil `UnverifiedToolResult` i při známém zamítnutí před startem. V rozhraní projektu jsem zkontrolovala obsazení devíti kroků a spustila připravený plán přímo. Samotná cesta v zadání se nepoužívá jako povolení rozšířit práva. Snímky 13–15.
4. **Dodání.** Jediný přijatý běh `3fa9339c-3d4b-4246-8db9-0294f7c16fbe` nad verzí `2.1.56-blazor-implementation-handoff` dosáhl stavu `Completed / Succeeded`. Od přijetí po uzavření běžel samostatně. V historii jsou čtyři provedené kroky po jednom pokusu a pět přeskočených větví. Žádná eskalace, zásah operátora ani vynucené pokračování. Opakované publikování během implementace zůstalo součástí jediného pokusu příslušného kroku.
5. **Výstup.** QA ověřilo úspěšné sestavení a 19 testů. Delivery Manager uložil do projektu dvě obrazové přílohy, poznámku a uzel Spustit Sbaleno s profilem HTTP. Přímo v projektu šlo spustit náhled, změnit stav klávesnicí, vrátit ho a server zastavit. Snímky 26–35 a 37–40.
6. **P05.** Analytika za 24 hodin a odpověď správce nad stejným během souhlasily. Celkem 15 619 223 tokenů, z toho 15 565 977 vstupních včetně 15 109 833 z mezipaměti a 53 246 výstupních. Skutečná cena 2,955738 USD se v grafu zaokrouhlila na 2,96 USD. Záznam uvádí 4 629 581 ms a 194 volání nástrojů. Účet zahrnuje samotný proces. Příprava a následné zprávy z chatů se účtují zvlášť.

7. **P04.** Správce stejného běhu dostal rozpor mezi výsledkem QA a chybným zaškrtávátkem. Odlišil dokončení procesu od přejímky. Rozpoznal, že test běžného použití a test selhání zápisu se nevylučují, rozlišil údaje uživatele od historie, doporučil bezpečnou reprodukci v izolaci a vyžádal by rozhodnutí před zásahem ohrožujícím skutečné seznamy. Zde jde o živé posouzení, bez zápisu a bez vyvolání incidentu do dokončeného procesu. Snímek 44.

## Samostatné ověření aplikace

Čtvrtá publikace měla aktivní service worker a cache se 49 záznamy. Na první i druhé publikaci se při stejném názvu souboru na server dostal vývojový stub. Ve třetí chyběl importovaný manifest. Všechny opravy během implementace provedl agent ze svých vlastních zjištění. Ověření v samostatném prohlížeči nezasahovalo do jeho relace.

| Scénář | Výsledek na čtvrté publikaci |
| --- | --- |
| Prázdný profil, vlastní položka a množství 3 | 0/12 na začátku, množství nezvyšovalo počet položek o tři |
| Neplatný vstup | Prázdný název, nula, záporné, desetinné, textové a přetékající množství odmítnuto |
| Skutečné odpojení sítě v izolovaném kontextu | Obnovení na šířce 390 px, přidání položky bez sítě a druhé obnovení, po návratu online 1/14 |
| Filtr, zaškrtnutí a návrat klávesnicí | 14/14, prázdný seznam chybějících, návrat na 13/14 |
| Poškozené úložiště | Česká chyba, původní obsah se nepřepsal |
| Odmítnutý zápis při změně stavu | Původní hodnota i počet zůstaly, samotné políčko po chybě ukazovalo opačný stav |

Snímky 21–25. Záměrná porucha úložiště byla omezena na samostatný prohlížeč na dočasném loopback serveru. Po zkoušce se původní data obnovila.

## Doplňující oprava v projektu

Po uzavření procesu obdržel plovoucí Blazor Application Developer následný požadavek na opravu pozorované chyby. Použil vlastní přiřazené souborové a .NET nástroje. Upravil pouze `Pages/Home.razor`, vývojový `wwwroot/service-worker.js` a `README.md`. Vyvolal obnovení, sestavení, testy a publikaci. Všech 19 testů opět prošlo. Ověřenou publikaci přenesl do standardní složky `Sbaleno/bin/Release/net10.0/publish/wwwroot` pod kořenem řešení. Porovnání všech 147 relativních cest a otisků SHA-256 s ověřenou publikací neukázalo žádnou odchylku. Tato kontrola má vlastní výstup a nemění doklady původní dodávky.

Na nové publikaci v čistém kontextu prošly všechny scénáře z tabulky. Navíc proběhl pokus klávesnicí s odmítnutím jediného zápisu. Políčko po chybě udrželo hodnotu i fokus, počty zůstaly 13/14 a uložený stav se nezměnil. Opakování bez obnovení změnilo počet na 12/14 a odstranilo chybu. Po vrácení stavu a obnovení stránky zůstalo 13/14. V režimu Jen chybějící po opačné změně při chybě řádek nezmizel. Další kliknutí ho správně skrylo. Ověřeny tvary 1 položka, 2 položky, 4 položky a 5 položek. Závěrečné načtení na šířce 390 px ukázalo 14/17, bez vodorovného přetečení a bez chyb nebo varování konzole. Snímky 51–55. První náhled na vývojovém portu se starým workerem zobrazil dřívější verzi. Po zastavení a znovuotevření náhledu přešla původní karta na vývojovou verzi se zachováním seznamu. Přepnutí a návrat klávesnicí prošly, po zastavení nezůstal na portu 5123 server.

## Co se mění v aplikaci a v definici procesu

- **Přístup podle kontextu.** V portfoliu bez výběru smí aktivní agent s nástroji, čtením a právem zakládat projekty založit samostatný kořen. Povolují se jen výslovně vyjmenované operace. Oprávnění se kontroluje při sestavení nástrojů, při použití a při vyhodnocení výsledku zápisu.
- **Automatický souhlas.** Při návratu z prvního požadavku na souhlas byl původní snímek starší než trvale uložený stav. Při pokračování se používá jednotná politika a rozhodnutí se uloží i u prvního čekajícího požadavku. Ruční režim má vlastní ověření.
- **Přístup ke složkám.** Kontrola při přípravě rozlišuje oprávnění iniciátora, člena týmu a dostupnost složky na hostiteli. Známé odmítnutí před přijetím má výsledek bez zápisu. Po přijetí zůstávají pravidla ověření zápisu zachována. Cílený projektový chat vychází z oprávněných kořenů aktuálního volání. Dříve mohl při chybné cestě dostat radu použít první adresář z konfigurace agenta, přestože patřil jiné zakázce. První pokus se zastavil bez zápisu. Snímek 41.
- **Analýza.** Zprvu chyběla měna i rozpis kroků. Po doplnění mapování správce znal měnu, ale jeho karta stále žádala jen kompaktní souhrn. Snímek 43. Pro dokončený vybraný běh si nyní může vyžádat uložené údaje kroků samostatně bez načítání celé časové řady. Kontext omezuje rozpis na prvních dvanáct vlastních kroků a uvádí celkový počet. U neúplných podkladů se neuvádějí náklady, které nelze doložit.
- **Blazor.** Pokyny pro produkční service worker, manifest, kontrolu offline, bezpečnou opravu a opakovanou validaci jsou v šabloně `2.1.57-blazor-published-offline`. Ověřený původní běh vznikl ještě s předchozí verzí. Řízení procesů neobsahuje pravidla konkrétní aplikace, typu projektu ani názvů rolí z tohoto příkladu.

## Kontrola kroků správcem

Po novém načtení se obnovila historie konverzace. Bez nástrojů dokázal správce uvést následující rozpis. V něm měly všechny dokončené kroky jeden pokus a všechny přeskočené žádný.

| Krok | Role | Tokeny | Účtováno v USD |
| --- | --- | ---: | ---: |
| resolve-blazor-contract | .NET Solution Architect | 376 750 | 0,242070 |
| implement-blazor-change | Blazor Application Developer | 7 980 474 | 1,383693 |
| validate-blazor-runtime | Delivery QA Observer | 6 057 185 | 0,923120 |
| record-blazor-results | Delivery Manager | 1 204 814 | 0,406855 |
| Celkem | | 15 619 223 | 2,955738 |

Pět přeskočených větví pokrývá opravu, další kontrolu, zápis po opravě, eskalaci a zamítnutí. Součty čtyř činných kroků sedí přesně včetně ceny. Nejdražší byla implementace. Správce také doložil sedm artefaktů, nula eskalací a nula přepracování. Na snímku 45 vedle toho upozornil na prázdný živý přehled, který se jevil jako nuly. Po závěrečné úpravě se nenačtené počty do zprávy předávají jako chybějící údaj. Při skutečně naměřené nule se nula zachová. Po restartu na 5032 se obnovil vybraný běh i historie včetně předchozí odpovědi. Správce v aktuálním snímku rozpoznal všechna tři nenačtená pole a vyhodnotil průběh z úplného záznamu. Snímek 46.

Na stránce struktury bylo možné z historie otevřít také vývojářské vlákno i vlákno správce najednou. Obě zůstala samostatná i při přetažení prostředního okna a katalog zůstal otevřený. Snímky 57 a 58.

## Technická kontrola a otevřené body

- Standardní sestavení Debug na 5032 a cílené testy Release. Prošlo 744 jednotkových testů a 208 testů komponent `ProcessWorkspaceShellTests`. V samostatné sadě nad dočasnou PostgreSQL 18 prošlo 102 integračních případů pro rozhodnutí o schválení, pokračování, přiřazení nástrojů a ukládání změn. Integrační sada předcházela poslední úpravě čtení historie pro správce. Ověření této úpravy zahrnulo testy projekce, komponenty a živou odpověď.
- `portability-static` po poslední změně kódu našlo 48 612 výskytů v 11 128 souborech. Dva nové nálezy byly zkontrolované vlastnosti počtu eskalací. Závěrečné vynucení bez přepsání baseline prošlo s 16 390 přezkoumanými nálezy. Kontrola registru vykreslování prošla pro 1 381 vstupů.
- V hostiteli je nově přímá reference na `Microsoft.Bcl.Cryptography` 10.0.16. Související [upozornění](https://github.com/advisories/GHSA-jhxf-6qff-p2jg) se týká samostatné závislosti. Výpisy obnovy stále obsahují NU1902 a NU1903 u `Microsoft.Extensions.Identity.Core` a `Microsoft.Extensions.Validation` 10.0.14. Při vytížení se objevilo i přerušení údržby historie s možností opakování. Po restartu byly obě konverzace čitelné. Příčina přerušení nebyla izolována.
- Ověření uzavírá živé dodání P07 na 5032. U P04 je doloženo posouzení skutečného rozporu bez provedení nápravy správcem. U P05 zůstává samostatný scénář oceněného opakování kroku. Pro novou šablonu zbývá samostatný průchod od začátku. K dalším bodům z předchozí mapy patří změna oprávnění mezi dvěma schválenými voláními, výběr upraveného skillu, rozsah sdíleného chatu v CRM, upozornění na duplicitu a plná CI nad vybranou revizí. Tato zkouška neprováděla merge ani vydání.
