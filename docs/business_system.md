# Business system (`extensions/business`)

The function layer behind every shop, restaurant, pump and bank. Engine-free: it binds to the B9 **business slot contract**
(`gamesystems.business-slot.v1`: world-space metres, yaw 0 faces +z) and never builds geometry. A host registers slots; the kit
supplies hours, stock, prices, sales, eating, customer flow, robbery, fuel, banking and persistence.

```js
import { createBusinessSystem } from './extensions/business/index.js';
const biz = createBusinessSystem({
  wallet,                 // { cash, bank, spend(n, force?), earn(n), transfer(kind, n) }; omit for a standalone createLedger
  hour: () => 13.5,       // clock hour 0..24 (injected, never Date.now)
  random: Math.random,    // injected
  emit: (name, detail) => {},   // business:* events (purchase, alarm, report, fuel-end, pump-explode, open-changed, ...)
  districtPrice: { downtown: 1.2, suburbs: 1 },   // optional: price factors from the host economy
  vitals: { onHealth(n), onArmor(n), read() }     // optional host hooks for eating
});
biz.register(slot);       // a conformant slot -> a business (stock, register, staff, flow, pumps, vault, drive-thru)
biz.update(dt);           // hours, flow, robbery, fuses; returns pump explosions this step
```

## Types
Every B9 type has a definition (`TYPE_DEFS`): convenience, supermarket (grocery), liquor, fast-food (drive-thru), diner, cafe, bakery, pizza,
gas station (`fuel`), bank, ATM, pharmacy, pawn, electronics, hardware. `registerType({ id, hours, menu, robbery, flow })` plugs a
new one in for other lanes (barber, clothing, gun store, mod shop keep their own UI and reuse hours, prices and transactions).

## What it does
| area | API |
|---|---|
| hours | `isOpen(id)`, `status(id)` (`open`/`closed`/`robbed`/`heist` + reason), `setHours`, `setOpenOverride` (B9's `setOpen` mirrors this) |
| prices | `price(id,item)`, `quote`, `fuelPrice(pump)`; base x type markup x district x night surcharge, whole dollars |
| goods | `menu(id)`, `buy(id,item,qty,{consume})`, `use(item)`, `bestToEat()`; the bag is `biz.carry`, effects are `biz.vitals` |
| vitals | health, armor, **stamina** (the kit owns it) and timed buffs (`well_fed`, `second_wind`, `numb`...); host feeds sprinting |
| pawn | `pawnQuote`, `sell` (fence rate for stolen loot, limited by the till), `grantLoot` |
| drive-thru | `driveThru(id)`: `open -> add -> place -> setAtWindow -> collect` (kitchen time, pay at the window, food to the bag) |
| fuel | `biz.fuel`: `begin(pump, FuelTarget, fuel)`, `step(dt, pull)`, `end()`; pumps leak, burn, blow, chain and repair; `pumpDamage` |
| car wash | `biz.wash` hook (`start/step`), host animates |
| bank | `biz.bank`: `deposit`, `withdraw({atm})` (daily limit, off-network fee), `penalty(kind, n)` takes **wallet cash only** |
| heist | `vault(id)`: `begin({crew}) -> drill -> loot -> escape`, anchors for missions, cooldown, closes the branch |
| robbery | `aim(id,{aiming,rush})` each step; alarm at once, police report at 1.4 s, five seconds to fill, closed for the cooldown, refilled on reopen; `threat` (gunfire), `robbedElsewhere` |
| staff / flow | `staff(id)` modes (`idle/serving/hands-up/fleeing/cowering`), `flow(id).customers` with phases `arriving/queued/served/leaving/fled` and slot positions; `setActive(ids)`, `setQuality(tier)` |
| barks | `BUSINESS_BARK_CATEGORIES` (merge into the V2 barks scheduler; each falls back to a stock category), `say(id, situation)` |

Tiers change budgets (customers sustained per shop, how many shops simulate), never outcomes.

## Persistence
`capture()` / `prepareRestore(saved)` -> `{ commit }` (the checkpoint contract), schema `gamesystems.business.v1`: bank balance and ATM
usage, statement, per-business stock/register/robbery cooldown/vault, pump state, the player's bag and vitals. Unknown business ids
are ignored; an absent block resets; a bad schema throws before anything changes.

## Fuel placeholder
Pumps fill any `FuelTarget` (`state() -> {amountL, capacityL, kind}`, `refill(l, kind)`, `consume`). `createPlaceholderFuelStore` has the vehicle kit's shape until it lands
(docs/VEHICLE_SYSTEM_DIRECTION_2026-12.md).

Tests: `webxr-demo/tests/business.test.js`.
