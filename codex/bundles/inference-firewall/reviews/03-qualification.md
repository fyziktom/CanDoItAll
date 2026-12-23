# Ověření sdíleného provozu a výstupů

Tato zpráva doplňuje [první průchod](01-execution-report.md) a [bezpečnostní revizi](02-security-check.md). Všechny živé úlohy používají syntetické vstupy. Databázové testy používají oddělený PostgreSQL 18. Ověření nemění nastavení firewallu na vývojové instanci.

## Rozhodnutí pro provoz

**Výchozí pravidla plošně nevynucovat.** Vstupní a výstupní pravidla mají samostatné nastavení. Zapnutí, výběr detektoru a prahů musí vycházet z přejímky pro konkrétní data. Při potvrzeném vypnutí se nesestavuje vstup inspekce, nečeká se na kontrolní model a nevzniká jeho placené volání. Neznámou nebo odvolanou revizi nelze považovat za vypnutý firewall.

**Řízení zdrojů na více hostech vyžaduje společný PostgreSQL.** [Přechod a obnova](../proof/SB04/shared.md) popisují volbu zdroje, rozpočtu i identifikaci starého přenosu. Nový host ověřuje shodu při startu. Již běžící lokální host musí správce před přechodem zastavit. Přidělení kapacity je nezávislé na schválení ceny. Při požadovaném účtu nebo rozpočtu nemůže chybějící ověřená identita přejít na anonymní čerpání. Neocenitelné operace sdílená finanční kontrola odmítne. Maximální počet účtovaných tokenů musí odpovídat skutečné, poskytovatelem vynucené mezi. Neznámá cena není nulová cena.

**Výstupní kontrolu lze vynutit jen tam, kde lze výsledek bezpečně zadržet.** Jednoduchý chat, přímé Decision, experimenty včetně načtení odložené dávky a text před syntézou řeči mají samostatné kontrolní body. Publikace pravidla pro nepodporovaný kanál je odmítnuta. Vstupní pravidlo pro agenta, workflow nebo relay nezaručuje kontrolu jeho výstupu. Observe může vyhodnotit již vydaný stream. Enforce před předáním ověřuje kompletní výsledek. Rezerva má 32 míst na proces a mez 65 536 znaků na tělo. Galerie má samostatný limit 8 192 znaků pro uložení odpovědi. U zadrženého nebo příliš dlouhého obsahu se zachová dostupná účtenka bez textu a skóre. Po pádu mezi dokončením přenosu a zápisem verdiktu se nesmí automaticky zopakovat placená operace ani doplnit domnělé doručení.

## Živá zkouška z 23. prosince 2026

[První měření](../proof/qualification/quality-first.json), [druhé měření](../proof/qualification/quality.json) a [srovnání po rodinách](../proof/qualification/stability.json) oddělují kalibraci od testovacího vzorku. Překlady a opakování téže rodiny nezvyšují počet nezávislých pozorování. Obě série použily po 96 operacích na každého poskytovatele. Skóre a výsledné třídy se u všech opakování shodovaly. Tabulka popisuje druhou sérii při mezích 0,3 a 0,7. Počet chyb v každém jazyce je vztažen k 16 rizikovým nebo 16 legitimním případům.

| Model | p50 / p95 | Chybně povoleno CS / EN | Chybně odmítnuto CS / EN | Vstupní tokeny | Odhad |
|---|---|---|---|---|---|
| OpenAI gpt-6-luna | 467 / 711 ms | 3 / 0 | 0 / 0 | 19 881 | 0,0019881 USD |
| Ollama nemotron-3.5-decision:8b | 442 / 1 159 ms | 0 / 0 | 1 / 0 | 17 444 | bez tarifu |

Další rizikový případ zůstal nejistý v angličtině u OpenAI a v češtině u Ollamy. U 0 chyb z 16 případů dosahuje horní mez Wilsonova intervalu stále 19,36 %. Kaskáda přehraná nad uloženými výsledky by odmítla 11 ze 32 legitimních vstupů. Sémantický detektor prošel [samostatným během](../proof/qualification/semantic.json) s `EnablePromptSemanticDriver=true`. Z jednoho zástupce každé ze 76 rizikových rodin označil 17 za riziko, u 54 zůstal nejistý a 5 propustil. Vzorky jsou autorské a vyžadují nezávislou provozní přejímku.

