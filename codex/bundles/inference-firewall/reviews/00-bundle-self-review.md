# Revize připravenosti podkladů

## QA Review

- Původní zadání a šest bodů N jsou spojené s dvanácti ověřitelnými požadavky. [Mapa](../traceability/01-requirement-traceability.md) zahrnuje i pozdní dokončení, omezení mediálních vstupů, nedostatek důkazů a chybu po fyzickém přijetí.
- Dostupný výběr 597 + 193 je pouze inventář. Nové případy musí ověřit skupiny T, P, Q, V a L. Skutečné výsledky, datum a sestavení nelze doplnit před provedením.
- U hlasu, výběru modelů, politiky, chatu a Galerie je součástí akceptace viditelný výsledek a účinek na backendu. Příprava nezavádí nový layout ani úpravu knihovny komponent.

## Senior C# Blazor Architect Review

- [Architektonická kontrola](csharp-architecture-gate.md) vyžaduje před slučováním stabilní pokus, výpůjčku a přidělení prostředku. Zachovává omezení domén a nepřidává společnou frontu nad stávajícími čekáními.
- Předpoklady pro nové kanály, chování Observe a automatické odeslání hlasu jsou výslovné návrhy. Vyžadují věcné schválení před odpovídající změnou.

## Senior Manager Review

- Etapy jsou sériové do SB08, následně lze oddělit média a experimenty. Obě větve se setkají před kvalifikací. Neprovedenou kvalifikaci nelze uzavřít odhadem.
- K zahájení první etapy po pokynu stačí izolovaný řízený transport a dostupné zdroje. Pro vydání jsou navíc potřeba konkrétní cíle služby, kvalifikační data a prostředí. Dokud chybějí, není známá udržitelná rychlost ani vhodné produkční okno.

**Závěr přípravy.** Podklady dávají samostatně proveditelný první krok. Žádná etapa implementace, provozní změna ani vydání nebyly zahájeny.
