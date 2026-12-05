using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace XiaoYaOpt
{
    internal sealed class MainForm : Form
    {
        private const int MaxRows = Profile.MaxSlots;
        private const int HotkeyId = 1;
        private const int VK_F10 = 0x79;

        private sealed class KeyItem
        {
            public string Name;
            public int Vk;
            /// <summary>0、Native.VK_MENU（Alt）或 Native.VK_CONTROL（Ctrl）。</summary>
            public int Modifier;
            public override string ToString() { return Name; }
        }

        private sealed class WindowItem
        {
            public IntPtr Hwnd;
            /// <summary>目前的視窗標題（可能已被小雅改成「eco - 角色設定」）。</summary>
            public string Title;
            /// <summary>遊戲原本的標題（去掉小雅加上的「 - 角色設定」）。</summary>
            public string BaseTitle;
            public uint Pid;
        }

        /// <summary>小雅加在遊戲視窗標題後面的分隔字串：「eco - 本尊」。</summary>
        private const string TitleSeparator = " - ";

        // 視窗清單
        private readonly TextBox _txtKeyword = new TextBox();
        private readonly Button _btnRefresh = new Button();
        private readonly Button _btnPhoto = new Button();
        private readonly Button _btnShow = new Button();
        /// <summary>用「拍照模式」按鈕手動切進拍照模式的視窗。</summary>
        private readonly HashSet<IntPtr> _photoOn = new HashSet<IntPtr>();
        private static readonly Color PhotoRowColor = Color.FromArgb(255, 244, 200);
        private readonly DataGridView _grid = new DataGridView();
        private readonly DataGridViewCheckBoxColumn _colUse = new DataGridViewCheckBoxColumn();
        private readonly DataGridViewTextBoxColumn _colTitle = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colPid = new DataGridViewTextBoxColumn();
        private readonly DataGridViewComboBoxColumn _colProfile = new DataGridViewComboBoxColumn();

        // 角色設定編輯器
        private readonly GroupBox _grpProfile = new GroupBox();
        private readonly ComboBox _cboProfile = new ComboBox();
        private readonly Button _btnNew = new Button();
        private readonly Button _btnCopy = new Button();
        private readonly Button _btnRename = new Button();
        private readonly Button _btnDelete = new Button();
        private readonly ComboBox _cboJob = new ComboBox();
        private readonly ComboBox _cboSubJob = new ComboBox();
        private readonly ComboBox _cboAccount = new ComboBox();
        private readonly Button _btnLaunch = new Button();
        private readonly ComboBox _cboShortcut = new ComboBox();
        private readonly Button _btnShortcutRead = new Button();
        private readonly Button _btnShortcutWrite = new Button();
        private readonly Button _btnMacroNew = new Button();
        private readonly ComboBox _cboCharSlot = new ComboBox();
        private readonly ComboBox _cboLanguage = new ComboBox();
        private const string NoShortcut = "（不綁定）";
        private DualJobDb _dj;
        private SkillIcons _icons;
        private readonly ToolTip _tip = new ToolTip();
        private readonly CheckBox _chkPossess = new CheckBox();
        private readonly Possession _possess = new Possession();
        private readonly ContextMenuStrip _skillMenu = new ContextMenuStrip();
        private int _menuSlot = -1;

        /// <summary>技能下拉的項目：主職業技能直接顯示名稱，副職業技能前面加「［副］」。</summary>
        private sealed class SkillChoice
        {
            public SkillEntry Entry;
            public bool Sub;
            /// <summary>可選的最高等級；0 表示不限（主職業技能）。副職業技能依副職業表限制。</summary>
            public int MaxLevel;
            public override string ToString() { return (Sub ? "［副］" : "") + Entry.Display; }
        }
        private readonly Label _lblHint = new Label();
        private readonly Panel _slotPanel = new Panel();
        private readonly Button _btnAddSlot = new Button();
        private readonly Label _lblSlotCount = new Label();
        private readonly Button[] _btnDel = new Button[MaxRows];
        private readonly CheckBox[] _chkEnabled = new CheckBox[MaxRows];
        private readonly ComboBox[] _cboKey = new ComboBox[MaxRows];
        private readonly ComboBox[] _cboSkill = new ComboBox[MaxRows];
        private readonly ComboBox[] _cboLv = new ComboBox[MaxRows];
        private const string ManualItem = "（手動設定）";
        private readonly NumericUpDown[] _numInterval = new NumericUpDown[MaxRows];
        private readonly CheckBox[] _chkMouse = new CheckBox[MaxRows];
        private readonly NumericUpDown[] _numDelay = new NumericUpDown[MaxRows];

        // 選項
        private readonly CheckBox _chkCtrlT = new CheckBox();
        /// <summary>多開時每個視窗的第一次施放錯開多久（避免同一瞬間一起送）。</summary>
        private const int DefaultStaggerMs = 50;

        private readonly Button _btnStart = new Button();
        private readonly Button _btnStop = new Button();
        private readonly Button _btnSave = new Button();
        private readonly Label _lblStatus = new Label();
        private readonly Timer _uiTimer = new Timer();

        private readonly string _baseDir;
        private readonly string _settingsPath;
        private readonly ProfileStore _store;
        private readonly Dictionary<string, KeyItem> _keyByName = new Dictionary<string, KeyItem>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _assignByTitle = new Dictionary<string, string>();
        private Profile _current;
        private SkillDb _db;
        private string _gameDir = "";
        private bool _loadingEditor;
        private Scheduler _scheduler;
        private int _activeWindows;

        public MainForm()
        {
            _baseDir = AppDomain.CurrentDomain.BaseDirectory;
            _settingsPath = Path.Combine(_baseDir, "小雅優化版.cfg");
            _store = new ProfileStore(Path.Combine(_baseDir, "角色設定"));

            Text = "小雅 優化版";
            // 視窗左上角與工作列使用 exe 內嵌的圖示（建置時有 assets\app.ico 才會內嵌）
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Font = new Font("Microsoft JhengHei UI", 9F);
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            ClientSize = new Size(640, 682);
            StartPosition = FormStartPosition.CenterScreen;

            BuildUi();
            HookComboWheel(this);
            // 視窗清單的「角色設定」欄編輯時是另一個 ComboBox，出現時再掛上
            _grid.EditingControlShowing += (s, e) =>
            {
                var cb = e.Control as ComboBox;
                if (cb == null) return;
                cb.MouseWheel -= OnComboWheel;
                cb.MouseWheel += OnComboWheel;
            };
            LoadSettings();
            RefreshWindows();
            SetRunning(false);

            _uiTimer.Interval = 1000;
            _uiTimer.Tick += delegate { UpdateStatus(); };
        }

        // =====================================================================
        // 介面配置
        // =====================================================================

        private void BuildUi()
        {
            // ---- 視窗清單 ----
            AddLabel(this, "視窗標題關鍵字", 12, 15);
            _txtKeyword.SetBounds(110, 12, 120, 23);
            Controls.Add(_txtKeyword);
            _btnRefresh.Text = "重新整理視窗";
            _btnRefresh.SetBounds(240, 10, 110, 27);
            _btnRefresh.Click += delegate { RefreshWindows(); };
            Controls.Add(_btnRefresh);
            _btnPhoto.Text = "拍照模式";
            _btnPhoto.SetBounds(358, 10, 90, 27);
            _btnPhoto.Click += delegate { TogglePhotoMode(); };
            _tip.SetToolTip(_btnPhoto, "對選取的視窗送一次 Ctrl+T，切換拍照模式（隱藏／顯示遊戲 UI）。\n" +
                "UI 消失的那個就是這一列的視窗；切著的那列會變成黃色，按「開始」時不會再切一次。");
            _btnShow.Text = "顯示這個視窗";
            _btnShow.SetBounds(454, 10, 104, 27);
            _btnShow.Click += delegate { ShowSelectedWindow(); };
            _tip.SetToolTip(_btnShow, "把選取的遊戲視窗拉到最上層（縮小中會先還原）。雙擊清單裡的一列也可以。");
            Controls.AddRange(new Control[] { _btnPhoto, _btnShow });

            _grid.SetBounds(12, 44, 616, 130);
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.AllowUserToResizeRows = false;
            _grid.RowHeadersVisible = false;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.EditMode = DataGridViewEditMode.EditOnEnter;
            _grid.BackgroundColor = SystemColors.Window;
            _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            _colUse.HeaderText = "啟用";
            _colUse.Width = 45;
            _colTitle.HeaderText = "視窗標題";
            _colTitle.ReadOnly = true;
            _colTitle.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            _colPid.HeaderText = "PID";
            _colPid.ReadOnly = true;
            _colPid.Width = 70;
            _colProfile.HeaderText = "角色設定";
            _colProfile.Width = 150;
            _colProfile.FlatStyle = FlatStyle.Flat;
            _grid.Columns.AddRange(new DataGridViewColumn[] { _colUse, _colTitle, _colPid, _colProfile });
            _grid.CurrentCellDirtyStateChanged += delegate
            {
                if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            _grid.CellValueChanged += OnGridValueChanged;
            _grid.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e)
            {
                // 勾選欄與角色設定下拉雙擊時是在編輯，不跳視窗
                if (e.RowIndex < 0 || e.ColumnIndex == _colUse.Index || e.ColumnIndex == _colProfile.Index) return;
                ShowGameWindow(_grid.Rows[e.RowIndex]);
            };
            _tip.SetToolTip(_grid, "勾選要自動按鍵的視窗，並替每個視窗選擇角色設定；雙擊一列可把那個視窗拉到最上層。");
            _grid.DataError += delegate(object s, DataGridViewDataErrorEventArgs e) { e.ThrowException = false; };
            Controls.Add(_grid);

            // ---- 角色設定 ----
            _grpProfile.Text = "角色設定（每個角色的技能與時間）";
            _grpProfile.SetBounds(12, 182, 616, 416);
            Controls.Add(_grpProfile);

            AddLabel(_grpProfile, "編輯", 12, 25);
            _cboProfile.DropDownStyle = ComboBoxStyle.DropDownList;
            _cboProfile.SetBounds(50, 22, 170, 23);
            _cboProfile.SelectedIndexChanged += OnProfileSelected;
            _btnNew.Text = "新增";
            _btnNew.SetBounds(228, 20, 56, 27);
            _btnNew.Click += delegate { NewProfile(false); };
            _btnCopy.Text = "複製";
            _btnCopy.SetBounds(288, 20, 56, 27);
            _btnCopy.Click += delegate { NewProfile(true); };
            _btnRename.Text = "重新命名";
            _btnRename.SetBounds(348, 20, 76, 27);
            _btnRename.Click += delegate { RenameProfile(); };
            _btnDelete.Text = "刪除";
            _btnDelete.SetBounds(428, 20, 56, 27);
            _btnDelete.Click += delegate { DeleteProfile(); };
            _grpProfile.Controls.AddRange(new Control[] { _cboProfile, _btnNew, _btnCopy, _btnRename, _btnDelete });

            AddLabel(_grpProfile, "職業", 12, 59);
            _cboJob.DropDownStyle = ComboBoxStyle.DropDownList;
            _cboJob.SetBounds(50, 56, 170, 23);
            _cboJob.DropDownWidth = 220;
            _cboJob.MaxDropDownItems = 20;
            foreach (var j in Jobs.All()) _cboJob.Items.Add(j);
            _cboJob.SelectedIndexChanged += OnJobChanged;
            AddLabel(_grpProfile, "副職業", 226, 59);
            _cboSubJob.DropDownStyle = ComboBoxStyle.DropDownList;
            _cboSubJob.SetBounds(274, 56, 150, 23);
            _cboSubJob.DropDownWidth = 220;
            _cboSubJob.MaxDropDownItems = 20;
            foreach (var j in Jobs.SubJobChoices()) _cboSubJob.Items.Add(j);
            _cboSubJob.SelectedIndexChanged += OnJobChanged;
            _grpProfile.Controls.AddRange(new Control[] { _cboJob, _cboSubJob });

            AddLabel(_grpProfile, "角色", 508, 59);
            _cboCharSlot.DropDownStyle = ComboBoxStyle.DropDownList;
            _cboCharSlot.SetBounds(540, 56, 66, 23);
            _cboCharSlot.DropDownWidth = 80;
            _cboCharSlot.Items.AddRange(new object[] { "不指定", "第 1 個", "第 2 個", "第 3 個", "第 4 個" });
            _tip.SetToolTip(_cboCharSlot, "這個角色在選角畫面的第幾個。\n" +
                "按「用這個帳號開遊戲」時，會讓這個角色使用下面綁定的巨集（寫入 eco.ini 的 MacroName1～4）。");
            _grpProfile.Controls.Add(_cboCharSlot);

            AddLabel(_grpProfile, "帳號", 12, 91);
            _cboAccount.DropDownStyle = ComboBoxStyle.DropDown; // 可直接輸入，下拉列出其他角色設定用過的帳號
            _cboAccount.SetBounds(50, 88, 170, 23);
            _cboAccount.DropDown += delegate { FillAccountList(); };
            _tip.SetToolTip(_cboAccount, "這個角色登入用的遊戲帳號（只存在本機的角色設定裡，不存密碼）。");
            _btnLaunch.Text = "用這個帳號開遊戲";
            _btnLaunch.SetBounds(228, 86, 140, 27);
            _btnLaunch.Click += delegate { LaunchGame(); };
            _tip.SetToolTip(_btnLaunch, "把帳號寫進遊戲的 eco.ini（登入畫面會帶出這個帳號），再開啟遊戲啟動器。\n" +
                "多開時請等登入畫面出現後，再用下一個帳號開下一個遊戲。");
            _grpProfile.Controls.AddRange(new Control[] { _cboAccount, _btnLaunch });

            AddLabel(_grpProfile, "語系", 378, 91);
            _cboLanguage.DropDownStyle = ComboBoxStyle.DropDownList;
            _cboLanguage.SetBounds(412, 88, 126, 23);
            _cboLanguage.Items.AddRange(GameLanguage.Choices());
            _tip.SetToolTip(_cboLanguage, "按「用這個帳號開遊戲」時，先把遊戲語系切成這個（遊戲啟動時讀取）。\n" +
                "寫入巨集時也會用這個語系的技能名稱。「不變更」= 沿用遊戲目前的語系。\n" +
                "語系設定是整個遊戲資料夾共用的，所以多開時以各自開啟當下的設定為準。");
            _grpProfile.Controls.Add(_cboLanguage);

            AddLabel(_grpProfile, "巨集", 12, 121);
            _cboShortcut.DropDownStyle = ComboBoxStyle.DropDownList;
            _cboShortcut.SetBounds(50, 118, 170, 23);
            _cboShortcut.DropDownWidth = 220;
            // 每次點開都重新讀 config\，遊戲裡新增或改名的巨集馬上看得到；保留目前的選擇
            _cboShortcut.DropDown += delegate
            {
                var sel = _cboShortcut.SelectedItem;
                string keep = sel is ShortcutSet ? ((ShortcutSet)sel).Name
                    : Convert.ToString(sel) == NoShortcut ? "" : (_current != null ? _current.Shortcut : "");
                FillShortcutList(keep);
            };
            _tip.SetToolTip(_cboShortcut, "綁定遊戲裡的一組巨集（下拉顯示巨集名稱，檔案是遊戲資料夾的 config\\MACROnn.xml）。\n" +
                "綁定後，按「用這個帳號開遊戲」時會先把技能格寫進這組巨集的技能快捷鍵（只換有選技能的格子，其他按鍵不動），再開遊戲。");
            _btnShortcutRead.Text = "從巨集匯入技能";
            _btnShortcutRead.SetBounds(228, 116, 120, 27);
            _btnShortcutRead.Click += delegate { ImportShortcuts(); };
            _tip.SetToolTip(_btnShortcutRead, "從這組遊戲巨集的技能快捷鍵（F1～F12、Alt+F 鍵、Ctrl+F 鍵三排）匯入技能，自動填好技能格與時間。\n" +
                "適合第一次建立角色設定時使用；同一個按鍵的格子會被換掉，技能相同的格子保留原本的時間。");
            _btnShortcutWrite.Text = "技能寫入巨集";
            _btnShortcutWrite.SetBounds(352, 116, 106, 27);
            _btnShortcutWrite.Click += delegate { WriteShortcutsNow(); };
            _tip.SetToolTip(_btnShortcutWrite, "把目前技能格的技能寫進這組巨集（只換有選技能的格子，其他按鍵、道具與表情巨集不動）。\n" +
                "技能名稱用角色設定選的語系（不變更時用遊戲目前的語系）。遊戲要重開才會讀到。\n" +
                "按「用這個帳號開遊戲」時也會自動寫入，不用另外按。");
            _btnMacroNew.Text = "新增巨集";
            _btnMacroNew.SetBounds(462, 116, 84, 27);
            _btnMacroNew.Click += delegate { NewMacro(); };
            _tip.SetToolTip(_btnMacroNew, "在遊戲的 config 資料夾新增一組空白巨集（表情巨集照遊戲預設），並綁定到這個角色設定。\n" +
                "官方更新把巨集清掉時，可以用它重建；技能會在「技能寫入巨集」或開遊戲時寫進去。\n" +
                "新巨集要在遊戲裡指定給角色才會使用。");
            _grpProfile.Controls.AddRange(new Control[] { _cboShortcut, _btnShortcutRead, _btnShortcutWrite, _btnMacroNew });

            AddLabel(_grpProfile, "啟用", 12, 150);
            AddLabel(_grpProfile, "按鍵", 52, 150);
            AddLabel(_grpProfile, "技能", 132, 150);
            AddLabel(_grpProfile, "等級", 284, 150);
            AddLabel(_grpProfile, "技能時間(毫秒)", 332, 150);
            AddLabel(_grpProfile, "點滑鼠", 420, 150);
            AddLabel(_grpProfile, "延遲時間(毫秒)", 482, 150);

            // 技能格放在可捲動的區塊裡（最多 15 格，畫面顯示約 6 格）
            _slotPanel.SetBounds(8, 168, 600, 176);
            _slotPanel.AutoScroll = true;
            _grpProfile.Controls.Add(_slotPanel);

            KeyItem[] keys = BuildKeyList();
            foreach (var k in keys) _keyByName[k.Name] = k;
            for (int i = 0; i < MaxRows; i++)
            {
                int y = 3 + i * 29, slot = i;
                _chkEnabled[i] = new CheckBox { Text = (i + 1).ToString() };
                _chkEnabled[i].SetBounds(4, y, 40, 22);
                _cboKey[i] = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, MaxDropDownItems = 18 };
                _cboKey[i].Items.AddRange(keys);
                _cboKey[i].SetBounds(44, y, 76, 23);
                _cboSkill[i] = new ComboBox
                {
                    DropDownStyle = ComboBoxStyle.DropDownList, DropDownWidth = 260, MaxDropDownItems = 16,
                    DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 20
                };
                _cboSkill[i].DrawItem += DrawSkillItem;
                _cboSkill[i].ContextMenuStrip = _skillMenu;
                _cboSkill[i].SetBounds(124, y - 1, 148, 26);
                _cboSkill[i].SelectedIndexChanged += delegate { OnSkillChanged(slot); };
                _cboLv[i] = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
                _cboLv[i].SetBounds(276, y, 44, 23);
                _cboLv[i].SelectedIndexChanged += delegate { OnLevelChanged(slot); };
                _numInterval[i] = MakeNumber(50, 3600000, 1000);
                _numInterval[i].SetBounds(324, y, 84, 23);
                _chkMouse[i] = new CheckBox { Text = "點擊" };
                _chkMouse[i].SetBounds(412, y, 58, 22);
                _numDelay[i] = MakeNumber(0, 60000, 200);
                _numDelay[i].SetBounds(474, y, 80, 23);
                // 用「×」而不是「✕」：後者會被 Windows 以彩色表情字型繪製，顏色不一致
                _btnDel[i] = new Button { Text = "×", FlatStyle = FlatStyle.Flat, ForeColor = Color.Firebrick, TabStop = false };
                _btnDel[i].FlatAppearance.BorderSize = 0;
                _btnDel[i].SetBounds(556, y, 24, 23);
                _btnDel[i].Click += delegate { RemoveSlot(slot); };
                _tip.SetToolTip(_btnDel[i], "刪除這一格");
                _slotPanel.Controls.AddRange(new Control[] { _chkEnabled[i], _cboKey[i], _cboSkill[i], _cboLv[i], _numInterval[i], _chkMouse[i], _numDelay[i], _btnDel[i] });
            }
            _btnAddSlot.Text = "＋ 新增一格";
            _btnAddSlot.SetBounds(12, 348, 100, 26);
            _btnAddSlot.Click += delegate { AddSlot(); };
            _lblSlotCount.SetBounds(118, 353, 150, 20);
            _lblSlotCount.ForeColor = Color.DimGray;
            _chkPossess.Text = "只顯示憑依時可用的技能";
            _chkPossess.SetBounds(290, 350, 220, 22);
            _chkPossess.CheckedChanged += delegate { OnPossessFilterChanged(); };
            _tip.SetToolTip(_chkPossess, "憑依時可用的技能在清單右側標示「憑」。這是依技能類型推估的；不準時在技能欄按右鍵即可修正。");
            _grpProfile.Controls.AddRange(new Control[] { _btnAddSlot, _lblSlotCount, _chkPossess });

            var miYes = new ToolStripMenuItem("標記：憑依時可用");
            var miNo = new ToolStripMenuItem("標記：憑依時不可用");
            var miAuto = new ToolStripMenuItem("恢復自動判斷");
            miYes.Click += delegate { SetPossessOverride(true); };
            miNo.Click += delegate { SetPossessOverride(false); };
            miAuto.Click += delegate { SetPossessOverride(null); };
            _skillMenu.Items.AddRange(new ToolStripItem[] { miYes, miNo, miAuto });
            _skillMenu.Opening += (s, e) =>
            {
                _menuSlot = Array.IndexOf(_cboSkill, _skillMenu.SourceControl);
                var entry = _menuSlot >= 0 ? ChosenEntry(_menuSlot) : null;
                if (entry == null || entry.Id == 0) { e.Cancel = true; return; }
                int state = _possess.OverrideState(entry);
                miYes.Checked = state == 1;
                miNo.Checked = state == 2;
                miAuto.Checked = state == 0;
                miAuto.Text = "恢復自動判斷（推估：" + (Possession.Guess(entry) ? "可用" : "不可用") + "）";
            };
            _lblHint.SetBounds(12, 378, 594, 34);
            _lblHint.ForeColor = Color.DimGray;
            _grpProfile.Controls.Add(_lblHint);

            // ---- 選項：只留拍照模式；其他固定為原版的做法（背景送出、左鍵點視窗正中央） ----
            _chkCtrlT.Text = "執行時切到拍照模式（Ctrl+T 隱藏 UI）";
            _chkCtrlT.SetBounds(16, 606, 400, 22);
            Controls.Add(_chkCtrlT);

            // ---- 下方按鈕 ----
            _btnStart.Text = "開始（Ctrl+F10）";
            _btnStart.SetBounds(12, 636, 130, 32);
            _btnStart.Click += delegate { StartRun(); };
            _btnStop.Text = "停止";
            _btnStop.SetBounds(150, 636, 80, 32);
            _btnStop.Click += delegate { StopRun("已停止"); };
            _btnSave.Text = "儲存設定";
            _btnSave.SetBounds(238, 636, 90, 32);
            _btnSave.Click += delegate { SaveSettings(); _lblStatus.Text = "設定已儲存"; };
            _lblStatus.SetBounds(338, 634, 290, 44);
            Controls.AddRange(new Control[] { _btnStart, _btnStop, _btnSave, _lblStatus });
        }

        /// <summary>
        /// 滾輪不改設定（避免捲動畫面時誤改）：下拉選單沒展開時不換選項、展開後才用滾輪選；
        /// 數字欄（技能時間、延遲時間、副職業等級）一律不受滾輪影響，要用鍵盤或上下箭頭改。
        /// </summary>
        private void HookComboWheel(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is ComboBox || c is NumericUpDown) c.MouseWheel += OnComboWheel;
                if (c.HasChildren && !(c is NumericUpDown)) HookComboWheel(c);
            }
        }

        private void OnComboWheel(object sender, MouseEventArgs e)
        {
            var cb = sender as ComboBox;
            if (cb != null && cb.DroppedDown) return; // 下拉展開時照常用滾輪選
            var he = e as HandledMouseEventArgs;
            if (he != null) he.Handled = true;
            // 技能格裡的欄位：滾輪改成捲動技能格區塊，和滑到空白處一樣
            var c = (Control)sender;
            if (_slotPanel.Contains(c) && _slotPanel.VerticalScroll.Visible)
            {
                int y = -_slotPanel.AutoScrollPosition.Y - e.Delta / 120 * 29 * SystemInformation.MouseWheelScrollLines / 3;
                _slotPanel.AutoScrollPosition = new Point(0, Math.Max(0, y));
            }
        }

        private static KeyItem[] BuildKeyList()
        {
            // 遊戲的技能快捷列只有 F1～F12，分成直接按、Alt + F 鍵、Ctrl + F 鍵三排
            var list = new List<KeyItem>();
            foreach (var mod in new[] { Tuple.Create("", 0), Tuple.Create("Alt+", Native.VK_MENU), Tuple.Create("Ctrl+", Native.VK_CONTROL) })
                for (int i = 1; i <= 12; i++) list.Add(new KeyItem { Name = mod.Item1 + "F" + i, Vk = 0x6F + i, Modifier = mod.Item2 });
            return list.ToArray();
        }

        private static NumericUpDown MakeNumber(int min, int max, int value)
        {
            return new NumericUpDown { Minimum = min, Maximum = max, Value = value, Increment = 100, ThousandsSeparator = true };
        }

        private static void AddLabel(Control parent, string text, int x, int y)
        {
            parent.Controls.Add(new Label { Text = text, AutoSize = true, Location = new Point(x, y) });
        }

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
                if (slot != null && SkillDbKeyEquals(slot.SkillName, info.EnName) && slot.SkillLevel == lv) { same++; continue; } // 已經一樣，保留自訂的時間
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

        private static bool SkillDbKeyEquals(string a, string b)
        {
            return string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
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
            // 介面上只留拍照模式；其餘固定為原版的做法
            return new RunConfig
            {
                Mode = SendMode.Background,
                RightButton = false,
                StaggerMs = DefaultStaggerMs,
                SendCtrlT = _chkCtrlT.Checked,
                AlreadyInPhotoMode = new HashSet<IntPtr>(_photoOn),
                MoveCursorForClick = false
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

        // =====================================================================
        // 全域快捷鍵
        // =====================================================================

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.RegisterHotKey(Handle, HotkeyId, Native.MOD_CONTROL, VK_F10);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == (int)Native.WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
            {
                if (_scheduler == null) StartRun(); else StopRun("已停止（快捷鍵）");
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            StopRun("");
            SaveSettings();
            if (_icons != null) _icons.Dispose();
            Native.UnregisterHotKey(Handle, HotkeyId);
            base.OnFormClosing(e);
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
