# Otevřená rozhodnutí a rizika

## Assumptions

- Audit aktivity, cen a výsledků používá minimální metadata. Ukládání těla do bezpečnostního auditu nepatří do zadání. Obsahová kontrola výstupu je samostatná volba dle [kapitoly 21](../../../../docs/architecture/decision-models-prompt-firewall/21-output-control.md). Při vynucení nad celkem nelze zároveň slíbit okamžité vydávání jeho částí. Před SB06 stanovit podporované účely a schopnosti včetně případného odmítnutí.
- Rozhodnutí o rozdělení ceny vyžaduje doloženou smlouvu poskytovatele a identitu plátce. Nezávislé rozpočty bez doložitelného rozpadu nepouštějí společný placený přenos. Pravidla uchování, čtení a vývozů určit pro konkrétní instalaci před aktivací.
- Úplnost inventáře se musí ověřovat při sestavení nad skutečně aktivními moduly a protokoly. Návrh vznikl ze statického čtení, nedokládá dosažitelnost nebo aktivaci každé trasy.

- Stávající ovladače živého chatu a Decision považujeme do důkazu opaku za jednotlivé. Zapojení skutečného podporovaného víceřádkového protokolu je podmínkou tvrzení o produkčním slučování na daném cíli. První měřitelný společný výpočet uvnitř aplikace je Similarity.
- Pro pilot zachovat jeden protokol politiky i na jednom hostu. OFF je platně potvrzené vypnutí. Pokud místní oprávnění k obsluze vyprší, nelze slíbit zároveň pokračování odpojeného hostu a okamžité účinné zapnutí jinde. Provozovatel musí před SB06 potvrdit podmínky dostupnosti.
- U čistého Observe navrhujeme pokračování při výpadku samotného měření a samostatný signál ztráty. Smíšený režim nesmí obejít povinnou evidenci. Potvrdit změnu před vydáním.
- Nová působiště v [inventáři](../inventories/01-scope-inventory.md) a automatické odeslání hlasu pouze při stále prázdném nezměněném konceptu bez příloh představují produktová rozhodnutí před SB08 a SB09.
- 20 ms v T01 je řízený test. Provozní okno, příděly, tolerance omylů a termíny pro kanály určit na kalibraci a zaznamenat před finálním měřením.

## Critical Path Risks

- Nesprávně deklarovaný fyzický zdroj násobí kapacitu přes profily. Změřit a schválit mapu aliasů, neumožnit automatické navyšování dalších replik.
- Bez potvrzení odstavení staré verze nelze uzavřít publikaci. Výpadek řízení řešit jako přerušený přechod a doložit obnovu poslední účinné epochy.
- Nedělitelná odpověď může zdržet celou skupinu. Omezit velikost a délkové rozdíly podle měření. U jediné GPU nelze garantovat zahájení A před koncem již běžícího B.
- Neznámé doručení nelze proměnit v bezpečný pokus. Vlastník rozpočtu drží rezervaci a provádí dohledání stavu bez druhého účtovaného volání.

## Validation Risks

- Stejný kód pro výpočet i očekávání skryje chybu. Použít ručně odvozené tabulky, nezávislou stopu transportu a přepočet nad surovými počty.
- Vyřazování odmítnutých vstupů, teplý model, jediný účet a příliš malý vzorek zkreslují výsledky. Povinná je celá bilance a přiznaná nejistota.
- Bez dostupného skutečného hardwaru, reprezentativních dat a oprávnění k měření nelze uzavřít kvalifikaci příslušného profilu. Nezískávat produkční obsah jako výchozí testovací sadu.

## Reopen Triggers

- Změna smlouvy transportu, generace modelu, pověření či verze SDK znovu otevírá SB02–SB05 a dotčené výsledky SB11.
- Změna oprávnění, dat, pravidel, prahů, kanálu nebo migračního postupu znovu otevírá příslušné části SB06–SB12.
- Změna testovacího filtru, limitu nebo sestavení po neúspěchu vyžaduje uchovat první výsledek a zopakovat porovnání s kontrolou.
