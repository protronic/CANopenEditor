using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using libEDSsharp;
using Xunit;

namespace Tests
{
    /// <summary>
    /// The "CanOpenNode Meta" exporter (meta.c / meta.h): generated code compiles warning-free and
    /// returns every text, value text and multiplier of the project, see docs/meta-texts.md
    /// </summary>
    public sealed class MetaExporterTests : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), "meta-export-" + Guid.NewGuid().ToString("N"));

        public MetaExporterTests()
        {
            Directory.CreateDirectory(folder);
        }

        public void Dispose()
        {
            Directory.Delete(folder, true);
        }

        /// <summary>Object dictionary using the meta project: 0x2101 shares the texts of 0x2100, 0x2120 those of the array 0x2110</summary>
        private static EDSsharp SourceOd()
        {
            EDSsharp od = MetaTextsTests.Model();
            foreach (ODentry e in od.ods.Values)
            {
                e.prop.CO_texts.Clear();
                e.prop.CO_metaRef = "";
                foreach (ODentry sub in e.subobjects.Values)
                {
                    sub.prop.CO_texts.Clear();
                    sub.prop.CO_metaRef = "";
                }
            }
            od.textInfo = new MetaTextInfo();
            od.ods.Add(0x2101, new ODentry("Boiler temperature 2", 0x2101, DataType.INTEGER16, "0", EDSsharp.AccessType.ro, PDOMappingType.optional));
            od.ods[0x2101].prop.CO_metaRef = "0x2100";

            var copy = od.ods[0x2110].Clone();
            copy.Index = 0x2120;
            copy.prop.CO_metaRef = "0x2110";
            od.ods.Add(0x2120, copy);
            return od;
        }

        private static EDSsharp MetaProject()
        {
            EDSsharp meta = MetaTextsTests.Model();
            meta.ods[0x2110].prop.CO_metaRef = ""; // in the meta project the texts are used directly
            meta.ods[0x2110].subobjects[2].prop.CO_metaRef = "";
            meta.ods[0x2110].subobjects[2].prop.CO_texts["label:de"] = "Eingang 2";
            meta.ods[0x2110].subobjects[2].prop.CO_texts["label:en"] = "Input 2";
            meta.ods[0x2200].prop.CO_texts["value.-1:de"] = "Fehler";
            // same value list as 0x2200: stored only once
            var mode2 = new ODentry("Operating mode 2", 0x2201, DataType.UNSIGNED8, "0", EDSsharp.AccessType.rw, PDOMappingType.no);
            foreach (var t in meta.ods[0x2200].prop.CO_texts.Where(t => t.Key.StartsWith("value.")))
                mode2.prop.CO_texts[t.Key] = t.Value;
            meta.ods.Add(0x2201, mode2);
            return meta;
        }

        [Fact]
        public void Export_WritesHeaderAndSource()
        {
            var exporter = new CanOpenNodeMetaExporter { SourceOd = SourceOd(), GlyphFile = Path.Combine(folder, "glyphs.txt") };
            exporter.Export(Path.Combine(folder, "meta.c"), MetaProject());

            string h = File.ReadAllText(Path.Combine(folder, "meta.h"));
            string c = File.ReadAllText(Path.Combine(folder, "meta.c"));
            Assert.Contains("META_LANG_DE = 0", h);
            Assert.Contains("META_LANG_EN = 1", h);
            Assert.Contains("#define META_LANG_FALLBACK META_LANG_DE", h);
            Assert.Contains("#define META_H2100 ", h);
            Assert.Contains("#define META_H2110 ", h);
            Assert.Contains("#define META_H2110_01 ", h);
            Assert.Contains("meta_id_t meta_find(uint16_t index, uint8_t subIndex);", h);
            Assert.DoesNotContain("Erster Eingang", c); // descriptions are not exported
            Assert.Contains("Kesseltemp.", c);

            string glyphs = File.ReadAllText(Path.Combine(folder, "glyphs.txt"));
            Assert.Contains("°", glyphs);
            Assert.Contains("ä", glyphs);
            Assert.Equal(glyphs.TrimEnd('\n').Distinct().Count(), glyphs.TrimEnd('\n').Length);
        }

        [Fact]
        public void Export_SomeLanguages_KeepsFallbackTexts()
        {
            // only English: German texts (the fallback) stand in where English is missing, e.g. the unit
            var exporter = new CanOpenNodeMetaExporter { SourceOd = SourceOd(), Languages = new[] { "en" }, GlyphFile = Path.Combine(folder, "sub", "glyphs.txt") };
            Directory.CreateDirectory(Path.Combine(folder, "sub"));
            exporter.Export(Path.Combine(folder, "out", "meta.c"), MetaProject());

            string h = File.ReadAllText(Path.Combine(folder, "out", "meta.h"));
            string c = File.ReadAllText(Path.Combine(folder, "out", "meta.c"));
            Assert.Contains("META_LANG_EN = 0", h);
            Assert.DoesNotContain("META_LANG_DE", h);
            Assert.Contains("Boiler temp.", c);       // own English label
            Assert.Contains("\\302\\260C", c);        // unit "°C" only exists in German
            Assert.Contains("Fehler", c);             // value text only in German
            Assert.DoesNotContain("Kesseltemp.", c);  // German label not needed, English exists
        }

        [Fact]
        public void Export_WarnsAboutTooLongTextsAndMissingAddresses()
        {
            EDSsharp meta = MetaProject();
            meta.ods[0x2100].prop.CO_texts["label:en"] = "A label that is much too long";
            EDSsharp od = SourceOd();
            od.ods[0x2101].prop.CO_metaRef = "0x2999";
            var exporter = new CanOpenNodeMetaExporter { SourceOd = od };
            exporter.Export(Path.Combine(folder, "meta"), meta);
            Assert.Contains(exporter.Messages, m => m.Contains("label:en") && m.Contains("more than 16"));
            Assert.Contains(exporter.Messages, m => m.Contains("0x2999") && m.Contains("does not exist"));
        }

        [Fact]
        public void Export_LeavesOutEntriesNotShownOnTheDisplay()
        {
            // the whole array 0x2110: neither the object nor its sub entries are exported
            EDSsharp meta = MetaProject();
            meta.ods[0x2110].prop.CO_textExport.Add(MetaTexts.ExportNone);
            var exporter = new CanOpenNodeMetaExporter { SourceOd = SourceOd() };
            exporter.Export(Path.Combine(folder, "meta.c"), meta);
            string h = File.ReadAllText(Path.Combine(folder, "meta.h"));
            string c = File.ReadAllText(Path.Combine(folder, "meta.c"));
            Assert.Contains("#define META_H2100 ", h);
            Assert.DoesNotContain("META_H2110", h);
            Assert.DoesNotContain("Analogeing", c);
            Assert.DoesNotContain("Eingang 1", c);
            // 0x2120 refers to 0x2110: reported, with the reason
            Assert.Contains(exporter.Messages, m => m.Contains("0x2120") && m.Contains("0x2110") && m.Contains("not exported"));
            Assert.DoesNotContain(exporter.Messages, m => m.Contains("does not exist"));

            // one sub entry only
            meta = MetaProject();
            meta.ods[0x2110].subobjects[1].prop.CO_textExport.Add(MetaTexts.ExportNone);
            exporter = new CanOpenNodeMetaExporter { SourceOd = SourceOd() };
            exporter.Export(Path.Combine(folder, "meta.c"), meta);
            h = File.ReadAllText(Path.Combine(folder, "meta.h"));
            Assert.Contains("#define META_H2110 ", h);
            Assert.DoesNotContain("META_H2110_01", h);
            Assert.Contains("#define META_H2110_02 ", h);
        }

        [Fact]
        public void Export_DefaultLabelLengthIs32()
        {
            EDSsharp meta = MetaProject();
            meta.textInfo.MaxLength.Clear();
            meta.ods[0x2100].prop.CO_texts["label:de"] = new string('a', 32);
            meta.ods[0x2100].prop.CO_texts["label:en"] = new string('b', 33);
            var exporter = new CanOpenNodeMetaExporter { SourceOd = SourceOd() };
            exporter.Export(Path.Combine(folder, "meta"), meta);
            Assert.Contains(exporter.Messages, m => m.Contains("label:en") && m.Contains("more than 32"));
            Assert.DoesNotContain(exporter.Messages, m => m.Contains("label:de"));
        }

        /// <summary>
        /// MetaProject() with menus: main menu (0x2200), "Menu 1" (0x2100, 0x2101 which uses the texts of 0x2100,
        /// 0x2110:01), below it "Menu 1.1" (the array 0x2110 itself, 0x2120:02 which uses the texts of 0x2110:02),
        /// and "Menu 2" without entries
        /// </summary>
        private static EDSsharp MetaProjectWithMenus()
        {
            EDSsharp meta = MetaProject();
            meta.textInfo.MenuMaxDepth = 3;
            meta.textInfo.Menus.Add(new MetaMenu { Id = "0", ParentId = null, Label = "Mainmenu", Items = { "0x2200" } });
            var menu1 = new MetaMenu { Id = "1", ParentId = "0", Label = "Menu 1", Items = { "0x2100", "0x2101", "0x2110:01" } };
            menu1.Labels["de"] = "Messwerte";
            menu1.Labels["en"] = "Measurements";
            meta.textInfo.Menus.Add(menu1);
            var menu11 = new MetaMenu { Id = "7", ParentId = "1", Label = "Menu 1.1", Items = { "0x2110", "0x2120:02" } };
            menu11.Labels["de"] = "Eingänge";
            meta.textInfo.Menus.Add(menu11);
            var menu2 = new MetaMenu { Id = "2", ParentId = "0", Label = "Menu 2" };
            menu2.Labels["de"] = "Betrieb";
            menu2.Labels["en"] = "Operation";
            meta.textInfo.Menus.Add(menu2);
            return meta;
        }

        [Fact]
        public void Export_WithoutMenus_HasNoMenuApi()
        {
            var exporter = new CanOpenNodeMetaExporter { SourceOd = SourceOd() };
            exporter.Export(Path.Combine(folder, "meta.c"), MetaProject());
            Assert.DoesNotContain("menu", File.ReadAllText(Path.Combine(folder, "meta.h")), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("menu", File.ReadAllText(Path.Combine(folder, "meta.c")), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("menus", exporter.Summary);
        }

        [Fact]
        public void Export_WritesMenus()
        {
            var exporter = new CanOpenNodeMetaExporter { SourceOd = SourceOd(), GlyphFile = Path.Combine(folder, "glyphs.txt") };
            exporter.Export(Path.Combine(folder, "meta.c"), MetaProjectWithMenus());
            Assert.Empty(exporter.Messages);
            Assert.Contains("4 menus", exporter.Summary);

            string h = File.ReadAllText(Path.Combine(folder, "meta.h"));
            Assert.Contains("#define META_MENU_COUNT 4u", h);
            // breadth-first: the submenus of the main menu first
            Assert.Contains("#define META_MENU_MAIN 0u", h);
            Assert.Contains("#define META_MENU_1 1u /* Menu 1: Messwerte */", h);
            Assert.Contains("#define META_MENU_2 2u /* Menu 2: Betrieb */", h);
            Assert.Contains("#define META_MENU_1_1 3u /* Menu 1.1: Eing", h);
            Assert.Contains("const meta_menu_item_t *meta_menu_item(meta_menu_t menu, uint16_t n);", h);
            Assert.Contains("#define META_TYPE_INTEGER16 0x0003u", h);
            Assert.Contains("uint16_t dataType;", h);
            // an entry carries the data type of its value in the object dictionary: 0x2100 is INTEGER16
            Assert.Contains("{ 0x2100u, 0, 0, 0, 0x0003u }", File.ReadAllText(Path.Combine(folder, "meta.c")));

            // the characters of the menu labels are in the glyph file ("B" only occurs in "Betrieb")
            Assert.Contains("B", File.ReadAllText(Path.Combine(folder, "glyphs.txt")));
        }

        [Fact]
        public void Export_Menus_ReportsWhatIsLeftOut()
        {
            EDSsharp meta = MetaProjectWithMenus();
            meta.ods[0x2200].prop.CO_textExport.Add(MetaTexts.ExportNone);
            meta.textInfo.Menus[1].Items.AddRange(new[] { "0x2999", "xyz", "0x2110:00" });
            meta.textInfo.Menus[1].Labels["en"] = "A menu label that is much too long";
            meta.textInfo.Menus[3].Labels.Clear();
            meta.textInfo.Menus.Add(new MetaMenu { Id = "8", ParentId = "99", Label = "Menu 9" });
            meta.textInfo.Menus[4].Labels["de"] = "Verwaist";
            // two menus above each other
            meta.textInfo.Menus.Add(new MetaMenu { Id = "10", ParentId = "11", Label = "Menu 3" });
            meta.textInfo.Menus.Add(new MetaMenu { Id = "11", ParentId = "10", Label = "Menu 3.1" });
            meta.textInfo.Menus[5].Labels["de"] = "Kreis A";
            meta.textInfo.Menus[6].Labels["de"] = "Kreis B";

            var exporter = new CanOpenNodeMetaExporter { SourceOd = SourceOd() };
            exporter.Export(Path.Combine(folder, "meta.c"), meta);

            Assert.Contains(exporter.Messages, m => m.Contains("'Mainmenu'") && m.Contains("0x2200") && m.Contains("not exported"));
            Assert.Contains(exporter.Messages, m => m.Contains("'Menu 1'") && m.Contains("0x2999") && m.Contains("not in the meta project"));
            Assert.Contains(exporter.Messages, m => m.Contains("'Menu 1'") && m.Contains("invalid address 'xyz'"));
            Assert.Contains(exporter.Messages, m => m.Contains("'Menu 1'") && m.Contains("0x2110:00") && m.Contains("has no texts"));
            Assert.Contains(exporter.Messages, m => m.Contains("'Menu 1'") && m.Contains("label:en") && m.Contains("more than 16"));
            Assert.Contains(exporter.Messages, m => m.Contains("'Menu 2'") && m.Contains("no label"));
            Assert.Contains(exporter.Messages, m => m.Contains("'Menu 9'") && m.Contains("placed in the main menu"));
            Assert.Contains(exporter.Messages, m => m.Contains("'Menu 3'") && m.Contains("placed in the main menu"));
            Assert.Contains(exporter.Messages, m => m.Contains("'Menu 3.1'") && m.Contains("placed in the main menu"));

            string c = File.ReadAllText(Path.Combine(folder, "meta.c"));
            string h = File.ReadAllText(Path.Combine(folder, "meta.h"));
            Assert.Contains("#define META_MENU_COUNT 7u", h);
            // the main menu lost its only entry, "Menu 1" keeps its three valid ones
            Assert.Contains("meta_menu_item_start[META_MENU_COUNT + 1u] = { 0, 0, 3,", c);
            string gcc = FindCompiler();
            if (gcc != null)
                Run(gcc, $"-std=c99 -Wall -Wextra -Werror -pedantic -c -o \"{Path.Combine(folder, "meta.o")}\" \"{Path.Combine(folder, "meta.c")}\"");
        }

        [Fact]
        public void Export_Menus_WithoutEntries_Compiles()
        {
            EDSsharp meta = MetaProject();
            meta.textInfo.Menus.Add(new MetaMenu { Id = "0", ParentId = null, Label = "Mainmenu" });
            var menu = new MetaMenu { Id = "1", ParentId = "0", Label = "Settings" }; // not named by level
            menu.Labels["en"] = "Settings";
            meta.textInfo.Menus.Add(menu);

            // only English: the German table is not needed
            var exporter = new CanOpenNodeMetaExporter { SourceOd = SourceOd() };
            exporter.Export(Path.Combine(folder, "meta.c"), meta);
            string h = File.ReadAllText(Path.Combine(folder, "meta.h"));
            string c = File.ReadAllText(Path.Combine(folder, "meta.c"));
            Assert.Contains("#define META_MENU_SETTINGS 1u", h);
            Assert.Contains("meta_menu_text[META_LANG_COUNT] = { NULL, meta_menu_en }", c);
            Assert.DoesNotContain("meta_menu_items[", c);
            string gcc = FindCompiler();
            if (gcc != null)
                Run(gcc, $"-std=c99 -Wall -Wextra -Werror -pedantic -c -o \"{Path.Combine(folder, "meta.o")}\" \"{Path.Combine(folder, "meta.c")}\"");
        }

        [Fact]
        public void Export_Menus_SomeLanguages_KeepFallbackLabels()
        {
            // only English: "Menu 1.1" has a German label only, which stands in
            var exporter = new CanOpenNodeMetaExporter { SourceOd = SourceOd(), Languages = new[] { "en" } };
            exporter.Export(Path.Combine(folder, "meta.c"), MetaProjectWithMenus());
            string c = File.ReadAllText(Path.Combine(folder, "meta.c"));
            Assert.Contains("Measurements", c);
            Assert.Contains("Eing\\303\\244nge", c);
            Assert.DoesNotContain("Messwerte", c);
        }

        [Fact]
        public void GeneratedCode_WalksTheMenus()
        {
            string gcc = FindCompiler();
            if (gcc == null)
                return; // no C compiler on this machine, e.g. Windows without MinGW

            var exporter = new CanOpenNodeMetaExporter { SourceOd = SourceOd() };
            exporter.Export(Path.Combine(folder, "meta.c"), MetaProjectWithMenus());

            File.WriteAllText(Path.Combine(folder, "main.c"), @"
#include <stdio.h>
#include ""meta.h""
static const char *s(const char *t) { return t ? t : ""(null)""; }
static void walk(meta_menu_t menu, int depth) {
    uint16_t i;
    printf(""%*s%s (above: %d)\n"", depth * 2, """", s(meta_menu_label(menu)), meta_menu_parent(menu) == META_MENU_NONE ? -1 : (int)meta_menu_parent(menu));
    for (i = 0; i < meta_menu_item_count(menu); i++) {
        const meta_menu_item_t *item = meta_menu_item(menu, i);
        meta_id_t found = item->isObject ? meta_find_object(item->index) : meta_find(item->index, item->subIndex);
        printf(""%*s- %04X:%02X%s type %u %s%s\n"", depth * 2 + 2, """", (unsigned)item->index, (unsigned)item->subIndex, item->isObject ? "" (object)"" : """",
            (unsigned)item->dataType, s(meta_text(item->id, META_TEXT_LABEL)), found == item->id ? """" : "" MISMATCH"");
    }
    for (i = 0; i < meta_menu_child_count(menu); i++)
        walk(meta_menu_child(menu, i), depth + 1);
}
int main(void) {
    int l;
    for (l = 0; l < META_LANG_COUNT; l++) {
        meta_set_language((meta_lang_t)l);
        printf(""[%s]\n"", meta_language_code(meta_get_language()));
        walk(META_MENU_MAIN, 0);
    }
    printf(""limits: %u %u %u %u %s %s %s\n"", (unsigned)meta_menu_parent(META_MENU_COUNT), (unsigned)meta_menu_child(META_MENU_1, 1),
        (unsigned)meta_menu_child_count(META_MENU_NONE), (unsigned)meta_menu_item_count(META_MENU_NONE),
        meta_menu_item(META_MENU_1, 3) == NULL ? ""NULL"" : ""item"", s(meta_menu_label(META_MENU_NONE)),
        s(meta_menu_label_lang(META_MENU_1_1, META_LANG_EN)));
    return 0;
}
");
            string exe = Path.Combine(folder, RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "menu-test.exe" : "menu-test");
            Run(gcc, $"-std=c99 -Wall -Wextra -Werror -pedantic -o \"{exe}\" \"{Path.Combine(folder, "main.c")}\" \"{Path.Combine(folder, "meta.c")}\"");
            Run(gcc, $"-x c++ -std=c++17 -Wall -Wextra -Werror -c -o \"{Path.Combine(folder, "meta-cpp.o")}\" \"{Path.Combine(folder, "meta.c")}\"");
            string output = Run(exe, "");

            string expected = @"[de]
(null) (above: -1)
  - 2200:00 type 5 Betriebsart
  Messwerte (above: 0)
    - 2100:00 type 3 Kesseltemp.
    - 2101:00 type 3 Kesseltemp.
    - 2110:01 type 3 Eingang 1
    Eingänge (above: 1)
      - 2110:00 (object) type 0 Analogeingänge
      - 2120:02 type 3 Eingang 2
  Betrieb (above: 0)
[en]
(null) (above: -1)
  - 2200:00 type 5 Betriebsart
  Measurements (above: 0)
    - 2100:00 type 3 Boiler temp.
    - 2101:00 type 3 Boiler temp.
    - 2110:01 type 3 Eingang 1
    Eingänge (above: 1)
      - 2110:00 (object) type 0 Analogeingänge
      - 2120:02 type 3 Input 2
  Operation (above: 0)
limits: 65535 65535 0 0 NULL (null) (null)
";
            Assert.Equal(expected.Replace("\r\n", "\n"), output.Replace("\r\n", "\n"));
        }

        [Fact]
        public void GeneratedCode_CompilesAndReturnsAllTexts()
        {
            string gcc = FindCompiler();
            if (gcc == null)
                return; // no C compiler on this machine, e.g. Windows without MinGW

            var exporter = new CanOpenNodeMetaExporter { SourceOd = SourceOd() };
            exporter.Export(Path.Combine(folder, "meta.c"), MetaProject());

            File.WriteAllText(Path.Combine(folder, "main.c"), @"
#include <stdio.h>
#include ""meta.h""
static const char *s(const char *t) { return t ? t : ""(null)""; }
static void entry(const char *name, meta_id_t id) {
    int32_t v; uint16_t i;
    printf(""%s label=%s unit=%s tooltip=%s mul=%g dec=%u"", name,
        s(meta_text(id, META_TEXT_LABEL)), s(meta_text(id, META_TEXT_UNIT)), s(meta_text(id, META_TEXT_TOOLTIP)),
        (double)meta_multiplier(id), (unsigned)meta_decimals(id));
    for (i = 0; i < meta_value_count(id); i++) { const char *t = meta_value_at(id, i, &v); printf("" %ld=%s"", (long)v, s(t)); }
    printf(""\n"");
}
int main(void) {
    int l;
    for (l = 0; l < META_LANG_COUNT; l++) {
        meta_set_language((meta_lang_t)l);
        printf(""[%s]\n"", meta_language_code(meta_get_language()));
        entry(""2100"", meta_find(0x2100, 0));
        entry(""2101"", meta_find(0x2101, 0));
        entry(""2110"", meta_find_object(0x2110));
        entry(""2110:01"", meta_find(0x2110, 1));
        entry(""2120"", meta_find_object(0x2120));
        entry(""2120:02"", meta_find(0x2120, 2));
        entry(""2200"", meta_find(0x2200, 0));
        printf(""2200 value 1=%s value 7=%s\n"", s(meta_value_text(meta_find(0x2200, 0), 1)), s(meta_value_text(meta_find(0x2200, 0), 7)));
        printf(""none=%u\n"", (unsigned)meta_find(0x1000, 0));
    }
    printf(""de label 2100 without fallback in en: %s\n"", s(meta_text_lang(META_H2100, META_TEXT_UNIT, META_LANG_EN)));
    return 0;
}
");
            string exe = Path.Combine(folder, RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "meta-test.exe" : "meta-test");
            Run(gcc, $"-std=c99 -Wall -Wextra -Werror -pedantic -o \"{exe}\" \"{Path.Combine(folder, "main.c")}\" \"{Path.Combine(folder, "meta.c")}\"");
            Run(gcc, $"-x c++ -std=c++17 -Wall -Wextra -Werror -c -o \"{Path.Combine(folder, "meta-cpp.o")}\" \"{Path.Combine(folder, "meta.c")}\"");
            string output = Run(exe, "");

            string expected = @"[de]
2100 label=Kesseltemp. unit=°C tooltip=Aktuelle Temperatur im Kessel mul=0.1 dec=1
2101 label=Kesseltemp. unit=°C tooltip=Aktuelle Temperatur im Kessel mul=0.1 dec=1
2110 label=Analogeingänge unit=(null) tooltip=(null) mul=1 dec=0
2110:01 label=Eingang 1 unit=(null) tooltip=(null) mul=0.01 dec=2
2120 label=Analogeingänge unit=(null) tooltip=(null) mul=1 dec=0
2120:02 label=Eingang 2 unit=(null) tooltip=(null) mul=1 dec=0
2200 label=Betriebsart unit=(null) tooltip=(null) mul=1 dec=0 -1=Fehler 0=Aus 1=Ein
2200 value 1=Ein value 7=(null)
none=65535
[en]
2100 label=Boiler temp. unit=°C tooltip=Aktuelle Temperatur im Kessel mul=0.1 dec=1
2101 label=Boiler temp. unit=°C tooltip=Aktuelle Temperatur im Kessel mul=0.1 dec=1
2110 label=Analogeingänge unit=(null) tooltip=(null) mul=1 dec=0
2110:01 label=Eingang 1 unit=(null) tooltip=(null) mul=0.01 dec=2
2120 label=Analogeingänge unit=(null) tooltip=(null) mul=1 dec=0
2120:02 label=Input 2 unit=(null) tooltip=(null) mul=1 dec=0
2200 label=Betriebsart unit=(null) tooltip=(null) mul=1 dec=0 -1=Fehler 0=Aus 1=On
2200 value 1=On value 7=(null)
none=65535
de label 2100 without fallback in en: (null)
";
            Assert.Equal(expected.Replace("\r\n", "\n"), output.Replace("\r\n", "\n"));

            // equal value lists are stored once
            string c = File.ReadAllText(Path.Combine(folder, "meta.c"));
            Assert.Contains("static const uint16_t meta_vl_count[1]", c);
        }

        private static string FindCompiler()
        {
            foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                foreach (string name in new[] { "gcc", "gcc.exe" })
                {
                    try
                    {
                        string path = Path.Combine(dir, name);
                        if (File.Exists(path))
                            return path;
                    }
                    catch (ArgumentException)
                    {
                    }
                }
            }
            return null;
        }

        private static string Run(string file, string args)
        {
            var psi = new ProcessStartInfo(file, args)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                StandardOutputEncoding = Encoding.UTF8
            };
            using (Process p = Process.Start(psi))
            {
                string stdout = p.StandardOutput.ReadToEnd();
                string stderr = p.StandardError.ReadToEnd();
                p.WaitForExit();
                Assert.True(p.ExitCode == 0, $"{Path.GetFileName(file)} failed:\n{stderr}\n{stdout}");
                return stdout;
            }
        }
    }
}
