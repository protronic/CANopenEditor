/*
 * Tests of meta.ts. Run with Node.js 22.18 or newer:  node --test demo/web/
 */
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { Meta, metaAddress, parseMetaAddress } from './meta.ts';
import type { DeviceJson } from './meta.ts';

const sub0 = { name: 'Highest sub-index supported', dataType: 'UNSIGNED8', sdo: 'ACCESS_SDO_RO' };

/** A user interface file as EDSSharp exports it (meta.json), reduced to what the module reads */
const metaJson: DeviceJson = {
    objects: {
        '2000': {
            name: 'Digitale Ausgaenge',
            objectType: 'OBJECT_TYPE_ARRAY',
            meta: { texts: { 'label:de': 'Ausgänge', 'label:en': 'Outputs' } },
            subObjects: {
                '00': sub0,
                '01': {
                    name: 'Ausgang 1', dataType: 'BOOLEAN', sdo: 'ACCESS_SDO_RW',
                    meta: {
                        texts: {
                            'label:de': 'Ausgang 1', 'label:en': 'Output 1',
                            'value.0:de': 'Aus', 'value.0:en': 'Off', 'value.1:de': 'Ein', 'value.1:en': 'On',
                        },
                    },
                },
                '02': {
                    name: 'Ausgang 2', dataType: 'BOOLEAN', sdo: 'ACCESS_SDO_RW',
                    meta: { texts: { 'label:de': 'Ausgang 2', 'value.0:de': 'Aus', 'value.1:de': 'Ein', 'value.-1:de': 'Fehler', 'value.10:de': 'Test' } },
                },
            },
        },
        '2100': {
            name: 'Temperatur',
            objectType: 'OBJECT_TYPE_VAR',
            subObjects: { '00': { dataType: 'INTEGER16', sdo: 'ACCESS_SDO_RO', lowLimit: '-400', highLimit: '1250' } },
            meta: {
                texts: {
                    'label:de': 'Temperatur', 'label:en': 'Temperature', 'unit:de': '°C',
                    'tooltip:de': 'Gemessene Temperatur', 'description:en': 'Measured on the main board.',
                },
                textExport: ['tooltip'],
                multiplier: '0.1',
            },
        },
        '2101': {
            name: 'Spannung',
            objectType: 'OBJECT_TYPE_VAR',
            subObjects: { '00': { dataType: 'REAL32', sdo: 'ACCESS_SDO_RW' } },
            meta: { texts: { 'label:de': 'Spannung', 'unit:de': 'V' }, multiplier: '0.01' },
        },
        '2102': {
            name: 'Geraetename',
            objectType: 'OBJECT_TYPE_VAR',
            subObjects: { '00': { dataType: 'VISIBLE_STRING', sdo: 'ACCESS_SDO_RW' } },
            meta: { texts: { 'label:de': 'Gerätename' } },
        },
        '2200': {
            name: 'Intern',
            objectType: 'OBJECT_TYPE_VAR',
            subObjects: { '00': { dataType: 'UNSIGNED8', sdo: 'ACCESS_SDO_RO' } },
            meta: { texts: { 'label:de': 'Intern' }, textExport: ['none'] },
        },
        '2300': {
            disabled: true,
            name: 'Abgeschaltet',
            objectType: 'OBJECT_TYPE_VAR',
            subObjects: { '00': { dataType: 'UNSIGNED8' } },
            meta: { texts: { 'label:de': 'Abgeschaltet' } },
        },
        '2400': {
            name: 'Ohne Texte',
            objectType: 'OBJECT_TYPE_VAR',
            subObjects: { '00': { dataType: 'UNSIGNED16', sdo: 'ACCESS_SDO_RW' } },
        },
    },
    textInfo: {
        languages: ['de', 'en'],
        fallbackLanguage: 'de',
        menuStructure: {
            maxDepth: 3,
            menus: [
                { id: '0', parentId: '', label: 'Mainmenu', labels: { de: 'Hauptmenü', en: 'Main menu' }, items: [] },
                {
                    id: '1', parentId: '0', label: 'Menu 1', labels: { de: 'Werte', en: 'Values' },
                    items: ['0x2100', '0x2000:01', '0x2000', '0x2001:02', '2105', '0x2400', '0x7777', 'xyz', '0x2100:05'],
                },
                { id: '2', parentId: '9', label: 'Menu 2', labels: { de: 'Verwaist' }, items: ['0x2101', '0x2102', '0x2106'] },
                { id: '3', parentId: '1', label: 'Menu 1.1', labels: { de: 'Unten' }, items: [] },
                { id: '1', parentId: '0', label: 'Menu 9', labels: { de: 'Doppelt' }, items: [] },
                { id: '5', parentId: '6', label: 'Menu 5', labels: {}, items: [] },
                { id: '6', parentId: '5', label: 'Menu 6', labels: {}, items: [] },
            ],
        },
    },
};

