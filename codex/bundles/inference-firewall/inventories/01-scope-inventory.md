# Vstupy a vlastníci předání

[PromptChannel](../../../../src/Foundation/CanDoItAll.SharedKernel/PromptInspection.cs#L6-L10) dnes rozlišuje 16 hodnot. Tabulka ukazuje výchozí místo v kódu a navržený ověřovací případ. Neprokazuje již úplné pokrytí. Každý řádek musí projít sedmi základními případy z [kap. 15](../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md). Pro 18 řádků jde o nejméně 126 průchodů před rozdělením podle hostu, parametrů a média.

| Kanál nebo navržený původ | Místo ve výchozím kódu | Účel testu |
|---|---|---|
| AgentChatApi | [AgentEventsApi](../../../../src/App/CanDoItAll.Web/Api/AgentEventsApi.cs#L361) | Text zprávy API, také běžný POST a stream. Nepřevzít ID agenta z neověřeného těla. |
| AgentRunApi | [AgentEventsApi](../../../../src/App/CanDoItAll.Web/Api/AgentEventsApi.cs#L505) | Vstup běhu včetně návratu k rozpracované práci. Změnit vstup před pokračováním. |
| AgentChat | [AgentChatOperationExecutor](../../../../src/Modules/CanDoItAll.Modules.AgentFramework/Services/AgentChatOperationExecutor.cs#L130) | Odeslaná zpráva po poslední úpravě. Vyměnit koncept po přepisu. |
| SharedAgent | [SharedProjectAssistant](../../../../src/App/CanDoItAll.Web/Collaboration/SharedProjectAssistant.cs#L416) | Zpráva publikovanému agentovi a obrázky. Ověřit ztrátu sdílení ve frontě. |
| SharedProjectAgent | [SharedProjectAssistant](../../../../src/App/CanDoItAll.Web/Collaboration/SharedProjectAssistant.cs#L369) | Projektová otázka a autoritativní projekt. Ověřit jiný projekt stejného uživatele. |
| SharedAgentApi | [SharedProjectAssistant](../../../../src/App/CanDoItAll.Web/Collaboration/SharedProjectAssistant.cs#L369) | Rozlišit volání z API a aplikace. Změnit oprávnění účtu. |
| SimpleChat | [LlmChatOperationAdmissionService](../../../../src/MAF/SimpleChats/CanDoItAll.AgentFramework.Llm.SimpleChats.Application/Application/LlmChatOperationAdmissionService.cs#L38) | Obsah a trvalá identita zprávy. Opakování po pádu a po přijetí jiným hostem. |
| Workflow | [WorkflowLaunchService](../../../../src/MAF/Workflows/CanDoItAll.AgentFramework.Workflows.Core/WorkflowLaunchService.cs#L421) | Původní vstup spuštění. Změnit verzi definice před startem. |
| WorkflowExternalResponse | [WorkflowExternalResponseService](../../../../src/MAF/Workflows/CanDoItAll.AgentFramework.Workflows.Runtime/WorkflowExternalResponseService.cs#L121) | Externí odpověď vázaná na čekající krok. Ověřit opakování a cizí běh. |
| WorkflowNode | [WorkflowExecutorInvoker](../../../../src/MAF/WorkflowExecutors/CanDoItAll.AgentFramework.WorkflowExecutors.Core/WorkflowExecutorInvoker.cs#L107) | Finální vstup uzlu i média získaná po čtení JSON. Rozlišit nový prompt vůči původnímu vstupu. |
| Process | [ProcessLaunchApplicationService](../../../../src/Processes/CanDoItAll.Processes.Application/ProcessLaunchApplicationService.cs#L251) | Ověřené parametry spuštění procesu. Otestovat jiný oddíl vlastníka. |
| ProcessNode | [ProcessModelDecisionExecutor](../../../../src/Modules/CanDoItAll.Modules.Processes/Services/RuntimeIntegration/ProcessModelDecisionExecutor.cs#L34) | Povolená data rozhodnutí. Prověřit nepřípustný výsledek i souběžný požadavek na jinou politiku dat. |
| ProviderRelay | [SharedProviderRelayApplicationService](../../../../src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/SharedProviders/SharedProviderRelayApplicationService.cs#L138) | Dekódované části při povoleném modelu. Ověřit nepodporované audio, změnu trasy a pomalé SSE. |
| ProviderTest | [AgentProviderEventsApi](../../../../src/App/CanDoItAll.Web/Api/AgentProviderEventsApi.cs#L115) | Uživatelský test providera včetně alternativy bez streamu. Odlišit interní sondu schopností. |
| Decision | [PromptProtectionApi](../../../../src/App/CanDoItAll.Web/Api/PromptProtectionApi.cs#L201) | Sestavené API a nástroj agenta. Otestovat instrukce, možnosti, původ, délku a změnu otázky. |
| Experiment | [WebPromptBatchInvoker](../../../../src/App/CanDoItAll.Web/Api/WebPromptBatchInvoker.cs#L63) | Řádek a celé potvrzené zadání. Managed, místní výpočet, upload a samostatné založení úlohy. |
| Nový původ pro dotaz správci běhu | [SharedProjectAssistant](../../../../src/App/CanDoItAll.Web/Collaboration/SharedProjectAssistant.cs#L589) | Ověřit přístup k běhu i agentovi, vlastní novou otázku a odpověď. Nepředpokládat ochranu původním spuštěním. |
| Nový původ pro akci Workbenche | [ProjectStructurePage.Content](../../../../src/Modules/CanDoItAll.Modules.Workbench/Pages/ProjectStructurePage.Content.cs#L318) | Předat oprávnění k projektu, účel a složený obsah internímu volání. Odlišit od HTTP testu providera. |

## Smlouva kontroly

Pro jediný průchod použít jednu platnou verzi, lokální deterministickou metodu a právě jeden očekávaný účinek s výjimkou vícekrokových operací. OFF a neshoda mají 0 detektorů a 1 oprávněný účinek. Observe s rizikem a Enforce s povolením mají 1 kontrolu a 1 účinek. Zákaz a nedostupný povinný detektor mají 0 cílových přenosů. Neplatná oprávnění na vstupu mají 0 kontrol obsahu i 0 přenosů. U workflow bez inference sledovat přijetí vstupu a účinky uzlu odděleně. U souborů použít T11, u hlasu V01–V06.

Oba nové původy přidat na konec výčtu s nezměněnou identitou starých hodnot. V administraci, náhledu a simulaci ukázat účinný výběr. U pravidla nad výslovným seznamem zachovat seznam, u staršího obecného rozsahu před přechodem ukázat změnu a vyžádat výslovné rozhodnutí o nové působnosti. Do vyřešení nezpřístupnit neověřenou novou trasu pod aktivní ochranou. Potvrzené OFF neblokovat kvůli chybějícímu pravidlu. Změna nesmí potichu rozšířit přenos k detektoru.

Samostatně prokázat kontrolu po přidání dat nástrojem, při opravě prázdné odpovědi, přesunu do fronty, další iteraci, schváleném opakování a převzetí práce jiným hostem. Při shodné neměnné identitě a platnosti opakovat jen konečné ověření. Při změně schvalovaného vstupu znovu posoudit v mezích času a ceny. Interní detektor nedostane uživatelsky nastavitelnou výjimku z kontroly.
