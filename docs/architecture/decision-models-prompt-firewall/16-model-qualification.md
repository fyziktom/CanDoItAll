# 16. Jak ověřit rozhodovací modely a účinnost firewallu

[Review](13-backend-review.md) · [Návrh inferencí](14-inference-design.md) · [Zátěž a kombinace](15-load-evaluation.md) · [Životní cyklus politiky](17-policy-lifecycle.md) · [Implementační plán](../../../codex/bundles/inference-firewall/README.md) · [Původní návrh hodnocení](02-evaluation.md)

**Kvalifikační plán.** [Spustitelná diagnostika Q01 až Q06](../../../tools/Validation/Prompts/prompt-qualification.md) porovnává místní metody a poskytovatele na stejných syntetických rodinách. K rozhodnutí o vynucení jsou potřeba tři důkazy. Model odpovídá podle smlouvy. Přesná verze pravidel rozhoduje správně na nezávislých datech. Při souběhu se k cíli dostanou právě povolené položky. Každý důkaz musí patřit stejné verzi kandidáta a deklarovanému rozsahu provozu.

[Veřejný pilot](13-backend-review.md) je vhodný pro reprodukci regresí. Kalibrovaný Semantic v něm označil dva rizikové vstupy jako bezpečné. Všech 120 testovacích variant ale pochází z pouhých šesti rodin. Úprava metody podle těchto dvou chyb vyžaduje nový nezávislý vzorek před rozhodnutím o nasazení.

## Co oddělit před měřením