/** The object dictionary of the device (OD.json): the same objects, and entries that use the texts of others */
const odJson: DeviceJson = {
    objects: {
        ...metaJson.objects,
        '2001': {
            name: 'Weitere Ausgaenge',
            objectType: 'OBJECT_TYPE_ARRAY',
            meta: { metaRef: '0x2000' },
            subObjects: {
                '00': sub0,
                '01': { name: 'a', dataType: 'BOOLEAN', sdo: 'ACCESS_SDO_RW' },
                '02': { name: 'b', dataType: 'BOOLEAN', sdo: 'ACCESS_SDO_RO', meta: { metaRef: '0x2000:01' } },
                '03': { name: 'c', dataType: 'INTEGER16', sdo: 'ACCESS_SDO_RO', meta: { metaRef: '2100:0' } },
                '04': { name: 'd', dataType: 'INTEGER16', sdo: 'ACCESS_SDO_RO', meta: { metaRef: '0x2100' } },
            },
        },
        '2105': {
            name: 'Zweite Temperatur',
            objectType: 'OBJECT_TYPE_VAR',
            subObjects: { '00': { dataType: 'INTEGER16', sdo: 'ACCESS_SDO_RO' } },
            meta: { metaRef: '0x2100' },
        },
        '2106': {
            name: 'Falscher Verweis',
            objectType: 'OBJECT_TYPE_VAR',
            subObjects: { '00': { dataType: 'INTEGER16' } },
            meta: { metaRef: '0x9999' },
        },
        '2107': {
            name: 'Kaputter Verweis',
            objectType: 'OBJECT_TYPE_VAR',
            subObjects: { '00': { dataType: 'INTEGER16' } },
            meta: { metaRef: 'xyz' },
        },
    },
};

test('addresses', () => {
    assert.equal(metaAddress(0x2100), '0x2100');
    assert.equal(metaAddress(0x2001, 2), '0x2001:02');
    assert.deepEqual(parseMetaAddress('0x1400:01'), { index: 0x1400, subIndex: 1 });
    assert.deepEqual(parseMetaAddress(' 1400 '), { index: 0x1400, subIndex: null });
    assert.deepEqual(parseMetaAddress('1400:1'), { index: 0x1400, subIndex: 1 });
    assert.equal(parseMetaAddress('xyz'), undefined);
    assert.equal(parseMetaAddress(undefined), undefined);
});

test('texts with fallback, and every function accepts a missing entry', () => {
    const meta = new Meta(metaJson, odJson);
    assert.deepEqual(meta.languages, ['de', 'en']);
    assert.equal(meta.language, 'de');

    const temperature = meta.find(0x2100);
    assert.equal(temperature?.address, '0x2100');
    assert.equal(temperature?.subIndex, 0);
    assert.equal(temperature?.name, 'Temperatur');
    assert.equal(meta.text(temperature, 'label'), 'Temperatur');
    assert.equal(meta.text(temperature, 'description'), undefined); // only English

    assert.equal(meta.setLanguage('fr'), false);
    assert.equal(meta.setLanguage('en'), true);
    assert.equal(meta.text(temperature, 'label'), 'Temperature');
    assert.equal(meta.text(temperature, 'unit'), '°C'); // fallback language
    assert.equal(meta.textIn(temperature, 'unit', 'en'), undefined);
    assert.equal(meta.text(temperature, 'description'), 'Measured on the main board.');

    assert.equal(meta.find(0x5000), undefined);
    assert.equal(meta.find(0x2300), undefined); // disabled
    assert.equal(meta.text(undefined, 'label'), undefined);
    assert.equal(meta.valueText(undefined, 1), undefined);
    assert.deepEqual(meta.values(undefined), []);
    assert.equal(meta.multiplier(undefined), 1);
    assert.equal(meta.decimals(undefined), 0);
    assert.equal(meta.format(undefined, 42), '42');
    assert.equal(meta.menuLabel(undefined), undefined);

    // an entry without texts exists, its texts are missing
    assert.equal(meta.find(0x2400)?.name, 'Ohne Texte');
    assert.equal(meta.text(meta.find(0x2400), 'label'), undefined);
    assert.equal(meta.find(0x2200)?.inFirmware, false);
    assert.equal(temperature?.inFirmware, true);
});

