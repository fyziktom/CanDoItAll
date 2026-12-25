# Jedno připojení pro více druhů inference

**Třetí revize k rozhodnutí · 24. 12. 2026 · větev `feature/unified-inference-providers` z `development` na `8da0b798c`**

Zatím jde o návrh. [Dnešní hlas a průvodce aktualizací](../provider-model-lifecycle/07-overeni.md) zůstávají beze změny. Český přepis a přehrání prošly i ruční zkouškou. Zkouška jednoho agenta ale neprověřila souběh dvou různých poskytovatelů ani sdílení hlasu mezi instancemi.

## Rozhodnutí v kostce

**V Providers uživatel jednou nastaví připojení a určí, čemu důvěřuje. Povolí konkrétní služby a jejich modely. V agentovi, workflow a dalších editorech potom vybírá z téže nabídky omezené na danou operaci a svá práva.** Stejná pravidla platí pro API, nástroje, úlohy na pozadí a druhou instanci.

Prioritou jsou **obrázky a hlas**. Analýza, tvorba i úprava obrázků mají samostatná povolení. Přepis souboru, živý přepis, předčítání přes HTTP a syntéza Realtime se nastavují nezávisle. Stejný model může podporovat více operací, každou s vlastními omezeními.

### Privátní, lokální a dostupné

| Údaj | Význam | Příklad |
|---|---|---|
| **Privátní** | Oprávněný uživatel službě důvěřuje. U importu může převzít označení vydavatele. | Firemní účet u cloudového výrobce se sjednanými podmínkami. |
| **Lokální** | Výpočet této operace probíhá na hardwaru konkrétního hostitele aplikace. | Whisper běžící na stejném stroji jako aplikace. |
| **Bez internetu** | Ověřené provedení včetně závislostí nepotřebuje přístup k internetu. | Firemní GPU server v dostupné LAN s připravenými vahami. |
| **Nyní připraveno** | Pro konkrétní operaci, model a případně hlas či šablonu existuje čerstvé potvrzení použitelnosti. | Přepis funguje, zatímco vybraný hlas na stejném serveru chybí. |

Při známkách výpadku navrhuji nabídnout **Zobrazit jen dostupné na tomto hostiteli** a **Zahrnout i služby v síti bez internetu**. Aplikace nepřepne příjemce, nezmění agenta ani sama nespustí testovací inferenci. Podrobnosti a scénáře s výpadkem jsou v [návrhu lokality a dostupnosti](09-lokalita-a-dostupnost.md).

## Co se uživateli nabídne

Příklad jednoho pracovního prostoru. Každý řádek je jedno připojení. U každého lze zúžit výběr na konkrétní modely a povolit jen část služeb.

| Připojení | Důvěra v této instanci | Co uživatel povolil | Kde se objeví |
|---|---|---|---|
| Firemní brána ze sdílené instance | Privátní, převzato | Chat a generování obrázků | Textový model agenta, obrázkový nástroj, odpovídající kroky workflow |
| Vlastní Whisper | Privátní | Přepis nahrávky (STT) | Mikrofon po zastavení a přepis souboru |
| Vlastní Piper | Privátní | Předčítání (TTS) | Výstup hlasu, včetně volby českého hlasu |
| OpenAI, jeden účet a klíč | Externí | Chat, rozhodování, analýza a tvorba obrázků, živý přepis a syntéza | Všechny odpovídající volby mimo omezení Pouze privátní |
| Druhý účet OpenAI se schválenými smluvními podmínkami | Privátní | Jen analýza obrázku | Místa pro analýzu včetně agentů s omezením Pouze privátní. Vyžaduje internet. |

**Interní zápisy** mohou využívat Whisper, chat firemní brány a Piper. **Jazykový asistent** může současně používat jeden účet OpenAI pro všechny tři úlohy. **Tlumočník** může přepisovat přes Whisper a odesílat přepis do externího chatu po potvrzení. Výběr hlasu u jednoho agenta nezmění výchozí profil ani otevřenou konverzaci druhého.

```mermaid
flowchart LR
    D["Přímé připojení a ovladače"] --> N["Nabídka služeb a modelů"]
    S["Zdrojová instance"] --> P["Povolená publikace pro daný účet"]
    P --> N
    N --> E["Místní výběr služeb a důvěry"]
    E --> Q["Operace, oprávnění a pravidla použití"]
    Q --> A["Agent a chat"]
    Q --> W["Workflow, proces a nástroje"]
    Q --> H["HTTP API"]
    A --> R["Opakovaná kontrola před voláním"]
    W --> R
    H --> R
    R --> L["Přímý ovladač"]
    R --> B["Ověření a provedení na zdrojové instanci"]
```

