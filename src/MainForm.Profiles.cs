using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace XiaoYaOpt
{
    internal sealed partial class MainForm
    {
        // =====================================================================
        // 角色設定
        // =====================================================================

        private void RefreshProfileCombo(Profile select)
        {
            _loadingEditor = true;
            _cboProfile.Items.Clear();
            foreach (var p in _store.All) _cboProfile.Items.Add(p.Name);
            _loadingEditor = false;
            _cboProfile.SelectedItem = select.Name;
            RefreshProfileColumn();
            _btnDelete.Enabled = _btnRename.Enabled = _current != null && _current.Name != ProfileStore.DefaultName;
        }

        private void OnProfileSelected(object sender, EventArgs e)
        {
            if (_loadingEditor) return;
            var p = _store.Find(Convert.ToString(_cboProfile.SelectedItem));
            if (p == null || p == _current) return;
            if (_current != null) EditorToProfile(_current);
            _current = p;
            ProfileToEditor(_current);
            _btnDelete.Enabled = _btnRename.Enabled = p.Name != ProfileStore.DefaultName;
        }

        private void ProfileToEditor(Profile p)
        {
            _loadingEditor = true;
            SelectJob(_cboJob, p.Job);
            SelectJob(_cboSubJob, p.SubJob);
            _chkPossess.Checked = p.PossessOnly;
            _cboAccount.Text = p.Account ?? "";
            _cboLanguage.SelectedItem = _cboLanguage.Items.Cast<GameLanguage.Choice>().FirstOrDefault(c => c.Code == (p.Language ?? ""))
                ?? _cboLanguage.Items[0];
            FillShortcutList(p.Shortcut);
            _cboCharSlot.SelectedIndex = Math.Max(0, Math.Min(4, p.CharSlot));
            _chkPossess.Enabled = _db != null;
            _cboJob.Enabled = _cboSubJob.Enabled = _db != null;
            _slotPanel.SuspendLayout();
            for (int i = 0; i < MaxRows; i++)
            {
                bool used = i < p.Slots.Count;
                foreach (Control c in RowControls(i)) c.Visible = used;
                if (!used) continue;
                var d = p.Slots[i];
                _chkEnabled[i].Checked = d.Enabled;
                SelectKey(_cboKey[i], d.KeyName);
                PopulateSkillCombo(i, p, d);
                _numInterval[i].Value = Clamp(_numInterval[i], d.IntervalMs);
                _numInterval[i].BackColor = SystemColors.Window;
                _chkMouse[i].Checked = d.Mouse;
                _numDelay[i].Value = Clamp(_numDelay[i], d.DelayMs);
                _btnDel[i].Enabled = p.Slots.Count > Profile.MinSlots;
            }
            _slotPanel.ResumeLayout();
            _btnAddSlot.Enabled = p.Slots.Count < Profile.MaxSlots;
            _lblSlotCount.Text = string.Format("共 {0} 格（{1}～{2} 格）", p.Slots.Count, Profile.MinSlots, Profile.MaxSlots);
            _lblHint.Text = _db == null
                ? "找不到技能時間表：請確認 " + SkillTableFile + " 和 XiaoYaOpt.exe 放在同一個資料夾，再重新開啟。"
                : !_dbHasGameNames
                ? "找不到遊戲資料夾，技能名稱先顯示英文：請先開啟遊戲再重新開啟小雅（選副職業時也可以直接指定遊戲資料夾）。"
                : "選好職業後，在「技能」欄挑選技能與等級，技能時間和延遲時間會自動帶入（仍可手動修改）。";
            var badKeys = p.Slots.Select((d, i) => new { d, i }).Where(x => !_keyByName.ContainsKey(x.d.KeyName ?? "")).ToList();
            if (badKeys.Count > 0)
                _lblHint.Text = "第 " + string.Join("、", badKeys.Select(x => (x.i + 1).ToString())) + " 格的按鍵（" +
                    string.Join("、", badKeys.Select(x => x.d.KeyName).Distinct()) + "）遊戲快捷列沒有，不會施放：請改選 F1～F12（可加 Alt／Ctrl）。";
            _loadingEditor = false;
        }

        private Control[] RowControls(int i)
        {
            return new Control[] { _chkEnabled[i], _cboKey[i], _cboSkill[i], _cboLv[i], _numInterval[i], _chkMouse[i], _numDelay[i], _btnDel[i] };
        }

        private void AddSlot()
        {
            EditorToProfile(_current);
            var d = _current.AddSlot();
            if (d == null) return;
            ProfileToEditor(_current);
            int i = _current.Slots.Count - 1;
            _slotPanel.ScrollControlIntoView(_btnDel[i]);
            _cboSkill[i].Focus();
            _lblHint.Text = string.Format("已新增第 {0} 格（按鍵 {1}），請選擇技能。", i + 1, d.KeyName);
        }

        private void RemoveSlot(int i)
        {
            if (_current.Slots.Count <= Profile.MinSlots) return;
            EditorToProfile(_current);
            var d = _current.Slots[i];
            string what = string.IsNullOrEmpty(d.SkillLabel) ? d.KeyName : d.KeyName + " " + d.SkillLabel;
            _current.Slots.RemoveAt(i);
            ProfileToEditor(_current);
            _lblHint.Text = string.Format("已刪除第 {0} 格（{1}）。", i + 1, what);
        }

        private void EditorToProfile(Profile p)
        {
            p.Account = _cboAccount.Text.Trim();
            var lang = _cboLanguage.SelectedItem as GameLanguage.Choice;
            p.Language = lang != null ? lang.Code : "";
            p.CharSlot = Math.Max(0, _cboCharSlot.SelectedIndex);
            var chosenSet = _cboShortcut.SelectedItem as ShortcutSet;
            if (chosenSet != null) p.Shortcut = chosenSet.Name;
            else if (Convert.ToString(_cboShortcut.SelectedItem) == NoShortcut) p.Shortcut = "";
            // 其他情況（找不到遊戲資料夾、清單是空的）保留原本的綁定
            for (int i = 0; i < p.Slots.Count; i++)
            {
                var d = p.Slots[i];
                d.Enabled = _chkEnabled[i].Checked;
                if (_cboKey[i].SelectedItem != null) d.KeyName = _cboKey[i].SelectedItem.ToString(); // 沒選（舊設定的按鍵已不支援）時保留原值，該格不會施放
                d.IntervalMs = (int)_numInterval[i].Value;
                d.Mouse = _chkMouse[i].Checked;
                d.DelayMs = (int)_numDelay[i].Value;
                var entry = ChosenEntry(i);
                if (entry == null)
                {
                    d.SkillName = ""; d.SkillLevel = 0; d.SkillLabel = "";
                }
                else
                {
                    int lv = _cboLv[i].SelectedItem is int ? (int)_cboLv[i].SelectedItem : d.SkillLevel;
                    d.SkillName = entry.EnName; d.SkillLevel = lv; d.SkillLabel = entry.Display + " Lv" + lv;
                }
            }
        }

        private static void SelectJob(ComboBox combo, string slug)
        {
            foreach (JobInfo j in combo.Items)
                if (j.Slug == (slug ?? "")) { combo.SelectedItem = j; return; }
            combo.SelectedIndex = 0;
        }

        private SkillEntry ChosenEntry(int i)
        {
            var c = _cboSkill[i].SelectedItem as SkillChoice;
            return c != null ? c.Entry : null;
        }

        /// <summary>
        /// 主職業與副職業可選的技能（主職業在前；兩邊都有的技能只列一次，算主職業）。
        /// 副職業技能來自遊戲的 dualjob_skill_learn.csv：只列體系內學得到的技能，等級上限也依表格（與副職業等級）限制。
        /// </summary>
        private List<SkillChoice> ChoicesFor(Profile p, bool applyPossessFilter = true)
        {
            var list = ChoicesForJobs(p);
            if (applyPossessFilter && p.PossessOnly) list = list.Where(c => _possess.IsUsable(c.Entry)).ToList();
            return list;
        }

        private List<SkillChoice> ChoicesForJobs(Profile p)
        {
            var list = new List<SkillChoice>();
            if (_db == null) return list;
            var seen = new HashSet<string>();
            foreach (var e in _db.SkillsOf(p.Job))
                if (seen.Add(Normalize(e.EnName))) list.Add(new SkillChoice { Entry = e });
            int system;
            if (_dj != null && int.TryParse(p.SubJob, out system))
            {
                foreach (var s in _dj.SkillsOf(system))
                {
                    int max = s.MaxSkillLevel(p.SubJobLevel);
                    if (max == 0) continue;
                    var e = _db.FindById(s.SkillId);
                    if (e == null || e.IsPassive) continue;
                    if (seen.Add(Normalize(e.EnName))) list.Add(new SkillChoice { Entry = e, Sub = true, MaxLevel = max });
                }
            }
            return list;
        }

        /// <summary>技能下拉：「手動設定」＋主／副職業的技能。角色設定裡已有、但不在清單中的技能也會保留。</summary>
        private void PopulateSkillCombo(int i, Profile p, SlotData d)
        {
            var combo = _cboSkill[i];
            combo.BeginUpdate();
            combo.Items.Clear();
            combo.Items.Add(ManualItem);
            SkillChoice selected = null;
            foreach (var c in ChoicesFor(p))
            {
                combo.Items.Add(c);
                if (selected == null && !string.IsNullOrEmpty(d.SkillName) && SameSkill(c.Entry.EnName, d.SkillName)) selected = c;
            }
            if (selected == null && !string.IsNullOrEmpty(d.SkillName))
            {
                SkillEntry other = _db != null ? _db.SkillsOf(Jobs.AllSlug).FirstOrDefault(e => SameSkill(e.EnName, d.SkillName)) : null;
                // 技能表沒有這個技能（或未載入技能表）：保留成一個只有名稱的項目，避免資料遺失。
                if (other == null) other = new SkillEntry { EnName = d.SkillName, ZhName = d.SkillLabel.Length > 0 ? d.SkillLabel : d.SkillName };
                selected = new SkillChoice { Entry = other };
                combo.Items.Insert(1, selected);
            }
            combo.SelectedItem = selected != null ? (object)selected : ManualItem;
            combo.EndUpdate();
            PopulateLevelCombo(i, selected, d.SkillLevel);
        }

        private void PopulateLevelCombo(int i, SkillChoice choice, int level)
        {
            var combo = _cboLv[i];
            combo.Items.Clear();
            combo.Enabled = choice != null;
            if (choice == null) return;
            var entry = choice.Entry;
            foreach (int lv in entry.Levels.Keys)
                if (choice.MaxLevel == 0 || lv <= choice.MaxLevel) combo.Items.Add(lv);
            if (combo.Items.Count == 0 && choice.MaxLevel > 0)
                for (int lv = 1; lv <= choice.MaxLevel; lv++) combo.Items.Add(lv);
            if (combo.Items.Count == 0 && level > 0) combo.Items.Add(level);
            if (combo.Items.Count == 0) return;
            if (combo.Items.Contains(level)) combo.SelectedItem = level;
            else combo.SelectedIndex = combo.Items.Count - 1; // 預設最高等級
        }

        private static bool SameSkill(string a, string b)
        {
            return string.Equals(Normalize(a), Normalize(b), StringComparison.Ordinal);
        }

        private static string Normalize(string s)
        {
            return new string((s ?? "").Normalize(System.Text.NormalizationForm.FormKC).ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        }

        private void OnSkillChanged(int i)
        {
            if (_loadingEditor) return;
            _loadingEditor = true;
            var choice = _cboSkill[i].SelectedItem as SkillChoice;
            var entry = choice != null ? choice.Entry : null;
            PopulateLevelCombo(i, choice, int.MaxValue); // 預設可選的最高等級
            _loadingEditor = false;
            if (entry == null)
            {
                _numInterval[i].BackColor = SystemColors.Window;
                _lblHint.Text = string.Format("第 {0} 格改為手動設定：請自行填寫按鍵、技能時間與延遲時間。", i + 1);
                return;
            }
            ApplyChosenSkill(i);
        }

        private void OnLevelChanged(int i)
        {
            if (_loadingEditor) return;
            ApplyChosenSkill(i);
        }

        /// <summary>依選到的技能與等級，自動帶入技能時間與延遲時間。</summary>
        private void ApplyChosenSkill(int i)
        {
            var entry = ChosenEntry(i);
            if (entry == null || !(_cboLv[i].SelectedItem is int)) return;
            int lv = (int)_cboLv[i].SelectedItem;
            var temp = new SlotData { SkillName = entry.EnName, SkillLevel = lv, IntervalMs = (int)_numInterval[i].Value, DelayMs = (int)_numDelay[i].Value };
            bool ok = TimingAdvisor.Apply(temp, _db);
            _numInterval[i].Value = Clamp(_numInterval[i], temp.IntervalMs);
            _numDelay[i].Value = Clamp(_numDelay[i], temp.DelayMs);
            _chkEnabled[i].Checked = ok;
            _numInterval[i].BackColor = ok ? SystemColors.Window : Color.LightYellow;

            SkillInfo info;
            entry.Levels.TryGetValue(lv, out info);
            string times = info == null ? "技能表沒有這個等級的資料"
                : string.Format("詠唱 {0}、冷卻 {1}、持續 {2}", Sec(info.CastSec), Sec(info.CooldownSec), Sec(info.DurationSec));
            _lblHint.Text = string.Format("第 {0} 格 {1} Lv{2}：{3}。{4}", i + 1, entry.Display, lv, times,
                ok ? string.Format("已帶入技能時間 {0:N1} 秒、延遲 {1:N1} 秒。", temp.IntervalMs / 1000.0, temp.DelayMs / 1000.0)
                   : "時間無法可靠推算（黃色欄位），請確認技能時間後再勾選啟用。");
        }

        private static string Sec(double? v)
        {
            return v.HasValue ? v.Value.ToString("0.##") + " 秒" : "—";
        }

        private void OnJobChanged(object sender, EventArgs e)
        {
            if (_loadingEditor || _current == null) return;
            EditorToProfile(_current);
            var job = (JobInfo)_cboJob.SelectedItem;
            var sub = (JobInfo)_cboSubJob.SelectedItem;
            _current.Job = job.Slug;
            _current.SubJob = sub != null ? sub.Slug : "";
            _current.SubJobLevel = 0; // 副職業等級欄位已移除：一律列出副職業學得到的全部技能與等級
            if (_current.SubJob.Length > 0 && _dj == null && !EnsureDualJobData(true))
            {
                // 讀不到副職業表：不套用副職業，避免列出錯誤的技能。
                _current.SubJob = "";
                ProfileToEditor(_current);
                _lblHint.Text = "沒有載入副職業表（需要遊戲資料夾），所以先不套用副職業。";
                return;
            }
            // 換職業不清除已選的技能（只是清單換了）：不在新清單裡的技能照樣保留在原格子，設定不會遺失。
            var choices = ChoicesFor(_current);
            int kept = 0;
            if (_db != null)
            {
                var names = new HashSet<string>(ChoicesFor(_current, false).Select(x => Normalize(x.Entry.EnName)));
                kept = _current.Slots.Count(d => !string.IsNullOrEmpty(d.SkillName) && !names.Contains(Normalize(d.SkillName)));
            }
            var levelsBefore = _current.Slots.Select(d => d.SkillLevel).ToArray();
            ProfileToEditor(_current);
            // 副職業等級調低時，超過上限的技能等級會在下拉中降到可用的最高等級；重新計算這些格的時間。
            int lowered = 0;
            for (int i = 0; i < _current.Slots.Count; i++)
            {
                if (ChosenEntry(i) == null || !(_cboLv[i].SelectedItem is int)) continue;
                if ((int)_cboLv[i].SelectedItem == levelsBefore[i]) continue;
                ApplyChosenSkill(i);
                lowered++;
            }
            if (lowered > 0) EditorToProfile(_current);
            int mainCount = choices.Count(c => !c.Sub), subCount = choices.Count(c => c.Sub);
            string what = _current.SubJob.Length > 0
                ? string.Format("{0}＋{1}{2}：可選 {3} 個技能（主 {4}、［副］{5}）",
                    job.Display, ((JobInfo)_cboSubJob.SelectedItem).Display,
                    _current.SubJobLevel > 0 ? " Lv" + _current.SubJobLevel : "", choices.Count, mainCount, subCount)
                : string.Format("{0}：可選 {1} 個技能", job.Display, mainCount);
            _lblHint.Text = what + "。"
                + (kept > 0 ? string.Format("{0} 格的技能不屬於目前的職業，已保留原設定。", kept) : "")
                + (lowered > 0 ? string.Format("{0} 格技能等級超過副職業上限，已降級並重算時間。", lowered) : "");
        }

        /// <summary>從遊戲資料夾載入技能圖示（只載入索引，圖示用到時才解碼）。</summary>
        private void LoadIcons()
        {
            if (_icons != null || !DualJobDb.LooksLikeGameDir(_gameDir)) return;
            try { _icons = SkillIcons.Load(_gameDir); }
            catch (Exception) { _icons = null; }
            if (_icons != null) foreach (var c in _cboSkill) c.Invalidate();
        }

        /// <summary>技能下拉：左邊畫技能圖示，右邊是名稱。</summary>
        private void DrawSkillItem(object sender, DrawItemEventArgs e)
        {
            e.DrawBackground();
            if (e.Index < 0) return;
            var combo = (ComboBox)sender;
            object item = combo.Items[e.Index];
            var choice = item as SkillChoice;
            int x = e.Bounds.Left + 2;
            Image icon = choice != null && _icons != null ? _icons.Get(choice.Entry.Id) : null;
            if (icon != null)
            {
                e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                int size = Math.Min(18, e.Bounds.Height - 2);
                e.Graphics.DrawImage(icon, new Rectangle(x, e.Bounds.Top + (e.Bounds.Height - size) / 2, size, size));
            }
            x += 22;
            bool selected = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
            Color fore = selected ? SystemColors.HighlightText : (choice == null ? Color.DimGray : SystemColors.ControlText);
            int right = e.Bounds.Right;
            if (choice != null && _possess.IsUsable(choice.Entry))
            {
                // 憑依時可用：右側標「憑」；手動標記的加「＊」
                string mark = _possess.OverrideState(choice.Entry) == 1 ? "憑＊" : "憑";
                Size sz = TextRenderer.MeasureText(mark, e.Font);
                right -= sz.Width + 2;
                TextRenderer.DrawText(e.Graphics, mark, e.Font, new Rectangle(right, e.Bounds.Top, sz.Width + 2, e.Bounds.Height),
                    selected ? SystemColors.HighlightText : Color.SeaGreen, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            TextRenderer.DrawText(e.Graphics, item.ToString(), e.Font,
                new Rectangle(x, e.Bounds.Top, right - x, e.Bounds.Height), fore,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            e.DrawFocusRectangle();
        }

        private void OnPossessFilterChanged()
        {
            if (_loadingEditor || _current == null) return;
            EditorToProfile(_current);
            _current.PossessOnly = _chkPossess.Checked;
            ProfileToEditor(_current);
            int shown = ChoicesFor(_current).Count, all = ChoicesFor(_current, false).Count;
            _lblHint.Text = _current.PossessOnly
                ? string.Format("只顯示憑依時可用的技能：{0}／{1} 個（依技能類型推估；不準時在技能欄按右鍵修正）。已選的技能不會被清除。", shown, all)
                : string.Format("顯示全部技能：{0} 個。", all);
        }

        /// <summary>右鍵選單：手動修正某個技能「憑依時可否使用」（所有角色設定共用）。</summary>
        private void SetPossessOverride(bool? usable)
        {
            if (_menuSlot < 0) return;
            var entry = ChosenEntry(_menuSlot);
            if (entry == null) return;
            _possess.SetOverride(entry, usable);
            EditorToProfile(_current);
            ProfileToEditor(_current);
            _lblHint.Text = string.Format("「{0}」憑依時{1}。", entry.Display,
                usable.HasValue ? (usable.Value ? "可用（手動標記）" : "不可用（手動標記）")
                                : "恢復自動判斷：" + (Possession.Guess(entry) ? "可用" : "不可用"));
            SaveSettings();
        }
    }
}
