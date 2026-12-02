# Display texts (meta texts)

Display texts are additional, translatable texts for the entries of an object
dictionary: short labels for touch displays, tooltips and descriptions for web
pages, units, texts for single values, and a multiplier from the raw value to
the displayed value. They are stored as optional custom properties in the
existing project format (XDD 1.1, CANopenNode protobuf / JSON) and exported
into firmware as a compact C dictionary (`meta.c` / `meta.h`).

Files without display texts are read and written exactly as before.

## Concepts

| Term | Meaning |
|---|---|
| Meta entry | The texts of one address: a VAR (`index`, sub-index 0), an ARRAY or RECORD object itself (`index`), or one of its sub entries (`index:sub`). |
| Text kind | What a text is used for, e.g. `label` or `tooltip`. |
| Meta project | A project file (usually a copy of the object dictionary) that holds the texts for another object dictionary, called *user interface* in the editors. It is an XDD 1.1 file with the extension `.xui`, e.g. `device.xui` for `device.xdd`. Texts may also be stored directly in the object dictionary. |
| Meta address | Optional reference from an object dictionary entry to the meta entry whose texts apply, so that several entries share one text (e.g. all RPDO communication parameters). |
| Menu structure | Optional tree of menus for a display: a main menu with submenus, each with a label per language and a list of entries. Stored in the meta project, see "Menu structure". |
| Access level | Optional level (0 to 2) a user needs to see an entry and to change its value on a display or web page, see "Access levels". |

## Text kinds

| Kind | Use | Typical length | In `meta.c` |
|---|---|---|---|
| `label` | Name on touch displays and web pages | 32 | always |
| `tooltip` | Short help text | 128 | only where listed in `CO_textExport` |
| `description` | Long help text for web pages | unlimited | only where listed in `CO_textExport` |
| `unit` | Unit of the displayed value, e.g. `°C` | 8 | always |
| `value.<n>` | Text of the value `<n>`, e.g. `value.0` = "Off" | 16 | always |

`<n>` is a decimal (optionally negative) or `0x` hexadecimal integer that fits
into 32 bit. Further text kinds may be used; they are exported into firmware
only where listed in `CO_textExport`. Single bits have their own addresses in
the object dictionary and get labels there; there is no text kind for bits.

## Storage

Each text is identified by a key `<kind>:<language>`, e.g. `label:de`. The
language is a code such as `de`, `en` or `pt-BR`.

### XDD 1.1

Texts are custom properties of the `parameter` element of the object or sub
entry, like `CO_countLabel` or `CO_storageGroup`. For a VAR the properties are
on its single parameter.

| Property | Value |
|---|---|
| `CO_text:<kind>:<language>` | The text, e.g. `name="CO_text:label:de" value="Kesseltemp."` |
| `CO_metaRef` | Meta address, e.g. `0x1400` or `0x1400:01` (hexadecimal) |
| `CO_textExport` | Comma separated text kinds exported into firmware in addition, e.g. `tooltip`; `none`: the entry is not exported into firmware (see below) |
| `CO_multiplier` | Multiplier from the raw value to the displayed value, e.g. `0.1` (invariant culture) |
| `CO_accessRead` | Access level needed to see the entry: `0`, `1` or `2` (see "Access levels") |
| `CO_accessWrite` | Access level needed to change the value: `0`, `1` or `2` |

```xml
<parameter uniqueID="UID_OBJ_2100" access="read">
  <label lang="en">Boiler temperature</label>
  <INT />
  <property name="CO_text:label:de" value="Kesseltemp." />
  <property name="CO_text:label:en" value="Boiler temp." />
  <property name="CO_text:tooltip:de" value="Aktuelle Temperatur im Kessel" />
  <property name="CO_text:unit:de" value="°C" />
  <property name="CO_textExport" value="tooltip" />
  <property name="CO_multiplier" value="0.1" />
</parameter>
```

Project wide settings are characteristics in `DeviceFunction/capabilities`
(next to "SW library"); the characteristic name is the label of
`characteristicName`, each value one `characteristicContent` label:

| Characteristic | Contents |
|---|---|
| `CO_textLanguages` | One content per language, in display order, e.g. `de`, `en` |
| `CO_textFallbackLanguage` | Language used where a text is missing, e.g. `de` |
| `CO_textMaxLength` | One content `<kind>=<length>` per text kind, e.g. `label=32` (used for warnings) |
| `CO_metaProject` | `true` if the file is a meta project |
| `CO_metaSource` | File name of the object dictionary of a meta project, relative to the meta project |

