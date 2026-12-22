# 1. Uživatelské scénáře a dopady

[Plán](README.md) · [Data a měření](02-evaluation.md) · [Etapy a ověření](06-delivery.md)

Každý řádek má samostatně ověřitelný výsledek. Písmeno a číslo ve sloupci „Etapa“ odkazují na práci a testy v plánu dodání. Stávající chování je popsáno zvlášť na konci. Čísla objemů a prahy v dalších kapitolách jsou návrhy pro pilot.

## Správa podkladů v Prompt Gallery

| ID | Kdo a co potřebuje | Jak se pozná splnění | Etapa |
|---|---|---|---|
| G01 | Jako autor produktu chci dodat použitelné otázky i testovací sady. | Nový i upgradovaný profil vidí stejnou vydanou verzi, původ, jazyk, licenci, velikost a změny. Opakovaný start nic neduplikuje ani nespouští. | P2 |
| G02 | Jako uživatel chci upravit dodanou otázku, jeden případ nebo celou sadu. | Vytvořím vlastní odvozený koncept, změním jej a vydám. Originál, cizí práce a nasazené verze zůstanou stejné. Aktualizaci převezmu po zobrazení rozdílů. | P1–P2 |
| G03 | Jako autor chci založit sadu od nuly nebo výběrem existujících promptů. | Volím konkrétní verze, pořadí a význam položek. Výběr přes stránky se při změně filtru potají nezmění. Koncepty, duplicity a nedostupné položky mají vysvětlení. | P1 |
| G04 | Jako autor chci položit jednu i více otázek nad týmž vstupem. | Oddělím pokyny, kritéria, typ odpovědi, popisy voleb a datové vstupy. Při náhledu je vidět, co dostane model a co zůstane hodnotiteli. | P1 |
| G05 | Jako hodnotitel chci více platných i chybných odpovědí. | Lze rozlišit správnou, přijatelnou, částečnou, chybnou, zakázanou a neposouzenou odpověď. Zadám váhy, pravidlo shody a řeším kolize před vydáním. | P1–P3 |
| G06 | Jako autor chci k dotazu připojit obrázek nebo dokument. | Uložím ověřenou verzi, pořadí, popis a práva. Pozdější náhrada souboru nezmění starý běh. Textový model ohlásí nepodporovaný vstup ještě před odesláním. | P2 |
| G07 | Jako správce dat chci import, přenos a export včetně příloh. | Nejprve vidím změny, limity, kolize a chybějící vazby. Po exportu a importu do čistého profilu odpovídá obsah i hodnocení. Neúspěch nezveřejní část sady. | P2 |
| G08 | Jako anotátor chci oddělit trénink, kalibraci a nezávislou kontrolu. | Překlad, parafráze ani odvozený obrázek stejné rodiny neprojdou přes hranici oddílů. Neshodu hodnotitelů řeší revize. Testovací klíč není součástí vstupu. | P2 |
| G09 | Jako správce chci omezit čtení, úpravy, export, mazání a sdílení. | Projekt, profil a aktuální práva se kontrolují také přes API, u detailu výsledku a při stažení. Archivace zobrazí závislosti. Použitá verze nezmizí při úklidu konceptu. | P1–P2 |
| G10 | Jako správce velkého korpusu chci filtrovat, opravovat a přidávat data dávkově. | Import je stránkovaný, přerušitelný a navázatelný s hlášením konkrétního řádku. Lze exportovat povolený trénovací oddíl bez kontrolních dat. | P2, P7 |

## Měření a zlepšování modelů