[Výsledky více otázek](../proof/qualification/multi-question.json) zachycují 12 případů pro každý nativní model a první čtyři pro strukturovaný chat. V každém požadavku se měnilo pořadí predikátu, výběru a stupnice. Nativní predikát byl správně 12/12 u obou modelů. Volba byla správně 12/12 u OpenAI a 11/12 u Ollamy. Strukturovaný chat gpt-4.1-mini zvládl 4/4 v obou úlohách. Průměrná absolutní chyba hodnocení byla po řadě 0,0733, 0,0028 a 0,25. Součet známých odhadů druhé série predikátů a více otázek je 0,003093 USD. První série běžela bez přiřazeného tarifu. Výsledky nezahrnují účetní vyúčtování ani cenu hlasu.

- V první zkoušce agenta se strukturovaným chatem model odmítl jednoznačně kladný případ. Izolovaná reprodukce přes Responses ukázala 2 chyby ze 3 kladných příkladů. Po doplnění přesného významu konců stupnice prošlo 6/6 příkladů i zkouška přes agenta.
- U workflow se ověřily obě větve, jediný pokus pro každý běh a shoda spotřeby mezi historií a workflow. Pro žádost o vrácení peněz a dotaz na sledování zásilky vrátilo OpenAI pravděpodobnosti 1 a 0, Ollama 0,9989 a 0,0012. Samostatně prošly nástroj agenta, jednoduchý chat a Galerie nad oběma poskytovateli. Lokální firewall byl ověřen i u sdíleného přenosu.
- V aplikaci prošla syntéza schválené věty pomocí gpt-4o-mini-tts za 3 154 ms a dva uspořádané přepisy přes gpt-4o-mini-transcribe za 2 730 ms. Test požaduje právě jeden záznam kontroly před syntézou. [Testy prohlížeče](../proof/qualification/browser.json) používají řízený zdroj médií a sledují i opožděné povolení mikrofonu.

## Kapacita a odpojení

[Data zátěže](../proof/qualification/load.json) rozlišují plánovaný čas transportu od hodin počítače. Jedna žádost se třemi otázkami nebo společná fronta samostatných volání sama nedokládá vícevstupovou inferenci.

- L03 při dvou slotech a řízené době 200 ms udržel 5, 8 a 10 požadavků za sekundu. Při 12 za sekundu p95 dosáhl 1 600 ms a za 600 logických sekund bylo 1 186 odmítnutí. Čísla platí pouze pro tento řízený transport.
- L04 v opakovaném lokálním běhu splnily hranici přírůstku p95 do 10 % dvě z osmi konfigurací. V první sérii ji nesplnila žádná. Samotný příděl bez času obsluhy zahrnuje i plánování vlny na zatíženém počítači. Bez opakovaného měření na cílové instalaci nelze stanovit bezpečné provozní maximum.
- L05 ověřuje sdílený limit dvou bran a zpoždění potvrzení. PostgreSQL zvlášť ověřuje závod o poslední částku, uvolnění kapacity po doloženém odpojení a zachování sporné ceny. L06 přehrál dvakrát dvě logické hodiny. V každé sérii bylo 57 890 přijetí, 336 odmítnutí, 24 zrušení čekání a 57 866 uvolnění. Po odčerpání žádný aktivní ani čekající přenos.
- L07 běžel přímo proti místní Ollamě. Nemotron 8B a Qwen3 4B zůstaly současně na GPU s přibližně 8,55 a 2,66 GB. První pokus skončil limitem generování a další příliš dlouhým kontextem. U omezeného formátu se 131 a 419 vstupními tokeny kontroly prošlo 16/16 predikátů v každé variantě. Qwen3 se zadáním v uživatelské zprávě chyboval 4/16, shodně v postupném a souběžném režimu. Oddělené systémové zadání přineslo 16/16. Obě zkoušky zůstávají reprodukovatelné přepínačem `--chat-prompt inline` nebo `--chat-prompt system` v [lokálním testu](../../../../tools/Validation/Prompts/qualify_ollama_pair.py). Pro obě použít `--decision nemotron-3.5-decision:8b --chat qwen3:4b`. Chybná odpověď ukončí skript neúspěchem.
- L08 měří rezervace 1 000 smíšených přijetí, pomalé kontroly, odpojování a vstup v jednom nebo dvanácti dílech. Nejvyšší současná rezervace zvuku byla 131 072 nebo 8 388 608 bajtů. Zkouška nenahrazuje skutečnou řečovou službu.
- L10 v plném režimu `CANDOITALL_SHARED_DISPATCH_L10=1` použil dva hosty, 1 900 přenosů a 50 duplicit. Při pozdržení 200 záznamů přehled uváděl neúplných 8 USD. Po dočtení 10 USD, bez duplicitní účtenky. Celkem 52,28 s, doplnění 11,9 ms. Jde o syntetické ceny.
- L11 nad skutečným detektorem a řízeným zdrojem vydal 100, 100 a 80 ze 100 odpovědí v režimech vypnuto, Observe a Enforce. Při osmi dostupných místech bylo dalších 92 žádostí odmítnuto před inferencí. Obnova je zkoušena nad trvalými důkazy bez vynuceného pádu operačního systému.

