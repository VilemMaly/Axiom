# Axiom – rozbor hry a návrh balancu

Dokument má dvě části:
1. **Jak hra funguje teď** (zjištěno z kódu, prefabů a assetů v `Assets/Doktriny`).
2. **Návrh** – krystaly, kapacity, ceny, statistiky, doktríny, výzkumy, AI tábory a výpočty.

Všechna čísla v návrhu jdou nastavit v Inspektoru (prefaby, ResearchDefinition,
UpgradeDefinition, DoctrineDefinition, AIPlayer). Věci, které by potřebovaly změnu kódu,
jsou výslovně označené **[kód]**.

> **Stav implementace (2026-12-07):** doktríny, výzkumy, upgrady a statistiky jsou v projektu
> (`Assets/Doktriny/<Doktrína>`, upgrady v `Assets/Doktriny/Upgrady`, cheaty v `Assets/Doktriny/cheat`).
> Rozdíly proti textu níže:
> - Rychlost pohybu ani rychlost útoku jednotek se neměnila (sedí na animace). Místo toho
>   se upravilo poškození: Tank 32, Rocket 22, Bird 8 (DPS tím vychází podobně jako v tabulce).
> - Žádné upgrady rychlosti pohybu. Nahrazeny: Ocelová lavina = Tank +25 % HP, +15 % dmg;
>   Rychlé sběrače = těžba +30 %, vykládka +20 %; Průzkumná křídla = dohled +25 %, HP +20 %;
>   Lehké slitiny → Reaktivní pancíř = Bird a Medium +20 % HP.
> - LaserTower: v klidu 3 energie/s, při střelbě 10× víc (30/s) → baterie slouží jako zásoba na boj.
> - Továrna II (tier upgrade) se nedělala; je to „Ocelová továrna“ (+50 % HP, +25 % výroba).
> - Opevněné budovy zesilují Storage, EnergyPlant, Battery a věže (ne Core) – upgrady budov
>   se aplikují jen na nově postavené budovy.

---

## 1. Jak hra funguje teď

### 1.1 Herní cyklus

1. **Start** – `GameSpawner` spawne 2 hráče na `spawn1` / `spawn2` (Mapa2: cca (-90, -99) a (93, 88), tedy
   protilehlé rohy). Hráč má odemčený výzkum **Start** (Core, EnergyPlant, Cargo).
2. **Položení Core** – Core stojí 0 coria, musí být blízko spawnu. Po dostavění dá
   `startingCorium = 1000` a sklad má kapacitu `coriumCapacity = 1000` (sklad je hned plný).
3. **Ekonomika** – Core vyrábí Cargo (10 coria/s). Cargo jezdí ke krystalu, těží
   `HarvestCoriumPerSecond` jednou za sekundu do `MaxCargo`, veze ho do skladu (Core/Storage)
   a vykládá `DepositCoriumPerSecond`. Krystal po vytěžení zůstane jako vyčerpaný.
4. **Stavba** – budova se jen položí, corium do ní musí **dovézt Cargo** (vyzvedne si ho ve skladu
   přes `Withdraw`, vyloží přes `Deposit`). Corium se tedy fyzicky přesouvá po mapě.
5. **Energie** – `MaxEnergy` začíná na 50. Core vyrábí 20/s a spotřebuje 10/s, EnergyPlant vyrábí 20/s
   a stojí 2 coria/s. Budovy, které energii spotřebují, musí být připojené do sítě (Connector/kabely).
   Battery zvyšuje max. energii o 500.
6. **Výzkum** – hráč jednou (nevratně) vybere doktrínu. Pak zkoumá vždy jen jeden výzkum:
   zaplatí corium předem a každou sekundu `energyPerSecond`. Když energie dojde, výzkum se přeruší
   a corium se nevrací. Výzkum odemyká jednotky/budovy nebo dává upgrady (`UpgradeDefinition`).
7. **Výroba jednotek** – továrny (Core, Factory, RoboFactory, AirPort) „nalévají“ corium do jednotky
   rychlostí `coriumPerSecond` (20/s, Core 10/s). Čas výroby = cena / rychlost.
   Každý typ jednotky má limit `MaxTroopAmount` (počítá se i fronta).
8. **Boj** – server řídí cíle, poškození a dosah. Pozemní vs. vzdušné jednotky (`CanAttackAir`).
   Splash u Tank/Rocket/Medium (radius 6), mina a baterie vybuchují.
   Zničená jednotka/budova nechá **Scrap** = 50 % ceny, který jde vytěžit jako krystal.