| ID | Kdo a co potřebuje | Jak se pozná splnění | Etapa |
|---|---|---|---|
| E01 | Jako uživatel chci vyzkoušet vybrané prompty na běžném modelu i bez klíče. | Získám odpovědi vedle sebe, s latencí a spotřebou. Nehodnocené případy se netváří jako úspěch. | P3 |
| E02 | Jako analytik chci férově porovnat model, algoritmus, verzi otázky i kombinaci metod. | Každý kandidát obdrží stejné způsobilé případy a počet opakování. U dvou metod, tří případů a dvou opakování je 12 výsledných pozic. | P3, P6 |
| E03 | Jako operátor chci před startem znát cíl, cenu, čekání a rozsah sdílení. | Dostanu odhad nebo výslovné „neznámá cena“, rozpočet a seznam nezpůsobilých vstupů. Zakázaný cíl nedostane žádná data. | P3 |
| E04 | Jako operátor chci průběh, zrušení a bezpečné pokračování. | Po zavření UI, restartu či částečném výsledku lze zjistit stav každé položky. Potvrzené ani nejasně odeslané položky se automaticky neposílají znovu. | P3, P7 |
| E05 | Jako hodnotitel chci zkontrolovat chyby a ručně rozhodnout sporné výsledky. | Filtruji dle jazyka, rodiny, kategorie, délky, přílohy a rozdílů A/B. Oprava anotace má autora, důvod a novou revizi hodnocení bez další inference. | P3 |
| E06 | Jako vlastník bezpečnostní politiky chci zvolit práh na základě následků. | Vidím uniklé útoky, zbytečné blokace, neurčité případy, poruchy, intervaly nejistoty a posun vůči referenci. Simulace jiné hranice zachová původní report. | P3, P8 |
| E07 | Jako provozovatel chci využít kapacitu stroje a placené dávky. | Vidím rozdíl mezi paralelním zpracováním, nativní dávkou a asynchronní zakázkou. Interaktivní chat má vyhrazenou kapacitu. Náklady i nedoručené položky jsou dohledatelné. | P7 |
| E08 | Jako autor malé metody chci ověřit přínos trénování. | Připnu původ dat, revizi modelu, předzpracování a kalibraci. Nový kandidát projde stejným hodnocením bez učení na testu nebo automatického nasazení. | P6–P7 |

## Rozhodování jako samostatná schopnost

| ID | Kdo a co potřebuje | Jak se pozná splnění | Etapa |
|---|---|---|---|
| D01 | Jako správce providera chci rozpoznat a opravit schopnosti jednotlivých modelů. | U jednoho profilu mohou být chat, rozhodovací model i model podporující obojí. Vidím původ údaje, čas, protokol a omezení. Ruční zákaz přežije obnovu. | P5 |
| D02 | Jako správce chci ověřit kompatibilitu bez změny výchozího modelu. | Obnova metadat nespustí inferenci. Výslovný test s neutrálním vstupem ověří danou operaci a oznámí náklad nebo chybu. Model pouze pro rozhodování se nenabízí do chatu. | P5 |
| D03 | Jako vývojář chci z API získat pravděpodobnost, výběr či skóre. | Bez agenta a vlákna zadám verzovanou definici nebo oprávněný jednorázový dotaz. Získám typované výsledky dle ID otázky, stav, využití a identifikátor operace. | P5 |
| D04 | Jako autor chci tutéž úlohu porovnat lokálně a u vzdáleného providera. | Zvolím nativní rozhodování nebo explicitně strukturovaný chat. Chybějící pravděpodobnost zůstane neznámá. Žádný tichý přechod mezi cíli. | P5 |
| D05 | Jako autor chci zvolit levnější pravidla, vektory, Semantic nebo malý klasifikátor. | Kompatibilní metody vrátí stejnou doménu odpovědí se svou škálou. Neurčitost může pouze podle předem schváleného plánu předat případ druhé metodě. | P6 |
| D06 | Jako správce sdílení chci řídit použití připojených modelů. | Uplatní se průnik oprávnění, publikace, operace a modelu. Starší protistrana ani ruční přepsání nepovolí nepodporovanou operaci. | P5, P10 |

## Workflow, procesy a navigace

