# 2. Jak zjistit dostupnost a navrhnout náhradu

[Zpět k návrhu](README.md) · [Vlastníci hodnot](01-inventar.md) · [Průvodce](03-pruvodce.md)

## Co se blíží u OpenAI

Stav dokumentace ověřen 24. 12. 2026. Tabulka pomáhá určit pořadí práce a testovací scénáře. Produkční pravidla se musí obnovovat. Rozhoduje přesné ID v daném rozhraní. Oznámení pro ChatGPT samo neurčuje termín vypnutí modelu ve standardním API. Zdrojem termínů a doporučených cílů je [přehled ukončování OpenAI API](https://developers.openai.com/api/docs/deprecations).

| Oblast a příklady přesných ID | Termín | Doporučení pro CanDoItAll |
|---|---|---|
| `gpt-image-1`, `gpt-image-1-mini`, `gpt-image-1.5` | 23. 10. 2026 pro první, 1. 12. 2026 pro další dva | Na standardním API již po termínu. Prověřit i obrazovou volbu agenta a uzlů, nejen výchozí profil. |
| `gpt-4o-mini-tts` včetně uvedených snapshotů, `tts-1`, `tts-1-hd` | 6. 1. 2027 | [Syntéza](https://developers.openai.com/api/docs/guides/text-to-speech) u doporučené náhrady vyžaduje Realtime. Pro firemní HTTP službu platí podmínky jejího provozovatele. Žádný z těchto tří modelů neřeší problém jako dlouhodobá záloha. |
| `gpt-4o`, `gpt-4o-mini`, `gpt-4.1`, `gpt-4.1-mini` | 14. 1. 2027 | U chatu vyhodnotit doporučený `gpt-6-luna` pro skutečný transport, nástroje, vstupy a nastavení. Doporučení pro chat nepřenášet na hlas. |
| `gpt-4o-mini-transcribe-2025-03-20` a vybrané audio či realtime modely | 20. 1. 2027 | Starý snapshot má jiný termín než alias. Prověřit také konec doporučené meziverze. |
| `gpt-image-2` | 10. 2. 2027 | Posoudit [Sunburst](https://developers.openai.com/api/docs/models/gpt-image-2.6-sunburst) a [Flare](https://developers.openai.com/api/docs/models/gpt-image-2.6-flare). Ověřit zvlášť tvorbu a editaci, parametry a cenu. |
| `whisper-1`, `gpt-4o-transcribe`, `gpt-4o-mini-transcribe`, `gpt-4o-mini-transcribe-2025-12-15`, `gpt-4o-transcribe-diarize` | 26. 2. 2027 | Pro [nahraný soubor](https://developers.openai.com/api/docs/guides/speech-to-text) prověřit `gpt-transcribe`, který už je předvolbou nového STT. Živý přepis, rozlišení řečníků a časové značky posoudit samostatně. |

V uživatelské instalaci nejdřív zjistit přesnou hodnotu v polích pro přepis a syntézu i stav obou přepínačů. Označení „4o“ nestačí pro stanovení termínu. Tabulka nepředpokládá existenci těchto hodnot na konkrétním počítači.

## Čtyři nezávislé otázky

| Otázka | Stavy, které má systém rozlišit | Příklad |
|---|---|---|
| Co uvádí dodavatel? | Bez oznámeného konce, ohlášený konec s datem, ukončeno, neznámo, rozporné zdroje | V katalogu je ještě model s blízkým datem ukončení. |
| Co vidí tato instalace? | Nalezen, nevrácen úplným seznamem, identifikátor odmítnut, chybí přístup, zakázaný profil, výpadek, neúplné nebo staré údaje | Jeden OpenAI projekt model vidí, jiný nikoli. |
| Umíme provést tuto operaci? | Podporována, vyžaduje změny parametrů, jiný ovladač nebo transport, nekompatibilní, neověřeno | Realtime model je dostupný, ale nelze ho použít v dnešním HTTP požadavku na řeč. |
| Smí se takto použít? | Oprávněný cíl, nové schválení, omezení publikace či lokality, chybějící kvalifikace, zakázáno | Dostupný cloudový model nemůže nahradit lokální detektor. |

Výsledek udržet po jednotlivých osách. Například „Ukončení 6. 1. · dostupnost dnes neověřena“ dává větší smysl než jediná červená kontrolka. Odlišit rozsah dopadu na zapnutou funkci, vypnutou předvolbu, budoucí šablonu a historický záznam.

**Návrh priority.** Nefunkční aktivní vazby první, pak aktivní vazby před ukončením seřazené podle data, neověřené vazby, vypnuté volby a nakonec doporučení. Jako počáteční nastavení upozornit 30 dní předem a znovu 7 dní předem, okamžitě při kratší lhůtě. Pokud zdroj udává pouze den, nevymýšlet hodinu ani časové pásmo vypnutí. V den změny přezkoumat aktuální stav. Samotné zastaralé lokální doporučení nesmí odstavit funkční aplikaci.

## Které službě náleží pravidlo

Základem je dvojice **kdo provozuje službu** a **jaké rozhraní používáme**. Například když interní server vystaví `gpt-4o-mini-tts`, stejné jméno a stejná HTTP cesta jako u OpenAI mu nepřidělují cloudový termín ukončení. U nové hlasové konfigurace odkazovat na [konkrétní hlasovou trasu](05-hlas.md). Změna základní adresy, verze pověření, autority, operace či protokolu ruší dosavadní pozorování.

| Příjemce | Platný podklad | Výsledek při stejném jménu modelu |
|---|---|---|
| Standardní OpenAI | Ověřený profil a cílová služba, pravidla pro přesné ID a operaci | Zobrazit ohlášené ukončení, dostupnost a konkrétní požadavky přechodu. |
| Firemní API kompatibilní s OpenAI | Firemní inventář, schválené mapování a pravidla správce | Bez doložené vazby na cloud ponechat cloudová data, ceny i náhrady mimo doporučení. |
| Firemní brána s měnícím se upstreamem | Verze trasy a výslovná informace provozovatele o navazujícím nasazení | Při změně prověřit dopad i při nezměněném aliasu. Nejasný původ označit pro správce a nedotazovat se napřímo mimo bránu. |
| Sdílený import | Závazná publikace a oprávnění příjemce | Nenabízet hlas přes nepodporovaný sdílený token. |

## Zdroje a pravidla jejich použití

### OpenAI

1. Načítat původní výsledek [seznamu modelů](https://developers.openai.com/api/reference/resources/models/methods/list/) před filtrem návrhů, pro tentýž profil, projekt a pověření. Zachovat přesné ID. Zpracovat `has_more`, `last_id` a `after`. Při vadném nebo opakovaném kurzoru, změně oprávnění nebo nedokončeném stránkování označit neúplnost. Z takového výsledku nelze vyvozovat zmizení modelů.
2. Rozlišit `shutdown_date` s datem, výslovné `null` bez oznámeného termínu a chybějící atribut. Pokud zásadní údaj schází, použít [detail modelu](https://developers.openai.com/api/reference/resources/models/methods/retrieve/) a doložené pravidlo z dokumentace. Zachovat původ důkazu. Datum vytvoření ani číselné pořadí jména neurčuje náhradu.
3. Pro dražší kontrolu jednotlivých ID seskupit shodné dotazy. Chybějící ID dohledat zejména tehdy, je-li skutečně použité. [OpenAI upozorňuje](https://developers.openai.com/api/docs/deprecations), že samotné `model_not_found` nepotvrzuje ukončení. Bez potvrzení jde o problém dostupnosti pro konkrétní profil. Respektovat i případný zvláštní přístup.
4. Konkrétní snapshot vyhodnocovat odděleně od aliasu. U dodatečně trénovaného modelu posoudit doložené ID základu, zohlednit školení a oprávnění a nenavrhnout prostou výměnu za obecný model. Jména nasazení Azure, kompatibilní proxy a soukromá ID nejsou automaticky cíle veřejného katalogu.

### Ollama, ComfyUI a sdílené zdroje

- [Ollama tags](https://docs.ollama.com/api/tags) dodá modely konkrétního serveru včetně digestu. [Show](https://docs.ollama.com/api-reference/show-model-details) doplní schopnosti. Kontrolovat kombinaci serveru, jména a tagu. U nejednoznačného jména vyžadovat potvrzení, jak ho server rozlišuje. Změna digestu pod stejným tagem vyvolá nové posouzení schopností a kvalifikace. Rozlišit nedostupný server, chybějící model a model bez požadované schopnosti. Kontrola nikdy nespouští pull, create ani mazání.
- U ComfyUI a vlastních konektorů záleží na jejich inventáři a kompatibilitě s konkrétním postupem. Chybí-li bezpečné čtení, uvést „Nelze ověřit u tohoto konektoru“. Neaplikovat pravidla OpenAI podle podobného názvu souboru.
- U [sdíleného providera](../../shared-providers.md) je hranicí konkrétní publikace, její verze, směrovací ID, omezení a stav poslední synchronizace. Nedotazovat se přímo na cizí upstream. Odvolaná publikace vyžaduje správce zdroje nebo řízenou volbu jiné trasy v příslušném editoru.

### Vydávání pravidel bez přepisování aplikace

- Živá metadata slouží k detekci a datům. Samostatný verzovaný datový katalog popisuje doložené náhrady, jejich zdroje, omezení operace a minimální podporu ovladače. Seznam ID nikdy nedoplňovat ručně do každého editoru. Stávající logiku výběru parametrů a cen ponechat u jejího vlastníka.
- Pravidlo má identitu, revizi, autoritu a rozsah poskytovatele, přesná zdrojová ID, operaci a transport, datum oznámení a ukončení, více možných cílů, nutné úpravy, odkaz na podklad, datum ověření a dobu platnosti. Umí sdělit i „bez kompatibilní náhrady“. Povolit pouze typované změny, žádné skripty, přesměrování požadavků nebo vzdálené příkazy z katalogu.
- První zdroj přibalit k vydání. Mezi vydáními umožnit výslovně povolenou aktualizaci nebo offline import stejného podepsaného balíčku s kontrolou původu, schématu, monotónní revize, úplnosti a platnosti. Odmítnout konflikt, cyklus náhrad, neznámý typ změny nebo porušený balíček. Poslední přijatou verzi zobrazit s jejím stářím. Prošlá pravidla nedávají podklad k automatické změně. Opravu chyby vydat jako novou revizi.
- Žádné posílání seznamu instalovaných modelů, názvů objektů nebo přístupových údajů autorovi katalogu. Správce může kandidáty omezit, stanovit lokální alias nebo náhradu zamítnout. Nemůže lokálním pravidlem obejít omezení poskytovatele, aplikace nebo povoleného přenosu dat.
- Při rozporu API, oznámení a nedávného skutečného volání uchovat všechna pozorování s daty a rozsahem. Rozlišit běžící službu před termínem od skutečného rozporu. Při nejasnosti žádný hromadný zápis, nabídnout nové ověření. Nepožadovat automatické čtení HTML stránek z každé instalace.

## Jak určit vhodnost náhrady

Nejdříve vyřadit nepovolené cíle, teprve potom řadit použitelné možnosti. Vyhodnotit také datum ukončení cíle, schopnost obsloužit všechny dědící volající a případné konflikty mezi nimi. V jednom návrhu může být nutné rozdělit nejprve dvě odlišná použití.

| Operace | Kontrolované podmínky navíc k právům a dostupnosti |
|---|---|
| Chat, agent, workflow | Transport, nástroje a jejich kombinace s reasoningem, structured output a schéma, streaming, historie a návaznost odpovědí, kontext, maximální výstup, dávky, obrázky, cena a limity. Vycházet z [vyjednávání parametrů](../provider-model-parameter-negotiation.md). |
| Rozhodnutí | Nativní protokol či řízený structured chat podle konkrétního volajícího, možnost vložit obrázek, endpoint, lokální omezení, schéma odpovědi, prahy, otázka a kvalifikace. Žádná automatická změna významu rozhodnutí. |
| Obrázky | Analýza, generování a editace zvlášť. Typ a počet vstupů, maska, rozměry, kvalita, počet variant, průhlednost, výstup a rozpočet. Nezahazovat nepodporovanou hodnotu bez souhlasu. |
| Přepis | Nahraný soubor proti živému toku, formát, jazyk, pole `language` nebo `languages[]`, prompt, formát odpovědi, požadavek na řečníky a časové značky. |
| Syntéza | Transport, podporovaný hlas včetně nastavení agenta, instrukce, způsob čtení, formát zvuku a jeho dekódování, délka, zásady uchování, cena a oprávnění předat text. |

Seřadit kandidáty přednostně v témže schváleném profilu s nejmenší nutnou změnou chování. Ověřená podpora má přednost před odhadem z názvu. Stejný tarif, výkon a kvalitu nelze předpokládat. Uvést rozdíl parametrů a ceny s datem a jednotkou. Neznámá cena zůstane neznámá. Chybějící povinný cenový řádek vyřešit před zápisem vazby.

**Samostatná podmínka pro hlas.** [Realtime API](https://developers.openai.com/api/docs/guides/realtime-conversations) pracuje se session a událostmi. Před nabídkou jeho modelu doložit, že server umí ukončit izolovanou syntézu, bezpečně složit nebo převést audio pro dnešní přehrávač, zrušit požadavek a správně účtovat neúplné pokusy. Nevytvářet kvůli předčítání plnohodnotný hlasový chat. Zakázat nástroje, nepředávat historii a nepouštět instrukce z čteného textu. Výstup nemusí být doslovný. Ověřit jména, čísla, negace, obsah s instrukcemi a změnu jazyka. Kde je přesnost smluvní podmínkou, neověřenou možnost nepovolit jako rovnocennou náhradu.

## Výpadky a cena kontroly

- Bez přístupových údajů nebo při odmítnutí autorizace doporučit kontrolu vazby na pověření a projektu. Při vyčerpání kvóty, omezení četnosti, timeoutu, chybě serveru nebo síťové politiky neoznačovat model za vyřazený. Vadný seznam je chyba čtení. U platného prázdného seznamu uvést „žádný model viditelný“, zachovat uložené hodnoty.
- Výsledek sdílet jen uvnitř ekvivalentního bezpečnostního kontextu. Klíč zahrne aktivaci dat, profil a jeho revizi, endpoint, verzi vazby na pověření včetně rotace, pohled na publikaci a oprávnění. Bez bezpečné verze pověření omezit sdílení na právě běžící kontrolu. Žádná tajemství v klíči ani protokolu.
- Každý profil načíst po stránkách jednou za kontrolu. Detail podle unikátních potřebných ID, omezená souběžnost, velikost odpovědí, časový rozpočet a storno. Opakování jen u bezpečných dočasně selhaných čtení. Při ručním obnovení nebo změně oprávnění staré výsledky nepoužít k zápisu.
- Nepoužívat health check provádějící inferenci jako čtení seznamu. Funkční zkouška je samostatná placená možnost s konkrétním souhlasem, oprávněním spouštět a syntetickým vstupem. Při nejasném výsledku nejprve ověřit historii a uložené výsledky. Úspěch jedné zkoušky není schválením pro jiné operace.