9. **Mlha války** – budovy/jednotky jsou vidět jen v dohledu nepřítele, Radar odhaluje víc.
10. **AI tábory** – `AIPlayer` postaví hotové budovy, spawne N jednotek jednoho typu
    a dává jim rozkaz (Patrol/Defend/Attack/Hold). Mrtvé jednotky obnovuje po `refillTime`,
    dokud má budovu, která je umí vyrobit. Bez budov je AI vyřazená.
11. **Konec** – hráč prohrává zničením Core (nebo kapitulací). Pak scéna Stats.

### 1.2 Aktuální čísla jednotek

| Jednotka | Cena | HP | Dmg | Útoky/s | DPS | Dosah | Dohled | Rychlost | Limit | Pozn. |
|---|---|---|---|---|---|---|---|---|---|---|
| Cargo | 120 | 70 | – | – | – | – | 12 | 7.2 | 5 | těží 15/s, nese 100, vykládá 20/s |
| Mouse | 600 | 55 | 15 | 0.25 | 3.8 | 46 | 48 | 3.3 | 10 | AA |
| Knight | 300 | 75 | 12 | 1.0 | 12 | 15 | 17 | 2.0 | 5 | AA |
| Rocket | 1000 | 105 | 24 | 0.55 | 13.2 | 22 | 24 | 2.9 | 5 | splash |
| Tank | 600 | 130 | 27 | 0.38 | 10.3 | 17 | 22 | 2.8 | 6 | splash |
| Medium | 1000 | 145 | 65 | 0.6 | 39 | 11 | 23 | 2.5 | 6 | vzdušná, splash, AA |
| Bird | 400 | 60 | 8 | 1.1 | 8.8 | 24 | 26 | 7.5 | 5 | vzdušná, AA |
| Radar | 160 | 65 | – | – | – | – | 36 | 3.2 | 5 | odhaluje miny |

### 1.3 Aktuální čísla budov

| Budova | Cena | HP | Energie | Limit | Pozn. |
|---|---|---|---|---|---|
| Core | 0 | 500 | +20 / −10 | 1 | sklad 1000, start 1000, vyrábí Cargo 10/s |
| EnergyPlant | 500 | 125 | +20 | 5 | stojí 2 coria/s |
| Storage | 500 | 150 | – | 5 | +1000 kapacity |
| Battery | 500 | 110 | – | 5 | +500 max energie, vybuchne (79 dmg, r 20) |
| Factory | 500 | 150 | −5 | 2 | Cargo, Tank |
| RoboFactory | 600 | 180 | −10 | 5 | Mouse, Knight, Rocket, Radar |
| AirPort | 600 | 100 | −10 | 3 | Bird, Medium |
| LaserTower | 500 | 160 | −6 | 8 | 18 dmg, dosah 24, jen zem |
| Wall | 500 | 300 | – | 100 | |
| Gate | 25 | 180 | – | 50 | |
| Mine | 250 | 25 | – | 10 | 100 dmg, r 8.5, neviditelná |
| Radar | 1000 | 90 | −10 | 1 | dohled 70 |
| Connector | 0 | 15 | – | 10 | |

### 1.4 Co jsem při procházení našel (problémy)

1. **Krystaly mají 100 coria** (prefab) – jedno Cargo je vytěží jedním naložením. Mapa2 nemá
   žádné krystaly, Mapa1 je testovací (7× 50 a 7× 1000).
2. **Všechny výzkumy stojí 100 coria / 30 s / 5 energie/s** a existuje jen jedna doktrína (Defense),
   která obsahuje úplně všechno. Na hráči je navíc přiřazená „Cheat“ doktrína.
3. **Nevyvážené jednotky:** Knight má na cenu 4–5× lepší poměr síla/cena než ostatní,
   Medium dělá 39 DPS (3× víc než Tank), Mouse za 600 dělá 3.8 DPS.
4. **Zeď stojí 500** a limit je 100 kusů – zeď je dražší než tovární hala.
5. **Core má jen 500 HP** a jeho zničení = prohra. Medium ho sundá za ~13 s.
6. **[kód] Energetické zaseknutí:** Core platí 10 energie/s a teprve potom vyrábí. Když výzkum
   (5/s) srazí energii pod 10, Core nezaplatí, nic nevyrobí, a energie už nikdy nenaroste
   (pokud hráč nemá EnergyPlant). Doporučení: `Core.EnergyConsumption = 0`, výroba 15 (řeší to
   jen čísly v prefabu, bez kódu).
7. **[kód] LaserTower ignoruje upgrade AttackSpeed** – `GenericAttacker` u budov používá
   `AttackCooldown`, ale `TechResolver` u budov zvyšuje `AttackSpeed`. Upgrade rychlosti střelby
   věže tedy nic neudělá. Buď v TechResolveru měnit `AttackCooldown`, nebo věžím dávat jen Damage/Range.