| ID | Kdo a co potřebuje | Jak se pozná splnění | Etapa |
|---|---|---|---|
| W01 | Jako začátečník chci vytvořit uzel několika volbami. | Z obou pláten otevřu průvodce podle vzoru Project Structure. Dokud nepotvrdím, nevznikne uzel ani neúplný zápis. Zrušení vrátí fokus. | P4 |
| W02 | Jako zkušený autor chci rychlou cestu a přesné nastavení. | Připravené volání předvyplní kroky. Stávající uzel dál edituji přímo. Další nastavení, návrat a změna typu zachovají kompatibilní rozepsané hodnoty. | P4 |
| W03 | Jako autor workflow chci směrovat práci podle rozhodnutí. | Vyberu vstupní pole, model, otázku a mapování na hrany. Jedna větev smí pustit dražší zpracování, druhá skončit lokálně. Neurčitost má vlastní cestu. | P9 |
| W04 | Jako autor procesu chci přiřadit rozhodovacímu kroku konkrétní metodu. | Publikace zkontroluje převod na povolené výsledky kroku. Spuštění drží stejnou verzi a vyžaduje původní kontroly, lidská oprávnění ani schvalování se nemění. | P9 |
| W05 | Jako operátor chci před publikací ověřit skutečný vstup a po běhu vysvětlit větev. | Náhled ukáže zdroj a cíl, důvod nepoužitelnosti a volitelný test. Historie ukáže verzi, výsledek, zvolenou větev a cenu bez kopie citlivého vstupu. | P9 |
| W06 | Jako příjemce šablony chci bezpečně obnovit definici. | Import, kopie, návrat verze, předání projektu i restart zachovají význam. Neznámý model či chybějící politika vyžádá nové přiřazení před spuštěním. | P9–P10 |

## Firewall

| ID | Kdo a co potřebuje | Jak se pozná splnění | Etapa |
|---|---|---|---|
| F01 | Jako vlastník instance chci explicitní zapnutí. | Po instalaci i upgradu je vypnuto. Bez pravidla nejsou volání modelu, načítání datových sad, nové zápisy na prompt ani fronta skenování. | P8 |
| F02 | Jako správce API chci zvolit konkrétní operace a klienty. | Například vybraná identita a odeslání agentovi zahrne běžnou i streamovanou variantu. Čtení stavu, zrušení ani jiný klient se nezpomalí inferencí. | P8 |
| F03 | Jako správce Shared chci kontrolovat jen plovoucí agenty. | Platí s projektem i bez něj. Lze rozlišit asistenta přes HTTP, plovoucí Simple Chat, osobní instalaci i plovoucího agenta. | P8 |
| F04 | Jako správce projektu chci cílit na vybrané projekty, agenty, workflow a procesy. | Stabilní identity a životnost přežijí přejmenování. Volání přes scheduler, API, UI a vnoření nezahodí původ. Kopie objektu potají nepřevezme cizí pravidlo. | P8–P9 |
| F05 | Jako autor pravidla chci určit analyzovaná data, metodu, otázky a reakci. | Před publikací ověřím povolený cíl, pokrytí příloh, prahy, limity, neurčitost a kolize. Simulace ukazuje všechny shody a účinné chování. | P8 |
| F06 | Jako správce chci nejprve pozorovat, poté vynucovat a případně vrátit verzi. | Vidím poměr hypotetických blokací a cenu. Přepnutí je samostatná oprávněná, verzovaná a auditovaná akce. Uložení konceptu nemění provoz. | P8 |
| F07 | Jako uživatel chci rozumět odmítnutí a opravit dotaz. | UI zachová koncept a odliší blokaci, nejistotu a výpadek. API vrátí stabilní důvod a korelaci bez obsahu pravidla. Nedojde k volání hlavního modelu ani nástroje. | P8–P9 |
| F08 | Jako správce chci bránit obcházení na hranicích aplikace. | Nedůvěryhodná metadata nemění kontext. Obnovení, změněné přílohy, vnořený běh, role ve vstupu a druhý kanál projdou příslušnou kontrolou. | P8–P9 |
| F09 | Jako auditor chci zjistit příčinu incidentu bez přístupu k promptům. | Znám revizi, shody, pokrytí, stav, čas, cenu a korelaci. Ani režim Detailed neposkytne samostatnou kopii těla kontroly. | P8 |
| F10 | Jako provozovatel chci udržet dostupnost při přetížení. | Fronta je omezená a deadline zahrnuje čekání. Chyba vynucené kontroly nezpůsobí povolení, automatické odeslání do cloudu ani nekonečnou rekurzi. | P7–P8 |
| F11 | Jako správce chci napravit chybné vyhodnocení. | Lze označit výsledek a se samostatným oprávněním vytvořit anonymizovaný revizní případ. Změna dat nepřepne produkci ani neodešle původní zprávu. | P8, P10 |

