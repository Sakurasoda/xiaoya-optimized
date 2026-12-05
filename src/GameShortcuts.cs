using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace XiaoYaOpt
{
    /// <summary>遊戲的一組快捷鍵設定（config\MACROnn.xml）。</summary>
    internal sealed class ShortcutSet
    {
        public string File;
        /// <summary>設定名稱（&lt;Name&gt;，遊戲裡的巨集視窗可以改；eco.ini 的 MacroName1～4 用它對應角色）。</summary>
        public string Name;
        /// <summary>
        /// 技能快捷列的三排：按鍵 → 指令，按鍵名稱和小雅相同（F1、Alt+F1、Ctrl+F1），
        /// 例如 F1 → /useskill 攻擊援手 5。
        /// </summary>
        public Dictionary<string, string> Codes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>檔案是遊戲的巨集格式（&lt;Config&gt; 底下有 MacroCode 或 ShortcutCode），不是放在 config\ 的其他 xml。</summary>
        public bool IsMacro;

        public override string ToString() { return Name + "（" + Path.GetFileNameWithoutExtension(File) + "）"; }
    }

    /// <summary>
    /// 讀寫遊戲的技能快捷鍵（&lt;ShortcutCode&gt; 的 NONE／ALT／CTR 三排，對應 F 鍵、Alt+F 鍵、Ctrl+F 鍵）。
    /// 只改有指定的按鍵，其他按鍵與表情巨集（&lt;MacroCode&gt;）都照原樣保留。
    /// 遊戲關閉時會把所有 MACRO 檔寫回，所以要在開遊戲之前寫入。
    /// </summary>
    internal static class GameShortcuts
    {
        private static readonly Regex UseSkill = new Regex(@"^\s*/useskill\s+(.+?)\s+(\d+)\s*$", RegexOptions.IgnoreCase);
        private static readonly Regex KeyName = new Regex(@"^(?<m>Alt\+|Ctrl\+)?F(?<n>[1-9]|1[0-2])$", RegexOptions.IgnoreCase);

        /// <summary>小雅的按鍵前綴 → 遊戲 XML 的區段名稱。</summary>
        private static readonly string[][] Rows = { new[] { "", "NONE" }, new[] { "Alt+", "ALT" }, new[] { "Ctrl+", "CTR" } };

        public static string ConfigDir(string gameDir) { return Path.Combine(gameDir, "config"); }

        public static List<ShortcutSet> LoadAll(string gameDir)
        {
            var list = new List<ShortcutSet>();
            string dir = ConfigDir(gameDir);
            if (!Directory.Exists(dir)) return list;
            // 遊戲讀 config\ 裡所有的 .xml（eco.exe：config、*.xml），不看檔名，巨集名稱以檔案內的 <Name> 為準
            foreach (string f in Directory.GetFiles(dir, "*.xml").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var set = Load(f);
                    if (set.IsMacro) list.Add(set);
                }
                catch (Exception) { /* 壞掉的檔案略過 */ }
            }
            return list;
        }

        public static ShortcutSet Load(string file)
        {
            var doc = new XmlDocument();
            doc.Load(file);
            var set = new ShortcutSet { File = file };
            var name = doc.SelectSingleNode("/Config/Name");
            set.Name = name != null ? name.InnerText.Trim() : Path.GetFileNameWithoutExtension(file);
            set.IsMacro = doc.SelectSingleNode("/Config/MacroCode") != null || doc.SelectSingleNode("/Config/ShortcutCode") != null;
            foreach (var row in Rows)
            {
                var codes = doc.SelectNodes("/Config/ShortcutCode/" + row[1] + "/CODE");
                if (codes == null) continue;
                foreach (XmlNode c in codes)
                {
                    var key = c.Attributes != null ? c.Attributes["KEY"] : null;
                    if (key != null) set.Codes[row[0] + key.Value] = c.InnerText;
                }
            }
            return set;
        }

        /// <summary>拆開「/useskill 名稱 等級」；不是技能指令時回傳 false。</summary>
        public static bool TryParseUseSkill(string command, out string name, out int level)
        {
            name = null; level = 0;
            var m = UseSkill.Match(command ?? "");
            if (!m.Success) return false;
            name = m.Groups[1].Value;
            return int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out level);
        }

        public static string UseSkillCommand(string gameName, int level)
        {
            return "/useskill " + gameName + " " + level.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>快捷列能放的按鍵：F1～F12，可加 Alt+ 或 Ctrl+。</summary>
        public static bool IsShortcutKey(string key) { return key != null && KeyName.IsMatch(key); }

        /// <summary>按鍵排序用：F1～F12 → Alt+F1～F12 → Ctrl+F1～F12。</summary>
        public static int KeyOrder(string key)
        {
            var m = KeyName.Match(key ?? "");
            if (!m.Success) return 1000;
            string mod = m.Groups["m"].Value;
            int row = mod.Length == 0 ? 0 : mod.StartsWith("A", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
            return row * 100 + int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 把 updates（按鍵 → 指令，例如 Alt+F2 → /useskill …）寫進這組設定；沒列到的按鍵保留原本的內容。
        /// 直接改文字，保留遊戲原本的縮排、換行與編碼（UTF-8 無 BOM）。
        /// </summary>
        public static void Write(string file, IDictionary<string, string> updates)
        {
            var current = Load(file).Codes;
            foreach (var kv in updates) current[kv.Key] = kv.Value;

            string text = System.IO.File.ReadAllText(file, Encoding.UTF8);
            string nl = text.Contains("\r\n") ? "\r\n" : "\n";
            var sc = Regex.Match(text, @"<ShortcutCode\b[^>]*>(.*?)</ShortcutCode>", RegexOptions.Singleline);
            if (!sc.Success) throw new InvalidDataException(Path.GetFileName(file) + " 裡找不到 ShortcutCode");

            string inner = sc.Groups[1].Value;
            foreach (var row in Rows)
            {
                if (!updates.Keys.Any(k => RowOf(k) == row[0])) continue; // 這一排沒有要改的就不動
                var entries = current.Where(kv => RowOf(kv.Key) == row[0])
                    .OrderBy(kv => KeyOrder(kv.Key)).ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(kv => new KeyValuePair<string, string>(kv.Key.Substring(row[0].Length), kv.Value)).ToList();
                inner = ReplaceRow(inner, row[1], entries, nl);
            }
            int start = sc.Groups[1].Index;
            text = text.Substring(0, start) + inner + text.Substring(start + sc.Groups[1].Length);
            System.IO.File.WriteAllText(file, text, new UTF8Encoding(false));
        }

        /// <summary>按鍵屬於哪一排（依前綴判斷；不是 F 鍵的按鍵也歸到所在的排，重寫該排時才不會遺失）。</summary>
        private static string RowOf(string key)
        {
            key = key ?? "";
            if (key.StartsWith("Alt+", StringComparison.OrdinalIgnoreCase)) return "Alt+";
            if (key.StartsWith("Ctrl+", StringComparison.OrdinalIgnoreCase)) return "Ctrl+";
            return "";
        }

        /// <summary>
        /// 只跳脫 XML 一定要跳脫的字元（&amp; &lt; &gt;，屬性再加雙引號）。
        /// 不用 SecurityElement.Escape：它會把 ' 寫成 &amp;apos;，遊戲自己的讀檔程式不一定認得（技能／道具名稱可能有撇號）。
        /// </summary>
        private static string Escape(string s, bool attribute)
        {
            s = (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
            return attribute ? s.Replace("\"", "&quot;") : s;
        }

        private static string ReplaceRow(string inner, string tag, List<KeyValuePair<string, string>> entries, string nl)
        {
            var m = Regex.Match(inner, @"(?<i>[ \t]*)<" + tag + @"\s*/>|(?<i>[ \t]*)<" + tag + @">.*?</" + tag + ">", RegexOptions.Singleline);
            string indent = m.Success && m.Groups["i"].Length > 0 ? m.Groups["i"].Value : "        ";
            var sb = new StringBuilder();
            if (entries.Count == 0) sb.Append(indent).Append('<').Append(tag).Append(" />");
            else
            {
                sb.Append(indent).Append('<').Append(tag).Append('>');
                foreach (var kv in entries)
                    sb.Append(nl).Append(indent).Append("    <CODE KEY=\"").Append(Escape(kv.Key, true)).Append("\">")
                      .Append(Escape(kv.Value, false)).Append("</CODE>");
                sb.Append(nl).Append(indent).Append("</").Append(tag).Append('>');
            }
            if (m.Success) return inner.Substring(0, m.Index) + sb + inner.Substring(m.Index + m.Length);
            // 沒有這一排：加在 ShortcutCode 結尾（結束標籤前的縮排之前）
            string trimmed = inner.TrimEnd(' ', '\t');
            return trimmed + sb + nl + inner.Substring(trimmed.Length);
        }

        // ---------- 新增巨集 ----------

        /// <summary>巨集名稱的長度上限（遊戲裡的名稱欄位不長，保守一點）。</summary>
        public const int MaxNameLength = 16;

        /// <summary>
        /// 遊戲的巨集上限：eco.exe 新增巨集時（FUN_00762960）用 MACRO%02d 從 00 起找沒用過的檔名，
        /// 已載入的巨集表固定 20 格（0x14），超過就顯示 GAME_MACRO_NUM_FILE_OVER。
        /// </summary>
        public const int MaxMacros = 20;

        /// <summary>
        /// 遊戲預設的表情巨集（&lt;MacroCode&gt;）。遊戲建立的每一組巨集這部分都一樣；
        /// 新增巨集時優先從現有的巨集檔複製，連一個都沒有（例如被更新清掉）時才用這份。
        /// </summary>
        private static readonly string[] DefaultMacroCode =
        {
            "    <MacroCode Version=\"1.0\">",
            "        <ALT>",
            "            <CODE KEY=\"0\">/turn1</CODE>",
            "            <CODE KEY=\"1\">/bye</CODE>",
            "            <CODE KEY=\"2\">/speak</CODE>",
            "            <CODE KEY=\"3\">/nod</CODE>",
            "            <CODE KEY=\"4\">/joy</CODE>",
            "            <CODE KEY=\"5\">/no</CODE>",
            "            <CODE KEY=\"6\">/sit</CODE>",
            "            <CODE KEY=\"7\">/relax</CODE>",
            "            <CODE KEY=\"8\">/yahoo</CODE>",
            "            <CODE KEY=\"9\">/turn2</CODE>",
            "            <CODE KEY=\"A\">/*sweat3</CODE>",
            "            <CODE KEY=\"B\">/*note</CODE>",
            "            <CODE KEY=\"C\">/*anger2</CODE>",
            "            <CODE KEY=\"D\">/*stone</CODE>",
            "            <CODE KEY=\"E\">/chair</CODE>",
            "            <CODE KEY=\"F\">/*scissors</CODE>",
            "            <CODE KEY=\"G\">/*paper</CODE>",
            "            <CODE KEY=\"H\">/*startle</CODE>",
            "            <CODE KEY=\"I\">/bow</CODE>",
            "            <CODE KEY=\"J\">/*daze</CODE>",
            "            <CODE KEY=\"K\">/*surprised2</CODE>",
            "            <CODE KEY=\"L\">/disappoint</CODE>",
            "            <CODE KEY=\"M\">/*sweat2</CODE>",
            "            <CODE KEY=\"N\">/*sweat1</CODE>",
            "            <CODE KEY=\"O\">/slump</CODE>",
            "            <CODE KEY=\"P\">/tired</CODE>",
            "            <CODE KEY=\"Q\">/jump</CODE>",
            "            <CODE KEY=\"R\">/break</CODE>",
            "            <CODE KEY=\"S\">/*line</CODE>",
            "            <CODE KEY=\"T\">/pon</CODE>",
            "            <CODE KEY=\"U\">/*sorry</CODE>",
            "            <CODE KEY=\"V\">/*smile</CODE>",
            "            <CODE KEY=\"W\">/dogeza</CODE>",
            "            <CODE KEY=\"X\">/*anger1</CODE>",
            "            <CODE KEY=\"Y\">/*thx</CODE>",
            "            <CODE KEY=\"Z\">/*surprised1</CODE>",
            "        </ALT>",
            "        <CTR>",
            "            <CODE KEY=\"1\">/*ok!</CODE>",
            "            <CODE KEY=\"2\">/*ok?</CODE>",
            "            <CODE KEY=\"3\">/*allright</CODE>",
            "            <CODE KEY=\"4\">/*fight</CODE>",
            "            <CODE KEY=\"5\">/*help</CODE>",
            "            <CODE KEY=\"A\">/ui_status</CODE>",
            "            <CODE KEY=\"C\">/ui_sc_ctrl</CODE>",
            "            <CODE KEY=\"D\">/ui_sc_def</CODE>",
            "            <CODE KEY=\"E\">/ui_party</CODE>",
            "            <CODE KEY=\"F\">/ui_friend</CODE>",
            "            <CODE KEY=\"G\">/ui_statusicon</CODE>",
            "            <CODE KEY=\"I\">/ui_item</CODE>",
            "            <CODE KEY=\"K\">/ui_macro</CODE>",
            "            <CODE KEY=\"L\">/ui_commentlist</CODE>",
            "            <CODE KEY=\"M\">/ui_map</CODE>",
            "            <CODE KEY=\"N\">/ui_comment</CODE>",
            "            <CODE KEY=\"O\">/ui_system</CODE>",
            "            <CODE KEY=\"Q\">/ui_equip</CODE>",
            "            <CODE KEY=\"R\">/ui_ring</CODE>",
            "            <CODE KEY=\"S\">/ui_skill</CODE>",
            "            <CODE KEY=\"T\">/ssmode</CODE>",
            "            <CODE KEY=\"W\">/ui_worldmap</CODE>",
            "            <CODE KEY=\"X\">/ui_sc_alt</CODE>",
            "            <CODE KEY=\"Y\">/ui_quest</CODE>",
            "            <CODE KEY=\"Z\">/ui_main</CODE>",
            "        </CTR>",
            "    </MacroCode>",
        };

        /// <summary>檢查新巨集名稱；可用時回傳 null，否則回傳原因。</summary>
        public static string ValidateNewName(string gameDir, string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return "名稱不能是空白";
            if (name.Length > MaxNameLength) return "名稱最多 " + MaxNameLength + " 個字";
            if (name.IndexOfAny(new[] { '<', '>', '&', '"' }) >= 0) return "名稱不能包含 < > & \" 等字元";
            if (LoadAll(gameDir).Any(s => string.Equals(s.Name, name, StringComparison.Ordinal))) return "已經有同名的巨集";
            return null;
        }

        /// <summary>
        /// 新增一組空白的巨集（技能快捷鍵三排都是空的），檔名用第一個沒用過的 MACROnn.xml，格式和遊戲建立的相同。
        /// 表情巨集從現有的巨集檔複製；沒有可複製的就用遊戲預設的那份。
        /// </summary>
        public static ShortcutSet Create(string gameDir, string name)
        {
            string dir = ConfigDir(gameDir);
            Directory.CreateDirectory(dir);
            if (LoadAll(gameDir).Count >= MaxMacros)
                throw new IOException("遊戲最多只能有 " + MaxMacros + " 組巨集，請先在遊戲裡刪掉不用的巨集");
            string file = null;
            for (int i = 0; i < 100 && file == null; i++)
            {
                string f = Path.Combine(dir, "MACRO" + i.ToString("00", CultureInfo.InvariantCulture) + ".xml");
                if (!System.IO.File.Exists(f)) file = f;
            }
            if (file == null) throw new IOException("MACRO00～99 都已經用完了");

            const string nl = "\r\n";
            string macroCode = null;
            foreach (string f in Directory.GetFiles(dir, "*.xml").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var m = Regex.Match(System.IO.File.ReadAllText(f, Encoding.UTF8), @"[ \t]*<MacroCode\b.*?</MacroCode>", RegexOptions.Singleline);
                    if (m.Success) { macroCode = m.Value.Replace("\r\n", "\n").Replace("\n", nl); break; }
                }
                catch (Exception) { /* 讀不到就試下一個 */ }
            }
            if (macroCode == null) macroCode = string.Join(nl, DefaultMacroCode);

            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"utf-8\" ?>").Append(nl);
            sb.Append("<Config>").Append(nl);
            sb.Append("    <Name>").Append(Escape(name.Trim(), false)).Append("</Name>").Append(nl);
            sb.Append(macroCode).Append(nl);
            sb.Append("    <ShortcutCode Version=\"1.0\">").Append(nl);
            sb.Append("        <NONE />").Append(nl);
            sb.Append("        <ALT />").Append(nl);
            sb.Append("        <CTR />").Append(nl);
            sb.Append("    </ShortcutCode>").Append(nl);
            sb.Append("</Config>").Append(nl);
            // 用 CreateNew：萬一同時有別的程式建了同名檔案，不會蓋掉它
            using (var fs = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
            {
                byte[] b = new UTF8Encoding(false).GetBytes(sb.ToString());
                fs.Write(b, 0, b.Length);
            }
            return Load(file);
        }
    }
}
