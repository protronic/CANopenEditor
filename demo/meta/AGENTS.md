# AGENTS.md: display texts and menus (`meta.c` / `meta.h`) in the LVGL firmware

Instructions for coding agents (and people) who write firmware user interface
code with LVGL 9. All texts that belong to object dictionary entries (labels,
units, value texts such as Off / On, help texts), the scaling of displayed
values, the access levels (who may see and who may change an entry) and the
menus of the display (which menus there are and which entries each one shows)
come from generated files. This file says how to use them and
what not to do.

This file is for devices that show something: a display, or a "master" with
a user interface. Such a device has an object dictionary like every node
(`OD.c` / `OD.h`, see [`../AGENTS.md`](../AGENTS.md)) and adds the texts and
menus for it. A node without display needs only the object dictionary and none
of this; a web application uses `meta.json` instead (see
[`../web/AGENTS.md`](../web/AGENTS.md)).

To use it, copy this file together with `meta_lvgl.c` and `meta_lvgl.h` into
the firmware folder that holds the generated `meta.c` / `meta.h`, or append it
to the `AGENTS.md` in the root of the firmware repository. Adapt the paths in
"Regenerating" once.

## Files

| File | Origin | Edit? |
|---|---|---|
| `<device>.xdd` | Object dictionary, edited in the CANopen Editor | only in the editor |
| `<device>.xui` | User interface file: the texts, the access levels and the menu structure, edited in the tabs *Localization* and *Menu Structure* of the editor | only in the editor |
| `meta.c`, `meta.h` | Generated from the `.xui` by EDSSharp: all texts and menus as constant tables | **never** |
| `meta_glyphs.txt` | Generated: every character used in the exported texts, for the font converter | never |
| `meta.json` | Generated: all texts including descriptions and the menu structure, for web pages; not used in firmware | never |
| `meta_lvgl.c`, `meta_lvgl.h` | Helper for LVGL 9 (bound labels and lists, value formatting, an `lv_menu` from the menu structure), maintained by hand in the firmware | yes |

`meta.c` is plain C99, needs only `<stdint.h>` and no heap; all data is `const`
(flash). Its only variable is the selected language.

## Rules

1. **No text for an object dictionary entry as a string literal.** Labels,
   units, value texts and help texts come from `meta_text()`,
   `meta_value_text()` or the helper functions. The same holds for scale
   factors and decimal places: use `meta_multiplier()` / `meta_decimals()` or
   `meta_lvgl_format()`, never a hard-coded `/ 10` or `"%d.%d °C"`.
2. **Never edit `meta.c`, `meta.h`, `meta_glyphs.txt` or `meta.json`.** A
   wrong, missing or too long text is fixed in the `.xui` (editor), then the
   files are regenerated. If you cannot do that, say which entry, language and
   text kind is affected and leave the firmware code as it is. Do not work
   around it with a literal.
3. **Every text can be missing.** `meta_text()`, `meta_value_text()` and
   `meta_value_at()` return `NULL`, `meta_find()` and `meta_find_object()`
   return `META_ID_NONE`. All `meta_*` functions accept `META_ID_NONE` and
   unknown numbers (they return `NULL`, 0 or 1.0f), so check the text, not the
   number. The helper shows a missing text as empty label.
4. **Pick the entry the right way.**
   - A fixed screen for a known entry uses the constant: `META_H2100` (VAR or
     the ARRAY/RECORD itself), `META_H2001_02` (sub entry). If the entry is
     removed from the user interface, the build fails. That is intended:
     adapt the screen or restore the entry, do not define the constant
     yourself.
   - Code that gets an object dictionary address at run time uses
     `meta_find(index, subIndex)`, or `meta_find_object(index)` for the title
     of an ARRAY/RECORD. Only these follow the *UI address* of an entry: when
     0x1401 uses the texts of 0x1400, there is no `META_H1401`, but
     `meta_find(0x1401, 1)` returns the entry of 0x1400:01.
   - Never compute a `meta_id_t` or store one in non-volatile memory; the
     numbers change with every regeneration.
5. **Texts are constant UTF-8 strings that stay valid.** Do not free, modify
   or cut them by bytes. They differ per language, so a pointer obtained
   before a language change shows the old language: bind widgets with the
   helper or fetch the text again.
6. **Change the language only with `meta_lvgl_set_language()`**, not with
   `meta_set_language()`. It updates all labels and drop-down lists bound
   with the helper on all screens. Texts you formatted yourself (values with
   unit, value texts in tables) are not bound: update them right after the
   call.
7. **A drop-down list position is not the value.** Fill lists of value texts
   with `meta_lvgl_dropdown()` and read the value with
   `meta_lvgl_dropdown_value()`; values may be 0, 1, 5 or -1.
8. **Call LVGL and `meta_lvgl_*` only from the LVGL task** (or while holding
   the LVGL lock), like every LVGL function. `meta_text()` and the other
   reading functions may be called from any task.
