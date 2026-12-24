# Ověřitelné požadavky

Každý požadavek má hlavní etapu. Propojení a zátěž se vždy znovu prověřují v SB11 a SB12.

| ID | Výsledek | Minimální důkaz |
|---|---|---|
| R01 | Zachytit dnešní chování v reprodukovatelném pokusu ještě před přesunem odpovědnosti. | Reference přesně vyčíslí přenosy i odmítnutí A/B/C, test rozpozná i záměrně přidaný přenos a záměnu ID. |
| R02 | Ustálit, co znamená zrušení, placený pokus a poslední kontrola před předáním ve všech druzích přenosu. | Pozdní A neukončí nové B. SingleAttempt nedovolí druhý přenos ani při prázdné odpovědi. Odvolání mezi pokusy zabrání dalšímu předání. Pomalé tělo si ponechá výpůjčku. |
| R03 | Oddělit životnost skutečné konfigurace od dočasné projekce pro volání a ověřovat schopnost konkrétního modelu. | Pozdržené A při souběžném relay B nezanikne. Původní generace se uvolní po posledním těle. Starý čtenář ji neobnoví. Chat na DecisionOnly má nula přenosů. |
| R04 | Odstranit vnořené čekání. Všechny aktivní cesty musí mít jeden měřitelný příděl na daný fyzický účinek. | Účet s malou frontou i offline práce se posouvají. Při N+1 je důvod odmítnutí přesný. Součet přes aliasy i dvě repliky drží strop. Vypnutí s aktivním čtením neuvolní cizí místo. |
| R05 | Spojit připravené položky bez druhé fronty a narovnat obnovu existujícího rozdělování úloh. | Jeden přenos {A,C} ve 520 ms při T01, jednotlivě bez prodlevy u běžných ovladačů. Bez úniku stavu cizího scope. Po chybě zápisu úspěchu nula nových účtovaných volání. |
| R06 | Odstranit dotaz na revizi z každého vstupu a současně nedovolit novou práci podle již neúčinné politiky. | Po zahřátí 1 i 1 000 žádostí OFF nebo bez shody bez dotazů a přípravy textu pro kontrolu. Po potvrzení přechodu žádná stará předání. Při nedoloženém uzavření druhého procesu změna neuspěje. |
| R07 | Zajistit shodu skóre, nejistoty, eskalace a skutečných volání v každé cestě. | Chybějící příznaky ani při vlastních prazích nejsou Clear. Podmíněná eskalace proběhne přesně jednou. Dávka a jednotlivé položky mají stejný verdikt a při T01 jeden skutečný průchod indexem. |
| R08 | Přivést každou chráněnou operaci s ověřeným původem až k hranici předání a odstranit dvojí placené posouzení téhož tahu. | Dva souběžné požadavky na dvou hostech vytvoří právě jeden tah a jeden detektor. Jiný obsah je konflikt. Zamítnutý manager, Workbench i změněné pole po frontě mají nula dotčených přenosů. |
| R09 | Prokázat oprávnění i skutečný obsah pro každou fázi od načtení vstupu po syntézu a přehrávání. | Zákaz finální zprávy dovoluje jen již oprávněný přepis. Žádný nepovolený cíl ani následná syntéza této odpovědi. Změněný soubor se nepřenese na původní souhlas. |
| R10 | Odstranit čekání na nejpomalejší řádek při zachování nedělitelnosti výslovně potvrzeného exportu. | C začne před dokončením B. Úspěšný řádek se po restartu neúčtuje znovu. Zamítnutá vzdálená dávka se nedělí. Obnova po uploadu respektuje změnu pravidel a zrušení. |
| R11 | Rozhodnout pro konkrétní kombinaci dat, modelu a zařízení na základě měření, jakou zátěž bezpečně unese. | U zvoleného profilu známé meze, intervaly, neúspěchy, cena a maximální ověřená zátěž. Kontrolní záměna výsledků a vynechané řádky musí způsobit neúspěch. |
| R12 | Doložit uzavření na jednom sestavení, obnovitelnost a podmínky řízeného nasazení bez změny uživatelských politik. | Po obnově se neodešle nejistá práce, nesníží se účinnost ochrany a starý host nezíská přístup. Každá položka původního review má dohledatelný konečný výsledek. |

## Průřezové požadavky z poslední revize

V každé etapě jsou povinné jen ty varianty, jejichž podmínky už lze ověřit na změněném vlastníkovi. Před společným uzavřením v SB11–12 musí být doloženy všechny relevantní průchody. Nepodporovaná možnost vyžaduje ověřené odmítnutí a správné zobrazení rozsahu ochrany.

| ID | Výsledek | Minimální důkaz |
|---|---|---|
| R13 | Zachovat vlastníka do fyzického konce a samostatně dořešit účinky po pádu. | Každá operace má konec nebo dohledatelný důvod pokračování. Odpojení jednoho čtenáře nesmí zrušit cizí práci ani vytvořit další přenos. |
| R14 | Oddělit malé funkce a měření. Odstranit převzatou logiku a ověřit trasu z obou stran. | Každá aktivní cesta má vlastníka a sledovatelný účinek. Přímé testy a změna chování prokážou, že rozhodnutí je právě na jednom místě. |
| R15 | Propojit přenos, účet, rezervaci, účtenku, opravu a projekci včetně nejistoty po odpojení. | Žádná dvojí cena, žádné vydávání neznámé spotřeby za nulu. Potvrzení lze dočíst bez opakování placené práce. |
| R16 | Odlišit výsledek metody, rozhodnutí, následný účinek a vydání odpovědi. Volitelnou obsahovou kontrolu výstupu zapnout jen výslovně. | Při příslušném zákazu žádné předčasné vydání ani akce. U vstupní ochrany samotné se výstup neoznačí jako zkontrolovaný. |
| R17 | Znovu ověřovat autoritu, cíl a vystavení dat včetně přehrání, obnovy, exportu a použití nástroji. | Při ztrátě oprávnění žádný nový chráněný účinek. U starých dat musí být vidět chybějící důkazy a u nepodporovaného režimu jeho nedostupnost. |

Zákaz implementace platí pro přípravu všech R01–R17. R13–R17 jsou součástí dosavadních etap, nezakládají navazující fázi, na kterou by šlo odložit bezpečnost či vypořádání.
