/*
 * Display texts, scaling and menus of a CANopen device for web applications.
 *
 * Reads the JSON export of a user interface file (meta.json) and, optionally, the JSON export of the
 * object dictionary of the device (OD.json). Both are written by EDSSharp, see AGENTS.md in this folder
 * and docs/meta-texts.md. The functions behave like the ones of meta.c / meta.h in firmware.
 *
 * No dependencies. The file uses only type annotations that can be stripped (no enums, no parameter
 * properties), so it also runs directly in Node.js 22.18 or newer.
 */

/** Texts of one entry as stored in the JSON export (message OdMetaTexts) */
export interface MetaTextsJson {
    /** Key "<kind>:<language>": "label:de", "unit:en", "tooltip:de", "description:en", "value.1:de" */
    texts?: Record<string, string>;
    /** UI address: the entry whose texts apply instead, e.g. "0x1400" or "0x1400:01" */
    metaRef?: string;
    /** Text kinds that are also exported into firmware, or "none" */
    textExport?: string[];
    /** Displayed value = raw value × multiplier, e.g. "0.1" */
    multiplier?: string;
    /** Level a user needs to see the entry: "0" (everyone), "1" or "2"; "" if not set */
    accessRead?: string;
    /** Level a user needs to change the value, as accessRead; "" if not set */
    accessWrite?: string;
}

/** Sub entry of an object in the JSON export */
export interface OdSubObjectJson {
    name?: string;
    dataType?: string;
    sdo?: string;
    pdo?: string;
    defaultValue?: string;
    lowLimit?: string;
    highLimit?: string;
    meta?: MetaTextsJson;
}

/** Object in the JSON export; the key in "objects" is the index as four hex digits ("2100") */
export interface OdObjectJson {
    disabled?: boolean;
    name?: string;
    objectType?: string;
    /** Key: sub-index as two hex digits ("00"). A VAR has only "00". */
    subObjects?: Record<string, OdSubObjectJson>;
    /** Texts of a VAR, or of an ARRAY / RECORD itself */
    meta?: MetaTextsJson;
}

/** One menu in the JSON export */
export interface MenuJson {
    id?: string;
    /** Menu above; empty for the main menu */
    parentId?: string;
    /** Technical name by level: "Mainmenu", "Menu 1", "Menu 1.2" */
    label?: string;
    /** Display label per language */
    labels?: Record<string, string>;
    /** Entries in display order: "0x2100", "0x2001:01" */
    items?: string[];
}

/** JSON export of a user interface file or of an object dictionary (message CanOpenDevice) */
export interface DeviceJson {
    objects?: Record<string, OdObjectJson>;
    textInfo?: {
        languages?: string[];
        fallbackLanguage?: string;
        maxLength?: Record<string, number>;
        metaProject?: boolean;
        metaSource?: string;
        menuStructure?: { maxDepth?: number; menus?: MenuJson[] };
    };
}

/** Kinds of texts an entry can have. "description" is the long help text; it is not in firmware. */
export type MetaTextKind = 'label' | 'unit' | 'tooltip' | 'description';

/** An entry with texts: a VAR, a sub entry, or an ARRAY / RECORD itself */
export interface MetaEntry {
    /** Object index */
    readonly index: number;
    /** Sub-index; 0 for a VAR, null for an ARRAY or RECORD itself */
    readonly subIndex: number | null;
    /** Address as text: "0x2100" (VAR or the object itself), "0x2001:02" (sub entry) */
    readonly address: string;
    /** Technical name from the object dictionary; not translated */
    readonly name: string;
    /** False if the entry is switched off for the display firmware (textExport "none") */
    readonly inFirmware: boolean;
}

/** A value of an entry that has a text, e.g. 1 = "On" */
export interface MetaValue {
    readonly value: number;
    readonly text: string;
}

/** An entry of a menu: a value of the object dictionary, or an ARRAY / RECORD as a whole */
export interface MetaMenuItem {
    /** Object index */
    readonly index: number;
    /** Sub-index; 0 for a VAR and for an ARRAY or RECORD itself */
    readonly subIndex: number;
    /** True: the ARRAY or RECORD itself (a heading or a group, no value) */
    readonly isObject: boolean;
    /** Address as text, e.g. "0x2001:02" */
    readonly address: string;
    /** Entry with the texts, as find() or findObject() return it; undefined if there are none */
    readonly entry: MetaEntry | undefined;
    /** Data type from the object dictionary ("INTEGER16", "REAL32", "VISIBLE_STRING"); "" for an object itself */
    readonly dataType: string;
    /** True if the object dictionary allows writing by SDO */
    readonly writable: boolean;
    /** Limits from the object dictionary as written there, "" if none */
    readonly lowLimit: string;
    readonly highLimit: string;
}