9. **Not everything is in the firmware.**
   - `label`, `unit` and value texts: every entry that has them.
   - `tooltip`: only entries with *Include in firmware* ticked at the tooltip
     in the editor.
   - `description`: never; it is in `meta.json` for web pages.
   - Entries with *Export to firmware (meta.c)* unticked (a dash in the column
     *FW* of the editor): not at all. They have no constant and `meta_find()`
     returns `META_ID_NONE`. If the display needs such an entry, it has to be
     switched on in the editor. Hiding an entry in the editor (*Hide*) only
     affects the editor's list, not the firmware.
10. **The menus of the display come from the menu structure.** Which menus
    exist, their order and labels, and which entries a menu shows are defined
    in the editor (tab *Menu Structure*) and exported.
    - Build menu screens by walking `meta_menu_*` from `META_MENU_MAIN`, or
      with `meta_lvgl_menu_create()`. No menu tree, menu title or list of
      addresses per menu in firmware code. Another entry in a menu, another
      order or a new submenu is a change of the `.xui` and a regeneration,
      not a code change.
    - An entry of a menu is a `meta_menu_item_t`: `index` and `subIndex` to
      read and write the value in the object dictionary of the device,
      `dataType` (`META_TYPE_INTEGER16`, …) for the width and kind of that
      value, `id` for its texts. With `isObject` set the entry is an ARRAY or
      RECORD as a whole: show its label as a heading or open a page with its
      sub entries (`meta_find(index, sub)`); it has no value of its own and
      `dataType` 0.
    - Read and write the values of menu entries by `index`, `subIndex` and
      `dataType` (see "Menus"), not with a `switch` over addresses and not
      with a table of data types in firmware code.
    - Menu numbers (`meta_menu_t`) change with every regeneration, like
      `meta_id_t`: never compute or store them. `META_MENU_1_2` (the menu
      "Menu 1.2" of the editor) is for code that treats one menu specially; if
      that menu is removed or moved, the build fails, which is intended.
    - `meta.h` has the menus only if the `.xui` has a menu structure. Code
      that must also build without one checks `#ifdef META_MENU_COUNT`.
    - An entry whose texts are not in firmware (rule 9) is left out of its
      menu at export, with a warning.
11. **Who sees and changes what comes from the access levels.** Each entry
    has a read level and a write level from 0 (everyone) to
    `META_ACCESS_LEVELS - 1`, set in the editor (*Read level*, *Write level*)
    and exported. A user with level n may do what the levels up to n allow.
    - No list of protected addresses, no `if (index == 0x2103)` and no level
      as a number per entry in firmware code. Another level for an entry is a
      change of the `.xui` and a regeneration.
    - Show an entry only if `meta_lvgl_can_read(id)`. Offer a control that
      changes the value only if `meta_lvgl_can_write(id)` **and** the object
      dictionary allows writing (see `ui_item_editable()` in "Access levels").
      Check again when the value is stored: the level may have dropped since
      the control was opened.
    - `meta_lvgl_menu_create()` leaves out what the current user may not see.
      Menus built from own widgets do the same with `meta_lvgl_can_read()` and
      `meta_menu_access()`.
    - The level of the current user is set only with
      `meta_lvgl_set_access_level()`. It is 0 after start and has to go back
      to 0 when the user logs out or is inactive for the time the product
      specifies. After every change build the menus again and update the
      screens that depend on it.
    - How a user gets a level (PIN, key switch, an object written by the
      master) and what the levels are called is a decision of the product. If
      it is not specified, ask; do not invent a PIN and do not put one into
      the code as a literal.
    - The levels restrict the user interface of this device. They do not
      protect the object dictionary: access by SDO from the network is not
      affected by them (see `../AGENTS.md`, rule 12).

## API

