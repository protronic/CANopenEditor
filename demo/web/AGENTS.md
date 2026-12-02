# AGENTS.md: display texts and menus (`meta.json`) in a web application

Instructions for coding agents (and people) who write a web application that
shows or edits values of a CANopen device. All texts that belong to object
dictionary entries (labels, units, value texts such as Off / On, help texts),
the scaling of displayed values, the access levels (who may see and who may
change an entry) and the menus come from JSON files that
EDSSharp generates from the same sources as the firmware. A web page and the
display of the device therefore show the same texts. This file says how to use
the JSON and what not to do.

It is the web counterpart of [`../meta/AGENTS.md`](../meta/AGENTS.md)
(`meta.c` / `meta.h` for a display with LVGL); the object dictionary in
firmware is covered by [`../AGENTS.md`](../AGENTS.md).

To use it, copy this file together with `meta.ts` and `meta.test.ts` into the
web project, or append it to the `AGENTS.md` in its root. Adapt the paths in
"Regenerating" once.

## Files

| File | Origin | Edit? |
|---|---|---|
| `<device>.xdd` | Object dictionary, edited in the CANopen Editor | only in the editor |
| `<device>.xui` | User interface file: the texts and the menu structure, edited in the tabs *Localization* and *Menu Structure* of the editor | only in the editor |
| `meta.json` | Generated from the `.xui` by EDSSharp: all texts in all languages, the access levels, the text settings and the menu structure | **never** |
| `OD.json` | Generated from the object dictionary by EDSSharp: all objects with data types, access rights, limits and UI addresses | **never** |
| `meta.ts` | Module that reads both files and answers like `meta.c` in firmware; no dependencies | only together with its tests |
| `meta.test.ts` | Tests of `meta.ts` | yes |

Both JSON files have the same format (CANopenNode protobuf as JSON, message
`CanOpenDevice`; see `docs/meta-texts.md` of protronic/CANopenEditor):

```json
{
  "objects": {
    "2100": {
      "name": "Temperatur",
      "objectType": "OBJECT_TYPE_VAR",
      "subObjects": { "00": { "dataType": "INTEGER16", "sdo": "ACCESS_SDO_RO", "lowLimit": "", "highLimit": "" } },
      "meta": {
        "texts": { "label:de": "Temperatur", "label:en": "Temperature", "unit:de": "°C", "value.1:de": "Ein" },
        "metaRef": "",
        "textExport": [ "tooltip" ],
        "multiplier": "0.1",
        "accessRead": "",
        "accessWrite": "1"
      }
    }
  },
  "textInfo": {
    "languages": [ "de", "en" ],
    "fallbackLanguage": "de",
    "menuStructure": {
      "menus": [
        { "id": "0", "parentId": "", "label": "Mainmenu", "labels": { "de": "Hauptmenü" }, "items": [] },
        { "id": "1", "parentId": "0", "label": "Menu 1", "labels": { "de": "Messwerte" }, "items": [ "0x2100", "0x2001:01" ] }
      ]
    }
  }
}
```

Objects are keyed by the index as four hex digits, sub entries by the sub-index
as two. The texts of a VAR and of an ARRAY / RECORD itself are in `meta` of the
object, those of a sub entry in `meta` of the sub entry. `meta.ts` hides all
of this; application code does not read the JSON directly (rule 2).

## Rules

1. **No text for an object dictionary entry as a string literal.** Labels,
   units, value texts and help texts come from `Meta`, not from templates,
   components or the translation files of the application. The same holds for
   scale factors and decimal places: use `format()`, `formatValue()` and
   `toRaw()`, never a hard-coded `/ 10` or `toFixed(1)`. The application's own
   texts (buttons, page titles, error messages) stay in its own translation
   mechanism.
2. **Read the JSON only through `meta.ts`.** No `objects['2100'].meta.texts`
   and no key like `'label:' + language` in application code: that skips the
   fallback language, the UI addresses and the difference between a VAR and
   an ARRAY. If the module lacks something, extend it there with a test.
