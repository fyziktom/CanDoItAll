# Dopady změn na jednotlivé vlastníky

Výchozí stav je v [inventáři](00-csharp-current-state-inventory.md). Srovnání na pracovní větvi nad `12d786fc4` bylo pořízeno po první úpravě předání výsledku. Snímky CodeAnalytics vznikly s vynuceným obnovením jednotlivých projektů, se zapnutým přehledem DI a rizik. Počet diagnostik se týká načtení projektu. Poslední doplnění měření CPU fronty, výběru účtovaných operací a opakování autorizace po ověření profilu je nutné posuzovat i z rozdílu proti základu.

| Projekt | Snímek | Dokumenty | Typy | Členy | Diagnostiky |
|---|---|---:|---:|---:|---:|
| CanDoItAll.AgentFramework.Providers | `snap-20261222233739-0bee923a` | 42 | 133 | 803 | 0 |
| CanDoItAll.AgentFramework.ProviderPipelines | `snap-20261222233728-cdad5f36` | 5 | 9 | 66 | 0 |
| CanDoItAll.AgentFramework.Llm.ProviderRuntime | `snap-20261222233718-c8bb53e0` | 10 | 9 | 70 | 0 |
| CanDoItAll.Modules.Prompts | `snap-20261222233704-b4c03487` | 53 | 170 | 1154 | 0 |

## Komu patří přenos

- [Handle](../../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderRuntimeContracts.cs) rozlišuje pokus a veřejnou korelaci. Vyhrazené místo přechází u relay na předané tělo. Opuštěné tělo zavírá runtime. Přerušení čtení klientem neopravňuje k předčasnému přidělení zdroje.
- [Pool](../../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderRuntimePool.cs) spravuje dostupnost generací, [ověření profilu Decision](../../../../src/MAF/Common/CanDoItAll.AgentFramework.Llm.ProviderRuntime/ProviderBackedDecisionInvocationAdapter.cs) zachovává kontrolu po čekání. Editor poskytovatele musí při další změně uchovat vazby `decisionModels`. Oprávnění místního modelu je vázáno na adresu a protokol.
- [Brána](../../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderDispatchLaneGate.cs) nahradila samostatnou `DecisionDispatchCapacity`. V jedné instanci je výchozí strop 64 aktivních a čekajících položek dohromady, nejvýše 16 u jednoho cíle. Menší deklarovaná hloubka má přednost. Lokální smyčka používá port a společné jméno pro aliasy. Lokální zdroj respektuje i nejpřísnější aktivní limit. Při trvajícím souběhu mají po třech interaktivních přiděleních přednost způsobilé požadavky na pozadí. Skutečná deklarovaná šířka dávky nezvyšuje počet paralelních přenosů.
- [Dávkování](../../../../src/MAF/Common/CanDoItAll.AgentFramework.ProviderPipelines/ProviderLocalBatchDispatcher.cs) porovnává i vykonavatele. Přenos má vlastní zrušení a páruje kompletní množinu odpovědí před vydáním první. Při tlaku na limit klíčů odebírá výhradně neaktivní pracovníky. Během zpracování výběru se aplikační kód nevolá pod zámkem. Vícevstupový testovací protokol neslouží jako deklarace schopnosti síťového klienta. U chatu ani nativních Decision nevzniká umělé čekání na další prompt.
- [Podobnost](../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptSimilarityQueue.cs) může pro povolený rozsah projít stejný lokální index jednou. Řádky mají nezávislé příznaky, tokeny a návratové hodnoty. Do jiné skupiny nevstupuje text, účetní klíč ani delegát prvního volajícího. Galerie ponechává vlastní výběr pozic podle potvrzeného rozpočtu.

## Co může administrátor vyčíst

V otevřeném okně správy vrací `GET /api/prompt-firewall/observations/{inspectionId}/effects` omezenou historii jedné kontroly. Přístup se ověřuje před čtením i po něm. Dvě pravidla s jednou sdílenou sondou mají jedinou účtovanou operaci. Simulace má vlastní druh účinku. Pro účtování se používá unikátní operace a měna. Potvrzené neodeslání je bez ceny, neznámá cena zůstane v počtu neoceněných operací. Součet je odhad v dané měně. Součet se nepřičítá k historii poskytovatele podruhé.

| Poslední známý stav | Význam pro provoz |
|---|---|
| `Prepared` bez výsledku | Stav přenosu není známý. Ověřit u vlastníka operace. Nevytvářet náhradní placený pokus. |
| `Settled` | Výsledek sondy. Jeho použití popisují samostatné záznamy pravidel. |
| `Suppressed` | Cíl mohl spotřebovat prostředky. Výsledek se nepředal k vydání. |
| `ReleaseAuthorized` | Souhlas s vydáním. Pokud chybí další záznam, výsledek zápisu je neznámý. |
| `ReleaseWithdrawn` | Poslední kontrola před zápisem již výsledek nepovolila. |
| `WriteInterrupted` | Výsledek mohl odejít částečně. Nepředpokládat nulové vydání. |
| `ResponseWritten` | Zápis HTTP odpovědi na serveru doběhl. Převzetí klientem vyžaduje jiný důkaz. |

Živé cílové účinky v tomto přehledu mají prozatím pokrytí u přímého HTTP Decision. U ostatních kanálů je potřeba číst provozní historii příslušného vlastníka. Žádný režim této verze nezavádí všeobecnou obsahovou kontrolu odpovědí. Neznámá pole směru v pravidle či nové politiky server musí odmítnout. U původních povolených vstupů platí původní pravidla pro výstup. Detailní omezení zachycuje [revize](../reviews/02-security-check.md).
