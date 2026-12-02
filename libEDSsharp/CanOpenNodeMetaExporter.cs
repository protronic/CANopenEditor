/*
    This file is part of libEDSsharp.

    libEDSsharp is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    libEDSsharp is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with libEDSsharp.  If not, see <http://www.gnu.org/licenses/>.
*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace libEDSsharp
{
    /// <summary>
    /// Exports the display texts (meta texts) of a project as C source: a compact,
    /// read-only dictionary per language (meta.c / meta.h). See docs/meta-texts.md.
    /// </summary>
    public class CanOpenNodeMetaExporter : IFileExporter
    {
        /// <summary>Text kinds exported for every entry; other kinds only where listed in CO_textExport</summary>
        public static readonly string[] DefaultExportedKinds = { MetaTexts.KindLabel, MetaTexts.KindUnit };

        /// <summary>Text kinds which always get a constant in the generated enum, in this order</summary>
        public static readonly string[] StandardKinds = { MetaTexts.KindLabel, MetaTexts.KindUnit, MetaTexts.KindTooltip };

        /// <summary>Data types that get a constant in the generated header, for the values of menu entries</summary>
        private static readonly DataType[] MenuDataTypes =
        {
            DataType.BOOLEAN, DataType.INTEGER8, DataType.INTEGER16, DataType.INTEGER32,
            DataType.UNSIGNED8, DataType.UNSIGNED16, DataType.UNSIGNED32, DataType.REAL32,
            DataType.VISIBLE_STRING, DataType.OCTET_STRING, DataType.UNICODE_STRING, DataType.DOMAIN,
            DataType.REAL64, DataType.INTEGER64, DataType.UNSIGNED64
        };

        /// <summary>Default maximum lengths in characters, used for warnings only</summary>
        public static readonly IReadOnlyDictionary<string, uint> DefaultMaxLength = new Dictionary<string, uint>
        {
            { MetaTexts.KindLabel, 32 },
            { MetaTexts.KindTooltip, 128 },
            { MetaTexts.KindUnit, 8 },
            { "value", 16 }
        };

        /// <summary>Prefix of the C symbols; null: name of the output file</summary>
        public string Prefix { get; set; }

        /// <summary>Object dictionary whose addresses are mapped to the meta entries; null: the meta project itself,
        /// or the file named in its text settings (MetaSource), if it can be found</summary>
        public EDSsharp SourceOd { get; set; }

        /// <summary>Languages to export; null or empty: all languages of the project</summary>
        public IList<string> Languages { get; set; }

        /// <summary>If set, a text file with all characters used in the exported texts is written to this path</summary>
        public string GlyphFile { get; set; }

        /// <summary>Warnings of the last export (also added to <see cref="Warnings"/>)</summary>
        public List<string> Messages { get; } = new List<string>();

        /// <summary>Statistics of the last export, e.g. for the CLI output</summary>
        public string Summary { get; private set; } = "";

        /// <summary>
        /// Fetches all the different fileexporter types the class supports
        /// </summary>
        /// <returns>List of the different exporters the class supports</returns>
        public ExporterDescriptor[] GetExporters()
        {
            return new ExporterDescriptor[]
            {
                new ExporterDescriptor("CanOpenNode Meta", new string[] { ".h", ".c" }, ExporterDescriptor.ExporterFlags.CanOpenNode, delegate (string filepath, List<EDSsharp> edss)
                {
                    var e = new CanOpenNodeMetaExporter();
                    e.Export(filepath, edss[0]);
                })
            };
        }

        #region model

        private sealed class Entry
        {
            public MetaAddress Address;
            public string Name;
            public bool IsVar;
            public int Id;
            /// <summary>kind -> language -> text</summary>
            public SortedDictionary<string, Dictionary<string, string>> Texts = new SortedDictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            /// <summary>value -> language -> text</summary>
            public SortedDictionary<long, Dictionary<string, string>> Values = new SortedDictionary<long, Dictionary<string, string>>();
            public string Multiplier = "";
            /// <summary>Level a user needs to see the entry / to change its value, with the level of the object applied</summary>
            public byte AccessRead, AccessWrite;
            public bool HasContent { get { return Texts.Count > 0 || Values.Count > 0 || Multiplier != ""; } }
        }

        private sealed class ValueList
        {
            public string Signature;
            public List<long> Values = new List<long>();
            /// <summary>per language the pool offsets, aligned with Values</summary>
            public Dictionary<string, List<long>> Offsets = new Dictionary<string, List<long>>();
            public int Start;
        }

        /// <summary>Entry of a menu: an object dictionary address and the meta entry with its texts</summary>
        private sealed class MenuItem
        {
            public MetaAddress Address;
            public int Id;
            /// <summary>Data type of the value (CiA 301 code), 0 for an ARRAY or RECORD itself</summary>
            public ushort DataType;
        }

        private sealed class Menu
        {
            public MetaMenu Source;
            /// <summary>Number in firmware, breadth-first: the submenus of a menu have consecutive numbers</summary>
            public int Number;
            public Menu Parent;
            public List<Menu> Children = new List<Menu>();
            public List<MenuItem> Items = new List<MenuItem>();
            /// <summary>Name of the C constant, e.g. META_MENU_1_2</summary>
            public string Constant;
            /// <summary>language -> display label</summary>
            public Dictionary<string, string> Labels = new Dictionary<string, string>();
            /// <summary>Lowest access level at which the menu shows an entry or a submenu that shows something</summary>
            public byte Access;
        }

        private sealed class Pool
        {
            public readonly List<byte> Bytes = new List<byte> { 0 };
            private readonly Dictionary<string, int> offsets = new Dictionary<string, int>(StringComparer.Ordinal);
            public readonly List<KeyValuePair<int, string>> Strings = new List<KeyValuePair<int, string>>();

            public int Add(string text)
            {
                if (string.IsNullOrEmpty(text))
                    return 0;
                if (offsets.TryGetValue(text, out int offset))
                    return offset;
                offset = Bytes.Count;
                Bytes.AddRange(Encoding.UTF8.GetBytes(text));
                Bytes.Add(0);
                offsets.Add(text, offset);
                Strings.Add(new KeyValuePair<int, string>(offset, text));
                return offset;
            }
        }

        #endregion

        /// <summary>
        /// Export the display texts of a project into C source files
        /// </summary>
        /// <param name="filepath">path of the output files; ".c" and ".h" are added (an existing extension is replaced)</param>
        /// <param name="meta">project with the texts (meta project or object dictionary with texts)</param>
        public void Export(string filepath, EDSsharp meta)
        {
            Messages.Clear();

            string folder = Path.GetDirectoryName(Path.GetFullPath(filepath));
            string baseName = Path.GetFileName(filepath);
            string ext = Path.GetExtension(baseName).ToLowerInvariant();
            if (ext == ".c" || ext == ".h")
                baseName = Path.GetFileNameWithoutExtension(baseName);

            string prefix = CIdentifier(string.IsNullOrEmpty(Prefix) ? baseName : Prefix);
            string PREFIX = prefix.ToUpperInvariant();

            EDSsharp source = SourceOd ?? FindSource(meta) ?? meta;

            // languages
            List<string> languages = meta.textInfo.Languages.Count > 0
                ? meta.textInfo.Languages.ToList()
                : CollectLanguages(meta);
            // fallback language of the project; if it is not exported, its texts fill the gaps of the exported languages
            string projectFallback = languages.Contains(meta.textInfo.FallbackLanguage) ? meta.textInfo.FallbackLanguage : languages.FirstOrDefault();
            if (Languages != null && Languages.Count > 0)
            {
                foreach (string l in Languages.Where(l => !languages.Contains(l)))
                    Warn($"Language '{l}' is not used in the project");
                languages = languages.Where(l => Languages.Contains(l)).ToList();
            }
            if (languages.Count == 0)
                languages.Add(string.IsNullOrEmpty(meta.textInfo.FallbackLanguage) ? "en" : meta.textInfo.FallbackLanguage);
            string fallback = languages.Contains(meta.textInfo.FallbackLanguage) ? meta.textInfo.FallbackLanguage : languages[0];
            string fillFrom = projectFallback != null && !languages.Contains(projectFallback) ? projectFallback : null;

            // entries
            List<Entry> entries = CollectEntries(meta, languages, fillFrom);
            var byAddress = entries.ToDictionary(e => e.Address);
            entries = entries.Where(e => e.HasContent).ToList();
            for (int i = 0; i < entries.Count; i++)
                entries[i].Id = i;
            if (entries.Count >= 0xFFFF)
                throw new InvalidOperationException("Too many meta entries");

            CheckLengths(meta, entries);

            // text kinds
            var kinds = new List<string>(StandardKinds);
            kinds.AddRange(entries.SelectMany(e => e.Texts.Keys).Distinct().Where(k => !kinds.Contains(k)).OrderBy(k => k, StringComparer.Ordinal));

            // OD address -> meta entry
            var mapping = BuildMapping(source, meta, byAddress);

            // pools and offsets
            var pools = languages.ToDictionary(l => l, l => new Pool());
            // kind -> language -> offset per entry
            var offsets = new Dictionary<string, Dictionary<string, long[]>>();
            foreach (string kind in kinds)
            {
                offsets[kind] = new Dictionary<string, long[]>();
                foreach (string lang in languages)
                {
                    var arr = new long[entries.Count];
                    foreach (Entry e in entries)
                    {
                        if (e.Texts.TryGetValue(kind, out var byLang) && byLang.TryGetValue(lang, out string text))
                            arr[e.Id] = pools[lang].Add(text);
                    }
                    offsets[kind][lang] = arr;
                }
            }

            // value lists, equal lists are stored once
            var lists = new List<ValueList>();
            var listOfEntry = new SortedDictionary<int, int>();
            var listBySignature = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (Entry e in entries.Where(e => e.Values.Count > 0))
            {
                var sig = new StringBuilder();
                foreach (var v in e.Values)
                {
                    sig.Append(v.Key.ToString(CultureInfo.InvariantCulture)).Append('\u0001');
                    foreach (string lang in languages)
                        sig.Append(v.Value.TryGetValue(lang, out string t) ? t : "").Append('\u0002');
                }
                string signature = sig.ToString();
                if (!listBySignature.TryGetValue(signature, out int listIndex))
                {
                    var list = new ValueList { Signature = signature, Start = lists.Sum(l => l.Values.Count) };
                    foreach (string lang in languages)
                        list.Offsets[lang] = new List<long>();
                    foreach (var v in e.Values)
                    {
                        list.Values.Add(v.Key);
                        foreach (string lang in languages)
                            list.Offsets[lang].Add(v.Value.TryGetValue(lang, out string t) ? pools[lang].Add(t) : 0);
                    }
                    listIndex = lists.Count;
                    lists.Add(list);
                    listBySignature.Add(signature, listIndex);
                }
                listOfEntry.Add(e.Id, listIndex);
            }

            // menus: after all other texts, so that a project without menus is exported exactly as before
            List<Menu> menus = CollectMenus(meta, source, PREFIX, languages, fillFrom, mapping, byAddress);
            var menuOffsets = new Dictionary<string, long[]>();
            foreach (string lang in languages)
            {
                var arr = new long[menus.Count];
                foreach (Menu m in menus)
                {
                    if (m.Labels.TryGetValue(lang, out string text))
                        arr[m.Number] = pools[lang].Add(text);
                }
                menuOffsets[lang] = arr;
            }

            // lowest level at which a menu shows something: an entry, or a submenu that shows something.
            // Submenus have higher numbers than the menu above (breadth-first), so they are done first.
            for (int i = menus.Count - 1; i >= 0; i--)
            {
                Menu menu = menus[i];
                var levels = menu.Items.Select(item => entries[item.Id].AccessRead).Concat(menu.Children.Select(child => child.Access)).ToList();
                menu.Access = levels.Count > 0 ? levels.Min() : (byte)0;
            }

            // multipliers
            var multipliers = new List<KeyValuePair<Entry, decimal>>();
            foreach (Entry e in entries.Where(e => e.Multiplier != ""))
            {
                if (decimal.TryParse(e.Multiplier, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal m))
                    multipliers.Add(new KeyValuePair<Entry, decimal>(e, m));
                else
                    Warn($"{e.Address}: invalid multiplier '{e.Multiplier}' ignored");
            }

            int maxPool = pools.Values.Max(p => p.Bytes.Count);
            string offsetType = maxPool <= 0xFFFF ? "uint16_t" : "uint32_t";

            var ctx = new Context
            {
                Prefix = prefix,
                PREFIX = PREFIX,
                BaseName = baseName,
                Languages = languages,
                Fallback = fallback,
                Kinds = kinds,
                Entries = entries,
                Mapping = mapping,
                Pools = pools,
                Offsets = offsets,
                Lists = lists,
                ListOfEntry = listOfEntry,
                Multipliers = multipliers,
                Access = entries.Where(e => e.AccessRead != 0 || e.AccessWrite != 0).ToList(),
                Menus = menus,
                MenuOffsets = menuOffsets,
                OffsetType = offsetType,
                Meta = meta
            };

            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, baseName + ".h"), GenerateHeader(ctx), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(folder, baseName + ".c"), GenerateSource(ctx), new UTF8Encoding(false));

            if (!string.IsNullOrEmpty(GlyphFile))
                File.WriteAllText(GlyphFile, Glyphs(pools.Values), new UTF8Encoding(false));

            int flash = ctx.FlashEstimate;
            Summary = string.Format(CultureInfo.InvariantCulture,
                "{0} meta entries, {1} OD addresses, {2} languages ({3}), {4} value lists, {6}approx. {5} bytes of constant data",
                entries.Count, mapping.Count, languages.Count, string.Join(", ", languages), lists.Count, flash,
                menus.Count > 0 ? menus.Count.ToString(CultureInfo.InvariantCulture) + " menus, " : "");
        }

        #region collecting

        private void Warn(string message)
        {
            Messages.Add(message);
            Warnings.AddWarning("Meta export: " + message, Warnings.warning_class.WARNING_BUILD);
        }

        private EDSsharp FindSource(EDSsharp meta)
        {
            string name = meta.textInfo.MetaSource;
            if (string.IsNullOrEmpty(name))
                return null;
            string own = !string.IsNullOrEmpty(meta.projectFilename) ? meta.projectFilename : meta.xddfilename_1_1;
            string path = Path.IsPathRooted(name) || string.IsNullOrEmpty(own)
                ? name
                : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(own)), name);
            if (!File.Exists(path))
            {
                Warn($"Object dictionary '{name}' of the meta project not found; meta addresses are used as OD addresses");
                return null;
            }
            try
            {
                switch (Path.GetExtension(path).ToLowerInvariant())
                {
                    case ".xdd":
                    case ".xdc":
                    case ".xpd":
                        return XddLoader.Load(path);
                    case ".json":
                        return new CanOpenXDD_1_1().ReadProtobuf(path, true);
                    case ".eds":
                    case ".dcf":
                        var eds = new EDSsharp();
                        eds.Loadfile(path);
                        return eds;
                }
            }
            catch (Exception ex)
            {
                Warn($"Object dictionary '{name}' could not be read ({ex.Message}); meta addresses are used as OD addresses");
            }
            return null;
        }

        private static List<string> CollectLanguages(EDSsharp meta)
        {
            var found = new SortedSet<string>(StringComparer.Ordinal);
            foreach (ODentry od in meta.ods.Values)
            {
                foreach (ODentry e in new[] { od }.Concat(od.subobjects.Values))
                {
                    foreach (string key in e.prop.CO_texts.Keys)
                    {
                        if (MetaTexts.SplitKey(key, out _, out string lang))
                            found.Add(lang);
                    }
                }
            }
            var result = found.ToList();
            string fallback = meta.textInfo.FallbackLanguage;
            if (!string.IsNullOrEmpty(fallback))
            {
                result.Remove(fallback);
                result.Insert(0, fallback);
            }
            return result;
        }

        /// <summary>Meta entries left out because they are not shown on the display (CO_textExport "none")</summary>
        private readonly HashSet<MetaAddress> notExported = new HashSet<MetaAddress>();

        private List<Entry> CollectEntries(EDSsharp meta, List<string> languages, string fillFrom)
        {
            var entries = new List<Entry>();
            notExported.Clear();
            foreach (ODentry od in meta.ods.Values)
            {
                if (od.prop.CO_disabled)
                    continue;
                bool objectOff = MetaTexts.IsExportOff(od.prop);
                if (od.objecttype == ObjectType.VAR || od.subobjects.Count == 0)
                {
                    if (objectOff)
                        notExported.Add(new MetaAddress(od.Index, 0));
                    else
                        entries.Add(MakeEntry(new MetaAddress(od.Index, 0), od.parameter_name, od.prop, languages, fillFrom, true, null));
                }
                else
                {
                    // "none" on the object leaves out the object and all its sub entries
                    if (objectOff)
                        notExported.Add(new MetaAddress(od.Index, null));
                    else
                        entries.Add(MakeEntry(new MetaAddress(od.Index, null), od.parameter_name, od.prop, languages, fillFrom, false, null));
                    foreach (var sub in od.subobjects)
                    {
                        if (objectOff || MetaTexts.IsExportOff(sub.Value.prop))
                            notExported.Add(new MetaAddress(od.Index, (byte)sub.Key));
                        else
                            entries.Add(MakeEntry(new MetaAddress(od.Index, (byte)sub.Key), sub.Value.parameter_name, sub.Value.prop, languages, fillFrom, false, od.prop));
                    }
                }
            }
            entries.Sort((a, b) => a.Address.CompareTo(b.Address));
            return entries;
        }

        /// <summary>
        /// Access level of an entry: its own value, else the one of the ARRAY or RECORD it belongs to, else 0
        /// </summary>
        private byte AccessLevel(MetaAddress address, string own, string ofObject, string what)
        {
            if (!string.IsNullOrWhiteSpace(own))
            {
                if (MetaTexts.TryParseAccessLevel(own, out byte level))
                    return level;
                Warn($"{address}: invalid {what} level '{own}' ignored");
            }
            return MetaTexts.TryParseAccessLevel(ofObject, out byte inherited) ? inherited : (byte)0;
        }

        private Entry MakeEntry(MetaAddress address, string name, CustomProperties prop, List<string> languages, string fillFrom, bool isVar,
            CustomProperties objectProp)
        {
            var entry = new Entry { Address = address, Name = name ?? "", IsVar = isVar };
            var texts = prop.CO_texts.AsEnumerable();
            if (fillFrom != null)
            {
                // texts of a fallback language that is not exported stand in for missing texts
                var filled = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var kvp in prop.CO_texts)
                {
                    if (string.IsNullOrEmpty(kvp.Value) || !MetaTexts.SplitKey(kvp.Key, out string k, out string l) || l != fillFrom)
                        continue;
                    foreach (string target in languages)
                    {
                        string key = MetaTexts.Key(k, target);
                        if (!prop.CO_texts.TryGetValue(key, out string own) || string.IsNullOrEmpty(own))
                            filled[key] = kvp.Value;
                    }
                }
                texts = texts.Concat(filled);
            }
            foreach (var kvp in texts)
            {
                if (string.IsNullOrEmpty(kvp.Value) || !MetaTexts.SplitKey(kvp.Key, out string kind, out string lang) || !languages.Contains(lang))
                    continue;
                if (MetaTexts.TryParseValueKind(kind, out long value))
                {
                    if (value < int.MinValue || value > int.MaxValue)
                    {
                        Warn($"{address}: value {value} does not fit into 32 bit, text ignored");
                        continue;
                    }
                    if (!entry.Values.TryGetValue(value, out var byLang))
                        entry.Values[value] = byLang = new Dictionary<string, string>();
                    byLang[lang] = kvp.Value;
                    continue;
                }
                if (kind.StartsWith(MetaTexts.KindValuePrefix, StringComparison.Ordinal))
                {
                    Warn($"{address}: invalid value text kind '{kind}' ignored");
                    continue;
                }
                if (!DefaultExportedKinds.Contains(kind) && !prop.CO_textExport.Contains(kind))
                    continue;
                if (!entry.Texts.TryGetValue(kind, out var byKind))
                    entry.Texts[kind] = byKind = new Dictionary<string, string>();
                byKind[lang] = kvp.Value;
            }
            string multiplier = (prop.CO_multiplier ?? "").Trim();
            if (multiplier != "" && multiplier != "1")
                entry.Multiplier = multiplier;
            // an entry that cannot be seen cannot be changed either: the write level is at least the read level
            entry.AccessRead = AccessLevel(address, prop.CO_accessRead, objectProp?.CO_accessRead, "read");
            entry.AccessWrite = Math.Max(AccessLevel(address, prop.CO_accessWrite, objectProp?.CO_accessWrite, "write"), entry.AccessRead);
            return entry;
        }

        private void CheckLengths(EDSsharp meta, List<Entry> entries)
        {
            uint Max(string kind)
            {
                if (meta.textInfo.MaxLength.TryGetValue(kind, out uint m))
                    return m;
                return DefaultMaxLength.TryGetValue(kind, out m) ? m : 0;
            }
            foreach (Entry e in entries)
            {
                foreach (var kind in e.Texts)
                {
                    uint max = Max(kind.Key);
                    foreach (var t in kind.Value.Where(t => max > 0 && Characters(t.Value) > max))
                        Warn($"{e.Address} {kind.Key}:{t.Key} has {Characters(t.Value)} characters, more than {max}");
                }
                uint maxValue = Max("value");
                foreach (var v in e.Values)
                {
                    foreach (var t in v.Value.Where(t => maxValue > 0 && Characters(t.Value) > maxValue))
                        Warn($"{e.Address} value.{v.Key}:{t.Key} has {Characters(t.Value)} characters, more than {maxValue}");
                }
            }
        }

        /// <summary>
        /// Builds the menus of the display from the menu structure of the project: the main menu and its submenus
        /// in breadth-first order, each with its labels and the entries that exist in firmware.
        /// </summary>
        /// <returns>the menus by number, empty if the project has no menu structure</returns>
        private List<Menu> CollectMenus(EDSsharp meta, EDSsharp source, string PREFIX, List<string> languages, string fillFrom,
            SortedDictionary<uint, int> mapping, Dictionary<MetaAddress, Entry> byAddress)
        {
            var result = new List<Menu>();
            if (meta.textInfo.Menus.Count == 0)
                return result;

            // tree: the main menu is the root; a menu below an unknown menu or below itself goes below the main menu
            var byId = new Dictionary<string, Menu>(StringComparer.Ordinal);
            foreach (MetaMenu def in meta.textInfo.Menus)
            {
                if (!byId.ContainsKey(def.Id ?? ""))
                    byId.Add(def.Id ?? "", new Menu { Source = def });
            }
            if (!byId.TryGetValue(MetaMenu.MainId, out Menu root))
            {
                root = new Menu { Source = new MetaMenu { Id = MetaMenu.MainId, Label = "Mainmenu" } };
                byId.Add(MetaMenu.MainId, root);
            }
            foreach (MetaMenu def in meta.textInfo.Menus)
            {
                Menu menu = byId[def.Id ?? ""];
                if (menu == root || menu.Source != def)
                    continue;
                Menu ancestor = null;
                byId.TryGetValue(def.ParentId ?? MetaMenu.MainId, out ancestor);
                Menu parent = ancestor;
                // walk up to the main menu; more steps than menus means a cycle
                for (int steps = 0; ancestor != null && ancestor != root && steps <= byId.Count; steps++)
                {
                    Menu next = null;
                    if (ancestor == menu || !byId.TryGetValue(ancestor.Source.ParentId ?? MetaMenu.MainId, out next))
                        next = null;
                    ancestor = next;
                }
                if (ancestor != root)
                {
                    Warn($"Menu '{def.Label}': menu above not found, placed in the main menu");
                    parent = root;
                }
                menu.Parent = parent;
                parent.Children.Add(menu);
            }

            // breadth-first numbers
            var queue = new Queue<Menu>();
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                Menu menu = queue.Dequeue();
                menu.Number = result.Count;
                result.Add(menu);
                foreach (Menu child in menu.Children)
                    queue.Enqueue(child);
            }
            if (result.Count >= 0xFFFF)
                throw new InvalidOperationException("Too many menus");

            // constants: "Menu 1.2" -> MENU_1_2
            var used = new HashSet<string>(StringComparer.Ordinal);
            var levelName = new Regex(@"^Menu\s+(\d+(?:\.\d+)*)$");
            foreach (Menu menu in result)
            {
                string name;
                Match match = levelName.Match(menu.Source.Label ?? "");
                if (menu == root)
                    name = "MAIN";
                else if (match.Success)
                    name = match.Groups[1].Value.Replace('.', '_');
                else if (!string.IsNullOrWhiteSpace(menu.Source.Label))
                    name = CIdentifier(menu.Source.Label.Trim()).ToUpperInvariant().TrimStart('_');
                else
                    name = "ID" + CIdentifier(menu.Source.Id);
                string constant = PREFIX + "_MENU_" + name;
                if (!used.Add(constant))
                {
                    constant += "_" + menu.Number.ToString(CultureInfo.InvariantCulture);
                    used.Add(constant);
                }
                menu.Constant = constant;
            }

            uint maxLabel = meta.textInfo.MaxLength.TryGetValue(MetaTexts.KindLabel, out uint ml) ? ml
                : (DefaultMaxLength.TryGetValue(MetaTexts.KindLabel, out ml) ? ml : 0);
            foreach (Menu menu in result)
            {
                string where = $"Menu '{menu.Source.Label}'";

                // labels in the exported languages; a fallback language that is not exported fills the gaps
                foreach (string lang in languages)
                {
                    if (!menu.Source.Labels.TryGetValue(lang, out string text) || string.IsNullOrEmpty(text))
                    {
                        if (fillFrom == null || !menu.Source.Labels.TryGetValue(fillFrom, out text) || string.IsNullOrEmpty(text))
                            continue;
                    }
                    menu.Labels[lang] = text;
                    if (maxLabel > 0 && Characters(text) > maxLabel)
                        Warn($"{where} label:{lang} has {Characters(text)} characters, more than {maxLabel}");
                }
                if (menu != root && menu.Labels.Count == 0)
                    Warn($"{where} has no label");

                // entries: object dictionary addresses with a meta entry in firmware
                foreach (string text in menu.Source.Items)
                {
                    if (!MetaAddress.TryParse(text, out MetaAddress address))
                    {
                        Warn($"{where}: invalid address '{text}' ignored");
                        continue;
                    }
                    // the object in the meta project, or in the object dictionary for an entry that only
                    // uses the texts of another one (CO_metaRef) and has no entry of its own in the meta project
                    bool inMeta = meta.ods.TryGetValue(address.Index, out ODentry od);
                    if (!inMeta)
                        source.ods.TryGetValue(address.Index, out od);
                    bool isVar = od != null && (od.objecttype == ObjectType.VAR || od.subobjects.Count == 0);
                    // an address without sub-index of a VAR means the VAR
                    if (!address.SubIndex.HasValue && isVar)
                        address = new MetaAddress(address.Index, 0);
                    if (inMeta && address.SubIndex.HasValue && !(isVar ? address.SubIndex.Value == 0 : od.subobjects.ContainsKey(address.SubIndex.Value)))
                        inMeta = false;

                    uint key = ((uint)address.Index << 16) | (address.SubIndex.HasValue ? address.SubIndex.Value : 0x100u);
                    if (mapping.TryGetValue(key, out int id))
                    {
                        menu.Items.Add(new MenuItem { Address = address, Id = id, DataType = DataTypeOf(source, address) });
                        continue;
                    }
                    string reason;
                    if (!inMeta)
                        reason = "is not in the meta project";
                    else if (notExported.Contains(address))
                        reason = "is not exported (CO_textExport none)";
                    else if (!source.ods.TryGetValue(address.Index, out ODentry sourceOd) || sourceOd.prop.CO_disabled)
                        reason = "is not in the object dictionary";
                    else if (byAddress.TryGetValue(address, out Entry entry) && !entry.HasContent)
                        reason = "has no texts";
                    else
                        reason = "has no meta entry";
                    Warn($"{where}: {address} {reason}, left out");
                }
            }
            return result;
        }

        /// <summary>
        /// Data type (CiA 301 code) of the value at an address of the object dictionary: firmware cannot ask
        /// CANopenNode for it, but needs it to read and show the value of a menu entry
        /// </summary>
        /// <returns>the code, 0 for an ARRAY or RECORD itself or an unknown type</returns>
        private static ushort DataTypeOf(EDSsharp od, MetaAddress address)
        {
            if (!address.SubIndex.HasValue || !od.ods.TryGetValue(address.Index, out ODentry entry))
                return 0;
            DataType type = entry.datatype;
            if (entry.objecttype != ObjectType.VAR && entry.subobjects.TryGetValue(address.SubIndex.Value, out ODentry sub)
                && sub.datatype != DataType.UNKNOWN)
                type = sub.datatype; // an ARRAY may give the type at the object only
            return type == DataType.UNKNOWN ? (ushort)0 : (ushort)type;
        }

        private static int Characters(string text)
        {
            int count = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (!char.IsLowSurrogate(text[i]))
                    count++;
            }
            return count;
        }

        /// <summary>
        /// Maps the addresses of the object dictionary to meta entries, following CO_metaRef
        /// </summary>
        private SortedDictionary<uint, int> BuildMapping(EDSsharp source, EDSsharp meta, Dictionary<MetaAddress, Entry> byAddress)
        {
            var mapping = new SortedDictionary<uint, int>();

            Entry Lookup(MetaAddress target, MetaAddress from)
            {
                // a reference to a VAR without sub-index means the VAR
                if (!target.SubIndex.HasValue && meta.ods.TryGetValue(target.Index, out ODentry t)
                    && (t.objecttype == ObjectType.VAR || t.subobjects.Count == 0))
                    target = new MetaAddress(target.Index, 0);
                if (byAddress.TryGetValue(target, out Entry entry))
                    return entry;
                if (!target.Equals(from))
                    Warn(notExported.Contains(target)
                        ? $"{from}: meta address {target} is not exported (CO_textExport none)"
                        : $"{from}: meta address {target} does not exist");
                return null;
            }

            void Add(MetaAddress from, Entry entry)
            {
                if (entry == null || !entry.HasContent)
                    return;
                uint key = ((uint)from.Index << 16) | (from.SubIndex.HasValue ? from.SubIndex.Value : 0x100u);
                mapping[key] = entry.Id;
            }

            bool Ref(string text, MetaAddress from, out MetaAddress target)
            {
                target = default;
                if (string.IsNullOrWhiteSpace(text))
                    return false;
                if (MetaAddress.TryParse(text, out target))
                    return true;
                Warn($"{from}: invalid meta address '{text}' ignored");
                return false;
            }

            foreach (ODentry od in source.ods.Values)
            {
                if (od.prop.CO_disabled)
                    continue;
                bool hasObjRef = Ref(od.prop.CO_metaRef, new MetaAddress(od.Index, null), out MetaAddress objRef);

                if (od.objecttype == ObjectType.VAR || od.subobjects.Count == 0)
                {
                    var own = new MetaAddress(od.Index, 0);
                    var target = hasObjRef ? objRef : own;
                    Add(own, Lookup(target, own));
                    continue;
                }

                var ownObj = new MetaAddress(od.Index, null);
                Add(ownObj, Lookup(hasObjRef ? objRef : ownObj, ownObj));

                foreach (var sub in od.subobjects)
                {
                    var own = new MetaAddress(od.Index, (byte)sub.Key);
                    MetaAddress target;
                    if (Ref(sub.Value.prop.CO_metaRef, own, out MetaAddress subRef))
                        target = subRef.SubIndex.HasValue ? subRef : new MetaAddress(subRef.Index, own.SubIndex);
                    else if (hasObjRef)
                        target = new MetaAddress(objRef.Index, own.SubIndex);
                    else
                        target = own;
                    Add(own, Lookup(target, own));
                }
            }
            return mapping;
        }

        #endregion

        #region generating

        private sealed class Context
        {
            public string Prefix, PREFIX, BaseName, Fallback, OffsetType;
            public List<string> Languages, Kinds;
            public List<Entry> Entries;
            public SortedDictionary<uint, int> Mapping;
            public Dictionary<string, Pool> Pools;
            public Dictionary<string, Dictionary<string, long[]>> Offsets;
            public List<ValueList> Lists;
            public SortedDictionary<int, int> ListOfEntry;
            public List<KeyValuePair<Entry, decimal>> Multipliers;
            /// <summary>Entries that need more than level 0 to be seen or changed, sorted by number</summary>
            public List<Entry> Access;
            public List<Menu> Menus;
            /// <summary>language -> pool offset of the label per menu number</summary>
            public Dictionary<string, long[]> MenuOffsets;
            public EDSsharp Meta;
            public int FlashEstimate;

            public string Lang(string lang) { return PREFIX + "_LANG_" + CIdentifier(lang).ToUpperInvariant(); }
            public string Kind(string kind) { return PREFIX + "_TEXT_" + CIdentifier(kind).ToUpperInvariant(); }
            public string EntryName(Entry e)
            {
                return e.Address.SubIndex.HasValue && !e.IsVar
                    ? string.Format("{0}_H{1:X4}_{2:X2}", PREFIX, e.Address.Index, e.Address.SubIndex.Value)
                    : string.Format("{0}_H{1:X4}", PREFIX, e.Address.Index);
            }
        }

        private static string GenerateHeader(Context c)
        {
            var sb = new StringBuilder();
            string p = c.Prefix, P = c.PREFIX;
            string guard = P + "_H";

            sb.AppendLine("/*******************************************************************************");
            sb.AppendLine($"    Display texts (meta texts) - {c.BaseName}.h");
            sb.AppendLine();
            sb.AppendLine("    This file was automatically generated by EDSSharp (libedssharp), exporter");
            sb.AppendLine("    \"CanOpenNode Meta\". Do not edit, edit the meta project instead.");
            sb.AppendLine("    Format and usage: docs/meta-texts.md");
            sb.AppendLine();
            sb.AppendLine($"    Project:    {Comment(c.Meta.di.ProductName)}");
            sb.AppendLine($"    Languages:  {string.Join(", ", c.Languages)} (fallback: {c.Fallback})");
            sb.AppendLine($"    Entries:    {c.Entries.Count}");
            if (c.Menus.Count > 0)
                sb.AppendLine($"    Menus:      {c.Menus.Count}");
            sb.AppendLine("*******************************************************************************/");
            sb.AppendLine();
            sb.AppendLine($"#ifndef {guard}");
            sb.AppendLine($"#define {guard}");
            sb.AppendLine();
            sb.AppendLine("#include <stdint.h>");
            sb.AppendLine();
            sb.AppendLine("#ifdef __cplusplus");
            sb.AppendLine("extern \"C\" {");
            sb.AppendLine("#endif");
            sb.AppendLine();
            sb.AppendLine("/** Languages */");
            sb.AppendLine("typedef enum {");
            for (int i = 0; i < c.Languages.Count; i++)
                sb.AppendLine($"    {c.Lang(c.Languages[i])} = {i}, /**< \"{c.Languages[i]}\" */");
            sb.AppendLine($"    {P}_LANG_COUNT = {c.Languages.Count}");
            sb.AppendLine($"}} {p}_lang_t;");
            sb.AppendLine();
            sb.AppendLine("/** Language used where a text is missing in the selected language */");
            sb.AppendLine($"#define {P}_LANG_FALLBACK {c.Lang(c.Fallback)}");
            sb.AppendLine();
            sb.AppendLine("/** Text kinds */");
            sb.AppendLine("typedef enum {");
            for (int i = 0; i < c.Kinds.Count; i++)
                sb.AppendLine($"    {c.Kind(c.Kinds[i])} = {i}, /**< \"{c.Kinds[i]}\" */");
            sb.AppendLine($"    {P}_TEXT_COUNT = {c.Kinds.Count}");
            sb.AppendLine($"}} {p}_text_t;");
            sb.AppendLine();
            sb.AppendLine("/** Number of a meta entry */");
            sb.AppendLine($"typedef uint16_t {p}_id_t;");
            sb.AppendLine();
            sb.AppendLine("/** No meta entry */");
            sb.AppendLine($"#define {P}_ID_NONE 0xFFFFu");
            sb.AppendLine();
            sb.AppendLine("/** Number of meta entries */");
            sb.AppendLine($"#define {P}_ENTRY_COUNT {c.Entries.Count}u");
            sb.AppendLine();
            sb.AppendLine("/** Meta entries: H<index> for a VAR or the object itself, H<index>_<sub> for a sub entry */");
            foreach (Entry e in c.Entries)
                sb.AppendLine($"#define {c.EntryName(e)} {e.Id}u /* {Comment(e.Name)} */");
            sb.AppendLine();
            sb.AppendLine("/**");
            sb.AppendLine(" * Meta entry of an object dictionary entry (VAR or sub entry), following the");
            sb.AppendLine(" * meta addresses (CO_metaRef) of the object dictionary.");
            sb.AppendLine(" *");
            sb.AppendLine(" * @param index Object index.");
            sb.AppendLine(" * @param subIndex Sub-index, 0 for a VAR.");
            sb.AppendLine($" * @return Meta entry, or {P}_ID_NONE.");
            sb.AppendLine(" */");
            sb.AppendLine($"{p}_id_t {p}_find(uint16_t index, uint8_t subIndex);");
            sb.AppendLine();
            sb.AppendLine("/**");
            sb.AppendLine(" * Meta entry of an ARRAY or RECORD object itself (not of one of its sub entries).");
            sb.AppendLine(" *");
            sb.AppendLine(" * @param index Object index.");
            sb.AppendLine($" * @return Meta entry, or {P}_ID_NONE.");
            sb.AppendLine(" */");
            sb.AppendLine($"{p}_id_t {p}_find_object(uint16_t index);");
            sb.AppendLine();
            sb.AppendLine("/**");
            sb.AppendLine(" * Text of a meta entry in the selected language, or in the fallback language,");
            sb.AppendLine(" * if it is missing there. The text is constant and stays valid (UTF-8).");
            sb.AppendLine(" *");
            sb.AppendLine(" * @param id Meta entry.");
            sb.AppendLine(" * @param text Text kind.");
            sb.AppendLine(" * @return Text, or NULL, if there is none.");
            sb.AppendLine(" */");
            sb.AppendLine($"const char *{p}_text({p}_id_t id, {p}_text_t text);");
            sb.AppendLine();
            sb.AppendLine("/**");
            sb.AppendLine(" * Text of a meta entry in the given language, without fallback.");
            sb.AppendLine(" *");
            sb.AppendLine(" * @return Text, or NULL, if there is none.");
            sb.AppendLine(" */");
            sb.AppendLine($"const char *{p}_text_lang({p}_id_t id, {p}_text_t text, {p}_lang_t lang);");
            sb.AppendLine();
            sb.AppendLine("/**");
            sb.AppendLine(" * Text of a value (e.g. 0 = \"Off\") in the selected language, or in the");
            sb.AppendLine(" * fallback language, if it is missing there.");
            sb.AppendLine(" *");
            sb.AppendLine(" * @return Text, or NULL, if there is none.");
            sb.AppendLine(" */");
            sb.AppendLine($"const char *{p}_value_text({p}_id_t id, int32_t value);");
            sb.AppendLine();
            sb.AppendLine("/** Number of values with a text, e.g. for the options of a drop-down list */");
            sb.AppendLine($"uint16_t {p}_value_count({p}_id_t id);");
            sb.AppendLine();
            sb.AppendLine("/**");
            sb.AppendLine(" * Value with a text by position, sorted by value.");
            sb.AppendLine(" *");
            sb.AppendLine(" * @param id Meta entry.");
            sb.AppendLine($" * @param n Position, 0 .. {p}_value_count() - 1.");
            sb.AppendLine(" * @param [out] value The value, may be NULL.");
            sb.AppendLine(" * @return Text of the value (with fallback), or NULL, if n is out of range.");
            sb.AppendLine(" */");
            sb.AppendLine($"const char *{p}_value_at({p}_id_t id, uint16_t n, int32_t *value);");
            sb.AppendLine();
            sb.AppendLine("/** Multiplier from the raw value to the displayed value, 1.0f if none is set */");
            sb.AppendLine($"float {p}_multiplier({p}_id_t id);");
            sb.AppendLine();
            sb.AppendLine("/** Decimal places of the displayed value, taken from the multiplier (\"0.1\": 1), 0 if none is set */");
            sb.AppendLine($"uint8_t {p}_decimals({p}_id_t id);");
            sb.AppendLine();
            sb.AppendLine($"/** Number of access levels: 0 (everyone) to {P}_ACCESS_LEVELS - 1 */");
            sb.AppendLine($"#define {P}_ACCESS_LEVELS {MetaTexts.AccessLevelCount}u");
            sb.AppendLine();
            sb.AppendLine("/**");
            sb.AppendLine(" * Level a user needs to see the entry on the display.");
            sb.AppendLine(" *");
            sb.AppendLine($" * @return 0 (everyone) to {P}_ACCESS_LEVELS - 1; the highest level for {P}_ID_NONE and unknown numbers.");
            sb.AppendLine(" */");
            sb.AppendLine($"uint8_t {p}_access_read({p}_id_t id);");
            sb.AppendLine();
            sb.AppendLine("/**");
            sb.AppendLine($" * Level a user needs to change the value on the display; never lower than {p}_access_read().");
            sb.AppendLine(" * Whether the value can be written at all is decided by the object dictionary, not here.");
            sb.AppendLine(" */");
            sb.AppendLine($"uint8_t {p}_access_write({p}_id_t id);");
            sb.AppendLine();
            sb.AppendLine("/** Selects the language of the texts */");
            sb.AppendLine($"void {p}_set_language({p}_lang_t lang);");
            sb.AppendLine();
            sb.AppendLine("/** Selected language */");
            sb.AppendLine($"{p}_lang_t {p}_get_language(void);");
            sb.AppendLine();
            sb.AppendLine("/** Code of a language, e.g. \"de\", or NULL */");
            sb.AppendLine($"const char *{p}_language_code({p}_lang_t lang);");
            sb.AppendLine();
            if (c.Menus.Count > 0)
            {
                sb.AppendLine("/** Number of a menu of the display */");
                sb.AppendLine($"typedef uint16_t {p}_menu_t;");
                sb.AppendLine();
                sb.AppendLine("/** No menu */");
                sb.AppendLine($"#define {P}_MENU_NONE 0xFFFFu");
                sb.AppendLine();
                sb.AppendLine("/** Number of menus */");
                sb.AppendLine($"#define {P}_MENU_COUNT {c.Menus.Count}u");
                sb.AppendLine();
                sb.AppendLine("/** Menus: the main menu and its submenus, named after their level (\"Menu 1.2\": MENU_1_2) */");
                foreach (Menu m in c.Menus)
                {
                    string label = m.Labels.TryGetValue(c.Fallback, out string text) ? text : m.Labels.Values.FirstOrDefault();
                    sb.AppendLine($"#define {m.Constant} {m.Number}u /* {Comment(m.Source.Label + (string.IsNullOrEmpty(label) ? "" : ": " + label))} */");
                }
                sb.AppendLine();
                sb.AppendLine("/** Data types of the values of menu entries (codes of CiA 301) */");
                foreach (DataType type in MenuDataTypes)
                    sb.AppendLine($"#define {P}_TYPE_{type} 0x{(int)type:X4}u");
                sb.AppendLine();
                sb.AppendLine("/** Entry of a menu: an entry of the object dictionary and the meta entry with its texts */");
                sb.AppendLine("typedef struct {");
                sb.AppendLine("    uint16_t index;    /**< Object index */");
                sb.AppendLine("    uint8_t subIndex;  /**< Sub-index; 0 for a VAR and for an ARRAY or RECORD itself */");
                sb.AppendLine("    uint8_t isObject;  /**< 1: the ARRAY or RECORD itself, 0: a VAR or a sub entry */");
                sb.AppendLine($"    {p}_id_t id;      /**< Meta entry, as {p}_find() or {p}_find_object() return it */");
                sb.AppendLine($"    uint16_t dataType; /**< Data type of the value, e.g. {P}_TYPE_INTEGER16; 0 for an ARRAY or RECORD itself */");
                sb.AppendLine($"}} {p}_menu_item_t;");
                sb.AppendLine();
                sb.AppendLine($"/** Menu above a menu, or {P}_MENU_NONE for the main menu */");
                sb.AppendLine($"{p}_menu_t {p}_menu_parent({p}_menu_t menu);");
                sb.AppendLine();
                sb.AppendLine("/** Number of submenus of a menu */");
                sb.AppendLine($"uint16_t {p}_menu_child_count({p}_menu_t menu);");
                sb.AppendLine();
                sb.AppendLine("/**");
                sb.AppendLine(" * Submenu of a menu by position, in display order.");
                sb.AppendLine(" *");
                sb.AppendLine($" * @param menu Menu, e.g. {P}_MENU_MAIN.");
                sb.AppendLine($" * @param n Position, 0 .. {p}_menu_child_count() - 1.");
                sb.AppendLine($" * @return The submenu, or {P}_MENU_NONE, if n is out of range.");
                sb.AppendLine(" */");
                sb.AppendLine($"{p}_menu_t {p}_menu_child({p}_menu_t menu, uint16_t n);");
                sb.AppendLine();
                sb.AppendLine("/** Number of entries of a menu (without its submenus) */");
                sb.AppendLine($"uint16_t {p}_menu_item_count({p}_menu_t menu);");
                sb.AppendLine();
                sb.AppendLine("/**");
                sb.AppendLine(" * Entry of a menu by position, in display order.");
                sb.AppendLine(" *");
                sb.AppendLine(" * @param menu Menu.");
                sb.AppendLine($" * @param n Position, 0 .. {p}_menu_item_count() - 1.");
                sb.AppendLine(" * @return The entry (constant, stays valid), or NULL, if n is out of range.");
                sb.AppendLine(" */");
                sb.AppendLine($"const {p}_menu_item_t *{p}_menu_item({p}_menu_t menu, uint16_t n);");
                sb.AppendLine();
                sb.AppendLine("/**");
                sb.AppendLine(" * Label of a menu in the selected language, or in the fallback language,");
                sb.AppendLine(" * if it is missing there. The text is constant and stays valid (UTF-8).");
                sb.AppendLine(" *");
                sb.AppendLine(" * @return Label, or NULL, if there is none.");
                sb.AppendLine(" */");
                sb.AppendLine($"const char *{p}_menu_label({p}_menu_t menu);");
                sb.AppendLine();
                sb.AppendLine("/**");
                sb.AppendLine(" * Label of a menu in the given language, without fallback.");
                sb.AppendLine(" *");
                sb.AppendLine(" * @return Label, or NULL, if there is none.");
                sb.AppendLine(" */");
                sb.AppendLine($"const char *{p}_menu_label_lang({p}_menu_t menu, {p}_lang_t lang);");
                sb.AppendLine();
                sb.AppendLine("/**");
                sb.AppendLine(" * Lowest access level at which a menu shows something: an entry the user may see, or a submenu that");
                sb.AppendLine(" * shows something. 0 for a menu without entries and submenus; the highest level for an unknown menu.");
                sb.AppendLine(" */");
                sb.AppendLine($"uint8_t {p}_menu_access({p}_menu_t menu);");
                sb.AppendLine();
            }
            sb.AppendLine("#ifdef __cplusplus");
            sb.AppendLine("}");
            sb.AppendLine("#endif");
            sb.AppendLine();
            sb.AppendLine($"#endif /* {guard} */");
            return sb.ToString();
        }

        private static string GenerateSource(Context c)
        {
            var sb = new StringBuilder();
            string p = c.Prefix, P = c.PREFIX, off = p + "_offset_t";
            int offSize = c.OffsetType == "uint16_t" ? 2 : 4;
            int flash = 0;

            sb.AppendLine("/*******************************************************************************");
            sb.AppendLine($"    Display texts (meta texts) - {c.BaseName}.c");
            sb.AppendLine();
            sb.AppendLine("    This file was automatically generated by EDSSharp (libedssharp), exporter");
            sb.AppendLine("    \"CanOpenNode Meta\". Do not edit, edit the meta project instead.");
            sb.AppendLine("    Format and usage: docs/meta-texts.md");
            sb.AppendLine("*******************************************************************************/");
            sb.AppendLine();
            sb.AppendLine($"#include <stddef.h>");
            sb.AppendLine($"#include \"{c.BaseName}.h\"");
            sb.AppendLine();
            sb.AppendLine($"/* Offset of a text in the string pool of its language, 0: no text */");
            sb.AppendLine($"typedef {c.OffsetType} {off};");
            sb.AppendLine();

            // string pools
            foreach (string lang in c.Languages)
            {
                Pool pool = c.Pools[lang];
                sb.AppendLine($"/* String pool \"{lang}\", {pool.Bytes.Count} bytes */");
                sb.AppendLine($"static const char {p}_pool_{CIdentifier(lang)}[] =");
                sb.AppendLine("    \"\\0\"");
                foreach (var s in pool.Strings)
                    sb.AppendLine($"    {CString(s.Value + "\0")} /* {s.Key}: {Comment(s.Value)} */");
                sb.AppendLine("    ;");
                sb.AppendLine();
                flash += pool.Bytes.Count;
            }
            sb.AppendLine($"static const char *const {p}_pool[{P}_LANG_COUNT] = {{ {string.Join(", ", c.Languages.Select(l => $"{p}_pool_{CIdentifier(l)}"))} }};");
            sb.AppendLine();
            sb.AppendLine($"static const char *const {p}_lang_code[{P}_LANG_COUNT] = {{ {string.Join(", ", c.Languages.Select(l => CString(l)))} }};");
            sb.AppendLine();

            // text tables
            sb.AppendLine("/* Text tables: dense (indexed by meta entry) or sparse (sorted meta entries) */");
            sb.AppendLine("typedef struct {");
            sb.AppendLine($"    const {p}_id_t *ids; /* NULL: dense table */");
            sb.AppendLine("    uint16_t count; /* number of ids of a sparse table */");
            sb.AppendLine($"    const {off} *offset[{P}_LANG_COUNT];");
            sb.AppendLine($"}} {p}_table_t;");
            sb.AppendLine();
            var tableInits = new List<string>();
            int n = c.Entries.Count;
            int L = c.Languages.Count;
            foreach (string kind in c.Kinds)
            {
                string k = CIdentifier(kind);
                var used = c.Entries.Where(e => c.Languages.Any(l => c.Offsets[kind][l][e.Id] != 0)).ToList();
                bool sparse = used.Count * 2 + used.Count * offSize * L < n * offSize * L;
                if (used.Count == 0)
                {
                    tableInits.Add($"    {{ NULL, 0, {{ {string.Join(", ", c.Languages.Select(l => "NULL"))} }} }}, /* {kind}: no texts */");
                    continue;
                }
                // a language without any text of this kind needs no table (the fallback applies)
                string Table(string lang) { return used.Any(e => c.Offsets[kind][lang][e.Id] != 0) ? $"{p}_{CIdentifier(lang)}_{k}" : "NULL"; }
                if (sparse)
                {
                    sb.AppendLine($"static const {p}_id_t {p}_{k}_id[{used.Count}] = {{ {string.Join(", ", used.Select(e => e.Id))} }};");
                    flash += used.Count * 2;
                    foreach (string lang in c.Languages.Where(l => Table(l) != "NULL"))
                    {
                        sb.AppendLine($"static const {off} {p}_{CIdentifier(lang)}_{k}[{used.Count}] = {{ {string.Join(", ", used.Select(e => c.Offsets[kind][lang][e.Id]))} }};");
                        flash += used.Count * offSize;
                    }
                    tableInits.Add($"    {{ {p}_{k}_id, {used.Count}, {{ {string.Join(", ", c.Languages.Select(Table))} }} }}, /* {kind} */");
                }
                else
                {
                    foreach (string lang in c.Languages.Where(l => Table(l) != "NULL"))
                    {
                        sb.AppendLine($"static const {off} {p}_{CIdentifier(lang)}_{k}[{P}_ENTRY_COUNT] = {{ {string.Join(", ", c.Entries.Select(e => c.Offsets[kind][lang][e.Id]))} }};");
                        flash += n * offSize;
                    }
                    tableInits.Add($"    {{ NULL, 0, {{ {string.Join(", ", c.Languages.Select(Table))} }} }}, /* {kind} */");
                }
            }
            sb.AppendLine();
            sb.AppendLine($"static const {p}_table_t {p}_table[{P}_TEXT_COUNT] = {{");
            foreach (string init in tableInits)
                sb.AppendLine(init);
            sb.AppendLine("};");
            sb.AppendLine();

            // OD mapping
            sb.AppendLine("/* Object dictionary address -> meta entry; key: index << 16 | sub-index (0x100: the object itself) */");
            sb.AppendLine($"#define {P}_OD_COUNT {c.Mapping.Count}u");
            if (c.Mapping.Count > 0)
            {
                sb.AppendLine($"static const uint32_t {p}_od_key[{P}_OD_COUNT] = {{");
                foreach (var chunk in Chunks(c.Mapping.Keys.Select(key => $"0x{key:X8}u"), 6))
                    sb.AppendLine("    " + string.Join(", ", chunk) + ",");
                sb.AppendLine("};");
                sb.AppendLine($"static const {p}_id_t {p}_od_id[{P}_OD_COUNT] = {{");
                foreach (var chunk in Chunks(c.Mapping.Values.Select(v => v.ToString(CultureInfo.InvariantCulture)), 16))
                    sb.AppendLine("    " + string.Join(", ", chunk) + ",");
                sb.AppendLine("};");
                flash += c.Mapping.Count * 6;
            }
            sb.AppendLine();

            // value lists
            int values = c.Lists.Sum(l => l.Values.Count);
            sb.AppendLine("/* Value texts: equal lists are stored once */");
            sb.AppendLine($"#define {P}_VL_ENTRY_COUNT {c.ListOfEntry.Count}u");
            if (c.ListOfEntry.Count > 0)
            {
                sb.AppendLine($"static const int32_t {p}_vl_value[{values}] = {{ {string.Join(", ", c.Lists.SelectMany(l => l.Values).Select(v => CInt32(v)))} }};");
                foreach (string lang in c.Languages)
                    sb.AppendLine($"static const {off} {p}_vl_{CIdentifier(lang)}[{values}] = {{ {string.Join(", ", c.Lists.SelectMany(l => l.Offsets[lang]))} }};");
                sb.AppendLine($"static const {off} *const {p}_vl_text[{P}_LANG_COUNT] = {{ {string.Join(", ", c.Languages.Select(l => $"{p}_vl_{CIdentifier(l)}"))} }};");
                sb.AppendLine($"static const uint16_t {p}_vl_start[{c.Lists.Count}] = {{ {string.Join(", ", c.Lists.Select(l => l.Start))} }};");
                sb.AppendLine($"static const uint16_t {p}_vl_count[{c.Lists.Count}] = {{ {string.Join(", ", c.Lists.Select(l => l.Values.Count))} }};");
                sb.AppendLine($"static const {p}_id_t {p}_vl_id[{P}_VL_ENTRY_COUNT] = {{ {string.Join(", ", c.ListOfEntry.Keys)} }};");
                sb.AppendLine($"static const uint16_t {p}_vl_list[{P}_VL_ENTRY_COUNT] = {{ {string.Join(", ", c.ListOfEntry.Values)} }};");
                flash += values * (4 + offSize * L) + c.Lists.Count * 4 + c.ListOfEntry.Count * 4;
            }
            sb.AppendLine();

            // multipliers
            sb.AppendLine("/* Multipliers and decimal places of the displayed value */");
            sb.AppendLine($"#define {P}_MUL_COUNT {c.Multipliers.Count}u");
            if (c.Multipliers.Count > 0)
            {
                sb.AppendLine($"static const {p}_id_t {p}_mul_id[{P}_MUL_COUNT] = {{ {string.Join(", ", c.Multipliers.Select(m => m.Key.Id))} }};");
                sb.AppendLine($"static const float {p}_mul_value[{P}_MUL_COUNT] = {{ {string.Join(", ", c.Multipliers.Select(m => CFloat(m.Value)))} }};");
                sb.AppendLine($"static const uint8_t {p}_mul_decimals[{P}_MUL_COUNT] = {{ {string.Join(", ", c.Multipliers.Select(m => Decimals(m.Value)))} }};");
                flash += c.Multipliers.Count * 7;
            }
            sb.AppendLine();

            // access levels
            sb.AppendLine("/* Access levels of the entries that need more than level 0: (write << 4) | read */");
            sb.AppendLine($"#define {P}_ACC_COUNT {c.Access.Count}u");
            if (c.Access.Count > 0)
            {
                sb.AppendLine($"static const {p}_id_t {p}_acc_id[{P}_ACC_COUNT] = {{ {string.Join(", ", c.Access.Select(e => e.Id))} }};");
                sb.AppendLine($"static const uint8_t {p}_acc_level[{P}_ACC_COUNT] = {{ {string.Join(", ", c.Access.Select(e => $"0x{(e.AccessWrite << 4) | e.AccessRead:X2}u"))} }};");
                flash += c.Access.Count * 3;
            }
            sb.AppendLine();

            // menus
            int menuItems = c.Menus.Sum(m => m.Items.Count);
            if (c.Menus.Count > 0)
            {
                sb.AppendLine("/* Menus in breadth-first order: the submenus of a menu have consecutive numbers */");
                sb.AppendLine($"static const {p}_menu_t {p}_menu_up[{P}_MENU_COUNT] = {{ {string.Join(", ", c.Menus.Select(m => m.Parent == null ? P + "_MENU_NONE" : m.Parent.Number.ToString(CultureInfo.InvariantCulture)))} }};");
                sb.AppendLine($"static const {p}_menu_t {p}_menu_first[{P}_MENU_COUNT] = {{ {string.Join(", ", c.Menus.Select(m => m.Children.Count > 0 ? m.Children[0].Number : 0))} }}; /* first submenu */");
                sb.AppendLine($"static const uint16_t {p}_menu_subs[{P}_MENU_COUNT] = {{ {string.Join(", ", c.Menus.Select(m => m.Children.Count))} }}; /* number of submenus */");
                sb.AppendLine($"static const uint8_t {p}_menu_acc[{P}_MENU_COUNT] = {{ {string.Join(", ", c.Menus.Select(m => m.Access))} }}; /* lowest access level that sees something */");
                flash += c.Menus.Count;
                var starts = new List<int> { 0 };
                foreach (Menu m in c.Menus)
                    starts.Add(starts[starts.Count - 1] + m.Items.Count);
                sb.AppendLine($"static const uint16_t {p}_menu_item_start[{P}_MENU_COUNT + 1u] = {{ {string.Join(", ", starts)} }};");
                // 2 bytes each: menu above, first submenu, number of submenus, start of the entries
                flash += c.Menus.Count * 8 + 2;
                if (menuItems > 0)
                {
                    sb.AppendLine($"static const {p}_menu_item_t {p}_menu_items[{menuItems}] = {{");
                    foreach (Menu m in c.Menus)
                    {
                        foreach (MenuItem item in m.Items)
                            sb.AppendLine($"    {{ 0x{item.Address.Index:X4}u, {(item.Address.SubIndex.HasValue ? item.Address.SubIndex.Value : 0)}, {(item.Address.SubIndex.HasValue ? 0 : 1)}, {item.Id}, 0x{item.DataType:X4}u }}, /* {Comment(m.Source.Label)}: {item.Address} */");
                    }
                    sb.AppendLine("};");
                    flash += menuItems * 8; // index 2, sub-index 1, isObject 1, meta entry 2, data type 2
                }
                // a language without any menu label needs no table (the fallback applies)
                string MenuTable(string lang) { return c.MenuOffsets[lang].Any(o => o != 0) ? $"{p}_menu_{CIdentifier(lang)}" : "NULL"; }
                foreach (string lang in c.Languages.Where(l => MenuTable(l) != "NULL"))
                {
                    sb.AppendLine($"static const {off} {p}_menu_{CIdentifier(lang)}[{P}_MENU_COUNT] = {{ {string.Join(", ", c.MenuOffsets[lang])} }};");
                    flash += c.Menus.Count * offSize;
                }
                sb.AppendLine($"static const {off} *const {p}_menu_text[{P}_LANG_COUNT] = {{ {string.Join(", ", c.Languages.Select(MenuTable))} }};");
                sb.AppendLine();
            }

            sb.AppendLine($"static {p}_lang_t {p}_language = {P}_LANG_FALLBACK;");
            sb.AppendLine();

            // functions
            sb.AppendLine($"/* Position of id in a sorted list, or -1 */");
            sb.AppendLine($"static int32_t {p}_search_id(const {p}_id_t *ids, uint16_t count, {p}_id_t id) {{");
            sb.AppendLine("    int32_t lo = 0, hi = (int32_t)count - 1;");
            sb.AppendLine("    while (lo <= hi) {");
            sb.AppendLine("        int32_t mid = (lo + hi) / 2;");
            sb.AppendLine("        if (ids[mid] == id) return mid;");
            sb.AppendLine("        if (ids[mid] < id) lo = mid + 1; else hi = mid - 1;");
            sb.AppendLine("    }");
            sb.AppendLine("    return -1;");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine($"static {p}_id_t {p}_find_key(uint32_t key) {{");
            if (c.Mapping.Count > 0)
            {
                sb.AppendLine($"    int32_t lo = 0, hi = (int32_t){P}_OD_COUNT - 1;");
                sb.AppendLine("    while (lo <= hi) {");
                sb.AppendLine("        int32_t mid = (lo + hi) / 2;");
                sb.AppendLine($"        if ({p}_od_key[mid] == key) return {p}_od_id[mid];");
                sb.AppendLine($"        if ({p}_od_key[mid] < key) lo = mid + 1; else hi = mid - 1;");
                sb.AppendLine("    }");
            }
            else
            {
                sb.AppendLine("    (void)key;");
            }
            sb.AppendLine($"    return {P}_ID_NONE;");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine($"{p}_id_t {p}_find(uint16_t index, uint8_t subIndex) {{");
            sb.AppendLine($"    return {p}_find_key(((uint32_t)index << 16) | subIndex);");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine($"{p}_id_t {p}_find_object(uint16_t index) {{");
            sb.AppendLine($"    return {p}_find_key(((uint32_t)index << 16) | 0x100u);");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine($"const char *{p}_text_lang({p}_id_t id, {p}_text_t text, {p}_lang_t lang) {{");
            sb.AppendLine($"    const {p}_table_t *t;");
            sb.AppendLine($"    {off} o;");
            sb.AppendLine($"    if (id >= {P}_ENTRY_COUNT || (unsigned)text >= (unsigned){P}_TEXT_COUNT || (unsigned)lang >= (unsigned){P}_LANG_COUNT) return NULL;");
            sb.AppendLine($"    t = &{p}_table[text];");
            sb.AppendLine("    if (t->offset[lang] == NULL) return NULL;");
            sb.AppendLine("    if (t->ids != NULL) {");
            sb.AppendLine($"        int32_t pos = {p}_search_id(t->ids, t->count, id);");
            sb.AppendLine("        if (pos < 0) return NULL;");
            sb.AppendLine("        o = t->offset[lang][pos];");
            sb.AppendLine("    } else {");
            sb.AppendLine("        o = t->offset[lang][id];");
            sb.AppendLine("    }");
            sb.AppendLine($"    return o != 0 ? {p}_pool[lang] + o : NULL;");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine($"const char *{p}_text({p}_id_t id, {p}_text_t text) {{");
            sb.AppendLine($"    const char *s = {p}_text_lang(id, text, {p}_language);");
            sb.AppendLine($"    if (s == NULL && {p}_language != {P}_LANG_FALLBACK) s = {p}_text_lang(id, text, {P}_LANG_FALLBACK);");
            sb.AppendLine("    return s;");
            sb.AppendLine("}");
            sb.AppendLine();

            if (c.ListOfEntry.Count > 0)
            {
                sb.AppendLine($"static int32_t {p}_list(int32_t id) {{");
                sb.AppendLine($"    int32_t pos = (id >= 0 && id < (int32_t){P}_ENTRY_COUNT) ? {p}_search_id({p}_vl_id, {P}_VL_ENTRY_COUNT, ({p}_id_t)id) : -1;");
                sb.AppendLine($"    return pos < 0 ? -1 : (int32_t){p}_vl_list[pos];");
                sb.AppendLine("}");
                sb.AppendLine();
                sb.AppendLine($"static const char *{p}_value_pos(uint16_t pos) {{");
                sb.AppendLine($"    {off} o = {p}_vl_text[{p}_language][pos];");
                sb.AppendLine($"    if (o != 0) return {p}_pool[{p}_language] + o;");
                sb.AppendLine($"    o = {p}_vl_text[{P}_LANG_FALLBACK][pos];");
                sb.AppendLine($"    return o != 0 ? {p}_pool[{P}_LANG_FALLBACK] + o : NULL;");
                sb.AppendLine("}");
                sb.AppendLine();
                sb.AppendLine($"const char *{p}_value_text({p}_id_t id, int32_t value) {{");
                sb.AppendLine($"    int32_t list = {p}_list(id), lo, hi;");
                sb.AppendLine("    if (list < 0) return NULL;");
                sb.AppendLine($"    lo = {p}_vl_start[list];");
                sb.AppendLine($"    hi = lo + {p}_vl_count[list] - 1;");
                sb.AppendLine("    while (lo <= hi) {");
                sb.AppendLine("        int32_t mid = (lo + hi) / 2;");
                sb.AppendLine($"        if ({p}_vl_value[mid] == value) return {p}_value_pos((uint16_t)mid);");
                sb.AppendLine($"        if ({p}_vl_value[mid] < value) lo = mid + 1; else hi = mid - 1;");
                sb.AppendLine("    }");
                sb.AppendLine("    return NULL;");
                sb.AppendLine("}");
                sb.AppendLine();
                sb.AppendLine($"uint16_t {p}_value_count({p}_id_t id) {{");
                sb.AppendLine($"    int32_t list = {p}_list(id);");
                sb.AppendLine($"    return list < 0 ? 0 : {p}_vl_count[list];");
                sb.AppendLine("}");
                sb.AppendLine();
                sb.AppendLine($"const char *{p}_value_at({p}_id_t id, uint16_t n, int32_t *value) {{");
                sb.AppendLine($"    int32_t list = {p}_list(id);");
                sb.AppendLine($"    uint16_t pos;");
                sb.AppendLine($"    if (list < 0 || n >= {p}_vl_count[list]) return NULL;");
                sb.AppendLine($"    pos = (uint16_t)({p}_vl_start[list] + n);");
                sb.AppendLine($"    if (value != NULL) *value = {p}_vl_value[pos];");
                sb.AppendLine($"    return {p}_value_pos(pos);");
                sb.AppendLine("}");
            }
            else
            {
                sb.AppendLine($"const char *{p}_value_text({p}_id_t id, int32_t value) {{ (void)id; (void)value; return NULL; }}");
                sb.AppendLine();
                sb.AppendLine($"uint16_t {p}_value_count({p}_id_t id) {{ (void)id; return 0; }}");
                sb.AppendLine();
                sb.AppendLine($"const char *{p}_value_at({p}_id_t id, uint16_t n, int32_t *value) {{ (void)id; (void)n; (void)value; return NULL; }}");
            }
            sb.AppendLine();

            if (c.Multipliers.Count > 0)
            {
                sb.AppendLine($"float {p}_multiplier({p}_id_t id) {{");
                sb.AppendLine($"    int32_t pos = {p}_search_id({p}_mul_id, {P}_MUL_COUNT, id);");
                sb.AppendLine($"    return pos < 0 ? 1.0f : {p}_mul_value[pos];");
                sb.AppendLine("}");
                sb.AppendLine();
                sb.AppendLine($"uint8_t {p}_decimals({p}_id_t id) {{");
                sb.AppendLine($"    int32_t pos = {p}_search_id({p}_mul_id, {P}_MUL_COUNT, id);");
                sb.AppendLine($"    return pos < 0 ? 0 : {p}_mul_decimals[pos];");
                sb.AppendLine("}");
            }
            else
            {
                sb.AppendLine($"float {p}_multiplier({p}_id_t id) {{ (void)id; return 1.0f; }}");
                sb.AppendLine();
                sb.AppendLine($"uint8_t {p}_decimals({p}_id_t id) {{ (void)id; return 0; }}");
            }
            sb.AppendLine();
            foreach (string what in new[] { "read", "write" })
            {
                sb.AppendLine($"uint8_t {p}_access_{what}({p}_id_t id) {{");
                if (c.Access.Count > 0)
                    sb.AppendLine("    int32_t pos;");
                sb.AppendLine($"    if (id >= {P}_ENTRY_COUNT) return (uint8_t)({P}_ACCESS_LEVELS - 1u);");
                if (c.Access.Count > 0)
                {
                    sb.AppendLine($"    pos = {p}_search_id({p}_acc_id, {P}_ACC_COUNT, id);");
                    sb.AppendLine(what == "read"
                        ? $"    return pos < 0 ? 0 : (uint8_t)({p}_acc_level[pos] & 0x0Fu);"
                        : $"    return pos < 0 ? 0 : (uint8_t)({p}_acc_level[pos] >> 4);");
                }
                else
                {
                    sb.AppendLine("    return 0;");
                }
                sb.AppendLine("}");
                sb.AppendLine();
            }
            sb.AppendLine($"void {p}_set_language({p}_lang_t lang) {{");
            sb.AppendLine($"    if ((unsigned)lang < (unsigned){P}_LANG_COUNT) {p}_language = lang;");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine($"{p}_lang_t {p}_get_language(void) {{");
            sb.AppendLine($"    return {p}_language;");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine($"const char *{p}_language_code({p}_lang_t lang) {{");
            sb.AppendLine($"    return (unsigned)lang < (unsigned){P}_LANG_COUNT ? {p}_lang_code[lang] : NULL;");
            sb.AppendLine("}");

            if (c.Menus.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine($"{p}_menu_t {p}_menu_parent({p}_menu_t menu) {{");
                sb.AppendLine($"    return menu < {P}_MENU_COUNT ? {p}_menu_up[menu] : {P}_MENU_NONE;");
                sb.AppendLine("}");
                sb.AppendLine();
                sb.AppendLine($"uint16_t {p}_menu_child_count({p}_menu_t menu) {{");
                sb.AppendLine($"    return menu < {P}_MENU_COUNT ? {p}_menu_subs[menu] : 0;");
                sb.AppendLine("}");
                sb.AppendLine();
                sb.AppendLine($"{p}_menu_t {p}_menu_child({p}_menu_t menu, uint16_t n) {{");
                sb.AppendLine($"    if (menu >= {P}_MENU_COUNT || n >= {p}_menu_subs[menu]) return {P}_MENU_NONE;");
                sb.AppendLine($"    return ({p}_menu_t)({p}_menu_first[menu] + n);");
                sb.AppendLine("}");
                sb.AppendLine();
                sb.AppendLine($"uint16_t {p}_menu_item_count({p}_menu_t menu) {{");
                sb.AppendLine($"    return menu < {P}_MENU_COUNT ? (uint16_t)({p}_menu_item_start[menu + 1u] - {p}_menu_item_start[menu]) : 0;");
                sb.AppendLine("}");
                sb.AppendLine();
                if (menuItems > 0)
                {
                    sb.AppendLine($"const {p}_menu_item_t *{p}_menu_item({p}_menu_t menu, uint16_t n) {{");
                    sb.AppendLine($"    if (n >= {p}_menu_item_count(menu)) return NULL;");
                    sb.AppendLine($"    return &{p}_menu_items[{p}_menu_item_start[menu] + n];");
                    sb.AppendLine("}");
                }
                else
                {
                    sb.AppendLine($"const {p}_menu_item_t *{p}_menu_item({p}_menu_t menu, uint16_t n) {{ (void)menu; (void)n; return NULL; }}");
                }
                sb.AppendLine();
                sb.AppendLine($"const char *{p}_menu_label_lang({p}_menu_t menu, {p}_lang_t lang) {{");
                sb.AppendLine($"    {off} o;");
                sb.AppendLine($"    if (menu >= {P}_MENU_COUNT || (unsigned)lang >= (unsigned){P}_LANG_COUNT || {p}_menu_text[lang] == NULL) return NULL;");
                sb.AppendLine($"    o = {p}_menu_text[lang][menu];");
                sb.AppendLine($"    return o != 0 ? {p}_pool[lang] + o : NULL;");
                sb.AppendLine("}");
                sb.AppendLine();
                sb.AppendLine($"const char *{p}_menu_label({p}_menu_t menu) {{");
                sb.AppendLine($"    const char *s = {p}_menu_label_lang(menu, {p}_language);");
                sb.AppendLine($"    if (s == NULL && {p}_language != {P}_LANG_FALLBACK) s = {p}_menu_label_lang(menu, {P}_LANG_FALLBACK);");
                sb.AppendLine("    return s;");
                sb.AppendLine("}");
                sb.AppendLine();
                sb.AppendLine($"uint8_t {p}_menu_access({p}_menu_t menu) {{");
                sb.AppendLine($"    return menu < {P}_MENU_COUNT ? {p}_menu_acc[menu] : (uint8_t)({P}_ACCESS_LEVELS - 1u);");
                sb.AppendLine("}");
            }

            c.FlashEstimate = flash;
            return sb.ToString();
        }

        #endregion

        #region helpers

        /// <summary>
        /// Valid C identifier from a text: other characters become '_'
        /// </summary>
        public static string CIdentifier(string text)
        {
            var sb = new StringBuilder();
            foreach (char ch in text ?? "")
                sb.Append((ch < 128 && char.IsLetterOrDigit(ch)) ? ch : '_');
            if (sb.Length == 0 || char.IsDigit(sb[0]))
                sb.Insert(0, '_');
            return sb.ToString();
        }

        /// <summary>
        /// C string literal of a text, UTF-8, non-ASCII and control characters as octal escapes
        /// </summary>
        public static string CString(string text)
        {
            var sb = new StringBuilder("\"");
            foreach (byte b in Encoding.UTF8.GetBytes(text))
            {
                switch (b)
                {
                    case (byte)'"': sb.Append("\\\""); break;
                    case (byte)'\\': sb.Append("\\\\"); break;
                    case (byte)'?': sb.Append("\\?"); break; // no trigraphs
                    default:
                        if (b < 0x20 || b >= 0x7F)
                            sb.Append('\\').Append(Convert.ToString(b, 8).PadLeft(3, '0'));
                        else
                            sb.Append((char)b);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }

        private static string Comment(string text)
        {
            text = (text ?? "").Replace("*/", "* /").Replace("/*", "/ *").Replace("\r", " ").Replace("\n", " ");
            return text.Length > 60 ? text.Substring(0, 57) + "..." : text;
        }

        private static string CInt32(long v)
        {
            return v == int.MinValue ? "INT32_MIN" : v.ToString(CultureInfo.InvariantCulture);
        }

        private static string CFloat(decimal v)
        {
            string s = ((double)v).ToString("R", CultureInfo.InvariantCulture);
            if (!s.Contains(".") && !s.Contains("E") && !s.Contains("e"))
                s += ".0";
            return s + "f";
        }

        private static int Decimals(decimal v)
        {
            int scale = (decimal.GetBits(v)[3] >> 16) & 0xFF;
            return Math.Min(scale, 255);
        }

        private static IEnumerable<List<string>> Chunks(IEnumerable<string> items, int size)
        {
            var chunk = new List<string>();
            foreach (string item in items)
            {
                chunk.Add(item);
                if (chunk.Count == size)
                {
                    yield return chunk;
                    chunk = new List<string>();
                }
            }
            if (chunk.Count > 0)
                yield return chunk;
        }

        private static string Glyphs(IEnumerable<Pool> pools)
        {
            var set = new SortedSet<int>();
            foreach (Pool pool in pools)
            {
                foreach (var s in pool.Strings)
                {
                    for (int i = 0; i < s.Value.Length; i += char.IsSurrogatePair(s.Value, i) ? 2 : 1)
                    {
                        int cp = char.ConvertToUtf32(s.Value, i);
                        if (cp >= 0x20)
                            set.Add(cp);
                    }
                }
            }
            return string.Concat(set.Select(char.ConvertFromUtf32)) + "\n";
        }

        #endregion
    }
}
