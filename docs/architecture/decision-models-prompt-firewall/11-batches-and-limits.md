# 11. Dávky, ceny a Semantic

[Ověření metod](10-decisions-validation.md) · [API experimentů](../../../src/Modules/CanDoItAll.Modules.Prompts/README.md) · [Ceny a podmínky přenosu](../../../src/MAF/Common/CanDoItAll.AgentFramework.Llm.ProviderRuntime/remote-batches.md)

## První zkouška bez externí služby

Otevřete **Prompt gallery → Test suites**. Vytvořte vlastní kopii pilotní sady CZ/EN, uložte ji a vydejte verzi. V **Model experiments** vyberte oddíl Test. V pilotní sadě je to 120 případů. Při porovnání dvou metod s jedním opakováním vznikne 240 pozic. Před odesláním zkontrolujte rozložení tříd, vybrané kandidáty a počet opakování.

Zvolte **Local batch**, dvě metody, například Similarity a Semantic, a limit 0 USD. Nejprve připravte plán a zkontrolujte maximální cenu. Celé porovnání se vejde do dvou kroků po 128 a 112 pozicích. V přehledu porovnejte chybná povolení, poplachy na bezpečných zadáních, nerozhodnuté vstupy i počet dvojic, nad kterými se počítá rozdíl skóre. Projděte jednotlivé regrese. Stejné příklady v různých opakováních nepředstavují nové nezávislé důkazy.

| Režim | Rozsah jednoho kroku | Zpracování |
|---|---|---|
| Managed | Nejvýše 16 pozic | 1–4 souběžná jednotlivá volání. Použitelné také pro rozhodovací modely a kompatibilní přílohy. |
| Local batch | Nejvýše 128 pozic | Místní detektory zpracují shodný text pro jednu metodu jen jednou. Similarity využívá společný index. Jednotlivé pozice si zachovají vlastní ID a práh. |
| OpenAI Batch | Celý běh, nejvýše 128 pozic | Jeden podporovaný přímý textový model přes Responses nebo Chat Completions, bez příloh. Samostatný přenos souboru, asynchronní úloha a následné převzetí výsledků. |

Místní sémantický ovladač zpracovává různé texty jednotlivě. Doba pozice v dávce zahrnuje čekání na celou skupinu. Nativní Decisions, obrázky ani místní generativní modely nemají v tomto adaptéru zvýhodněnou dávkovou trasu. Při selhání se režim automaticky nemění.

## Limit a skutečná spotřeba

Limit platí pro inference zvolených kandidátů v jednom běhu. Ostatní běhy, samostatná placená rozhodnutí firewallu, daně, kurz a místní hardware jsou mimo něj. K omezení celého účtu použijte také správu nákladů poskytovatele. Samotná příprava plánu nevolá modely.

- Prázdná částka ponechá jednotlivá volání bez finančního stropu. Nula povolí jen doložitelně bezplatnou práci. Vzdálená dávka vyžaduje částku vždy.
- U placené textové trasy engine použije verzi sazebníku, plné vstupní okno daného modelu bez slevy za cache a zvolené maximum 16–4 096 výstupních tokenů na odpověď. Rezervace proto bývá podstatně vyšší než cena krátkého zadání. Neznámá sazba nebo překročení limitu zastaví přípravu před přenosem.
- Každá pozice má vlastní maximum. Součet zahrnuje všechny kandidáty a opakování. Před novým odesláním se znovu kontroluje konfigurace a cena. Při změně připravte nový plán. Rezervace se nestrhává na účtu poskytovatele.
- **Confirmed** sčítá částky vypočtené z dostupného použití. **Reserved** zahrnuje čekající práci a částky s neznámým vyúčtováním. Ty zůstávají rezervované i po ztrátě odpovědi. **Available** je rozdíl do limitu. Při změně cen u poskytovatele je třeba aktualizovat sazebník před dalším využitím. Konečnou cenu doloží vyúčtování poskytovatele.

## Obnova po výpadku

Provozovatel musí zvolit schválený přímý profil a ověřit, že je možné přenést zadaná data. Vzdálený soubor obsahuje texty a případnou instrukci. Klíče správných odpovědí a anotace se nepřenášejí. Vlastník a oprávnění se ověřují znovu při každém přístupu. Změna profilu či přístupového klíče může zablokovat převzetí existující úlohy. Před plánovanou rotací nejprve dokončete rozpracované úlohy.

