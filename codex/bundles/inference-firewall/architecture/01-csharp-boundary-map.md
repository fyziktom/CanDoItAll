# Kdo co vlastní

**Po poslední revizi.** Stav životnosti pokusu vlastní Providers. Účetní důkaz předání a jeho vazby rozšiřují stávající historii, autoritativní rozpočet zůstává u konkrétního plátce. Přehled Usage čte potvrzené příspěvky. Prompts vlastní výklad výsledku inspekce. Vlastník příjemce uplatní jeho rozhodnutí ještě před vydáním či akcí. Žádný z těchto čtenářů nesmí sám spouštět náhradní inferenci kvůli chybě úložiště. Přesná rozhraní odpovědností a přímá měření jsou v [M01–M08](05-isolation-and-measurement.md).

Pracovní názvy nových typů určují význam. Při realizaci přednostně upravit existující typy. Začít bez nového projektu. Rozhraní přidat pouze pro skutečnou výměnu implementace nebo hranici vlastníků.

| Etapa a místo | Vstup a výstup | Co změnit nebo odstranit |
|---|---|---|
| SB02 · AgentFramework.Models a Providers | Identita AttemptId, stav doručení a kontrola DispatchAuthorization. ProviderRuntimeHandle váže výsledek na konkrétní čekající pokus. | Zrušit dokončování podle samotné korelace a výchozí vytváření samostatné brány. Zachovat veřejnou korelaci jako údaj pro volajícího. |
| SB02–03 · Llm.ProviderRuntime, Maf, Voice a Providers | Adaptér získá verzi profilu. Výpůjčka runtime s odpovědí přechází až k poslednímu čtenáři. | Sjednotit ověření napříč pokusy, přesunout rozhodnutí o opakování z překrývajících se vrstev. Profil relay neukládat do základní konfigurace. |
| SB03 · ProviderManagement | Konkrétní model, operace, oprávnění a účinná vazba → povolené schopnosti. | Odstranit plošné přidělování schopností všem modelům a závislost kontroly na ztracené projekci. |
| SB04–05 · ProviderPipelines | Čistá funkce nad připravenými položkami, kredity, limity a časem → výběr, důvod a nejbližší probuzení. | Vyčlenit z ProviderLocalBatchDispatcher. Odstranit původní samostatnou frontu, opakované čekání, první delegát i úlohy bez dohledu. |
| SB04–05 · Providers | ExecutionResourceKey a BatchCompatibilityKey, kapacitní evidence, řízené spuštění vybraných pokusů. | Jedna instance pro fyzický zdroj v rámci hostu. Zrušit převzaté části obou starých limitů a duplicitní vstupy přes MAF. Zachovat oddělenou identitu offline úlohy. |
| SB06 · Prompts a persistence | PromptPolicySnapshot, výběr pravidel, koordinace publikace, PromptInspectionPermit a povinný audit. | PromptFirewall ponechat jako krátkou koordinaci. Přesunout čtení a platnost mimo výpočet. PromptsDbContext je jediným místním vlastníkem perzistence pravidel. |
| SB07 · Prompts a PromptSemantics | Čistá funkce nad verzí metody a vstupem → výsledek metody. Oddělená funkce nad výsledkem a mezemi → verdikt a eskalace. | Odstranit druhou interpretaci z Galerie. Model a otázku načíst přes omezenou cache. Ponechat doménová rozhodnutí procesům a workflow. |
| SB08–09 · aplikace vstupu, chat, Voice a média | Ověřená identita operace, původ, konečná těla a verze příloh → konkrétní povolený účinek. | Sdílet kontrolu předání, zachovat doménovou přípravu. Odstranit oddělenou kontrolu před trvalým převzetím chatu a slepé spoléhání na JSON. |
| SB10 · Prompts a Web | Samostatný typ v Prompts pro přechod pozice a pro přechod vzdálené úlohy. Adaptér Web sestaví jen schválenou operaci. | Odstranit stavový automat z dosavadních částí PromptExperiments. V WebPromptExperimentInvoker nenechat druhou definici politiky ani obnovy. |
| SB11–12 · Galerie a ověření | Verze dat, výsledky a předem určené náklady → tabulka metrik. Samostatný kontrolní výpočet v testech. | Nezasahovat do oprávnění ani nenabízet automatické zapnutí na základě skóre. |

**Životnost.** Sdílená kapacita přísluší hostu, registrace konkrétního výpočtu žije se svou konfigurací. Stav účtu a oprávnění nese explicitní neměnný kontext. Každý pracovník si otevírá vlastní krátký scope a kontext DB. Zánik HTTP požadavku nezruší odpovědnost za již zahájený účinek. Žádný další soubor partial jako konečná hranice odpovědnosti.
