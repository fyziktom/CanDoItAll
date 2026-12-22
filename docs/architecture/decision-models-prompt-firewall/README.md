# Rozhodovací modely a firewall promptů

**Návrh po závěrečné revizi před implementací.** Kapitola 13 popisuje stav backendu. Kapitoly 14–22 a [implementační plán](../../../codex/bundles/inference-firewall/README.md) ve větvi **codex/firewall-decision-review** vymezují další práci. Žádná z navržených úprav runtime zatím není provedena.

Nejdřív ověřit [všechny příjemce výsledku](../../../codex/bundles/inference-firewall/inventories/02-effect-inventory.md), potom izolovat a změřit [jednotlivé funkce](../../../codex/bundles/inference-firewall/architecture/05-isolation-and-measurement.md). Základem je korektní pokus i po odpojení. Teprve pak lze bezpečně slučovat práci. Vstupní ochrana sama nekontroluje obsah vrácené odpovědi.

Původní etapy 1–12 vycházejí z `development` na `1feb2d20dd899fabaa41c331ef711a6fbfc3d98f` a z práce ve větvi **codex/decision-models-prompt-firewall**. Dřívější výsledky platí pro sestavení a scénáře uvedené v jednotlivých kapitolách.

V Galerii lze sestavit soukromou testovací sadu, připnout vydaný prompt, přidat přílohy, zkontrolovat rozdělení a porovnat kandidáty. Změny se zapisují do historie. Vedle 24 jednoduchých příkladů obsahuje projekt 600 předběžně označených příkladů CZ/EN. Přesný rozsah, výsledky měření a otevřené části jsou v [záznamu o ověření](10-decisions-validation.md) a [návodu pro dávky, ceny a Semantic](11-batches-and-limits.md).

**Firewall je ve výchozím stavu vypnutý.** Rozhodovací inference, průvodci workflow a procesů i experimenty v Galerii fungují samostatně. Správce výslovně publikuje každou revizi pravidel včetně vypnutí ochrany.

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
| [10. Rozhodování, experimenty a ochrana vstupů](10-decisions-validation.md) | Ovládání, výsledky na CZ/EN, hardware, ověření jednotlivých cest a omezení. |
| [11. Dávky, ceny a Semantic](11-batches-and-limits.md) | Volba režimu, měření, rozpočet běhu, výpadky a obnova vzdálené úlohy. |
| [12. Galerie a rozhodovací nástroje](12-gallery-and-tools.md) | Aktualizace katalogu, předvolby chatu, otázky pro agenty a tvorba workflow. |
| [13. Backend při souběhu](13-backend-review.md) | Revize firewallu, dávkování před kontrolou i po ní, hlas, sdílené profily a chybějící zátěžové testy. |
| [14. Plánování inferencí](14-inference-design.md) | Životnost pokusu, fyzický zdroj, přidělování kapacity, dávky připravených položek a obnova experimentů. |
| [15. Kombinace a zátěž](15-load-evaluation.md) | Časová osa A/B/C, důkazy na transportu, testovací matice, špičky a dlouhodobá kapacita. |
| [16. Kvalifikace modelů](16-model-qualification.md) | Kvalita dat, prahy, kaskáda, Decision, kalibrace a podmínky vydání. |
| [17. Životní cyklus politiky](17-policy-lifecycle.md) | Vypnutí, publikace na více hostech, změna během čekání, audit a trvalé přijetí chatu. |
| [18. Hlas a přílohy](18-voice-media.md) | Oprávnění k přenosu, přepis a úpravy, média workflow, syntéza a limity. |
| [19. Odpojení a obnova](19-failure-lifecycle.md) | Konec čtenáře, storno práce, převzetí úlohy, přerušení streamu a restart. |
| [20. Audit a náklady](20-audit-costs.md) | Vazba mezi úkonem, přenosem a cenou, opožděná potvrzení, přehledy, přístup a retence. |
| [21. Zpracování výstupu](21-output-control.md) | Co firewall zachytil, které údaje a akce se uvolnily, jak oddělit sledování a vynucení. |
| [22. Bezpečnostní revize](22-security-review.md) | Prioritní rizika, ochrana oprávnění, výsledků i evidence a rozhodování při incidentu. |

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

Vývojová větev zůstává samostatná. Před slučováním do `development` je třeba vyhodnotit kvalifikační kroky a kompletní testovací sady v CI.