| Call | Result |
|---|---|
| `META_H2100`, `META_H2001`, `META_H2001_02` | Entry of a VAR, an ARRAY/RECORD itself, a sub entry (`meta_id_t`) |
| `meta_find(index, subIndex)` | Entry for an object dictionary address (VAR: sub-index 0), or `META_ID_NONE` |
| `meta_find_object(index)` | Entry of an ARRAY/RECORD itself, or `META_ID_NONE` |
| `meta_text(id, META_TEXT_LABEL)` | Text in the selected language, else in the fallback language, else `NULL`; kinds `META_TEXT_LABEL`, `META_TEXT_UNIT`, `META_TEXT_TOOLTIP` |
| `meta_text_lang(id, kind, lang)` | Text in one language without fallback, or `NULL` |
| `meta_value_text(id, value)` | Text of a value, e.g. 1 gives "On", or `NULL` |
| `meta_value_count(id)`, `meta_value_at(id, n, &value)` | Values that have a text, sorted by value; for lists |
| `meta_multiplier(id)`, `meta_decimals(id)` | Displayed value = raw value × multiplier; decimal places of the multiplier (`0.1` gives 1). 1.0f and 0 if none is set |
| `meta_access_read(id)`, `meta_access_write(id)` | Level a user needs to see the entry / to change its value: 0 … `META_ACCESS_LEVELS - 1`. The write level is never lower than the read level. The highest level for `META_ID_NONE` |
| `meta_set_language(lang)`, `meta_get_language()` | `META_LANG_DE`, `META_LANG_EN`, … ; `META_LANG_COUNT`, `META_LANG_FALLBACK` |
| `meta_language_code(lang)` | "de", "en", … or `NULL` |
| `meta_lvgl_label(label, id, kind)` | Label that shows a text and follows the language |
| `meta_lvgl_dropdown(dd, id, value)` | Drop-down list of the value texts, `value` selected; returns the number of options |
| `meta_lvgl_dropdown_value(dd, id, &value)` | Value of the selected option |
| `meta_lvgl_format(id, raw, buf, size)` | Raw value as text: the value text if there is one, else number with multiplier, decimal places and unit ("21.5 °C") |
| `meta_lvgl_set_language(lang)` | Selects the language and updates all bound widgets |
| `meta_lvgl_set_access_level(level)`, `meta_lvgl_get_access_level()` | Access level of the current user; 0 after start. Existing widgets are not changed |
| `meta_lvgl_can_read(id)`, `meta_lvgl_can_write(id)` | True if the current user may see the entry / change its value |
| `META_MENU_MAIN`, `META_MENU_1`, `META_MENU_1_2` | The main menu, "Menu 1", "Menu 1.2" of the editor (`meta_menu_t`); `META_MENU_COUNT`, `META_MENU_NONE` |
| `meta_menu_child_count(menu)`, `meta_menu_child(menu, n)` | Submenus of a menu in display order; `META_MENU_NONE` if `n` is out of range |
| `meta_menu_item_count(menu)`, `meta_menu_item(menu, n)` | Entries of a menu in display order as `const meta_menu_item_t *` (`index`, `subIndex`, `isObject`, `id`, `dataType`); `NULL` if `n` is out of range. The pointer stays valid |
| `META_TYPE_BOOLEAN`, `META_TYPE_INTEGER16`, `META_TYPE_REAL32`, `META_TYPE_VISIBLE_STRING`, … | Values of `dataType`: the CANopen data type of the entry (0x0001 BOOLEAN … 0x001B UNSIGNED64), as in the object dictionary |
| `meta_menu_parent(menu)` | Menu above, `META_MENU_NONE` for the main menu |
| `meta_menu_access(menu)` | Lowest access level at which the menu shows something (an entry, or a submenu that shows something); 0 for an empty menu |
| `meta_menu_label(menu)`, `meta_menu_label_lang(menu, lang)` | Label of a menu like `meta_text()` / `meta_text_lang()`, or `NULL` |
| `meta_lvgl_menu_label(label, menu)` | Label that shows the label of a menu and follows the language |
| `meta_lvgl_menu_create(parent, root, item_cb, user_data)` | An `lv_menu` with a page per menu, a row per submenu and per entry; `item_cb` adds the value widget to each entry row. Built for the access level set at that moment |

`meta_lvgl_format()` works without floating point `printf`, but calculates in
`float`: raw values beyond about ±16 million lose digits.

## Recipes

The functions below compile as they are (C99, LVGL 9.2). Raw values are passed
in by the caller; read them from the object dictionary the way the firmware
does it elsewhere (e.g. `OD_RAM.x2101_setpoint`).

A row "label … value with unit":

```c
#include "meta_lvgl.h"

/* A row with the label of an entry on the left and room for its value on the right. */
lv_obj_t *ui_value_row(lv_obj_t *parent, meta_id_t id, lv_obj_t **value_label)
{
    lv_obj_t *row = lv_obj_create(parent);
    lv_obj_t *name = lv_label_create(row);

    lv_obj_set_size(row, LV_PCT(100), LV_SIZE_CONTENT);
    lv_obj_set_flex_flow(row, LV_FLEX_FLOW_ROW);
    lv_obj_set_flex_grow(name, 1);
    lv_obj_set_height(name, lv_font_get_line_height(lv_obj_get_style_text_font(name, LV_PART_MAIN)));
    lv_label_set_long_mode(name, LV_LABEL_LONG_DOT); /* before binding, see "Long labels" */
    meta_lvgl_label(name, id, META_TEXT_LABEL);

    *value_label = lv_label_create(row);
    return row;
}

/* Call when the raw value changed and after meta_lvgl_set_language(). */
void ui_value_row_update(lv_obj_t *value_label, meta_id_t id, int32_t raw)
{
    char text[32];
    lv_label_set_text(value_label, meta_lvgl_format(id, raw, text, sizeof text));
}
```

A choice between value texts (Off / On, operating modes):