test('objects and sub entries', () => {
    const meta = new Meta(metaJson, odJson);
    assert.equal(meta.text(meta.findObject(0x2000), 'label'), 'Ausgänge');
    assert.equal(meta.findObject(0x2000)?.subIndex, null);
    assert.equal(meta.text(meta.find(0x2000, 1), 'label'), 'Ausgang 1');
    assert.equal(meta.find(0x2000, 1)?.address, '0x2000:01');
    assert.equal(meta.text(meta.find(0x2000, 0), 'label'), undefined); // sub-index 0 of the array, not its title
    assert.equal(meta.findObject(0x2100), undefined);                  // a VAR is found with find()
    assert.equal(meta.find(0x2000, 7), undefined);
});

test('UI addresses of the object dictionary', () => {
    const meta = new Meta(metaJson, odJson);
    assert.equal(meta.find(0x2105)?.address, '0x2100');                     // VAR -> VAR
    assert.equal(meta.findObject(0x2001)?.address, '0x2000');               // object -> object
    assert.equal(meta.find(0x2001, 1)?.address, '0x2000:01');               // object reference, own sub-index
    assert.equal(meta.find(0x2001, 2)?.address, '0x2000:01');               // reference of the sub entry
    assert.equal(meta.find(0x2001, 3)?.address, '0x2100');                  // reference to a VAR: with sub-index 0
    assert.equal(meta.find(0x2001, 4), undefined);                          // without one the own sub-index is used
    assert.ok(meta.warnings.includes('0x2001:04: UI address 0x2100:04 does not exist'));
    assert.equal(meta.find(0x2106), undefined);
    assert.equal(meta.find(0x2107)?.name, undefined);                       // invalid reference: own address, not in the file
    assert.ok(meta.warnings.includes('0x2106:00: UI address 0x9999 does not exist'));
    assert.ok(meta.warnings.includes("0x2107: invalid UI address 'xyz' ignored"));

    // without the object dictionary only the addresses of the user interface file are known
    const alone = new Meta(metaJson);
    assert.equal(alone.find(0x2105), undefined);
    assert.equal(alone.text(alone.find(0x2100), 'label'), 'Temperatur');
});

test('value texts', () => {
    const meta = new Meta(metaJson, odJson);
    const out1 = meta.find(0x2000, 1);
    const out2 = meta.find(0x2000, 2);
    assert.equal(meta.valueText(out1, 1), 'Ein');
    assert.equal(meta.valueText(out1, 2), undefined);
    assert.equal(meta.valueText(out1, 0.5), undefined);
    assert.deepEqual(meta.values(out2), [
        { value: -1, text: 'Fehler' }, { value: 0, text: 'Aus' }, { value: 1, text: 'Ein' }, { value: 10, text: 'Test' },
    ]);
    meta.setLanguage('en');
    assert.deepEqual(meta.values(out1), [{ value: 0, text: 'Off' }, { value: 1, text: 'On' }]);
    assert.equal(meta.valueText(out2, 1), 'Ein'); // fallback language
    assert.deepEqual(meta.values(meta.find(0x2100)), []);
});

