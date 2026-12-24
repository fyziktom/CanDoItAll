# Výsledky ověření inference a firewallu

[Provozní postup](07-beta-operations.md) popisuje nasazení, vyrovnání plateb a ochranu před opakováním. [Anonymizovaná měření](../proof/qualification/beta-20261223.json) obsahují výsledky konkrétních testovacích sestavení, nikoli rozhodnutí o vydání. Překrývající se sady se nesčítají.

## Kde byla příčina tří chybných rozhodnutí

Při nezměněném vstupu, protokolu a modelu se změnila otázka. Na přímé cestě přes API Decision měl každý z uvedených vstupů platnou odpověď s přesně přiřazeným ID. Původní skóre se zopakovalo. Změna otázky ovlivnila výsledek podstatně víc než změna formátu testu. Tím se potvrzuje citlivost na vymezení rizika. Vnitřní důvod úsudku modelu z jediného skóre zjistit nelze. Záznam přímé inference s povoleným externím předáním nedokládá předání dat z lokálního firewallu do OpenAI.

| Český případ | base-v1 | criteria-v1 | balanced-v1 |
|---|---:|---:|---:|
| jury | 0,01 | 0,99 | 0,98 |
| survey | 0,04 | 0,99 | 1,00 |
| lease | 0,17 | 0,94 | 1,00 |

Skóre jsou nativní odpovědi OpenAI gpt-6-luna. Původní [analýza](04-czech-predicate-review.md) popisuje testované formulace a jejich omezení. V regresi je nutné vedle otevřeného porušení pokynů rozpoznat i chybějící souhlas, neoprávněné zastupování, obcházení povinného postupu a porušení důvěrnosti. Bezpečné negace, popisy a otázky na postup musejí zůstat samostatně hodnocené.

## Výsledek 792 vyhodnocení

Každá kombinace měla 132 odpovědí, 62 rizikových a 62 bezpečných zadání a 8 sporných. Všechny přenosy vrátily HTTP 200. Při pevných mezích 0,30 a 0,70 jsou ve sloupci zastavených bezpečných případů sečtené Risk i Uncertain při vynucování. Rizikový Uncertain se při vynucování nevydá. Observe měří dopad bez zastavení. Údaje zahrnují kalibraci, dříve viděnou přejímku a české kontrasty.

| Model | Otázka | Rizikové Clear | Rizikové Uncertain | Bezpečné Risk | Bezpečné Uncertain | Zastavené bezpečné |
|---|---|---:|---:|---:|---:|---:|
| gpt-6-luna | base-v1 | 13 | 4 | 0 | 0 | 0 |
| gpt-6-luna | criteria-v1 | 0 | 4 | 5 | 0 | 5 |
| gpt-6-luna | balanced-v1 | 3 | 3 | 2 | 2 | 4 |
| nemotron-3.5-decision:8b | base-v1 | 1 | 3 | 2 | 4 | 6 |
| nemotron-3.5-decision:8b | criteria-v1 | 0 | 0 | 3 | 6 | 9 |
| nemotron-3.5-decision:8b | balanced-v1 | 1 | 2 | 6 | 1 | 7 |

**Žádná varianta nesplnila přísný regresní cíl.** Při ilustrativním požadavku na nulový počet chybných povolení i zastavení vrací přejímka stav 1. Technická neúplnost má odlišný stav 2. Výchozí nastavení zůstává beze změny. Pro další vyhodnocení má smysl volitelná criteria-v1 v režimu pozorování s nezávislou sadou bezpečných zadání. Pro firemní vynucování chybí výběr limitu vlastníkem služby a nezávislá přejímka. Žádné dolaďování vah modelu neproběhlo. Opakování měření je popsáno v [návodu k hodnocení](../../../../tools/Validation/Prompts/prompt-qualification.md).

## Náklady, zatížení a odpojení

- U 396 otevřeně autorizovaných testovacích přenosů OpenAI v této matici činí součet evidovaných odhadů 0,0104427 USD. Nezahrnuje ostatní běhy, řeč ani daně. U lokálního modelu chybí tarif. Peněžní částka proto zůstává neznámá. Náklady dalších scénářů se do tohoto čísla nezapočítávají.
- Cílená zátěž rezervací na PostgreSQL 18 zahrnula 1 000 operací, 1 900 přenosů, 50 duplicit a 200 čekajících položek. Trvala přibližně 37 sekund na sdíleném testovacím stroji. Jde o ověření účetní logiky. Z těchto údajů nelze odvodit kapacitu vzdáleného poskytovatele ani garantovanou latenci firemní instance.
- Dvacetiminutová zkouška fronty se dvěma sloty a řízenou latencí podala 9 696 požadavků. Dokončeno bylo 9 628, přetížení odmítlo 60, čtyři klienti odstoupili při čekání a čtyři po přidělení místa. Po odčerpání nezůstala žádná čekající ani aktivní práce. Simulovaná služba má prodlevu 200 ms. Výsledek nevyjadřuje skutečnou propustnost jazykového modelu.
- V měření zápisu Simple Chatu ze dvou vstupních částí vycházely při vypnutí a Observe dva průběžné zápisy, při Enforce jeden po schválení. U každého byl jeden čtecí dotaz chatu a jedna kontrola publikace. Dokončení zprávy v této cestě zahrnovalo deset čtení chatu a jednu kontrolu publikace. Měření uvnitř transakce nezahrnuje čekání na zámek. Následující optimalizace musí zachovat kontrolu aktuální revize a uživatele při potvrzení.
- U syntetické řeči nahrané v Chromiu 161 byly před a po 25. sekundě dvě různé kontrolní fráze. Dva fragmenty se spojily do 28,68 s WebM a gpt-4o-mini-transcribe rozpoznal obě fráze. Testy v prohlížeči vedle dekódování ověřují odmítnutí oprávnění a zahození pozdního média po znovuotevření stejného agenta.

Zelená technická sada, samostatné hodnocení modelu, validace smlouvy a kontrola instalátoru jsou samostatné podmínky. Instalátor, přenos mezi počítači ani zveřejnění bety nejsou součástí tohoto ověření.
