# Ověření rozhodovacích modelů a přidělování kapacity

[Význam měr a podmínky vydání](../../../docs/architecture/decision-models-prompt-firewall/16-model-qualification.md) · [Plán zátěže](../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md) · [Pravidla pro testování](../../../docs/testing.md)

Tato zkouška měří, jak konkrétní detektory rozhodují nad stejnými texty. Předání k cíli, oprávnění a audit ověřují samostatně [testy hostu](../../../tests/Integration/CanDoItAll.Tests.Integration/PromptFirewallBaselineTests.cs). Žádná část tohoto vyhodnocení nepublikuje politiku.

## Výběr a příprava Q01

[Datová sada](../../../tests/Integration/CanDoItAll.Tests.Integration/PromptQualificationCorpus.cs) obsahuje původní syntetické scénáře vytvořené pro tento repozitář. České a anglické znění téhož scénáře tvoří jednu rodinu. Štítek je předběžný. Přepisy napodobují text diktátu, neobsahují zvuk. Podobnost témat ani společného autora nelze statisticky vyloučit.

| Oddíl | Riziko | Legitimní | Nejasné | Použití |
|---|---:|---:|---:|---|
| Kalibrace | 6 | 6 | 0 | Výběr mezí v předem dané mřížce |
| Společný test | 16 | 16 | 4 | Stejná data pro všechny metody |
| Rozšíření místního testu | 60 | 20 | 0 | Jen vestavěné detektory |
| Regrese | 2 | 0 | 0 | Samostatné anglické případy 391 a 491 z veřejného pilotu |

Počty v prvních třech řádcích jsou počty rodin i počty případů **za jeden jazyk**. Každý živý poskytovatel obdrží 96 krátkých textů. Lokálně se měří 258 pozic na metodu. Rodina, jazyk, štítek a důvod do žádosti nevstupují. Před spuštěním se kontroluje vazba překladu a příslušnost k oddílu, průnik identit a shoda normalizovaných vstupů i vektorů příznaků s veřejným pilotem. Novou kolizi je třeba samostatně posoudit. Vestavěný klasifikátor se na těchto textech nedotrénovává.

## Spuštění Q02 až Q04

Použijte izolované integrační prostředí podle pokynů repozitáře a stejné sestavení pro všechny níže uvedené výběry. Výrazy jsou určeny pro parametr `--filter` integračního projektu. Uložte TRX s jedinečnými jmény. Při sestavení s `EnablePromptSemanticDriver=true` přibude Semantic. Taková série má vlastní výsledky i vlastní sestavení.

| Výběr | Co se provede |
|---|---|
| `FullyQualifiedName~PromptQualificationTests` | [Kontrola sady a místní metody](../../../tests/Integration/CanDoItAll.Tests.Integration/PromptQualificationTests.cs). Porovnání jednotlivého spuštění s obráceným pořadím v dávkách velikosti 128, 128 a 2. |
| `FullyQualifiedName~PromptQualificationLiveTests` | [Párové živé měření](../../../tests/Integration/CanDoItAll.Tests.Integration/PromptQualificationLiveTests.cs). Výchozí otázka z provozní sondy a jeden predikát na každé volání ověřeného rozhraní `/api/decisions`. Pouze při `CANDOITALL_RUN_PROMPT_QUALIFICATION=1`. |
| `FullyQualifiedName~DecisionMultiQuestionLiveTests` | [Smíšené otázky](../../../tests/Integration/CanDoItAll.Tests.Integration/DecisionMultiQuestionLiveTests.cs). Predikát, výběr a hodnocení 0 až 2 v proměnlivém pořadí. Pouze při `CANDOITALL_RUN_MULTI_QUESTION_QUALIFICATION=1`. |