3. **Never edit `meta.json` or `OD.json`.** A wrong or missing text is fixed in
   the `.xui` (editor), then the files are regenerated. If you cannot do that,
   say which entry, language and text kind is affected. Do not work around it
   with a literal or a second lookup table.
4. **Every text can be missing.** `text()`, `valueText()` and `menuLabel()`
   return `undefined`; `find()`, `findObject()` and `item()` return
   `undefined` for an unknown address. Every function of `Meta` accepts
   `undefined` as entry, so pass the result on and check the text. Show a
   missing label as the address (`item.address`), so the gap is visible; do
   not invent a text and do not show the technical `name` as if it were a
   label (it is not translated).
5. **Pick the entry by address.** `find(index, subIndex)` for a value (VAR:
   sub-index 0) and `findObject(index)` for the title of an ARRAY / RECORD.
   Both follow the *UI address* of the object dictionary: when 0x1401 uses the
   texts of 0x1400, `find(0x1401, 1)` returns the entry of 0x1400:01. This
   needs `OD.json`, so always pass both files to `new Meta(meta, od)`.
6. **Texts are plain text.** Put them into the page as text (`textContent`,
   template interpolation), never as HTML (`innerHTML`, `v-html`,
   `[innerHTML]`). They are entered by people in an editor and may contain
   `<` or `&`.
7. **One language for all meta texts.** `setLanguage(code)` selects it;
   `languages` lists what the files have. Texts are returned as strings, so
   render again after a change. If the language of the application is not in
   the files, keep the fallback language (see "Language"). Store the choice as
   its code (`"de"`).
8. **A position in a selection list is not the value.** Fill lists with
   `values(entry)` and write the `value` of the chosen option; values may be
   0, 1, 5 or -1.
9. **The menus come from the menu structure.** Which menus exist, their
   order and labels, and which entries a menu shows are defined in the editor
   (tab *Menu Structure*).
   - Build navigation and pages by walking `mainMenu`, `children` and `items`.
     No menu tree, menu title or list of addresses per page in application
     code. On a page the submenus come first, then the entries, each in the
     order of the list.
   - `menu.id` stays the same when a menu is renamed or moved, so it may be
     used in routes and links. `menu.name` ("Menu 1.2") is the technical name
     by level; it changes when the menu is moved and is not shown to users.
   - An item with `isObject` is an ARRAY or RECORD as a whole: show its label
     as a heading or a group of its sub entries; it has no value.
   - The display leaves out entries that have no texts and entries that are
     switched off for firmware. To show exactly what the display shows, keep
     only items with `item.entry?.inFirmware`.
10. **The device decides what is valid.** `item.writable`, `item.lowLimit`,
    `item.highLimit` and the data type are for building the right input and
    for early feedback. A value is only changed when the device accepted the
    write; show its error if it did not.
11. **Use files that belong to the firmware.** `meta.json` and `OD.json` have
    to come from the same `.xui` / `.xdd` as the firmware of the device they
    are used for; load them once, not for every value.
12. **Do not hide `meta.warnings`.** Log them when the files are loaded.
    They are findings in the files (unknown UI address, menu entry that is
    not in the object dictionary) and are fixed in the editor.
13. **Who sees and changes what comes from the access levels.** Each entry
    has a read level and a write level from 0 (everyone) to
    `Meta.ACCESS_LEVELS - 1`, set in the editor (*Read level*, *Write level*).
    A user with level n may do what the levels up to n allow.
    - Show an entry only if the level of the user is at least
      `accessRead(entry)`, offer a change only if it is at least
      `accessWrite(entry)` and `item.writable`; hide a menu the user has
      nothing to see in (`menuAccess(menu)`). The recipes below do this.
    - No list of protected addresses and no level per entry in application
      code. Another level for an entry is a change of the `.xui`.
    - The level of the user comes from the sign-in of the application, never
      from something the page can set itself (a URL parameter, local storage,
      a hidden field). How users get a level and what the levels are called is
      a decision of the product; if it is not specified, ask.
    - **Hiding in the browser is not protection.** Everything a page receives
      can be read, and every request can be sent without the page. The service
      that talks to the device has to check the same levels before it returns
      or writes a value; it can load the same files with `meta.ts`. A page
      that reads or writes the device directly (Web Serial, Web Bluetooth)
      cannot enforce anything: say so instead of pretending.
    - A missing entry needs the highest level, so an address without texts is
      not offered by accident.

