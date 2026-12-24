# Jak vybírat a dokládat testy

## Zjištěný základ

Tabulka pokrývá původní výběr před poslední revizí. Při přípravě běhu zahrnout i [další vlastníky, počty a povinné scénáře](06-regression-impact.md) a [izolaci funkcí](05-isolation-and-measurement.md).

Na nezměněných sestaveních Release ve větvi review bylo provedeno pouze zjištění seznamu existujících případů. **597 Unit a 193 Integration** jsou součty disjunktních skupin níže, bez LiveProcess a Quarantined. Nejde o výsledek běhu ani o míru pokrytí. Čísla nejsou sčitatelná napříč etapami, protože se jejich výběry překrývají.

| Kód | Proč skupina patří do výběru | Případů | Přesné názvy tříd a jejich počty |
|---|---|---:|---|
| U1 | Firewall, Semantic a experimenty | 28 | `PromptFirewallTests` (8), `PromptBatchExecutionTests` (10), `PromptExperimentTests` (6), `PromptSemanticTests` (4) |
| U2 | Decision a grafy | 38 | `DecisionInvocationTests` (26), `GraphModelDecisionTests` (12) |
| U3 | Plánování a dávkové přenosy | 36 | `ProviderLocalBatchDispatcherTests` (8), `ProviderBatchJobBalancerTests` (8), `RemoteChatBatchTests` (16), `ProviderDispatchLaneGateTests` (4) |
| U4 | Runtime, historie, streamy a opakování | 172 | `ProviderRuntimeLifecycleTests` (8), `ProviderBackedLlmStreamingInvocationAdapterTests` (11), `ProviderBackedLlmInvocationAdapterTests` (18), `ProviderStreamingDriverTests` (5), `AgentProviderCredentialDispatchScopeTests` (10), `ProviderHistoryLifecycleTests` (19), `ProviderRuntimeProfileSnapshotServiceTests` (8), `MafProviderTransportBoundaryChatClientTests` (28), `EmptyCompletionRetryChatClientTests` (38), `MafProviderAgentFactoryEmptyCompletionCompositionTests` (24), `ProviderRuntimeContractOwnershipTests` (1), `LlmInvocationPortCompositionTests` (2) |
| U5 | Publikace a oprávnění relay | 100 | `SharedProviderPublicationAndCatalogTests` (30), `SharedProviderRelayPolicyTests` (70) |
| U6 | Ovladače, hlas a obrazy | 135 | `ConcreteProviderDriverTests` (77), `ProviderRuntimeImageAnalysisServiceTests` (11), `ProviderRuntimeImageGenerationServiceTests` (6), `AgentVoiceTests` (41) |
| U7 | Workflow a vnější odpověď | 30 | `WorkflowExternalResponseServiceTests` (10), `WorkflowLlmLightweightPathTests` (20) |
| U8 | Operace a obnova LlmChat | 58 | `LlmChatProviderResolutionTests` (6), `LlmChatRuntimeFenceTests` (6), `LlmChatActiveOperationProjectionTests` (1), `LlmChatDefinitionRevisionExecutionTests` (3), `LlmChatOperationIdempotencyTests` (9), `LlmChatOperationDispatchClaimTests` (3), `LlmChatExecutionLeaseTests` (5), `LlmChatOperationCancellationTests` (4), `LlmChatStreamingOperationPipelineTests` (1), `LlmChatOperationExecutorSupervisionTests` (4), `LlmChatOperationRecoveryTests` (7), `LlmChatOperationReducerTests` (1), `LlmChatOperationTransitionRegressionTests` (1), `LlmChatInvocationAuditTests` (7) |
| I1 | Správa firewallu a HTTP | 16 | `PromptFirewallHttpTests` (3), `PromptFirewallIntegrationTests` (5), `PromptFirewallManagementTests` (6), `SharedProviderFirewallIntegrationTests` (2) |
| I2 | Galerie, Decision a nástroj | 31 | `PromptRemoteBatchApiIntegrationTests` (5), `DecisionApiIntegrationTests` (4), `LlmChatDecisionApiTests` (2), `AgentDecisionToolTests` (11), `PromptTestSuiteApiIntegrationTests` (9) |
| I3 | Hlas a události API | 52 | `AgentVoiceApiIntegrationTests` (35), `AgentEventsApiIntegrationTests` (17) |
| I4 | Relay a historie | 94 | `SharedProviderStreamingIntegrationTests` (16), `SharedProviderRuntimeProjectionIntegrationTests` (44), `SharedProviderRuntimePathCharacterizationTests` (6), `SharedProviderPremergeRelayTests` (22), `SharedProviderNativeRelayCompositionTests` (5), `ProviderHistoryRuntimeIntegrationTests` (1) |

