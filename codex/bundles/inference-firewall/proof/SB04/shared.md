# SB04 a SB05 · Sdílená kapacita a rozpočty

Tento postup se týká serverů nad **jednou fyzickou databází PostgreSQL**. Rezervace patří do úložiště historie. Klíč `ResourceId` označuje konkrétní prostředek, například jedno zařízení vystavené pod více profily. `TransferId` označuje jeho fyzické použití. Jedna rezervace může obsahovat více různých `AttemptId`. Rozpočty a všechny částky používají desetinnou aritmetiku.

## Zapnutí

Při inicializaci aktuálního profilu ověří sdílený host otisk nastavení v databázi nebo ho založí ještě před první rezervací. Host bez zapnutého sdílení odmítne profil se sdílenými záznamy. Tato kontrola se v lokálním režimu neopakuje při každé inferenci. Běžící proces s původní konfigurací je při změně režimu nutné předem odstavit. Cílový profil pro import historie se připravuje před spuštěním sdíleného hostu, protože založený otisk už představuje obsah databáze.

1. Zastavit přijímání nové práce na všech replikách. Nechat doběhnout otevřená těla, streamy a ostatní přenosy. Ověřit neprázdné rezervace postupem níže. Připravit zálohu a aplikovat centrální migraci se čtyřmi tabulkami `ProviderHistory_DispatchResources`, `ProviderHistory_DispatchBudgets`, `ProviderHistory_DispatchTransfers` a `ProviderHistory_DispatchAttempts`.
2. Na **všech** replikách včetně pracovníků na pozadí nastavit stejné hodnoty. Příklad představuje dvě ID profilů sdílejících jednu kapacitu a jeden rozpočet. Ukázkové identifikátory nahradit vlastními a doplnit každý používaný profil.
3. Ověřit, že všechny repliky načetly shodné nastavení, stejné ceny a stejnou aktivní databázi. Zkusit průchod jednoho kontrolního požadavku a jeho souběh z druhého hosta při vyčerpaném limitu. Teprve potom obnovit provoz.

```json
{
  "ProviderDispatch": {
    "Shared": true,
    "Resources": [
      {
        "Id": "7d15e7dd-a8bb-49cb-8dcc-7c639544a1d2",
        "ProviderIds": [
          "8eb71460-bb9f-4ad0-acb7-3f67624c072a",
          "db7bc8d7-c68f-48aa-9366-df0cf42f501b"
        ],
        "Capacity": 4,
        "PerAccount": 2,
        "MaximumBillableTokens": 8192,
        "Budget": {
          "Id": "038b31ef-1b93-437c-8c0d-d4957ae3e2e3",
          "Currency": "USD",
          "Limit": 10.00
        }
      }
    ]
  }
}
```

Bez sekce `ProviderDispatch` se používá lokální řízení kapacity. Stav sdílení se kontroluje při startu profilu. Jednotlivá lokální volání nečtou databázi rezervací. Při přechodu na sdílení musí správce odstavit dříve spuštěné procesy. Sdílený host připne otisk celé mapy profilů při otevření profilu v řádku s prázdným GUID. Nepřiřazený profil, konfliktní mapa, neznámé klíče nebo různé měny či limity téhož rozpočtu zablokují přijetí. Změna mapy, přesun databáze nebo změna limitu vyžadují odstavení všech hostů, kontrolu neuzavřených přenosů, řízený převod dat včetně otisku a kontrolu součtů před znovuspuštěním. Samotný restart nezahajuje další období a nevynuluje čerpání. Automatická rotace období zde není k dispozici.

## Příjem a ceny

- `Capacity` omezuje součet živých přenosů společného prostředku na 1 až 1 024. Pozadí dostane nejvýše polovinu, nejméně jeden slot. Lokální fronta má i nadále nejvýše 64 čekajících a aktivních celkem a nejvýše 16 na prostředek. Při zapnutém `PerAccount` si jedna identita nesmí zabrat poslední místo ve frontě s více místy. Preference účtů při výběru se uplatní v rámci hosta. Při vyčerpané kapacitě jiné repliky se práce odmítne před předáním. Sdílená úložná vrstva neudržuje druhou frontu.
- `Budget` je volitelný. Bez něj a s `PerAccount` rovným nule funguje pouze kapacitní limit, včetně hlasu, průchozích odpovědí relay a jednotlivých akcí vzdálené dávky. Vyžadovaný účet znamená ověřené ID spravovaného přihlašovacího údaje. Jde o hranici této identity. Více přihlašovacích údajů jedné osoby se neslučuje. Starší identitu, místního operátora ani neznámého volajícího nelze použít místo ní. Bez předané identity se odmítne i přímá brána streamu MAF.
- Při aktivním rozpočtu je povolen účtovatelný textový chat nebo textová otázka Decision. Přílohy, obraz, hlas, neprůhledná data relay a vzdálená dávka bez doložených sazeb a rozdělení se odmítnou před voláním. Částky podle profilových sazeb jsou v USD. Nepřevádějí se mezi měnami. Doklad v jiné měně vyvolá spor. Samostatný rozpočet může mít jinou měnu pro odpovídající externí doklady. Textovou sazbu v USD proti takovému rozpočtu nelze použít.
- `MaximumBillableTokens` musí být správcem ověřená tvrdá horní mez zvlášť pro vstup i pro výstup každého povoleného modelu včetně uvažování. Tento parametr nenastavuje limit vzdálenému modelu. Bez garantované meze placený profil nezapínat. Rezervace používá nejvyšší vstupní sazbu včetně cache, zápisu a dlouhého kontextu a nejvyšší výstupní sazbu. Chybějící tarif nebo neúplná horní mez znamená odmítnutí. Nulová cena vyžaduje explicitně bezplatný tarif.
- PostgreSQL zamyká rozpočet a prostředek ve stejném pořadí při rezervaci i vypořádání. Čekání na model nedrží transakci. Cena pro skutečnou spotřebu vychází ze zmrazeného tarifu. U dávky odpovídají položky identifikátorům pokusů. Souhrn se účtuje jednou, nerozpočítává se odhadem. Více oddělených rozpočtů nelze spojit do jedné rezervace. Skutečná vyšší částka se uloží v plné výši. Překročení limitu či rozporný doklad pozastaví další čerpání.

