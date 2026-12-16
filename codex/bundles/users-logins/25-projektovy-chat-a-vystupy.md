# Přidělený agent, projektové dokumenty a účtování

Ověření ze 16. 12. 2026 navazuje na [přílohy, kalendář a účtování](24-prilohy-kalendar-a-uctovani.md). Výchozí revize aplikace byla `289a4182c`. Změny jsou na větvích `development`. Přehled [39 adres a čtyř úrovní přístupu](25-trasy.csv) rozlišuje přístupné stránky a záměrně nedostupné adresy. Manuální instance mají vlastní data. Testy s dočasnými databázemi žádná oprávnění do těchto instancí nepromítají.

## Jak vyhodnotit původní problém

- Sdílená instalace neměla použitelnou přístupový klíč k OpenAI. Po aktivaci obou instalací a restartu bez vstupního souboru klíče uspěly nové požadavky na obou adresách. Klíč je ve vlastním šifrovaném úložišti každé aplikace. Neúspěch poskytovatele se oznamuje podle typu chyby, bez vypisování obsahu zpráv a klíčů. Chybějící klíč, prázdný výsledek, vypršení limitu a nevhodný transport dokumentů mají zvláštní pokyny.
- Právo chatovat a právo odeslat obsah projektového souboru poskytovateli jsou samostatná. U Společné zakázky nemá vedoucí povolené předávání dokumentů. Výběr souboru zůstává nedostupný a editor vysvětluje omezení. Skutečný uživatelský dokument se při testu nikam neposílal. Podkladem pro ověření byly nově vytvořené zkušební soubory.
- Sdílený katalog odstraňoval model už při zpracování dat a jeho zobrazení vypínal i v mapování společné karty. Nyní ukazuje název modelu a dál odstraňuje citlivou konfiguraci. Katalog a kontrola přidělených schopností používají jeden aktuální snímek. Kontrola oprávnění probíhá i po načtení. Pokud uživatel klikne během obnovy katalogu, jeho požadavek se zpracuje po jejím dokončení.
- U vedoucího se na kartě Capabilities zobrazily přidělené nástroje, dovednosti a MCP. Z této karty před opravou v reprodukční zkoušce nebylo možné otevřít HR chat ani po 80 sekundách. Po opravě byl editor dostupný po jediné aktivaci ve všech třech pokusech, přibližně po 4, 14 a 12 sekundách. Vzorkování probíhalo po dvou sekundách při souběžných testech. Tato pozorování nejsou výkonnostním limitem. Autorovi se ovládání HR ani Capabilities bez příslušného přístupu nezobrazí.
- Ve Workforce před výběrem zabíral seznam 97 % těla dialogu a po výběru 61 %. Při šířce 968 bodů nebyl vodorovný přesah. Okno zůstalo přístupné i po dalších 67 sekundách. Samostatná zkouška vypršení relace ověřila návrat k přihlášení bez chyby Blazoru.

## Přenos dat a kontrola výstupů

1. V izolovaném projektu Atlas byl první dotaz napsaný před volbou souboru. Projektové PDF a přiložený sešit daly přes OpenAI Responses kód ORCHID73, hodnotu 134 a rozdíl 53. Soubor mimo povolený výběr se nezobrazil. Při výběru jednoho dokumentu z projektu během psaní zůstává první koncept zachovaný i při stránkování. Povolení, identita projektu, aktuální soubor a jeho otisk se kontrolují i při práci s historií.
2. V okně **Save reply to project** uživatel potvrdí název, obsah a formát. Oprávnění pro úpravu struktury a soubory se vyžadují i při zápisu. Uložení používá kontrolovaný upload. Test ověřil stažení a obsah XLSX i upraveného PPTX. Podporované jsou i Markdown a TXT. Výchozí export PPTX dělí text na snímky řádkem `---`. Soubory Office potřebují u OpenAI přenos Responses. Při pokusu s XLSX na Chat Completions poskytovatel přijal jen PDF.
3. Sdílený agent obdrží vybraná data a jeho výsledek před uložením potvrzuje uživatel. Osobní agent ve vlastním běhovém prostředí může s povolenými nástroji pracovat samostatně. Pět kroků v izolovaném projektu Garden zahrnovalo čtení PDF, XLSX, TXT a MD a vytvoření sešitu, interaktivní HTML kalkulačky, SVG, obrázku PNG generovaného modelem a prezentace s oběma obrázky. Rozdíl cen 187 a 134 EUR je 53 EUR. V kalkulačce byly ověřeny i výsledky −34, 0 a 119 EUR po změně vstupů. U obrázku, HTML, XLSX a prezentace se porovnaly bajty po načtení přes Project Structure.
4. Nástroje `workspace_write_presentation` a `workspace_inspect_presentation` jsou v existujícím modulu pro dokumenty. Vytvoření či výslovné nahrazení celé prezentace má vlastní kontrolu přístupu a limitů. Úprava jediného snímku se zachováním všech cizích prvků podporovaná není. Binární prezentace se neotevírá v textovém editoru. Snímky byly prohlédnuty po vykreslení PowerPointem. FileTools už znal typ souboru. HTTP rozhraní a schéma databáze se neměnily, katalog těchto interních nástrojů není součástí OpenAPI v SharedInfo.
5. Pro běžné chaty se ověřilo, že každý ze dvou účtů se stejnými oprávněními vidí jen vlastní vlákno. U agentů se testovalo opětovné otevření historie, jiný účet, odebrání přístupu, obrázek, příloha, galerie a hlasový vstup z testovací nahrávky. Vlastní fyzický mikrofon a reproduktor uživatele nejsou tímto testem pokryté.