U označuje [CanDoItAll.Tests.Unit](../../../../tests/Unit/CanDoItAll.Tests.Unit/CanDoItAll.Tests.Unit.csproj) a I [CanDoItAll.Tests.Integration](../../../../tests/Integration/CanDoItAll.Tests.Integration/CanDoItAll.Tests.Integration.csproj). Pro původní výběr v každém projektu spojit výrazy `FullyQualifiedName~.NázevTřídy.` přes `|`, celou skupinu uzavřít do závorek a přidat `&Category!=LiveProcess&Category!=Quarantined`. Přesný příklad pro U7 je `(FullyQualifiedName~.WorkflowExternalResponseServiceTests.|FullyQualifiedName~.WorkflowLlmLightweightPathTests.)&Category!=LiveProcess&Category!=Quarantined` s očekáváním 30. Při změně jediné metody použít rovnost plného jména dle [testování](../../../../docs/testing.md).

## Plán podle etapy

Před zahájením ověřit všechny dotčené testovací projekty včetně nově zjištěných vlastníků. Výběry níže jsou výchozí minimum pro regresi oblastí. Uvedený nový název označuje zamýšlenou první konkrétní zkoušku, očekávaný jeden neparametrizovaný případ navíc. Žádný z těchto nových testů nyní neexistuje. Všechny další povinné varianty odvodit z uvedených scénářů a zvlášť započíst každý datový řádek.

| Etapa | Původní skupiny | Unit / Integration | Příklad nové zkoušky | Povinné scénáře |
|---|---|---:|---|---|
| [SB01 · Referenční průchod a měřitelné předání](../subbundles/01-baseline/README.md) | U1 U2 U3 U4 I1 I2 | 274 / 47 | `TransportTraceDetectsExtraSend` | T01, T04–T09, L01–L02 |
| [SB02 · Identita, doručení a životnost pokusu](../subbundles/02-attempts/README.md) | U2 U4 U6 I2 I4 | 345 / 125 | `LateReplyCannotCompleteReusedCorrelation` | T04–T06, T12 |
| [SB03 · Profil, výpůjčky a dostupnost modelů](../subbundles/03-profile-lifetime/README.md) | U4 U5 U6 I4 | 407 / 94 | `RelayProjectionPreservesVoiceLease` | T06–T07, P04 v rozsahu oprávnění |
| [SB04 · Jedno řízení kapacity fyzického zdroje](../subbundles/04-dispatch/README.md) | U2 U3 U4 U5 U6 I3 I4 | 481 / 146 | `SharedDeviceDoesNotHoldSlotDuringInspection` | T02, T05–T09, L02–L05 |
| [SB05 · Sestavování dávek a samostatné offline úlohy](../subbundles/05-batching/README.md) | U2 U3 U4 U6 I2 I4 | 381 / 125 | `ReadyItemsFromDifferentInspectionsBatchTogether` | T01–T06, T08–T10, L01–L04 |
| [SB06 · Platnost politiky a audit na hranici předání](../subbundles/06-policy/README.md) | U1 U2 U4 I1 I2 I4 | 238 / 141 | `OldEpochCannotCrossClosedDispatch` | P01–P05, T01, T08–T09, T12, L01, L05 |
| [SB07 · Jediný význam výsledku metody a Decision](../subbundles/07-detectors/README.md) | U1 U2 U3 U6 U7 I1 I2 | 267 / 47 | `EmptyFeaturesNeverGrantClear` | Q01–Q04, T01–T03, T09, T12 |
| [SB08 · Vstupy, sestavený obsah a jedinečnost chatu](../subbundles/08-ingress/README.md) | U1 U2 U5 U7 U8 I1 I2 I3 I4 | 254 / 193 | `DuplicateAdmissionHasOneInspectionOwner` | P04–P06, Q03–Q04, T03–T05, T12 |
| [SB09 · Hlas, média a přílohy](../subbundles/09-voice-media/README.md) | U1 U4 U5 U6 U7 I1 I3 I4 | 465 / 162 | `EditedDraftCannotUseTranscriptApproval` | V01–V06, T06–T07, T12, L08 |
| [SB10 · Galerie, účtování a obnova](../subbundles/10-experiments/README.md) | U1 U2 U3 U4 I1 I2 | 274 / 47 | `UploadedFileRequiresFreshSubmitPermission` | T01, T04–T05, T09–T12, P04–P05, Q04 |
| [SB11 · Ověření kvality a kapacity](../subbundles/11-qualification/README.md) | U1 U2 U3 U4 U5 U6 U7 U8 I1 I2 I3 I4 | 597 / 193 | `MissingCasesCannotImproveQualification` | T01–T12, P01–P06, Q01–Q06, V01–V06, L01–L11 |
| [SB12 · Přechod instalací a závěrečná revize](../subbundles/12-rollout/README.md) | U1 U2 U3 U4 U5 U6 U7 U8 I1 I2 I3 I4 | 597 / 193 | `RestoredUnknownAttemptIsNeverResent` | P01–P06, Q06, T04–T12, V01–V06 a opakování dotčených L01–L11 |