8. Startovní corium (1000) = kapacita Core (1000), takže všechno, co se vytěží před první
   útratou, propadne.

---

## 2. Návrh – cíle

- **Délka zápasu 20–30 minut.** Rozhodující boje kolem 12.–20. minuty.
- **Ekonomika nutí jít ven.** Bezpečné krystaly u základny vydrží ~8–10 minut, pak se musí
  bojovat o střed a o AI tábory.
- **Skrytá doktrína.** Soupeř neví, co jsem si vybral → průzkum (Bird, Radar) má smysl.
  Doktríny jsou v „měkkém“ kruhu výhod (~55:45), nic není beznadějné.
- **Každá jednotka má roli** a každá má protivníka.
- Výzkum celého stromu trvá déle než zápas → hráč musí volit, co zkoumat.

---

## 3. Krystaly a mapa (Mapa2)

### 3.1 Rozmístění

Mapa je cca 200 × 200, hráči v protilehlých rozích (SZ-JV osa), AI je teď v rohu (-80, 88).
Navrhuji **mapu otočně symetrickou kolem středu (0, 0)** a **druhý AI tábor** v rohu (85, -85),
aby měl každý hráč jeden AI tábor „po levé“ a jeden „po pravé ruce“ ve stejné vzdálenosti.

| Pole | Kde (pro hráče 1, hráč 2 zrcadlově) | Krystalů | Coria/krystal | Celkem | Vzdálenost od Core |
|---|---|---|---|---|---|
| A – Domácí | těsně u spawnu | 6 | 500 | 3 000 | ~20–25 m |
| B – Přirozená expanze | směrem do mapy, kryté terénem | 6 | 600 | 3 600 | ~60 m |
| C – Křídlo | na půl cesty k AI táboru, blíž mně než soupeři | 5 | 700 | 3 500 | ~110 m |
| D – Střed (sdílené) | (0, 0), otevřený terén | 12 | 600 | 7 200 | ~135 m od obou |
| E – AI tábor ×2 (sdílené) | rohy (-80, 88) a (85, -85) | 8 | 900 | 7 200 každý | ~180 m od obou |

**Na hráče bezpečně:** 10 100. **Sdílené:** 7 200 + 14 400 = 21 600. **Celkem na mapě ≈ 41 800**
(+ scrap z bojů = 50 % ceny všeho zničeného).

Krystaly dávej do **shluků** (2–4 m od sebe), aby u jednoho pole mohlo těžit víc Carg najednou
a aby šlo pole bránit jednou věží.

### 3.2 Proč takhle (výpočet těžby)

Navržené Cargo: těží 10/s, nese 100, vykládá 25/s, rychlost 7.
Jedna cesta = 10 s těžba + 4 s vykládka + jízda tam a zpět + ~1.5 s rozjezd/otočení.

| Vzdálenost skladu od pole | Cyklus | Coria/min na 1 Cargo |
|---|---|---|
| 25 m (domácí) | ~22 s | **~270** |
| 60 m (expanze bez skladu) | ~32 s | ~185 |
| 110 m (křídlo bez skladu) | ~46 s | ~130 |
| jakékoli pole se **Storage vedle** | ~22 s | ~270 |

→ **Storage postavený u pole je „předsunutá základna“** a dvojnásobí těžbu. Zároveň je to
cíl pro soupeřovy nájezdy. To je hlavní napětí ekonomiky.

Se 6 Cargy (limit) na blízkém poli ≈ 1 600 coria/min. Reálně (část Carg staví, jezdí, ztrácí se)
počítej **~1 000–1 300 coria/min** od 4. minuty.

### 3.3 Odhad, kdy co dojde

| Čas | Co se děje |
|---|---|
| 0:00–4:30 | Domácí pole A (3 000) – vytěžené cca ve 4.–5. minutě |
| 4:00–8:00 | Expanze B (3 600) + první Storage mimo základnu |
| 7:00–11:00 | Křídlo C (3 500) – už blízko AI tábora a směrem k soupeři |
| od ~9:00 | **Boj o střed D** (7 200) – oba tam dojedou za podobný čas |
| od ~10:00 | **Útoky na AI tábory E** – nejbohatší pole, ale chráněné |
| 20:00+ | Mapa je z velké části vytěžená, rozhoduje armáda a scrap |

Jeden hráč za 25 min utratí odhadem 25–28 tisíc (viz 7.3). Oba dohromady chtějí ~55 tisíc,
na mapě je ~42 tisíc + scrap. **Krystalů je úmyslně o něco méně, než by oba chtěli** → musí se o ně
bojovat, ale nikdo nezůstane úplně na suchu.

---

## 4. Kapacity a energie