/** A menu of the display */
export interface MetaMenu {
    /** Identifier; "0" is the main menu. Stays the same when the menu is moved. */
    readonly id: string;
    /** Technical name by level: "Mainmenu", "Menu 1", "Menu 1.2"; not translated */
    readonly name: string;
    /** Menu above; undefined for the main menu */
    readonly parent: MetaMenu | undefined;
    /** Submenus in display order */
    readonly children: readonly MetaMenu[];
    /** Entries in display order; shown below the submenus */
    readonly items: readonly MetaMenuItem[];
}

interface Entry extends MetaEntry {
    readonly texts: Record<string, string>;
    readonly multiplierText: string;
    /** Access levels with the level of the ARRAY or RECORD applied; write is at least read */
    readonly read: number;
    readonly write: number;
    values?: number[];
}

interface Menu extends MetaMenu {
    parent: Menu | undefined;
    readonly children: Menu[];
    readonly items: MetaMenuItem[];
    readonly labels: Record<string, string>;
    readonly source: MenuJson;
}

const MAIN_MENU_ID = '0';
const ACCESS_LEVELS = 3;
const ADDRESS = /^\s*(?:0x)?([0-9a-f]{1,4})\s*(?::\s*(?:0x)?([0-9a-f]{1,2}))?\s*$/i;
const REAL_TYPES = ['REAL32', 'REAL64'];
const INTEGER_TYPES = [
    'BOOLEAN', 'INTEGER8', 'INTEGER16', 'INTEGER24', 'INTEGER32', 'INTEGER40', 'INTEGER48', 'INTEGER56', 'INTEGER64',
    'UNSIGNED8', 'UNSIGNED16', 'UNSIGNED24', 'UNSIGNED32', 'UNSIGNED40', 'UNSIGNED48', 'UNSIGNED56', 'UNSIGNED64',
];

function hex(value: number, digits: number): string {
    return value.toString(16).toUpperCase().padStart(digits, '0');
}

/** Address as text: "0x2100" without sub-index, "0x2001:02" with */
export function metaAddress(index: number, subIndex?: number | null): string {
    return subIndex === undefined || subIndex === null ? `0x${hex(index, 4)}` : `0x${hex(index, 4)}:${hex(subIndex, 2)}`;
}

/** Parses "0x1400", "1400", "0x1400:01" or "1400:1" (hexadecimal); undefined if the text is no address */
export function parseMetaAddress(text: string | undefined | null): { index: number; subIndex: number | null } | undefined {
    const match = ADDRESS.exec(text ?? '');
    if (!match) {
        return undefined;
    }
    return { index: parseInt(match[1], 16), subIndex: match[2] === undefined ? null : parseInt(match[2], 16) };
}

function isVar(object: OdObjectJson | undefined): boolean {
    if (!object) {
        return false;
    }
    const subs = Object.keys(object.subObjects ?? {});
    return object.objectType === 'OBJECT_TYPE_VAR' || subs.length === 0;
}

function exportOff(meta: MetaTextsJson | undefined): boolean {
    return (meta?.textExport ?? []).some((kind) => kind.trim().toLowerCase() === 'none');
}

/**
 * Texts, scaling and menus of one device.
 *
 * Every function accepts `undefined` for the entry and then returns `undefined`, an empty list, 1 or 0,
 * so the result of find() can be passed on without a check. Check the text, not the entry.
 */
export class Meta {
    /** Number of access levels: 0 (everyone) to ACCESS_LEVELS - 1 */
    static readonly ACCESS_LEVELS = ACCESS_LEVELS;

    /** Languages of the texts in the order of the file, e.g. ["de", "en"] */
    readonly languages: readonly string[];
    /** Language used where a text is missing in the selected language */
    readonly fallbackLanguage: string;
    /** Main menu, or undefined if the file has no menu structure */
    readonly mainMenu: MetaMenu | undefined;
    /** All menus, the main menu first, then level by level in display order */
    readonly menus: readonly MetaMenu[];
    /** Findings while reading the files (unknown UI address, menu entry left out, …); show or log them */
    readonly warnings: readonly string[];

