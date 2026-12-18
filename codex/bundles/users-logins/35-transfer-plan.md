# Ověření předání práce mezi osobní instalací a týmem

Výchozí revize 38d04d01b s rozpracovanými změnami popsanými v [protokolu 34](34-sbaleno.md). Smyslem je doložit výsledek v cíli a účetnictví nad skutečnými požadavky. Lokální práce během posouzení pokračuje.

## Nejdříve uzavřít předchozí scénáře

| ID | Akce v rozhraní | Nezávislá kontrola |
| --- | --- | --- |
| B1 | V 5032 připravit samostatnou malou offline aplikaci. Zkontrolovat verzi šablony, tým, složku a přijetí běhu. | Publikovaná verze, zápis do projektu, funkce po odpojení a po obnovení, počet pokusů a zásahů. |
| B2 | Vybrat běh s opakováním a požádat správce o rozpad ceny. | Porovnat jednotlivé pokusy a celkovou cenu. Chybějící ocenění se nikdy nesmí vykázat jako doložená nula. |
| B3 | Porovnat jeden souhlas, zbytek běhu a odebrání přiřazení mezi voláními. Změnit dovednost a zadat běžnou otázku. | V historii ověřit skutečnou vybranou verzi a poslední vykonaný nástroj. Dřívější souhlas nezastupuje aktuální povolení. |
| B4 | V CRM porovnat editaci, shodu jména, aktivity a obchodní příležitosti v běžné a omezené roli. | Ověřit opětovným otevřením a rozlišit chybějící operaci od omezení účtu. |

## Předání

| ID | Příběh | Kritérium |
| --- | --- | --- |
| T1 | Autor připraví projekt s úkoly, různými uzly, termíny a návaznostmi, případně s přílohou či osobou. | Rozsah musí být zřejmý před přenosem. Nepodporované části se nesmějí potichu ztratit. Změna po exportu nemění předanou verzi. |
| T2 | Vystavitel zadá adresáta, typ, název a otisk. Autor nahraje archiv, jiný účet zkusí otevřít pozvánku. | Ověřit odmítnutí cizího účtu, změny jediného bajtu, jiné definice, prošlé či odvolané pozvánky a opakovaného použití. |
| T3 | Vystavitel prověří shody, strukturu a soubory. Zkusí zamítnutí, změnu oprávnění, nedostupný skener a kladný nález. | Schválení je oddělené od vytvoření, zveřejnění a spuštění. Žádný zápis cíle při odmítnutí ani po zastaralém náhledu. |
| T4 | Schválený projekt předat pod novou identitou. Obnovit stránku, zopakovat operaci i ze dvou karet, přidat kolegu. | Ověřit obsah v portfoliu, na plátně a Ganttu. Právě jedna kopie. Žádná převzatá práva. |
| T5 | U workflow vybrat cílový model, vytvořit soukromý koncept a ověřit oprávnění ke spuštění. | Původní tajné údaje a vazby se nepřenášejí. Odlišit existenci konceptu od publikace. |
| T6 | Připravit šablonu agenta a proces. Ověřit instrukce, role, přiřazení, nástroje, přístup ke složkám a kolize. | Bez samovolné aktivace, oprávnění, přístupových údajů či startu. Zjevné omezení při nepodporovaném typu. |
| N1 | Z osobní instalace volat firemní model pro projekt A, projekt B a mimo projekt. Porovnat ID, účet, čas, měnu a cenu na straně vydavatele. | Rozhoduje evidence vydavatele. Obsah promptu, klíče ani ceny z archivu nejsou podkladem k přiřazení. |
| N2 | Vybrat dřívější požadavky předávajícího. Ověřit jinou identitu, stejná jména, opakované předání a neúplné ceny. | Maximálně jedno přiřazení požadavku. Viditelná volba bez přenosu ceny. Žádné nové účtování ani přesun cizích nákladů. |
| N3 | Po předání použít agenta nad cílovým projektem a otevřít přehled vedoucího. | Ověřit součet původních a následných výdajů, časový filtr, oddělení životností a absenci duplicit po restartu či úklidu karantény. |

## Revize před spuštěním

Po kontrole původního plánu `cf2c3c4e8` doplnit k N1–N3 tyto podmínky. Odkaz na projekt poskytuje klient. Nerozhoduje o přístupu ani jednoznačně neurčuje osobu. Samostatně prověřit spravovaný token, jméno vydavatele tokenu, neověřený původ a znovupoužitou identitu projektu. Příjemce musí vidět rozsah a cenu před rozhodnutím. Zařadit doběh po odeslání, úklid historie vydavatele a souběžné schválení dvou různých ticketů. Prověřit oprávnění vytvořit projekt zvlášť od oprávnění schválit archiv. Při neúspěchu ověřit stav také po novém přihlášení. Při B1 nepřepsat existující zadání, verzi ani publikaci.

## Prostředí a důkazy

Pro živé scénáře slouží Playwright MCP v oddělených kontextech. Testy hraničních stavů vyžadují navíc izolovanou PostgreSQL 18, synchronizaci souběhu a řízený skener. V protokolu oddělit skutečně provedené akce od automatických zkoušek a nepokrytých větví. Nezveřejňovat privátní archivy ani přístupové údaje. Před uzavřením znovu sestavit změněné části, ověřit registr vykreslování a celý statický sken.
