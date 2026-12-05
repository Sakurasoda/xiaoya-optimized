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
        // 開始 / 停止
        // =====================================================================

        private void StartRun()
        {
            if (_scheduler != null) return;
            _grid.EndEdit();
            EditorToProfile(_current);

            var targets = new List<KeyValuePair<IntPtr, SlotConfig[]>>();
            var noSkill = new List<string>();
            foreach (DataGridViewRow row in _grid.Rows)
            {
                if (!Convert.ToBoolean(row.Cells[_colUse.Index].Value)) continue;
                var w = (WindowItem)row.Tag;
                var p = _store.Find(Convert.ToString(row.Cells[_colProfile.Index].Value)) ?? _store.Find(ProfileStore.DefaultName);
                SlotConfig[] slots = ToSlotConfigs(p);
                if (!slots.Any(s => s.Enabled)) { noSkill.Add(p.Name); continue; }
                targets.Add(new KeyValuePair<IntPtr, SlotConfig[]>(w.Hwnd, slots));
            }
            if (targets.Count == 0)
            {
                MessageBox.Show(this, noSkill.Count > 0
                    ? "勾選的視窗使用的角色設定都沒有啟用任何技能：" + string.Join("、", noSkill.Distinct())
                    : "請先勾選至少一個遊戲視窗。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (noSkill.Count > 0)
            {
                if (MessageBox.Show(this, "下列角色設定沒有啟用任何技能，使用它們的視窗會被略過：\n" + string.Join("、", noSkill.Distinct()) + "\n\n要繼續嗎？",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            }

            _activeWindows = targets.Count;
            _scheduler = new Scheduler(ReadRunConfig(), targets);
            _scheduler.WindowLost += h => BeginInvoke((Action)delegate
            {
                _activeWindows--;
                _lblStatus.Text = string.Format("視窗 0x{0:X8} 已關閉，已移除", h.ToInt64());
            });
            _scheduler.Finished += () => BeginInvoke((Action)delegate { StopRun("所有視窗都已關閉，自動停止"); });
            _scheduler.Start();
            SaveSettings();
            SetRunning(true);
            UpdateStatus();
        }

        private SlotConfig[] ToSlotConfigs(Profile p)
        {
            var result = new SlotConfig[p.Slots.Count];
            for (int i = 0; i < p.Slots.Count; i++)
            {
                var d = p.Slots[i];
                KeyItem key;
                bool known = _keyByName.TryGetValue(d.KeyName ?? "", out key);
                result[i] = new SlotConfig
                {
                    Enabled = d.Enabled && known,
                    VirtualKey = known ? key.Vk : 0,
                    Modifier = known ? key.Modifier : 0,
                    IntervalMs = d.IntervalMs,
                    Mouse = d.Mouse,
                    DelayMs = d.DelayMs
                };
            }
            return result;
        }

        private RunConfig ReadRunConfig()
        {
            return new RunConfig
            {
                StaggerMs = DefaultStaggerMs,
                SendCtrlT = _chkCtrlT.Checked,
                AlreadyInPhotoMode = new HashSet<IntPtr>(_photoOn)
            };
        }

        private void StopRun(string message)
        {
            if (_scheduler != null)
            {
                _scheduler.Stop();
                _scheduler = null;
            }
            SetRunning(false);
            _lblStatus.Text = message;
        }

        private void SetRunning(bool running)
        {
            _btnStart.Enabled = !running;
            _btnStop.Enabled = running;
            _btnRefresh.Enabled = !running;
            _btnPhoto.Enabled = !running; // 執行中由排程管拍照模式，手動切會讓停止時切錯
            _btnShow.Enabled = !running;
            _grid.Enabled = !running;
            _grpProfile.Enabled = !running;
            _chkCtrlT.Enabled = !running;
            _txtKeyword.Enabled = !running;
            if (running) _uiTimer.Start(); else _uiTimer.Stop();
        }

        private void UpdateStatus()
        {
            if (_scheduler == null) return;
            _lblStatus.Text = string.Format("執行中：{0} 個視窗\n已送出 {1} 次按鍵", _activeWindows, _scheduler.SentCount);
        }

        // =====================================================================
        // 設定檔
        // =====================================================================

        private void LoadSettings()
        {
            var s = new Settings(_settingsPath);
            _txtKeyword.Text = s.Get("keyword", "eco");
            _chkCtrlT.Checked = s.GetBool("ctrlT", true);
            _gameDir = s.Get("gameDir", "");
            foreach (string k in s.Keys())
            {
                uint id;
                if (k.StartsWith("possess.", StringComparison.Ordinal) && uint.TryParse(k.Substring(8), out id))
                    _possess.Overrides[id] = s.GetBool(k, false);
            }

            foreach (string k in s.Keys())
                if (k.StartsWith("assign.", StringComparison.Ordinal)) _assignByTitle[k.Substring(7)] = s.Get(k, "");

            EnsureDualJobData(false); // 先找出遊戲資料夾（技能名稱、副職業表、圖示都從那裡讀）
            LoadSkillDb();
            _store.Load();
            MigrateOldSlots(s);
            _current = _store.Find(s.Get("profile", ProfileStore.DefaultName)) ?? _store.Find(ProfileStore.DefaultName);
            ProfileToEditor(_current);
            RefreshProfileCombo(_current);
        }

        /// <summary>舊版把技能設定存在主設定檔；第一次執行新版時搬到「預設」角色設定。</summary>
        private void MigrateOldSlots(Settings s)
        {
            if (s.Get("slot1.key", null) == null) return;
            var def = _store.Find(ProfileStore.DefaultName);
            if (s.GetBool("migrated", false)) return;
            for (int i = 0; i < Math.Min(6, def.Slots.Count); i++) // 舊版固定 6 格
            {
                string n = "slot" + (i + 1) + ".";
                var d = def.Slots[i];
                d.Enabled = s.GetBool(n + "enabled", false);
                d.KeyName = s.Get(n + "key", "F" + (i + 1));
                d.IntervalMs = s.GetInt(n + "interval", 1000);
                d.Mouse = s.GetBool(n + "mouse", false);
                d.DelayMs = s.GetInt(n + "delay", 200);
            }
            _store.Save(def);
        }

        private void SaveSettings()
        {
            if (_current != null) EditorToProfile(_current);
            try { _store.SaveAll(); }
            catch (Exception ex) { _lblStatus.Text = "角色設定儲存失敗：" + ex.Message; }

            var s = new Settings(_settingsPath, false);
            s.Set("keyword", _txtKeyword.Text.Trim());
            s.Set("ctrlT", _chkCtrlT.Checked);
            s.Set("gameDir", _gameDir);
            foreach (var kv in _possess.Overrides) s.Set("possess." + kv.Key, kv.Value);
            s.Set("profile", _current != null ? _current.Name : ProfileStore.DefaultName);
            s.Set("migrated", true);
            foreach (var kv in _assignByTitle)
                if (_store.Find(kv.Value) != null) s.Set("assign." + kv.Key, kv.Value);
            try { s.Save(); }
            catch (Exception ex) { _lblStatus.Text = "設定儲存失敗：" + ex.Message; }
        }
    }
}