Diagram ukazuje postup výběru. U importu drží skutečný klíč zdrojová instance. Synchronizace nemůže povolit další službu ani přepsat místní volbu. Při dědění aktualizuje výslednou důvěru podle vydavatele.

## Podklady k revizi

| Dokument | Na co se zaměřit |
|---|---|
| [1. Dnešní stav a rizika](01-analyza.md) | Vazba důvěry na ceny a Realtime, účel profilu, katalogy, současný hlas a rizika souběhu. |
| [2. Průchod uživatele](02-ovladani.md) | Přidání poskytovatele, výběr modelů, sdílení, nastavení agenta a práce s chybou. |
| [3. Cílová architektura](03-architektura.md) | Vlastnictví, operace, důvěra, technická kompatibilita, rozhodnutí serveru a oprávnění. |
| [4. Pořadí práce a převod instalací](04-plan.md) | Závislosti, bezpečný přechod, obnova a podmínky sloučení větve. |
| [5. HTTP API a kompatibilita klientů](05-api.md) | Dnešní veřejná rozhraní, nové možnosti a ochrana starších klientů. |
| [6. Dvě instance](06-sdileni.md) | Publikace, připojení zdroje, omezení importu, provedení, odebrání přístupu a náklady. |
| [7. Testovací plán](07-testovani.md) | Scénáře, důkazy, obě platformy, reálné služby i cíle, které nesmějí obdržet žádná data. |
| [8. Mapa spotřebitelů](08-spotrebitele.md) | Místa mimo hlavní editor, automatické náhrady, historické běhy a vazby mezi moduly. |
| [9. Lokalita a dostupnost](09-lokalita-a-dostupnost.md) | Lokální hardware, LAN, výpadek internetu, změna stavu, ověření modelu a samostatná použitelnost hlasu a obrázků. |

## Proč změnit i současné datové vazby

| Zvažovaná varianta | Důsledek |
|---|---|
| Přesunout dnešní Voice do Providers | Zůstane pouze jedna společná volba pro všechny agenty. |
| Vytvořit samostatný profil pro každou funkci | Klíč, nastavení účtu a pravidla sdílení by se opakovaly. Přechod mezi službami jednoho účtu by vyžadoval vazby mezi profily. |
| Přidat více příznaků k dosavadnímu účelu profilu | Chybí rozlišení schopností jednotlivých modelů, omezení publikace a konkrétního přidělení. |
| **Připojení s povolenými službami a výběrem podle operace** | Jeden vlastník klíče a důvěry, přesná oprávnění po službách a stejný výběr v UI i API. Vyžaduje postupný převod dnešních vazeb a verzování sdílení. |

## Rozhodnutí před implementací

| Otázka | Doporučení |
|---|---|
| Kdo určuje důvěru? | Oprávněný správce konkrétního připojení. U importu správce může převzít označení vydavatele nebo vybrat Privátní či Externí. V samostatné instalaci tuto roli zastává uživatel. |
| Co předvolit? | U Ollamy a ComfyUI ponechat Privátní jako změnitelný výchozí stav i mimo localhost. Každý jiný účet lze označit stejně. |
| Jak pracovat s Local? | Zobrazit ho u konkrétní operace a modelu podle skutečného nasazení. Oddělit ho od důvěry, připojení k internetu a stávajícího požadavku na lokální rozhodování. |
| K čemu se důvěra vztahuje? | Na jedno připojení včetně vědomě povolených služeb. Pro různé hranice důvěry vytvořit oddělená připojení nebo publikace. |
| Co znamená výpis modelů? | Je podkladem pro výběr. Zachovat ruční ID pro služby bez katalogu. Změna cen ani synchronizace nesmí povolit novou operaci. |
| Kam přesunout Voice? | Technické služby a zkoušky do Providers. Vlastní volba u agenta. Výchozí hodnoty u pracovního prostoru. Staré odkazy zůstanou funkční. |
| Co udělat se současnými účty? | Zachovat identity, klíče, omezení a platné vazby. Neslučovat podle URL ani automaticky nezapínat omezený režim. |
| Kdy je hotovo? | Po sjednocení přímých i sdílených služeb, API a stávajících spotřebitelů včetně skutečných zkoušek. Dva fungující hlasoví agenti jsou průběžný milník. |

**Rozsah pro schválení.** Počítám s přepisem a syntézou přes HTTP i Realtime, chatem, rozhodováním, analýzou, tvorbou a úpravou obrázků včetně oprávněného sdílení. Nové kroky pro zpracování zvukových souborů ve workflow navrhuji jako samostatnou část. Video je výslovně mimo současnou implementaci. Při návrhu smluv počítat s dlouhotrvajícími úlohami, jejich zrušením a vyzvednutím artefaktů. Realizace čeká na revizi tohoto návrhu.
