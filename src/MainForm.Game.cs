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
        /// <summary>從正在執行的遊戲程序（視窗清單裡的視窗、或名為 eco 的程序）找出遊戲資料夾。</summary>
        private string DetectGameDir()
        {
            var pids = new List<int>();
            foreach (DataGridViewRow row in _grid.Rows)
            {
                var w = row.Tag as WindowItem;
                if (w != null) pids.Add((int)w.Pid);
            }
            foreach (var p in System.Diagnostics.Process.GetProcessesByName("eco")) pids.Add(p.Id);
            foreach (int pid in pids.Distinct())
            {
                try
                {
                    using (var p = System.Diagnostics.Process.GetProcessById(pid))
                    {
                        string dir = Path.GetDirectoryName(p.MainModule.FileName);
                        if (DualJobDb.LooksLikeGameDir(dir)) return dir;
                    }
                }
                catch (Exception) { /* 權限不足或程序已結束：試下一個 */ }
            }
            return null;
        }

        /// <summary>
        /// 確認已知道遊戲資料夾：先從正在執行的遊戲找，找不到時若 why 不是 null 就請使用者指定（why 是對話框開頭的說明）。
        /// </summary>
        private bool EnsureGameDir(string why)
        {
            if (DualJobDb.LooksLikeGameDir(_gameDir)) return true;
            string detected = DetectGameDir();
            if (detected != null)
            {
                _gameDir = detected;
                if (_current != null) SaveSettings(); // 啟動載入中不存檔，避免寫入不完整的設定
                return true;
            }
            if (why == null) return false;
            using (var dlg = new FolderBrowserDialog { Description = why + "請選擇遊戲資料夾（裡面有 eco.exe 與 data 資料夾）" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return false;
                if (!DualJobDb.LooksLikeGameDir(dlg.SelectedPath))
                {
                    MessageBox.Show(this, "這個資料夾裡找不到 data\\xls\\table.hed，請確認是遊戲安裝資料夾。", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
                _gameDir = dlg.SelectedPath;
                if (_current != null) SaveSettings();
            }
            return true;
        }

        /// <summary>下拉列出所有角色設定用過的帳號與 eco.ini 目前記住的帳號。</summary>
        private void FillAccountList()
        {
            string text = _cboAccount.Text;
            var ids = _store.All.Select(p => p.Account).ToList();
            if (DualJobDb.LooksLikeGameDir(_gameDir))
            {
                try { ids.Add(GameLogin.ReadLoginId(_gameDir)); } catch (Exception) { /* 讀不到就不列 */ }
            }
            _cboAccount.Items.Clear();
            foreach (string id in ids.Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                _cboAccount.Items.Add(id);
            _cboAccount.Text = text;
        }

        /// <summary>列出遊戲的快捷鍵設定並選取 bound（只用已知的遊戲資料夾，不在這裡偵測或詢問）。</summary>
        private void FillShortcutList(string bound)
        {
            _cboShortcut.Items.Clear();
            _cboShortcut.Items.Add(NoShortcut);
            object select = NoShortcut;
            if (DualJobDb.LooksLikeGameDir(_gameDir))
            {
                foreach (var set in GameShortcuts.LoadAll(_gameDir))
                {
                    _cboShortcut.Items.Add(set);
                    if (select == (object)NoShortcut && !string.IsNullOrEmpty(bound) && string.Equals(set.Name, bound, StringComparison.Ordinal))
                        select = set;
                }
            }
            if (!string.IsNullOrEmpty(bound) && select == (object)NoShortcut)
            {
                // 綁定的設定現在找不到（遊戲資料夾未知或在遊戲裡改了名稱）：保留綁定，顯示出來讓使用者知道
                select = bound + "（找不到）";
                _cboShortcut.Items.Add(select);
            }
            _cboShortcut.SelectedItem = select;
            bool ready = _cboShortcut.Items.Count > 1;
            _btnShortcutRead.Enabled = _btnShortcutWrite.Enabled = ready;
        }

        /// <summary>目前選的快捷鍵設定（重新從檔案讀，取得最新內容）；沒有選或讀不到時回傳 null 並說明原因。</summary>
        private ShortcutSet ChosenShortcutSet(out string error)
        {
            error = null;
            var set = _cboShortcut.SelectedItem as ShortcutSet;
            if (set == null)
            {
                error = _cboShortcut.SelectedItem == null || Convert.ToString(_cboShortcut.SelectedItem) == NoShortcut
                    ? "請先在「巨集」選擇要綁定的遊戲巨集。"
                    : "找不到綁定的巨集「" + _current.Shortcut + "」（可能在遊戲裡改了名稱或被清掉），請重新選擇。";
                return null;
            }
            try { return GameShortcuts.Load(set.File); }
            catch (Exception ex) { error = "讀取 " + Path.GetFileName(set.File) + " 失敗：" + ex.Message; return null; }
        }

        /// <summary>把遊戲快捷鍵三排（F 鍵、Alt+F 鍵、Ctrl+F 鍵）的技能讀進技能格。</summary>
        private void ImportShortcuts()
        {
            string error;
            var set = ChosenShortcutSet(out error);
            if (set == null) { MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (_db == null) { MessageBox.Show(this, "沒有載入技能表，無法對應技能。", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            EditorToProfile(_current);

            // 快捷鍵可能是在其他語系下存的（例如日文名稱）：預設語系查不到時，用各語系技能檔的「名稱 → ID」再查
            Dictionary<string, uint> otherNames = null;
            Func<string, int, SkillInfo> find = (name, lv) =>
            {
                SkillInfo hit = _db.Find(name, lv);
                if (hit != null) return hit;
                if (otherNames == null)
                {
                    otherNames = new Dictionary<string, uint>();
                    foreach (var c in GameLanguage.Choices().Where(c => c.Code.Length > 0 && c.Code != GameLanguage.Default))
                        foreach (var n in GameSkillNames.Load(_gameDir, c.Code))
                            if (!otherNames.ContainsKey(n.Value)) otherNames[n.Value] = n.Key;
                }
                uint id; SkillEntry e; SkillInfo byLv;
                return otherNames.TryGetValue(name, out id) && (e = _db.FindById(id)) != null && e.Levels.TryGetValue(lv, out byLv) ? byLv : null;
            };

            int changed = 0, same = 0;
            var unknown = new List<string>();
            var full = new List<string>();
            foreach (var kv in set.Codes.OrderBy(x => GameShortcuts.KeyOrder(x.Key)))
            {
                string name; int lv;
                if (!GameShortcuts.TryParseUseSkill(kv.Value, out name, out lv)) continue; // 道具、表情等其他指令不處理
                SkillInfo info = find(name, lv);
                if (info == null || string.IsNullOrEmpty(info.EnName)) { unknown.Add(kv.Key + " " + name); continue; }

                var slot = _current.Slots.FirstOrDefault(s => string.Equals(s.KeyName, kv.Key, StringComparison.OrdinalIgnoreCase));
                if (slot != null && SameSkill(slot.SkillName, info.EnName) && slot.SkillLevel == lv) { same++; continue; } // 已經一樣，保留自訂的時間
                if (slot == null)
                {
                    slot = _current.AddSlot();
                    if (slot == null) { full.Add(kv.Key); continue; }
                    slot.KeyName = kv.Key;
                }
                slot.SkillName = info.EnName;
                slot.SkillLevel = lv;
                slot.Mouse = false;
                slot.Enabled = TimingAdvisor.Apply(slot, _db);
                changed++;
            }
            ProfileToEditor(_current);

            var msg = new System.Text.StringBuilder(string.Format("已從巨集「{0}」匯入技能：更新 {1} 格，{2} 格原本就一樣。", set.Name, changed, same));
            if (unknown.Count > 0) msg.Append("\n技能表對應不到（請手動設定）：").Append(string.Join("、", unknown));
            if (full.Count > 0) msg.Append("\n技能格已滿 ").Append(Profile.MaxSlots).Append(" 格，沒有放進：").Append(string.Join("、", full));
            if (changed > 0) msg.Append("\n\n時間已依技能表帶入；時間欄變黃色的格子沒有自動啟用，請確認後再勾選。需要點擊的技能請自己勾「點擊」。");
            _lblHint.Text = string.Format("已從巨集「{0}」匯入 {1} 格技能。", set.Name, changed);
            MessageBox.Show(this, msg.ToString(), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>角色設定有綁定巨集，但遊戲資料夾裡已經找不到那個名稱。</summary>
        private bool BoundMacroMissing()
        {
            if (_current == null || string.IsNullOrEmpty(_current.Shortcut) || !DualJobDb.LooksLikeGameDir(_gameDir)) return false;
            return !GameShortcuts.LoadAll(_gameDir).Any(s => string.Equals(s.Name, _current.Shortcut, StringComparison.Ordinal));
        }

        /// <summary>「新增巨集」按鈕：新增一組空白巨集並綁定到目前的角色設定。</summary>
        private void NewMacro()
        {
            if (!EnsureGameDir("要新增遊戲巨集。")) return;
            EditorToProfile(_current);

            // 預設名稱用角色設定名稱；已經有同名巨集時加上編號
            string baseName = _current.Name.Length > GameShortcuts.MaxNameLength ? _current.Name.Substring(0, GameShortcuts.MaxNameLength) : _current.Name;
            string suggestion = baseName;
            for (int i = 2; i < 100 && GameShortcuts.ValidateNewName(_gameDir, suggestion) != null; i++)
            {
                string n = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                suggestion = (baseName.Length + n.Length > GameShortcuts.MaxNameLength ? baseName.Substring(0, GameShortcuts.MaxNameLength - n.Length) : baseName) + n;
            }

            string name;
            using (var dlg = new PromptDialog("新增巨集", "巨集名稱（遊戲裡顯示的名稱）：", suggestion, n => GameShortcuts.ValidateNewName(_gameDir, n)))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                name = dlg.Value;
            }
            try
            {
                var set = GameShortcuts.Create(_gameDir, name);
                _current.Shortcut = set.Name;
                FillShortcutList(set.Name);
                SaveSettings();
                _lblStatus.Text = "已新增巨集「" + set.Name + "」並綁定";
                string msg = "已新增巨集「" + set.Name + "」（" + Path.GetFileName(set.File) + "），並綁定到角色設定「" + _current.Name + "」。\n\n" +
                    "技能快捷鍵目前是空的：按「技能寫入巨集」或「用這個帳號開遊戲」時會把技能格寫進去。\n" +
                    "新巨集要在遊戲裡指定給角色才會使用。";
                if (System.Diagnostics.Process.GetProcessesByName("eco").Length > 0)
                    msg += "\n\n遊戲正在執行：已開著的遊戲可能要重開才看得到這組巨集。";
                MessageBox.Show(this, msg, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "新增巨集失敗：" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>「技能寫入巨集」按鈕：把目前的技能格寫進角色設定選擇的巨集。</summary>
        private void WriteShortcutsNow()
        {
            EditorToProfile(_current);
            string summary = ExportShortcuts(false);
            if (summary == null) return;
            SaveSettings(); // 綁定的巨集一併存進角色設定
            _lblStatus.Text = summary;
        }

        /// <summary>
        /// 把技能格寫進綁定的遊戲快捷鍵（只換有選技能的格子，其他按鍵不動）。成功時回傳摘要。
        /// launching（開遊戲前自動寫入）：失敗時詢問要不要照樣開遊戲，要的話回傳說明、不要回傳 null。
        /// 否則（按「技能寫入巨集」）：結果用訊息視窗說明，失敗回傳 null。
        /// </summary>
        private string ExportShortcuts(bool launching)
        {
            string error;
            var set = ChosenShortcutSet(out error);
            if (set == null && BoundMacroMissing())
            {
                // 綁定的巨集不見了（例如官方更新清掉）：詢問要不要用同樣的名稱重建
                if (MessageBox.Show(this, "綁定的巨集「" + _current.Shortcut + "」找不到了（可能被官方更新或遊戲清掉）。\n\n" +
                        "要用同樣的名稱重新建立一組，再把技能寫進去嗎？", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    try
                    {
                        set = GameShortcuts.Create(_gameDir, _current.Shortcut);
                        FillShortcutList(set.Name);
                    }
                    catch (Exception ex) { return ExportFailed("重建巨集失敗：" + ex.Message, launching); }
                }
            }
            if (set == null) return ExportFailed(error, launching);
            if (_db == null) return ExportFailed("沒有載入技能表，無法寫入遊戲巨集。", launching);

            // 快捷鍵裡的技能名稱要和遊戲啟動時的語系一致：有指定語系就用它，否則沿用遊戲目前的語系
            string lang = !string.IsNullOrEmpty(_current.Language) ? _current.Language : SafeCurrentLanguage();
            var names = GameSkillNames.Load(_gameDir, lang);
            if (names.Count == 0)
                return ExportFailed("讀不到遊戲（" + GameLanguage.LabelOf(lang) + "）的技能名稱檔，無法寫入遊戲巨集。", launching);

            var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var notKey = new List<string>();
            var unknown = new List<string>();
            foreach (var d in _current.Slots)
            {
                if (string.IsNullOrEmpty(d.SkillName)) continue; // 手動設定的格子（道具等）不動遊戲那邊
                if (!GameShortcuts.IsShortcutKey(d.KeyName)) { notKey.Add(d.KeyName); continue; }
                SkillInfo info = _db.Find(d.SkillName, d.SkillLevel);
                string gameName;
                if (info == null || !names.TryGetValue(info.Id, out gameName)) { unknown.Add(d.KeyName + " " + d.SkillName); continue; }
                updates[d.KeyName] = GameShortcuts.UseSkillCommand(gameName, d.SkillLevel);
            }
            try { GameShortcuts.Write(set.File, updates); }
            catch (Exception ex) { return ExportFailed("寫入 " + Path.GetFileName(set.File) + " 失敗：" + ex.Message, launching); }

            string summary = string.Format("已將 {1} 格技能寫入巨集「{0}」", set.Name, updates.Count);
            var skipped = notKey.Concat(unknown).ToList();
            if (skipped.Count > 0)
            {
                summary += "，" + skipped.Count + " 格沒寫入";
                _lblHint.Text = "寫入巨集時略過：" + string.Join("、", skipped) +
                    "（按鍵不是 F1～F12，或找不到遊戲裡的技能名稱）。";
            }
            if (!launching)
            {
                var msg = new System.Text.StringBuilder(summary + "（技能名稱：" + GameLanguage.LabelOf(lang) + "）。");
                if (notKey.Count > 0) msg.Append("\n\n按鍵不是 F1～F12，沒寫入：").Append(string.Join("、", notKey.Distinct()));
                if (unknown.Count > 0) msg.Append("\n\n找不到遊戲裡的技能名稱，沒寫入：").Append(string.Join("、", unknown));
                if (System.Diagnostics.Process.GetProcessesByName("eco").Length > 0)
                    msg.Append("\n\n遊戲正在執行：已開著的遊戲要重開才會讀到；如果它正在用這組巨集，關閉時會把它記得的快捷鍵寫回，蓋掉這次寫入。");
                MessageBox.Show(this, msg.ToString(), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return summary;
        }

        private string SafeCurrentLanguage()
        {
            try { return GameLanguage.Read(_gameDir); }
            catch (Exception) { return GameLanguage.Default; }
        }

        private string ExportFailed(string error, bool launching)
        {
            if (!launching)
            {
                MessageBox.Show(this, "沒有寫入巨集：" + error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }
            return MessageBox.Show(this, "巨集沒有寫入：" + error + "\n\n還是要開遊戲嗎？", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes ? "巨集未寫入" : null;
        }

        /// <summary>把這個角色設定的帳號寫進 eco.ini（有綁定快捷鍵時一併寫入），再開啟遊戲啟動器。</summary>
        private void LaunchGame()
        {
            string id = _cboAccount.Text.Trim();
            if (id.Length == 0)
            {
                MessageBox.Show(this, "請先在「帳號」欄填入這個角色登入用的帳號。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                _cboAccount.Focus();
                return;
            }
            if (!EnsureGameDir("要開啟遊戲啟動器。")) return;
            try
            {
                string extra = "";
                GameLogin.WriteLoginId(_gameDir, id);
                SaveSettings(); // 順便把帳號、語系與巨集綁定存進角色設定
                if (!string.IsNullOrEmpty(_current.Language))
                {
                    GameLanguage.Write(_gameDir, _current.Language);
                    extra += "，語系 " + GameLanguage.LabelOf(_current.Language);
                }
                if (!string.IsNullOrEmpty(_current.Shortcut))
                {
                    if (!(_cboShortcut.SelectedItem is ShortcutSet)) FillShortcutList(_current.Shortcut); // 遊戲資料夾可能是剛剛才找到
                    string result = ExportShortcuts(true);
                    if (result == null) return; // 寫入失敗且使用者選擇不開遊戲
                    extra += "，" + result;
                    // 讓選角畫面第 N 個角色使用綁定的巨集（巨集存在時才指定，避免指到不存在的名稱）
                    if (_current.CharSlot >= 1 && GameShortcuts.LoadAll(_gameDir).Any(s => s.Name == _current.Shortcut))
                    {
                        GameLogin.WriteCharacterMacro(_gameDir, _current.CharSlot, _current.Shortcut);
                        extra += "，第 " + _current.CharSlot + " 個角色使用此巨集";
                    }
                }
                // 選角畫面直接選在這個角色（不管有沒有綁定巨集）
                if (_current.CharSlot >= 1)
                {
                    GameLogin.WriteSelectedCharacter(_gameDir, _current.CharSlot);
                    extra += "，選角預設第 " + _current.CharSlot + " 個";
                }
                GameLogin.StartLauncher(_gameDir);
                _lblStatus.Text = "已用帳號 " + id + " 開啟遊戲啟動器" + extra;
            }
            catch (System.ComponentModel.Win32Exception) { _lblStatus.Text = "已取消開啟遊戲啟動器"; } // UAC 按了取消
            catch (Exception ex)
            {
                MessageBox.Show(this, "開啟遊戲失敗：" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>載入遊戲裡的副職業表；需要遊戲資料夾，必要時詢問使用者。</summary>
        private bool EnsureDualJobData(bool prompt)
        {
            if (_dj != null) return true;
            if (!EnsureGameDir(prompt ? "副職業的可用技能要從遊戲資料讀取。" : null)) return false;
            LoadIcons();
            // 遊戲資料夾是現在才找到的：重新載入技能表，讓技能名稱改用遊戲裡的名稱
            if (_db != null && !_dbHasGameNames) LoadSkillDb();
            try
            {
                _dj = DualJobDb.Load(_gameDir);
                return true;
            }
            catch (Exception ex)
            {
                if (prompt) MessageBox.Show(this, "讀取副職業表失敗：" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }
    }
}
