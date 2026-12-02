/*
 * meta_lvgl - display texts (meta.c / meta.h) for LVGL 9 widgets
 *
 * Example for docs/meta-texts.md. Labels and drop-down lists bound with these
 * functions follow meta_lvgl_set_language() automatically. Texts are set with
 * lv_label_set_text_static(): they stay in flash and are not copied. Only a
 * label in the long mode LV_LABEL_LONG_DOT gets a copy, because LVGL writes the
 * dots into the text.
 *
 * Copy this file into the firmware and adapt it; it is not generated.
 */

#ifndef META_LVGL_H
#define META_LVGL_H

#include "lvgl.h"
#include "meta.h"

#ifdef __cplusplus
extern "C" {
#endif

/**
 * Shows a text of a meta entry in a label and keeps it up to date when the
 * language changes. Missing texts show as empty label.
 *
 * Set the long mode of the label (lv_label_set_long_mode()) before this call;
 * to change it to or from LV_LABEL_LONG_DOT later, call this function again.
 *
 * @param label LVGL label.
 * @param id Meta entry, e.g. META_H2100 or meta_find(0x2100, 0).
 * @param text Text kind, e.g. META_TEXT_LABEL.
 */
void meta_lvgl_label(lv_obj_t *label, meta_id_t id, meta_text_t text);

/**
 * Fills a drop-down list with the value texts of a meta entry (e.g. Off / On)
 * and keeps them up to date when the language changes.
 *
 * @param dropdown LVGL drop-down list.
 * @param id Meta entry with value texts.
 * @param value Value to select.
 * @return Number of options.
 */
uint16_t meta_lvgl_dropdown(lv_obj_t *dropdown, meta_id_t id, int32_t value);

/**
 * Value of the selected option of a drop-down list filled by meta_lvgl_dropdown().
 *
 * @param dropdown LVGL drop-down list.
 * @param id Meta entry the list was filled with.
 * @param [out] value Value of the selected option.
 * @return true, if an option is selected.
 */
bool meta_lvgl_dropdown_value(lv_obj_t *dropdown, meta_id_t id, int32_t *value);

/**
 * Formats a raw value for display: multiplier, decimal places and unit of the
 * meta entry, e.g. raw 215 with multiplier 0.1 and unit "°C" gives "21.5 °C".
 * Value texts take precedence (raw 1 with value text "On" gives "On").
 * Works without floating point printf.
 *
 * @param id Meta entry.
 * @param raw Raw value from the object dictionary.
 * @param buf Buffer for the text.
 * @param size Size of buf.
 * @return buf
 */
char *meta_lvgl_format(meta_id_t id, int32_t raw, char *buf, size_t size);

/**
 * Selects the language and updates all labels, drop-down lists and menus bound
 * or created with the functions of this file, on all screens.
 */
void meta_lvgl_set_language(meta_lang_t lang);

/**
 * Sets the access level of the current user: 0 (everyone, the state after
 * start) to META_ACCESS_LEVELS - 1. How a user gets a level (PIN, key switch)
 * is up to the firmware.
 *
 * Widgets that exist are not changed: after a change, delete the menus created
 * with meta_lvgl_menu_create() and create them again, and update screens that
 * depend on meta_lvgl_can_read() / meta_lvgl_can_write().
 */
void meta_lvgl_set_access_level(uint8_t level);

/** Access level of the current user */
uint8_t meta_lvgl_get_access_level(void);

/** True if the current user may see the entry (level >= meta_access_read()) */
bool meta_lvgl_can_read(meta_id_t id);

/**
 * True if the current user may change the value of the entry (level >=
 * meta_access_write()). Whether the value can be written at all is decided by
 * the object dictionary.
 */
bool meta_lvgl_can_write(meta_id_t id);

#ifdef META_MENU_COUNT /* the project has a menu structure (tab "Menu Structure" of the editor) */

/**
 * Shows the label of a menu in an LVGL label and keeps it up to date when the
 * language changes. A missing label shows as empty label. For the long mode
 * the same holds as for meta_lvgl_label().
 *
 * @param label LVGL label.
 * @param menu Menu, e.g. META_MENU_MAIN or meta_menu_child(META_MENU_MAIN, 0).
 */
void meta_lvgl_menu_label(lv_obj_t *label, meta_menu_t menu);

/**
 * Called for every entry of a menu while meta_lvgl_menu_create() builds the
 * page of the menu. The row already shows the label of the entry; add the
 * widget for its value here.
 *
 * @param row Row of the entry (a flex row).
 * @param item The entry: object dictionary address and meta entry.
 * @param user_data As passed to meta_lvgl_menu_create().
 */
typedef void (*meta_lvgl_menu_item_cb_t)(lv_obj_t *row, const meta_menu_item_t *item, void *user_data);

/**
 * Creates an lv_menu from the menu structure: one page per menu, with a row
 * for every submenu (a click opens its page) and a row for every entry, in the
 * order of the menu structure. The page titles in the header, the submenu
 * rows and the entry labels follow the language.
 *
 * Entries the current user may not see (meta_lvgl_can_read()) and submenus
 * without anything to see for the current user (meta_menu_access()) are left
 * out. The menu is built for the level that is set at this moment.
 *
 * @param parent Parent object.
 * @param root Menu shown first, usually META_MENU_MAIN.
 * @param item_cb Adds the value widget to the row of an entry; may be NULL.
 * @param user_data Passed to item_cb.
 * @return The lv_menu.
 */
lv_obj_t *meta_lvgl_menu_create(lv_obj_t *parent, meta_menu_t root, meta_lvgl_menu_item_cb_t item_cb, void *user_data);

#endif /* META_MENU_COUNT */

#ifdef __cplusplus
}
#endif

#endif /* META_LVGL_H */