## Vrstvy důkazu

1. Přímo vytvořit čisté typy výběru, stavu pokusu, interpretace metod a trvalých přechodů. Bez webového hostu zkoušet mezní hodnoty, permutace a neplatné přechody. Očekávání sepsat před změnou.
2. Přidat test vlastníka s řízeným časem a skutečným kódem předání. Integrační zkouška v reálné kompozici smí nahradit až výpočet modelu nebo transport. Test citlivosti musí odhalit přidaný pokus, chybný účet i záměnu řádků.
3. Dva skutečné hosty, izolovaná DB a odpojení procesu patří do samostatně objevené a zaznamenané procesní sady. Filtr původní regrese takový důkaz nedává. Žádný zásah do běžné instance na 5032. Pro hlas a viditelné změny oprávnění ověřit i podporovaný maximalizovaný desktop a skutečné odeslání při upraveném konceptu.
4. Scénáře a bilance stanoví [kap. 15](../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md), protokoly metod [kap. 16](../../../../docs/architecture/decision-models-prompt-firewall/16-model-qualification.md), přechod politiky [kap. 17](../../../../docs/architecture/decision-models-prompt-firewall/17-policy-lifecycle.md) a vstupy médií [kap. 18](../../../../docs/architecture/decision-models-prompt-firewall/18-voice-media.md). Neudělit souhlas při vynechaném nepříznivém průběhu.

## Postup při realizaci

- Sestavit každý změněný produkční projekt přímo v Release s `/m:1`. Pak použít příslušnou vlastnickou sadu z docs/testing.md. Pro každý nový filtr uvést očekávaný počet podle skutečných definic a dat, spustit zjištění s překladem `dotnet test … --configuration Release --list-tests --filter … /m:1`. Při nule nebo nesouladu nejprve zjistit důvod. Nové testy nesmí zmizet ve staré očekávané hodnotě.
- Po ověření počtu a aktuálnosti výstupů spustit týž filtr s `--no-build --no-restore` místo `--list-tests`. Uchovat skutečný příkaz, seznam, TRX, výsledek, vynechání a délku. Předpoklady zneplatní změna typu, názvu, generovaných dat, kategorií, DTO, DI, schématu, SDK, závislostí nebo hostu.
- Cílené ověření doplnit o zasaženou širší sadu při změně veřejné smlouvy, společného runtime, migrace či serializace. SB12 vyžaduje širokou regresi podle aktuální CI, včetně platforem a oddělených procesních cest. Neopakovat celé řešení po pouhé úpravě poznámek. Statickou kontrolu vyžadovanou při změně chráněných zdrojů provést v každém dotčeném kroku.