## Sporný doklad

Migrace `20261223135407_PreserveDisputedProviderReceipt` přidává do tabulky přenosů volitelný sloupec `ConflictingReceipt`. Starší spory zůstanou bez dodatečného dokladu. Při prvním novém rozporu zůstanou přijatá částka, případný souhrn a rozpis pokusů zachovány. Do stejné transakce patří pozastavení rozpočtu a zápis protidokladu s časem, měnou, souhrnem, počtem a částkami podle ID pokusů. Rozpis nad podporovaných 128 položek se odmítne a zapíše se pouze počet místo podrobností. Neplatný kód měny se neukládá. Další oznámení nepřepíše původní důkaz ani nezvýší čerpání. Při rozporu už v prvním dokladu zůstane rezervace nevyrovnaná. Správce musí porovnat doklady s vyúčtováním poskytovatele.

## Odpojení a obnova

1. Při odpojení klienta zůstává fyzická rezervace u práce nebo těla odpovědi do jejich ukončení. Potvrzené odmítnutí při finální autorizaci znamená `NotSent` a vrácení celé rezervace. Při přerušení po předání bez spolehlivého výsledku se vrátí pouze kapacita, částka zůstane v `Uncertain`. Potvrzená pozdní odpověď se vyúčtuje. Chyba zápisu či ztráta potvrzení není důvodem k automatickému opakování.
2. Po pádu hosta použít ve správním kontextu služby `SharedProviderDispatchReservations.ReadActiveAsync(resourceId, token)`. Uchovat vrácené `TransferId`, `HostId`, `ResourceId` a čas vzniku. Ověřit ukončení původní repliky i běhu u poskytovatele nebo jeho spolehlivé odpojení. Stáří záznamu a absence spojení k takovému závěru nestačí. Dokud chybí důkaz, zachovat stav `Reserved` a omezit provoz.
3. Pouze po doloženém zastavení použít na jiném hostu `ConfirmIsolatedTransferStoppedAsync` s přesně odečtenou čtveřicí. Záměna hosta, času nebo prostředku a opakované potvrzení již uvolněné položky se odmítnou. Jde o servisní operaci s důvěryhodným operátorem. Veřejné HTTP rozhraní pro ni není dostupné. Uvolní se fyzický slot, finanční rezervace počká na doklad. U čistě kapacitní konfigurace se po uvolnění dočasný řádek odstraní.
4. Z ověřeného dokladu zadat měnu, součet a dostupné položky přes `IProviderDispatchReservations.ReconcileAsync`. Nulovou částku uvést výhradně po potvrzení nulové ceny. Stav `Settled` lze bezpečně doložit stejným dokladem znovu. Při `Disputed` zachovat doklady a zastavit další čerpání do ručního vyšetření. `ReadBudgetAsync` ukazuje skutečný disponibilní zůstatek včetně rezervací. `IProviderDispatchReports.ReadThroughAsync` zobrazuje přehled k hranici uvolnění přenosů, počet a nejstarší vznik čekajících položek. Zpožděný přehled neslouží k rozhodnutí o přijetí další práce.
5. Přenášet historii jen po odstavení zápisů všech replik. Přenos kontroluje živé položky a prázdný cíl, zachovává otisk, spotřebu, rezervace i stav vyrovnání. Při výpadku úložiště se nové sdílené požadavky nepředávají.

## Ověření

- `ProviderSharedDispatchTests` pokrývají rozhodování reálné brány a runtime s řízeným úložištěm. Zahrnují zamítnutí před voláním, pozdní výsledky, držení relay těla, ztrátu potvrzení, přednost druhé identity i nezměněný tarif.
- `SharedProviderDispatchReservationTests` používají izolovaný PostgreSQL, dvě instance hosta, kolizi rozpočtu, překročení, položky dávky v obráceném pořadí, potvrzenou izolaci a obnovení bez dvojí úhrady.
- `SharedProviderDispatchLoadTests` používají stejný typ izolace. Při `CANDOITALL_SHARED_DISPATCH_L10=1` běží 1 000 kontrol a 900 hlavních přenosů nad rezervacemi obou hostů, 50 duplicit a zpoždění přehledu 200 položek. Očekává se 8 USD s neúplností a poté 10 USD bez dalších účinků. Bez proměnné běží zmenšená série 10 kontrol a 9 hlavních přenosů. Syntetická série měří finanční vrstvu se zadrženou časovou hranicí čtení. Nepředstavuje měření latencí skutečného poskytovatele ani simulaci přerušení spojení uvnitř každého zápisu.

Počty a výsledky konkrétního běhu patří do [protokolu validace](../runs.md).