| Uložený stav | Postup |
|---|---|
| Připraveno, bez přenosu | Potvrďte počet pozic a cenu, nebo běh zrušte. Jediná pozice může být převzata jen jednou. |
| Uploaded | Vstup je uložen. Pro pokračování je nutné nové potvrzení celého rozsahu a kontrola pravidel. Zrušení odstraní vstup bez vytvoření úlohy. |
| Submitted, Running, Cancelling | Znovu otevřete běh a vyžádejte aktualizaci. Zavření stránky vzdálenou úlohu nezruší. Po zrušení vyčkejte na konečný stav. Část práce už mohla být vyúčtována. |
| Uncertain | Další odeslání je zablokované. Ověřte stav podle ID běhu u provozovatele. Vytvoření nového běhu bez této kontroly může způsobit další platbu. |
| Dokončeno s neúplným úklidem | Aktualizace zopakuje jen odstranění souborů. Výsledky se ukládají před úklidem a párují se podle ID operace bez ohledu na pořadí řádků. |

Aktualizaci spouští uživatel nebo klient API. Pravidelný serverový sběr na pozadí neběží. Zkontrolujte výsledek dříve, než poskytovatel odstraní soubory. Úloha má 24hodinové okno a soubory jsou nastaveny na 48 hodin od svého vytvoření. Uložené výsledky, interní identifikátory, vazby na účet a zálohy vyžadují stejnou ochranu jako původní data.

## Semantic ve firewallu

[Postup sestavení](../../../src/Integration/CanDoItAll.PromptSemantics/README.md) používá volbu `EnablePromptSemanticDriver=true`. Výchozí sestavení ji vynechává. Všechny uzly, které obsluhují stejná pravidla, mají používat shodné sestavení. Přítomnost ovladače nemění stav pravidel.

V **Prompt firewall** vyberte Semantic pro jeden konkrétní kanál. Nejdříve simulujte návrh na bezpečných i rizikových příkladech. Začněte sledováním. Vynucení zapněte po revizi chybných povolení a nejistých výsledků. Chybějící ovladač zamezí aktivaci. Pokud ho odeberete později, už vynucované pravidlo při shodě vstup odmítne. Správce může pravidlo dál vypnout novou auditovanou revizí.

Klasifikátor se sdílí mezi experimenty a firewallem. Učí se z tréninkové části, volí hranici na kalibraci a u blízkých tříd vrátí nejistotu. Výsledek nemá kalibrovanou pravděpodobnost. V binární matici patří neurčitá odpověď mezi nerozhodnuté. Při běžném známkování textu bez odpovídajícího klíče může získat nulové skóre.

## Nasazení a ověření

Po [kontrole výchozího schématu a záloze](../../operations/postgresql-beta-baseline.md) přidá migrace `20261221181002_AddPromptExperimentBatchAccounting` dva volitelné údaje. Starší plány zůstávají v režimu Managed bez nově uloženého maxima. Před případným návratem na starší sestavení uzavřete vzdálené úlohy a zálohujte výsledky. Odstraněním sloupců by se ztratily rozpracované vazby a cenové stropy.

### Rozsah místního ověření

Ve variantě s ovladačem prošlo 256 různých testů bez přeskočení. Celé sady zůstávají v CI.

| Skupina | Počet | Ověřené vlastnosti |
|---|---:|---|
| Unit | 175 | Rezervace, opakování, souběh, neznámé přijetí, párování výsledků, ceny, obě varianty HTTP, lokální detekce a regrese rozhodovacího API. |
| Components | 16 | Režimy v průvodci, limity, obnovení běhu, dostupné akce a oprávnění. |
| Integration | 61 | Izolovaný PostgreSQL, migrace, API, OpenAPI, vlastnictví, blokace před odesláním, obnovení z uloženého stavu, odmítnutí, zrušení a opakování úklidu. |
| Playwright | 3 | 144 místních predikcí při limitu 0 USD, rozhodnutí proti místní testovací službě a simulace pravidel. |
| Memory | 1 | Kontrola CP001 pro izolaci základního hostu. |

Výchozí sestavení modulu bylo ověřeno i bez volitelného adaptéru. EF nehlásil žádnou další změnu modelu. Při kontrole přenositelnosti přibylo osm záznamů v metadatech migrace. Řádky jsou shodné s předchozí migrací. Konečné vynucení pravidel proběhlo bez přepisu seznamu výjimek.

Sonda na 120 testovacích vstupech bez kalibrace nerozhodla žádný. Po kalibraci bylo 52 odpovědí ano, 50 ne a 18 nejistých. Započítány jsou i záměrně nejednoznačné příklady. Rozložení odpovědí samo o sobě neurčuje přesnost. Před aktivací vynucení vyhodnoťte samostatný vzorek cílového provozu.

Přenos k poskytovateli ověřily řízené HTTP odpovědi a integrační náhrada vzdáleného portu. Test neodeslal placenou dávku na živý účet. Časy a cenu živého poskytovatele, dlouhodobou souběžnou zátěž, chování po přesunu mezi stroji a nezávislou lidskou revizi štítků zbývá ověřit podle [kvalifikačního plánu](06-delivery.md).
