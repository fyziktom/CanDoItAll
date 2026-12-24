# Inventář před refaktoringem

Rozsah odpovídá kódu popsanému v [kap. 13](../../../../docs/architecture/decision-models-prompt-firewall/13-backend-review.md). Počty řádků jsou velikosti souborů včetně dalších typů. Počet parametrů konstruktoru ukazuje rozsah přímé spolupráce, sám nerozhoduje o rozdělení.

| Vlastník a místo | Stav a vazby | Co chybí pro průkazné ověření |
|---|---|---|
| [ProviderRuntimeContracts](../../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderRuntimeContracts.cs) · 544 řádků | ProviderRuntimeHandle má konstruktor se třemi závislostmi a kratší variantu se dvěma, která sama vytváří bránu. Čekající pokusy i jejich životnost uvnitř handle. | Souběh dokončení se stornem a opětovným použitím stejné korelace. Přímá konstrukce nesmí založit druhý limit. |
| [ProviderRuntimePool](../../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderRuntimePool.cs) · 107 | Dvě závislosti, úložiště a továrna. Změna otisku vede k výměně runtime. | Získání výpůjčky při souběžných projekcích a odvolání včetně těla streamu. |
| [ProviderDispatchLaneGate](../../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderDispatchLaneGate.cs) · 64, [DecisionDispatchCapacity](https://github.com/fyziktom/CanDoItAll/blob/3880f5c6dc879e439b140f3e5c4cf057b03424bf/src/MAF/Common/CanDoItAll.AgentFramework.Llm.ProviderRuntime/DecisionDispatchCapacity.cs) | První používá továrnu providera, druhá nezávisle omezuje host a endpoint. MAF má vlastní vstup. | Jediný fyzický strop při souběhu tříd, aliasů a replik. |
| [ProviderLocalBatchDispatcher](../../../../src/MAF/Common/CanDoItAll.AgentFramework.ProviderPipelines/ProviderLocalBatchDispatcher.cs) · 431 | Hub vytváří dispatcher v GetOrAdd s prvním vykonavatelem. Vlastní čekání na zápis, seskupení, čas i běh. | Expirace zápisu do plné fronty, kontext prvního uživatele, úklid všech běžících dávek. |
| [ProviderBatchJobBalancer](../../../../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Batching/ProviderBatchJobBalancer.cs) · 694 | Oddělené plánování úloh a opakování zápisu. U rozhraní byl dohledán zápis do DI, bez prokázaného živého spotřebitele v této cestě. | Obnova pod stejným ID po změně plánu, nemožnost opakovat úspěch po selhání úložiště. |
| [ProviderBackedLlmInvocationAdapter](../../../../src/MAF/Common/CanDoItAll.AgentFramework.Llm.ProviderRuntime/ProviderBackedLlmInvocationAdapter.cs), [ProviderBackedLlmStreamingInvocationAdapter](../../../../src/MAF/Common/CanDoItAll.AgentFramework.Llm.ProviderRuntime/ProviderBackedLlmStreamingInvocationAdapter.cs) · druhý 373, [ProviderBackedDecisionInvocationAdapter](../../../../src/MAF/Common/CanDoItAll.AgentFramework.Llm.ProviderRuntime/ProviderBackedDecisionInvocationAdapter.cs) · 164 | V pořadí 2, 4 a 6 závislostí. Různé ověření a opakování. | Shoda přenosu a účtování včetně náhradní dokončené odpovědi. |
| [PromptFirewall](../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptFirewall.cs) · 243 | Singleton se 4 službami, vytváří osmimístné omezení a používá Lazy. Spravuje čtení, shodu, výpočet, pořadí i audit. | Ověřit OFF při poruše DB, platnost v okamžiku předání a kontrolu nad dvěma procesy. |
| [PromptExperiments](../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptExperiments.cs), [PromptBatchExecution](../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptBatchExecution.cs), [PromptRemoteExecution](../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptRemoteExecution.cs) · 303 + 147 + 187 | Jedna partial třída, 6 závislostí. Správa pozic, nákladů a vzdálených přechodů. | Nezávislé dokončení řádků a přerušení mezi záměrem, efektem a potvrzením. |
| [WebPromptExperimentInvoker](../../../../src/App/CanDoItAll.Web/Api/WebPromptExperimentInvoker.cs), [WebPromptBatchInvoker](../../../../src/App/CanDoItAll.Web/Api/WebPromptBatchInvoker.cs) · 178 + 185 | Jeden partial typ s 8 závislostmi. Připravuje identitu i přenos pro více režimů. | Shoda oprávnění při okamžité a obnovené žádosti. |
| [PromptRiskModel](../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptRiskModel.cs) · 184, [PromptExperimentDetectors](../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptExperimentDetectors.cs) | Samostatný výběr metody v Galerii a za běhu, výchozí model a výpočet skóre. | Rovnost jednotlivě a v dávce, prázdný vektor při tréninku a skórování, nejistota na vlastních mezích. |

## CodeAnalytics

Dílčí čtení čtyř projektů pro tuto přípravu. Každý uvedený snímek hlásil 0 diagnostik a 0 cyklů **uvnitř svého rozsahu**. Dřívější společný pohled na osm projektů měl 31 diagnostik. Z dílčích výsledků nelze vyvodit bezchybnost řešení ani závislostí mezi projekty.

| Projekt | Snímek | Dokumenty / hrany | Relevantní výsledek |
|---|---|---:|---|
| CanDoItAll.AgentFramework.Llm.ProviderRuntime | `snap-20261222201745-c8bb53e0` | 11 / 3 | U DecisionDispatchCapacity nebyl cílený nález. Překryv limitů plyne z průchodu volání. |
| CanDoItAll.Modules.Prompts | `snap-20261222201924-8a190b6b` | 49 / 174 | PromptFirewall má mnoho členů. |
| CanDoItAll.AgentFramework.ProviderPipelines | `snap-20261222203920-50677165` | 5 / 11 | ProviderLocalBatchDispatcher má mnoho členů a velký soubor. |
| CanDoItAll.AgentFramework.Providers | `snap-20261222203924-7a5bd391` | 39 / 205 | ProviderRuntimeHandle má mnoho členů. |

Před každým přesunem ověřit aktuální deklarace, konstrukce mimo DI, velikost celé třídy včetně všech částí a volající včetně testů. Po přesunu doložit úbytek skutečné odpovědnosti, způsob rozšíření a nové přímé testy.