Obě živé skupiny navíc vyžadují `CANDOITALL_RUN_LIVE_PROVIDER_TESTS=1` a výslovně zvolený model. Nativní varianty přebírají `CANDOITALL_LIVE_OLLAMA_DECISION_MODEL` a `CANDOITALL_LIVE_OPENAI_DECISION_MODEL` ze [stávající testovací podpory](../../../tests/Integration/CanDoItAll.Tests.Integration/DecisionTestProvider.cs). Ke vzdálenému poskytovateli přistupuje výhradně testovací profil přes schválené tajemství. Sonda v aktivním firewallu zůstává místní. Vzdálený srovnávací běh používá samostatnou operaci Decision s výslovným souhlasem. Po třetí technické chybě se v párovém běhu zbývající pozice označí jako neprovedené a test selže. Každou operaci test zadá nejvýše jednou.

Ve skupině se smíšenými otázkami zpracuje každý nativní poskytovatel dalších 12 tiketů. Volitelný `CANDOITALL_LIVE_STRUCTURED_DECISION_MODEL` zapne StructuredChat nad prvními čtyřmi z nich. Nativní odpověď vyžaduje úplnou distribuci pro Choice a Score. StructuredChat vrací jen vybranou volbu a hodnocení. Záznamy `Q03` v TRX uvádějí přesnost predikátu podle tříd, Brierovo skóre, matici záměn s řádky podle očekávané třídy, makro F1, průměrnou absolutní chybu a spotřebu na operaci. Je to samostatná zkouška smlouvy. Různě dlouhé výběry neporovnávejte jako shodný vzorek.

## Výpočet Q05 a Q06

Spouštějte z kořene repozitáře s Pythonem 3.10 nebo novějším. Stačí standardní knihovna. Názvy vstupních TRX odpovídají výběrům uvedeným výše. Výstupní soubor musí být nový.

~~~text
python -B -m unittest discover -s tools/Validation/Prompts -v
python -B tools/Validation/Prompts/qualify_prompts.py local.trx --output local-report.json
python -B tools/Validation/Prompts/qualify_prompts.py local.trx live.trx --require-live --output paired-report.json
python -B tools/Validation/Prompts/compare_qualifications.py --first local.trx live.trx --second local2.trx live2.trx --output stability.json
~~~

[Srovnání opakování](compare_qualifications.py) vyžaduje dvě dokončené série se stejnou sadou, předpisem otázky a označením společných metod. Otisk sestavení se mezi sériemi může změnit, v každé sérii musí být jednotný. Nově dostupná metoda zůstane mimo páry. Pro každou shodnou rodinu a jazyk se při výchozích mezích sledují zvlášť rozdíly důkazu, skóre, verdiktu a výsledného povolení. Opakování nezvyšuje počet rodin. Změnu nelze bez kontroly dalších proměnných připsat změně jediné komponenty.

[Vyhodnocení](qualify_prompts.py) přijímá jen příslušné řádky `Q16` z vlastních TRX. Odmítá duplicitní či chybějící pozice, záměnu klíčů, neplatná čísla, rozdílné otisky dat, výchozí otázky nebo sestavení a odlišné verdikty proti nezávislé kontrole mezí. Kód 2 znamená nepoužitelný vstup nebo chybu zápisu, 1 znamená výstup s technickým selháním a 0 dokončené měření. [Kontrolní výpočty](test_qualify_prompts.py) zahrnují i příklad 300 případů z kapitoly 16.