test('scaling and formatting', () => {
    const meta = new Meta(metaJson, odJson);
    const temperature = meta.find(0x2100);
    assert.equal(meta.multiplier(temperature), 0.1);
    assert.equal(meta.decimals(temperature), 1);
    assert.equal(meta.format(temperature, 215), '21.5 °C');
    assert.equal(meta.format(temperature, -5), '-0.5 °C');
    assert.equal(meta.format(temperature, 0), '0.0 °C');
    assert.equal(meta.format(meta.find(0x2000, 1), 1), 'Ein');
    assert.equal(meta.format(meta.find(0x2000, 1), 7), '7');
    assert.equal(meta.format(meta.find(0x2400), 1234), '1234');
    assert.equal(meta.toRaw(temperature, 21.5), 215);
    assert.equal(meta.toRaw(temperature, -0.34), -3);
    assert.equal(meta.toRaw(meta.find(0x2400), 7), 7);

    // by data type: a REAL holds the displayed value, a string is shown as it is
    const voltage = meta.item(0x2101);
    assert.equal(voltage?.dataType, 'REAL32');
    assert.equal(meta.formatValue(voltage!, 12.3456), '12.35 V');
    assert.equal(meta.formatValue(voltage!, -0.001), '0.00 V');
    assert.equal(meta.formatValue(meta.item(0x2100)!, 215), '21.5 °C');
    assert.equal(meta.formatValue(meta.item(0x2102)!, 'Demo-IO'), 'Demo-IO');
    assert.equal(meta.formatValue(meta.item(0x2000, 1)!, true), 'Ein');
    assert.equal(meta.formatValue(meta.item(0x2100)!, undefined), '');
    assert.equal(Meta.isInteger('INTEGER16'), true);
    assert.equal(Meta.isInteger('REAL32'), false);
    assert.equal(Meta.isInteger('VISIBLE_STRING'), false);
});

test('items: data type, access and limits from the object dictionary', () => {
    const meta = new Meta(metaJson, odJson);
    assert.deepEqual(meta.item(0x2100), {
        index: 0x2100, subIndex: 0, isObject: false, address: '0x2100', entry: meta.find(0x2100),
        dataType: 'INTEGER16', writable: false, lowLimit: '-400', highLimit: '1250',
    });
    assert.equal(meta.item(0x2000, 1)?.writable, true);
    assert.equal(meta.item(0x2000, 1)?.address, '0x2000:01');
    assert.equal(meta.item(0x2000, null)?.isObject, true);
    assert.equal(meta.item(0x2000, null)?.entry, meta.findObject(0x2000));
    assert.equal(meta.item(0x2100, null)?.isObject, false); // a VAR has no object of its own
    assert.equal(meta.item(0x2100, 5), undefined);
    assert.equal(meta.item(0x2000, 9), undefined);
    assert.equal(meta.item(0x7777), undefined);
    assert.equal(meta.item(0x2300), undefined); // disabled
});

test('menus', () => {
    const meta = new Meta(metaJson, odJson);
    const main = meta.mainMenu;
    assert.equal(main?.id, '0');
    assert.equal(main?.parent, undefined);
    assert.equal(meta.menuLabel(main), 'Hauptmenü');
    // submenus in the order of the file; menus without a valid menu above are placed in the main menu
    assert.deepEqual(main?.children.map((menu) => menu.name), ['Menu 1', 'Menu 2', 'Menu 5', 'Menu 6']);
    assert.deepEqual(meta.menus.map((menu) => menu.name), ['Mainmenu', 'Menu 1', 'Menu 2', 'Menu 5', 'Menu 6', 'Menu 1.1']);

    const values = meta.menu('1');
    assert.equal(values?.name, 'Menu 1'); // of two menus with the same identifier the first one counts
    assert.equal(values?.parent, main);
    assert.deepEqual(values?.children.map((menu) => menu.name), ['Menu 1.1']);
    assert.deepEqual(values?.items.map((item) => item.address), ['0x2100', '0x2000:01', '0x2000', '0x2001:02', '0x2105', '0x2400']);
    assert.deepEqual(values?.items.map((item) => item.isObject), [false, false, true, false, false, false]);
    assert.deepEqual(values?.items.map((item) => meta.text(item.entry, 'label')),
        ['Temperatur', 'Ausgang 1', 'Ausgänge', 'Ausgang 1', 'Temperatur', undefined]);
    assert.equal(values?.items[2].dataType, '');
    assert.equal(values?.items[4].dataType, 'INTEGER16');

    meta.setLanguage('en');
    assert.equal(meta.menuLabel(values), 'Values');
    assert.equal(meta.menuLabel(meta.menu('3')), 'Unten'); // fallback language
    assert.equal(meta.menuLabel(meta.menu('5')), undefined);
    assert.equal(meta.menu('nope'), undefined);

    assert.ok(meta.warnings.includes("Menu 'Menu 2': menu above not found, placed in the main menu"));
    assert.ok(meta.warnings.includes("Menu 'Menu 1': 0x7777 is not in the object dictionary, left out"));
    assert.ok(meta.warnings.includes("Menu 'Menu 1': 0x2100:05 is not in the object dictionary, left out"));
    assert.ok(meta.warnings.includes("Menu 'Menu 1': invalid address 'xyz' ignored"));
    // an entry without texts stays in its menu, without entry, and is reported
    assert.deepEqual(meta.menu('2')?.items.map((item) => item.entry?.address), ['0x2101', '0x2102', undefined]);
    assert.ok(meta.warnings.includes("Menu 'Menu 2': 0x2106 has no entry with texts"));
});

