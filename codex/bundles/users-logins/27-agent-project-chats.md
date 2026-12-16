# Práce agenta s plánem a soubory v plovoucím chatu

Ověření z 16. 12. 2026 na větvi `development`. Navazuje na [workflow a procesy](27-workflows-and-processes.md). Místní galerie `overeni-27/index.html` odděluje ukázky ze zkušebních instancí 5251 a 5252 od automatizovaných scénářů s vlastní databází. Obsah konverzací, prezentace i snímky zůstávají mimo Git.

## Kde se režimy rozcházejí

Obě okna používají `ChatWorkspacePanel`. Osobní režim provádí běhy MAF se schvalováním operací a historií nástrojů. Sdílený režim ověřuje účet, přiřazení agenta a projekt. Předává modelu povolená data přes `SharedProjectAssistant`. V původním požadavku byly názvy uzlů, chyběly intervaly a návaznosti. Model neměl k dispozici operaci, kterou by vytvořil prezentaci a předal ji projektu. Samotné přidání práv by tento problém nevyřešilo.

Sdílené okno předává panelu záznam kroků při kontrole přístupu, čtení dokumentu a plánu, čekání na model, sestavování prezentace a ukládání. Zobrazuje provedené operace aplikace. Osobní režim si zachovává vlastní seznam volání nástrojů. Nové HTTP rozhraní nevzniklo.

## Scénáře pro ruční opakování

| Kdo a proč | Postup | Co ověřit |
| --- | --- | --- |
| Vedoucí potřebuje termín projektu | Na 5252 otevřít Gantt Společné zakázky, Delivery Managerovi položit „Jak dlouho tento projekt podle aktuálního plánu potrvá?“ a porovnat výsledek s tabulkou pod grafem. | Pět úkolů, čtyři vazby, 15. 12. 00:00 až 18. 12. 12:00 UTC, rozpětí 84 hodin. Překrývající se intervaly se do rozpětí započtou jednou. |
| Vedoucí porovnává dva projekty | Otevřít samostatný chat pro Atlas. Vyžádat počty úkolů, návaznosti, kalendářní rozpětí a pracnost. | V Atlasu je šest úkolů a šest vazeb. Od 15. 12. 08:00 do 21. 12. 12:00 UTC uplyne 148 hodin. Odhad práce je 31 hodin. |
| Plánovač v osobním režimu vidí úkol bez termínu | Na 5251 otevřít Gantt Pilotní zakázky a položit stejnou otázku. Doptat se na oba konce pruhu. | Při ověření se zobrazil úsek 16. 12. 00:00 až 08:00 UTC bez vazeb. Jde o výchozí úsek projekce. Uložený termín ani skutečně odpracované hodiny z něj nelze odvodit. Při opakování porovnat s aktuálním grafem. |
| Vedoucí nechá zpracovat podklady | Na 5252 otevřít nový chat ve Společné zakázce, ponechat Automatic a zeptat se „Co je v PDF v tomto projektu?“ Bez dalšího výběru pokračovat požadavkem „Udělej z toho PPTX prezentaci a přidej ji jako asset do projektu.“ Před odesláním druhého dotazu zaškrtnout jednorázové přidání do projektu. | Jediný odpovídající PDF se použije hned. Při dalším dotazu zůstane svázán s vláknem. V průběhu jsou vidět skutečné kroky, po úspěchu je soubor v Resources i ve struktuře po novém načtení. |
| Uživatel chce výsledek nejprve zkontrolovat | Požádat v Atlasu o prezentaci plánu. Ponechat přidání do projektu vypnuté. Otevřít Download PPTX. Později znovu otevřít vlákno a použít Add PPTX to project. | Soubor lze získat z historie bez další inference. Při nedostupném skeneru se soubor do projektu nepřidal. Po obnovení skeneru uspělo uložení původního výsledku z historie. |
| Člen týmu potřebuje výslovně vyloučit dokument | V novém vlákně nastavit No attachment. Ověřit i jmenný odkaz na soubor, více shod, chybějící přístup a změnu dokumentu v existující konverzaci. | Bez automatického výběru se dokument nedoplní. Chybějící oprávnění nelze obejít přílohou. Při nejednoznačnosti je třeba vybrat zdroj. Změna zdroje nesmí tiše přesměrovat rozepsané vlákno. |
| Operátor navazuje na rozpracovanou práci | Na 5251 nechat Delivery Managera přečíst otevřenou strukturu a plán, vytvořit prezentaci s tabulkou a poznámkami a uložit ji do projektu. Zavřít okno před schválením a vrátit se přes historii agenta. | Před opravou se čtení otevřeného projektu při pokračování označilo za nedostupný historický zdroj. Po opravě šlo schválit vytvoření složky, potom souboru a nakonec přidání do projektu. Kontrolní součet uložené kopie odpovídá výstupu nástroje. |

