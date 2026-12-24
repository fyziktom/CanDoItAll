# SB07 · Vyhodnocení detektorů a eskalace

## Co dokládá tento výběr

[Q01 až Q04](../../../../../docs/architecture/decision-models-prompt-firewall/16-model-qualification.md) ověřují význam výsledku a shodu cest. Správné provedení výpočtu samo nepotvrzuje přesnost ani kalibraci na firemních datech.

| Výsledek | Rozhodnutí pro pravidlo | Kontrolní příklad |
| --- | --- | --- |
| Konečné číselné skóre od 0 do 1 | Pod `Low` vyhovuje, od `Low` po hodnotu pod `High` zůstává nejisté a od `High` je rizikové. | Skóre 0,5 při mezích 0,2 a 0,5 znamená riziko. Při mezích 0,5 a 0,8 znamená nejistotu. |
| Chybějící příznaky, nutnost kontroly, slabá podobnost nebo nejednoznačná třída | `Uncertain` s důvodem a bez číselného skóre, i při vlastních mezích. | Samotná interpunkce se nemůže stát bezpečným výsledkem posunutím prahu. |
| Určená sémantická třída | Přímo bezpečná nebo riziková. Pro kompatibilitu se třída přenáší i jako 0 či 1. | Opakované hodnocení v Galerii respektuje typ výsledku. Číslo třídy nevyjadřuje pravděpodobnost. |
| Neplatná hodnota, nepokrytá povinná příloha, chyba poskytovatele nebo vypršení času | `Unavailable`. Vyčerpaná kapacita se vykazuje jako `Capacity`. | Hodnota 1,1 nebo odpověď s chybnou identitou nesmí projít jako platné skóre. |

### Q01 · Případy, trénink a převzetí modelu

- [Vestavěná sada](../../../../../src/Modules/CanDoItAll.Modules.Prompts.Contracts/PromptSafetyCorpus.cs) odvozuje ID z verze a indexu. Přeskládání nebo změna významu řádků vyžaduje novou verzi. [Trénink](../../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptRiskModel.cs) normalizuje znaky pomocí NFKC a malých písmen nezávislých na kultuře. Shodné posloupnosti slov v různých řádcích a rodiny použité ve více oddílech odmítne. Odlišně pojmenované parafráze vyžadují lidskou kontrolu.
- Každý oddíl musí obsahovat obě rozhodné třídy. Nejednoznačné řádky neaktualizují váhy. Označený trénovací řádek bez příznaků zastaví trénink před změnou vah i konstanty. [Vyhodnocení](../../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptPolicyAdministration.cs) při hranici 0,5 počítá zvlášť neurčitý referenční štítek a nerozhodnutý výsledek modelu.
- Platný uložený klasifikátor vyžaduje verzi 2, přesně 4 096 konečných vah a konečnou konstantu. Původní artefakt nelze znovu aktivovat. Nouzové vypnutí zůstává dostupné. Před nasazením ověřit používané artefakty, přetrénovat z odpovídajících vstupů a explicitně připnout nové ID. Samotná verze klasifikátoru nezajišťuje úplný záznam verze běhového prostředí, indexu a revize interního modelu.

### Q02 a Q03 · Stejný výklad při změně prahu a v kaskádě

- [PromptEvidence](../../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptEvidence.cs) rozlišuje třídu, číselné skóre a příčinu chybějícího skóre. [Galerie](../../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptExperimentScoring.cs) používá jednu mez pro obě hranice. [Podobnost](../../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptRiskModel.cs) vyžaduje nejsilnější shodu alespoň 0,25. Při dostatečné opoře zachovává původní omezení hodnoty 0,5 + nejbližší rizikový vzor − nejbližší bezpečný vzor na interval 0 až 1.
- [Sémantická volba](../../../../../src/Modules/CanDoItAll.Modules.Prompts.Contracts/PromptSemanticDecision.cs) hledá první další odlišnou třídu, vyžaduje její přítomnost, dosažení zvoleného minima a rozdíl nejméně 0,04. [Adaptér](../../../../../src/Integration/CanDoItAll.PromptSemantics/PromptSemanticClassifier.cs) volí mez na kalibrační části. Samotný test hranic neprokazuje dostupnost konkrétního volitelného adaptéru.
- [Firewall](../../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptFirewall.cs) provádí stejné vyhodnocení pro simulaci a aktivní pravidlo. Simulace používá vlastní autoritu a identitu, sondy mají nižší prioritu. `Observe` přispívá k nejhoršímu pozorovanému verdiktu, zákaz vychází z `Enforce`. Kaskáda při nejistém prvním stupni uvolní místní kapacitu a vyžádá právě jednu sondu. Nerozhodnutý výsledek druhého stupně nevyvolá třetí pokus.
- Výpočet místní metody v jedné inspekci rozlišuje detektor a ID klasifikátoru. Vestavěný model se vytvoří jednou. Sonda smí převzít pouze dokončenou a ověřenou odpověď pro stejný vstup, profil, model, verzi otázky a limit během téže inspekce. Každé pravidlo samostatně uplatní své meze. [Webová sonda](../../../../../src/App/CanDoItAll.Web/Api/PromptProtectionApi.cs) vyžaduje místní cíl a ověřuje identitu, typ otázky i obor výsledku. Dvě pozorování téže sondy nejsou dvě účtované operace.

