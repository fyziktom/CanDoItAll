# Dostupnost modelů a řízená změna nastavení

**[Implementované funkce a výsledky místního ověření](07-overeni.md)** zahrnují nastavení obou hlasových režimů, řízenou opravu modelů a omezení před vydáním. Kapitoly 1 až 6 zachycují původní analýzu a plán z 24. 12. 2026 nad revizí `2ff384ffad13`. Nastavení na druhém počítači zůstává neověřené.

[Navazující návrh sjednocení inferenčních služeb](../inference-providers/README.md) čeká na schválení. Popisuje důvěru nastavenou uživatelem, nezávislý výběr hlasu, chatu i obrázků, změny API a sdílení mezi instancemi.

## Rozhodnutí pro další vývoj

**Obě větve jsou součástí plánu a mohou postupovat současně.** Podpora klasického HTTP zůstane plnohodnotná pro přepis i syntézu. Realtime bude výslovně zvolená možnost. Firma musí být schopná provozovat celý hlasový řetězec na vlastní infrastruktuře bez účtu OpenAI, bez otevřeného WebSocketu k dodavateli a bez kontaktu s veřejným katalogem.

| Větev | Co dodá | První ověřitelný výsledek |
|---|---|---|
| **A · Hlas** | [Architektura STT a TTS](05-hlas.md) a [místní ověření](06-lokalni-overeni.md). Nahraný soubor i živý přepis, HTTP syntéza i výstup přes Realtime. Nezávislá volba příjemce pro každý účel. | Na místním PC skutečně přehrát českou odpověď a přepsat nezávislou nahrávku přes vlastní HTTP službu bez přístupu k internetu. Samostatně ověřit obě Realtime cesty. |
| **B · Životní cyklus modelů** | [Inventura](01-inventar.md), [detekce](02-detekce.md) a [opravy v editorech i průvodci](03-pruvodce.md) včetně oprávnění, dopadů, potvrzení a zotavení. | Kontrola bez změn rozliší výpadek, chybějící přístup, ohlášené ukončení a neslučitelnou operaci. Stejně pojmenovaný lokální model nedostane varování určené cloudové službě. |

[Společný plán a kritéria dokončení](04-realizace.md) propojují větve přes identitu cíle, popis podporovaných operací a kontrolu změn. Hlas musí fungovat i bez průvodce. Kontrola modelů nesmí záviset na spuštěné zvukové službě.

## Co je naléhavé před betou

