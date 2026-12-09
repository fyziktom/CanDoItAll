# Směr závislostí a rozsah refaktoringu

Web a Composition propojí vstupy s vlastníky aplikace. Auth handler poskytne důvěryhodnou identitu, Projects rozhodne o projektu a vlastník navázaných dat o jejich výdeji. Renderer obdrží hotový model, seznam povolených akcí a callback na hosta. Server znovu posoudí každou operaci. Jeden renderer tak slouží osobnímu operátorovi, firemnímu čtenáři a správci.

| Producent → konzument | Co překročí hranici | Kam směřuje závislost při kompilaci |
| --- | --- | --- |
| Web → Projects | Ověřený rozsah čtení, typovaná invokace s projektem a očekávanou revizí | Web zná aplikační API vlastníka. Projects nezná cookie, OIDC, HttpContext ani interaktivní okruh. |
| Projects → CRM / Files | Požadavek obsahuje dávku typovaných hran a účel. Výsledkem jsou povolená pole nebo údaj, že vazbu nelze vydat. | Kontrakt projekce umístit k vlastníkovi dat nebo do existujícího úzkého Contracts podle stávajícího směru. Napojení vyřešit v Composition. |
| Workbench / host → Projects a vykonavatel | Autorizované spuštění pro konkrétní projekt, iniciátora a vydanou verzi | Orchestrátor skládá existující autoritu startu a politiku cílového nástroje. Vykonavatel ověří změnu delegace před dalším chráněným účinkem. |
| Příjem → adaptér předmětu | Typovaný kořen, verze manifestu, hrany, kandidátní mapování, naplánované změny | Společný příjem vlastní stav žádosti a potvrzení. Doménový adaptér vlastní význam dat, výběr polí a aplikaci schválených změn. Archiv a skener pracují nad proudem obsahu. |
| Host → prezentační komponenty | Stránkované soubory a konflikty, výsledky kontrol, výsledek příkazu s revizí | Host vlastní načtení i mutaci. Sdílený DataGrid zobrazí seznam, detail v OverlayWindow otevře příslušnou položku. Dialog po změně revize vynutí nové načtení. |

Existující Projects přímo odkazuje na Projects.Contracts, UI i Infrastructure. Projects.Contracts odkazuje na SharedKernel. Snímek CodeAnalytics `snap-20261208232646-dc6e5829` potvrzuje směr mezi zachycenými projekty. Ze dvou projektů nelze odvodit acykličnost celého řešení. Při návrhu nového odkazu ověřit skutečné `ProjectReference`, místo registrace i dosažitelné projekty v novém grafu. Nový projekt až tehdy, když dva skuteční konzumenti potřebují hranici, kterou existující Contracts neunesou bez zpětné závislosti. [Dnešní reference](00-csharp-current-state-inventory.md) · [Pravidla UI](../../../../docs/architecture/ui-component-seams.md)

**Rozsah první úpravy.** Vyjmout konstrukci místního volajícího ze dvou nativních adaptérů. Zachovat společné mapování, validaci, concurrency a potvrzení příkazů. Poté oddělit výběr viditelných kořenů a výběr pro Files od agregace celého portfolia. Teprve při druhém druhu příjmu vyjmout skutečně sdílené části předkontroly a schválení. Sdílený registr všech práv či nový obecný engine pro workflow by rozšířil závislosti ještě před prvním ověřitelným výsledkem.
