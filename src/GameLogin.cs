using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace XiaoYaOpt
{
    /// <summary>
    /// 遊戲記住的登入帳號存在遊戲資料夾的 eco.ini：[Login] ID=，[Env] KeepID=1 時登入畫面才會帶出。
    /// 每個遊戲關閉時都會整份寫回 eco.ini，所以多開時只會留下最後關閉的帳號；
    /// 這裡在開啟動器前先把要登入的帳號寫進去。只改這兩行，其他設定照原樣保留（含 UTF-16 編碼與換行）。
    /// </summary>
    internal static class GameLogin
    {
        public const string LauncherFile = "eco_launcher.exe";

        public static string IniPath(string gameDir) { return Path.Combine(gameDir, "eco.ini"); }

        /// <summary>讀出 eco.ini 目前記住的帳號；讀不到時回傳 null。</summary>
        public static string ReadLoginId(string gameDir)
        {
            string path = IniPath(gameDir);
            if (!File.Exists(path)) return null;
            Encoding enc;
            var lines = ReadLines(path, out enc);
            int i = FindKey(lines, "Login", "ID");
            return i < 0 ? null : lines[i].Substring(lines[i].IndexOf('=') + 1).Trim();
        }

        /// <summary>把帳號寫進 eco.ini 的 [Login] ID=，並打開 [Env] KeepID（登入畫面才會帶出帳號）。</summary>
        public static void WriteLoginId(string gameDir, string id)
        {
            UpdateIni(gameDir, lines =>
            {
                SetKey(lines, "Login", "ID", id);
                SetKey(lines, "Env", "KeepID", "1");
            });
        }

        /// <summary>讀出 eco.ini、套用修改、照原本的編碼寫回（沒有檔案時建立 UTF-16 LE，和遊戲自己寫的一樣）。</summary>
        private static void UpdateIni(string gameDir, Action<List<string>> edit)
        {
            string path = IniPath(gameDir);
            Encoding enc = Encoding.Unicode;
            var lines = File.Exists(path) ? ReadLines(path, out enc) : new List<string>();
            edit(lines);
            File.WriteAllText(path, string.Join("\r\n", lines), enc);
        }

        /// <summary>
        /// 指定第 slot 個角色（1～4，選角畫面的順序）使用的巨集：eco.ini [Env] MacroName&lt;slot&gt;=巨集名稱。
        /// 遊戲啟動時讀取（已實測：改 MacroName2 後第 2 個角色登入就用那組巨集）。
        /// </summary>
        public static void WriteCharacterMacro(string gameDir, int slot, string macroName)
        {
            if (slot < 1 || slot > 4) throw new ArgumentOutOfRangeException("slot");
            UpdateIni(gameDir, lines => SetKey(lines, "Env", "MacroName" + slot, macroName));
        }

        /// <summary>
        /// 選角畫面一開始選在第 slot 個角色（1～4）：eco.ini [Login] Slot=（0 起算，記錄上次選的角色）。
        /// 已實測：Slot=1 時選角畫面停在第 2 個角色。
        /// </summary>
        public static void WriteSelectedCharacter(string gameDir, int slot)
        {
            if (slot < 1 || slot > 4) throw new ArgumentOutOfRangeException("slot");
            UpdateIni(gameDir, lines => SetKey(lines, "Login", "Slot", (slot - 1).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        /// <summary>開啟遊戲啟動器（和直接點兩下一樣，需要系統管理員權限時會跳出 UAC）。</summary>
        public static void StartLauncher(string gameDir)
        {
            string exe = Path.Combine(gameDir, LauncherFile);
            if (!File.Exists(exe)) throw new FileNotFoundException("找不到 " + LauncherFile, exe);
            Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = gameDir, UseShellExecute = true });
        }

        private static List<string> ReadLines(string path, out Encoding enc)
        {
            byte[] raw = File.ReadAllBytes(path);
            if (raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE) enc = Encoding.Unicode;
            else if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) enc = new UTF8Encoding(true);
            else enc = Encoding.Default;
            string text;
            using (var r = new StreamReader(new MemoryStream(raw), enc, true)) text = r.ReadToEnd();
            return new List<string>(text.Replace("\r\n", "\n").Split('\n'));
        }

        private static bool IsSection(string line, out string name)
        {
            string t = line.Trim();
            name = t.Length > 1 && t[0] == '[' && t[t.Length - 1] == ']' ? t.Substring(1, t.Length - 2).Trim() : null;
            return name != null;
        }

        private static bool IsKey(string line, string key)
        {
            int eq = line.IndexOf('=');
            return eq > 0 && string.Equals(line.Substring(0, eq).Trim(), key, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>回傳 [section] 裡 key 所在的行號；沒有時回傳 -1。</summary>
        private static int FindKey(List<string> lines, string section, string key)
        {
            bool inside = false;
            for (int i = 0; i < lines.Count; i++)
            {
                string name;
                if (IsSection(lines[i], out name)) { inside = string.Equals(name, section, StringComparison.OrdinalIgnoreCase); continue; }
                if (inside && IsKey(lines[i], key)) return i;
            }
            return -1;
        }

        private static void SetKey(List<string> lines, string section, string key, string value)
        {
            int i = FindKey(lines, section, key);
            if (i >= 0) { lines[i] = key + "=" + value; return; }

            // 沒有這個鍵：加在該區段最後一個非空白行之後；沒有該區段就在檔尾新增
            int start = -1, end = lines.Count;
            for (int j = 0; j < lines.Count; j++)
            {
                string name;
                if (!IsSection(lines[j], out name)) continue;
                if (start >= 0) { end = j; break; }
                if (string.Equals(name, section, StringComparison.OrdinalIgnoreCase)) start = j;
            }
            if (start < 0)
            {
                while (lines.Count > 0 && lines[lines.Count - 1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
                lines.Add("[" + section + "]");
                lines.Add(key + "=" + value);
                lines.Add("");
                return;
            }
            int at = end;
            while (at - 1 > start && lines[at - 1].Trim().Length == 0) at--;
            lines.Insert(at, key + "=" + value);
        }
    }
}
