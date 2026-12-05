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
        // 視窗清單
        // =====================================================================

        private void RefreshWindows()
        {
            var keepChecked = new HashSet<IntPtr>();
            var keepProfile = new Dictionary<IntPtr, string>();
            foreach (DataGridViewRow row in _grid.Rows)
            {
                var w = (WindowItem)row.Tag;
                if (Convert.ToBoolean(row.Cells[_colUse.Index].Value)) keepChecked.Add(w.Hwnd);
                keepProfile[w.Hwnd] = Convert.ToString(row.Cells[_colProfile.Index].Value);
            }

            string keyword = _txtKeyword.Text.Trim();
            var found = new List<WindowItem>();
            IntPtr self = Handle;
            // 用 EnumWindows 一次取得所有頂層視窗，取代原版逐一檢查 600 萬個視窗代碼的做法。
            Native.EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (h == self || !Native.IsWindowVisible(h)) return true;
                string title = Native.GetTitle(h);
                if (title.Length == 0) return true;
                if (keyword.Length > 0 && title.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0) return true;
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                string fromTitle;
                found.Add(new WindowItem { Hwnd = h, Title = title, BaseTitle = SplitTitle(title, out fromTitle), Pid = pid });
                return true;
            }, IntPtr.Zero);

            // 遊戲視窗的標題通常都是「eco」，多開時會重複；標題重複時不能用標題記憶，否則每個視窗都會變成同一個角色設定。
            var titleCount = found.GroupBy(x => x.BaseTitle).ToDictionary(x => x.Key, x => x.Count());

            RefreshProfileColumn();
            _grid.Rows.Clear();
            foreach (var w in found)
            {
                string profile;
                if (!keepProfile.TryGetValue(w.Hwnd, out profile) || _store.Find(profile) == null)
                {
                    // 小雅之前改過的標題（「eco - 本尊」）直接帶出角色設定：小雅重開時也認得出來
                    string fromTitle;
                    SplitTitle(w.Title, out fromTitle);
                    if (fromTitle != null) profile = fromTitle;
                    else if (titleCount[w.BaseTitle] > 1 || !_assignByTitle.TryGetValue(w.BaseTitle, out profile) || _store.Find(profile) == null)
                        profile = ProfileStore.DefaultName;
                }
                int idx = _grid.Rows.Add(keepChecked.Contains(w.Hwnd), w.Title, w.Pid.ToString(), _store.Find(profile).Name);
                _grid.Rows[idx].Tag = w;
                ApplyWindowTitle(_grid.Rows[idx]);
                MarkPhotoRow(_grid.Rows[idx]);
            }
            _photoOn.RemoveWhere(h => !found.Any(x => x.Hwnd == h)); // 已關閉的視窗不再記
            _lblStatus.Text = string.Format("找到 {0} 個視窗", found.Count);
        }

        /// <summary>
        /// 拆開「eco - 本尊」：回傳遊戲原本的標題，profile 為標題中的角色設定名稱（不是現有角色設定時為 null）。
        /// </summary>
        private string SplitTitle(string title, out string profile)
        {
            profile = null;
            int i = title.LastIndexOf(TitleSeparator, StringComparison.Ordinal);
            if (i <= 0) return title;
            var p = _store.Find(title.Substring(i + TitleSeparator.Length));
            if (p == null) return title;
            profile = p.Name;
            return title.Substring(0, i);
        }

        /// <summary>把遊戲視窗標題改成「原標題 - 角色設定」（預設則恢復原標題），方便在工作列分辨角色。</summary>
        private void ApplyWindowTitle(DataGridViewRow row)
        {
            var w = row.Tag as WindowItem;
            if (w == null || !Native.IsWindow(w.Hwnd)) return;
            string profile = Convert.ToString(row.Cells[_colProfile.Index].Value);
            string want = string.IsNullOrEmpty(profile) || profile == ProfileStore.DefaultName
                ? w.BaseTitle
                : w.BaseTitle + TitleSeparator + profile;
            if (Native.GetTitle(w.Hwnd) != want) Native.SetWindowTextW(w.Hwnd, want);
            w.Title = want;
            row.Cells[_colTitle.Index].Value = want;
        }

        private DataGridViewRow SelectedWindowRow()
        {
            var row = _grid.CurrentRow ?? (_grid.SelectedRows.Count > 0 ? _grid.SelectedRows[0] : null);
            if (row == null || !(row.Tag is WindowItem))
            {
                _lblStatus.Text = "請先在清單裡點一下要找的視窗";
                return null;
            }
            if (!Native.IsWindow(((WindowItem)row.Tag).Hwnd))
            {
                _lblStatus.Text = "這個視窗已經關閉，請重新整理視窗";
                return null;
            }
            return row;
        }

        /// <summary>對選取的視窗送 Ctrl+T 切換拍照模式；UI 消失的那個就是這一列。</summary>
        private void TogglePhotoMode()
        {
            var row = SelectedWindowRow();
            if (row == null) return;
            var w = (WindowItem)row.Tag;
            Scheduler.SendCtrlT(w.Hwnd);
            bool on = !_photoOn.Remove(w.Hwnd);
            if (on) _photoOn.Add(w.Hwnd);
            MarkPhotoRow(row);
            _lblStatus.Text = (on ? "已切到拍照模式：" : "已切回一般模式：") + w.Title + "（PID " + w.Pid + "）";
        }

        private void MarkPhotoRow(DataGridViewRow row)
        {
            var w = row.Tag as WindowItem;
            row.DefaultCellStyle.BackColor = w != null && _photoOn.Contains(w.Hwnd) ? PhotoRowColor : Color.Empty;
        }

        private void ShowSelectedWindow()
        {
            var row = SelectedWindowRow();
            if (row != null) ShowGameWindow(row);
        }

        /// <summary>把遊戲視窗拉到最上層（縮小中先還原），疊在一起時就看得出是哪一個。</summary>
        private void ShowGameWindow(DataGridViewRow row)
        {
            var w = row.Tag as WindowItem;
            if (w == null || !Native.IsWindow(w.Hwnd)) return;
            if (Native.IsIconic(w.Hwnd)) Native.ShowWindow(w.Hwnd, Native.SW_RESTORE);
            Native.SetForegroundWindow(w.Hwnd);
            _lblStatus.Text = "已顯示：" + w.Title + "（PID " + w.Pid + "）";
        }

        private void RefreshProfileColumn()
        {
            var names = _store.All.Select(p => p.Name).ToList();
            _colProfile.Items.Clear();
            foreach (string n in names) _colProfile.Items.Add(n);
            foreach (DataGridViewRow row in _grid.Rows)
            {
                string v = Convert.ToString(row.Cells[_colProfile.Index].Value);
                if (!names.Contains(v)) row.Cells[_colProfile.Index].Value = ProfileStore.DefaultName;
            }
        }

        private void OnGridValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != _colProfile.Index) return;
            var row = _grid.Rows[e.RowIndex];
            var w = row.Tag as WindowItem;
            if (w == null) return;
            ApplyWindowTitle(row);
            // 只有原標題唯一時才記住「視窗標題 → 角色設定」，供遊戲重開後自動套用。
            int same = _grid.Rows.Cast<DataGridViewRow>().Count(r => r.Tag is WindowItem && ((WindowItem)r.Tag).BaseTitle == w.BaseTitle);
            if (same == 1) _assignByTitle[w.BaseTitle] = Convert.ToString(row.Cells[_colProfile.Index].Value);
        }
    }
}