    private selected: string;
    private readonly entries = new Map<string, Entry>();
    private readonly mapping = new Map<string, Entry>();
    private readonly od: Record<string, OdObjectJson>;

    /**
     * @param meta JSON export of the user interface file (meta.json)
     * @param od   JSON export of the object dictionary of the device (OD.json). It supplies the UI addresses
     *             (entries that use the texts of another entry), data types, access rights and limits.
     *             Without it the user interface file itself is used, which is enough if no entry borrows texts.
     */
    constructor(meta: DeviceJson, od?: DeviceJson) {
        const warnings: string[] = [];
        const info = meta.textInfo ?? {};
        const metaObjects = meta.objects ?? {};
        this.od = od?.objects ?? metaObjects;

        this.collectEntries(metaObjects, warnings);

        const languages = (info.languages ?? []).filter((language) => language !== '');
        this.languages = languages.length > 0 ? languages : this.languagesOfTexts();
        this.fallbackLanguage =
            info.fallbackLanguage && this.languages.includes(info.fallbackLanguage) ? info.fallbackLanguage : (this.languages[0] ?? '');
        this.selected = this.fallbackLanguage;

        this.buildMapping(metaObjects, warnings);
        const menus = this.buildMenus(info.menuStructure?.menus ?? [], metaObjects, warnings);
        this.menus = menus;
        this.mainMenu = menus[0];
        this.warnings = warnings;
    }

    /** Selected language */
    get language(): string {
        return this.selected;
    }

    /** Selects the language of text(), valueText(), format() and menuLabel(). False if the file does not have it. */
    setLanguage(language: string): boolean {
        if (!this.languages.includes(language)) {
            return false;
        }
        this.selected = language;
        return true;
    }

    /**
     * Entry with the texts for an address of the object dictionary (VAR: sub-index 0). Follows the UI
     * address: if 0x1401 uses the texts of 0x1400, find(0x1401, 1) returns the entry of 0x1400:01.
     */
    find(index: number, subIndex = 0): MetaEntry | undefined {
        return this.mapping.get(metaAddress(index, subIndex));
    }

    /** Entry of an ARRAY or RECORD itself (its title), following the UI address */
    findObject(index: number): MetaEntry | undefined {
        return this.mapping.get(metaAddress(index));
    }

    /** Text in the selected language, else in the fallback language, else undefined */
    text(entry: MetaEntry | undefined, kind: MetaTextKind): string | undefined {
        return this.textIn(entry, kind, this.selected) ?? this.textIn(entry, kind, this.fallbackLanguage);
    }

    /** Text in one language without fallback, or undefined */
    textIn(entry: MetaEntry | undefined, kind: MetaTextKind, language: string): string | undefined {
        const text = (entry as Entry | undefined)?.texts[`${kind}:${language}`];
        return text === undefined || text === '' ? undefined : text;
    }

    /** Text of a value, e.g. 1 gives "On"; undefined if the value has none */
    valueText(entry: MetaEntry | undefined, value: number): string | undefined {
        if (!Number.isInteger(value)) {
            return undefined;
        }
        return this.text(entry, `value.${value}` as MetaTextKind);
    }

    /** Values that have a text, sorted by value; for selection lists. The position in the list is not the value. */
    values(entry: MetaEntry | undefined): MetaValue[] {
        const e = entry as Entry | undefined;
        if (!e) {
            return [];
        }
        if (!e.values) {
            const found = new Set<number>();
            for (const key of Object.keys(e.texts)) {
                const match = /^value\.(-?\d+):/.exec(key);
                if (match && e.texts[key] !== '') {
                    found.add(Number(match[1]));
                }
            }
            e.values = [...found].sort((a, b) => a - b);
        }
        const result: MetaValue[] = [];
        for (const value of e.values) {
            const text = this.valueText(e, value);
            if (text !== undefined) {
                result.push({ value, text });
            }
        }
        return result;
    }

    /** Displayed value = raw value × multiplier; 1 if none is set */
    multiplier(entry: MetaEntry | undefined): number {
        const text = (entry as Entry | undefined)?.multiplierText ?? '';
        const value = text === '' ? 1 : Number(text);
        return Number.isFinite(value) && value !== 0 ? value : 1;
    }

