# Závislosti a jejich směr

**Doplnění pro výstupy a cenu.** Obsah zadržený do posouzení nesmí projít přes zapisovatele Detailed, veřejné události ani nástroj. Na hranici přenosu oddělit spotřebu a stav od čitelného obsahu. Vyhodnocení politiky získat přes kompozici, bez přímé závislosti ovladačů na Prompts. Identitu předání předávat jako údaj, ne jako zpětný odkaz na živý runtime. Historie i Usage nesmějí znovu volat transport. Při výstupním posouzení na témže zařízení nejprve ukončit původní fyzickou práci a ponechat jen omezenou rezervaci odpovědi. Pokud protokol neumí takový přechod, nepovolit na něm vynucení nad celkem.

Šipka vyjadřuje směr závislosti. Graf je záměrně omezen na řešené hranice. Nezobrazuje každou tranzitivní referenci řešení.

```mermaid
flowchart TD
    Web["Web a kompozice"] --> Prompts
    Web --> Runtime["Llm.ProviderRuntime"]
    Prompts --> Contracts["Prompts.Contracts a SharedKernel"]
    Prompts --> Persistence["PromptsDbContext v modulu"]
    Runtime --> Ports["Llm.Abstractions"]
    Runtime --> Providers
    Voice --> Providers
    Maf --> Providers
    Providers --> ProviderPipelines
    ProviderPipelines --> Models
    Ports --> Models
    Ports --> History["ProviderHistory.Abstractions"]
```

- **Dnes.** Aplikační adaptér ve Web spojuje sondu Decision a runtime. Modul Prompts má perzistenci a závislosti pro UI. Nemá vlastnit systém přenosů. Omezení se dnes skládají na více místech bez nutnosti projektového cyklu.
- **Po změně.** Zachovat směr. Neutralitu zajistí smlouva kontroly v existující nižší vrstvě. Volající připojí ověřitelný kontext k pokusu. Konkrétní ověření politiky zůstane u aplikačního vlastníka přes registraci v hostu. Do Models nepatří pravidla, EF ani typy UI. Přes projektovou hranici nepřenášet uložený DbContext ani scoped delegát.
- **CPU Similarity.** Přes existující kompozici Web napojit úzkou smlouvu pro předání dávky výpočtu z modulu, pokud ji současná sonda neumí reprezentovat. Vstup poskytne skupinu a identitu metody. Stabilně registrovaný vykonavatel po přidělení zavolá čistý výpočet Prompts. Výsledky vázat na ID. Nevytvářet vlastní frontu v Prompts ani odkaz z ProviderPipelines do Prompts. Skalární cesta používá tutéž funkci.
- **Zakázané směry.** Providers, Voice, Maf ani ProviderPipelines nesmějí importovat Prompts či Web. Prompts nesmí kvůli dávkám získat přímý odkaz na konkrétní provider. Nenechat interní kontrolu odchozího detektoru rekurzivně spouštět stejnou kontrolu. Při obsazení zdroje nečekat na jiné získání stejného zdroje.
- **Důkaz.** Porovnat reference projektů, graf volání, cesty konstrukce a cykly před a po změně. Provést sestavení hostu i test DI. Pokud hranici nelze dodržet bez nové smlouvy, nejprve upravit plán a odůvodnit umístění. Neschovávat cyklus do dynamického vyhledání služby.
