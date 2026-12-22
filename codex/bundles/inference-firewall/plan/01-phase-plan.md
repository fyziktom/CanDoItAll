# Pořadí implementace

## Execution Order

1. [SB01 · Referenční průchod a měřitelné předání](../subbundles/01-baseline/README.md). Zachytit dnešní chování v reprodukovatelném pokusu ještě před přesunem odpovědnosti.
2. [SB02 · Identita, doručení a životnost pokusu](../subbundles/02-attempts/README.md). Ustálit, co znamená zrušení, placený pokus a poslední kontrola před předáním ve všech druzích přenosu.
3. [SB03 · Profil, výpůjčky a dostupnost modelů](../subbundles/03-profile-lifetime/README.md). Oddělit životnost skutečné konfigurace od dočasné projekce pro volání a ověřovat schopnost konkrétního modelu.
4. [SB04 · Jedno řízení kapacity fyzického zdroje](../subbundles/04-dispatch/README.md). Odstranit vnořené čekání. Všechny aktivní cesty musí mít jeden měřitelný příděl na daný fyzický účinek.
5. [SB05 · Sestavování dávek a samostatné offline úlohy](../subbundles/05-batching/README.md). Spojit připravené položky bez druhé fronty a narovnat obnovu existujícího rozdělování úloh.
6. [SB06 · Platnost politiky a audit na hranici předání](../subbundles/06-policy/README.md). Odstranit dotaz na revizi z každého vstupu a současně nedovolit novou práci podle již neúčinné politiky.
7. [SB07 · Jediný význam výsledku metody a Decision](../subbundles/07-detectors/README.md). Zajistit shodu skóre, nejistoty, eskalace a skutečných volání v každé cestě.
8. [SB08 · Vstupy, sestavený obsah a jedinečnost chatu](../subbundles/08-ingress/README.md). Přivést každou chráněnou operaci s ověřeným původem až k hranici předání a odstranit dvojí placené posouzení téhož tahu.
9. [SB09 · Hlas, média a přílohy](../subbundles/09-voice-media/README.md). Prokázat oprávnění i skutečný obsah pro každou fázi od načtení vstupu po syntézu a přehrávání.
10. [SB10 · Galerie, účtování a obnova](../subbundles/10-experiments/README.md). Odstranit čekání na nejpomalejší řádek při zachování nedělitelnosti výslovně potvrzeného exportu.
11. [SB11 · Ověření kvality a kapacity](../subbundles/11-qualification/README.md). Rozhodnout pro konkrétní kombinaci dat, modelu a zařízení na základě měření, jakou zátěž bezpečně unese.
12. [SB12 · Přechod instalací a závěrečná revize](../subbundles/12-rollout/README.md). Doložit uzavření na jednom sestavení, obnovitelnost a podmínky řízeného nasazení bez změny uživatelských politik.

## Subbundle Dependency Map

```mermaid
flowchart LR
    SB01 --> SB02 --> SB03 --> SB04 --> SB05
    SB05 --> SB06 --> SB07 --> SB08
    SB08 --> SB09 --> SB11
    SB08 --> SB10 --> SB11
    SB11 --> SB12
```

SB09 a SB10 lze rozdělit mezi různé vlastníky po zmrazení hranice SB08. Souběžné úpravy společného rozhraní, výstupů sestavení a migračního modelu serializovat. Integraci obou větví ověřit znovu společně. Pořadí logických etap není povel vydávat každý mezistav do provozu.

## Critical Subbundles

