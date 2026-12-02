/*
 * meta_lvgl - display texts (meta.c / meta.h) for LVGL 9 widgets
 *
 * Example for docs/meta-texts.md, see meta_lvgl.h.
 */

#include "meta_lvgl.h"

/* Event sent to all widgets when the language changes */
static uint32_t meta_lvgl_event;

/* Binding stored in the user data of the event callback: kind in bits 0..7, meta entry in bits 8..23 */
#define BIND(id, text) ((void *)(((uintptr_t)(id) << 8) | ((uintptr_t)(text) & 0xFFu)))
#define BIND_ID(p) ((meta_id_t)(((uintptr_t)(p) >> 8) & 0xFFFFu))
#define BIND_TEXT(p) ((meta_text_t)((uintptr_t)(p) & 0xFFu))

static void meta_lvgl_init(void)
{
    if (meta_lvgl_event == 0) {
        meta_lvgl_event = lv_event_register_id();
    }
}

/* Shows a constant text (or nothing for NULL) in a label */
static void label_set(lv_obj_t *label, const char *s)
{
    if (s == NULL) {
        s = "";
    }
    if (lv_label_get_long_mode(label) == LV_LABEL_LONG_DOT) {
        /* LVGL writes the dots into the text itself: it needs a copy in RAM, not the text in flash */
        lv_label_set_text(label, s);
    } else {
        lv_label_set_text_static(label, s);
    }
}

static void label_cb(lv_event_t *e)
{
    void *bind = lv_event_get_user_data(e);
    label_set(lv_event_get_target_obj(e), meta_text(BIND_ID(bind), BIND_TEXT(bind)));
}

#ifdef META_MENU_COUNT
static void menu_label_cb(lv_event_t *e)
{
    label_set(lv_event_get_target_obj(e), meta_menu_label((meta_menu_t)(uintptr_t)lv_event_get_user_data(e)));
}
#endif

/* A label shows one text: removes what it was bound to before */
static void label_unbind(lv_obj_t *label)
{
    while (lv_obj_remove_event_cb(label, label_cb)) {
    }
#ifdef META_MENU_COUNT
    while (lv_obj_remove_event_cb(label, menu_label_cb)) {
    }
#endif
}

void meta_lvgl_label(lv_obj_t *label, meta_id_t id, meta_text_t text)
{
    meta_lvgl_init();
    label_unbind(label);
    lv_obj_add_event_cb(label, label_cb, (lv_event_code_t)meta_lvgl_event, BIND(id, text));
    label_set(label, meta_text(id, text));
}

/* Options "Off\nOn" of the value texts; returns the number of options */
static uint16_t dropdown_update(lv_obj_t *dropdown, meta_id_t id)
{
    uint16_t count = meta_value_count(id);
    uint16_t i;
    size_t len = 1;
    char *options;
    char *p;

    for (i = 0; i < count; i++) {
        const char *s = meta_value_at(id, i, NULL);
        len += (s != NULL ? lv_strlen(s) : 0) + 1;
    }
    options = lv_malloc(len);
    if (options == NULL) {
        return 0;
    }
    p = options;
    for (i = 0; i < count; i++) {
        const char *s = meta_value_at(id, i, NULL);
        if (i > 0) {
            *p++ = '\n';
        }
        if (s != NULL) {
            size_t n = lv_strlen(s);
            lv_memcpy(p, s, n);
            p += n;
        }
    }
    *p = '\0';
    lv_dropdown_set_options(dropdown, options); /* copies the options */
    lv_free(options);
    return count;
}

static void dropdown_cb(lv_event_t *e)
{
    lv_obj_t *dropdown = lv_event_get_target_obj(e);
    uint32_t selected = lv_dropdown_get_selected(dropdown);
    dropdown_update(dropdown, BIND_ID(lv_event_get_user_data(e)));
    lv_dropdown_set_selected(dropdown, selected);
}

uint16_t meta_lvgl_dropdown(lv_obj_t *dropdown, meta_id_t id, int32_t value)
{
    uint16_t count;
    uint16_t i;

    meta_lvgl_init();
    while (lv_obj_remove_event_cb(dropdown, dropdown_cb)) {
    }
    lv_obj_add_event_cb(dropdown, dropdown_cb, (lv_event_code_t)meta_lvgl_event, BIND(id, 0));
    count = dropdown_update(dropdown, id);
    for (i = 0; i < count; i++) {
        int32_t v;
        if (meta_value_at(id, i, &v) != NULL && v == value) {
            lv_dropdown_set_selected(dropdown, i);
            break;
        }
    }
    return count;
}

