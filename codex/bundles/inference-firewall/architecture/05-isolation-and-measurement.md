# Izolace chování a měření před optimalizací

Prvním výstupem SB01 je reprodukovatelný popis původního chování. První produkční změna SB02 má stabilizovat samotný pokus od vzniku po vypořádání. **Nepřidávat dalšího koordinátora nad čekáním, historií a politikou.** Níže jsou malé samostatně testovatelné funkce nebo odpovědnosti uvnitř současných vlastníků. Každý řádek neznamená novou službu, databázi ani rozhraní.

## Jak rozdělit práci

| ID a vlastník | Co lze volat přímo a co vrací | Zkouška mimo host a měřená veličina | Co vyžaduje skutečnou kompozici |
|---|---|---|---|
| M01 · Providers | Přechod konkrétního pokusu podle události, dosavadního stavu a času → nový stav, povolený účinek a vlastník uvolnění. | Permutace storna, předání a pozdní odpovědi. Počet přechodů, alokace a nejvyšší počet živých pokusů. | Závod callbacku, ztráta klienta a ukončení těla na transportu. |
| M02 · Providers a ProviderManagement | Rozlišení základní generace, projekce, změny práv a cíle → ponechat, uzavřít, odvolat. | Stejný profil ve dvou kontextech. Počet výměn a délka držení výpůjček. | Souběh získání a zániku skutečného klienta, obou stran relay a čtenáře streamu. |
| M03 · ProviderPipelines | Výběr z čekajících podle času, limitů, kreditu a kompatibility → konkrétní položky, změny přídělů a nejbližší další probuzení. | T01 v obou pořadích hraniční události. Cena výběru pro 1, 10, 100, 1 000 vstupů a 1 i 1 000 různých klíčů. Měřit prohlédnuté položky, paměť, probuzení bez práce. | Atomický příjem a uvolnění, aktivní čtení, dvě repliky nad jedním zařízením. |
| M04 · Providers a Usage | Přiřazení výsledku a jediné doložené ceny přenosu oprávněným příjemcům, určení nezjištěné části. | Součet položek i po zrušení, opakované potvrzení ceny a konflikt. Počet rezervací a oprav. | Jedinečnost a trvalost při dvou zapisovatelích, restartu a opožděném účtu. |
| M05 · Prompts | Shoda snímku s původem a platnost souhlasu → žádná práce, vyhodnotit, zastavit či opakovat ověření. | Hodiny, neměnné hodnoty a pořadí událostí bez DB. U OFF i neshody 0 příprav obsahu. Cena shody pro 0/1/24 pravidel. | Obnova autorizace, publikace, závod s prvním přenosem a ztráta DB. |
| M06 · Prompts a vlastník algoritmu | Příprava příznaků, hrubý výsledek a výklad podle mezí testovat zvlášť. Změna metody nesmí přepsat rozpočet ani autorizaci. | Sada ručně označených vstupů včetně prázdných a hraničních hodnot. Shoda výsledku, počet průchodů indexem, čas a alokace na položku. | Ovladač, protokol, omezení cíle a reprodukovatelnost konkrétního artefaktu. |
| M07 · vlastník výsledku | Platné rozhodnutí, úplnost, publikum, druh účinku a oprávnění → podržet, uvolnit určenému příjemci, zastavit. | Stejná data dělená přes různé hranice. Počet uvolněných bajtů, příjemců, návrhů a akcí před i po verdiktu. | Reálné pořadí dekorátorů historie, deníku a návrhů nástrojů. Ověřit i obnovení. |
| M08 · aplikace operace | Rozhodnutí o obnově z posledního potvrzeného stavu, autority, posledního pokusu a důkazu protistrany. | Dva obnovující pracovníci, shodné ID s jiným obsahem a vypršení převzetí. Počet povolených pokračování, nejistých případů a čas do nápravy. | PostgreSQL, neočekávané ukončení procesu a start dalšího hostu během živé práce. |

## Co patří do skutečného měření

1. **Izolovaná funkce.** Použít hodnotové vstupy a předaný čas. Žádný síťový klient, tajemství, EF, spouštění webu nebo čekání na skutečných hodinách. Zvlášť ověřit čas, alokované bajty a velikost vstupní struktury. Výsledek musí být čten a porovnán. Nepřidávat virtuální rozhraní ke každé čisté funkci jen pro její nahrazení.
2. **Vlastník a prostředek.** Ponechat skutečnou frontu, pracovníka, zámky a životnost kontextu. Řídit čas a zadržet jedinou vnější hranici. Vedle času měřit počet a dobu držení přídělů, čekající zapisovatele, přenesené a zadržené bajty, dluh potvrzení a docházející čas. Zrychlení uvnitř funkce nepřijmout, jestliže se práce jen přesunula před měření.
3. **Celý průchod.** Měřit skutečnou kompozici od plánovaného příchodu po poslední účinek i po odpojení klienta. Stopa klienta, transportu, úložiště a finančního vypořádání musí jít spojit podle neprůhledných identit. Čas na různých hostech neodečítat z nesynchronizovaných hodin. Lokální dobu měřit monotónně, mezi procesy ověřit pořadí potvrzených přechodů a interval ze strany klienta.
4. **Porovnání.** Použít stejné vstupy, Release, profil a pořadí chyb. Pro každý přesun ukázat výsledky původní a nové varianty, stabilitu i změnu spotřeby. V CI vyžadovat přesné účinky a meze počtu operací. Proměnlivé latence hodnotit na vyhrazeném stroji podle [kapitoly 15](../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md). Neskrývat pomalý či neúspěšný běh za průměr.

## Kdy zastavit refaktoring

- Přímý test musí projít bez původního velkého typu a selhat při změně pravidla v nové funkci. Zároveň integrační test musí prokázat, že právě tuto funkci produkční vlastník skutečně volá. Samotné rozdělení souborů nestačí.
- Po každém přesunu odstranit původní rozhodnutí, ruční konstrukci konkurenčního limitu a starou větev opakování. Dočasný adaptér smí pouze překládat smlouvu. Uvést jeho posledního uživatele a etapu odstranění, nejpozději před SB11. Nevyžadovat obecnou knihovnu stavových automatů.
- V dlouhém běhu sledovat počet živých klíčů po rotaci účtů a modelů, stáří nejstarší rezervace a počet neuzavřených přenosů. Pro každou novou strukturu uvést vlastníka, pevnou mez a okamžik úklidu. Trvale nejistou práci předat k nápravě podle uložených identit. Neudržovat kvůli ní živé tělo, službu požadavku či výpůjčku již uvolněného prostředku.
- Změna kompatibility přenosu, pořadí dekorátorů, identity účtu, připojení modulu nebo spotřebitele výsledků vrací příslušné M, [mapu účinků](../inventories/02-effect-inventory.md) a cílené zkoušky. U nezměněných částí lze využít znovu doložené výsledky téhož sestavení.