```c
/* Drop-down list with the value texts of an entry; cb is called on LV_EVENT_VALUE_CHANGED. */
lv_obj_t *ui_choice(lv_obj_t *parent, meta_id_t id, int32_t value, lv_event_cb_t cb)
{
    lv_obj_t *dropdown = lv_dropdown_create(parent);
    if (meta_lvgl_dropdown(dropdown, id, value) == 0) {
        lv_obj_add_flag(dropdown, LV_OBJ_FLAG_HIDDEN); /* the entry has no value texts */
    }
    lv_obj_add_event_cb(dropdown, cb, LV_EVENT_VALUE_CHANGED, (void *)(uintptr_t)id);
    return dropdown;
}

/* In cb: the chosen value (not the position in the list); false if nothing is selected. */
bool ui_choice_value(lv_event_t *e, int32_t *value)
{
    meta_id_t id = (meta_id_t)(uintptr_t)lv_event_get_user_data(e);
    return meta_lvgl_dropdown_value(lv_event_get_target_obj(e), id, value);
}
```

A list driven by object dictionary addresses, and the title of an ARRAY or
RECORD:

```c
typedef struct {
    uint16_t index;
    uint8_t sub;
    lv_obj_t *value; /* set by ui_param_list(), NULL if the entry is not shown */
} ui_param_t;

/* One row per entry that has a label; entries that are not on the display are skipped. */
void ui_param_list(lv_obj_t *parent, ui_param_t *params, size_t count)
{
    size_t i;
    for (i = 0; i < count; i++) {
        meta_id_t id = meta_find(params[i].index, params[i].sub);
        params[i].value = NULL;
        if (meta_text(id, META_TEXT_LABEL) != NULL) { /* NULL also for META_ID_NONE */
            ui_value_row(parent, id, &params[i].value);
        }
    }
}

/* Title of an ARRAY or RECORD, e.g. "Analog inputs" for 0x2001. */
void ui_group_title(lv_obj_t *label, uint16_t index)
{
    meta_lvgl_label(label, meta_find_object(index), META_TEXT_LABEL);
}
```

A help text, where the entry has one in firmware:

```c
/* Shows the tooltip of an entry in a label, or hides the label. */
void ui_help(lv_obj_t *help_label, meta_id_t id)
{
    if (meta_text(id, META_TEXT_TOOLTIP) != NULL) {
        lv_label_set_long_mode(help_label, LV_LABEL_LONG_WRAP);
        meta_lvgl_label(help_label, id, META_TEXT_TOOLTIP);
        lv_obj_remove_flag(help_label, LV_OBJ_FLAG_HIDDEN);
    } else {
        lv_obj_add_flag(help_label, LV_OBJ_FLAG_HIDDEN);
    }
}
```

A number entered by the user, back to the raw value:

```c
/* Raw value for a displayed number, e.g. 21.5 with multiplier 0.1 gives 215. */
int32_t ui_to_raw(meta_id_t id, float displayed)
{
    float multiplier = meta_multiplier(id);
    float raw = multiplier != 0.0f ? displayed / multiplier : 0.0f;
    return (int32_t)(raw < 0.0f ? raw - 0.5f : raw + 0.5f);
}
```

## Menus

A menu entry names a value in the object dictionary of the device itself. (A
master shows values of other nodes through the objects of its own dictionary
that receive them by PDO.) CANopenNode knows the size of an entry but not its
data type, so `meta.h` supplies it. With these functions every entry of every
menu is read and written without code per address:

