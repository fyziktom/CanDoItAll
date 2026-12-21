# Rozhodovací modely a firewall promptů

**Probíhá implementace.** Výchozí stav je `development` na `1feb2d20dd899fabaa41c331ef711a6fbfc3d98f`. Společná pracovní větev pro plán a následnou práci je **codex/decision-models-prompt-firewall**.

V Galerii lze spravovat [soukromé textové sady](../../../src/Modules/CanDoItAll.Modules.Prompts/README.md#private-test-suites), připnout vydaný prompt, upravit klíč, vydat verzi a hodnotit dodané odpovědi. Přibyly historie změn, skupinový přehled knihovny, přenos textových sad a průvodce s rozdělením výběru a chyb. Součástí je 24 ukázkových případů CZ/EN. Slouží k ověření postupu a samy nestačí k určení kvality firewallu. Zbývá dokončit měření P0, definice otázek a původ kopií v P1, balíčky s přílohami, běhy modelů i ochranu vstupů podle [plánu dodávky](06-delivery.md).

**První milník je měřitelné porovnání modelů v Prompt Gallery.** Uživatel vybere vydané prompty nebo vlastní sadu s přílohami, spustí stejná zadání na více kandidátech a uvidí, kde se výsledek zlepšil či zhoršil a za jakou cenu. Teprve na tomto základě lze doporučit metodu pro ochranu provozu. Samostatnou rozhodovací inferenci bude možné používat i s vypnutým firewallem.

## Mapa návrhu

| Kapitola | Co v ní najdete |
|---|---|
| [1. Uživatelské scénáře a dopady](01-stories.md) | 41 nových scénářů s podmínkami přijetí, 12 skupin existujícího chování a vazby na etapy. |
| [2. Galerie, datové sady a hodnocení](02-evaluation.md) | Model dat, autorské balíčky, kopie a vydání, import, přílohy, více správných i chybných odpovědí, trénink a metriky. |
| [3. Architektura a kritická revize](03-architecture.md) | Odpovědnosti, rozhraní enginu, nativní protokoly, Semantic, ML, grafy, výkon, dávky a poruchové stavy. |
| [4. Firewall a hranice ochrany](04-firewall.md) | Pravidla, překryvy, oprávnění, konkrétní místa v kódu, reakce na nejistotu a výpadek, audit a provoz. |
| [5. UX a obrazovky](05-ux.md) | Cesty uživatele, náčrty Galerie a výsledků, průvodce pro obě plátna, profily modelů a správa ochrany. |
| [6. Implementace, testování a nasazení](06-delivery.md) | Etapy P0–P10, jejich závislosti, ověření T0–T10, migrace, metriky přijetí a návrat verze. |
| [7. Ověření první části Galerie](07-gallery-validation.md) | Dodané funkce, testovací filtry, výsledky a hranice ověření. |
| [8. Audit a přehledy pro správce](08-audit-and-overviews.md) | Původ změn, rozsah ochrany, práce s velkými skupinami a rozdělením dat v průvodci. |
| [9. Ověření auditu a průvodce](09-audit-validation.md) | Zápis a čtení historie, rozdělení případů, přenos dat, scénáře prohlížeče a zbývající omezení. |

## Co ovlivnilo návrh

| Zjištění v současném řešení | Návrhové rozhodnutí |
|---|---|
| Galerie umí verze a kompatibilitu výběru. Obsah testovací sady může být pro běžného agenta přímo nežádoucí. | Rozšířit Galerii a využít její verze. Očekávané odpovědi, vstupy a výsledky držet odděleně od běžné nabídky promptů i od sebe. |
| [Ollama](https://docs.ollama.com/capabilities/decision) a [OpenAI](https://developers.openai.com/api/docs/guides/decisions) mají odlišné nativní protokoly. Místní model uvádí schopnost `decision`. | Společné typy pro pravděpodobnost, výběr a skóre. Model vybírat podle doložené schopnosti a konfigurace. Běžný chat se schématem je samostatná porovnatelná metoda. |
| Workflow již podporuje profil a model na uzlu. Procesní rozhodnutí a politika konzistence podkladů mají vlastní závazky. | Zachovat současné větvení. Přidat průvodce při vytváření, režim rozhodování u `LlmCall` a výslovnou vazbu procesního kroku s převodem na platný výsledek. |
| Plovoucí agent Shared, hlavní agentní API, Simple Chat a sdílený relay procházejí odlišnými službami. | Jedna sada pravidel, kontrola u vlastníka každého vstupu. Zakázaný požadavek zastavit před hlavním modelem nebo účinkem nástroje. |
| Rozdělení práce mezi providery nezaručuje porovnání každého kandidáta na všech případech. Dva profily mohou soutěžit o stejnou GPU. | Explicitní matice pokusů, omezené fronty, účtování každého pokusu a oddělené měření času detektoru i dopadu na hlavní úlohu. |

## Jeden průchod celým řešením

1. Správce odvodí vlastní kopii autorské CZ/EN sady a doplní legitimní firemní dotazy, které mají zůstat povolené. Vydá neměnnou revizi. Otázka pro detektor a klíč pro hodnotitele mají odlišné role.
2. Porovná místní klasifikátor, rozhodovací model a jejich kombinaci. Uvidí propuštěné útoky, chybné blokace, neurčitost, zpoždění a cenu. Nad nezávislými případy ověří zvolenou variantu.
3. Vytvoří pravidlo pro plovoucí agenty ve Shared. V náhledu ověří, že týmové API a běžný chat zůstávají mimo jeho rozsah. Nejdřív vědomě zapne sledování. Teprve po kontrole výsledků může samostatně zapnout vynucení.
4. Autor workflow využije stejnou rozhodovací službu s jinou otázkou pro směrování podání. Vybraná větev může předat schválená pole výkonnějšímu vzdálenému modelu. Proces může totéž rozhodnutí použít v kroku, aniž by model získal pravomoc schvalovat.

## Doporučené výchozí volby pro revizi

- **Firewall je vypnutý.** Ochranu aktivuje oprávněný správce pro konkrétní situace. V režimu sledování chybu hlásit. Při vynucení nepustit nevyhodnocený vstup dál a odlišit technickou příčinu od útoku.
- **Odchozí přenos musí být výslovně povolen.** Platí i pro detektor, experimenty a druhý stupeň klasifikace. Neměnit cíl kvůli chybě nebo nedostatku VRAM. Nepoužívat živé zprávy k učení bez kontrolovaného převzetí.
- **Na notebooku se 16 GB VRAM měřit celou úlohu.** Rychlé rozhodnutí může zpomalit odpověď agenta kvůli výměně modelů. Vyzkoušet i lokální CPU metodu a selektivní eskalaci. Žádný konkrétní model není předepsaný.
- **Objemy a prahy jsou návrhy pro pilot.** První veřejný balíček má umožnit vývoj a regresi. Důkaz účinnosti vyžaduje oddělený vzorek cílového provozu, cenu a měření na konkrétním stroji. Nepodporované cesty musí zůstat viditelně nedostupné.
- **Změny oddělit od nasazení.** Instalace, import, vydání sady, trénink ani úspěšný experiment samy nic nezapnou. Před sloučením do `development` uzavřít testy a revizi výsledné změny podle kapitoly 6.

Další práce začíná P0 a P1. Součástí této přípravy je pouze plán. Tvorba skutečných datových souborů, volání modelů, implementace, publikování větve a sloučení jsou až následné kroky.