| Co | Teď | Návrh | Proč |
|---|---|---|---|
| Core – kapacita coria | 1000 | **1500** | start 800 se vejde a ještě zbývá místo na těžbu |
| Core – startovní corium | 1000 | **800** | stačí na 2 Carga + 2 výzkumy + EnergyPlant |
| Storage – kapacita | +1000 | **+1000**, limit **5** | max. celkem 6 500 |
| Max. energie na startu | 50 | **60** | |
| Battery | +500 | **+300**, limit **4** | max. 1 260; víc baterií = větší výbuch při zničení |
| Core energie | +20 / −10 | **+15 / 0** | odstraní energetické zaseknutí (1.4 bod 6) |
| EnergyPlant | +20, −2 coria/s | **+20, −1 corium/s** | 60 coria/min za elektrárnu, ne 120 |

Energetický rozpočet:
- **Začátek:** Core 15/s stačí na výzkum T1–T2 (3–5/s) a RoboFactory.
- **Střed hry:** RoboFactory 8 + Factory 5 + 2 věže 12 + výzkum T3 8 = 33/s → **1 EnergyPlant**.
- **Konec:** + AirPort 10 + další věže + Radar 10 + výzkum T4 12 → ~65/s → **2–3 EnergyPlanty**
  (120–180 coria/min údržby). Zničené elektrárny = vypnuté továrny a věže → dobrý cíl nájezdů.

---

## 5. Statistiky – základ (bez výzkumu)

### 5.1 Jednotky

Pravidlo: síla ≈ √(HP × DPS). Levné jednotky jsou efektivní, drahé mají speciální výhodu
(dosah, splash, létání). Souboj 6 vs 6 Knightů má trvat ~15 s, ne 5 s.

| Jednotka | Cena | Čas výroby* | HP | Dmg | Útoky/s | DPS | Dosah | Dohled | Rychlost | Limit | Role |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Cargo | 150 | 15 s (Core) | 120 | – | – | – | – | 14 | 7.0 | 6 | těžba, stavba, opravy (20/s) |
| Knight | 200 | 10 s | 140 | 10 | 1.0 | 10 | 15 | 18 | 3.0 | 12 | levná pěchota, AA |
| Mouse | 350 | 18 s | 70 | 45 | 0.25 | 11 | 40 | 44 | 3.0 | 6 | odstřelovač, AA, přestřelí věž |
| Tank | 450 | 23 s | 380 | 30 | 0.4 | 12 + splash | 18 | 22 | 3.2 | 8 | tank, drtí shluky pěchoty |
| Rocket | 650 | 33 s | 180 | 40 | 0.3 | 12 + splash | 30 | 30 | 2.8 | 5 | dělostřelectvo, obléhání (dosah > věž) |
| Bird | 300 | 15 s | 90 | 6 | 1.5 | 9 | 20 | 28 | 7.5 | 8 | rychlý nájezdník, průzkum, AA |
| Medium | 900 | 45 s | 450 | 35 | 0.6 | 21 + splash | 12 | 24 | 3.0 | 4 | těžký bombardér |
| Radar (j.) | 200 | 10 s | 90 | – | – | – | – | 40 | 4.0 | 2 | průzkum, odhalí miny |

\* továrna 20 coria/s, Core 10 coria/s.

**Kdo na koho:**
- Knight > Bird, Mouse (zblízka) – prohrává s Tankem (splash).
- Tank > Knight – nemůže střílet do vzduchu → prohrává s Medium/Bird.
- Mouse > Tank, Rocket (přestřelí je) – prohrává s rychlými Birdy a Knighty, kteří se dostanou blízko.
- Rocket > věže a budovy (dosah 30 > 24) – bez doprovodu snadná kořist.
- Bird > Cargo, Radar, nechráněné elektrárny – prohrává s Knightem/Mouse.
- Medium > pozemní armáda bez AA – prohrává s Mouse + Knight.

### 5.2 Budovy

| Budova | Cena | HP | Energie | Limit | Pozn. |
|---|---|---|---|---|---|
| Core | 0 | **2000** | +15 | 1 | sklad 1500, start 800, Cargo 10 coria/s |
| EnergyPlant | 300 | 250 | +20 | 5 | −1 corium/s |
| Storage | 250 | 350 | – | 5 | +1000 kapacity |
| Battery | 250 | 150 | – | 4 | +300 max energie, výbuch 80 dmg r 15 |
| Connector | 25 | 60 | – | 15 | |
| RoboFactory | 500 | 600 | −8 | 2 | Knight, Mouse, Rocket, Radar; 20 coria/s |
| Factory | 600 | 700 | −5 | 2 | Cargo, Tank; 20 coria/s |
| AirPort | 800 | 450 | −10 | 2 | Bird, Medium; 20 coria/s |
| LaserTower | 400 | 600 | −6 | 8 | 20 dmg, 1 výstřel/s, dosah 24, dohled 28 |
| Wall | **50** | 800 | – | 100 | |
| Gate | 80 | 800 | – | 20 | |
| Mine | 150 | 25 | – | 10 | 120 dmg, r 8.5, pojistka 2 s |
| Radar (b.) | 700 | 250 | −10 | 1 | dohled 70 |

