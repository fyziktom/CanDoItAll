# 24. Přílohy před prvním spuštěním, plánování a náklady projektů

Výchozí bod je `1fb100132` na větvi `development`. [Minulá kontrola](23-chaty-opravneni-a-spotreba.md) ověřila výběr obrázku a dílčí součty. Tentokrát se ověřuje skutečný požadavek, účet, konkrétní projekt a součet po otevření dalšího projektu.

## Přílohy a galerie

Sponka původně četla artefakty již existujícího běhu. Výběr dokumentu pro další zprávu má nyní vlastní vstup ve společném editoru. Příloha je odebratelná ještě před odesláním. Výstupy předchozího běhu zůstávají samostatné. Obrázky mají nadále vlastní tlačítko.

- `AgentPromptFile` přijímá neprázdný text v UTF-8 do 128 KiB bez omezení na konkrétní příponu, PDF a dokumenty DOCX, XLSX a PPTX do 10 MiB. U dokumentů se kontroluje formát podle názvu a signatury. Jde o vstupní kontrolu, která nenahrazuje antivirovou analýzu. Přijetí dokumentu konkrétním modelem závisí na poskytovateli a transportu. Neznámý binární obsah se odmítne.
- Osobní instance využívá úložiště příloh workspace. Při čtení dokumentu se kontroluje umístění ve vyhrazeném adresáři i skutečný obsah. Výběr modelu pro obrazový vstup zohledňuje pouze obrázky. Odebrání z konceptu vyřadí obsah z požadavku. Nejde o příkaz k mazání uloženého souboru.
- Sdílený chat přijme dohromady nejvýše čtyři přílohy o celkové velikosti do 10 MiB. Před odesláním služba znovu ověří přidělení agenta a práva. V projektovém kontextu dokument vyžaduje samostatné oprávnění k předání souboru modelu. Při chatování bez projektu se uživatel rozhoduje o vlastním výběru z počítače. Tím nezíská přístup k projektovému úložišti. Obsah pro další zprávu se v tomto režimu neposílá jako součást každé další zprávy z historie.
- Galerie vyžaduje `Read Prompts` (`api.prompts.read`). Ověření probíhá i ve službě. Vedoucí vložil šablonu do konceptu, autor bez oprávnění viděl důvod a stejná kontrola odmítla přímou adresu. Přidělení agenta automaticky nepřidává další práva účtu.

## Odkud pochází částka

Původní souhrn četl nativní běhy. Požadavky samostatných účtů byly uložené jinde a obecným běhům workflow a procesů chyběla účetní příslušnost. `SharedRunCosts` nabízí při spuštění volitelný cíl **Charge run to project**. Vyžaduje přístup k projektu, úpravu struktury a manažerský přehled. Znovu se ověří identita účtu a stejná životnost projektu. Volba cíle slouží k vyúčtování. Sama nepředá modelu žádná projektová data.

| Pohled | Co kontrolovat |
| --- | --- |
| Manager Summary → This project → Load summary | Projektové konverzace, přiřazená samostatná workflow a rodičovské procesy. Uživatel vidí částky a počty svého projektu bez obsahu cizích zpráv. |
| Dashboard → Model usage · Last 7 days | Správce vidí spotřebu účtů za workspace. Člen vidí svoje chaty a dostupné běhy napříč projekty i bez přiřazení. V součtu se vnořené workflow nezapočte podruhé. |
| Dashboard → Agent run tokens a Agent run cost | Zaznamenané nativní exekuce agenta za celou historii. Záhlaví bylo původně označeno jako celková spotřeba. |
| Detail běhu | Srovnat tokeny a známou cenu se záznamem poskytovatele. Chybějící ceny zůstávají označené. Hlasové služby nejsou součástí součtu tokenových nákladů. |

`SharedManagerAccountUsage` čte účty podle instance, profilu, projektu, životnosti a časového rozsahu. Změnu identity a oprávnění kontroluje před čtením i po něm. U jednoho dne se zobrazí datum a částka, při více dnech průběh. Existujícím běhům bez přiřazení se projekt zpětně nehádá. Nový zakladatel dostane na svém novém projektu mimo jiné Gantt a Manager Summary. Přístup modelu k souborům tím nezíská.

## Důkaz na dvou projektech

Živý test používá izolovanou databázi, prohlížeč a syntetické zadání. Uživatel spustil proces na Atlasu, potom jeho workflow zvlášť na Borealu. Test otevřel Manager Summary v nové záložce před druhým spuštěním i po něm. Kontroluje kategorii, počet tokenů, částku, den a součet proti uloženým měřením. Prázdný Boreal před spuštěním nesměl ukázat náklady Atlasu.

| Kontrola | Tokeny | USD podle testovací sazby |
| --- | ---: | ---: |
| Atlas, proces včetně dvou volání | 6 354 | 0,006446 |
| Boreal, samostatné workflow | 184 | 0,000230 |
| Dashboard tohoto účtu | 6 538 | 0,006676 |
| Jiný test, agent u prvního projektu | 155 | 0,000164 |
| Tentýž agent u druhého projektu | 70 | 0,000073 |
| Dashboard projektových chatů v tomto druhém testu | 225 | 0,000237 |

Volání OpenAI byla skutečná. Pro test výpočtu používáme sazby 1 USD za milion vstupních tokenů, 0,50 za vstup z cache a 2 za výstup. Faktura poskytovatele se může lišit. Počty se při opakování mohou změnit. Test vychází z obdržených měření. V dalších dvou scénářích se kontrolovaly historie Simple Chats pod dvěma přihlášeními a cena samostatného běhu workflow. Přílohy v první zprávě obsahovaly syntetický obrázek, text a PDF se dvěma různými kódy. Hlas ověřovala testovací zvuková stopa.

