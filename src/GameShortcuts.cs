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
            foreach (string f in Directory.GetFiles(dir, "MACRO*.xml").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                try { list.Add(Load(f)); }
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
    }
}