V době analýzy obsahovala nová konfigurace u vypnuté syntézy `gpt-4o-mini-tts`. Na standardním API OpenAI končí jeho podpora **6. ledna 2027**. Doporučený `gpt-realtime-2.1-mini` vyžaduje jiné rozhraní. Datum se nevztahuje na vlastní firemní službu jen kvůli stejnému ID. [Oznámení OpenAI](https://developers.openai.com/api/docs/deprecations) a [průvodce syntézou řeči](https://developers.openai.com/api/docs/guides/text-to-speech).

Přednost mají přesné upozornění, bezpečné zachování starých voleb a nabídka ověřené kompatibilní trasy. Změnu HTTP na Realtime nebo lokálního příjemce na cloud vždy schválit zvlášť. Když cílová služba není dostupná, zachovat nastavení a zastavit jen dotčenou akci. Ponechat fungující přepis, textový chat i ostatní profily.

## Čtyři poznatky pro návrh

- Instalovaný host vypíná zakládání výchozích profilů. Změna konstanty v nové verzi aplikace nedosáhne na uložené hodnoty na druhém počítači. Běžný host se zapnutými výchozími profily má jinou cestu a některé hodnoty naopak přepisuje.
- OpenAI umí uvést datum ukončení přímo u modelu. U Ollamy záleží na vybraném serveru, konkrétním tagu a obsahu modelu. Dostupnost pro účet, oznámený konec, kompatibilita a schválení jsou různé otázky.
- Změna výchozí hodnoty ovlivní dědící objekty. Agent může mít navíc vlastní model pro obrázky a pro rozhodování. Uložený uzel workflow může obsahovat kopii z komponenty. Starší revize Simple Chatu může být stále používaná. Jedna náhrada textového řetězce by část problémů minula a část historie poškodila.
- Průvodce smí sjednotit vyhledání problému, vysvětlení a kontrolu změn. Každý modul si ponechá vlastní autorizaci, validaci a způsob zápisu. Správa profilu neposkytuje automaticky právo číst agenty, změnit cizí konverzaci nebo publikovat pravidla firewallu.

## Příklad dopadu jedné změny

Změna výchozího modelu profilu sama opraví pouze skutečné dědění. Čárkované šipky ukazují vazby, které si uchovají vlastní hodnotu nebo původní revizi.

```mermaid
flowchart LR
    P["Profil A · výchozí model"] -->|"dědí při volání"| A["Agent bez vlastní volby"]
    P -.-> B["Agent s vlastní volbou modelu"]
    K["Komponenta workflow"] -.-> W["Uzel s kopií modelu ve verzi 3"]
    S["Plánovaná úloha"] -->|"spouští přesnou verzi"| W
    D["Definice chatu · verze 2"] -.-> C["Existující konverzace připnutá na verzi 2"]
    N["Opravená definice · verze 3"] -->|"použije se při založení"| F["Nová konverzace"]
```

## Mapa podkladů

| Dokument | Co z něj použít |
|---|---|
| [1. Současný stav a mapa vazeb](01-inventar.md) | Vlastníci dat, konkrétní cesty v kódu, výběr modelu při běhu, výjimky a rizika dosavadní aktualizace. |
| [2. Detekce a pravidla náhrad](02-detekce.md) | Živé katalogy, zdroje dat, stavový model, možnosti doplnění bez nové verze aplikace, hlas a média. |
| [3. Editory, průvodce a oprávnění](03-pruvodce.md) | Průchod uživatele, obsah jednotlivých kroků, rozsah oprávnění, příklady dopadů a neúplných výsledků. |
| [4. Plán změn a ověření](04-realizace.md) | Hranice služeb, verze dat, souběh, zotavení, etapy a kritéria přijetí. |
| [5. Architektura hlasových služeb](05-hlas.md) | Nezávislé cesty pro přepis a syntézu, HTTP a Realtime, bezpečnost a kompatibilita starších instalací. |
| [6. Ověření na místním počítači](06-lokalni-overeni.md) | Testovací prostředí, práce bez internetu, zkoušky přes API a v prohlížeči, kritéria pro jednotlivé kombinace. |
| [7. Stav implementace a ověření](07-overeni.md) | Návod pro správce, výsledky zkoušek a zbývající omezení. |

## První dodávka větve B

Nejdřív podpořit bezpečnou kontrolu bez změn a opravu přes stávající editory. Zahrnout přitom celý známý rozsah vazeb, včetně míst, která budou zpočátku mít jen odkaz nebo vysvětlení. U neimplementované či nedostupné části přiznat neúplné pokrytí. Hromadné potvrzení přidávat po vlastnících až po prokázání ochrany před konfliktem, opakováním a ztrátou práv.

Po aktualizaci vydat jediné upozornění oprávněnému uživateli pro aktivní pracovní prostor, pokud místní kontrola našla relevantní změnu. Otevření aplikace, instalace a obnova dat nesmějí vyžadovat dosažitelnost poskytovatele. Kontrola jednoho pracovního prostoru nevypovídá o jiném profilu ani o jiné instalaci.

## Další produktová rozhodnutí

| Rozhodnutí | Doporučené výchozí chování |
|---|---|
| Smí syntéza text volně přeformulovat? | Bez výslovné změny požadavku zachovat očekávání přesného předčítání. Realtime nejprve kvalifikovat jako samostatnou možnost. |
| Co s již založeným chatem? | Nabídnout založení nového chatu z opravené revize. Přenos kontextu případně schválit jako oddělenou funkci. |
| Má aplikace sama kontaktovat poskytovatele? | Po aktualizaci použít místní podklady. Živé ověření na vyžádání. Pravidelnou kontrolu povolí správce pro vybrané profily. |
| Kdo smí provést hromadnou změnu? | Začít u místního operátora a správce v rozsahu jeho skutečných oprávnění. Ostatním umožnit kontrolu a úpravu tam, kde ji připouští jejich editor a pravidla přiřazení. |
| Jak doručovat doporučení mezi vydáními? | Začít s údaji API a verzovanými pravidly dodávanými s aplikací. Pro prostředí bez internetu navrhnout spravovaný import stejného ověřeného balíčku. |
