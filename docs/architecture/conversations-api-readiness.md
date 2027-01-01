# Ověření API soukromých konverzací

[Kontrakt pro klienty](../private-conversation-api.md) popisuje všech 14 operací včetně obnovy odběru změn. Při nasazení ověřte zvlášť přístup ke schránce, práci s obsahem příloh a zápis do projektu. Každý z těchto kroků vyžaduje vlastní oprávnění.

## Které rozhraní použít

| Záměr | Vstup a hranice přístupu |
| --- | --- |
| Číst zprávy a spravovat členství | Sdílený host mapuje `/api/collaboration` v `SharedWebEndpoints.MapSharedWeb`. Uživatelský bearer token musí mít konkrétní oprávnění k operaci. `IPrivateConversations` ověřuje přístup ke konkrétní konverzaci. |
| Rozlišit zprávu agenta, soubor a text | `fromAgent` označuje odpověď agenta. `hasAttachment` označuje nahraný soubor. Klient nedostane jeho obsah ani odkaz ke stažení. Události nesou identifikátory zpráv a stav členství bez textu zpráv. |
| Zpracovat obsah workflow | Na stránce `/conversations` otevřete nástroj pro souhrn, vyberte rozsah a soubory a zkontrolujte náhled vstupu. Před spuštěním aplikace znovu ověří zdroj i vybrané soubory. Zkontrolujte návrh souhrnu a úkolů před zápisem do zvoleného projektu. |
| Ověřit výsledek | V Project Structure otevřete cílový uzel, ověřte text souhrnu, úkoly a použité podklady. Sdílený klient s právem číst daný projekt může číst jeho úkoly přes `GET /api/team/projects/{id}/{lifetime}/tasks`. |

Soukromé API nemá příkaz ke spuštění workflow ani k zápisu do Project Structure. Obecná rozhraní `/api/llm-conversations` a `/api/workflows` patří na jiný host. Identifikátor soukromého vlákna nelze použít jako identifikátor Simple Chatu.

## Kontrola před vydáním

Použijte izolovaný sdílený host a syntetické účty podle [testovacího postupu](../testing.md#collaboration-ui-slice). Do záznamu ukládejte stavové kódy a výsledky kontrol bez tokenů, soukromých zpráv a obsahu příloh.

1. Ověřte nastavení hostu a přesná oprávnění podle kontraktu. S oprávněním ke čtení načtěte `GET /api/collaboration/openapi/v1.json`, pokud je povolený OpenAPI. Zkontrolujte popisy operací, vstupů i odpovědí a požadavky na přihlášení. Na osobním hostu musí stejná cesta vrátit 404.
2. Založte skupinu a odešlete zprávu před přijetím běžné pozvánky. Příjemce ji nesmí vidět ani po přijetí. Otevřete odběr, odešlete další zprávu a odeberte člena. Odběr se musí uzavřít.
3. Nahrajte soubor přes prohlížeč a pošlete stejný název jako text přes API. Pozvěte člena znovu s `includeHistory`. Před přijetím ověřte příznak v pozvánce a zamítnutí přístupu ke zprávám. Po přijetí ověřte dvě odlišné hodnoty `hasAttachment` a absenci obsahu souboru v JSON.
4. Odešlete potvrzení přečtení se starým identifikátorem členství. Očekávejte 404 a nezměněný počet nepřečtených zpráv. Opakujte se současným členstvím a ověřte posun hranice čtení.
5. Pro kontrolu workflow vložte do souboru rozlišovací údaj, který se nevyskytuje v názvu ani v konverzaci. Ověřte jej v náhledu, výsledném návrhu a uloženém souhrnu po znovuotevření projektu. Úspěšný přenos zpráv přes HTTP sám o sobě tento krok neověří.

První čtyři kontroly pokrývají `ConversationApiScopeTests`, `PrivateConversationTests` a `SharedWorkspaceBrowserTests.Private_conversation_api_`. Práci se soubory v prohlížeči ověřuje také `Private_chat_files_are_scanned_previewed_and_downloaded_without_a_project`. Výsledek kontroly workflow zaznamenejte samostatně s použitým zdrojem a cílem.
