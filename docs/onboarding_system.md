# Onboarding: controls sheet, first-run tips, key prompts

`extensions/onboarding` teaches a game's controls without a manual. It is DOM only: a `document` is passed in, and there is no
renderer, physics or game type in it. The game owns the words and the rules for when a tip is done; the extension owns the order,
persistence, skipping and the markup. First used by OpenCity (lane P1, after a playtest where the player could not find out how to
steal a car).

| Piece | File | What it does |
| --- | --- | --- |
| `createControlsSheet` | `sheet.js` | Grouped controls list in a modal `<dialog>`, opened by a key (OpenCity: F1 or Tab) or a pause menu. |
| `sectionCards` | `sheet.js` | The same section cards, for a pause-menu page that shows the list inline (wrap them in `.onboarding-grid`). |
| `createHintSequence` | `hints.js` | First-run tips: ordered, each waits for the player to do the thing, skippable, never repeated. Pure logic. |
| `createHintCard` | `card.js` | The on-screen card for the current tip ("Tip 2 of 8"), with a footer of key caps. |
| `createKeyRow` | `keys.js` | A row of `[keys] action` chips (a context hint bar). Rebuilds the DOM only when the content changes. |
| `createPrompt` / `splitPrompt` | `keys.js` | One context prompt (`[F] Steal car`). Accepts `{ keys, action }` or an existing `"J · Use ATM"` string. |
| `keyCaps` | `keys.js` | A fragment of `<kbd>` caps joined by `' + '` (or any joiner). |
| `ensureStyle` | `style.js` | Injects the default look once per document. |

## Controls sheet

```js
import { createControlsSheet } from './extensions/onboarding/index.js';
const sheet = createControlsSheet({
  document, title: 'Controls', intro: 'Keys follow your remapping.',
  sections: [
    { title: 'On foot', rows: [{ keys: ['W', 'A', 'S', 'D'], action: 'Walk' }, { keys: ['Shift'], action: 'Sprint' }] },
    { title: 'Cars', rows: [{ keys: ['F'], action: 'Steal a car' }], note: 'A moving car has to stop first.' },
  ],
  closeKeys: ['F1', 'Tab', 'Escape'],
  onOpen() { pauseGame(); }, onClose() { resumeGame(); },
});
sheet.toggle(); sheet.setSections(next); sheet.dispose();
```

The game builds the rows from its bindings, so remapped keys show as remapped; call `setSections` after a rebind. The sheet
closes on its close keys, the Close button, Escape (the dialog's `cancel`) and a backdrop click. The key that opened it is
ignored for 150 ms so a held or repeated press does not close it again at once. Opening the sheet is the game's job (a `keydown`
listener): the extension does not take a key on its own.

## First-run tips

```js
const tips = createHintSequence({ steps, storage: localStorage, key: 'game.tips', enabled: !testPage });
const card = createHintCard({ document, parent: hud, footer: [{ keys: ['F1'], action: 'all controls' }, { keys: ['Backspace'], action: 'skip tips' }] });
// every rendered frame (or tick):
card.show(tips.update(context, nowMs), tips.index, tips.total);
// on the skip key: tips.skip();   "show tips again" in a menu: tips.restart();
```

A step is `{ id, text, keys?, when?(ctx), done?(ctx, progress), skipIf?(ctx), minMs = 2500, maxMs = Infinity }`:

- `when`: the tip waits, hidden, until this is true (near a car).
- `done`: the player did it. `progress` is a per-step scratch object.
- `minMs`: shown at least this long, so a tip the player already satisfies is still read.
- `maxMs`: advance anyway after this long, for tips that only explain.
- `skipIf`: passed over without being shown (a radio tip when the player is not in a car).

The sequence stores `{ finished, skipped, done: [ids] }` under `key`, so a finished or skipped run never returns and a run cut short
by a reload picks up at the first tip not yet done. It has no clock and no DOM of its own: the game passes `now` and a context
object it builds from its own state. `suspend()` / `resume()` hide the tips while a menu or cut-scene is up.

## Key rows and prompts

```js
const bar = createKeyRow(element, { itemClass: 'hint-item' });
bar.set([{ keys: ['W', 'A', 'S', 'D'], action: 'Move' }, { keys: ['RMB', 'LMB'], joiner: ' / ', action: 'Aim / fire' }]);
const prompt = createPrompt(element);
prompt.set({ keys: ['F'], action: 'Steal car (pull the driver out)' });
prompt.set('J · Use ATM · Quay Credit'); // split into a J cap and the text
prompt.set(null);                        // hidden
```

`set` compares a signature of the content and touches the DOM only when it changed, so it is fine to call every frame. A prompt
also redraws when something else emptied its element. `splitPrompt` only treats the head as keys when every part matches a key
label (a letter, digit, punctuation key, `F1`-`F12`, Shift, Space, Tab, Esc, Enter, Ctrl, Alt, Backspace, LMB, RMB, MMB, Wheel or
an arrow), so `"Wren Market · closed"` stays plain text.

## Theming

Every colour is a custom property with a fallback. Set them on `:root` (the sheet is appended to `document.body`) to match the
HUD:

```css
:root { --onboarding-accent: #f0c77e; --onboarding-panel: #141e21f5; --onboarding-text: #f7f5ef;
        --onboarding-muted: #c3cbc4; --onboarding-rule: #e6ebdc42; }
```

Classes: `.onboarding-sheet` (pass `className` to add the game's own), `.onboarding-grid`, `.onboarding-hint`,
`.onboarding-step`, `.onboarding-keys`, `.onboarding-close`. The tips card is `position: absolute` near the top centre of its
parent and ignores the pointer.

## Cost

Nothing runs per frame except the calls the game makes: `update` is a few comparisons, `set`/`show` one string compare unless
the content changed. No timers, no listeners except the sheet's own dialog events.

## Tests

`node --test tests/onboarding.test.js`: tip ordering, minimum and maximum times, `when`/`skipIf`, skipping and persistence,
restart, prompt splitting.
