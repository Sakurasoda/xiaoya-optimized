using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace XiaoYaOpt
{
    internal sealed class SkillInfo
    {
        public uint Id;
        public string ZhName;
        public string EnName;
        public int Level;
        /// <summary>秒；官網沒有資料時為 null。</summary>
        public double? CastSec;
        public double? CooldownSec;
        public double? DurationSec;
        /// <summary>官網的技能類型，例如 Active self-buff、Active skill、Passive。</summary>
        public string Type = "";

        public bool IsBuff
        {
            get { return Type.IndexOf("buff", StringComparison.OrdinalIgnoreCase) >= 0; }
        }
    }

    /// <summary>某職業可以選的一個技能（含各等級的資料）。</summary>
    internal sealed class SkillEntry
    {
        public uint Id;
        public string Type = "";
        public string JpName = "";
        public string EnName;
        public string ZhName;
        public int JobLevel;
        /// <summary>技能表「憑依時使用」欄（Wiki 明確寫出時才有值）：true = ○、false = ×、null = 沒寫。</summary>
        public bool? PossessUsable;
        public SortedDictionary<int, SkillInfo> Levels = new SortedDictionary<int, SkillInfo>();

        public string Display { get { return ZhName.Length > 0 ? ZhName : EnName; } }
        /// <summary>被動技能不能按鍵施放，不列入技能選單。</summary>
        public bool IsPassive { get { return Type.StartsWith("Passive", StringComparison.OrdinalIgnoreCase); } }
        public int MaxLevel { get { int m = 0; foreach (int k in Levels.Keys) m = k; return m; } }
        public override string ToString() { return Display; }
    }

    /// <summary>
    /// 讀取「技能表.csv」（由遊戲檔案與 Nekogame 官網整合而成，放在使用者本機）。
    /// 以英文技能名 + 等級查詢，對應遊戲快捷列裡的「/useskill 名稱 等級」。
    /// </summary>
    internal sealed class SkillDb
    {
        private readonly Dictionary<string, SkillInfo> _byKey = new Dictionary<string, SkillInfo>();
        /// <summary>職業代號 → 該職業的技能（依習得職業等級排序，不含被動技能）。空字串代表全部職業。</summary>
        private readonly Dictionary<string, List<SkillEntry>> _byJob = new Dictionary<string, List<SkillEntry>>();
        /// <summary>職業線（最終職業代號）→ 整條線的技能，依基本→最終職業、再依習得等級排序。</summary>
        private readonly Dictionary<string, List<SkillEntry>> _byLine = new Dictionary<string, List<SkillEntry>>();
        /// <summary>技能 ID → 技能（含官網沒有資料、只有客戶端資料的技能）。</summary>
        private readonly Dictionary<uint, SkillEntry> _byId = new Dictionary<uint, SkillEntry>();

        public SkillEntry FindById(uint id)
        {
            SkillEntry e;
            return _byId.TryGetValue(id, out e) ? e : null;
        }

        /// <summary>列出某職業可選的技能；jobSlug 為空字串時列出所有有官網資料的技能。</summary>
        public IList<SkillEntry> SkillsOf(string jobSlug)
        {
            List<SkillEntry> list;
            if (jobSlug != null && _byLine.TryGetValue(jobSlug, out list)) return list;
            return _byJob.TryGetValue(jobSlug ?? "", out list) ? list : new List<SkillEntry>();
        }

        public int Count { get { return _byKey.Count; } }
        public string Path { get; private set; }

        /// <summary>
        /// 讀取技能時間表。gameNames（技能 ID → 名稱，來自使用者的遊戲資料夾）有值時，顯示名稱以它為準；
        /// 沒有時用表內的「中文名稱」欄（只有本機完整技能表才有），再沒有就用英文名。
        /// </summary>
        public static SkillDb Load(string path, IDictionary<uint, string> gameNames = null)
        {
            var db = new SkillDb { Path = path };
            using (var reader = new StreamReader(path, Encoding.UTF8, true))
            {
                List<string> header = ReadRow(reader);
                if (header == null) throw new InvalidDataException("技能表是空的");
                int cId = header.IndexOf("技能ID"), cLv = header.IndexOf("等級"), cZh = header.IndexOf("中文名稱"),
                    cOrig = header.IndexOf("原文名稱"), cWikiEn = header.IndexOf("官網英文名"),
                    cCast = header.IndexOf("詠唱時間(秒)"), cCd = header.IndexOf("冷卻時間(秒)"), cDur = header.IndexOf("持續時間(秒)"),
                    cType = header.IndexOf("類型"), cJob = header.IndexOf("職業"), cJobLv = header.IndexOf("習得職業等級"),
                    cJp = header.IndexOf("日文名稱"), cPossess = header.IndexOf("憑依時使用");
                var entries = new Dictionary<string, Dictionary<string, SkillEntry>>(); // job -> nameKey -> entry
                if (cId < 0 || cLv < 0 || cWikiEn < 0 || cCast < 0 || cCd < 0 || cDur < 0)
                    throw new InvalidDataException("技能表缺少必要欄位（技能ID、等級、官網英文名、詠唱/冷卻/持續時間）");

                List<string> row;
                while ((row = ReadRow(reader)) != null)
                {
                    if (row.Count < header.Count) continue;
                    int lv;
                    if (!int.TryParse(row[cLv], out lv)) continue;
                    uint id;
                    uint.TryParse(row[cId], out id);
                    string orig = cOrig >= 0 ? row[cOrig] : "";
                    string gameName;
                    string zh = gameNames != null && gameNames.TryGetValue(id, out gameName) ? gameName
                        : cZh >= 0 ? row[cZh].Trim() : "";
                    var info = new SkillInfo
                    {
                        Id = id,
                        ZhName = zh,
                        EnName = row[cWikiEn].Length > 0 ? row[cWikiEn] : orig,
                        Level = lv,
                        CastSec = ParseSec(row[cCast]),
                        CooldownSec = ParseSec(row[cCd]),
                        DurationSec = ParseSec(row[cDur]),
                        Type = cType >= 0 ? row[cType] : ""
                    };
                    string possessCell = cPossess >= 0 ? row[cPossess].Trim() : "";
                    bool? possess = possessCell == "○" ? true : possessCell == "×" ? (bool?)false : null;

                    // 官網英文名與遊戲原文名都建索引；有官網時間資料的列優先。
                    db.Add(row[cWikiEn], lv, info);
                    db.Add(orig, lv, info);
                    // 遊戲顯示的名稱也建索引：遊戲快捷列（/useskill 名稱 等級）存的是這個名稱
                    db.Add(zh, lv, info);

                    // 依技能 ID 索引（副職業表用 ID 對應）
                    if (id != 0)
                    {
                        SkillEntry byId;
                        if (!db._byId.TryGetValue(id, out byId))
                            db._byId[id] = byId = new SkillEntry
                            {
                                Id = id, Type = info.Type, JpName = cJp >= 0 ? row[cJp].Trim() : "",
                                EnName = info.EnName, ZhName = zh, PossessUsable = possess
                            };
                        if (!byId.Levels.ContainsKey(lv)) byId.Levels[lv] = info;
                    }

                    // 依職業分組（只收官網有資料的技能）
                    string jobs = cJob >= 0 ? row[cJob] : "";
                    if (row[cWikiEn].Length == 0 || jobs.Length == 0) continue;
                    int jobLv;
                    int.TryParse(cJobLv >= 0 ? row[cJobLv] : "", out jobLv);
                    var slugs = new List<string>(jobs.Split(new[] { '、' }, StringSplitOptions.RemoveEmptyEntries));
                    slugs.Add(""); // 全部職業
                    foreach (string slug in slugs)
                    {
                        Dictionary<string, SkillEntry> map;
                        if (!entries.TryGetValue(slug, out map)) entries[slug] = map = new Dictionary<string, SkillEntry>();
                        string nk = NameKey(row[cWikiEn]);
                        SkillEntry e;
                        if (!map.TryGetValue(nk, out e))
                            map[nk] = e = new SkillEntry
                            {
                                Id = id, EnName = row[cWikiEn], ZhName = zh, JobLevel = jobLv, Type = info.Type,
                                JpName = cJp >= 0 ? row[cJp].Trim() : "", PossessUsable = possess
                            };
                        if (!e.Levels.ContainsKey(lv)) e.Levels[lv] = info;
                    }
                }
                foreach (var kv in entries)
                    db._byJob[kv.Key] = kv.Value.Values.Where(x => !x.IsPassive)
                        .OrderBy(x => x.JobLevel).ThenBy(x => x.Display, StringComparer.CurrentCulture).ToList();
                foreach (var line in Jobs.Lines())
                {
                    var seen = new HashSet<string>();
                    var list = new List<SkillEntry>();
                    foreach (string job in line.Value)
                    {
                        List<SkillEntry> own;
                        if (!db._byJob.TryGetValue(job, out own)) continue;
                        foreach (var e in own) if (seen.Add(NameKey(e.EnName))) list.Add(e);
                    }
                    db._byLine[line.Key] = list;
                }
            }
            return db;
        }

        private static string NameKey(string name)
        {
            string k = Key(name, 0);
            return k == null ? null : k.Substring(0, k.Length - 2);
        }

        private void Add(string name, int level, SkillInfo info)
        {
            string key = Key(name, level);
            if (key == null) return;
            SkillInfo existing;
            if (_byKey.TryGetValue(key, out existing) && HasTimes(existing) && !HasTimes(info)) return;
            if (existing != null && HasTimes(existing) && HasTimes(info)) return; // 保留第一筆
            _byKey[key] = info;
        }

        private static bool HasTimes(SkillInfo s)
        {
            return s.CastSec.HasValue || s.CooldownSec.HasValue || s.DurationSec.HasValue;
        }

        public SkillInfo Find(string enName, int level)
        {
            string key = Key(enName, level);
            SkillInfo info;
            return key != null && _byKey.TryGetValue(key, out info) ? info : null;
        }

        private static string Key(string name, int level)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var sb = new StringBuilder();
            foreach (char c in name.Normalize(NormalizationForm.FormKC).ToLowerInvariant())
                if (char.IsLetterOrDigit(c)) sb.Append(c);
            return sb.Length == 0 ? null : sb.ToString() + "#" + level.ToString(CultureInfo.InvariantCulture);
        }

        private static double? ParseSec(string s)
        {
            double v;
            return double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : (double?)null;
        }

        /// <summary>讀一列 CSV（支援雙引號、逗號與跳脫的雙引號）。</summary>
        private static List<string> ReadRow(TextReader r)
        {
            string line = r.ReadLine();
            if (line == null) return null;
            var cells = new List<string>();
            var cur = new StringBuilder();
            bool quoted = false;
            while (true)
            {
                for (int i = 0; i < line.Length; i++)
                {
                    char c = line[i];
                    if (quoted)
                    {
                        if (c == '"')
                        {
                            if (i + 1 < line.Length && line[i + 1] == '"') { cur.Append('"'); i++; }
                            else quoted = false;
                        }
                        else cur.Append(c);
                    }
                    else if (c == '"') quoted = true;
                    else if (c == ',') { cells.Add(cur.ToString()); cur.Clear(); }
                    else cur.Append(c);
                }
                if (!quoted) break;
                string next = r.ReadLine(); // 引號內換行
                if (next == null) break;
                cur.Append('\n');
                line = next;
            }
            cells.Add(cur.ToString());
            return cells;
        }
    }

    /// <summary>依技能資料建議「技能時間」與「延遲時間」。</summary>
    internal static class TimingAdvisor
    {
        public const int DelayBufferMs = 500;     // 延遲 = 詠唱 + 冷卻 + 緩衝
        public const int BuffMarginMs = 3000;     // 增益技在效果結束前多久重放
        public const int MinIntervalMs = 1000;
        public const int UnknownBuffIntervalMs = 60000; // 增益技能查不到持續時間時的保守預設

        /// <summary>
        /// 依技能表重新計算一個欄位的名稱與時間。
        /// 回傳 true 表示時間可信、可以直接啟用；false 表示查不到資料或需要人工確認（例如增益技能沒有持續時間）。
        /// </summary>
        public static bool Apply(SlotData d, SkillDb db)
        {
            if (string.IsNullOrEmpty(d.SkillName)) return false;
            SkillInfo info = db != null ? db.Find(d.SkillName, d.SkillLevel) : null;
            if (info == null)
            {
                d.SkillLabel = d.SkillName + " Lv" + d.SkillLevel + "（技能表查無資料）";
                return false;
            }
            d.SkillLabel = (info.ZhName.Length > 0 ? info.ZhName : d.SkillName) + " Lv" + d.SkillLevel;
            if (!info.CastSec.HasValue && !info.CooldownSec.HasValue && !info.DurationSec.HasValue)
            {
                d.SkillLabel += "（無官網時間）";
                return false;
            }
            d.DelayMs = SuggestDelayMs(info);
            if (info.IsBuff && !info.DurationSec.HasValue)
            {
                // 增益技能不知道效果多久：用冷卻時間會變成一直重放（開關型技能還會一直開開關關），改給保守值並要求確認。
                d.IntervalMs = UnknownBuffIntervalMs;
                d.SkillLabel += "（持續時間不明，請確認）";
                return false;
            }
            d.IntervalMs = SuggestIntervalMs(info);
            return true;
        }

        public static int SuggestIntervalMs(SkillInfo s)
        {
            int dur = ToMs(s.DurationSec);
            int interval;
            if (dur > 0)
                interval = dur > BuffMarginMs * 2 ? dur - BuffMarginMs : dur; // 有持續時間：效果快結束時再放
            else
                interval = 0;
            // 至少要等這次施放完全結束（詠唱＋施放後的硬直）
            interval = Math.Max(interval, SuggestDelayMs(s));
            return Math.Max(interval, MinIntervalMs);
        }

        /// <summary>
        /// 延遲時間 = 詠唱 + 冷卻 + 緩衝。官網的「冷卻」是施放後的硬直（ディレイ，全部 ≤ 10 秒、97% ≤ 3 秒），
        /// 這段時間內不能放任何技能；只算詠唱的話，下一個技能會在硬直中被按下而失效
        /// （例：火焰之心 詠唱 1 + 冷卻 1.5 秒，之後接武器增強，延遲只給 1.5 秒時武器增強放不出來）。
        /// </summary>
        public static int SuggestDelayMs(SkillInfo s)
        {
            return ToMs(s.CastSec) + ToMs(s.CooldownSec) + DelayBufferMs;
        }

        private static int ToMs(double? sec)
        {
            return sec.HasValue ? (int)Math.Round(sec.Value * 1000) : 0;
        }
    }
}