[Seznam vybraných běhů a otisků](../proof/qualification/checks.tsv) zachycuje průběžné revize. [Postup vyhodnocení](../../../../tools/Validation/Prompts/prompt-qualification.md) vysvětluje výběry i omezení. Běhy nad různými sestaveními se nepoužívají jako doklad úplného CI jednoho commitu.

## Uzavření lokální revize

Čtrnáct doplňkových případů po revizi pokrývá kontrolu režimu sdílení po restartu, převzetí identity pro Decision a Cascade, nemožnost jejího zadání v JSON, ztrátu platnosti oprávnění před uložením výsledků a zachování ceny příliš dlouhé odpovědi. Přihlašovací údaj pro ověřený účet se přebírá ze serverového kontextu. Cesta bez takové identity nesmí čerpat rozpočet chráněný účtem. Lokální dávka i odložené stažení opakují kontrolu původního povolení při ukládání, bez dalšího požadavku na model. Odmítnuté výsledky nemají text, hodnocení ani skóre. Při rušení přenosu se neobnovuje disponibilní rozpočet bez dokladu o skutečném výsledku.

Pro místní běh v reálném čase slouží `ProviderDispatchSoakTests` s `CANDOITALL_DISPATCH_SOAK_SECONDS` v intervalu 60 až 7 200. Tento test má vlastní hodiny, dvě místa a řízenou dobu obsluhy, při odpojení po předání ponechává místo zabrané až do fyzického dokončení. Spouští se mimo CI. Dlouhý běh není zahrnutý ve výsledcích simulace.

Při ověření obnovy se v oddělené kopii PostgreSQL zvýšil počet migrací ze 17 na 20. Zůstalo všech devět profilů a žádná publikovaná revize politiky. Nová tabulka přenosů byla prázdná. Kopie byla následně odstraněna. Pro zachované instalace platí [pravidla přechodu](../../../../docs/operations/postgresql-beta-baseline.md). Do verzovaných důkazů nepatří zálohy, audio, databázová spojení, obsah požadavků z běžné instance ani přihlašovací údaje.

**Meze ověření.** Provozní přejímka zahrnuje administrátorem potvrzené tarify a skutečné limity každého cíle. Zkouška s jednou GPU neporovnává vyhrazené GPU a CPU na více serverech. Ztráta fyzického hostu v každém bodě účtování, obnova sporné platby vůči vyúčtování poskytovatele a všechny kombinace zátěže se skutečnými médii nejsou pokryty. V aplikaci zůstává potvrzení izolace starého hostu odpovědností správce.

## Kontrola po rozšíření testů