bool meta_lvgl_dropdown_value(lv_obj_t *dropdown, meta_id_t id, int32_t *value)
{
    uint32_t selected = lv_dropdown_get_selected(dropdown);
    return selected < meta_value_count(id) && meta_value_at(id, (uint16_t)selected, value) != NULL;
}

/* Appends s to buf at pos; returns the new position */
static size_t append(char *buf, size_t size, size_t pos, const char *s)
{
    while (*s != '\0' && pos + 1 < size) {
        buf[pos++] = *s++;
    }
    buf[pos] = '\0';
    return pos;
}

/* Appends the decimal number n with at least width digits */
static size_t append_u32(char *buf, size_t size, size_t pos, uint32_t n, uint8_t width)
{
    char digits[11];
    uint8_t len = 0;
    do {
        digits[len++] = (char)('0' + n % 10u);
        n /= 10u;
    } while (n != 0u || len < width);
    while (len > 0 && pos + 1 < size) {
        buf[pos++] = digits[--len];
    }
    buf[pos] = '\0';
    return pos;
}

char *meta_lvgl_format(meta_id_t id, int32_t raw, char *buf, size_t size)
{
    const char *text = meta_value_text(id, raw);
    const char *unit;
    uint8_t decimals;
    uint32_t pow10 = 1;
    uint32_t abs_value;
    float scaled;
    size_t pos = 0;
    uint8_t i;

    if (buf == NULL || size == 0) {
        return buf;
    }
    buf[0] = '\0';
    if (text != NULL) {
        append(buf, size, 0, text);
        return buf;
    }

    decimals = meta_decimals(id);
    if (decimals > 9) {
        decimals = 9;
    }
    for (i = 0; i < decimals; i++) {
        pow10 *= 10u;
    }
    scaled = (float)raw * meta_multiplier(id) * (float)pow10;
    if (scaled < 0.0f) {
        scaled = -scaled;
        if (scaled >= 0.5f) {
            pos = append(buf, size, pos, "-");
        }
    }
    abs_value = scaled >= 4294967295.0f ? 0xFFFFFFFFu : (uint32_t)(scaled + 0.5f);

    pos = append_u32(buf, size, pos, abs_value / pow10, 1);
    if (decimals > 0) {
        pos = append(buf, size, pos, ".");
        pos = append_u32(buf, size, pos, abs_value % pow10, decimals);
    }
    unit = meta_text(id, META_TEXT_UNIT);
    if (unit != NULL) {
        pos = append(buf, size, pos, " ");
        append(buf, size, pos, unit);
    }
    return buf;
}

static lv_obj_tree_walk_res_t walk_cb(lv_obj_t *obj, void *user_data)
{
    LV_UNUSED(user_data);
    lv_obj_send_event(obj, (lv_event_code_t)meta_lvgl_event, NULL);
    return LV_OBJ_TREE_WALK_NEXT;
}

void meta_lvgl_set_language(meta_lang_t lang)
{
    meta_set_language(lang);
    if (meta_lvgl_event != 0) {
        lv_obj_tree_walk(NULL, walk_cb, NULL); /* NULL: all screens of all displays */
    }
}

/* Access level of the current user: 0 after start, so nothing protected is shown before a user identified */
static uint8_t meta_lvgl_level;

void meta_lvgl_set_access_level(uint8_t level)
{
    meta_lvgl_level = (level < META_ACCESS_LEVELS) ? level : (uint8_t)(META_ACCESS_LEVELS - 1u);
}

uint8_t meta_lvgl_get_access_level(void)
{
    return meta_lvgl_level;
}

bool meta_lvgl_can_read(meta_id_t id)
{
    return meta_lvgl_level >= meta_access_read(id);
}

bool meta_lvgl_can_write(meta_id_t id)
{
    return meta_lvgl_level >= meta_access_write(id);
}

#ifdef META_MENU_COUNT