---

## 6. Doktríny

Všechny 4 typy z `DoctrineType` (Iron, Logistics, Energy, Defense) dostanou vlastní
`DoctrineDefinition`. Každá doktrína má **celý strom** (dostane se ke všem jednotkám),
ale **v jiném pořadí, za jinou cenu a s vlastními upgrady**. Výzkum může být ve více doktrínách
(server kontroluje jen to, jestli ho vybraná doktrína obsahuje) → společné výzkumy stačí vytvořit jednou.

### 6.1 Kruh výhod (měkký, ~55:45)

```
  Železo ──porazí──> Logistika ──porazí──> Obrana ──porazí──> Energie ──porazí──> Železo
  (Železo vs Obrana a Logistika vs Energie jsou vyrovnané)
```

- **Železo > Logistika:** brzký tlak tanky rozbije slabě bráněné expanze a Carga.
- **Logistika > Obrana:** obrana se zabetonuje, logistika vytěží střed i AI tábory a přeroste ji.
- **Obrana > Energie:** Mouse s dosahem a věže sestřelují letadla, která chrání drahé elektrárny.
- **Energie > Železo:** Tank a Rocket nestřílí do vzduchu, Medium je rozbombarduje.

Protože doktrína je skrytá, vyplatí se **průzkum** a hráč musí reagovat podle toho, co uvidí
(např. Železo proti letadlům rychle zkoumá Mouse).

### 6.2 Úrovně výzkumu (ceny)

| Úroveň | Corium | Čas | Energie/s | Energie celkem |
|---|---|---|---|---|
| T1 | 150–250 | 20–30 s | 2–3 | 40–90 |
| T2 | 300–450 | 35–45 s | 4–5 | 140–225 |
| T3 | 500–700 | 50–60 s | 6–8 | 300–480 |
| T4 | 800–1100 | 70–90 s | 10–12 | 700–1080 |

T3 už potřebuje EnergyPlant nebo Battery, T4 obojí → výzkum je navázaný na infrastrukturu,
kterou jde soupeři rozbít.

### 6.3 Společné výzkumy (ve všech 4 doktrínách)

| # | Výzkum | Vyžaduje | Corium | Čas | E/s | Efekt |
|---|---|---|---|---|---|---|
| S0 | Start | – | – | – | – | startovní (Core, EnergyPlant, Cargo) |
| S1 | Sklady | Start | 150 | 20 | 2 | Storage, Battery |
| S2 | Robotovna | Start | 200 | 25 | 3 | RoboFactory, Knight |
| S3 | Zdi a brány | S1 | 150 | 20 | 2 | Wall, Gate |

### 6.4 ŽELEZO (Iron) – „Ocelová pěst“

Těžká pozemní armáda, tanky dřív než ostatní, odolnost. Slabina: letectvo až úplně na konci,
žádné miny.

| # | Výzkum | Vyžaduje | Corium | Čas | E/s | Efekt |
|---|---|---|---|---|---|---|
| I1 | Tanková továrna | S2 | 300 | 35 | 4 | Factory, Tank |
| I2 | Kalené pláty | I1 | 300 | 40 | 4 | Tank +20 % HP, Knight +20 % HP |
| I3 | Odstřelovač | S2 | 300 | 35 | 4 | Mouse |
| I4 | Těžké granáty | I2 | 400 | 45 | 5 | Tank +25 % Damage |
| I5 | Výrobní linka | I1 | 400 | 45 | 5 | Factory a RoboFactory ProductionSpeed +30 % |
| I6 | Raketomet | I4 | 500 | 50 | 6 | Rocket |
| I7 | Radar | I3 | 400 | 40 | 5 | Radar (budova i jednotka) |
| I8 | Pancéřovaný rytíř | I2 | 450 | 50 | 6 | Knight +40 % HP |
| I9 | Laserová věž | S3 | 500 | 50 | 6 | LaserTower |
| I10 | Dlouhé hlavně | I6 | 600 | 60 | 8 | Rocket +20 % AttackRange (30 → 36) |
| I11 | Továrna II | I5 | 600 | 60 | 8 | Factory tier 2, Factory +50 % HP, ProductionSpeed +25 % |
| I12 | Ocelová lavina | I8, I11 | 800 | 80 | 10 | Tank +20 % MovementSpeed, +25 % HP |
| I13 | Letiště | I7 | 900 | 90 | 12 | AirPort, Bird |
| I14 | Těžký bombardér | I13 | 1000 | 90 | 12 | Medium |

