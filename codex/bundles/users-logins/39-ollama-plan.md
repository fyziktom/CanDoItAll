# Kontrola před sloučením s lokálním poskytovatelem

Výchozí stav 18. 12. 2026. Navazuje na [výsledky předání](38-transfer-closure-results.md). Všechny vstupy pro nové běhy jsou syntetické. Osobní instalace na 5251 a týmová na 5252 zůstanou oddělené. Instanci 5032 neměnit.

| Příběh | Důkaz | Negativní kontrola |
|---|---|---|
| Správce nasadí aktuální sestavení, poté uživatel otevře starší projekty. | Ověřená záloha obou DB, stav migrací, kontrola TLS z osobní služby, skutečné ClamAV, zachování dat. | Osobní host nesmí vyžadovat firemní login. Cookie nepovoluje placené operace. |
| Autor odevzdá projekt s dřívějším použitím publikovaného modelu. | Přístup jen k jednomu vydavateli, potvrzení otisku, dvě kontroly souboru, nové ID a souhrn před a po. | Bez mapování nepřipsat cenu. Skutečná nulová cena musí zůstat odlišitelná od neznámé. |
| Správce přenese proces s dalšími závislostmi. | Ověřit podproces, import a spouštěč, zachování původní definice a stav po opakování. | Nevytvářet automaticky aktivní spouštěče ani nespojovat podle názvu. Ověřit chybějící vazbu a zákaz postranních účinků. |
| Vývojář ověří kandidáta. | Sestavení, cílené testy, statické kontroly, celá CI pro finální development SHA. | Bez merge, vydání ani změn main. |
| Uživatel pracuje s Ollamou. | Měřit rychlost zvlášť pro čtení a odpověď, rezervu paměti, skutečné počty tokenů, chladný a zahřátý model. Uložit Modelfile a vyzkoušet plovoucí chat a workflow přímo i přes týmového poskytovatele. | Porovnat deklarované a opravdu načtené okno. Pro dlouhé vstupy zkontrolovat začátek i konec, upozornění na zkrácení, žádnou náhradu OpenAI. |

Revize doplnila oddělení synchronizace katalogu a skutečného volání, ověření identity modelu v historii, odlišení zatížení GPU a doby načtení. Limit paměti se zkouší po krocích při zachování funkční pracovní stanice. Zátěžové běhy mají vlastní časový limit.