## API

| Call | Result |
|---|---|
| `new Meta(metaJson, odJson)` | Reads both files. Without `odJson` only the addresses of the user interface file are known |
| `languages`, `fallbackLanguage`, `language`, `setLanguage(code)` | Language codes of the files; the selected one. `setLanguage()` returns false for a language the files do not have |
| `find(index, subIndex = 0)` | Entry for an object dictionary address (`MetaEntry`), or `undefined` |
| `findObject(index)` | Entry of an ARRAY / RECORD itself, or `undefined` |
| `text(entry, kind)` | Text in the selected language, else in the fallback language, else `undefined`; kinds `'label'`, `'unit'`, `'tooltip'`, `'description'` |
| `textIn(entry, kind, language)` | Text in one language without fallback, or `undefined` |
| `valueText(entry, value)` | Text of a value, e.g. 1 gives "On", or `undefined` |
| `values(entry)` | `{ value, text }` for every value that has a text, sorted by value; for selection lists |
| `multiplier(entry)`, `decimals(entry)` | Displayed value = raw value × multiplier; decimal places of the multiplier as written (`0.1` gives 1). 1 and 0 if none is set |
| `format(entry, raw)` | Raw integer as text: the value text if there is one, else number with multiplier, decimal places and unit ("21.5 °C") |
| `formatValue(item, value)` | The same by data type: integers as `format()`, a REAL as displayed value with the decimal places of the multiplier, a string as it is, `undefined` as "" |
| `toRaw(entry, displayed)` | Raw value for a displayed value: 21.5 gives 215 with the multiplier 0.1 |
| `item(index, subIndex = 0)` | `MetaMenuItem` for any address: `entry`, `dataType`, `writable`, `lowLimit`, `highLimit`; `subIndex` `null` for an ARRAY / RECORD itself |
| `accessRead(entry)`, `accessWrite(entry)` | Level a user needs to see the entry / to change its value: 0 … `Meta.ACCESS_LEVELS - 1`, with the level of an ARRAY / RECORD applied to its sub entries. The write level is never lower than the read level. The highest level for `undefined` |
| `menuAccess(menu)` | Lowest level at which the menu shows something (an entry, or a submenu that shows something); 0 for an empty menu |
| `mainMenu`, `menus`, `menu(id)` | The main menu, all menus, a menu by identifier (`MetaMenu`: `id`, `name`, `parent`, `children`, `items`); `undefined` / empty without menu structure |
| `menuLabel(menu)` | Label of a menu like `text()`, or `undefined` |
| `warnings` | Findings while reading the files |
| `Meta.isInteger(dataType)` | True for BOOLEAN and the INTEGER / UNSIGNED types |
| `metaAddress(index, subIndex?)`, `parseMetaAddress(text)` | "0x2001:02" from numbers and back |

`MetaEntry`: `index`, `subIndex` (0 for a VAR, `null` for an ARRAY / RECORD
itself), `address`, `name` (technical, not translated), `inFirmware`.

`tooltip` is the short help the display shows too, `description` the long one
that exists only here. Help on a page: `text(entry, 'description') ??
text(entry, 'tooltip')`.

## Recipes