**Doporučené pořadí:** S2 → I1 → I2 → I3 → I4 → S1 → I5 → I6 → I8 → I10 → …
**Power spike:** ~8.–12. min (vylepšené tanky + první Rockety).

### 6.5 LOGISTIKA (Logistics) – „Rychlá ruka“

Ekonomika, rychlost, nájezdy Birdy. Slabší bojové upgrady, žádné miny.

| # | Výzkum | Vyžaduje | Corium | Čas | E/s | Efekt |
|---|---|---|---|---|---|---|
| L1 | Rychlé sběrače | Start | 200 | 25 | 3 | Cargo +30 % HarvestSpeed, +15 % MovementSpeed |
| L2 | Velký náklad | L1 | 300 | 35 | 4 | Cargo +50 % CargoCapacity, +40 % DepositSpeed |
| L3 | Letiště | S1 | 450 | 45 | 5 | AirPort, Bird |
| L4 | Radar | S1 | 300 | 35 | 4 | Radar (budova i jednotka) |
| L5 | Výrobní linka | L2 | 400 | 45 | 5 | Core ProductionSpeed +50 %, AirPort a RoboFactory +25 % |
| L6 | Průzkumná křídla | L3 | 350 | 40 | 5 | Bird +15 % MovementSpeed, +25 % SightRange |
| L7 | Pancéř sběračů | L2 | 300 | 35 | 4 | Cargo +60 % HP, +50 % RepairPower |
| L8 | Odstřelovač | S2 | 400 | 40 | 5 | Mouse |
| L9 | Roj | L6 | 500 | 50 | 6 | Bird +30 % Damage, +15 % AttackSpeed |
| L10 | Tanková továrna | L5 | 500 | 50 | 6 | Factory, Tank |
| L11 | Hlubinná těžba | L7 | 600 | 60 | 8 | Cargo +30 % HarvestSpeed, +25 % CargoCapacity |
| L12 | Laserová věž | S3 | 500 | 50 | 6 | LaserTower |
| L13 | Raketomet | L10 | 800 | 70 | 10 | Rocket |
| L14 | Těžký bombardér | L9 | 900 | 80 | 10 | Medium |

**Doporučené pořadí:** L1 → S2 → L2 → S1 → L3 → L6 → L5 → L9 → …
S L1 + L2 + L11 těží Cargo ~2.2× rychleji (≈ 590 coria/min z blízkého pole).
**Power spike:** ekonomika kolem 6.–10. min, armáda až později.

### 6.6 ENERGIE (Energy) – „Přetížení“

Letectvo a energetické zbraně. Výzkumy jsou **levnější v coriu, ale žerou víc energie** →
potřebuje elektrárny a baterie, které jsou zranitelné (a baterie vybuchují).

| # | Výzkum | Vyžaduje | Corium | Čas | E/s | Efekt |
|---|---|---|---|---|---|---|
| E1 | Letiště | S1 | 350 | 35 | 5 | AirPort, Bird |
| E2 | Laserová věž | S1 | 300 | 35 | 5 | LaserTower |
| E3 | Přetaktování | E1 | 350 | 40 | 6 | Bird +25 % AttackSpeed |
| E4 | Těžký bombardér | E1 | 550 | 55 | 8 | Medium |
| E5 | Radar | S1 | 300 | 35 | 5 | Radar (budova i jednotka) |
| E6 | Plazmové jádro | E4 | 550 | 60 | 9 | Medium +25 % Damage |
| E7 | Odstřelovač | S2 | 350 | 40 | 5 | Mouse |
| E8 | Gaussův urychlovač | E7 | 450 | 50 | 7 | Mouse +30 % Damage, +20 % AttackSpeed |
| E9 | Lehké slitiny | E3 | 400 | 45 | 7 | Bird a Medium +20 % MovementSpeed |
| E10 | Rychlá montáž | E4 | 450 | 50 | 8 | AirPort ProductionSpeed +40 % |
| E11 | Fokusované čočky | E2 | 500 | 60 | 9 | LaserTower +30 % Damage, +15 % AttackRange |
| E12 | Těžký trup | E6 | 700 | 80 | 12 | Medium +30 % HP |
| E13 | Tanková továrna | S2 | 650 | 60 | 9 | Factory, Tank |
| E14 | Raketomet | E13 | 850 | 80 | 12 | Rocket |

**Doporučené pořadí:** S1 → E1 → S2 → E3 → E4 → E6 → E10 → …
**Power spike:** ~12.–16. min (Medium s upgrady). Do té doby zranitelný.

### 6.7 OBRANA (Defense) – „Pevnost“

