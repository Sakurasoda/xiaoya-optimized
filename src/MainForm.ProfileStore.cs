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
        private void NewProfile(bool copy)
        {
            EditorToProfile(_current);
            string suggestion = copy ? _current.Name + "-複製" : "新角色";
            using (var dlg = new PromptDialog(copy ? "複製角色設定" : "新增角色設定", "角色設定名稱：", suggestion, n => _store.Validate(n, null)))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                var p = copy ? _current.Clone(dlg.Value) : new Profile(dlg.Value);
                _store.Add(p);
                RefreshProfileCombo(p);
            }
        }

        private void RenameProfile()
        {
            if (_current.Name == ProfileStore.DefaultName) return;
            EditorToProfile(_current);
            string oldName = _current.Name;
            using (var dlg = new PromptDialog("重新命名角色設定", "新名稱：", oldName, n => _store.Validate(n, _current)))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string newName = dlg.Value;
                // 先記下哪些視窗用的是舊名稱，改名後再指回新名稱。
                var rows = _grid.Rows.Cast<DataGridViewRow>()
                    .Where(r => Convert.ToString(r.Cells[_colProfile.Index].Value) == oldName).ToList();
                _store.Rename(_current, newName);
                foreach (string t in _assignByTitle.Keys.ToList())
                    if (_assignByTitle[t] == oldName) _assignByTitle[t] = newName;
                RefreshProfileCombo(_current);
                foreach (var r in rows) r.Cells[_colProfile.Index].Value = newName;
            }
        }

        private void DeleteProfile()
        {
            if (_current.Name == ProfileStore.DefaultName) return;
            if (MessageBox.Show(this, "確定要刪除角色設定「" + _current.Name + "」嗎？\n使用這個設定的視窗會改回「" + ProfileStore.DefaultName + "」。",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            var victim = _current;
            _store.Delete(victim);
            foreach (string t in _assignByTitle.Keys.ToList())
                if (_assignByTitle[t] == victim.Name) _assignByTitle.Remove(t);
            _current = _store.Find(ProfileStore.DefaultName);
            ProfileToEditor(_current);
            RefreshProfileCombo(_current);
        }

        /// <summary>隨程式發布的技能時間表（官網的時間資料，不含遊戲文字）。</summary>
        public const string SkillTableFile = "技能時間表.csv";

        /// <summary>
        /// 載入 exe 旁邊的「技能時間表.csv」（找不到時用本機自己產生的完整「技能表.csv」）。
        /// 技能名稱從遊戲資料夾的 effect.ssp 讀取，所以有裝中文化的人會看到中文。
        /// </summary>
        private void LoadSkillDb()
        {
            _db = null;
            string path = new[]
            {
                Path.Combine(_baseDir, SkillTableFile),
                Path.Combine(_baseDir, "技能表.csv"),
                Path.GetFullPath(Path.Combine(_baseDir, @"..\data\" + SkillTableFile))
            }.FirstOrDefault(File.Exists);
            if (path == null) return;
            var names = GameSkillNames.Load(_gameDir);
            _dbHasGameNames = names.Count > 0;
            try { _db = SkillDb.Load(path, names); }
            catch (Exception ex) { _lblStatus.Text = "技能表讀取失敗：" + ex.Message; }
        }

        /// <summary>技能名稱是否已經從遊戲資料夾讀到（沒有的話只能顯示英文名）。</summary>
        private bool _dbHasGameNames;

        private static void SelectKey(ComboBox combo, string name)
        {
            foreach (object o in combo.Items)
            {
                if (string.Equals(o.ToString(), name, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedItem = o;
                    return;
                }
            }
            combo.SelectedIndex = -1; // 舊版的數字鍵、英文鍵等已不支援：留空讓使用者重選
        }

        private static decimal Clamp(NumericUpDown n, int v)
        {
            return Math.Max(n.Minimum, Math.Min(n.Maximum, v));
        }

    }
}