    /** Decimal places of the multiplier as it is written: "0.1" gives 1, "0.10" gives 2 */
    decimals(entry: MetaEntry | undefined): number {
        const text = (entry as Entry | undefined)?.multiplierText ?? '';
        const match = /^[+-]?\d*\.(\d+)$/.exec(text.trim());
        return match ? match[1].length : 0;
    }

    /**
     * Raw integer value as text: the value text if there is one, else the number with multiplier, decimal
     * places and unit ("21.5 °C"). The decimal separator is a point, as on the display.
     */
    format(entry: MetaEntry | undefined, raw: number): string {
        const text = this.valueText(entry, raw);
        return text ?? this.withUnit(entry, raw * this.multiplier(entry));
    }

    /**
     * Value of a menu entry (or of any address with a data type) as text. Integers are raw values and go
     * through format(). A REAL32 / REAL64 holds the displayed value itself and is shown with the decimal
     * places of its multiplier. Strings are shown as they are.
     */
    formatValue(item: Pick<MetaMenuItem, 'entry' | 'dataType'>, value: number | string | boolean | undefined | null): string {
        if (value === undefined || value === null) {
            return '';
        }
        if (typeof value === 'string') {
            return value;
        }
        if (typeof value === 'boolean') {
            return this.format(item.entry, value ? 1 : 0);
        }
        return REAL_TYPES.includes(item.dataType) ? this.withUnit(item.entry, value) : this.format(item.entry, value);
    }

    /** Raw value for a displayed value: toRaw(entry, 21.5) is 215 with the multiplier 0.1 */
    toRaw(entry: MetaEntry | undefined, displayed: number): number {
        return Math.round(displayed / this.multiplier(entry));
    }

    /**
     * Level a user needs to see the entry: 0 (everyone) to ACCESS_LEVELS - 1. A sub entry without a level
     * of its own has the level of its ARRAY or RECORD. The highest level for a missing entry, so that an
     * entry without texts is not offered by accident.
     */
    accessRead(entry: MetaEntry | undefined): number {
        return (entry as Entry | undefined)?.read ?? ACCESS_LEVELS - 1;
    }

    /** Level a user needs to change the value; never lower than accessRead(). Whether the value can be written at all says item.writable. */
    accessWrite(entry: MetaEntry | undefined): number {
        return (entry as Entry | undefined)?.write ?? ACCESS_LEVELS - 1;
    }

    /**
     * Lowest level at which a menu shows something: an entry the user may see, or a submenu that shows
     * something. 0 for a menu without entries and submenus; the highest level for a missing menu.
     */
    menuAccess(menu: MetaMenu | undefined): number {
        if (!menu) {
            return ACCESS_LEVELS - 1;
        }
        const levels = [...menu.items.map((item) => this.accessRead(item.entry)), ...menu.children.map((child) => this.menuAccess(child))];
        return levels.length > 0 ? Math.min(...levels) : 0;
    }

    /** Menu by identifier ("0" is the main menu), or undefined */
    menu(id: string): MetaMenu | undefined {
        return this.menus.find((menu) => menu.id === id);
    }

    /** Label of a menu in the selected language, else in the fallback language, else undefined */
    menuLabel(menu: MetaMenu | undefined): string | undefined {
        const labels = (menu as Menu | undefined)?.labels;
        return labels ? labels[this.selected] || labels[this.fallbackLanguage] || undefined : undefined;
    }

    /**
     * Data type, access and limits of an address of the object dictionary, with the entry for its texts.
     * Undefined if the object dictionary does not have the address. `subIndex` null: the ARRAY or RECORD itself.
     */
    item(index: number, subIndex: number | null = 0): MetaMenuItem | undefined {
        const object = this.od[hex(index, 4)];
        if (!object || object.disabled) {
            return undefined;
        }
        if (subIndex === null && !isVar(object)) {
            return {
                index, subIndex: 0, isObject: true, address: metaAddress(index), entry: this.findObject(index),
                dataType: '', writable: false, lowLimit: '', highLimit: '',
            };
        }
        const sub = object.subObjects?.[hex(subIndex ?? 0, 2)];
        if (!sub || (isVar(object) && (subIndex ?? 0) !== 0)) {
            return undefined;
        }
        return {
            index,
            subIndex: subIndex ?? 0,
            isObject: false,
            address: isVar(object) ? metaAddress(index) : metaAddress(index, subIndex ?? 0),
            entry: this.find(index, subIndex ?? 0),
            dataType: sub.dataType ?? '',
            writable: sub.sdo === 'ACCESS_SDO_RW' || sub.sdo === 'ACCESS_SDO_WO',
            lowLimit: sub.lowLimit ?? '',
            highLimit: sub.highLimit ?? '',
        };
    }

