using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace XiaoYaOpt
{
    internal sealed partial class MainForm : Form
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

            AddLabel(_grpProfile, "角色", 434, 59);
            _cboCharSlot.DropDownStyle = ComboBoxStyle.DropDownList;
            _cboCharSlot.SetBounds(466, 56, 72, 23);
            _cboCharSlot.DropDownWidth = 80;
            _cboCharSlot.Items.AddRange(new object[] { "不指定", "第 1 個", "第 2 個", "第 3 個", "第 4 個" });
            _tip.SetToolTip(_cboCharSlot, "這個角色在選角畫面的第幾個。\n" +
                "按「用這個帳號開遊戲」時，選角畫面會直接選在這個角色，並讓它使用下面綁定的巨集（寫入 eco.ini 的 Slot 與 MacroName1～4）。");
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
                // 還不知道遊戲資料夾時，從正在執行的遊戲自動偵測（不跳出詢問視窗；找到會記進設定檔）
                if (!DualJobDb.LooksLikeGameDir(_gameDir)) EnsureGameDir(null);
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