```c
#include "CANopen.h"
#include "OD.h"

void app_canopen_od_lock(void); /* provided by the firmware, see ../AGENTS.md */
void app_canopen_od_unlock(void);

typedef union {
    uint8_t u8;
    int8_t i8;
    uint16_t u16;
    int16_t i16;
    uint32_t u32;
    int32_t i32;
    float32_t f32;
} ui_od_value_t;

/* Number of bytes of a numeric data type, 0 for everything else (strings, DOMAIN, 64 bit). */
static OD_size_t ui_od_size(uint16_t dataType)
{
    switch (dataType) {
        case META_TYPE_BOOLEAN:
        case META_TYPE_INTEGER8:
        case META_TYPE_UNSIGNED8: return 1;
        case META_TYPE_INTEGER16:
        case META_TYPE_UNSIGNED16: return 2;
        case META_TYPE_INTEGER32:
        case META_TYPE_UNSIGNED32:
        case META_TYPE_REAL32: return 4;
        default: return 0;
    }
}

/* Reads the value of a menu entry as the raw value meta_lvgl_format() expects. False if the entry
   is no number, is not in the object dictionary, or does not fit into an int32_t. */
bool ui_od_read(const meta_menu_item_t *item, int32_t *raw)
{
    OD_entry_t *entry = OD_find(OD, item->index);
    OD_size_t size = ui_od_size(item->dataType);
    ui_od_value_t v;
    ODR_t ret;

    if ((entry == NULL) || (size == 0)) {
        return false;
    }
    app_canopen_od_lock();
    ret = OD_get_value(entry, item->subIndex, &v, size, false);
    app_canopen_od_unlock();
    if (ret != ODR_OK) {
        return false;
    }

    switch (item->dataType) {
        case META_TYPE_INTEGER8: *raw = v.i8; break;
        case META_TYPE_INTEGER16: *raw = v.i16; break;
        case META_TYPE_UNSIGNED16: *raw = v.u16; break;
        case META_TYPE_INTEGER32: *raw = v.i32; break;
        case META_TYPE_UNSIGNED32:
            if (v.u32 > (uint32_t)INT32_MAX) {
                return false;
            }
            *raw = (int32_t)v.u32;
            break;
        case META_TYPE_REAL32: {
            /* A REAL32 holds the displayed value itself; its multiplier is the step that is shown. */
            float32_t step = meta_multiplier(item->id);
            float32_t steps = (step != 0.0f) ? (v.f32 / step) : v.f32;
            *raw = (int32_t)(steps + ((steps < 0.0f) ? -0.5f : 0.5f));
            break;
        }
        default: *raw = v.u8; break; /* BOOLEAN, UNSIGNED8 */
    }
    return true;
}

/* Writes a raw value (from ui_to_raw() or meta_lvgl_dropdown_value()) to a menu entry. False if
   the value does not fit the data type or the entry cannot be written. */
bool ui_od_write(const meta_menu_item_t *item, int32_t raw)
{
    OD_entry_t *entry = OD_find(OD, item->index);
    OD_size_t size = ui_od_size(item->dataType);
    ui_od_value_t v;
    bool fits = true;
    ODR_t ret;

    switch (item->dataType) {
        case META_TYPE_BOOLEAN: fits = (raw == 0) || (raw == 1); v.u8 = (uint8_t)raw; break;
        case META_TYPE_UNSIGNED8: fits = (raw >= 0) && (raw <= UINT8_MAX); v.u8 = (uint8_t)raw; break;
        case META_TYPE_INTEGER8: fits = (raw >= INT8_MIN) && (raw <= INT8_MAX); v.i8 = (int8_t)raw; break;
        case META_TYPE_UNSIGNED16: fits = (raw >= 0) && (raw <= UINT16_MAX); v.u16 = (uint16_t)raw; break;
        case META_TYPE_INTEGER16: fits = (raw >= INT16_MIN) && (raw <= INT16_MAX); v.i16 = (int16_t)raw; break;
        case META_TYPE_UNSIGNED32: fits = (raw >= 0); v.u32 = (uint32_t)raw; break;
        case META_TYPE_REAL32: v.f32 = (float32_t)raw * meta_multiplier(item->id); break;
        default: v.i32 = raw; break; /* INTEGER32; everything else has size 0 */
    }
    if ((entry == NULL) || (size == 0) || !fits) {
        return false;
    }
    app_canopen_od_lock();
    ret = OD_set_value(entry, item->subIndex, &v, size, false);
    app_canopen_od_unlock();
    return ret == ODR_OK;
}

/* True if the entry may be changed (write access by SDO in the object dictionary). */
bool ui_od_writable(const meta_menu_item_t *item)
{
    OD_entry_t *entry = OD_find(OD, item->index);
    OD_IO_t io;

    return (entry != NULL) && (OD_getSub(entry, item->subIndex, &io, false) == ODR_OK)
           && ((io.stream.attribute & ODA_SDO_W) != 0);
}

/* Text of the value of a menu entry: the formatted number or the string of a VISIBLE_STRING;
   empty if the entry has no value that can be shown. */
const char *ui_od_text(const meta_menu_item_t *item, char *buf, size_t size)
{
    int32_t raw;

    buf[0] = '\0';
    if (item->dataType == META_TYPE_VISIBLE_STRING) {
        OD_entry_t *entry = OD_find(OD, item->index);
        OD_IO_t io;
        OD_size_t count = 0;

        if ((entry != NULL) && (OD_getSub(entry, item->subIndex, &io, false) == ODR_OK)) {
            ODR_t ret;
            app_canopen_od_lock();
            ret = io.read(&io.stream, buf, (OD_size_t)(size - 1), &count);
            app_canopen_od_unlock();
            buf[((ret == ODR_OK) || (ret == ODR_PARTIAL)) ? count : 0] = '\0';
        }
        return buf;
    }
    return ui_od_read(item, &raw) ? meta_lvgl_format(item->id, raw, buf, size) : buf;
}
```

- A write from the display is a local write: CANopenNode checks neither the
  access rights nor the limits of the object. Offer editing only where
  `ui_od_writable()` is true, and check the range before `ui_od_write()` where
  the object has limits (`OD_MIN_…` / `OD_MAX_…` in `OD.h`, or an extension
  on the entry that rejects the value).
- A REAL32 entry is shown with the decimals of its multiplier: 21.53 with the
  multiplier 0.1 reads "21.5". Without multiplier it is shown without decimals.
- `ui_od_read()` goes through extensions on the entry, so a value computed by
  the firmware is shown the same way an SDO client sees it.