Věže, zdi, miny, opravy, odstřelovači; pozdě silné dělostřelectvo pro protiútok.
Umí stavět „mini pevnosti“ u krystalů. Slabina: pomalá expanze, drahé letectvo.

| # | Výzkum | Vyžaduje | Corium | Čas | E/s | Efekt |
|---|---|---|---|---|---|---|
| D1 | Laserová věž | S1 | 200 | 25 | 3 | LaserTower |
| D2 | Miny | S3 | 200 | 25 | 3 | Mine |
| D3 | Odstřelovač | S2 | 300 | 35 | 4 | Mouse |
| D4 | Zesílené zdi | S3 | 250 | 30 | 3 | Wall a Gate +50 % HP |
| D5 | Opravárenské drony | Start | 250 | 30 | 3 | Cargo +60 % RepairPower |
| D6 | Fokusované čočky | D1 | 450 | 45 | 6 | LaserTower +25 % Damage, +15 % AttackRange (24 → 27.6) |
| D7 | Radar | S1 | 350 | 35 | 5 | Radar (budova i jednotka) |
| D8 | Dalekohled | D3 | 450 | 45 | 6 | Mouse +15 % AttackRange, +25 % Damage |
| D9 | Opevněné budovy | D4 | 500 | 50 | 7 | Core, Storage, EnergyPlant +50 % HP |
| D10 | Tanková továrna | S2 | 500 | 50 | 6 | Factory, Tank |
| D11 | Raketomet | D10 | 700 | 60 | 8 | Rocket |
| D12 | Obléhací baterie | D11 | 800 | 70 | 10 | Rocket +20 % AttackRange, +20 % Damage |
| D13 | Letiště | D7 | 800 | 70 | 10 | AirPort, Bird |
| D14 | Těžký bombardér | D13 | 1100 | 90 | 12 | Medium |

**Doporučené pořadí:** S1 → D1 → S2 → D3 → S3 → D2 → D6 → D8 → …
**Power spike:** obranně od začátku, útočně až ~16.+ min (Rockety s dosahem 36).

### 6.8 Souhrn stromů

| Doktrína | Výzkumů (vč. společných) | Corium celkem | Čas celkem |
|---|---|---|---|
| Železo | 17 | ~7 950 | ~14 min |
| Logistika | 17 | ~7 700 | ~13.5 min |
| Energie | 17 | ~7 200 | ~13.5 min (ale ~6 500 energie) |
| Obrana | 17 | ~7 400 | ~13 min |

Protože výzkum běží jen jeden a hráč ho občas nestíhá platit, za 25 min stihne cca **60–75 % stromu**.
Volba pořadí je tedy skutečné rozhodnutí.

---

## 7. Výpočty – průběh zápasu

### 7.1 Otevření (navržená čísla)

| Čas | Akce | Corium ve skladu (cca) |
|---|---|---|
| 0:00 | Core položen → 800. Fronta 2× Cargo (300). Výzkum S1 nebo S2 (150–200) | ~330 |
| 0:15 / 0:30 | 1. a 2. Cargo těží domácí pole | |
| 0:30–1:00 | Další 2 Carga (300), druhý výzkum | ~200 + těžba |
| ~1:00 | 4 Carga ≈ 900–1000 coria/min | |
| 1:30 | EnergyPlant (300) – Carga ho postaví za ~20 s | |
| 2:00–2:30 | RoboFactory (500), první Knighti | |
| 3:00 | 6 Carg ≈ 1 300 coria/min, Storage (250) | |
| 4:30 | Domácí pole dochází → Storage u expanze B | |

### 7.2 Doba výzkumu vs. těžba

- Při ~1 100 coria/min je **T1 výzkum = ~10 s těžby**, T2 ~20 s, T3 ~35 s, T4 ~55 s.
  Výzkum je levný v coriu, ale **drahý v čase a energii** – omezuje ho fronta (jeden najednou) a energie.
- Corium jde hlavně do **armády** (≈ 50 %) – tak to má být, výzkum armádu jen zlepšuje.

### 7.3 Rozpočet hráče za 25 minut (odhad)

| Položka | Corium |
|---|---|
| Výzkum (~70 % stromu) | ~5 500 |
| Budovy (2 Storage, Battery, 2–3 EnergyPlant, RoboFactory, Factory/AirPort, 3–4 věže, zdi) | ~5 500 |
| Údržba elektráren (2 × 1/s × ~18 min) | ~2 200 |
| Carga (6 + náhrady) | ~1 200 |
| Armáda (3–4 vlny po ~3 000) | ~11 000–13 000 |
| **Celkem** | **~25 000–28 000** |

Hráč vytěží za 25 min při ~1 100/min zhruba **~25 000**, pokud udrží Carga a expanduje.
Sedí to – kdo přijde o Carga nebo o střed, nemá na všechno.