The technical name (`label` element) and description of an entry are not
changed; C identifiers are derived from the name, so it is not translated.

### Protobuf / JSON

`OdObject` and `OdSubObject` have the additive, optional field `meta`
(field 300, message `OdMetaTexts`: `texts` map with key `<kind>:<language>`,
`metaRef`, `textExport`, `multiplier`, `accessRead`, `accessWrite`; the last
three are strings, empty if not set); `CanOpenDevice` has `textInfo`
(field 300, message `CanOpen_TextInfo`). The texts of a VAR are on its
`OdObject`. Both fields are written only where texts exist, so JSON files
without texts are unchanged and readable by older programs. The existing JSON
export ("CanOpenNode Protobuf (json)") contains all texts, for example for web
pages. [`demo/web/meta.ts`](../demo/web/meta.ts) reads it and answers like
`meta.c` (texts with fallback language, UI addresses, value texts, scaling,
menus); [`demo/web/AGENTS.md`](../demo/web/AGENTS.md) holds the rules and
recipes for web applications. An object with texts in the JSON export:

```json
"2100": {
  "name": "Boiler temperature",
  "objectType": "OBJECT_TYPE_VAR",
  "subObjects": { "00": { "dataType": "INTEGER16" } },
  "meta": {
    "texts": { "label:de": "Kesseltemp.", "label:en": "Boiler temp.", "unit:de": "°C" },
    "metaRef": "",
    "textExport": [ "tooltip" ],
    "multiplier": "0.1"
  }
}
```

### EDS

EDS has no languages. The texts are not written to EDS or DCF files.

## Meta address resolution

For an entry of the object dictionary the meta entry is found as follows:

1. A sub entry with its own `CO_metaRef` uses that address; without a
   sub-index in the reference, its own sub-index.
2. Otherwise, if its object has a `CO_metaRef`, the referenced index with the
   own sub-index (for the object itself or a VAR: the referenced address).
3. Otherwise its own address.

Example: object 0x1401 with `CO_metaRef = 0x1400` uses the texts of 0x1400:01,
0x1400:02, … for its sub entries 1, 2, …

A reference to a VAR without sub-index means the VAR.

## Entries not exported into firmware

A meta project usually starts as a copy of the object dictionary, but a display
shows only some of the entries. `CO_textExport = none` marks an entry that is
not needed in firmware: none of its texts are exported. On an ARRAY or RECORD
object `none` includes all its sub entries; on a sub entry it applies to that
sub entry only. The texts stay in the file, so the entry can be exported again
later. `none` may be combined with text kinds (`tooltip,none`); the kinds take
effect again once `none` is removed. CANopenEditor_Web shows this as the
checkbox *Export to firmware (meta.c)* and the column *FW*.

Whether an editor lists an entry is a separate matter: CANopenEditor_Web stores
`CO_hidden = true` for entries hidden in its lists. The property has no effect
on the export; libEDSsharp does not read it and does not write it back.

Objects with `CO_disabled = true` in the meta project are not exported either.
An object dictionary entry whose meta address leads to such an entry has no
texts (`meta_find` returns `META_ID_NONE`); an explicit `CO_metaRef` to it is
reported as a warning.

## Access levels

A display or web page usually shows some entries to everyone and others only
to service staff, and lets fewer people change a value than see it.
`CO_accessRead` and `CO_accessWrite` store, per entry, the level a user needs:

| Level | Meaning |
|---|---|
| `0` | Everyone; the default |
| `1` | Users of level 1 and 2 |
| `2` | Users of level 2 only |

- There are three levels. What they are called (operator, service,
  manufacturer, …) and how a user gets a level (PIN, key switch, login) is up
  to the firmware or web application.
- A property that is missing or empty is not set. A sub entry of an ARRAY or
  RECORD without its own value uses the value of its object, so a level is set
  once for a whole array; an explicit `0` on a sub entry overrides the object.
  Without any value the level is 0.
- The write level is never lower than the read level: an entry a user cannot
  see cannot be changed either. A lower or missing write level counts as the
  read level.
- An entry that uses the texts of another one (`CO_metaRef`) uses its levels
  as well.
- Values other than `0`, `1`, `2` are invalid; they are kept in the file,
  reported, and count as not set.
- The levels say what a user interface offers. They do not change the access
  type of the object (`ro`, `rw`) and are not checked by the CANopen stack:
  access by SDO from the network is not restricted by them.

CANopenEditor_Web sets them in the tab *Localization* (*Read level*,
*Write level*).

## Menu structure