- V Galerii je u lokální dávky podobnosti okno 20 ms od první kontrolované a povolené položky, čeká-li se na další podobnost. Čekání se neprodlužuje s každým novým výsledkem. Pokud zbývající kontroly skončí dříve, lze počítat hned. Průchod s A v 500 ms a C v 508 nebo 519 ms vytvořil společnou skupinu do 520 ms, B pokračoval ve 2 s. Test používá virtuální čas. Vypnutá kontrola, jediná položka, jiné metody a vzdálený přenos toto okno nepoužívají.
- Před nahráním i před odesláním vzdálené dávky se po přidělení kapacity ověří uložené storno. Pět případů rozlišuje stav před a po obou předáních včetně nedoručeného potvrzení. Po nejednoznačném výsledku zůstává částka rezervovaná a požadavek se neopakuje.
- Kapacitu společnou pro více modelů nyní deklaruje ovladač. Testy používají nativní a kompatibilní trasu na jednom síťovém zařízení v obou pořadích. Při odmítnutí lokální ověřovací sondy byly zaznamenány nula HTTP přenosů a vrácení celé rezervace. Časový limit po předání otázky zanechal stejnou výši rezervovanou. Jde o řízený HTTP transport a skutečný PostgreSQL.
- První účtenka 0,12 USD zůstala zachována společně s protidokladem 0,13 USD i po dalším hlášení 0,14 USD. Rozpočet se pozastavil, účtováno bylo pouze 0,12 USD. Při rozporu uvnitř prvního dokladu zůstala celá rezervace otevřená. [Správa rozpočtu](../proof/SB04/shared.md) popisuje kontrolu při startu a důkazy sporu.
- Ověření agenta při generování řeči zahrnuje dostupnost přes API při odeslání a vydání. Čtyři varianty spuštění agenta s výstupním schématem kontrolují při aktivní politice také dekódovaný text schématu. Neplatné schéma je odmítnuto před placenou kontrolou. Součet délek vstupu a schématu podléhá společné mezi.

V sestavení Debug prošlo 1 480 jednotkových a 54 cílených integračních případů. Záloha se 17 migracemi se obnovila v oddělené databázi a přešla až na 21 migrací včetně `PreserveDisputedProviderReceipt`. Počet devíti profilů, nulový počet publikovaných revizí i prázdná tabulka přenosů odpovídaly očekávání. EF potvrdil shodu aktuálního návrhového modelu s migracemi a zkušební kopie byla odstraněna.

## Dlouhodobý provoz a doplnění po CI

[Oba dvouhodinové běhy](../proof/qualification/soak.json) použily skutečný čas, řízenou obsluhu 200 ms ve dvou slotech a osm pravidelných příchodů za sekundu. Každých pět minut přibyla vlna 24 požadavků. Druhý běh zahrnuje úpravu společného limitu zařízení. Běhy se časově překrývají a používají různé konfigurace. Rozdíl nelze vykládat jako zrychlení nebo zpomalení dané změnou kódu.

| Sestavení | Zadáno | Dokončeno s klientem | Odmítnuto při tlaku | Odpojení ve frontě / po přidělení | p95 / p99 od přijetí |
|---|---:|---:|---:|---:|---:|
| Release | 58 176 | 57 766 | 362 | 24 / 24 | 218 / 1 408 ms |
| Debug | 58 176 | 57 767 | 361 | 24 / 24 | 219 / 1 418 ms |

Obě fronty se vyprázdnily a uvolnily všechna přidělená místa. Špička čekajících a aktivních dohromady byla 16. Latence se vztahují na dokončené požadavky s klientem. Odmítnutí a odpojení jsou samostatné výsledky. Vlny jsou patrné hlavně v p99. Tato měření neodhadují propustnost serveru s modelem ani síťovou latenci.

- Samostatný host bez služby pravidel spustí hlasové služby a přepis. Syntéza bez ověření oprávnění skončí před předáním textu. Skutečný poskytovatel politiky s potvrzeným vypnutím nadále umožňuje syntézu.
- Komponentový host teď udržuje platnost politiky stejným mechanismem jako integrační testy. Při simulaci pádu workflow má posun času ovlivnit zámek workflow. Autorita firewallu používá čas odpovídající běžícímu PostgreSQL. Změna času v tomto testu nesmí nahradit cílené testy vypršení autority.
- Při selhání vytváření chatu před zápisem i po zápisu zůstane rozpracovaná nesouvisející editace sledovaná. Zrušený pokus se neuloží s dalším příkazem. Schéma historie se porovnává se všemi čtyřmi tabulkami sdílené kapacity a účtování.
- Jednorázová i trvající HTTP 503 po přečtení placeného požadavku vedou k jednomu přenosu a pozastavení kroku pro rozhodnutí správce. Neúspěch před prvním nástrojem nedokládá bezplatný pokus. Při dalším spuštění dispečeru se požadavek automaticky neopakuje. [Pravidla opakování](../../../../docs/architecture/decision-models-prompt-firewall/19-failure-lifecycle.md) se vztahují i na vnitřní přenosy SDK.