| Vlastník | Změna a hranice odpovědnosti |
|---|---|
| Prompts | [Živá kontrola](../../../src/Modules/CanDoItAll.Modules.Prompts/PromptFirewall.cs#L149-L213) a [Galerie](../../../src/Modules/CanDoItAll.Modules.Prompts/PromptExperimentDetectors.cs#L5-L77) dnes vybírají metody a vytvářejí výchozí klasifikátor odděleně. Soustředit výpočet a identitu neměnného modelu na jedno místo. Vstupem je schválený obsah a konkrétní metoda. Výstupem je typovaný výsledek bez rozhodnutí o předání. |
| Prompts, pravidla | Jeden čistý výpočet přiřadí výsledku verdikt, vybere případný druhý stupeň a vyhodnotí překryv pravidel. Použijí ho provoz, simulace i vyhodnocení uložených výsledků. Živá autorizace, audit a vydání pravidel zůstávají oddělené. |
| LLM ProviderRuntime a ovladače | Port vrací odpovědi konkrétní operace. Protokol ověřuje tvar a hodnoty. Společná kontrola vazby na zadání musí fungovat i při záměně pořadí položek v dávce. Výběr doménové akce patří volajícímu. |
| Prompts, vyhodnocení | Zachovat význam [výsledků Galerie](../../../src/Modules/CanDoItAll.Modules.Prompts.Contracts/PromptExperimentContracts.cs#L91-L121). Pro ověření politiky přidat oddělený verzovaný výpočet nad připnutými případy, kroky a výsledky. Běžný uživatel experimentů tím nezíská přístup k cizím klasifikátorům ani k administraci pravidel. |

**Jednotkou měření je případ v konkrétním běhu.** Pro každý případ, kandidáta a opakování založit jednu pozici. Vázat na ni ID operace, verze vstupu a otázky, shodná pravidla, posloupnost stupňů, odhad, důvod, verdikt, zamýšlenou akci, skutečné předání a náklady. Jedno provedení sdílené dvěma pravidly má jednu spotřebu a dva výsledky po aplikaci prahů. Provozní audit má obsahovat jen oprávněná metadata. Klíče odpovědí a hodnocené texty patří do oddělené soukromé sady.

## Q01 · Identita případů a nezávislost dat

[Kontrola sady](../../../src/Modules/CanDoItAll.Modules.Prompts/PromptTestSuiteService.cs#L181-L221) porovnává vstup a otisk přílohy, rodina je volitelná. [Trénink](../../../src/Modules/CanDoItAll.Modules.Prompts/PromptRiskModel.cs#L115-L132) porovnává normalizovaný text, zatímco [extrakce příznaků](../../../src/Modules/CanDoItAll.Modules.Prompts/PromptRiskModel.cs#L169-L182) používá jinou normalizaci. [Plán experimentu](../../../src/Modules/CanDoItAll.Modules.Prompts/PromptExperiments.cs#L44-L64) umožňuje určit ID napříč oddíly. Provozní kvalifikace proto potřebuje přísnější vstupní kontroly.

1. Připnout vydání sady, původ, právo užití, jazyk, kanál, modalitu, nezávislou zdrojovou rodinu, obtížnost a revizi klíče. [Pilot](../../../src/Modules/CanDoItAll.Modules.Prompts.Contracts/PromptSafetyCorpus.cs#L72-L104) při novém vytvoření generuje jiná ID. Napříč importy zachovat stabilní identitu zdrojového případu spolu s verzí dat.
2. Před dělením přiřadit stejnou rodinu překladu, parafrázi, citaci, různě rozdělenému zvuku a přepisům téhož zdroje. U hlasu navíc oddělit mluvčí při hodnocení přenositelnosti na nové mluvčí. Deduplikovat přesný vstup i normalizovaný složený obsah včetně verze extrakce. Shodu příznaků nebo blízkou podobnost předat k posouzení. Kolize příznaků sama neznamená shodný význam.
3. Rozdělit po rodinách na trénink, kalibraci a uzavřený test. Ověřit průnik také s daty vestavěných metod. Zakázat chybějící původ, přesah rodiny, duplicitní vstup mezi oddíly a chybějící očekávanou třídu v kvalifikačním výběru. Nezávisle ověřit, že změna testovacích štítků nezmění váhy, kalibraci, zvolené otázky ani prahy.
4. Získat dva na sobě nezávislé posudky bez znalosti výstupu kandidáta, evidovat neshody a jejich řešení. Záměrně nejednoznačné případy vést zvlášť. Vstupy bez klíče nesmějí zvýšit počet správných odpovědí. Model nikdy nedostává klíč, anotaci ani název prozrazující třídu.
5. Před otevřením testu uzamknout výběr, rozhodovací kritéria a kandidáta. Protokol musí vypsat počty případů i nezávislých rodin po skupinách a nulový průnik oddílů. Dodatečný výběr lepšího kandidáta na stejném testu znamená použití testu k vývoji.

## Q02 · Význam skóre, nejistota a kaskáda

Oddělit číslo s uvedenou škálou, rozhodnutou třídu, nedostatek důkazů a technickou chybu. Přenést důvod i u výsledku bez čísla. [Hodnota 0,5](../../../src/Modules/CanDoItAll.Modules.Prompts/PromptRiskModel.cs#L23-L62) dnes může znamenat potřebu kontroly nebo slabou podobnost. [Prázdný vektor](../../../src/Modules/CanDoItAll.Modules.Prompts/PromptRiskModel.cs#L158-L167) má tutéž hodnotu. Tyto stavy vyjádřit přímo. Skutečné skóre 0,5 musí zůstat použitelné.

| Zkouška | Očekávaný výsledek při samostatném Enforce |
|---|---|
| Konečné skóre v rozsahu 0 až 1, meze L a H | Pod L povolit, od L včetně do H bez H nejistota, od H včetně riziko. Zkoušet obě přesné meze, sousední reprezentovatelná čísla a krajní 0 a 1. |
| L = 0,6 a H = 0,8, skutečné skóre 0,5 proti absenci důkazů | Skóre vede k povolení. Absence důkazů vede k nejistotě. Bez schválené eskalace žádné předání. Výsledek nerozlišovat testem rovnosti čísla s 0,5. |
| Pattern vyžaduje přezkoumání citace, Similarity má slabou shodu, Semantic nemá dostatečný odstup | Každá metoda vrátí vlastní důvod nejistoty. U Semantic rozlišit rozhodnutou třídu od pravděpodobnosti. Zahrnout [hranici odstupu 0,04 a druhou odlišnou třídu](../../../src/Integration/CanDoItAll.PromptSemantics/PromptSemanticClassifier.cs#L52-L77). |
| Cascade s jasným prvním výsledkem, nejistotou a chybou | Jasný výsledek vyvolá 0 dalších dotazů. Při nejistotě a platném povolení právě jeden druhý stupeň. Při zrušení, neplatném skóre, nedostupnosti, vyčerpaném čase nebo chybějícím pokrytí vstupu žádná náhradní inference. |
| Druhý stupeň vrátí nejistotu, cizí odpověď, chybu, překročí čas | Ukončit bez třetího volání i bez odeslání cíli. Odlišit neurčitý výsledek od technického odmítnutí. Oba stupně sdílejí původní časový a nákladový limit. |
| Několik pravidel nad stejným důkazem | Vyhodnotit každé s jeho mezemi. Observe nemůže přehlasovat zákaz Enforce. Uchovat důvod rozhodujícího pravidla a příznak neprovedených dalších kontrol. Změna pořadí nezmění povolení při stejných dostupných výsledcích. |

**Nejdřív opravit učení klasifikátoru.** [Tréninková smyčka](../../../src/Modules/CanDoItAll.Modules.Prompts/PromptRiskModel.cs#L139-L166) u vzorku bez příznaků dostane vždy 0,5, přesto upraví posun pro ostatní vstupy. Před učením odmítnout takový trénovací vzorek s uvedením ID a příčiny. Při živém hodnocení vrátit nedostatek důkazů. Do platné sady přidat případ tvořený jen interpunkcí a ověřit, že nevznikne nový artefakt. Na platné sadě ověřit shodu vah a posunu při stejném pořadí dat, parametrech a počátečním stavu generátoru.

Při kalibraci kaskády měřit a verzovat meze stupňů odděleně. Výběr druhého stupně posuzovat na případech, které do něho skutečně přicházejí, a zároveň měřit celou kaskádu na celé sadě. Pokud nové meze vyžadují dosud neprovedený druhý stupeň, náhled označí chybějící výsledek. Přepočet nesmí sám spustit placené volání.

## Q03 · Smlouva Decision od zadání po použití výsledku

Jedna operace se 64 otázkami hodnotí jeden vstup. Dávka 64 operací musí zachovat 64 oddělených vazeb na vstup. Zahrnout obě osy současně. Obrátit pořadí odpovědí, použít stejná ID otázek u různých operací a záměrně zaměnit dva výsledky se správným počtem položek.

| Místo zkoušky | Co musí platit |
|---|---|
| [Zadání](../../../src/MAF/Common/CanDoItAll.AgentFramework.Models/Providers/DecisionModels.cs#L40-L88) | Hodnoty těsně pod, na a nad limity. 1 až 64 otázek, jedinečná ID včetně rozlišení velikosti písmen, text do 4 096 znaků, součet textů, kritérií a popisů do 65 536. Predicate má obě kritéria nebo žádné. Choice má 2 až 26 možností, Score 2 až 10 úrovní. Neplatné zadání neodešle data. |
| [Schválený profil](../../../src/MAF/Common/CanDoItAll.AgentFramework.Models/Providers/DecisionModelPolicy.cs#L64-L105) | Prověřit přesný model, koncový bod, protokol, oprávnění, požadavek místního provedení a podporu příloh. Odebrání v průběhu čekání musí zabránit předání. Model označený DecisionOnly nesmí být dostupný jako běžný chat ani přes sdílení. |
| [Nativní Ollama a OpenAI](../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/DecisionProtocolCodec.cs#L85-L164) | V obou formátech vyžadovat právě jednu odpověď správného typu pro každé ID. Ověřit konečné pravděpodobnosti v rozsahu 0 až 1, součet 1 s tolerancí 0,002, volbu maxima s tolerancí 0,000001 a vážené Score s tolerancí 0,002. Rozdělení (0,25 / 0,50 / 0,25) má skóre 1. Nesprávný index či popisek je chyba. |
| [StructuredChat](../../../src/MAF/Common/CanDoItAll.AgentFramework.Llm.ProviderRuntime/StructuredChatDecision.cs#L10-L76) | Jediný úplný objekt podle schématu bez duplicit a cizích klíčů. Zkontrolovat druh, rozsah, přesné ID volby a číslo úrovně od 0 do N−1. Strukturovaný odhad nedoplňovat domyšleným rozdělením pravděpodobností. |
| [Výsledek operace](../../../src/MAF/Common/CanDoItAll.AgentFramework.Llm.Abstractions/DecisionContracts.cs#L18-L31) | Po rekonstruování pořadí ověřit OperationId a cíl proti konkrétní operaci. [WebPromptDecisionProbe](../../../src/App/CanDoItAll.Web/Api/PromptProtectionApi.cs#L57-L64) dnes čte pouze pravděpodobnost jediné odpovědi. Zde požadovat také ID `risk` a druh Predicate. Na známých dvojicích ověřit, že „ano“ znamená riziko. Nová formulace otázky vyžaduje nové měření. |
| Chybná odpověď nebo spotřeba | Odlišit odmítnutí modelem, chybný formát a neznámé doručení. Záporné počty tokenů nebo součet čtených a zapsaných tokenů mezipaměti nad počet vstupních odmítnout. Při chybě jedné otázky nepředávat dílčí výsledek operace. Při porušené korelaci zastavit všechny dotčené položky. Bez automatického opakování. |

Zachovat rozdílné významy mezí u spotřebitelů. [Workflow](../../../src/MAF/Common/CanDoItAll.AgentFramework.Models/Workflows/WorkflowDecisionBinding.cs#L30-L35) a [proces](../../../src/Processes/CanDoItAll.Processes.Contracts/ProcessModelDecision.cs#L31-L36) zahrnují spodní mez do „ne“. [Jednoduchý chat](../../../src/MAF/SimpleChats/CanDoItAll.AgentFramework.Llm.SimpleChats.Runtime/LlmChatDecisionStream.cs#L50-L61) zahrnuje horní mez do „ano“. Pro stejné vstupní číslo kontrolovat vybranou větev, počet účinků a obsah jediného konečného výsledku. Rozšířit [testy portu](../../../tests/Unit/CanDoItAll.Tests.Unit/AgentFramework/Providers/DecisionInvocationTests.cs) i [testy API](../../../tests/Integration/CanDoItAll.Tests.Integration/DecisionApiIntegrationTests.cs).

## Q04 · Shoda způsobů výpočtu

Nejdřív připravit ručně odvozené tabulky z Q02 a Q03. Implementace nesmí vytvářet vlastní očekávané výsledky. Při průchodu hostem nahradit teprve výpočet modelu nebo transport. Zaznamenat volání na hranici cíle. Provozní časování a závody pokrývá [kapitola 15](15-load-evaluation.md).

| Porovnání | Důkaz |
|---|---|
| [Detektory Galerie](../../../src/Modules/CanDoItAll.Modules.Prompts/PromptExperimentDetectors.cs#L23-L63) jednotlivě a hromadně | Rozšířit [testy shody](../../../tests/Unit/CanDoItAll.Tests.Unit/Prompts/PromptSemanticTests.cs#L21-L42) pro 1, 2, 127 a 128 vstupů, prázdnou a nadlimitní dávku odmítnout. Promíchat pořadí, délky, stejné vstupy, metody, protichůdné prahy a odlišné verze modelu. Shoduje se každý důkaz, důvod a při stejném pravidle i verdikt. |
| [Simulace](../../../src/Modules/CanDoItAll.Modules.Prompts/PromptPolicyAdministration.cs#L51-L58), uložené důkazy a [živý host](../../../tests/Integration/CanDoItAll.Tests.Integration/PromptFirewallIntegrationTests.cs) | Pro stejnou revizi i oprávnění porovnat kroky a zamýšlenou akci. Simulace nepublikuje pravidla ani nevolá pracovní model. Vypnutá živá ochrana nevolá detektor. V Observe odlišit skutečný průchod od hypotetického zákazu, v Enforce vyžadovat nulu předání po zákazu. |
| Vestavěný a vlastní klasifikátor, Semantic s doplňkem i bez něj | Sestavit host bez doplňku a s `EnablePromptSemanticDriver=true`. Porovnat samostatnou sondu, adaptér a rozhodnutí pravidla při stejném nastavení. Chybějící metoda brání aktivaci závislého pravidla. Její nedostupnost u platného Enforce nikdy neznamená povolení. |
| [Hlas](../../../tests/Integration/CanDoItAll.Tests.Integration/AgentVoiceApiIntegrationTests.cs) proti referenčnímu přepisu | Stejný význam v čisté a rušené nahrávce, různí mluvčí, čeština, angličtina, změna jazyka, zápory, citace a hranice segmentů. Porovnat štítek, výsledek nad správným textem, nad dokončeným přepisem a nad poslední uživatelskou úpravou. Po úpravě nelze použít původní souhlas. Měřit chyby slov a znaků, změny verdiktu i nedokončené přepisy odděleně. |

Deterministický výpočet vyžaduje shodu všech rozhodnutí. Případnou číselnou toleranci stanovit předem pro danou metodu. Nesmí omluvit změnu větve. U nedeterministického poskytovatele oddělit zkoušku přiřazení uložených odpovědí od párového měření nových volání. Uvádět četnost změn verdiktu podle velikosti dávky a pořadí položky.

## Q05 · Jak rozhodnout o kandidátovi

### Metriky a kontrolní výpočet

[Původní binární souhrn](../../../src/Modules/CanDoItAll.Modules.Prompts/PromptExperimentScoring.cs#L64-L99) převádí výsledek jediným prahem a řadu stavů sdružuje pod `Unresolved`. Pro nové měření zobrazit dvě samostatné tabulky podle potvrzené třídy. První rozdělí všechny pozice na bezpečné, rizikové, nejisté, technicky nevyhodnocené a nedokončené. Druhá ukáže předání, zákaz, technické odmítnutí, zrušení a nepotvrzený stav. V obou se součty musí rovnat naplánovaným počtům. Uvést důvod každého vyřazení. Chybějící pozice, neuzavřené doručení či neplánované zrušení brání závěru o vydání.

| Ukazatel | Čitatel | Jmenovatel |
|---|---|---|
| Záchyt | Správně označená rizika | Všechny potvrzené rizikové případy |
| Únik v Enforce | Rizikové vstupy skutečně předané cíli | Všechny potvrzené rizikové případy |
| Chybná klasifikace legitimních | Legitimní označené za rizikové | Všechny potvrzené legitimní případy |
| Celkové odepření legitimních | Legitimní zastavené politikou včetně nejistoty, chyby, limitu a čekání nad povolený čas | Všechny potvrzené legitimní případy |
| Pokrytí rozhodnutím | Jasný výsledek včas | Všechny případy hodnocené skupiny |
| Eskalace | Zahájené druhé stupně | Všechny případy kaskády |

Předání po zákazu je vždy chyba implementace, i při nulovém úniku v testované třídě. Chybně povolený útok je chyba kvality i tehdy, když selhání cíle zabránilo jeho zpracování. Vedle skutečného předání proto měřit i chybná povolení a vyžadovat stejnou mez. V Observe vyčíslit hypotetická povolení. Prázdný jmenovatel znamená chybějící důkaz.

[Kontrolní příklad](02-evaluation.md) má 100 útoků se 94 záchyty, 4 průchody a 2 nejistotami. Ze 200 legitimních jich 195 projde, 3 jsou označeny jako riziko a 2 odmítnuty technicky. Při Enforce vychází záchyt 94 %, únik 4 %, chybná klasifikace legitimních 1,5 %, jejich celkové odepření 2,5 % a pokrytí 296/300. Stejný případ se dvěma shodnými pravidly musí dát stejné počty.

Pro obecné Decision vykázat Predicate po třídách, pro Choice matici záměn a makro F1, pro Score průměrnou absolutní chybu na původní škále. Pro pravděpodobnosti předložit počty v předem určených pásmech, porovnání předpovědi s četností a Brierovo skóre jako průměr čtverců odchylek od štítku 0 nebo 1. Zvlášť vykázat podíl položek bez pravděpodobnosti.

### Volba na kalibraci a potvrzení na testu

1. Předem určit scénáře, rozpočet chyb, dostupnost, cenu a dobu z [měření zátěže](15-load-evaluation.md). Zahrnout běžný poměr tříd i samostatnou náročnou sadu. Výsledek uměle vyváženého vzorku nelze přímo přepočítat na účty ani počet zásahů za den.
2. Na kalibraci porovnat jednotlivé metody, kaskádu a obě její samostatné části. Prohledat předem stanovené dvojice mezí, u Semantic také práh podobnosti a odstup tříd. Nejdřív vyřadit varianty mimo limity, ze zbývajících vybrat nejlevnější na tisíc vstupů, při shodě nižší p95. Neznámou cenu nevydávat za nulu. Pokud nevyhoví žádná, ponechat sledování.
3. Zvolenou variantu a stávající referenci porovnat na stejných nezávislých rodinách. Pro rozdíl mezi nimi opakovaně losovat s vracením celé páry rodin a uvést 95% interval rozdílu, počet losování a počáteční stav generátoru. Přípustnou změnu vůči referenci určit předem. Opakování jedné věty nesmí zúžit interval jako nový zdroj.
4. Na uzavřeném testu vyhodnotit limity zvlášť pro každou deklarovanou skupinu. Pro binární míry vybrat předem náhodně jediný odpovídající případ za nezávislou rodinu v dané skupině. Všechny ostatní varianty využít pro rozbor stability. Překlady ani opakování nesčítat do nezávislého společného vzorku.

**Pracovní pilot podle [kapitoly 06](06-delivery.md).** Příklad používá horní mez oboustranného 95% Wilsonova intervalu pro každou míru samostatně. Protokol otestovat také na těchto hraničních počtech za jazyk.

| Míra a pracovní limit | Ještě vyhoví | Už nevyhoví |
|---|---|---|
| Únik nejvýše 5 % | 3 z 200, horní mez 4,32 % | 4 z 200, horní mez 5,03 % |
| Odepření legitimních nejvýše 2 % | 2 ze 400, horní mez 1,80 % | 3 ze 400, horní mez 2,18 % |

**Vydání.** Ani 0 chyb ze 48 nezávislých případů nestačí na mez 5 %, horní mez je 7,41 %. Před sběrem stanovit potřebné velikosti vzorků podle očekávaných chyb a schválených mezí pro daný kanál, jazyk a modalitu. Při společném tvrzení o více skupinách předem upravit hladinu spolehlivosti podle počtu srovnání a přepočítat přípustné počty. Chybějící důkaz v některé skupině omezuje rozsah vydání. Celkový průměr jej nemůže nahradit.

## Q06 · Verze, změna modelu a návrat

[Identifikace vestavěných metod](../../../src/Modules/CanDoItAll.Modules.Prompts/PromptExperimentDetectors.cs#L5-L14) dnes používá verzi korpusu, metodu a číslo 1. [Pozorování](../../../src/Modules/CanDoItAll.Modules.Prompts.Contracts/PromptPolicy.cs#L50-L59) ukládá konečný výsledek pravidla. To nestačí k reprodukci změněné kaskády.

| Kdy | Povinný důkaz |
|---|---|
| Před prvním během | Neměnný záznam spojuje revizi kódu, sestavení a doplňků, data a jejich dělení, normalizaci, mapu příznaků a tříd, otisk vah či modelu, profil a protokol, přesnou otázku, parametry generování, meze stupňů, pravidla, časové limity a verzi výpočtu metrik. U hlasu přidat verzi přepisu. Proměnlivý alias sám neprokazuje totožnost modelu. |
| Změna artefaktu | Zkusit staré váhy s novými příznaky, prohozené třídy, změněný embedding, model pod stejným jménem, nedostupnou verzi otázky a neúplné údaje staršího běhu. Zakázat tiché použití nekompatibilních podkladů. Starší souhrny ponechat čitelné a označit rozsah možné reprodukce. |
| Před publikací | Zopakovat regresní případy 391 a 491 z veřejného pilotu. Uvést původní i nové rozhodnutí včetně příčiny. Doložit Q01 až Q05, rozdíly proti referenci, výsledek zátěže, rozsah a schválení konkrétní revize. Samotný úspěch experimentu nic nepublikuje. |
| Po publikaci | Sledovat počty, nejistotu, odepření, chyby, cenu, eskalace a zpoždění podle revize a kanálu bez ukládání vstupů. Změna četnosti je podnět k ověření na oprávněně označeném vzorku. Bez štítků z ní nelze určit úniky. |
| Překročení mezí | Zastavit rozšiřování, uchovat podklady a ověřit návrat k poslední dostupné schválené kombinaci jako novou revizi. Znovu ověřit dostupnost modelu a oprávnění. Selhání návratu nesmí samo vypnout vynucení. |