With the helper, the menus of the display are one call. `meta_lvgl_menu_create()`
builds an `lv_menu` with a page per menu; the firmware only adds the value of
each entry in a callback and keeps the values up to date.

```c
/* Shows the current value of the entry a value label was created for. */
void ui_menu_value_update(lv_obj_t *value)
{
    const meta_menu_item_t *item = (const meta_menu_item_t *)lv_obj_get_user_data(value);
    char text[32];
    lv_label_set_text(value, ui_od_text(item, text, sizeof text));
}

/* Called by meta_lvgl_menu_create() for every entry: adds the value to the row of the entry. */
static void ui_menu_item(lv_obj_t *row, const meta_menu_item_t *item, void *user_data)
{
    lv_obj_t *value;
    LV_UNUSED(user_data);
    if (item->isObject) {
        return; /* an ARRAY or RECORD as a whole: the row is a heading, there is no value */
    }
    value = lv_label_create(row);
    lv_obj_set_user_data(value, (void *)(uintptr_t)item); /* constant, stays valid */
    lv_obj_add_flag(value, LV_OBJ_FLAG_USER_1);           /* marks the value labels for ui_menu_refresh() */
    ui_menu_value_update(value);
}

/* The menus of the display, opened at the main menu. */
lv_obj_t *ui_menu_create(lv_obj_t *parent)
{
    return meta_lvgl_menu_create(parent, META_MENU_MAIN, ui_menu_item, NULL);
}

static lv_obj_tree_walk_res_t ui_menu_refresh_cb(lv_obj_t *obj, void *user_data)
{
    LV_UNUSED(user_data);
    if (lv_obj_has_flag(obj, LV_OBJ_FLAG_USER_1)) {
        ui_menu_value_update(obj);
    }
    return LV_OBJ_TREE_WALK_NEXT;
}

/* Updates all values of the menus: call it from a timer, and after meta_lvgl_set_language(). */
void ui_menu_refresh(lv_obj_t *menu)
{
    lv_obj_tree_walk(menu, ui_menu_refresh_cb, NULL);
}
```

With menu widgets of your own, walk the structure yourself. The order on the
display is the order of the calls: first the submenus of a menu, then its
entries, each list from 0 upwards.

```c
/* Fills a container with one menu: a button per submenu and a row per entry. open_cb gets the
   submenu to open as user data of the click event. */
void ui_menu_fill(lv_obj_t *cont, meta_menu_t menu, lv_event_cb_t open_cb)
{
    uint16_t i;
    for (i = 0; i < meta_menu_child_count(menu); i++) {
        meta_menu_t child = meta_menu_child(menu, i);
        lv_obj_t *button;
        if (meta_menu_access(child) > meta_lvgl_get_access_level()) {
            continue; /* nothing in it the current user may see */
        }
        button = lv_button_create(cont);
        meta_lvgl_menu_label(lv_label_create(button), child);
        lv_obj_add_event_cb(button, open_cb, LV_EVENT_CLICKED, (void *)(uintptr_t)child);
    }
    for (i = 0; i < meta_menu_item_count(menu); i++) {
        const meta_menu_item_t *item = meta_menu_item(menu, i);
        lv_obj_t *value;
        char text[32];
        if (!meta_lvgl_can_read(item->id)) {
            continue;
        }
        ui_value_row(cont, item->id, &value);
        if (!item->isObject) {
            lv_label_set_text(value, ui_od_text(item, text, sizeof text));
        }
    }
}

/* Title for the page of a menu and the menu "Back" leads to (META_MENU_NONE at the main menu). */
meta_menu_t ui_menu_title(lv_obj_t *title_label, meta_menu_t menu)
{
    meta_lvgl_menu_label(title_label, menu);
    return meta_menu_parent(menu);
}
```

## Access levels

The helper knows the level of the current user and builds the menus for it.
The firmware decides how the user gets a level, tells the helper, and asks it
before it offers or stores a change:

```c
/* True if the current user may change the value of a menu entry: the write level allows it and the
   object dictionary allows writing. Show an edit control only for such entries. */
bool ui_item_editable(const meta_menu_item_t *item)
{
    return !item->isObject && meta_lvgl_can_write(item->id) && ui_od_writable(item);
}

/* Stores a value the user entered. Checks the level again: it may have dropped (logout, timeout)
   since the control was opened. */
bool ui_item_write(const meta_menu_item_t *item, int32_t raw)
{
    return ui_item_editable(item) && ui_od_write(item, raw);
}

/* Sets the level of the current user (0: nobody logged in) and builds the menus again for it.
   `menu` points to the variable that holds the lv_menu from ui_menu_create(); it is replaced and
   opens at the main menu. */
void ui_access_level_set(uint8_t level, lv_obj_t **menu)
{
    meta_lvgl_set_access_level(level);
    if ((menu != NULL) && (*menu != NULL)) {
        lv_obj_t *parent = lv_obj_get_parent(*menu);
        lv_obj_delete(*menu);
        *menu = ui_menu_create(parent);
    }
}

/* A fixed screen for a known entry: hides the row if the current user may not see the entry.
   Call it when the screen is created and after every change of the level. */
void ui_row_apply_access(lv_obj_t *row, meta_id_t id)
{
    if (meta_lvgl_can_read(id)) {
        lv_obj_remove_flag(row, LV_OBJ_FLAG_HIDDEN);
    } else {
        lv_obj_add_flag(row, LV_OBJ_FLAG_HIDDEN);
    }
}
```