The functions below were run with Node.js against the files of the demo node
(`demo_io.xui` and `demo_io.eds` of protronic/CANopenEditor). They build plain
objects for the view; how these are rendered (Angular, another framework,
plain DOM) is up to the application. Where the values come from (a gateway, a
web socket, a REST interface) is up to the application as well: `read` stands
for it. `level` is the access level of the signed-in user, 0 if nobody is
signed in (rule 13).

Loading the files:

```ts
import { Meta } from './meta';
import type { DeviceJson, MetaMenu, MetaMenuItem, MetaValue } from './meta';

/** Loads meta.json and OD.json of a device from a folder of the web server. */
export async function loadMeta(baseUrl: string): Promise<Meta> {
    const load = async (file: string): Promise<DeviceJson> => {
        const response = await fetch(`${baseUrl}/${file}`);
        if (!response.ok) {
            throw new Error(`${file}: HTTP ${response.status}`);
        }
        return (await response.json()) as DeviceJson;
    };
    const [metaJson, odJson] = await Promise.all([load('meta.json'), load('OD.json')]);
    const meta = new Meta(metaJson, odJson);
    for (const warning of meta.warnings) {
        console.warn(`meta: ${warning}`);
    }
    return meta;
}
```

A value with its label, formatted value and help:

```ts
/** What a row of a page shows for one entry */
export interface ValueRow {
    address: string;
    /** Label, or the address if the entry has none (rule 4) */
    label: string;
    /** Formatted value with unit, or the value text; "" for a heading */
    value: string;
    help: string | undefined;
    /** True: an ARRAY or RECORD as a whole, shown as heading */
    heading: boolean;
    /** True if the value can be written and the user has the write level: offer an edit control */
    writable: boolean;
    /** Options of a selection list; empty if the entry has no value texts */
    choices: MetaValue[];
}

export type Value = number | string | boolean | undefined;

export function valueRow(meta: Meta, item: MetaMenuItem, value: Value, level: number): ValueRow {
    return {
        address: item.address,
        label: meta.text(item.entry, 'label') ?? item.address,
        value: item.isObject ? '' : meta.formatValue(item, value),
        help: meta.text(item.entry, 'description') ?? meta.text(item.entry, 'tooltip'),
        heading: item.isObject,
        writable: item.writable && level >= meta.accessWrite(item.entry),
        choices: meta.values(item.entry),
    };
}

/**
 * A row for an address the page knows, e.g. valueRowAt(meta, 0x2100, 0, 215, level). Undefined if the device
 * does not have the address or the user may not see it.
 */
export function valueRowAt(meta: Meta, index: number, subIndex: number, value: Value, level: number): ValueRow | undefined {
    const item = meta.item(index, subIndex);
    return item && level >= meta.accessRead(item.entry) ? valueRow(meta, item, value, level) : undefined;
}
```

A page per menu, built from the menu structure:

```ts
/** What the page of one menu shows */
export interface MenuPage {
    id: string;
    title: string;
    /** Menu "Back" leads to; undefined at the main menu */
    backId: string | undefined;
    /** Path from the main menu to this menu, for a breadcrumb */
    path: { id: string; label: string }[];
    submenus: { id: string; label: string }[];
    rows: ValueRow[];
}

const menuTitle = (meta: Meta, menu: MetaMenu): string => meta.menuLabel(menu) ?? menu.name;

/**
 * Builds the page of a menu for a user of the given level: without the entries the user may not see and
 * without the submenus that would be empty for this user. `read` returns the current value of an entry, or
 * undefined if it is not known yet; it is only called for entries the user may see.
 */
export function menuPage(meta: Meta, menu: MetaMenu, level: number, read: (item: MetaMenuItem) => Value): MenuPage {
    const path: { id: string; label: string }[] = [];
    for (let m: MetaMenu | undefined = menu; m; m = m.parent) {
        path.unshift({ id: m.id, label: menuTitle(meta, m) });
    }
    return {
        id: menu.id,
        title: menuTitle(meta, menu),
        backId: menu.parent?.id,
        path,
        submenus: menu.children
            .filter((child) => level >= meta.menuAccess(child))
            .map((child) => ({ id: child.id, label: menuTitle(meta, child) })),
        rows: menu.items
            .filter((item) => level >= meta.accessRead(item.entry))
            .map((item) => valueRow(meta, item, item.isObject ? undefined : read(item), level)),
    };
}

/**
 * The page for a menu identifier from a route. The main menu for an unknown identifier and for a menu the
 * user has nothing to see in (a link somebody else sent, or the level dropped). Undefined without menu structure.
 */
export function menuPageById(meta: Meta, id: string | undefined, level: number, read: (item: MetaMenuItem) => Value): MenuPage | undefined {
    const wanted = id === undefined ? undefined : meta.menu(id);
    const menu = wanted && level >= meta.menuAccess(wanted) ? wanted : meta.mainMenu;
    return menu ? menuPage(meta, menu, level, read) : undefined;
}
```