## Hranice automatizace

- Automatický výběr v novém vlákně použije jediný odpovídající povolený projektový soubor podle zmíněného formátu nebo názvu. Přílohy přidané z počítače platí pro jednu zprávu. Dokument navázaný na vlákno se posílá při dalších dotazech a může zvýšit náklady. Pro práci bez něj založte nové vlákno.
- Sdílený chat rozpozná české a anglické požadavky na vytvoření prezentace. Zkontroluje strukturovanou odpověď modelu a vytvoří upravitelný soubor. Zveřejnění v projektu je samostatné rozhodnutí uživatele. Zaškrtnutí před odesláním platí jednou. Při chybě skeneru je vhodné zopakovat pouze uložení.
- Do kontextu vstupuje Gantt dostupný konkrétnímu účtu. U velkého plánu je rozsah textu omezený a výpis je označen jako zkrácený. Výhled a skutečná práce se nesmějí zaměnit. Při otevření uložené konverzace, která čerpala z Ganttu, se přístup ověří znovu.
- Pokračování po schválení v osobní instanci vyžaduje vazbu snímku na odpovídající interaktivní požadavek, identitu a životní cyklus projektu, otisk obsahu, čas zachycení a aktuální přístup. Oprava nepovoluje libovolný historický výsledek ani cizí projekt.

## Kontroly výsledků

- Na obou instancích proběhla skutečná inference OpenAI. Ve Společné zakázce vzniklo 12 snímků, v Atlasu čtyři. V obou souborech je upravitelná tabulka, graf s vloženým sešitem a poznámky. Kopie stažené s přihlášením přes projektové přílohy souhlasí po bajtech. Oba soubory prošly kontrolou Open XML pro Office 2019 a otevřením v PowerPointu. V Pilotní zakázce vznikly tři snímky s poznámkami a jednou tabulkou. Byly otevřeny a vykresleny v PowerPointu. Po přihlášení z jiné relace jde na plátně vybrat nový soubor a otevřít dvojklikem jeho detail. Detail ukáže metadata a poznámku. Vestavěný náhled PPTX chybí. Viz `overeni-27/real` a `overeni-27/index.html`.
- Snímky ukazují skutečné výstupy. Část stránek má příliš mnoho odrážek, včetně úvodních. Pokyny k tvorbě prezentací proto upřesňují práci s úvodem, zdroji, porovnatelnými řadami a poznámkami. Schéma ani vizuální kontrola nenahrazují ověření obchodních údajů.
- V odděleném testu Playwright porovnal agent PDF z projektu s nahraným sešitem. Nabídka má hodnotu 187 EUR, sešit 134 EUR. Ověřuje se rozdíl 53 EUR v XLSX, identifikátor nabídky a částka v prezentaci, stažení po kontrole skenerem a stejné snímky po obnovení v nové kartě. Varianta s řízenou odpovědí doplňuje běh se skutečným poskytovatelem.
- Další testy pokrývají oddělené plovoucí chaty, změnu oprávnění, jednoduché konverzace, Workforce, měkké i úplné obnovení během odpovědi, spuštění workflow a procesu i součty za samostatné projekty. Podrobnosti o účtování jsou v [záznamu pro workflow a procesy](27-workflows-and-processes.md).

## Rozsah ověření

V průběhu úprav prošlo 72 jednotkových, 218 komponentových a 49 integračních testů a devět scénářů Playwright. Počty vycházejí z rozdílných názvů testů včetně parametrů. Jeden scénář procesu po změně relace prošel až po opravě a opakování. Poslední změna pokračování po schválení má samostatnou kontrolu přes 17 jednotkových a 49 integračních případů a dokončený běh z historie v osobním režimu. Testy probíhaly postupně, nikoli jako jeden kompletní běh CI.

Prošly testy kontrolních skriptů, kontrola registru vykreslování a poslední vynucení `portability-static` bez zápisu výjimek. V evidenci přenositelnosti se dvě kontroly formátu dokumentů přesunuly do `SharedDocumentRequest.cs`. Při porovnání s betou se vycházelo ze zdrojů značky `v0.3.1-beta.1` a testů vývojového sestavení. Původní binární vydání ani běžná instance 5032 nebyly předmětem tohoto běhu.