    /** True if values of this data type are integers (raw values for format()) */
    static isInteger(dataType: string): boolean {
        return INTEGER_TYPES.includes(dataType);
    }

    private withUnit(entry: MetaEntry | undefined, displayed: number): string {
        const unit = this.text(entry, 'unit');
        const number = displayed.toFixed(this.decimals(entry));
        // "-0.0" for a small negative value reads like an error
        const text = Number(number) === 0 ? number.replace('-', '') : number;
        return unit === undefined ? text : `${text} ${unit}`;
    }

    private collectEntries(objects: Record<string, OdObjectJson>, warnings: string[]): void {
        // own level, else the one of the ARRAY or RECORD, else 0; an invalid value counts as not set
        const level = (key: string, what: string, own: string | undefined, ofObject: string | undefined): number => {
            const parse = (text: string | undefined): number | undefined => (/^\s*[0-2]\s*$/.test(text ?? '') ? Number(text) : undefined);
            if ((own ?? '').trim() !== '' && parse(own) === undefined) {
                warnings.push(`${key}: invalid ${what} level '${own}' ignored`);
            }
            return parse(own) ?? parse(ofObject) ?? 0;
        };
        // the key tells a VAR ("0x2100:00") from an ARRAY or RECORD itself ("0x2001"); the address shown does not
        const add = (index: number, subIndex: number | null, address: string, name: string | undefined,
                     meta: MetaTextsJson | undefined, off: boolean, objectMeta?: MetaTextsJson): void => {
            const key = metaAddress(index, subIndex);
            const read = level(key, 'read', meta?.accessRead, objectMeta?.accessRead);
            this.entries.set(key, {
                index, subIndex, address, name: name ?? '', inFirmware: !off,
                texts: meta?.texts ?? {}, multiplierText: meta?.multiplier ?? '',
                // an entry that cannot be seen cannot be changed either
                read, write: Math.max(read, level(key, 'write', meta?.accessWrite, objectMeta?.accessWrite)),
            });
        };
        for (const key of Object.keys(objects).sort()) {
            const object = objects[key];
            const index = parseInt(key, 16);
            if (object.disabled || Number.isNaN(index)) {
                continue;
            }
            const objectOff = exportOff(object.meta);
            if (isVar(object)) {
                add(index, 0, metaAddress(index), object.name, object.meta, objectOff);
                continue;
            }
            add(index, null, metaAddress(index), object.name, object.meta, objectOff);
            for (const subKey of Object.keys(object.subObjects ?? {}).sort()) {
                const sub = (object.subObjects ?? {})[subKey];
                const subIndex = parseInt(subKey, 16);
                if (!Number.isNaN(subIndex)) {
                    add(index, subIndex, metaAddress(index, subIndex), sub.name, sub.meta, objectOff || exportOff(sub.meta), object.meta);
                }
            }
        }
    }

    private languagesOfTexts(): string[] {
        const found = new Set<string>();
        for (const entry of this.entries.values()) {
            for (const key of Object.keys(entry.texts)) {
                const pos = key.lastIndexOf(':');
                if (pos > 0 && pos < key.length - 1) {
                    found.add(key.substring(pos + 1));
                }
            }
        }
        return [...found].sort();
    }

