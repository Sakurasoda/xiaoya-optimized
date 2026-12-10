using System;
using System.Globalization;
using System.Text;
using Microsoft.Win32;

namespace XiaoYaOpt
{
    /// <summary>
    /// 遊戲語系（由遊戲資料夾的外掛 winmm.dll／EcoClientExtension 切換）。
    /// 存在登錄檔 HKCU\Software\Nekogame\EcoClientExtension\ScriptLanguage\&lt;雜湊&gt; 的 Choice（DWORD），
    /// 雜湊是遊戲資料夾路徑轉小寫後的 FNV-1a 64 位元（UTF-8），所以是每個安裝資料夾一個設定、跟帳號無關。
    /// 遊戲啟動時讀取，所以在開遊戲前寫入就會生效。
    /// Choice：0 = 預設（en，資料在 data\）、1 = jp、2 = id、3 = tw（官方繁中，資料在 lang\tw\）。
    /// 0～2 已在遊戲裡切換實測；3 與外掛 winmm.dll 內的語系順序 jp／id／tw 一致。
    /// </summary>
    internal static class GameLanguage
    {
        public const string Default = "en";
        private const string KeyRoot = @"Software\Nekogame\EcoClientExtension\ScriptLanguage\";
        private static readonly string[] Codes = { "en", "jp", "id", "tw" };

        public sealed class Choice
        {
            public string Code;
            public string Label;
            public override string ToString() { return Label; }
        }

        /// <summary>下拉選單用的語系清單；第一項（Code 為空字串）表示不變更。</summary>
        public static Choice[] Choices()
        {
            return new[]
            {
                new Choice { Code = "", Label = "（不變更）" },
                new Choice { Code = "en", Label = "預設語系" }, // 讀 data\（裝了中文化就是中文）
                new Choice { Code = "jp", Label = "日本語" },
                new Choice { Code = "id", Label = "Indonesia" },
                new Choice { Code = "tw", Label = "繁體中文" },
            };
        }

        public static string KeyPath(string gameDir)
        {
            string dir = (gameDir ?? "").TrimEnd('\\', '/').ToLowerInvariant();
            ulong h = 14695981039346656037UL;
            foreach (byte b in Encoding.UTF8.GetBytes(dir)) { h ^= b; h *= 1099511628211UL; }
            return KeyRoot + h.ToString("x16", CultureInfo.InvariantCulture);
        }

        /// <summary>目前設定的語系代碼；沒設定過時回傳預設語系。</summary>
        public static string Read(string gameDir)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(KeyPath(gameDir)))
            {
                object v = k != null ? k.GetValue("Choice") : null;
                int i = v is int ? (int)v : 0;
                return i >= 0 && i < Codes.Length ? Codes[i] : Default;
            }
        }

        public static void Write(string gameDir, string code)
        {
            int i = Array.IndexOf(Codes, code);
            if (i < 0) throw new ArgumentException("不支援的語系：" + code);
            using (var k = Registry.CurrentUser.CreateSubKey(KeyPath(gameDir)))
                k.SetValue("Choice", i, RegistryValueKind.DWord);
        }

        public static string LabelOf(string code)
        {
            foreach (var c in Choices()) if (c.Code == code) return c.Label;
            return code;
        }
    }
}
