# Původní zadání

## Výchozí review

> Jsi senior C# architektka.
>
> Hlavní cíl je udělat review nových funkcí kolem firewall a decesion modelů a algoritmů.
>
> Jedná se především o backend části. čeho se obávám, že nemáme dostatečně otestované chování při batchování, využívání audia a obecně různých specifických kombinací.
> pokud není firewall zapnutý tak nechceme blokovat běh aplikace. pokud je zapnutý, tak musíme mít jistotu, že například batchování pokud by se standardně dělo se bude dít v efektivní synchronizací i ve vztahu k firewallu. Myslím tím, aby se nestalo, že třeba aktivace firewall způsobí, že stejně pak se budou inference posílat každá samostatně, i když třeba přišly v rámci velmi krátké doby (třeba 100ms) a tedy je možné inferenci/výpočet kolem firewallu v batchi. avšak každé posouzení ve firewall může trvat jinak a jeden prompt A třeba má výsledek za 500ms a druhý B až za 2s. nicméně pokud se třeba v těch 500ms vyhodnotil i jiný C, tak pak A a C můžou jít jako batch do inference.
> toto je jen jeden z příkladů, na které musíme v architektuře myslet. při lokálním běhu těch požadavků nebude chodit až tak moc, ale v případě nasazení jako sdílené instance pro firmu se může jednat klidně o stovky či tisíce požadavků.
> bude vhodné nyní udělat novou větev, ve které provedeš detailní analýzu a posouzení současné architektury a identifikaci slabých míst. nedělej implementace.

## Navazující zadání

> Na základě tohoto review nyní připrav detailní návrh vylepšení a doplnění architektury, způsobu jak to efektivně hodnotit a na základě toho implementační podklady, který bude řešit všechna identifikovaná slabá místa včetně testování jednotlivých kombinací a zátěže.
> pokud vidíš, že i některé části kolem této problematiky mají nedostatky, které bude vhodné prvně odstranit, tak musíme začít s těmi refaktoringy. Nesmíme nad tím stavět nějaké složité konstrukce které budou jen hotfixovat problémy v základní implementaci kolem inferencí, jejich batchování apod.
> Zatím nedělej implementaci.

## Poslední revize před implementací

> To jsou dobré poznatky a plán. Opravdu musíme uvažovat ne jen o pozitivních případech, ale i o negativních, jako je odpojení během procesování a další specifické případy.
> určitě je potřeba opravit prvně samotný mechanismus inferencí a také správně funkce či funkční celky izolovat, abychom je mohli dobře testovat a měřit.
> Toto téma se dotýká napříč celou aplikací, takže musíme mít jistotu, že nezapomeneme zvážit všechny nutné úpravy. Důležitá je také auditní stopa. jak nákladů, tak v případě aktivního firewall i záchytu a zpracování výstupu.
> Udělej ještě poslední detailní revizi plánu než se pustíme do implementace.
> Zaměř se nad analýzou dopadů a dlouhodobou údržbou a stabilitou.
> Nakonec proveď i hodnocení bezpečnosti a případné vylepšení z pohledu zabezpečení.
> Zatím nezahajuj implementaci, jen vylepši architekturu a plán.