- A page that is open while the level drops still shows its values until it
  is rebuilt, so call `ui_access_level_set()` at once on logout or timeout,
  not at the next navigation.
- `meta_lvgl_menu_create()` hides a submenu when nothing in it is visible for
  the current user (`meta_menu_access()`), so an empty "Service" page is never
  offered.
- The write level is at least the read level (the export sees to that), so
  `meta_lvgl_can_write()` alone is enough for "may change".

## Language

`meta_lang_t` follows the order of the languages in the user interface file,
so its numbers can change when a language is added. Store the selected language
as its code ("de"), not as a number. The firmware starts in the fallback
language (`META_LANG_FALLBACK`). The files contain language codes only; names
such as "Deutsch" belong to the firmware.

```c
/* Fills a drop-down list with the language codes, in the order of meta_lang_t. */
void ui_language_list(lv_obj_t *dropdown)
{
    int lang;
    lv_dropdown_clear_options(dropdown);
    for (lang = 0; lang < META_LANG_COUNT; lang++) {
        lv_dropdown_add_option(dropdown, meta_language_code((meta_lang_t)lang), LV_DROPDOWN_POS_LAST);
    }
    lv_dropdown_set_selected(dropdown, (uint32_t)meta_get_language());
}

/* On LV_EVENT_VALUE_CHANGED of that list. Returns the code to store. */
const char *ui_language_selected(lv_obj_t *dropdown)
{
    meta_lvgl_set_language((meta_lang_t)lv_dropdown_get_selected(dropdown));
    /* now update the values the screen formatted itself, e.g. ui_value_row_update() or ui_menu_refresh() */
    return meta_language_code(meta_get_language());
}

/* At start-up, before the screens are built: selects the stored language. An unknown code keeps the fallback. */
void ui_language_restore(const char *code)
{
    int lang;
    for (lang = 0; code != NULL && lang < META_LANG_COUNT; lang++) {
        if (lv_strcmp(code, meta_language_code((meta_lang_t)lang)) == 0) {
            meta_lvgl_set_language((meta_lang_t)lang);
            return;
        }
    }
}
```

## Long labels

A label may be as long as the user interface file allows (*Max. label* under
*Settings* in the tab *Localization*, 32 characters by default), and translations differ in length. Lay
out for the longest text, not for the one you see.

- Give labels a width (or `lv_obj_set_flex_grow()`) and a long mode:
  `LV_LABEL_LONG_DOT` to cut with "...", `LV_LABEL_LONG_SCROLL_CIRCULAR` to
  scroll, `LV_LABEL_LONG_WRAP` for several lines. `LV_LABEL_LONG_DOT` needs a
  height as well (one line: the line height of the font), otherwise the label
  wraps instead of cutting.
- **Set the long mode before `meta_lvgl_label()`.** LVGL writes the dots into
  the text buffer, so the helper gives a label in `LV_LABEL_LONG_DOT` a copy
  in RAM and every other label the text in flash. Switching a bound label to
  `LV_LABEL_LONG_DOT` afterwards makes LVGL write into flash (hard fault);
  call `meta_lvgl_label()` again after changing the long mode.
- Do not call `lv_label_set_text_static()` with a text from `meta_text()`
  yourself for a label that uses `LV_LABEL_LONG_DOT`, for the same reason.
- Never shorten a text with `strncpy()` or a fixed buffer: the texts are UTF-8
  and a cut inside a character shows garbage.

## Fonts

A character that is not in the font shows as a box. `meta_glyphs.txt` lists
every character of the exported texts in all exported languages. Whenever
`meta.c` is regenerated, build the fonts again from it and add what the
firmware prints itself: digits, sign, decimal point and the characters of its
own literals. With `lv_font_conv` that is the ASCII range plus the symbols of
the file:

```bash
lv_font_conv --font <font>.ttf --size 16 --bpp 4 --format lvgl --no-compress \
    --range 0x20-0x7E --symbols "$(cat meta_glyphs.txt)" -o ui_font_16.c
```

Use the font for every widget that shows meta texts. A new text with a new
character (e.g. "µ" in a unit) therefore needs both steps: regenerate
`meta.c` and regenerate the fonts.

## Regenerating

After every change of `<device>.xui` or `<device>.xdd`:

```bash
EDSSharp --export-project --infile <device>.xui --odfile <device>.xdd \
    --outdir <folder of meta.c> --glyphs <folder of meta.c>/meta_glyphs.txt
```

