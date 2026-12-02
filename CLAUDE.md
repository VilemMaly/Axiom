# Axiom – pokyny pro Claude

Unity RTS hra s multiplayerem (Netcode for GameObjects). Herní skripty jsou v `Assets/Skripty`.

## Nejdůležitější pravidlo: jednoduchý kód

Autor projektu kód psal téměř sám a **musí mu rozumět**. Každá změna musí být
napsaná tak, aby ji pochopil začínající programátor.

- Piš **co nejjednodušeji**. Radši o pár řádků delší a čitelný kód než chytrý a krátký.
- Řeš jen to, co je potřeba. Nepřidávej abstrakce, nové vrstvy, generika, interface,
  eventy ani návrhové vzory, pokud o to autor výslovně nepožádá.
- Nepřepisuj celé soubory ani fungující kód, který s úkolem nesouvisí. Dělej malé,
  cílené změny.
- Nepoužívej pokročilé konstrukce C#, když jde napsat obyčejný `if` / `for`:
  žádné LINQ řetězy, lambdy, pattern matching (`is X x && ...`), `switch` výrazy,
  `??=`, expression-bodied metody, tuples, lokální funkce, `static` pomocné třídy apod.
- Jedna metoda = jedna jasná věc. Krátké metody s výstižnými názvy.
- Když je změna větší, napiš na konci odpovědi krátce a česky, **co a proč** jsi změnil,
  ať se v tom autor zorientuje.

## Styl kódu (drž se existujícího)

- **Komentáře česky**, krátké, vysvětlují *proč*, ne co. Nad veřejnými/důležitými metodami
  `/// <summary>` česky (viz `Gate.cs`).
- Pole v Inspektoru: `[Header("...")]`, `[Tooltip("...")]` česky, `[SerializeField] private`.
- Názvy: třídy a metody `PascalCase`, privátní pole `camelCase`, veřejná pole/stat `PascalCase`
  (např. `MaxHealth`, `AttackRange`). Hashe animací jako
  `private static readonly int IsWalkingHash = Animator.StringToHash("isWalking");`.
- Logy ve tvaru `Debug.Log($"[NázevTřídy] zpráva česky");`.
- Krátké podmínky klidně na jeden řádek: `if (!IsServer) return;`.
- Herní typy jdou do enumů (`TroopType`, `BuildingType`, `DamageType`).
- Odsazení 4 mezery, složené závorky na novém řádku.

## Síťová logika (Netcode)

- Server rozhoduje o všem (poškození, cíle, pohyb). Klient jen posílá žádosti
  přes `ServerRpc` a zobrazuje stav.
- Stav, který musí vidět všichni (i hráči připojení později), patří do
  `NetworkVariable` s `writePerm: NetworkVariableWritePermission.Server`
  + `OnValueChanged` (vzor: `Gate.IsOpen`). Jednorázové efekty (výstřel, zvuk) přes `ClientRpc`.
- Animace řiď ze synchronizovaného stavu, ne z lokálních výpočtů na klientovi,
  jinak se host a klient rozejdou.
- Modely jednotek se v mlze války skrývají (`SetActive(false)`), Animator pak ztrácí
  parametry – po znovuzobrazení je potřeba je nastavit znovu (`Troop.RefreshAnimatorState`).

## Prefaby a assety

- Prefaby a `.controller` soubory upravuj jen když to opravdu nejde vyřešit kódem,
  a vždy řekni, co přesně jsi v nich změnil.
- Neměň soubory v `Library/`, `Packages/` ani `ProjectSettings/`, pokud o to autor nežádá.
