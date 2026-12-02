using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using libEDSsharp;
using Xunit;

namespace Tests
{
    /// <summary>
    /// Display texts (meta texts) survive XDD, protobuf JSON and the EDSsharp/protobuf mapping, see docs/meta-texts.md
    /// </summary>
    public sealed class MetaTextsTests : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), "meta-texts-" + Guid.NewGuid().ToString("N"));

        public MetaTextsTests()
        {
            Directory.CreateDirectory(folder);
        }

        public void Dispose()
        {
            Directory.Delete(folder, true);
        }

        /// <summary>VAR 0x2100 with texts and multiplier, ARRAY 0x2110 with object and sub entry texts</summary>
        internal static EDSsharp Model()
        {
            var eds = new EDSsharp();
            eds.ods.Clear();
            eds.di.ProductName = "Meta test";

            var temp = new ODentry("Boiler temperature", 0x2100, DataType.INTEGER16, "0", EDSsharp.AccessType.ro, PDOMappingType.optional);
            temp.prop.CO_texts["label:de"] = "Kesseltemp.";
            temp.prop.CO_texts["label:en"] = "Boiler temp.";
            temp.prop.CO_texts["tooltip:de"] = "Aktuelle Temperatur im Kessel";
            temp.prop.CO_texts["unit:de"] = "°C";
            temp.prop.CO_textExport.Add("tooltip");
            temp.prop.CO_multiplier = "0.1";
            eds.ods.Add(0x2100, temp);

            var mode = new ODentry("Operating mode", 0x2200, DataType.UNSIGNED8, "0", EDSsharp.AccessType.rw, PDOMappingType.no);
            mode.prop.CO_texts["label:de"] = "Betriebsart";
            mode.prop.CO_texts["value.0:de"] = "Aus";
            mode.prop.CO_texts["value.1:de"] = "Ein";
            mode.prop.CO_texts["value.1:en"] = "On";
            eds.ods.Add(0x2200, mode);

            var inputs = new ODentry { parameter_name = "Analog inputs", Index = 0x2110, objecttype = ObjectType.ARRAY, datatype = DataType.INTEGER16, accesstype = EDSsharp.AccessType.ro };
            inputs.prop.CO_texts["label:de"] = "Analogeingänge";
            inputs.prop.CO_metaRef = "0x2111";
            inputs.addsubobject(0, new ODentry("Highest sub-index supported", 0x2110, DataType.UNSIGNED8, "0x02", EDSsharp.AccessType.ro, PDOMappingType.no, inputs));
            var in1 = new ODentry("Input 1", 0x2110, DataType.INTEGER16, "0", EDSsharp.AccessType.ro, PDOMappingType.optional, inputs);
            in1.prop.CO_texts["label:de"] = "Eingang 1";
            in1.prop.CO_texts["description:de"] = "Erster Eingang,\nmit Zeilenumbruch & <Sonderzeichen>";
            in1.prop.CO_multiplier = "0.01";
            inputs.addsubobject(1, in1);
            var in2 = new ODentry("Input 2", 0x2110, DataType.INTEGER16, "0", EDSsharp.AccessType.ro, PDOMappingType.optional, inputs);
            in2.prop.CO_metaRef = "0x2110:01";
            inputs.addsubobject(2, in2);
            eds.ods.Add(0x2110, inputs);

            eds.textInfo.Languages.AddRange(new[] { "de", "en" });
            eds.textInfo.FallbackLanguage = "de";
            eds.textInfo.MaxLength["label"] = 16;
            eds.textInfo.MaxLength["tooltip"] = 128;
            eds.textInfo.MetaProject = true;
            eds.textInfo.MetaSource = "device.xdd";
            return eds;
        }

        private static void AssertTexts(EDSsharp eds)
        {
            ODentry temp = eds.ods[0x2100];
            Assert.Equal("Kesseltemp.", temp.prop.CO_texts["label:de"]);
            Assert.Equal("Boiler temp.", temp.prop.CO_texts["label:en"]);
            Assert.Equal("Aktuelle Temperatur im Kessel", temp.prop.CO_texts["tooltip:de"]);
            Assert.Equal("°C", temp.prop.CO_texts["unit:de"]);
            Assert.Equal(new[] { "tooltip" }, temp.prop.CO_textExport);
            Assert.Equal("0.1", temp.prop.CO_multiplier);
            Assert.Equal(4, temp.prop.CO_texts.Count);

            ODentry mode = eds.ods[0x2200];
            Assert.Equal("Aus", mode.prop.CO_texts["value.0:de"]);
            Assert.Equal("On", mode.prop.CO_texts["value.1:en"]);

            ODentry inputs = eds.ods[0x2110];
            Assert.Equal("Analogeingänge", inputs.prop.CO_texts["label:de"]);
            Assert.Equal("0x2111", inputs.prop.CO_metaRef);
            Assert.Equal("Eingang 1", inputs.subobjects[1].prop.CO_texts["label:de"]);
            Assert.Equal("Erster Eingang,\nmit Zeilenumbruch & <Sonderzeichen>", inputs.subobjects[1].prop.CO_texts["description:de"]);
            Assert.Equal("0.01", inputs.subobjects[1].prop.CO_multiplier);
            Assert.Equal("0x2110:01", inputs.subobjects[2].prop.CO_metaRef);
            Assert.Empty(inputs.subobjects[0].prop.CO_texts);

            Assert.Equal(new[] { "de", "en" }, eds.textInfo.Languages);
            Assert.Equal("de", eds.textInfo.FallbackLanguage);
            Assert.Equal(16u, eds.textInfo.MaxLength["label"]);
            Assert.Equal(128u, eds.textInfo.MaxLength["tooltip"]);
            Assert.True(eds.textInfo.MetaProject);
            Assert.Equal("device.xdd", eds.textInfo.MetaSource);
        }

        [Fact]
        public void Xdd_RoundTrip_KeepsTexts()
        {
            string path = Path.Combine(folder, "meta.xdd");
            new CanOpenXDD_1_1().WriteXML(path, Model(), false, false);

            string xml = File.ReadAllText(path);
            Assert.Contains("name=\"CO_text:label:de\" value=\"Kesseltemp.\"", xml);
            Assert.Contains("name=\"CO_multiplier\" value=\"0.1\"", xml);
            Assert.Contains("CO_textLanguages", xml);

            EDSsharp loaded = XddLoader.Load(path);
            AssertTexts(loaded);

            // saving the loaded file again does not duplicate the project settings
            string path2 = Path.Combine(folder, "meta2.xdd");
            new CanOpenXDD_1_1().WriteXML(path2, loaded, false, false);
            string xml2 = File.ReadAllText(path2);
            Assert.Equal(1, CountOf(xml2, "CO_textLanguages"));
            AssertTexts(XddLoader.Load(path2));
        }

        [Fact]
        public void Json_RoundTrip_KeepsTexts()
        {
            string path = Path.Combine(folder, "meta.json");
            new CanOpenXDD_1_1().WriteProtobuf(path, Model(), true);

            string json = File.ReadAllText(path);
            Assert.Contains("\"label:de\": \"Kesseltemp.\"", json);
            Assert.Contains("\"multiplier\": \"0.1\"", json);
            Assert.Contains("\"textInfo\"", json);

            EDSsharp loaded = new CanOpenXDD_1_1().ReadProtobuf(path, true);
            AssertTexts(loaded);
        }

        [Fact]
        public void Mapping_RoundTrip_KeepsTexts()
        {
            var proto = MappingEDS.MapToProtobuffer(Model());
            Assert.Equal("Kesseltemp.", proto.Objects[0x2100.ToString()].Meta.Texts["label:de"]);
            Assert.Equal("0.01", proto.Objects[0x2110.ToString()].SubObjects["1"].Meta.Multiplier);
            Assert.Null(proto.Objects[0x2110.ToString()].SubObjects["0"].Meta);
            Assert.Equal("de", proto.TextInfo.FallbackLanguage);

            EDSsharp back = MappingEDS.MapFromProtobuffer(proto);
            AssertTexts(back);
        }

        /// <summary>
        /// Model() with a menu structure: the main menu with one entry, "Menu 1" with two entries and the
        /// submenu "Menu 1.1", and "Menu 2" without entries
        /// </summary>
        internal static EDSsharp ModelWithMenus()
        {
            EDSsharp eds = Model();
            eds.textInfo.MenuMaxDepth = 3;
            eds.textInfo.Menus.Add(new MetaMenu { Id = "0", ParentId = null, Label = "Mainmenu", Items = { "0x2200" } });
            var menu1 = new MetaMenu { Id = "1", ParentId = "0", Label = "Menu 1", Items = { "0x2100", "0x2110:01" } };
            menu1.Labels["de"] = "Messwerte";
            menu1.Labels["en"] = "Measurements";
            eds.textInfo.Menus.Add(menu1);
            var menu11 = new MetaMenu { Id = "3", ParentId = "1", Label = "Menu 1.1", Items = { "0x2110" } };
            menu11.Labels["de"] = "Eingänge <\"analog\"> & mehr";
            eds.textInfo.Menus.Add(menu11);
            var menu2 = new MetaMenu { Id = "2", ParentId = "0", Label = "Menu 2" };
            menu2.Labels["de"] = "Betrieb";
            eds.textInfo.Menus.Add(menu2);
            return eds;
        }

        private static void AssertMenus(MetaTextInfo info)
        {
            Assert.Equal(3u, info.MenuMaxDepth);
            Assert.Equal(new[] { "0", "1", "3", "2" }, info.Menus.Select(m => m.Id));
            Assert.Equal(new[] { null, "0", "1", "0" }, info.Menus.Select(m => m.ParentId));
            Assert.Equal(new[] { "Mainmenu", "Menu 1", "Menu 1.1", "Menu 2" }, info.Menus.Select(m => m.Label));
            Assert.Equal(new[] { "0x2200" }, info.Menus[0].Items);
            Assert.Equal(new[] { "0x2100", "0x2110:01" }, info.Menus[1].Items);
            Assert.Equal(new[] { "0x2110" }, info.Menus[2].Items);
            Assert.Empty(info.Menus[3].Items);
            Assert.Empty(info.Menus[0].Labels);
            Assert.Equal("Messwerte", info.Menus[1].Labels["de"]);
            Assert.Equal("Measurements", info.Menus[1].Labels["en"]);
            Assert.Equal("Eingänge <\"analog\"> & mehr", info.Menus[2].Labels["de"]);
            Assert.Equal("Betrieb", info.Menus[3].Labels["de"]);
        }

        [Fact]
        public void Xdd_RoundTrip_KeepsMenus()
        {
            string path = Path.Combine(folder, "menu.xui");
            new CanOpenXDD_1_1().WriteXML(path, ModelWithMenus(), false, false);

            string xml = File.ReadAllText(path);
            Assert.Contains(">CO_menuMaxDepth<", xml);
            Assert.Contains(">CO_menu:1<", xml);
            Assert.Contains(">CO_menuLabel:1:de<", xml);

            EDSsharp loaded = XddLoader.Load(path);
            AssertMenus(loaded.textInfo);
            AssertTexts(loaded);

            // saving the loaded file again does not duplicate the menus
            string path2 = Path.Combine(folder, "menu2.xui");
            new CanOpenXDD_1_1().WriteXML(path2, loaded, false, false);
            string xml2 = File.ReadAllText(path2);
            Assert.Equal(1, CountOf(xml2, ">CO_menu:1<"));
            Assert.Equal(1, CountOf(xml2, ">CO_menuMaxDepth<"));
            AssertMenus(XddLoader.Load(path2).textInfo);
        }

        [Fact]
        public void Json_RoundTrip_KeepsMenus()
        {
            string path = Path.Combine(folder, "menu.json");
            new CanOpenXDD_1_1().WriteProtobuf(path, ModelWithMenus(), true);
            Assert.Contains("\"menuStructure\"", File.ReadAllText(path));
            AssertMenus(new CanOpenXDD_1_1().ReadProtobuf(path, true).textInfo);

            var proto = MappingEDS.MapToProtobuffer(ModelWithMenus());
            Assert.Equal("", proto.TextInfo.MenuStructure.Menus[0].ParentId);
            Assert.Equal("Messwerte", proto.TextInfo.MenuStructure.Menus[1].Labels["de"]);
            AssertMenus(MappingEDS.MapFromProtobuffer(proto).textInfo);

            // a project without menus has no menu structure in JSON
            string plain = Path.Combine(folder, "plain.json");
            new CanOpenXDD_1_1().WriteProtobuf(plain, Model(), true);
            Assert.DoesNotContain("menuStructure", File.ReadAllText(plain));
            Assert.Empty(new CanOpenXDD_1_1().ReadProtobuf(plain, true).textInfo.Menus);
        }

        [Fact]
        public void Xdd_ReadsMenusWrittenByWebEditor()
        {
            // characteristics as CANopenEditor_Web writes them (JSON in the content), plus what a damaged file may hold
            string Characteristic(string name, string content)
            {
                return "<q1:characteristic><q1:characteristicName><label lang=\"en\">" + name + "</label></q1:characteristicName>"
                    + "<q1:characteristicContent><label lang=\"en\">" + content + "</label></q1:characteristicContent></q1:characteristic>";
            }
            string menus = Characteristic("CO_menuLabel:4:de", "Ausg&#228;nge") // label before its menu
                + Characteristic("CO_menuMaxDepth", "4")
                + Characteristic("CO_menu:0", "{&quot;parentId&quot;:null,&quot;label&quot;:&quot;Mainmenu&quot;,&quot;items&quot;:[]}")
                + Characteristic("CO_menu:1", "{&quot;parentId&quot;:&quot;0&quot;,&quot;label&quot;:&quot;Menu 1&quot;,&quot;items&quot;:[&quot;0x2110:01&quot;,&quot;0x2100&quot;,7]}")
                + Characteristic("CO_menuLabel:1:de", "Eing&#228;nge")
                + Characteristic("CO_menuLabel:1:pt-BR", "Entradas")
                + Characteristic("CO_menu:4", "{&quot;parentId&quot;:&quot;1&quot;,&quot;label&quot;:&quot;2026-01-31T10:00:00&quot;,&quot;items&quot;:[&quot;0x2200&quot;]}")
                + Characteristic("CO_menu:5", "{&quot;parentId&quot;:17,&quot;items&quot;:&quot;none&quot;}") // no valid parent, label or items
                + Characteristic("CO_menu:1", "{&quot;parentId&quot;:&quot;0&quot;,&quot;label&quot;:&quot;twice&quot;,&quot;items&quot;:[]}")
                + Characteristic("CO_menu:6", "not json")
                + Characteristic("CO_menuLabel:9:de", "ohne Men&#252;");

            string path = Path.Combine(folder, "web.xui");
            new CanOpenXDD_1_1().WriteXML(path, Model(), false, false);
            string xml = File.ReadAllText(path);
            int end = xml.LastIndexOf("</q1:characteristicsList>", StringComparison.Ordinal);
            Assert.True(end > 0);
            File.WriteAllText(path, xml.Substring(0, end) + menus + xml.Substring(end));

            MetaTextInfo info = XddLoader.Load(path).textInfo;
            Assert.Equal(4u, info.MenuMaxDepth);
            Assert.Equal(new[] { "0", "1", "4", "5" }, info.Menus.Select(m => m.Id));
            Assert.Equal(new[] { null, "0", "1", "0" }, info.Menus.Select(m => m.ParentId));
            Assert.Equal(new[] { "Mainmenu", "Menu 1", "2026-01-31T10:00:00", "" }, info.Menus.Select(m => m.Label));
            Assert.Equal(new[] { "0x2110:01", "0x2100" }, info.Menus[1].Items);
            Assert.Equal("Eingänge", info.Menus[1].Labels["de"]);
            Assert.Equal("Entradas", info.Menus[1].Labels["pt-BR"]);
            Assert.Equal("Ausgänge", info.Menus[2].Labels["de"]);
            Assert.Empty(info.Menus[3].Items);
            // the other text settings of the file are still there
            Assert.Equal(new[] { "de", "en" }, info.Languages);
        }

        [Fact]
        public void Clone_CopiesMenus()
        {
            MetaTextInfo info = ModelWithMenus().textInfo;
            MetaTextInfo clone = info.Clone();
            clone.Menus[1].Items.Add("0x2200");
            clone.Menus[1].Labels["de"] = "geändert";
            AssertMenus(info);
            Assert.False(info.IsEmpty);
            Assert.False(new MetaTextInfo { MenuMaxDepth = 2 }.IsEmpty);
        }

        [Fact]
        public void FileWithoutTexts_IsWrittenAsBefore()
        {
            var eds = Model();
            foreach (ODentry od in eds.ods.Values)
            {
                od.prop.CO_texts.Clear();
                od.prop.CO_metaRef = "";
                od.prop.CO_textExport.Clear();
                od.prop.CO_multiplier = "";
                foreach (ODentry sub in od.subobjects.Values)
                {
                    sub.prop.CO_texts.Clear();
                    sub.prop.CO_metaRef = "";
                    sub.prop.CO_multiplier = "";
                }
            }
            eds.textInfo = new MetaTextInfo();

            string xddPath = Path.Combine(folder, "plain.xdd");
            new CanOpenXDD_1_1().WriteXML(xddPath, eds, false, false);
            string xml = File.ReadAllText(xddPath);
            Assert.DoesNotContain("CO_text", xml);
            Assert.DoesNotContain("CO_meta", xml);
            Assert.DoesNotContain("CO_multiplier", xml);

            string jsonPath = Path.Combine(folder, "plain.json");
            new CanOpenXDD_1_1().WriteProtobuf(jsonPath, eds, true);
            string json = File.ReadAllText(jsonPath);
            Assert.DoesNotContain("textInfo", json);
            Assert.DoesNotContain("\"meta\"", json);
        }

        /// <summary>
        /// Model() with access levels: the mode is seen by everyone and changed from level 1; the inputs are for
        /// level 1, except input 1, which everyone sees and level 2 changes
        /// </summary>
        internal static EDSsharp ModelWithAccessLevels()
        {
            EDSsharp eds = Model();
            eds.ods[0x2200].prop.CO_accessWrite = "1";
            eds.ods[0x2110].prop.CO_accessRead = "1";
            eds.ods[0x2110].subobjects[1].prop.CO_accessRead = "0";
            eds.ods[0x2110].subobjects[1].prop.CO_accessWrite = "2";
            return eds;
        }

        private static void AssertAccessLevels(EDSsharp eds)
        {
            Assert.Equal("", eds.ods[0x2200].prop.CO_accessRead);
            Assert.Equal("1", eds.ods[0x2200].prop.CO_accessWrite);
            Assert.Equal("1", eds.ods[0x2110].prop.CO_accessRead);
            Assert.Equal("", eds.ods[0x2110].prop.CO_accessWrite);
            // an explicit 0 on a sub entry is kept: it overrides the level of the object
            Assert.Equal("0", eds.ods[0x2110].subobjects[1].prop.CO_accessRead);
            Assert.Equal("2", eds.ods[0x2110].subobjects[1].prop.CO_accessWrite);
            Assert.Equal("", eds.ods[0x2110].subobjects[2].prop.CO_accessRead);
            Assert.Equal("", eds.ods[0x2100].prop.CO_accessRead);
            Assert.Equal("", eds.ods[0x2100].prop.CO_accessWrite);
        }

        [Fact]
        public void Xdd_RoundTrip_KeepsAccessLevels()
        {
            string path = Path.Combine(folder, "access.xdd");
            new CanOpenXDD_1_1().WriteXML(path, ModelWithAccessLevels(), false, false);

            string xml = File.ReadAllText(path);
            Assert.Equal(1, CountOf(xml, "name=\"CO_accessWrite\" value=\"1\""));
            Assert.Equal(2, CountOf(xml, "CO_accessRead"));
            Assert.Equal(2, CountOf(xml, "CO_accessWrite"));
            // after the multiplier, read before write (the order the web editor writes as well)
            Assert.Matches("CO_multiplier\" value=\"0.01\" />\\s*<[^>]*CO_accessRead\" value=\"0\" />\\s*<[^>]*CO_accessWrite\" value=\"2\"", xml);

            EDSsharp loaded = XddLoader.Load(path);
            AssertAccessLevels(loaded);
            AssertTexts(loaded);
        }

        [Fact]
        public void Json_RoundTrip_KeepsAccessLevels()
        {
            string path = Path.Combine(folder, "access.json");
            new CanOpenXDD_1_1().WriteProtobuf(path, ModelWithAccessLevels(), true);

            string json = File.ReadAllText(path);
            Assert.Contains("\"accessWrite\": \"1\"", json);
            Assert.Contains("\"accessRead\": \"0\"", json);

            AssertAccessLevels(new CanOpenXDD_1_1().ReadProtobuf(path, true));
        }

        [Fact]
        public void Mapping_RoundTrip_KeepsAccessLevels()
        {
            var proto = MappingEDS.MapToProtobuffer(ModelWithAccessLevels());
            Assert.Equal("1", proto.Objects[0x2200.ToString()].Meta.AccessWrite);
            Assert.Equal("2", proto.Objects[0x2110.ToString()].SubObjects["1"].Meta.AccessWrite);
            AssertAccessLevels(MappingEDS.MapFromProtobuffer(proto));

            // a level alone is enough for an entry to have display settings
            var only = new EDSsharp();
            only.ods.Clear();
            var entry = new ODentry("Service value", 0x2300, DataType.UNSIGNED8, "0", EDSsharp.AccessType.rw, PDOMappingType.no);
            entry.prop.CO_accessRead = "2";
            only.ods.Add(0x2300, entry);
            Assert.Equal("2", MappingEDS.MapToProtobuffer(only).Objects[0x2300.ToString()].Meta.AccessRead);
        }

        [Fact]
        public void Clone_CopiesAccessLevels()
        {
            ODentry copy = ModelWithAccessLevels().ods[0x2110].Clone();
            Assert.Equal("1", copy.prop.CO_accessRead);
            Assert.Equal("2", copy.subobjects[1].prop.CO_accessWrite);
        }

        [Theory]
        [InlineData("0", true, 0)]
        [InlineData("2", true, 2)]
        [InlineData(" 1 ", true, 1)]
        [InlineData("3", false, 0)]
        [InlineData("", false, 0)]
        [InlineData(null, false, 0)]
        [InlineData("-1", false, 0)]
        [InlineData("1.0", false, 0)]
        [InlineData("01", false, 0)]
        [InlineData("+1", false, 0)]
        [InlineData("service", false, 0)]
        public void AccessLevel_Parses(string text, bool valid, int level)
        {
            Assert.Equal(valid, MetaTexts.TryParseAccessLevel(text, out byte parsed));
            Assert.Equal(level, parsed);
        }

        [Fact]
        public void Clone_CopiesTexts()
        {
            ODentry original = Model().ods[0x2100];
            ODentry copy = original.Clone();
            copy.prop.CO_texts["label:de"] = "geändert";
            copy.prop.CO_textExport.Clear();
            Assert.Equal("Kesseltemp.", original.prop.CO_texts["label:de"]);
            Assert.Equal(new[] { "tooltip" }, original.prop.CO_textExport);
            Assert.Equal("0.1", copy.prop.CO_multiplier);
        }

        [Theory]
        [InlineData("0x1400", 0x1400, -1)]
        [InlineData("1400", 0x1400, -1)]
        [InlineData("0x1400:01", 0x1400, 1)]
        [InlineData("2110:1f", 0x2110, 0x1f)]
        [InlineData(" 0X2000 : 0x02 ", 0x2000, 2)]
        public void MetaAddress_Parses(string text, int index, int sub)
        {
            Assert.True(MetaAddress.TryParse(text, out MetaAddress address));
            Assert.Equal(index, address.Index);
            Assert.Equal(sub < 0 ? (byte?)null : (byte)sub, address.SubIndex);
        }

        [Theory]
        [InlineData("")]
        [InlineData("0x12345")]
        [InlineData("0x1400:100")]
        [InlineData("label")]
        public void MetaAddress_RejectsInvalid(string text)
        {
            Assert.False(MetaAddress.TryParse(text, out _));
        }

        [Theory]
        [InlineData("value.0", 0)]
        [InlineData("value.-5", -5)]
        [InlineData("value.0x10", 16)]
        public void ValueKind_Parses(string kind, long value)
        {
            Assert.True(MetaTexts.TryParseValueKind(kind, out long parsed));
            Assert.Equal(value, parsed);
        }

        private static int CountOf(string text, string part)
        {
            int count = 0;
            for (int i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal))
                count++;
            return count;
        }
    }
}