Turning what the user entered into the value that is written:

```ts
const RANGES: Record<string, [number, number]> = {
    BOOLEAN: [0, 1],
    INTEGER8: [-128, 127],
    INTEGER16: [-32768, 32767],
    INTEGER32: [-2147483648, 2147483647],
    UNSIGNED8: [0, 255],
    UNSIGNED16: [0, 65535],
    UNSIGNED32: [0, 4294967295],
};

export type Parsed =
    | { ok: true; value: number | string }
    | { ok: false; reason: 'read-only' | 'not-allowed' | 'not-a-number' | 'out-of-range' };

/**
 * Checks an input for an entry and returns the value to write: the raw integer, the number of a REAL, or the
 * string. A string is what the user typed, as displayed ("21,5" or "21.5"); a number is the `value` of a
 * chosen option of a selection list, which is a raw value already.
 */
export function parseInput(meta: Meta, item: MetaMenuItem, input: string | number, level: number): Parsed {
    if (!item.writable || item.isObject) {
        return { ok: false, reason: 'read-only' };
    }
    if (level < meta.accessWrite(item.entry)) {
        return { ok: false, reason: 'not-allowed' }; // checked again here: the level may have changed since the page was built
    }
    if (item.dataType === 'VISIBLE_STRING') {
        return { ok: true, value: String(input) };
    }
    const number = typeof input === 'number' ? input : Number(input.trim().replace(',', '.'));
    if (!Number.isFinite(number) || (typeof input === 'string' && input.trim() === '')) {
        return { ok: false, reason: 'not-a-number' };
    }
    // a REAL holds the displayed value itself; an integer is stored as raw value
    const value = typeof input === 'number' || !Meta.isInteger(item.dataType) ? number : meta.toRaw(item.entry, number);

    // the limits of the object dictionary are raw values, like the value in the device
    const range = RANGES[item.dataType] ?? [-Infinity, Infinity];
    const limit = (text: string, fallback: number): number => (text.trim() === '' || Number.isNaN(Number(text)) ? fallback : Number(text));
    const low = Math.max(range[0], limit(item.lowLimit, range[0]));
    const high = Math.min(range[1], limit(item.highLimit, range[1]));
    if (value < low || value > high) {
        return { ok: false, reason: 'out-of-range' };
    }
    return { ok: true, value };
}
```

## Language

`languages` follows the order of the languages in the user interface file.
Choose the language once from what the user or the browser prefers and keep
the fallback language of the files otherwise:

```ts
/** Selects the first preferred language the files have ("de-AT" matches "de"); returns the selected code. */
export function pickLanguage(meta: Meta, preferred: readonly string[]): string {
    for (const tag of preferred) {
        const code = tag.toLowerCase();
        const match = meta.languages.find((language) => language.toLowerCase() === code)
            ?? meta.languages.find((language) => language.toLowerCase() === code.split('-')[0]);
        if (match !== undefined && meta.setLanguage(match)) {
            return match;
        }
    }
    return meta.language;
}
```