### Q04 · Dávka, pořadí a hranice sdílení

[Galerie](../../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptExperimentDetectors.cs) přijímá 1 až 128 položek. V dávce seskupí přesné shody podle metody a textu. `SimilarityBatch` provede společný průchod indexem a výsledky se rozloží podle původních pořadí a prahů. [Test s posluchačem měřidla](../../../../../tests/Unit/CanDoItAll.Tests.Unit/Prompts/PromptDetectorEvidenceTests.cs) pro 1, 2, 127 a 128 položek ověřuje jednu událost `prompt.similarity.index_scan.rows` s počtem unikátních dotazů. Pak porovná každou celou odpověď s individuálním výpočtem a počet jednotlivých průchodů.

Živý firewall používá pro podobnost [frontu místních výpočtů](../../../../../src/Modules/CanDoItAll.Modules.Prompts/PromptSimilarityQueue.cs). Patří jediné instanci firewallu v konkrétním profilu. Každý vstup předem obsadí jedno z osmi společných míst a vytvoří vlastní vektor. První vektor ihned naplánuje výpočet bez časovače. V okamžiku převzetí fronty vzniknou skupiny pouze z dosud čekajících vektorů. Další příchozí již probíhající průchod nezmění.

- U nativních vstupů musí být známo skutečné ID agenta, workflow, procesu nebo projektu přepisu. Shodovat se musí revize, kanál, všechna ID rozsahu, priorita a příznak příloh. Model a index jsou během životnosti instance pevné. Simulace, sdílené kanály, relay a vstupy bez potřebného ID se vyhodnocují jednotlivě.
- Výpočet nepřenáší kontext prvního volajícího. Pracuje jen s číselnými příznaky, rozsahem, tokenem a samostatným příslibem výsledku. Oprávnění, prahy, pozorování a uvolnění do další fáze zůstávají u každé inspekce. Chybný text selže před zařazením. Storno odstraní čekající položku. U právě zpracovávané dávky se dokončí společný průchod a zrušenému příjemci se výsledek nevydá.
- Tři případy `Live_similarity_*` v [testech důkazů](../../../../../tests/Unit/CanDoItAll.Tests.Unit/Prompts/PromptDetectorEvidenceTests.cs) zadržují spuštění pracovní úlohy na plánovači. Ověřují jeden skutečný průchod pro osm čekajících vektorů, jednotlivý průchod po doběhu a samostatné průchody pro rozdílné rozsahy. V případě zrušení prvního před převzetím a druhého při výpočtu mají do indexu vstoupit dva vektory a třetí volající má dostat přesný výsledek. Test neprokazuje četnost souběhu na běžném plánovači, zrychlení za provozu ani slučování cílové inference.

## Ověření a omezení

- Ve výběru z `unit6.trx` prošlo 38 z 38 případů. Jde o `PromptDetectorEvidenceTests` (12), `PromptExperimentTests` (8), `PromptFirewallTests` (8), `PromptTestSuiteServiceTests` (6) a `PromptSemanticTests` (4).
- Ve výběru z `int3.trx` prošly [integrační testy důkazů](../../../../../tests/Integration/CanDoItAll.Tests.Integration/PromptDetectorEvidenceIntegrationTests.cs) 7 ze 7, `PromptFirewallIntegrationTests` 5 z 5 a `PromptTestSuiteApiIntegrationTests` 9 z 11. Dva případy vyžadující živé služby Ollama a OpenAI se přeskočily. Následný `live7.trx` doložil úspěšný běh Galerie s Ollama i obě rozhodovací cesty nástroje agenta a chatu. Výběry nevypovídají o výsledku celých běhů.
- Volání sond v těchto případech měří testovací ovladač. Ověření fyzického přenosu, protokolů, oprávnění k procesu a spotřeby má vlastní [scénáře T01 až T03, T09 a T12](../../../../../docs/architecture/decision-models-prompt-firewall/15-load-evaluation.md). Pro uvolnění modelu zůstává nezávislá kvalifikace Q05 a Q06.