void meta_lvgl_menu_label(lv_obj_t *label, meta_menu_t menu)
{
    meta_lvgl_init();
    label_unbind(label);
    lv_obj_add_event_cb(label, menu_label_cb, (lv_event_code_t)meta_lvgl_event, (void *)(uintptr_t)menu);
    label_set(label, meta_menu_label(menu));
}

/* The lv_menu a page belongs to (pages are kept in containers inside the menu) */
static lv_obj_t *page_menu(lv_obj_t *page)
{
    lv_obj_t *obj = lv_obj_get_parent(page);
    while (obj != NULL && !lv_obj_check_type(obj, &lv_menu_class)) {
        obj = lv_obj_get_parent(obj);
    }
    return obj;
}

/*
 * Title of a page in the language selected now. lv_menu copies the title into its header only when it
 * opens a page, so the header of the page that is open is updated here: its title is the label in the header.
 */
static void page_title_update(lv_obj_t *page, meta_menu_t menu)
{
    const char *title = meta_menu_label(menu);
    lv_obj_t *lvmenu = page_menu(page);

    lv_menu_set_page_title_static(page, title); /* constant text in flash; NULL: no title */
    if (lvmenu != NULL && lv_menu_get_cur_main_page(lvmenu) == page) {
        lv_obj_t *header = lv_menu_get_main_header(lvmenu);
        uint32_t i;
        for (i = 0; i < lv_obj_get_child_count(header); i++) {
            lv_obj_t *child = lv_obj_get_child(header, (int32_t)i);
            if (lv_obj_check_type(child, &lv_label_class)) {
                if (title != NULL) {
                    lv_label_set_text(child, title);
                    lv_obj_remove_flag(child, LV_OBJ_FLAG_HIDDEN);
                } else {
                    lv_obj_add_flag(child, LV_OBJ_FLAG_HIDDEN);
                }
                break;
            }
        }
    }
}

static void page_cb(lv_event_t *e)
{
    page_title_update(lv_event_get_target_obj(e), (meta_menu_t)(uintptr_t)lv_event_get_user_data(e));
}

/* Page of a menu with the pages of its submenus */
static lv_obj_t *menu_page_create(lv_obj_t *lvmenu, meta_menu_t menu, meta_lvgl_menu_item_cb_t item_cb, void *user_data)
{
    lv_obj_t *page = lv_menu_page_create(lvmenu, NULL);
    uint16_t i;

    lv_obj_add_event_cb(page, page_cb, (lv_event_code_t)meta_lvgl_event, (void *)(uintptr_t)menu);
    page_title_update(page, menu);

    for (i = 0; i < meta_menu_child_count(menu); i++) {
        meta_menu_t child = meta_menu_child(menu, i);
        lv_obj_t *row;
        lv_obj_t *label;
        if (meta_menu_access(child) > meta_lvgl_level) {
            continue; /* nothing in it the current user may see */
        }
        row = lv_menu_cont_create(page);
        label = lv_label_create(row);
        lv_obj_set_flex_grow(label, 1);
        meta_lvgl_menu_label(label, child);
        lv_label_set_text_static(lv_label_create(row), LV_SYMBOL_RIGHT);
        lv_menu_set_load_page_event(lvmenu, row, menu_page_create(lvmenu, child, item_cb, user_data));
    }
    for (i = 0; i < meta_menu_item_count(menu); i++) {
        const meta_menu_item_t *item = meta_menu_item(menu, i);
        lv_obj_t *row;
        lv_obj_t *label;
        if (!meta_lvgl_can_read(item->id)) {
            continue;
        }
        row = lv_menu_cont_create(page);
        label = lv_label_create(row);
        lv_obj_set_flex_grow(label, 1);
        meta_lvgl_label(label, item->id, META_TEXT_LABEL);
        if (item_cb != NULL) {
            item_cb(row, item, user_data);
        }
    }
    return page;
}

lv_obj_t *meta_lvgl_menu_create(lv_obj_t *parent, meta_menu_t root, meta_lvgl_menu_item_cb_t item_cb, void *user_data)
{
    lv_obj_t *lvmenu = lv_menu_create(parent);
    lv_obj_t *page;

    meta_lvgl_init();
    lv_obj_set_size(lvmenu, LV_PCT(100), LV_PCT(100));
    page = menu_page_create(lvmenu, root, item_cb, user_data);
    lv_menu_set_page(lvmenu, page);
    return lvmenu;
}

#endif /* META_MENU_COUNT */