A meta project may hold the menus of the display: which entries the display
shows, grouped in a main menu and submenus. The menus refer to the entries by
address and hold no copies; an entry may be in several menus. CANopenEditor_Web
edits them in the tab *Menu Structure*.

The menus are characteristics next to the text settings, parents before their
submenus, the submenus of a menu in display order:

| Characteristic | Content |
|---|---|
| `CO_menuMaxDepth` | Maximum number of submenu levels below the main menu, e.g. `3` (used by editors) |
| `CO_menu:<id>` | One menu as JSON: `{"parentId":"0","label":"Menu 1","items":["0x2100","0x2001:01"]}` |
| `CO_menuLabel:<id>:<language>` | Display label of the menu in a language, e.g. `CO_menuLabel:1:de` = `Messwerte` |

- `<id>` identifies a menu and does not change when it is moved. The main menu
  has the identifier `0` and `"parentId":null`.
- `label` is the technical name by level: `Mainmenu`, below it `Menu 1`,
  `Menu 2`, their submenus `Menu 1.1`, `Menu 1.2`, … It is not translated.
- `items` are the entries in display order: `0x2100` for a VAR or for an ARRAY
  or RECORD itself, `0x2001:01` for a sub entry (the notation of `CO_metaRef`).
- A menu whose `parentId` is unknown, or which is above itself, belongs to the
  main menu. Of two menus with the same identifier the first one counts.

In protobuf / JSON the menus are in `textInfo.menuStructure` (`maxDepth`,
`menus` with `id`, `parentId`, `label`, `labels`, `items`; the main menu has an
empty `parentId`). The field is written only if there are menus.

The C export writes the menus that are stored into `meta.c` / `meta.h`, see
below. An entry of a menu is exported if its address has a meta entry in
firmware, following `CO_metaRef` like `meta_find()`. Entries that are not in
the meta project, not exported (`CO_textExport = none`), without texts or not
in the object dictionary are left out with a warning.

## C export: `meta.c` / `meta.h`

Exporter "CanOpenNode Meta" in libEDSsharp:

```bash
# a meta project: meta.c/meta.h (instead of OD.c/OD.h) and the JSON export
EDSSharp --export-project --infile device.xui --outdir ./out [--odfile device.xdd] [--langs de,en] [--glyphs glyphs.txt]

# explicitly
EDSSharp --infile device.xui --outfile out/meta.c --type CanOpenNodeMeta [--odfile device.xdd] [--odname PREFIX]
```

- The object dictionary for the meta addresses is `--odfile`, otherwise the
  file in `CO_metaSource`, otherwise the meta project itself.
- `--export-project` on an object dictionary that contains texts writes
  `meta.c` / `meta.h` in addition to `OD.c` / `OD.h`.
- `--langs` exports only some languages, `--glyphs` writes all characters of
  the exported texts into a file (for `lv_font_conv --symbols`; add digits and
  signs for numbers yourself).
- Warnings: texts longer than the maximum length (`CO_textMaxLength`, by
  default label 32, tooltip 128, unit 8, value texts 16 characters), unknown
  meta addresses and meta addresses of entries that are not exported; for
  menus: entries that are left out, submenus without label and labels longer
  than the maximum label length.

The generated code is plain C99 without dependencies and all data is `const`
(flash); the only variable is the selected language.

| Part | Layout |
|---|---|
| Meta entry | `meta_id_t` (uint16), numbered in address order; constants `META_H2100`, `META_H2110`, `META_H2110_01` |
| String pool per language | All texts of the language, UTF-8, NUL terminated, each text only once |
| Text table per kind and language | 16-bit offsets into the pool (32 bit if a pool exceeds 64 KiB), dense (indexed by meta entry) or sparse (sorted meta entries), whichever is smaller; a language without texts of a kind has no table |
| Object dictionary mapping | Sorted keys `index << 16 \| sub` (0x100: the object itself) and meta entries, binary search |
| Value texts | Lists of sorted values with offsets per language; equal lists are stored once |
| Multipliers | Sparse list with `float` multiplier and decimal places (from the written multiplier, `0.10` → 2) |
| Access levels | Sparse list of the entries that need more than level 0, one byte each (`write << 4 \| read`), with the level of the object applied to its sub entries; per menu one byte with the lowest level that sees something in it |
| Menus (only if the project has a menu structure) | `meta_menu_t` (uint16), numbered breadth-first, so the submenus of a menu are consecutive; per menu the menu above, the first submenu, the number of submenus and the range of its entries; entries as `{ index, subIndex, isObject, meta entry, data type }` (8 bytes); label offsets per language |