**Ruční ukázka má vlastní data.** Vytvořila jsem přes UI dva další projekty. V testovací instanci bez přístupového klíče jsou u těchto projektů tři označené ukázkové záznamy z dřívějšího měření projektových chatů, bez zpráv nebo identifikátorů skutečných uživatelů služby OpenAI. Pro účet vedoucího odpovídá Atlas 153 tokenům a 0,000161 USD, Boreal 70 tokenům a 0,000073 USD. Součet je 223 tokenů a 0,000234 USD. Původní společný projekt zůstal při kontrole na nule. Dashboard má klouzavé sedmidenní okno. Pozdější přehrání ukázky nebo nová aktivita mohou součty změnit. V ruční databázi se nevytvářely fiktivní běhy procesů nebo workflow.

## Kalendář a plánovač

- V místní i sdílené instanci se ověřilo přepnutí projektu mezi dnem, týdnem, měsícem, rokem a seznamem. Obě databáze mají rozdílné události.
- V globálním Scheduleru se zkontroloval editor, časování a výběr cílů včetně procesu. Ve stálé ukázce se neukládal žádný plán na pozadí. V odděleném prostředí se ověřilo uložení, nové načtení, skutečné spuštění Quartz, opakování stejné verze workflow, běh po odhlášení s mandátem a zastavení po jeho odvolání.
- Globální Scheduler spravuje úlohy celého workspace. Vedoucí a autor s omezenými oprávněními k projektům mají přístup k projektovému kalendáři. Globální provoz vyžaduje správce nebo odpovídající provozní práva napříč projekty i oběma druhy automatizace. Stránka musí zůstat nedostupná také při přímém zadání adresy. Starým plánům se mandát při migraci nepřiděluje.

## Další opravy z průchodu aplikací

Přímá cesta `/chats` respektuje oprávnění k běžným chatům. Otevření procesu bez předem vybraného klíče už nesdílí měněnou kolekci mezi souběžnými čteními. Při vypršení relace přejde prohlížeč na přihlášení i při otevřené stránce s navigačním zámkem. Odpojení JS při rušení pásu záložek se zpracuje i při uvolnění modulu. Konflikt při uložení vydrží automatickou obnovu. Kontejnery dostaly pro balíčky pluginů zapisovatelný adresář uvnitř dat instance. Kontrola šířky záložek čeká na skutečné dokončení změny velikosti okna.

## Reprodukce a rozsah ověření

- Sestavení Release na `development` používá lokální `CanDoItAll.Components` na revizi `8e22165f` včetně `602f7bde`. Při sestavení aplikace a testů použijte `-p:UseLocalCanDoItAllLibraries=true`. Samostatný nezměněný balíček tyto úpravy neobsahuje. Poslední revize produktového kódu v ruční dvojici je `04010cfef`. Otisky webu, modulu plánovače, jeho UI a čtyř knihoven komponent souhlasily v obou hostech. Před a po poslední výměně se nezměnilo 11 kontrolovaných tabulek v každé databázi.
- Rychlý odchod z plánovače mohl dokončit import JS až po uzavření kalendáře. Zrušené uvolnění modulu potom vyvolalo chybu celého spojení s Blazorem. Před opravou se podařilo reprodukovat dvě chyby včetně přesného místa ze serverového logu. Po opravě prošlo 68 testů plánovače a 16 rychlých přechodů na nový plán z dashboardu a spolupráce ve dvou instancích. Ošetření zrušení při importu je omezené na končící komponentu.
- Při opakovaných přechodech se kontroluje URL, skutečně aktivní karta a dostupný formulář. Test `Standard_modules_follow_the_signed_in_account_across_navigation_direct_links_and_revocation` po každé z 19 zamítnutých adres znovu otevírá povolený katalog. Ověří publikovanou verzi, nepřítomnost soukromého návrhu a následný návrat na přihlášení po odebrání oprávnění. Původní průchody trpěly i časovými limity při přechodu mezi stránkami. Po opravách a doplnění ověření při přechodu prošel scénář dvakrát za sebou bez diagnostiky.
- [Matice přímých adres](24-trasy.csv) obsahuje 39 cest ve čtyřech profilech, včetně aliasů, cílových stránek chyb a očekávaných odmítnutí. Z 156 pokusů dostalo 114 odpověď 200 a 42 podle práv odpověď 404. Kontrolovala jsem obrazovky v Chromium při velikosti 1512 × 955, chyby v prohlížeči, stav načtení, šířky a serverové výjimky. Po odhlášení v jedné kartě se další otevřená karta vrátila na přihlášení bez zobrazení chybového pruhu. Test adres ověřuje přístup a vykreslení. Nepokrývá všechny možné zápisy ve všech dialozích, všechny kombinace oprávnění ani výkon proti betě.
- Na této sadě změn se ověřilo 1 069 různých položek testů aplikace včetně 37 případů Playwright, z nichž čtyři použily živé OpenAI. Jde o sjednocení cílených běhů, v němž se započítává poslední výsledek po opravě. Pro knihovnu komponent prošlo dalších 350 testů BaseLib a 116 testů Ganttu. Proběhla kontrola registru 1 377 vstupů a úplný `portability-static` bez zápisu do baseline s výsledkem PASS pro 16 342 prověřených výskytů. Během sestavení zůstalo upozornění NU1903 na `Microsoft.Extensions.Validation` 10.0.14.
- V dialogu autora lze čtení šablon povolit přes **Team → Accounts → Edit → Choose capabilities → prompts → Read Prompts → Use selection → Save user**. Editaci jsem při ověření zrušila beze změny práv. V ukázce už může šablonu vložit vedoucí.
