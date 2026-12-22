# Kontrolní body při realizaci

## Vstup do každé etapy

- Přidat důkaz z [přímého měření](../architecture/05-isolation-and-measurement.md) a [rozšířeného výběru](../architecture/06-regression-impact.md). Zkontrolovat změny v registraci, reálných přenosech a čtenářích podle [inventáře](../inventories/02-effect-inventory.md).
- Při zásahu do autority, média, ceny, zpracování odpovědi, obnovy nebo historie vybrat dotčené [bezpečnostní případy](../../../../docs/architecture/decision-models-prompt-firewall/22-security-review.md). U každého předem určit aktéra, povolený účinek, výslovně zakázané příjemce a nezávislé místo pozorování.

- Zapsat SHA, předchozí důkazy a stav pracovního stromu. Znovu přečíst [pravidla](../../../../AGENTS.md), [testování](../../../../docs/testing.md) a [aktuální CI](../../../../.github/workflows/ci.yml). Při změně zdrojů zkontrolovat graf, konstruktory, továrny, přímá vytvoření, závislosti a stávající partial části.
- Pro každý nález před změnou popsat pozitivní chování, záporný průběh, nezávislý pozorovatelný účinek, původní důkaz a nedostatečnou zdánlivou opravu. Použít [vzor](../templates/subbundle-readme-template.md).
- Naplánovat očekávané počty testů, výběr, vlastníka a izolaci prostředí. Před vytvořením dočasných prostředků zapsat, komu patří a jak se uklidí. Sdílet ověřenou izolovanou databázi, serializovat sestavení se stejnými výstupy.

## Během změny

| Rozsah | Architektonický důkaz | Důvod krok vrátit |
|---|---|---|
| SB01–03 | Nezávislý záznam síťového předání, test vlastnictví konkrétního pokusu a výpůjčky, úplný seznam cest opakování. | Úspěch se usuzuje z logu před frontou, zrušení mění stav jiné operace nebo stream ztrácí autorizaci. |
| SB04–05 | Jediné místo přidělení, tabulka zdrojů, přímý test volby a ukončení všech pracovníků. Připojit ovladač v testu bez nové větve původní třídy. | Stará brána se stále používá jinou cestou, fronta má další neomezené čekající nebo trvá zachycení scope. |
| SB06–08 | Kontrola platnosti u předání, dvě instance, tabulka všech vstupů, čistý verdikt a jediná trvalá identita chatu. | Odpojený host smí použít starý souhlas, nový detektor vyžaduje duplikaci logiky, simulace vydává souhlas. |
| SB09–10 | Skutečný obsah po úpravě, limit přijatých bajtů a jednoznačný přechod ceny a doručení po restartu. | Připojený soubor chybí ve vstupu, nový partial soubor obaluje původní rozhodování nebo zápis spustí účtovaný pokus. |
| SB11–12 | Ověření dat a čísel druhým výpočtem, odčerpání, čistá instalace, převzatá DB, návrat a nezávislé zopakování kritických důkazů. | Nejasná verze artefaktu, přepis výsledku po opakování, chybějící záporný test nebo důkaz na jiném kandidátovi. |

## Odchod z každé etapy

1. Porovnat skutečné zdroje a graf před a po změně. U převodu odpovědnosti uvést zmenšení původního typu nebo doklad, že už pouze předává. Žádná nová část partial jako náhrada oddělení. Znovu vytvořit přímé testy extrahovaného typu bez celého hostu.
2. Doložit pozitivní i záporné chování, ověřit spotřebitele a znovu načíst uložený stav. Při opravě testů či chráněné změně provést [portability-static](../../../../docs/testing.md#portability-static-gate) včetně nových i zastaralých nálezů, po úpravách opakovat a skončit v režimu vynucení bez `--write-baseline`. Žádné mechanické schválení odchylky.
3. Uvolnit vlastní dočasné zdroje, zachovat pouze potřebný doklad, ověřit čistotu a rozhodnout o každém následníkovi. Zapsat do [zprávy](../reviews/01-execution-report.md). Uživatelská cesta vyžaduje viditelný efekt na desktopu a korelaci s přenosem. O změně návrhu informovat před postupem dál.
4. Při změně sdílených typů po uzavření zopakovat dotčené kroky. Před SB12 provést nezávislou revizi výsledného souboru změn a přezkoumat i méně používané vstupy a chybové cesty.