In the browser: `pickLanguage(meta, navigator.languages)`. A text that is
missing in the selected language is returned in the fallback language, so a
page may mix two languages until the translation is complete; that is
intended and visible in the *Checks* of the editor.

`Meta` holds the selected language, and the texts it returned do not change
afterwards. After `setLanguage()` build the rows and pages again (in Angular:
keep the language in a signal that the computed view models read).

## Regenerating

After every change of `<device>.xui` or `<device>.xdd`:

```bash
EDSSharp --infile <device>.xui --outfile <folder>/meta.json --type "CanOpenNodeProtobuf(json)"
EDSSharp --infile <device>.xdd --outfile <folder>/OD.json --type "CanOpenNodeProtobuf(json)"
```

- `EDSSharp` is `EDSSharp.exe` on Windows or `dotnet EDSSharp.dll`, from the
  releases of protronic/CANopenEditor (`protronic-v4.2.3.14` or newer for the
  menu structure, `protronic-v4.2.3.15` or newer for the access levels). The
  object dictionary may also be an `.eds` file.
- A firmware project that already runs `--export-project` for `OD.c` and
  `meta.c` gets the same two files (`OD.json`, `meta.json`) from those calls;
  copy them from there instead of generating them twice.
- Both files are served as static files next to the application, or bundled
  with it. They contain no secrets, but also nothing a page needs to change.

## Before you finish

- No new string literal with a label, unit, value text or help text of an
  object dictionary entry, and no hard-coded scale factor or number of
  decimals.
- No menu tree, menu title or list of the entries of a page in application
  code.
- No access to `objects`, `subObjects` or `textInfo` of the JSON outside
  `meta.ts`.
- Meta texts are inserted as text, not as HTML.
- No access level per entry and no list of protected entries in application
  code; what the page hides or disables for a level, the service behind it
  refuses as well.
- `meta.json` and `OD.json` are unchanged, or regenerated by the commands
  above.
- The tests of the module pass (`node --test meta.test.ts` with Node.js 22.18
  or newer, or the test runner of the project), and the application builds.

## If something is missing

| Symptom | Cause | What to do |
|---|---|---|
| A row shows an address like `0x2001:02` instead of a label | The entry has no label in any language, or it is not in the user interface file | Enter the label in the editor (tab *Localization*) and regenerate; report it if you cannot |
| `find()` returns `undefined` for an address that uses the texts of another entry | `Meta` was created without `OD.json`, or with an old one | Pass both files; regenerate `OD.json` |
| Text appears in the fallback language | No translation for the selected language | Translate in the editor (its *Checks* list the gaps) |
| Text does not change with the language | The view kept strings from before `setLanguage()` | Build the rows again after the change |
| Value shows without decimals or unit | No multiplier or unit for the entry | Set them in the editor (tab *Localization*, *Unit* and *Multiplier*) |
| A value of a REAL shows too many or no decimals | Its multiplier gives the decimal places (0.01: two) | Set the multiplier in the editor |
| `mainMenu` is `undefined` | The `.xui` has no menu structure | Create it in the tab *Menu Structure* and regenerate |
| An entry is missing in a menu | Its address is not in the object dictionary (see `warnings`) | Fix the menu in the editor, or regenerate `OD.json` from the current object dictionary |
| The page shows more entries than the display | The display leaves out entries without texts and entries switched off for firmware | Filter with `item.entry?.inFirmware` (rule 9) |
| An entry or a whole menu is missing for a user | Its read level is above the level of the user (`accessRead`, `menuAccess`) | Intended; the levels are set in the editor (tab *Localization*, *Read level*) |
| A value cannot be changed although the object is `rw` | Its write level is above the level of the user | Intended; *Write level* in the editor |
| A user can read or write a hidden value with a hand-made request | Only the page checks the levels | Check them in the service that talks to the device (rule 13) |
| Markup like `<b>` appears on the page | A text contains such characters and is shown as text | That is correct (rule 6); change the text in the editor if it is not wanted |
