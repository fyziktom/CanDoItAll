# SB10 · Galerie, souběh a obnova vzdálené dávky

Východiskem je [zadání SB10](../../subbundles/10-experiments/README.md). Jedna pozice má trvalé `OperationId` bez ohledu na pořadí dokončení. Výběr řádků, potvrzení ceny, rezervace a stav výsledku zůstávají v modulu Prompts. Web vyhodnocuje oprávnění aktuálního volajícího a připravuje přenos. Poskytovatel potvrzuje přijetí nebo vrací chybu. Počet volání testovacího adaptéru vyjadřuje účinek na této hranici.

## Co probíhá souběžně

| Režim | Rozhodnutí a hranice |
| --- | --- |
| [Managed](../../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptExperiments.cs) | Potvrdit lze nejvýše 16 pozic na jeden krok. Při souběhu 1 až 4 se uvolněná pozice ihned doplní dalším řádkem. Každý pracovník si z továrny otevře vlastní databázový kontext. Před účinkem ověří vlastníka a nárokuje konkrétní verzi řádku. Prohra souběžného zápisu zabrání odeslání. Průběžné doplňování samo nedokládá sloučení požadavků do jediného fyzického přenosu. |
| [LocalBatch](../../../../../src/App/CanDoItAll.Web/Api/WebPromptBatchInvoker.cs) | Nejvýše čtyři čekající kontroly v jednom kroku. Další výpočet může dostat aktuálně hotové povolené řádky. Odmítnutí jednoho ponechá zbývající pozice způsobilé. Ukončení výběru ruší a dočká rozpracované kontroly. [Uložení výsledků](../../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptBatchExecution.cs) páruje řádky podle identifikátoru a odmítá neúplnou nebo cizí množinu. Souhrnný zápis čeká na dokončení celé vybrané skupiny. |
| [OpenAiBatch](../../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptRemoteExecution.cs) | Export je nedělitelný. Odeslání dat vyžaduje povolení celé potvrzené množiny. Přímé pokračování využije autorizace z přípravy pro upload i vytvoření úlohy. Změna politiky před vytvořením úlohy zastaví další práci. Existuje-li známý soubor, lze ho odstranit bez vytvoření úlohy. Obnova známého uploadu znovu ověřuje vlastníka, zdroje, cenu, cíl i vstupy. |

[Příprava vstupu](../../../../../src/App/CanDoItAll.Web/Api/WebPromptExperimentInvoker.cs) předává instrukci a skutečný text včetně dekódované textové přílohy. U obrazové přílohy uvádí její přítomnost. Z toho nelze vyvodit kontrolu obsahu obrazu. Všechny tři režimy používají kanál Experiment, identitu pozice, příznak práce na pozadí a kontrolu vlastníka. Při vypnuté politice odpadá vytvoření vstupu pro detektor. Před přenosem zůstává v platnosti podmínka aktuální revize.

## Trvalé přechody

- Existující `RemoteJson` nově rozlišuje přípravu před uploadem a požadavek na storno. Staré záznamy bez obou příznaků mají konzervativní výchozí význam. Změna nemá samostatnou migraci sloupců. Při střetu verzí lze přijmout jen souběžné doplnění příznaku storna k témuž rozpracovanému přenosu.
- Zápis záměru předchází uploadu i vytvoření úlohy. Bez známého výsledku se žádný z těchto požadavků po obnově automaticky neopakuje. Po 35 minutách se nedokončený přenos zobrazuje jako nejistý. Tato doba nedává svolení k opakování ani k vrácení rezervace.
- U známé úlohy se zjišťuje stav, po potvrzeném ukončení se zkontrolují výsledky a uloží se vyúčtování. Teprve pak lze dokončit úklid. Storno vyjadřuje žádost. Účtovaná část se eviduje i při částečném výsledku. Průkazné odmítnutí před přijetím uvolní rezervaci hlavní práce. Neurčitá chyba přenosu rezervaci zachová.

## Pozorování při ověření

| Výběr | Počet | Negativní případ a očekávání |
| --- | ---: | --- |
| [PromptExperimentTests](../../../../../tests/Unit/CanDoItAll.Tests.Unit/Prompts/PromptExperimentTests.cs), `unit6` | 8/8 | Dvě místa pro tři řádky. Třetí začne před dokončením pomalého prvního. Storno při dvou zahájených přenosech zachová oba výsledky a třetí řádek zastaví. |
| [PromptBatchExecutionTests](../../../../../tests/Unit/CanDoItAll.Tests.Unit/Prompts/PromptBatchExecutionTests.cs), `unit6` | 16/16 | Opakované pokračování při změně ceny má dvě přípravy, jeden upload a nejvýše jedno vytvoření úlohy. Dvě nejistá doručení ponechají v modelovém rozpočtu 1 USD. Dvě prokazatelná neodeslání ponechají 0 USD. Další krok v obou variantách nepřidá třetí pokus. |
| [RemoteChatBatchTests](../../../../../tests/Unit/CanDoItAll.Tests.Unit/AgentFramework/Providers/RemoteChatBatchTests.cs), `unit6` | 16/16 | Kontrola přenosu a vazby souboru na operaci a oprávnění. Ztráta odpovědi nesmí spustit opakované odeslání. Nesouhlasící výsledky se nespojí. |
| [PromptRemoteBatchApiIntegrationTests](../../../../../tests/Integration/CanDoItAll.Tests.Integration/PromptRemoteBatchApiIntegrationTests.cs), `int3` | 12/12 | Aktivní pravidlo u tří řádků spustí tři kontroly, vypnuté žádnou. Platná revize dá jeden upload a jedno vytvoření úlohy. Při změně po uploadu proběhne jen upload a odstranění. V Managed i LocalBatch se rozpracuje třetí řádek, i když druhý ještě čeká. Konečné pořadí je dokončeno, blokováno, dokončeno. |

Čísla označují tyto třídy v daných bězích. Celkové výsledky ostatních výběrů a následných změn se hodnotí samostatně.

## Zbývající rizika

- Výběr nedokládá průchod produkčními klíči, přesné účtování externího poskytovatele, pád dvou procesů ani zátěž sdílené instance. Limit čtyř kontrol je místní pro jeden krok. Celkovou kapacitu a férovost mezi klienty musí doložit měření společného plánovače.
- Příprava po restartu známého uploadu může vyžadovat novou placenou kontrolu. Náklady kontrol a rezervace hlavního modelu nelze z těchto testů sloučit do účetního výpisu. U neznámého výsledku bez potvrzeného identifikátoru je nutné dohledat stav u poskytovatele.
- Uložené výsledky a cena v Galerii samy nedokládají splnění všech pravidel kontroly výstupu před každým vydáním. Výpadek mezi dokončením vzdáleného úklidu a jeho potvrzením v DB může vyžadovat ověření stavu souboru. Selhání lokální skupiny před společným zápisem může ztratit již vypočtené mezivýsledky.