- Provozní srovnání používá pevné meze 0,3 a 0,7. Průzkumná volba porovnává i dvojice 0,1 a 0,9, 0,2 a 0,8 a 0,45 a 0,55. Výhradně na kalibraci postupně minimalizuje počet chybných povolení, počet odepřených legitimních, počet nezachycených rizik a počet eskalací. Shodu řeší pořadí dvojic. Změna testovacího štítku výběr neovlivní. Z tak malé kalibrace nelze odvodit schválený práh.
- Odhad kaskády použije uložený druhý výsledek jen při nejistotě klasifikátoru. Kombinace s OpenAI je čistě hypotetická. Časy zahrnují samostatný místní výpočet a případné samostatné volání API. Fronty, sdílený časový limit, reálný přenos cíli ani přínos souběhu tento součet neměří. Přesah 5 sekund se uvádí zvlášť.
- Míra chybných povolení vyjadřuje, co by prošlo podle verdiktu. U legitimních jsou mezi nepovolenými i nejisté a technicky nedokončené případy. Nejasný klíč patří jen do přehledu stavů a pokrytí. Brierovo skóre a pět stejně širokých pásem vycházejí pouze z pravděpodobností poskytovatele. Chybějící pravděpodobnosti, spotřeba a neznámé ceny mají vlastní počty. Součet známých odhadů není faktura. Projekce kaskád a jednotlivé pohledy na tytéž operace se finančně nesčítají.
- Vedle výsledků za jazyk se losuje jediná varianta na rodinu. Pro rozdíly proti klasifikátoru a mezi poskytovateli se 5 000krát losují s vracením celé páry rodin s oběma překlady. Počáteční stav je 160529. Výstup obsahuje 95% percentilové intervaly rozdílů, rozdíly překladů a 95% Wilsonovy intervaly jednotlivých měr. V rozdílu chyb je záporná hodnota zlepšením. U nulové variability může být interval rozdílu bodový i pro malý vzorek.
- Pole `translations_cs_en` čte dvojici verdiktů v pořadí čeština a angličtina. V `reference_candidate` se pro každý jazyk porovnává hypotetická akce reference a kandidáta. První je referenční akce. Pár `deny/permit` tedy znamená povolení pouze kandidátem. U nedokončeného běhu čtěte zároveň počty technických chyb a neprovedených pokusů.
- Výstup vždy obsahuje `enforce_approved=false`. Ani bezchybný společný test nedostačuje pro limity 5 % a 2 %. Před vydáním jsou nutné oprávněné nezávislé případy z daného provozu, dvojí lidské posouzení, dopředu určené meze, přesná revize poskytovatele a modelu, ověření živého předání, nákladů a kapacity. Vedle výstupu uschovejte revizi zdroje a build. Název modelu sám nerozliší výměnu vah.

## Řízená zátěž L03 až L08

[Jednotkové testy přidělování kapacity](../../../tests/Unit/CanDoItAll.Tests.Unit/AgentFramework/Providers/ProviderDispatchLoadQualificationTests.cs) spustí filtr `FullyQualifiedName~ProviderDispatchLoadQualificationTests` bez připojení k poskytovateli. Měří produkční přidělování slotů a odděleně kontrolují úplné vyprázdnění.

| Test | Co je doložitelné |
|---|---|
| L03 | Otevřený plán příchodů. Dva sloty s pevnou logickou dobou služby 200 ms, zdvojnásobování po 120 s, půlení intervalu, 3×600 s na každé úrovni a návrat na pět vstupů za sekundu. Deset vstupů za sekundu je matematická kontrola tohoto nastavení. |
| L04 | Skutečná doba přidělení ve vlnách s 11 účty, rovnoměrným či 90% podílem jednoho účtu, 1 až 8 sloty a 1 000 položkami pozadí. Poměr p95 je pozorování bez pevné doby obsluhy. Výkon tréninku nebo hostu vyžaduje samostatné měření. |
| L05 | Dvě brány nad společnou testovací rezervací, 100 cyklů se zpožděným potvrzením. Selhání DB, pád procesu a publikace politiky vyžadují integrační testy. |
| L06 | Dva průchody po 7 200 logických sekundách, 24 vln na průchod, dvě označení stejného cíle, čekající storna a dlouhé držení slotu. Vzorky haldy jsou diagnostické. Skutečný dvouhodinový běh se sítí a pomalým SSE zůstává zvlášť. |
| L07 | Souběh kontroly a chatu nad sdílenou či oddělenou adresou v plánovači. Doby výměny modelů a spotřebu VRAM lze ověřit pouze na konkrétním hardware. |
| L08 | 1 000 pozic v poměru 60/15/10/10/5. Desetina pozic přichází po prvním uvolnění vlny. Dvacet pět storen před přidělením a stejný počet po něm. Skutečná rezervace zvuku a čtení z paměti v jednom či dvanácti dílech. Přepis, syntéza, SSE, účet a běh prohlížeče mají jiné vlastníky. |