## Co se má sčítat

Na 5252 v účtu vedoucího odpovídaly následující součty databázi, Manager Summary a oknu sedmi dnů na dashboardu. Jde o projektové chaty z doby kontroly. K původním třem voláním přibyla dvě živá volání přes Delivery Managera. Další zprávy nebo posun časového okna čísla změní.

| Projekt | Požadavky | Tokeny | Náklad v USD |
| --- | ---: | ---: | ---: |
| Atlas | 3 | 1 371 | 0,002685 |
| Boreal | 2 | 1 292 | 0,0004341 |
| Dashboard | 5 | 2 663 | 0,0031191 |

Dřívější zaokrouhlení v souhrnu zkracovalo částku u Borealu na šest desetinných míst. Nyní je vidět i poslední číslice. Při dvou prázdných, ale účtovaných pokusech v řízeném testu je do součtu zapsáno 20 vstupních tokenů včetně osmi z mezipaměti a čtyři výstupní. Vznikne jediný záznam spotřeby, koncept zůstane k dispozici a do historie se nepřidá prázdná odpověď.

Samostatný test workflow porovnal přidělený projekt, historii a dashboard. Další test procesů ověřil i dílčí workflow. Kontrolní projekt do součtu prvního projektu nevstoupil. V osobním testu Garden bylo zvlášť uloženo 20 pozorování textového modelu za 0,00789118 USD a jedna obrazová inference za 0,02501 USD. Celkem 0,03290118 USD platí jen pro oněch pět kroků. Uvedené ceny aplikace počítá z místního ceníku. Nevypovídají o celkové fakturaci OpenAI ani o ostatních zkouškách. Doplnění evidence obrazu pokrývá přímé osobní běhy se známou spotřebou, bez zpětného přepočtu historie.

## Plánování

Z Ganttu lze v oprávněném sdíleném projektu otevřít editor dvojklikem. Uložení úkolu, obnovení a změna průběhu z 25 % na 100 % se testovaly v obou režimech. Zbývající plán klesl ze 125,50 USD na 94,125 USD a poté na nulu. Historie zůstala oddělená. Pro kontrolu dvou dnů a zaokrouhlování byly připravené syntetické historické částky 2,75 a 8,2500001 USD v různých projektech. Graf neopakuje datum. Kalendář prošel přepnutím dne, týdne, měsíce, roku a seznamu na obou instancích. Samostatně se porovnala podoba panelu ve třech šířkách v SSR a WebAssembly. U Scheduleru se ověřilo načtení a omezení rolí. Ve zvláštní databázi se po obnovení editoru zachoval režim kontroly HR. Naplánované workflow běželo i po odhlášení. Po odebrání oprávnění se příslušná úloha zastavila a kontrolní plán pokračoval. Opakování události po restartu opět použilo stejný soubor ve struktuře projektu. V ručních instancích nevznikla opakovaná úloha.

Instance na 5032 při kontrole neposlouchala. Sloužily proto dostupné lokální záznamy [Garden](../../../docs/demo-5032-gardener.cs.md) a [ověření](../../../docs/demo-5032-overeni.cs.md). Existující projekty Tetris 3, Garden a Quotation se na 5032 znovu nespouštěly.

## Jak kontrolu zopakovat

Použijte [postup testování](../../../docs/testing.md), izolovanou databázi PostgreSQL a lokální sourozenecké knihovny. Sestavení i běhy Playwright byly v Release. Živé testy vyžadují výslovné zapnutí a čerpají kredit. Záznamy galerie pro porovnání s předchozí verzí zůstávají jen v místním pracovním prostředí.

| Ověření | Výsledek |
| --- | --- |
| Přidělený agent se simulovaným i živým modelem, správa oprávnění Workforce, Gantt v obou režimech | 5 z 5 na konečném sestavení |
| Oddělení běžných chatů, workflow, proces, delegace přístupu k souborům, správa agenta, vypršení relace | 6 z 6 v průběhu oprav. Správa agenta zopakována také ve skupině pěti. |
| Scheduler a běh přes Quartz | 3 ze 3 na konečném sestavení |
| Zkoušky dokumentů a související pravidla | 267 z 267 v cíleném běhu |
| Adresy v prohlížeči | 114 načtených, 42 očekávaně skrytých. U projektových procesů v osobním režimu a u správce se po prvním snímku během načítání čekalo na skutečný seznam definic. |
| Kontroly přenositelnosti | 6 + 4 + 7 kontrol Pythonu. Registr 1 378 vstupů. Po revizi nových pravidel řazení, práce s cestami, názvy a SVG a přesunu dokladů o zápisu prošla závěrečná kontrola 16 363 evidovaných výskytů bez přepínače pro přepis. |

Počty jednotlivých běhů se překrývají. Testování neobsahovalo celou sadu CI ani všechny možné zápisové akce na 39 stránkách. Sestavení hlásilo stávající NU1903 u `Microsoft.Extensions.Validation` 10.0.14 a CS1573. Nepublikovalo se do hlavní větve.