- `EDSSharp` is `EDSSharp.exe` on Windows or `dotnet EDSSharp.dll`, release
  `protronic-v4.2.3.15` or newer (older ones do not write `dataType` and the
  access levels).
- Regenerate `OD.c` / `OD.h` in the same script (see `../AGENTS.md`), so the
  texts and the object dictionary never get out of step.
- Keep `--odfile`: it supplies the object dictionary addresses and their UI
  addresses. Without it EDSSharp looks for the object dictionary named in the
  `.xui` next to that file and, if it is not there, knows only the addresses
  of the `.xui` itself (with a warning).
- Do not pass `--od` or `--odname`; they rename the files and the `meta_`
  prefix this file relies on.
- `--langs de,en` exports only some languages (smaller flash). Missing texts
  are then filled from the fallback language of the file.
- Lines starting with `WARNING` (text longer than the maximum, unknown UI
  address, UI address of an entry that is not exported, menu entry that is
  left out, submenu without label) are findings in the `.xui`. Report them; do
  not hide them.
- The summary line (`20 meta entries, … 5 menus, approx. 1134 bytes of
  constant data`) gives the number of entries and menus and the size of the
  tables in flash.

Add `meta.c` and `meta_lvgl.c` to the build and their folder to the include
path. Nothing else is needed.

## Before you finish

- No new string literal with a label, unit, value text or help text of an
  object dictionary entry, and no hard-coded scale factor.
- No menu tree, menu title or list of the entries of a menu in firmware code.
- No access level, list of protected entries or PIN as a literal in firmware
  code; every control that changes a value is offered and stored only through
  a check like `ui_item_editable()`, and the menus are rebuilt after a change
  of the level.
- `meta.c`, `meta.h`, `meta_glyphs.txt`, `meta.json` unchanged, or regenerated
  by the command above together with the fonts.
- Every label that shows a meta text has a long mode that was set before
  `meta_lvgl_label()`.
- Values and other texts the code formats itself are updated after
  `meta_lvgl_set_language()`, in the menus as well.
- The firmware builds, and `meta.c` compiles without warnings, e.g. on the
  host: `gcc -std=c99 -Wall -Wextra -Werror -pedantic -fsyntax-only meta.c`.

## If something is missing

| Symptom | Cause | What to do |
|---|---|---|
| `META_H…` is undefined | The entry was removed, is not exported (*Export to firmware (meta.c)* unticked), has no texts, or uses the texts of another entry | Use `meta_find()` for an address that borrows texts; otherwise the entry has to be enabled or given texts in the editor |
| Label stays empty | No text of this kind for the entry in any language, or tooltip without *Include in firmware* | Fix in the editor and regenerate; report it if you cannot |
| Text appears in the fallback language | No translation for the selected language | Translate in the editor (its *Checks* list the gaps) |
| Boxes instead of characters | Font built before the text was added | Rebuild the fonts from `meta_glyphs.txt` |
| Text does not change with the language | Widget not bound with the helper, or text copied before the change | Bind with `meta_lvgl_label()` / `meta_lvgl_dropdown()`, or update after `meta_lvgl_set_language()` |
| Hard fault when a long label is drawn | Label switched to `LV_LABEL_LONG_DOT` after binding, or `lv_label_set_text_static()` with a meta text | Set the long mode first, then call `meta_lvgl_label()` |
| `META_MENU_…` or `meta_menu_*` is undefined | The `.xui` has no menu structure, or the menu was deleted or moved to another level (its name follows the level) | Create or restore the menu in the tab *Menu Structure* and regenerate, or adapt the code that names this menu |
| An entry is missing in a menu on the display | It was left out at export (the export printed a `WARNING`): not exported into firmware, without texts, or not in the object dictionary | Switch on *Export to firmware (meta.c)* or give it texts in the editor, then regenerate |
| A submenu row or page title is empty | The submenu has no label | Enter the labels in the tab *Menu Structure* |
| Value shows without decimals or unit | No multiplier or unit for the entry | Set them in the editor (tab *Localization*, *Unit* and *Multiplier*) |
| `dataType`, `META_TYPE_…`, `meta_access_…` or `meta_menu_access` is undefined | `meta.h` was generated by an older EDSSharp | Regenerate with the release named in "Regenerating" |
| An entry or a whole submenu is missing on the display, without a `WARNING` at export | Its read level is above the level of the current user | Intended; the levels are set in the editor (tab *Localization*, *Read level*) |
| A value cannot be changed although the object is `rw` | Its write level is above the level of the current user | Intended; *Write level* in the editor |
| The menus still show protected entries after logout | The level was set, but the menus were not built again | Use `ui_access_level_set()`, or delete and create the menu after `meta_lvgl_set_access_level()` |
| A menu entry shows no value | `ui_od_read()` returned false: the entry is not in the object dictionary any more, or `OD.c` and `meta.c` were generated from different files | Regenerate both from the same object dictionary |