```c
meta_id_t   meta_find(uint16_t index, uint8_t subIndex);   /* VAR or sub entry */
meta_id_t   meta_find_object(uint16_t index);              /* ARRAY / RECORD itself */
const char *meta_text(meta_id_t id, meta_text_t text);     /* selected language, fallback; NULL if none */
const char *meta_text_lang(meta_id_t id, meta_text_t text, meta_lang_t lang);
const char *meta_value_text(meta_id_t id, int32_t value);
uint16_t    meta_value_count(meta_id_t id);
const char *meta_value_at(meta_id_t id, uint16_t n, int32_t *value);
float       meta_multiplier(meta_id_t id);                 /* 1.0f if none */
uint8_t     meta_decimals(meta_id_t id);
uint8_t     meta_access_read(meta_id_t id);                /* level needed to see the entry: 0 .. META_ACCESS_LEVELS - 1 */
uint8_t     meta_access_write(meta_id_t id);               /* level needed to change the value; never below the read level */
void        meta_set_language(meta_lang_t lang);
meta_lang_t meta_get_language(void);
const char *meta_language_code(meta_lang_t lang);
```

With a menu structure the header also has the menus. `META_MENU_MAIN` is the
main menu; the other constants follow the technical name (`Menu 1.2`:
`META_MENU_1_2`). Without a menu structure nothing of this is generated, so
`#ifdef META_MENU_COUNT` tells whether a project has menus.

```c
typedef struct {
    uint16_t index;    /* object index */
    uint8_t subIndex;  /* sub-index; 0 for a VAR and for an ARRAY or RECORD itself */
    uint8_t isObject;  /* 1: the ARRAY or RECORD itself, 0: a VAR or a sub entry */
    meta_id_t id;      /* meta entry, as meta_find() / meta_find_object() return it */
    uint16_t dataType; /* data type of the value, e.g. META_TYPE_INTEGER16; 0 for an ARRAY or RECORD itself */
} meta_menu_item_t;

meta_menu_t meta_menu_parent(meta_menu_t menu);            /* META_MENU_NONE for the main menu */
uint16_t    meta_menu_child_count(meta_menu_t menu);
meta_menu_t meta_menu_child(meta_menu_t menu, uint16_t n); /* submenu n, in display order */
uint16_t    meta_menu_item_count(meta_menu_t menu);
const meta_menu_item_t *meta_menu_item(meta_menu_t menu, uint16_t n); /* entry n; NULL if out of range */
const char *meta_menu_label(meta_menu_t menu);             /* selected language, fallback; NULL if none */
const char *meta_menu_label_lang(meta_menu_t menu, meta_lang_t lang);
uint8_t     meta_menu_access(meta_menu_t menu);             /* lowest level at which the menu shows something */
```

`meta_access_read()` and `meta_access_write()` return the highest level for
`META_ID_NONE` and unknown numbers, so an entry without texts is not offered
by accident. `meta_menu_access()` is the lowest read level of the entries of a
menu and of its submenus (0 for a menu without entries and submenus): a
display hides a submenu the current user has nothing to see in.

`dataType` is the CANopen data type of the entry from the object dictionary
(`META_TYPE_BOOLEAN` 0x0001 … `META_TYPE_UNSIGNED64` 0x001B, the codes of
CiA 301). CANopenNode knows the size of an entry at run time but not its type,
so a display needs it to read and show the value of any menu entry with one
function instead of code per address; `demo/meta/AGENTS.md` has that function.

The prefix `meta` is the name of the output file or `--odname`.

### LVGL

Texts are constant, so `lv_label_set_text_static()` can be used without
copying:

```c
const char *text = meta_text(META_H2100, META_TEXT_LABEL);
lv_label_set_text_static(label, text != NULL ? text : "");
```

Not for a label in the long mode `LV_LABEL_LONG_DOT`: LVGL writes the dots
into the text buffer, which must not be the constant text. Such a label needs
`lv_label_set_text()` (a copy).

[`demo/meta/meta_lvgl.c`](../demo/meta/meta_lvgl.c) is a helper for LVGL 9
that takes care of this: labels and drop-down lists that follow language
changes, formatting of raw values with multiplier, decimal places, unit and
value texts, and an `lv_menu` built from the menu structure. [`demo/meta/AGENTS.md`](../demo/meta/AGENTS.md) holds the
rules and recipes for firmware code that uses the texts, written for coding
agents; copy both into the firmware. The object dictionary itself in STM32
firmware with CANopenNode (a node needs only that, a display or master both)
is covered by [`demo/AGENTS.md`](../demo/AGENTS.md).