## Stávající cesty, které se nesmějí rozbít

Vychází ze [scénářů produktu](../../design/scenarios.md). Identifikátory R se používají v [regresním plánu](06-delivery.md).

| ID | Dnešní cesta a riziko | Co musí zůstat pravda |
|---|---|---|
| R01 | Galerie, oblíbené položky, kompatibilita, Curator, výběr v chatu, Workbench a workflow | Stávající text a výstrahy se nemění. Testovací útok se neobjeví jako návrh do chatu. Vydaná verze nezmění rozpracovaný editor. |
| R02 | Profil providera, výchozí model, ověření, ceny, import a sdílení | Chat, obraz, nástroje, reasoning a užší publikovaná nabídka fungují dál. Změna role modelu ukáže dotčené vazby. |
| R03 | Agent chat, execution run, stream, plánování úkolů, obnovení a schválení | Stejná oprávnění a jediné spuštění i po obnovení okna. Bez nového vstupu se nezopakuje placený pokus ani schválení. |
| R04 | Přidělený agent Shared, týmové API, dokumenty projektu, generování výstupů | Ověření členství, verze a příloh před odesláním. Odmítnutí nevytvoří odpověď, sdílený dokument ani další práci. |
| R05 | Simple Chat, plovoucí historie, odeslání a sledování operací | Zachovat deduplikaci, přijetí, zrušení, čtení událostí a obnovu. Přesun okna není nová zpráva. |
| R06 | Workflow, Triage, připravené komponenty, soubory, HTTP data, čekání a obnovení | Stará definice má shodný běh a otisk. Platí původní omezení předání dat, ruční větvení i publikovaná verze. |
| R07 | Procesy, role, podprocesy, nástroje, kontrola podkladů, schvalování, opakování kroku | Zachovat rozhodovací pravomoci, vyhrazení vykonání, větve, artefakty, cenu, obnovu a zrušení kořene. |
| R08 | Project Structure, Workbench, automatizace, import, export, odstranění projektu | Životnost projektu a nové identity po importu jsou závazné. Žádný přenos tajemství, aktivní politiky ani cizích výsledků. |
| R09 | Historie providera, spotřeba a rozpočet | Každý skutečný pokus jednou, oddělit kontrolu a práci. Neznámá cena není nula. Skrytý obsah zůstává skrytý. |
| R10 | Správa přístupů, nastavení, aktivní profil, vzdálené instance a headless host | Oddělená práva, žádné rozšíření dostupných tras Shared, žádný povinný GPU, síť, klíč ani nativní doplněk při startu. |
| R11 | Úložiště, databáze, instalátor, záloha a obnova | Starý profil se otevře s vypnutou funkcí. Lze obnovit připnutá data i vazby nebo výslovně hlásit chybějící zdroje. |
| R12 | TestLab, šablony, hlasový vstup, čtení a diagnostika | Existující testovací evidence zůstane oddělená. Samotný přepis, čtení a diagnostika neaktivují obecné posuzování promptů. |