test('access levels', () => {
    const withLevels: DeviceJson = structuredClone(metaJson);
    const objects = withLevels.objects!;
    objects['2100'].meta!.accessRead = '1';                             // a VAR: write follows read
    objects['2101'].meta!.accessWrite = '2';
    objects['2000'].meta!.accessRead = '1';                             // an array: the default for its sub entries
    objects['2000'].meta!.accessWrite = '2';
    objects['2000'].subObjects!['02'].meta!.accessRead = '0';           // an explicit 0 overrides the array
    objects['2000'].subObjects!['02'].meta!.accessWrite = '1';
    objects['2102'].meta!.accessRead = '2';
    objects['2102'].meta!.accessWrite = '0';                            // below read: read applies
    objects['2400'].meta = { accessRead: '7', accessWrite: ' 1 ' };     // invalid counts as not set
    const meta = new Meta(withLevels, { objects: { ...odJson.objects, ...objects } });
    const levels = (entry: ReturnType<Meta['find']>) => `${meta.accessRead(entry)}/${meta.accessWrite(entry)}`;

    assert.equal(Meta.ACCESS_LEVELS, 3);
    assert.equal(levels(meta.find(0x2100)), '1/1');
    assert.equal(levels(meta.find(0x2101)), '0/2');
    assert.equal(levels(meta.findObject(0x2000)), '1/2');
    assert.equal(levels(meta.find(0x2000, 1)), '1/2');
    assert.equal(levels(meta.find(0x2000, 2)), '0/1');
    assert.equal(levels(meta.find(0x2102)), '2/2');
    assert.equal(levels(meta.find(0x2400)), '0/1');
    assert.equal(levels(meta.find(0x2105)), '1/1');                     // uses the texts of 0x2100, and its levels
    assert.equal(levels(meta.find(0x2001, 2)), '1/2');                  // UI address 0x2000:01
    assert.equal(levels(undefined), '2/2');                             // a missing entry needs the highest level
    assert.ok(meta.warnings.includes("0x2400:00: invalid read level '7' ignored"));

    // menus: "Menu 1" has 0x2400 for everyone; "Menu 2" has 0x2101 (0), 0x2102 (2) and an entry without texts
    assert.equal(meta.menuAccess(meta.menu('1')), 0);
    assert.equal(meta.menuAccess(meta.menu('2')), 0);
    assert.equal(meta.menuAccess(meta.menu('3')), 0);                   // empty: shown
    assert.equal(meta.menuAccess(meta.mainMenu), 0);
    assert.equal(meta.menuAccess(undefined), 2);
    objects['2101'].meta!.accessRead = '1';
    const stricter = new Meta(withLevels, { objects: { ...odJson.objects, ...objects } });
    assert.equal(stricter.menuAccess(stricter.menu('2')), 1);           // nothing in it below level 1

    // without levels everything is for everyone
    const plain = new Meta(metaJson, odJson);
    assert.equal(plain.accessRead(plain.find(0x2100)), 0);
    assert.equal(plain.accessWrite(plain.find(0x2000, 1)), 0);
});

test('files without texts or menus', () => {
    const empty = new Meta({});
    assert.deepEqual(empty.languages, []);
    assert.equal(empty.mainMenu, undefined);
    assert.deepEqual(empty.menus, []);
    assert.equal(empty.find(0x2100), undefined);
    assert.equal(empty.format(undefined, 3), '3');

    // languages are taken from the texts if the file does not list them
    const bare = new Meta({ objects: metaJson.objects });
    assert.deepEqual(bare.languages, ['de', 'en']);
    assert.equal(bare.fallbackLanguage, 'de');
});