- SB01 · Před změnami musí existovat opakovatelná reference a samostatný důkaz citlivosti testu. Známé vady jsou otevřené až do své etapy.
- SB02 · Překontrolovat všechny implementace přenosu včetně historických dekorátorů a původní testy kontraktů. Otevřený přenos bez vlastníka zastavuje SB03.
- SB03 · Před SB04 znovu projít sestavení profilu pro chat, Decision, STT a obě strany relay včetně změny pověření.
- SB04 · Inventář každé aktivní cesty má potvrdit jediný příděl až do fyzického konce. Vnořený nebo obejitý příděl zastavuje dávkování.
- SB05 · Před SB06 prokázat chování s vypnutou kontrolou, bez aktivních starých front a bez delegáta převzatého od prvního uživatele.
- SB06 · Uzavřít v izolované DB migraci, restart i ztrátu potvrzení. Vyžadovat výslovné rozhodnutí o chování čistého Observe a dostupnosti při odpojení.
- SB07 · Porovnat výsledky všech spotřebitelů při změně modelu a prahů. Dříve schválený artefakt s odlišnou interpretací nelze automaticky převést do provozu.
- SB08 · Potvrdit každou položku inventáře včetně interních vstupů. Převzetí mediální části a Galerie dále vyžaduje samostatný důkaz SB09 a SB10.
- SB09 · Zahrnout prostředí nativního i sdíleného uživatele a viditelné výsledky odeslání. U nepodporované modality ověřit, že příjem končí před transportem.
- SB10 · Před SB11 vyúčtovat nebo výslovně doložit nejisté stavy všech testů po pádu a ukončit úklid izolovaných souborů.
- SB11 · Nevyhovující požadovanou konfiguraci vrátit vlastníkovi k opravě. Neověřený profil nelze schválit z výsledků jiného zařízení.
- SB12 · Žádné nevyřešené povinné scénáře. Uzavřít až po nezávislé kontrole důkazů, skutečných počtů běhů, výsledného rozdílu a úplné evidence v závěrečné zprávě.

## Phase Gates

- SB01–SB03 vyžadují důkaz účinku, izolace účtu a výpůjček. Neotevírat výkonnostní optimalizace při nejasné identitě.
- SB04–SB05 vyžadují odstranění starých čekání a ověření výběru i jednotlivých přenosů při OFF. K posouzení časování využít řízené uvolnění připravenosti a pak jej zopakovat se skutečným firewallem.
- SB06–SB08 vyžadují společnou kompozici, skutečnou transakční autoritu a žádný nepokrytý vstup. Změnu kontraktu prověřit také na dosud nemigrovaných spotřebitelích.
- SB09 a SB10 uzavřít včetně oprávnění, storna, ceny a obnovy. SB11 otevírá měření nad integrovaným kandidátem.
- SB11 a SB12 vyžadují schválená kritéria, [důkazy architektury](architecture-checkpoints.md), širokou regresi a obnovu. Bez splněné podmínky je dotčená etapa zablokovaná.

## Předávací postup pro pozdější nasazení

1. Na kopii reprezentativní instalace zaznamenat aktivní pravidla, modely, poslední známé stavy úloh a rezervace. Ověřit zálohu i její obnovu. Nacvičit přechod se zastaveným příjmem a odpojenými starými pracovníky. Přidávat pouze navazující migrace. Změnu významu starého modelu, nekompatibilitu i rozšíření pravidla vyřešit před přijetím provozu.
2. Kandidáta nejprve prověřit na izolovaném profilu s řízeným poskytovatelem. Další postup od jednoho schváleného profilu k širšímu provozu vázat na výsledky L01–L08 pro každou konfiguraci. Zachovat stávající Enforce. Vyzkoušení nového pravidla v Observe je samostatná schválená publikace.
3. Při zhoršení propustnosti zastavit rozšiřování, ověřit možnost návratu k předem kvalifikovanému nulovému oknu a zachovat všechny kontroly. Při záměně obsahu, neplatném účinku nebo nesouladu evidence zastavit dotčená předání, určit rozsah podle pokusů a vyřešit nejisté výsledky. Nikdy nevracet nezajištěný starý plánovač za běhu.
4. Návrat pravidel vydat jako novou revizi. Návrat binární verze připustit jen po kontrole kompatibility a vyřešení nových zápisů podle [postupu obnovy](../../../../docs/architecture/decision-models-prompt-firewall/17-policy-lifecycle.md). Záloha databáze sama nevrací již předané požadavky poskytovatele. Po obnově znovu spárovat stav pomocí prokázaných ID. Před otevíráním provozu vyžadovat souhlas odpovědných vlastníků služby a dat.
