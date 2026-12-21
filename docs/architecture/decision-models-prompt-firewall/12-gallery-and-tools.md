# Galerie, katalogy modelů a rozhodovací otázky

## Jak vybrat cíl

V **Agents → Providers** otevřete profil a **Models & decisions**. Tlačítko **Load available models** načte katalog do rozepsaných změn. U Ollamy zkontrolujte, že adresa míří na správnou instanci. Vybírají se modely použitelné pro chat nebo rozhodování. Seznam proto může být kratší než výpis `ollama list`, který zahrnuje také modely pro embeddingy.

1. Zkontrolujte výchozí model a seznam. Při chybějícím výchozím modelu vyberte náhradu. U ostatních agentů, workflow a chatů s uloženým názvem modelu zkontrolujte odkaz samostatně.
2. V části **Decision models** zvolte konkrétní model a operaci. Pokud poskytovatel rozhodovací funkci signalizuje, můžete použít jeho návrh. Samotné načtení katalogu žádné rozhodování nepovolí.
3. U lokální Ollamy zvolte nativní operaci Ollama. Vyhrazený model ponechte jen pro rozhodování. Pro lokální kontroly vyžadujte místní adresu a místní model. U OpenAI zvolte nativní operaci OpenAI a model, pro který má účet přístup k Decisions. U modelu používaného i pro běžný chat ponechte běžné volání povolené.
4. Použijte **Enable decision capability**, uložte profil a spusťte test s neutrální otázkou. Test kontaktuje poskytovatele a může být účtován. Uložte výsledek ověření. Po změně adresy prověřte vazbu znovu.

Ruční úprava katalogu nebo uložené načtení dostupných modelů chrání volbu před přepsáním při příští inicializaci. Seznam se při otevření editoru sám neobnovuje. Po stažení nebo smazání modelu načtení zopakujte.

## Příklad s rezervací schůzky

Do pole pro otázku zadejte „Žádá uživatel o sjednání schůzky?“ Do vstupu patří pouze posuzovaná zpráva. Vyzkoušejte kladný případ „Domluv schůzku na pátek“ a záporný „Přelož zprávu do češtiny“.

| Kde | Jak otázku použít |
| --- | --- |
| Prompt Gallery | V **Prompts** otevřete celé prompty, v **Prompt parts** jejich části. Nová položka na kartě částí už má vybraný správný typ. **Groups** nabízí přehled a přechod na filtrovaný seznam. Pro návrat fungují adresa stránky a historie prohlížeče. |
| Test suites | Uložte oba případy s klíči `yes` a `no`, vydejte verzi, vyberte dva cíle a zadejte stejnou otázku. Před potvrzením zkontrolujte přenášená data a počet volání. Po dokončení porovnejte odpovědi a zkuste změnit práh nad uloženými výsledky. |
| Simple Chat | V editoru definice zvolte Decision, cíl, otázku a práh. Každá nová zpráva se posuzuje zvlášť. Historie zůstane čitelná. Značka Decision se zobrazí i v plovoucím seznamu. Starší protokol vzdálených šablon v1 neumí přenést předvolbu, proto přes něj nejsou tyto definice dostupné. Viz [API chatů](../../llm-chats-api.md). |
| Agent | Na kartě **Decisions** povolte jeden cíl. Vzdálený přenos vyžaduje samostatný souhlas. Agent může volat `decision_evaluate` s otázkou a vstupem. Poskytovatele si argumenty nástroje změnit nemůže. |
| Workflow | Přidejte LLM Call. Pro běžné volání zadejte systémové pokyny a uživatelský vstup. Pro rozhodování vyberte cíl, otázku a cestu k textu, například `$.prompt` ve vstupu `{"prompt":"Domluv schůzku na pátek"}`. Ověřte cesty pro ano, ne i neurčitý výsledek. |

## Ověření vývojové instalace

Migrace `20261221200421_AddSimpleChatDecisionSettings` přidává dvě volitelné hodnoty k revizi definice chatu. Dřívější revize bez těchto hodnot zachovávají původní funkci. Před aktualizací uchovávaného profilu postupujte podle [postupu pro PostgreSQL](../../operations/postgresql-beta-baseline.md).

Pro živé integrační testy nastavte `CANDOITALL_RUN_LIVE_PROVIDER_TESTS=1`, názvy ověřovaných modelů v `CANDOITALL_LIVE_OLLAMA_DECISION_MODEL` a `CANDOITALL_LIVE_OPENAI_DECISION_MODEL` a použijte prostředí s přístupem k `OPENAI_API_KEY`. Testy používají vlastní dočasnou databázi, lokální Ollamu na portu 11434 a oficiální API OpenAI. Odesílají výhradně připravené příklady. Dva úspěšné příklady ověřují zapojení a směr rozhodování. K hodnocení přesnosti použijte nezávislou sadu odpovídající provozu.