    /** Maps the addresses of the object dictionary to entries, following the UI addresses (metaRef) */
    private buildMapping(metaObjects: Record<string, OdObjectJson>, warnings: string[]): void {
        const lookup = (target: { index: number; subIndex: number | null }, from: string): Entry | undefined => {
            // a reference to a VAR without sub-index means the VAR
            const sub = target.subIndex === null && isVar(metaObjects[hex(target.index, 4)]) ? 0 : target.subIndex;
            const address = metaAddress(target.index, sub);
            const entry = this.entries.get(address);
            if (!entry && address !== from) {
                warnings.push(`${from}: UI address ${address} does not exist`);
            }
            return entry;
        };
        const reference = (text: string | undefined, from: string): { index: number; subIndex: number | null } | undefined => {
            if (text === undefined || text.trim() === '') {
                return undefined;
            }
            const target = parseMetaAddress(text);
            if (!target) {
                warnings.push(`${from}: invalid UI address '${text}' ignored`);
            }
            return target;
        };
        const map = (address: string, entry: Entry | undefined): void => {
            if (entry) {
                this.mapping.set(address, entry);
            }
        };

        for (const key of Object.keys(this.od)) {
            const object = this.od[key];
            const index = parseInt(key, 16);
            if (object.disabled || Number.isNaN(index)) {
                continue;
            }
            const objectRef = reference(object.meta?.metaRef, metaAddress(index));
            if (isVar(object)) {
                const own = metaAddress(index, 0);
                map(own, lookup(objectRef ?? { index, subIndex: 0 }, own));
                continue;
            }
            const ownObject = metaAddress(index);
            map(ownObject, lookup(objectRef ?? { index, subIndex: null }, ownObject));
            for (const subKey of Object.keys(object.subObjects ?? {})) {
                const subIndex = parseInt(subKey, 16);
                if (Number.isNaN(subIndex)) {
                    continue;
                }
                const own = metaAddress(index, subIndex);
                const subRef = reference((object.subObjects ?? {})[subKey].meta?.metaRef, own);
                let target = { index, subIndex: subIndex as number | null };
                if (subRef) {
                    target = { index: subRef.index, subIndex: subRef.subIndex ?? subIndex };
                } else if (objectRef) {
                    target = { index: objectRef.index, subIndex };
                }
                map(own, lookup(target, own));
            }
        }
    }

    private buildMenus(definitions: MenuJson[], metaObjects: Record<string, OdObjectJson>, warnings: string[]): Menu[] {
        if (definitions.length === 0) {
            return [];
        }
        // of two menus with the same identifier the first one counts
        const byId = new Map<string, Menu>();
        for (const source of definitions) {
            const id = source.id ?? '';
            if (!byId.has(id)) {
                byId.set(id, { id, name: source.label ?? '', parent: undefined, children: [], items: [], labels: source.labels ?? {}, source });
            }
        }
        let root = byId.get(MAIN_MENU_ID);
        if (!root) {
            root = { id: MAIN_MENU_ID, name: 'Mainmenu', parent: undefined, children: [], items: [], labels: {}, source: {} };
            byId.set(MAIN_MENU_ID, root);
        }
        const parentOf = (menu: Menu): Menu | undefined => byId.get(menu.source.parentId || MAIN_MENU_ID);
        for (const source of definitions) {
            const menu = byId.get(source.id ?? '');
            if (!menu || menu === root || menu.source !== source) {
                continue;
            }
            // walk up to the main menu; a menu below an unknown menu or below itself goes below the main menu
            let parent = parentOf(menu);
            let ancestor = parent;
            for (let steps = 0; ancestor && ancestor !== root && steps <= byId.size; steps++) {
                ancestor = ancestor === menu ? undefined : parentOf(ancestor);
            }
            if (ancestor !== root) {
                warnings.push(`Menu '${menu.name}': menu above not found, placed in the main menu`);
                parent = root;
            }
            menu.parent = parent;
            (parent as Menu).children.push(menu);
        }

        // the main menu first, then level by level
        const result: Menu[] = [];
        const queue: Menu[] = [root];
        for (let menu = queue.shift(); menu; menu = queue.shift()) {
            result.push(menu);
            queue.push(...menu.children);
        }

        for (const menu of result) {
            for (const text of menu.source.items ?? []) {
                const address = parseMetaAddress(text);
                if (!address) {
                    warnings.push(`Menu '${menu.name}': invalid address '${text}' ignored`);
                    continue;
                }
                const object = this.od[hex(address.index, 4)] ?? metaObjects[hex(address.index, 4)];
                // an address without sub-index of a VAR means the VAR
                const item = this.item(address.index, address.subIndex === null && isVar(object) ? 0 : address.subIndex);
                if (item) {
                    menu.items.push(item);
                    if (!item.entry) {
                        warnings.push(`Menu '${menu.name}': ${item.address} has no entry with texts`);
                    }
                } else {
                    warnings.push(`Menu '${menu.name}': ${metaAddress(address.index, address.subIndex)} is not in the object dictionary, left out`);
                }
            }
        }
        return result;
    }
}