---

## 8. AI tábory

AI budovy nepotřebují energii ani sklad (`Building.Update` pro `IsAi` je vždy funkční),
takže **AI může mít i LaserTower**.

### 8.1 Návrh jednoho tábora (oba stejné)

| Co | Nastavení |
|---|---|
| Krystaly | 8 × 900 = 7 200 (nejbohatší pole na mapě) |
| Budovy | Core (2000 HP), RoboFactory (600 HP), 1× LaserTower (600 HP) u krystalů |
| AIPlayer #1 („obrana“) | Knight × 4, task **Defend**, refillTime **40 s** |
| AIPlayer #2 („odstřelovači“) | Mouse × 2, task **Hold** u krystalů, refillTime **60 s** |
| Výzkumy AI | žádné (volitelně viz 8.3) |

Dva `AIPlayer` se stejným `teamId` → jeden tábor se dvěma druhy jednotek. RoboFactory umí
Knight i Mouse, takže obnova funguje oběma.

Teď je na Mapa2 AI: Mouse × 2, refill **10 s** → to je moc rychlé, jednotky by se obnovovaly
skoro hned. Navrhuji 40–60 s.

### 8.2 Jak silný tábor je

- Obránci: 4 Knight + 2 Mouse + věž = ~1 600 HP, ~82 DPS (věž 20 + Knight 40 + Mouse 22).
- Hráč to dobyje s armádou za **~2 500–3 000 coria** (např. 6 Knightů + 2 Tanky + 1 Rocket na věž)
  se ztrátou 2–3 jednotek. To je reálné v **9.–12. minutě**.
- Odměna: pole 7 200 + scrap z RoboFactory (300) a věže (200) + scrap z mrtvých AI jednotek.
- Zničením RoboFactory se AI přestane obnovovat → hráč si tábor „zabere“, ale musí ho
  bránit před soupeřem (u tábora už je zničená věž, je tedy dobré si postavit vlastní).

### 8.3 Volitelně [kód]
- AI tábor po 12. minutě dostane 1 výzkum (např. Knight +20 % HP) → kdo čeká, má to těžší.
- AI Core by mohl dropnout extra scrap (např. 1 000) jako odměnu za vyřazení tábora.

---

## 9. Proč to bude napínavé (shrnutí)

1. **Domácí krystaly dojdou** → do 10. minuty musí oba ven. Expanze = Storage = zranitelný cíl.
2. **Střed a AI tábory** jsou přirozená bojiště a nutí rozhodovat: bojovat se soupeřem, nebo s AI?
3. **Skrytá doktrína** + kruh výhod → průzkum a reakce.
4. **Energie** je druhá ekonomika: elektrárny a baterie jsou cíle nájezdů, bez energie stojí výzkum,
   věže i továrny. Baterie vybuchují.
5. **Scrap** z bitev vrací 50 % – vítěz bitvy dostane surovinu navíc, ale musí pole udržet.
6. **Každá jednotka má protivníka**, takže „jen spamovat Knighty“ nefunguje.

---

## 10. Co konkrétně změnit (checklist)

Prefaby:
- [ ] `Corium.prefab` – výchozí `SpawnAmount` 500 (na mapě pak 500/600/700/900 dle pole).
- [ ] Jednotky a budovy dle tabulek 5.1 a 5.2 (Cost, MaxHealth, Damage, AttackSpeed, AttackRange,
      SightRange, NavMesh speed, MaxTroopAmount / RequiredCorium, MaxBuildingAmount, energie).
- [ ] `Core.prefab` – coriumCapacity 1500, startingCorium 800, MaxHealth 2000,
      EnergyProduction 15, EnergyConsumption 0.
- [ ] `PlayerResources` – startingEnergy 60.

Výzkum:
- [ ] Vytvořit 4 `DoctrineDefinition` (Iron, Logistics, Energy, Defense) a přiřadit je na Player prefab
      místo Cheat + Defense.
- [ ] Upravit stávající ResearchDefinition (Storage, RoboFactory, Wall … ) dle tabulek, chybějící vytvořit.
- [ ] Vytvořit UpgradeDefinition pro upgrady (každý řádek „+X %“ = jedno UpgradeDefinition, Percentage).
- [ ] Cheat výzkumy nechat jen pro testování (mimo doktríny).

Mapa2:
- [ ] Rozmístit krystaly dle 3.1 (otočná symetrie kolem středu).
- [ ] Přidat druhý AI tábor v rohu (85, -85), nastavit oba dle 8.1.

Kód (volitelné):
- [ ] LaserTower a upgrade AttackSpeed (1.4 bod 7).
- [ ] AI zesílení v čase / bonus scrap (8.3).
