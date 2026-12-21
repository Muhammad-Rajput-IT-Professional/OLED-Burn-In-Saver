using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OLEDSaver
{
    public class MainForm : Form
    {
        // Win32 constants
        private const int WM_HOTKEY = 0x0312;
        private const int MOD_CONTROL = 0x0002;
        private const int MOD_ALT = 0x0001;
        private const int HOTKEY_ID = 9001;

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, int fsModifiers, int vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hWnd);

        private int _uiDpi = 96;
        private bool _uiReady;
        private readonly List<Font> _uiFonts = new List<Font>();
        private readonly List<UiLayout> _uiLayout = new List<UiLayout>();

        private sealed class UiLayout
        {
            internal Control Control;
            internal Rectangle Bounds;
            internal Padding Padding;
            internal float FontSize;
            internal FontStyle FontStyle;
        }

        // Core engines
        private AppSettings _settings;
        private InputWatcher _inputWatcher;
        private ControllerWatcher _controllerWatcher;
        private BlackoutManager _blackoutManager;
        private TeamsWatcher _teamsWatcher;
        private MediaPlaybackWatcher _mediaWatcher;
        private List<DisplayInfo> _displays;

        private Timer _uiUpdateTimer;
        private bool _isPaused = false;
        private bool _isHotKeyRegistered = false;
        private bool _wasVisibleBeforeBlackout = false;
        private bool _initialMinimized = false;
        private long _lastWakeTick = 0;
        private bool _updateBusy;
        private UpdateRelease _availableUpdate;
        private Button _btnCheckUpdates;
        private Button _btnDownloadUpdate;
        private Label _lblUpdateStatus;
        private CheckBox _chkDiagnostics;

        // UI Components
        private NotifyIcon _trayIcon;
        private ContextMenuStrip _trayMenu;
        private ToolStripMenuItem _trayActionItem;

        private Label _lblStatusBadge;
        private Label _lblCountdown;
        private Label _lblIdleDetails;
        private ProgressBar _progressBar;

        private Button _btnBlackoutNow;
        private Button _btnPauseResume;
        private Button _btnReset;

        private NumericUpDown _numMinutes;
        private RadioButton _rbKeyboardOnly;
        private RadioButton _rbKeyboardAndMouse;
        private Label _lblControllerStatus;

        private RadioButton _rbActionBlackout;
        private RadioButton _rbActionPowerOff;
        private Label _lblActionHint;

        private Label _lblDisplaysTitle;
        private bool _loadingDisplays;
        private CheckedListBox _clbDisplays;
        private Button _btnSelectAllDisplays;
        private Button _btnClearAllDisplays;
        private Button _btnRefreshDisplays;

        private CheckBox _chkTeamsEnable;
        private Label _lblTeamsCurrentStatus;
        private CheckBox _chkTeamsInCall;
        private CheckBox _chkTeamsPresenting;
        private CheckBox _chkTeamsBusy;
        private CheckBox _chkTeamsDnd;
        private CheckBox _chkTeamsAway;

        private CheckBox _chkMediaEnable;
        private Label _lblMediaCurrentStatus;

        private CheckBox _chkStartWithWindows;
        private CheckBox _chkMinimizeToTray;
        private CheckBox _chkHotkey;
        private ComboBox _cmbSensitivity;

        // Color Palette
        private readonly Color ColBg = Color.FromArgb(12, 15, 20);
        private readonly Color ColCard = Color.FromArgb(20, 24, 33);
        private readonly Color ColCardBorder = Color.FromArgb(34, 41, 56);
        private readonly Color ColAccent = Color.FromArgb(0, 229, 163);       // Mint Emerald
        private readonly Color ColButtonDark = Color.FromArgb(32, 38, 52);
        private readonly Color ColTextPrimary = Color.FromArgb(243, 244, 246);
        private readonly Color ColTextSecondary = Color.FromArgb(156, 163, 175);
        private readonly Color ColWarning = Color.FromArgb(245, 158, 11);

        public MainForm(bool startMinimized)
        {
            _settings = AppSettings.Load();
            DiagnosticLog.SetEnabled(_settings.DiagnosticsEnabled);

            InitializeForm();
            CaptureUiLayout(this);
            _uiReady = true;
            ApplyUiDpi(ReadWindowDpi());
            InitializeTray();
            InitializeInputAndBlackout();

            LoadDisplays();
            ApplySettingsToUI();
            LogDiagnosticContext();

            _uiUpdateTimer = new Timer();
            _uiUpdateTimer.Interval = 250;
            _uiUpdateTimer.Tick += UIUpdateTimer_Tick;
            _uiUpdateTimer.Start();

            if (startMinimized)
            {
                _initialMinimized = true;
                this.WindowState = FormWindowState.Minimized;
            }
        }

        private void InitializeForm()
        {
            this.AutoScaleMode = AutoScaleMode.None;
            this.Text = "OLED Blackout Saver";
            this.Size = new Size(720, 880);
            this.MinimumSize = new Size(680, 750);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = ColBg;
            this.ForeColor = ColTextPrimary;
            this.Font = CreateUiFont(9.5f);

            try
            {
                if (System.IO.File.Exists("app.ico"))
                {
                    this.Icon = new Icon("app.ico");
                }
                else
                {
                    this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                }
            }
            catch
            {
            }

            // ========================================================
            // Top Header Panel
            // ========================================================
            Panel headerPanel = new Panel();
            headerPanel.Location = new Point(0, 0);
            headerPanel.Size = new Size(this.ClientSize.Width, 84);
            headerPanel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            headerPanel.Dock = DockStyle.Top;
            headerPanel.BackColor = ColBg;

            Label titleLabel = new Label();
            titleLabel.Text = "OLED Blackout Saver";
            titleLabel.Font = CreateUiFont(16f, FontStyle.Bold);
            titleLabel.ForeColor = ColTextPrimary;
            titleLabel.AutoSize = true;
            titleLabel.Location = new Point(24, 12);
            headerPanel.Controls.Add(titleLabel);

            Label subtitleLabel = new Label();
            subtitleLabel.Text = "Keystroke Inactivity Monitor • True OLED Black (#000000) & Screen Power Off";
            subtitleLabel.Font = CreateUiFont(8.5f);
            subtitleLabel.ForeColor = ColTextSecondary;
            subtitleLabel.AutoSize = true;
            subtitleLabel.Location = new Point(26, titleLabel.Bottom + 6);
            headerPanel.Controls.Add(subtitleLabel);

            headerPanel.Height = subtitleLabel.Bottom + 16;

            _lblStatusBadge = new Label();
            _lblStatusBadge.Text = "● ACTIVE";
            _lblStatusBadge.Font = CreateUiFont(9f, FontStyle.Bold);
            _lblStatusBadge.ForeColor = ColAccent;
            _lblStatusBadge.BackColor = Color.FromArgb(16, 45, 38);
            _lblStatusBadge.TextAlign = ContentAlignment.MiddleCenter;
            _lblStatusBadge.Size = new Size(125, 28);
            _lblStatusBadge.Location = new Point(headerPanel.Width - 155, 20);
            _lblStatusBadge.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            headerPanel.Controls.Add(_lblStatusBadge);

            this.Controls.Add(headerPanel);

            // ========================================================
            // Scrollable Content Panel
            // ========================================================
            Panel contentPanel = new Panel();
            contentPanel.Location = new Point(0, headerPanel.Height);
            contentPanel.Size = new Size(this.ClientSize.Width, this.ClientSize.Height - headerPanel.Height);
            contentPanel.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            contentPanel.AutoScroll = true;
            contentPanel.Dock = DockStyle.Fill;
            contentPanel.Padding = new Padding(24, 8, 24, 24);
            this.Controls.Add(contentPanel);
            contentPanel.BringToFront();

            int yOffset = 14;

            // ========================================================
            // 1. Hero Countdown Card
            // ========================================================
            Panel cardTimer = CreateCard(contentPanel, ref yOffset, 180);

            Label lblTimerHeading = new Label();
            lblTimerHeading.Text = "COUNTDOWN TO SCREEN PROTECTION";
            lblTimerHeading.UseMnemonic = false;
            lblTimerHeading.Font = CreateUiFont(8.5f, FontStyle.Bold);
            lblTimerHeading.ForeColor = ColTextSecondary;
            lblTimerHeading.Location = new Point(24, 16);
            lblTimerHeading.AutoSize = true;
            cardTimer.Controls.Add(lblTimerHeading);

            _lblCountdown = new Label();
            _lblCountdown.Text = "05:00";
            _lblCountdown.Font = CreateUiFont(34f, FontStyle.Bold);
            _lblCountdown.ForeColor = ColAccent;
            _lblCountdown.Location = new Point(20, lblTimerHeading.Bottom + 4);
            _lblCountdown.AutoSize = true;
            cardTimer.Controls.Add(_lblCountdown);

            _lblIdleDetails = new Label();
            _lblIdleDetails.Text = "Idle: 00:00 • Target: 5 minutes";
            _lblIdleDetails.Font = CreateUiFont(9f);
            _lblIdleDetails.ForeColor = ColTextSecondary;
            _lblIdleDetails.Location = new Point(24, _lblCountdown.Bottom + 8);
            _lblIdleDetails.AutoSize = true;
            cardTimer.Controls.Add(_lblIdleDetails);

            _progressBar = new ProgressBar();
            _progressBar.Location = new Point(24, _lblIdleDetails.Bottom + 10);
            _progressBar.Size = new Size(cardTimer.Width - 220, 12);
            _progressBar.Maximum = 1000;
            _progressBar.Value = 0;
            _progressBar.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            cardTimer.Controls.Add(_progressBar);

            cardTimer.Height = _progressBar.Bottom + 18;

            _btnBlackoutNow = CreateStyledButton("⏻ Blackout Now", ColAccent, Color.Black, true);
            _btnBlackoutNow.Location = new Point(cardTimer.Width - 185, 18);
            _btnBlackoutNow.Size = new Size(160, 36);
            _btnBlackoutNow.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnBlackoutNow.Click += (s, e) => TriggerBlackoutNow();
            cardTimer.Controls.Add(_btnBlackoutNow);

            _btnPauseResume = CreateStyledButton("❚❚ Pause Timer", ColButtonDark, ColTextPrimary, false);
            _btnPauseResume.Location = new Point(cardTimer.Width - 185, 60);
            _btnPauseResume.Size = new Size(160, 32);
            _btnPauseResume.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnPauseResume.Click += BtnPauseResume_Click;
            cardTimer.Controls.Add(_btnPauseResume);

            _btnReset = CreateStyledButton("↺ Reset Timer", ColButtonDark, ColTextSecondary, false);
            _btnReset.Location = new Point(cardTimer.Width - 185, 98);
            _btnReset.Size = new Size(160, 28);
            _btnReset.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnReset.Click += (s, e) => { if (_inputWatcher != null) _inputWatcher.ResetTimer(); };
            cardTimer.Controls.Add(_btnReset);

            yOffset = cardTimer.Bottom + 16;

            // ========================================================
            // 2. Timer & Trigger Mode Card
            // ========================================================
            Panel cardConfig = CreateCard(contentPanel, ref yOffset, 175);

            Label lblConfigTitle = new Label();
            lblConfigTitle.Text = "TIMER & INACTIVITY TRIGGER";
            lblConfigTitle.UseMnemonic = false;
            lblConfigTitle.Font = CreateUiFont(8.5f, FontStyle.Bold);
            lblConfigTitle.ForeColor = ColTextSecondary;
            lblConfigTitle.Location = new Point(24, 14);
            lblConfigTitle.AutoSize = true;
            cardConfig.Controls.Add(lblConfigTitle);

            Label lblTimeout = new Label();
            lblTimeout.Text = "Timeout (minutes):";
            lblTimeout.Location = new Point(24, lblConfigTitle.Bottom + 12);
            lblTimeout.AutoSize = true;
            cardConfig.Controls.Add(lblTimeout);

            _numMinutes = new NumericUpDown();
            _numMinutes.Minimum = 1;
            _numMinutes.Maximum = 180;
            _numMinutes.Value = _settings.TimeoutMinutes;
            _numMinutes.Location = new Point(lblTimeout.Right + 12, lblTimeout.Top - 2);
            _numMinutes.Width = 65;
            _numMinutes.BackColor = ColButtonDark;
            _numMinutes.ForeColor = ColTextPrimary;
            _numMinutes.ValueChanged += NumMinutes_ValueChanged;
            cardConfig.Controls.Add(_numMinutes);

            // Preset Buttons [1m] [2m] [5m] [10m] [15m] [30m]
            int[] presets = new int[] { 1, 2, 5, 10, 15, 30 };
            int px = _numMinutes.Right + 14;
            for (int i = 0; i < presets.Length; i++)
            {
                int val = presets[i];
                Button b = CreateStyledButton(val + "m", ColButtonDark, ColTextPrimary, false);
                b.Size = new Size(42, 28);
                b.Location = new Point(px, lblTimeout.Top - 4);
                b.Click += (s, e) => { _numMinutes.Value = val; };
                cardConfig.Controls.Add(b);
                px += 48;
            }

            _rbKeyboardOnly = new RadioButton();
            _rbKeyboardOnly.Text = "Keyboard Inactivity Only (Ideal for reading/watching without typing)";
            _rbKeyboardOnly.Location = new Point(24, lblTimeout.Bottom + 14);
            _rbKeyboardOnly.AutoSize = true;
            _rbKeyboardOnly.Checked = (_settings.IdleMode == "KeyboardOnly");
            _rbKeyboardOnly.CheckedChanged += TriggerMode_CheckedChanged;
            cardConfig.Controls.Add(_rbKeyboardOnly);

            _rbKeyboardAndMouse = new RadioButton();
            _rbKeyboardAndMouse.Text = "Keyboard + Mouse Inactivity (Blanks when both are idle)";
            _rbKeyboardAndMouse.Location = new Point(24, _rbKeyboardOnly.Bottom + 8);
            _rbKeyboardAndMouse.AutoSize = true;
            _rbKeyboardAndMouse.Checked = (_settings.IdleMode != "KeyboardOnly");
            _rbKeyboardAndMouse.CheckedChanged += TriggerMode_CheckedChanged;
            cardConfig.Controls.Add(_rbKeyboardAndMouse);

            _lblControllerStatus = new Label();
            _lblControllerStatus.Text = "Controller: checking Xbox-compatible gamepads...";
            _lblControllerStatus.Location = new Point(24, _rbKeyboardAndMouse.Bottom + 8);
            _lblControllerStatus.AutoSize = true;
            _lblControllerStatus.ForeColor = ColTextSecondary;
            cardConfig.Controls.Add(_lblControllerStatus);

            Label lblPrivacy = new Label();
            lblPrivacy.Text = "🔒 Privacy: Passive input timestamping only. Keystrokes are never logged, recorded, or read.";
            lblPrivacy.Font = CreateUiFont(8f, FontStyle.Italic);
            lblPrivacy.ForeColor = Color.FromArgb(130, 180, 160);
            lblPrivacy.Location = new Point(24, _lblControllerStatus.Bottom + 12);
            lblPrivacy.AutoSize = true;
            cardConfig.Controls.Add(lblPrivacy);

            cardConfig.Height = lblPrivacy.Bottom + 18;
            yOffset = cardConfig.Bottom + 16;

            // ========================================================
            // 3. Screen Protection Mode Card (Overlay vs Power Off)
            // ========================================================
            Panel cardAction = CreateCard(contentPanel, ref yOffset, 155);

            Label lblActionTitle = new Label();
            lblActionTitle.Text = "IDLE ACTION / SCREEN PROTECTION MODE";
            lblActionTitle.UseMnemonic = false;
            lblActionTitle.Font = CreateUiFont(8.5f, FontStyle.Bold);
            lblActionTitle.ForeColor = ColTextSecondary;
            lblActionTitle.Location = new Point(24, 14);
            lblActionTitle.AutoSize = true;
            cardAction.Controls.Add(lblActionTitle);

            _rbActionBlackout = new RadioButton();
            _rbActionBlackout.Text = "Pure OLED Blackout Overlay (#000000) [Instant 0ms wake, per-monitor configurable]";
            _rbActionBlackout.Location = new Point(24, lblActionTitle.Bottom + 12);
            _rbActionBlackout.AutoSize = true;
            _rbActionBlackout.Checked = (_settings.ScreenAction != "HardwarePowerOff");
            _rbActionBlackout.CheckedChanged += ScreenActionMode_CheckedChanged;
            cardAction.Controls.Add(_rbActionBlackout);

            _rbActionPowerOff = new RadioButton();
            _rbActionPowerOff.Text = "Hardware Screen Power Off (Standby / No Signal) [Cuts video signal to all monitors]";
            _rbActionPowerOff.Location = new Point(24, _rbActionBlackout.Bottom + 8);
            _rbActionPowerOff.AutoSize = true;
            _rbActionPowerOff.Checked = (_settings.ScreenAction == "HardwarePowerOff");
            _rbActionPowerOff.CheckedChanged += ScreenActionMode_CheckedChanged;
            cardAction.Controls.Add(_rbActionPowerOff);

            _lblActionHint = new Label();
            _lblActionHint.Text = "🌟 Pure OLED Blackout Overlay shuts off OLED pixels with 0ms resume on selected monitors.";
            _lblActionHint.Font = CreateUiFont(8.5f, FontStyle.Italic);
            _lblActionHint.ForeColor = ColAccent;
            _lblActionHint.Location = new Point(24, _rbActionPowerOff.Bottom + 10);
            _lblActionHint.AutoSize = true;
            cardAction.Controls.Add(_lblActionHint);

            cardAction.Height = _lblActionHint.Bottom + 16;
            yOffset = cardAction.Bottom + 16;

            // ========================================================
            // 4. Multi-Monitor Display Target Card
            // ========================================================
            Panel cardDisplays = CreateCard(contentPanel, ref yOffset, 210);

            _lblDisplaysTitle = new Label();
            _lblDisplaysTitle.Text = "TARGET DISPLAYS TO BLACKOUT (OVERLAY MODE)";
            _lblDisplaysTitle.UseMnemonic = false;
            _lblDisplaysTitle.Font = CreateUiFont(8.5f, FontStyle.Bold);
            _lblDisplaysTitle.ForeColor = ColTextSecondary;
            _lblDisplaysTitle.Location = new Point(24, 14);
            _lblDisplaysTitle.AutoSize = true;
            cardDisplays.Controls.Add(_lblDisplaysTitle);

            _clbDisplays = new CheckedListBox();
            _clbDisplays.Location = new Point(24, _lblDisplaysTitle.Bottom + 10);
            _clbDisplays.Size = new Size(cardDisplays.Width - 48, 110);
            _clbDisplays.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _clbDisplays.BackColor = ColButtonDark;
            _clbDisplays.ForeColor = ColTextPrimary;
            _clbDisplays.BorderStyle = BorderStyle.None;
            _clbDisplays.IntegralHeight = false;
            _clbDisplays.CheckOnClick = true;
            _clbDisplays.ItemCheck += ClbDisplays_ItemCheck;
            cardDisplays.Controls.Add(_clbDisplays);

            _btnSelectAllDisplays = CreateStyledButton("All Displays", ColButtonDark, ColTextPrimary, false);
            _btnSelectAllDisplays.Location = new Point(24, _clbDisplays.Bottom + 12);
            _btnSelectAllDisplays.Size = new Size(110, 28);
            _btnSelectAllDisplays.Click += (s, e) => SetAllDisplaysChecked(true);
            cardDisplays.Controls.Add(_btnSelectAllDisplays);

            _btnClearAllDisplays = CreateStyledButton("Reset to All", ColButtonDark, ColTextPrimary, false);
            _btnClearAllDisplays.Location = new Point(142, _btnSelectAllDisplays.Top);
            _btnClearAllDisplays.Size = new Size(110, 28);
            _btnClearAllDisplays.Click += (s, e) => SetAllDisplaysChecked(false);
            cardDisplays.Controls.Add(_btnClearAllDisplays);

            _btnRefreshDisplays = CreateStyledButton("⟳ Refresh", ColButtonDark, ColTextSecondary, false);
            _btnRefreshDisplays.Location = new Point(cardDisplays.Width - 124, _btnSelectAllDisplays.Top);
            _btnRefreshDisplays.Size = new Size(100, 28);
            _btnRefreshDisplays.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnRefreshDisplays.Click += (s, e) => LoadDisplays();
            cardDisplays.Controls.Add(_btnRefreshDisplays);

            cardDisplays.Height = _btnSelectAllDisplays.Bottom + 18;
            yOffset = cardDisplays.Bottom + 16;

            // ========================================================
            // 5. Microsoft Teams Status Integration Card
            // ========================================================
            Panel cardTeams = CreateCard(contentPanel, ref yOffset, 245);

            Label lblTeamsTitle = new Label();
            lblTeamsTitle.Text = "MICROSOFT TEAMS STATUS INTEGRATION";
            lblTeamsTitle.UseMnemonic = false;
            lblTeamsTitle.Font = CreateUiFont(8.5f, FontStyle.Bold);
            lblTeamsTitle.ForeColor = ColTextSecondary;
            lblTeamsTitle.Location = new Point(24, 14);
            lblTeamsTitle.AutoSize = true;
            cardTeams.Controls.Add(lblTeamsTitle);

            _chkTeamsEnable = new CheckBox();
            _chkTeamsEnable.Text = "Pause countdown based on Microsoft Teams call / presence status";
            _chkTeamsEnable.Location = new Point(24, lblTeamsTitle.Bottom + 10);
            _chkTeamsEnable.AutoSize = true;
            _chkTeamsEnable.Checked = _settings.TeamsDetectionEnabled;
            _chkTeamsEnable.CheckedChanged += ChkTeamsEnable_CheckedChanged;
            cardTeams.Controls.Add(_chkTeamsEnable);

            _lblTeamsCurrentStatus = new Label();
            _lblTeamsCurrentStatus.Text = "Current Teams Status: Checking...";
            _lblTeamsCurrentStatus.Font = CreateUiFont(9f, FontStyle.Bold);
            _lblTeamsCurrentStatus.ForeColor = Color.FromArgb(120, 180, 255);
            _lblTeamsCurrentStatus.Location = new Point(24, _chkTeamsEnable.Bottom + 8);
            _lblTeamsCurrentStatus.AutoSize = true;
            cardTeams.Controls.Add(_lblTeamsCurrentStatus);

            Label lblTeamsSub = new Label();
            lblTeamsSub.Text = "Prevent screensaver and pause timer when Teams status is:";
            lblTeamsSub.ForeColor = ColTextSecondary;
            lblTeamsSub.Location = new Point(24, _lblTeamsCurrentStatus.Bottom + 8);
            lblTeamsSub.AutoSize = true;
            cardTeams.Controls.Add(lblTeamsSub);

            _chkTeamsInCall = new CheckBox();
            _chkTeamsInCall.Text = "🔴 In a Call / Meeting (Active audio/video stream or meeting window)";
            _chkTeamsInCall.Location = new Point(36, lblTeamsSub.Bottom + 8);
            _chkTeamsInCall.AutoSize = true;
            _chkTeamsInCall.CheckedChanged += TeamsStatusCheckbox_CheckedChanged;
            cardTeams.Controls.Add(_chkTeamsInCall);

            _chkTeamsPresenting = new CheckBox();
            _chkTeamsPresenting.Text = "🟣 Presenting / Sharing Screen";
            _chkTeamsPresenting.Location = new Point(36, _chkTeamsInCall.Bottom + 6);
            _chkTeamsPresenting.AutoSize = true;
            _chkTeamsPresenting.CheckedChanged += TeamsStatusCheckbox_CheckedChanged;
            cardTeams.Controls.Add(_chkTeamsPresenting);

            _chkTeamsBusy = new CheckBox();
            _chkTeamsBusy.Text = "🔴 Busy";
            _chkTeamsBusy.Location = new Point(36, _chkTeamsPresenting.Bottom + 6);
            _chkTeamsBusy.AutoSize = true;
            _chkTeamsBusy.CheckedChanged += TeamsStatusCheckbox_CheckedChanged;
            cardTeams.Controls.Add(_chkTeamsBusy);

            _chkTeamsDnd = new CheckBox();
            _chkTeamsDnd.Text = "⛔ Do Not Disturb / Out of Office";
            _chkTeamsDnd.Location = new Point(36, _chkTeamsBusy.Bottom + 6);
            _chkTeamsDnd.AutoSize = true;
            _chkTeamsDnd.CheckedChanged += TeamsStatusCheckbox_CheckedChanged;
            cardTeams.Controls.Add(_chkTeamsDnd);

            _chkTeamsAway = new CheckBox();
            _chkTeamsAway.Text = "🟡 Away / Be Right Back";
            _chkTeamsAway.Location = new Point(36, _chkTeamsDnd.Bottom + 6);
            _chkTeamsAway.AutoSize = true;
            _chkTeamsAway.CheckedChanged += TeamsStatusCheckbox_CheckedChanged;
            cardTeams.Controls.Add(_chkTeamsAway);

            cardTeams.Height = _chkTeamsAway.Bottom + 16;
            yOffset = cardTeams.Bottom + 16;

            // ========================================================
            // 6. Video & Media Playback Detection Card
            // ========================================================
            Panel cardMedia = CreateCard(contentPanel, ref yOffset, 120);

            Label lblMediaTitle = new Label();
            lblMediaTitle.Text = "VIDEO & MEDIA PLAYBACK DETECTION";
            lblMediaTitle.UseMnemonic = false;
            lblMediaTitle.Font = CreateUiFont(8.5f, FontStyle.Bold);
            lblMediaTitle.ForeColor = ColTextSecondary;
            lblMediaTitle.Location = new Point(24, 14);
            lblMediaTitle.AutoSize = true;
            cardMedia.Controls.Add(lblMediaTitle);

            _chkMediaEnable = new CheckBox();
            _chkMediaEnable.Text = "Pause for video / music after 5 seconds of playback (ignore brief notification sounds)";
            _chkMediaEnable.Location = new Point(24, lblMediaTitle.Bottom + 10);
            _chkMediaEnable.AutoSize = true;
            _chkMediaEnable.Checked = _settings.MediaPlaybackDetectionEnabled;
            _chkMediaEnable.CheckedChanged += ChkMediaEnable_CheckedChanged;
            cardMedia.Controls.Add(_chkMediaEnable);

            _lblMediaCurrentStatus = new Label();
            _lblMediaCurrentStatus.Text = "Current Status: Checking...";
            _lblMediaCurrentStatus.Font = CreateUiFont(9f, FontStyle.Bold);
            _lblMediaCurrentStatus.ForeColor = Color.FromArgb(120, 180, 255);
            _lblMediaCurrentStatus.Location = new Point(24, _chkMediaEnable.Bottom + 8);
            _lblMediaCurrentStatus.AutoSize = true;
            cardMedia.Controls.Add(_lblMediaCurrentStatus);

            cardMedia.Height = _lblMediaCurrentStatus.Bottom + 16;
            yOffset = cardMedia.Bottom + 16;

            // ========================================================
            // 7. Preferences & Wake-up Behavior
            // ========================================================
            Panel cardOptions = CreateCard(contentPanel, ref yOffset, 175);

            Label lblOptionsTitle = new Label();
            lblOptionsTitle.Text = "PREFERENCES & WAKE-UP BEHAVIOR";
            lblOptionsTitle.UseMnemonic = false;
            lblOptionsTitle.Font = CreateUiFont(8.5f, FontStyle.Bold);
            lblOptionsTitle.ForeColor = ColTextSecondary;
            lblOptionsTitle.Location = new Point(24, 14);
            lblOptionsTitle.AutoSize = true;
            cardOptions.Controls.Add(lblOptionsTitle);

            _chkStartWithWindows = new CheckBox();
            _chkStartWithWindows.Text = "Start automatically with Windows (minimized to system tray)";
            _chkStartWithWindows.Location = new Point(24, lblOptionsTitle.Bottom + 10);
            _chkStartWithWindows.AutoSize = true;
            _chkStartWithWindows.Checked = _settings.StartWithWindows;
            _chkStartWithWindows.CheckedChanged += (s, e) => { _settings.StartWithWindows = _chkStartWithWindows.Checked; _settings.Save(); };
            cardOptions.Controls.Add(_chkStartWithWindows);

            _chkMinimizeToTray = new CheckBox();
            _chkMinimizeToTray.Text = "Closing this window minimizes to System Tray (keep running)";
            _chkMinimizeToTray.Location = new Point(24, _chkStartWithWindows.Bottom + 8);
            _chkMinimizeToTray.AutoSize = true;
            _chkMinimizeToTray.Checked = _settings.MinimizeToTrayOnClose;
            _chkMinimizeToTray.CheckedChanged += (s, e) => { _settings.MinimizeToTrayOnClose = _chkMinimizeToTray.Checked; _settings.Save(); };
            cardOptions.Controls.Add(_chkMinimizeToTray);

            _chkHotkey = new CheckBox();
            _chkHotkey.Text = "Instant Trigger Hotkey: Ctrl + Alt + B";
            _chkHotkey.Location = new Point(24, _chkMinimizeToTray.Bottom + 8);
            _chkHotkey.AutoSize = true;
            _chkHotkey.Checked = _settings.HotkeyEnabled;
            _chkHotkey.CheckedChanged += ChkHotkey_CheckedChanged;
            cardOptions.Controls.Add(_chkHotkey);

            Label lblSens = new Label();
            lblSens.Text = "Mouse Wake Sensitivity:";
            lblSens.Location = new Point(24, _chkHotkey.Bottom + 12);
            lblSens.AutoSize = true;
            cardOptions.Controls.Add(lblSens);

            _cmbSensitivity = new ComboBox();
            _cmbSensitivity.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbSensitivity.BackColor = ColButtonDark;
            _cmbSensitivity.ForeColor = ColTextPrimary;
            _cmbSensitivity.Items.AddRange(new object[] { "Sensitive (4 px move)", "Normal (10 px move)", "Firm (25 px move - ignores desk bumps)" });
            if (_settings.WakeSensitivityPixels <= 5) _cmbSensitivity.SelectedIndex = 0;
            else if (_settings.WakeSensitivityPixels >= 20) _cmbSensitivity.SelectedIndex = 2;
            else _cmbSensitivity.SelectedIndex = 1;
            _cmbSensitivity.Location = new Point(lblSens.Right + 12, lblSens.Top - 3);
            _cmbSensitivity.Width = 240;
            _cmbSensitivity.SelectedIndexChanged += CmbSensitivity_SelectedIndexChanged;
            cardOptions.Controls.Add(_cmbSensitivity);

            cardOptions.Height = _cmbSensitivity.Bottom + 18;
            yOffset = cardOptions.Bottom + 24;

            Panel cardUpdates = CreateCard(contentPanel, ref yOffset, 130);
            Label lblVersion = new Label();
            lblVersion.Text = "APP UPDATES - Installed v" + UpdateService.VersionText;
            lblVersion.Font = CreateUiFont(9f, FontStyle.Bold);
            lblVersion.ForeColor = ColTextSecondary;
            lblVersion.Location = new Point(24, 16);
            lblVersion.AutoSize = true;
            cardUpdates.Controls.Add(lblVersion);

            _btnCheckUpdates = CreateStyledButton("Check for Updates", ColAccent, Color.Black, true);
            _btnCheckUpdates.Location = new Point(24, lblVersion.Bottom + 14);
            _btnCheckUpdates.Size = new Size(190, 34);
            _btnCheckUpdates.Click += CheckUpdates_Click;
            cardUpdates.Controls.Add(_btnCheckUpdates);

            _btnDownloadUpdate = CreateStyledButton("Download Update", ColButtonDark, ColTextPrimary, false);
            _btnDownloadUpdate.Location = new Point(_btnCheckUpdates.Right + 12, _btnCheckUpdates.Top);
            _btnDownloadUpdate.Size = new Size(170, 34);
            _btnDownloadUpdate.Enabled = false;
            _btnDownloadUpdate.Click += DownloadUpdate_Click;
            cardUpdates.Controls.Add(_btnDownloadUpdate);

            _lblUpdateStatus = new Label();
            _lblUpdateStatus.Text = "Checks GitHub releases. Downloads open in your browser; replace the EXE manually.";
            _lblUpdateStatus.Location = new Point(24, _btnCheckUpdates.Bottom + 10);
            _lblUpdateStatus.Size = new Size(cardUpdates.Width - 48, 34);
            _lblUpdateStatus.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _lblUpdateStatus.ForeColor = ColTextSecondary;
            cardUpdates.Controls.Add(_lblUpdateStatus);
            cardUpdates.Height = _lblUpdateStatus.Bottom + 16;

            yOffset = cardUpdates.Bottom + 16;
            Panel cardDiagnostics = CreateCard(contentPanel, ref yOffset, 145);
            _chkDiagnostics = new CheckBox();
            _chkDiagnostics.Text = "Enable diagnostic logging (for troubleshooting)";
            _chkDiagnostics.Location = new Point(24, 16);
            _chkDiagnostics.AutoSize = true;
            _chkDiagnostics.Checked = _settings.DiagnosticsEnabled;
            _chkDiagnostics.CheckedChanged += (s, e) =>
            {
                _settings.DiagnosticsEnabled = _chkDiagnostics.Checked;
                _settings.Save();
                DiagnosticLog.SetEnabled(_settings.DiagnosticsEnabled);
                LogDiagnosticContext();
            };
            cardDiagnostics.Controls.Add(_chkDiagnostics);

            Label lblDiagnostics = new Label();
            lblDiagnostics.Text = "Local, size-limited logs: wake reasons and display events. No typed text, key codes, window titles, or automatic uploads.";
            lblDiagnostics.Location = new Point(24, _chkDiagnostics.Bottom + 8);
            lblDiagnostics.Size = new Size(cardDiagnostics.Width - 48, 34);
            lblDiagnostics.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            lblDiagnostics.ForeColor = ColTextSecondary;
            cardDiagnostics.Controls.Add(lblDiagnostics);

            Button saveDiagnostics = CreateStyledButton("Save Diagnostic Log...", ColButtonDark, ColTextPrimary, false);
            saveDiagnostics.Location = new Point(24, lblDiagnostics.Bottom + 10);
            saveDiagnostics.Size = new Size(200, 34);
            saveDiagnostics.Click += SaveDiagnosticLog_Click;
            cardDiagnostics.Controls.Add(saveDiagnostics);
            cardDiagnostics.Height = saveDiagnostics.Bottom + 16;

            // Form Event Handlers
            this.FormClosing += MainForm_FormClosing;
            this.Resize += MainForm_Resize;
        }

        private void LogDiagnosticContext()
        {
            if (!DiagnosticLog.Enabled) return;
            DiagnosticLog.Write("session.settings", "timeoutMinutes=" + _settings.TimeoutMinutes +
                " idleMode=" + _settings.IdleMode + " action=" + _settings.ScreenAction +
                " sensitivity=" + _settings.WakeSensitivityPixels +
                " controllers=" + (_controllerWatcher == null ? 0 : _controllerWatcher.ConnectedCount) +
                " raw=" + (_inputWatcher != null && _inputWatcher.IsRawInputRegistered));
            foreach (KeyValuePair<string, Rectangle> display in DisplayHelper.GetCurrentMonitorBounds())
                DiagnosticLog.Write("session.display", "display=" + display.Key + " bounds=" + display.Value);
        }

        private void SaveDiagnosticLog_Click(object sender, EventArgs e)
        {
            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Title = "Save OLED Saver Diagnostic Log";
                dialog.FileName = "OLEDSaver-diagnostics.txt";
                dialog.Filter = "Text files (*.txt)|*.txt";
                dialog.DefaultExt = "txt";
                dialog.AddExtension = true;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    DiagnosticLog.Export(dialog.FileName);
                    MessageBox.Show(this, "Diagnostic log saved. You can turn logging off and share the text file.",
                        "OLED Saver Diagnostics", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "OLED Saver Diagnostics", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private Panel CreateCard(Panel parent, ref int yOffset, int height)
        {
            Panel card = new Panel();
            card.Location = new Point(24, yOffset);
            card.Size = new Size(parent.ClientSize.Width - 48, height);
            card.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            card.BackColor = ColCard;
            card.Paint += (s, pe) =>
            {
                using (Pen pen = new Pen(ColCardBorder, 1))
                {
                    pe.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
                }
            };
            parent.Controls.Add(card);
            yOffset += height;
            return card;
        }

        private async void CheckUpdates_Click(object sender, EventArgs e)
        {
            if (_updateBusy) return;
            _updateBusy = true;
            _btnCheckUpdates.Enabled = false;
            _btnDownloadUpdate.Enabled = false;
            _availableUpdate = null;
            try
            {
                _lblUpdateStatus.Text = "Checking GitHub releases...";
                _availableUpdate = await UpdateService.CheckAsync();
                if (IsDisposed) return;
                _lblUpdateStatus.Text = _availableUpdate == null
                    ? "You're up to date (v" + UpdateService.VersionText + ")."
                    : "v" + _availableUpdate.Version.ToString(3) + " is available. Download it, then replace the EXE manually.";
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    _lblUpdateStatus.Text = "Could not check for updates. Please try again later.";
                    MessageBox.Show(this, ex.Message, "OLED Saver Update", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                if (!IsDisposed)
                {
                    _updateBusy = false;
                    _inputWatcher.ResetTimer();
                    _btnCheckUpdates.Enabled = true;
                    _btnDownloadUpdate.Enabled = _availableUpdate != null;
                }
            }
        }

        private void DownloadUpdate_Click(object sender, EventArgs e)
        {
            if (_availableUpdate == null || _updateBusy) return;
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_availableUpdate.DownloadUrl)
                {
                    UseShellExecute = true
                });
                _lblUpdateStatus.Text = "Download opened. Exit OLED Saver, replace its EXE, then reopen. Settings are kept.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message + "\r\n\r\nDownloads: " + UpdateService.ReleasesUrl,
                    "OLED Saver Update", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private Button CreateStyledButton(string text, Color bg, Color fg, bool isAccent)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.BackColor = bg;
            btn.ForeColor = fg;
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderSize = 0;
            btn.Font = CreateUiFont(9f, isAccent ? FontStyle.Bold : FontStyle.Regular);
            btn.Cursor = Cursors.Hand;
            return btn;
        }

        private Font CreateUiFont(float points, FontStyle style = FontStyle.Regular)
        {
            // Build at 96 DPI; point fonts would already grow before the control bounds are scaled.
            Font font = new Font("Segoe UI", points * 96f / 72f, style, GraphicsUnit.Pixel);
            _uiFonts.Add(font);
            return font;
        }

        private int ReadWindowDpi()
        {
            try { return (int)GetDpiForWindow(Handle); }
            catch (EntryPointNotFoundException)
            {
                using (Graphics graphics = CreateGraphics()) { return (int)Math.Round(graphics.DpiX); }
            }
        }

        private void CaptureUiLayout(Control parent)
        {
            _uiLayout.Add(new UiLayout { Control = parent, Bounds = parent.Bounds,
                Padding = parent.Padding, FontSize = parent.Font.Size, FontStyle = parent.Font.Style });
            foreach (Control child in parent.Controls) CaptureUiLayout(child);
        }

        internal void ApplyUiDpi(int dpi)
        {
            if (!_uiReady || dpi <= 0) return;
            float factor = dpi / 96f;
            List<Font> fonts = new List<Font>();
            foreach (UiLayout layout in _uiLayout)
            {
                fonts.Add(new Font("Segoe UI", layout.FontSize * factor, layout.FontStyle, GraphicsUnit.Pixel));
                layout.Control.SuspendLayout();
            }
            try
            {
                foreach (UiLayout layout in _uiLayout)
                {
                    Panel panel = layout.Control as Panel;
                    if (panel != null && panel.AutoScroll) panel.AutoScrollPosition = Point.Empty;
                }
                for (int i = 0; i < _uiLayout.Count; i++)
                {
                    UiLayout layout = _uiLayout[i];
                    Control control = layout.Control;
                    control.Font = fonts[i];
                    control.Padding = new Padding((int)Math.Round(layout.Padding.Left * factor),
                        (int)Math.Round(layout.Padding.Top * factor), (int)Math.Round(layout.Padding.Right * factor),
                        (int)Math.Round(layout.Padding.Bottom * factor));
                    if (control != this)
                        control.Bounds = new Rectangle((int)Math.Round(layout.Bounds.X * factor),
                            (int)Math.Round(layout.Bounds.Y * factor), (int)Math.Round(layout.Bounds.Width * factor),
                            (int)Math.Round(layout.Bounds.Height * factor));
                }
                _uiDpi = dpi;
                if (WindowState == FormWindowState.Normal)
                    Size = new Size((int)Math.Round(_uiLayout[0].Bounds.Width * factor),
                        (int)Math.Round(_uiLayout[0].Bounds.Height * factor));
            }
            finally
            {
                for (int i = _uiLayout.Count - 1; i >= 0; i--) _uiLayout[i].Control.ResumeLayout(true);
            }
            foreach (Font font in _uiFonts) font.Dispose();
            _uiFonts.Clear();
            _uiFonts.AddRange(fonts);
            FitUiToWorkingArea(Screen.FromHandle(Handle).WorkingArea);
            LayoutCards();
        }

        private void LayoutCards()
        {
            if (!_uiReady) return;
            int margin = (int)Math.Round(24f * _uiDpi / 96f);
            foreach (UiLayout layout in _uiLayout)
            {
                Panel panel = layout.Control as Panel;
                if (panel == null || !panel.AutoScroll) continue;
                foreach (Control card in panel.Controls)
                    card.Width = Math.Max(1, panel.ClientSize.Width - margin * 2);
            }
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            LayoutCards();
        }

        private void FitUiToWorkingArea(Rectangle workingArea)
        {
            MinimumSize = new Size(Math.Min((int)Math.Round(680f * _uiDpi / 96f), workingArea.Width),
                Math.Min((int)Math.Round(750f * _uiDpi / 96f), workingArea.Height));
            if (WindowState == FormWindowState.Normal)
                Size = new Size(Math.Min(Width, workingArea.Width), Math.Min(Height, workingArea.Height));
        }

        private void InitializeTray()
        {
            _trayMenu = new ContextMenuStrip();
            _trayMenu.Items.Add("Open OLED Saver", null, (s, e) => RestoreFromTray());
            _trayMenu.Items.Add(new ToolStripSeparator());

            _trayActionItem = new ToolStripMenuItem("⏻ Blackout Now (Ctrl+Alt+B)");
            _trayActionItem.Click += (s, e) => TriggerBlackoutNow();
            _trayMenu.Items.Add(_trayActionItem);

            ToolStripMenuItem pauseItem = new ToolStripMenuItem("❚❚ Pause Timer");
            pauseItem.Click += (s, e) => TogglePause();
            _trayMenu.Items.Add(pauseItem);

            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add("Exit OLED Saver", null, (s, e) => ExitApplication());

            _trayIcon = new NotifyIcon();
            _trayIcon.Text = "OLED Blackout Saver - Active";
            _trayIcon.Visible = true;
            _trayIcon.ContextMenuStrip = _trayMenu;
            _trayIcon.DoubleClick += (s, e) => RestoreFromTray();

            try
            {
                if (this.Icon != null)
                {
                    _trayIcon.Icon = this.Icon;
                }
                else if (System.IO.File.Exists("app.ico"))
                {
                    _trayIcon.Icon = new Icon("app.ico");
                }
                else
                {
                    _trayIcon.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                }
            }
            catch
            {
                _trayIcon.Icon = SystemIcons.Application;
            }
        }

        private void InitializeInputAndBlackout()
        {
            _inputWatcher = new InputWatcher(this.Handle);
            _blackoutManager = new BlackoutManager(this.Handle);
            _controllerWatcher = new ControllerWatcher();
            _blackoutManager.ControllerActive = () => _controllerWatcher.IsActive;

            // Wake up immediately when physical keyboard input is detected
            _inputWatcher.KeyboardActivityDetected += (s, e) =>
            {
                if (_blackoutManager != null && _blackoutManager.IsBlackoutActive)
                {
                    string source = _inputWatcher.LastKeyboardSource;
                    this.BeginInvoke((Action)(() => _blackoutManager.HandleKeyboardActivity(source)));
                }
            };

            // Wake up immediately when physical mouse input is detected
            _inputWatcher.MouseActivityDetected += (s, e) =>
            {
                if (_blackoutManager != null)
                {
                    _blackoutManager.HandleMouseActivity(e);
                }
            };

            _blackoutManager.BlackoutStarted += (s, e) =>
            {
                this.BeginInvoke((Action)(() =>
                {
                    _lblStatusBadge.Text = (_blackoutManager.IsHardwarePowerOff) ? "● SCREENS OFF" : "● BLACKOUT";
                    _lblStatusBadge.ForeColor = ColAccent;
                    _lblStatusBadge.BackColor = Color.FromArgb(16, 45, 38);

                    // Auto-hide MainForm while overlay is active so the primary screen is 100% black
                    if (!_blackoutManager.IsHardwarePowerOff && this.Visible && this.WindowState != FormWindowState.Minimized)
                    {
                        _wasVisibleBeforeBlackout = true;
                        this.Hide();
                    }
                    else
                    {
                        _wasVisibleBeforeBlackout = false;
                    }
                }));
            };

            _blackoutManager.BlackoutEnded += (s, e) =>
            {
                _lastWakeTick = Environment.TickCount;
                if (_inputWatcher != null)
                {
                    _inputWatcher.ResetTimer();
                }
                this.BeginInvoke((Action)(() =>
                {
                    UpdateStatusBadge();

                    // Restore MainForm if it was open before blackout
                    if (_wasVisibleBeforeBlackout)
                    {
                        this.Show();
                        this.WindowState = FormWindowState.Normal;
                        this.BringToFront();
                        this.Activate();
                        _wasVisibleBeforeBlackout = false;
                    }
                }));
            };

            _teamsWatcher = new TeamsWatcher();
            _teamsWatcher.StatusChanged += (s, e) =>
            {
                try
                {
                    this.BeginInvoke((Action)(() => UpdateTeamsUI()));
                }
                catch
                {
                }
            };

            _mediaWatcher = new MediaPlaybackWatcher();
            _mediaWatcher.PlaybackChanged += (s, e) =>
            {
                try
                {
                    this.BeginInvoke((Action)(() => UpdateMediaUI()));
                }
                catch
                {
                }
            };

            UpdateHotkey();
        }

        private void LoadDisplays()
        {
            _displays = DisplayHelper.GetConnectedDisplays(_settings.SelectedDisplayIds);
            RenderDisplaySelection();
        }

        private void RenderDisplaySelection()
        {
            bool fallbackToAll = !_displays.Exists(d => d.IsSelected);
            bool powerOff = _settings.ScreenAction == "HardwarePowerOff";
            _loadingDisplays = true;
            _clbDisplays.BeginUpdate();
            try
            {
                _clbDisplays.Items.Clear();
                foreach (DisplayInfo d in _displays)
                    _clbDisplays.Items.Add(d.DisplayText, powerOff || fallbackToAll || d.IsSelected);
            }
            finally
            {
                _clbDisplays.EndUpdate();
                _loadingDisplays = false;
            }
            if (!powerOff)
                _lblDisplaysTitle.Text = fallbackToAll
                    ? "TARGET DISPLAYS TO BLACKOUT (ALL DISPLAYS - DEFAULT)"
                    : "TARGET DISPLAYS TO BLACKOUT (OVERLAY MODE)";
        }

        private void ClbDisplays_ItemCheck(object sender, ItemCheckEventArgs e)
        {
            if (_loadingDisplays) return;
            if (e.Index >= 0 && e.Index < _displays.Count)
            {
                for (int i = 0; i < _displays.Count; i++)
                    _displays[i].IsSelected = _clbDisplays.GetItemChecked(i);
                _displays[e.Index].IsSelected = (e.NewValue == CheckState.Checked);
                SaveSelectedDisplays();
                // ItemCheck fires before the check state is committed.
                BeginInvoke(new Action(() => { if (!IsDisposed) LoadDisplays(); }));
            }
        }

        private void SetAllDisplaysChecked(bool checkedState)
        {
            foreach (DisplayInfo d in _displays) d.IsSelected = checkedState;
            SaveSelectedDisplays();
            LoadDisplays();
        }

        private void SaveSelectedDisplays()
        {
            _settings.SelectedDisplayIds = new List<string>();
            foreach (DisplayInfo d in _displays)
            {
                if (d.IsSelected)
                {
                    _settings.SelectedDisplayIds.Add(d.DeviceId);
                }
            }
            _settings.Save();
        }

        private void ScreenActionMode_CheckedChanged(object sender, EventArgs e)
        {
            if (_rbActionPowerOff.Checked)
            {
                _settings.ScreenAction = "HardwarePowerOff";
            }
            else
            {
                _settings.ScreenAction = "BlackoutOverlay";
            }
            _settings.Save();
            UpdateActionUI();
        }

        private void UpdateActionUI()
        {
            bool isPowerOff = (_settings.ScreenAction == "HardwarePowerOff");

            if (isPowerOff)
            {
                _lblActionHint.Text = "⚡ Hardware Screen Power Off puts all connected monitors into DPMS standby (No Signal). Move mouse or tap any key to wake.";
                _lblActionHint.ForeColor = ColWarning;
                _btnBlackoutNow.Text = "⚡ Turn Off Screens Now";
                if (_trayActionItem != null) _trayActionItem.Text = "⚡ Turn Off Screens Now (Ctrl+Alt+B)";
                _lblDisplaysTitle.Text = "TARGET DISPLAYS (NOT APPLICABLE — HARDWARE STANDBY TURNS OFF ALL DISPLAYS)";
                _lblDisplaysTitle.ForeColor = Color.FromArgb(125, 130, 145);

                // Disable display selection since hardware standby inherently affects all screens
                _clbDisplays.Enabled = false;
                _clbDisplays.BackColor = Color.FromArgb(18, 22, 30);
                _clbDisplays.ForeColor = Color.FromArgb(100, 105, 115);

                _btnSelectAllDisplays.Enabled = false;
                _btnClearAllDisplays.Enabled = false;
                _btnRefreshDisplays.Enabled = false;

                _btnSelectAllDisplays.ForeColor = Color.FromArgb(90, 95, 105);
                _btnClearAllDisplays.ForeColor = Color.FromArgb(90, 95, 105);
                _btnRefreshDisplays.ForeColor = Color.FromArgb(90, 95, 105);
            }
            else
            {
                _lblActionHint.Text = "🌟 Pure OLED Blackout Overlay shuts off OLED pixels with 0ms resume on selected monitors.";
                _lblActionHint.ForeColor = ColAccent;
                _btnBlackoutNow.Text = "⏻ Blackout Now";
                if (_trayActionItem != null) _trayActionItem.Text = "⏻ Blackout Now (Ctrl+Alt+B)";
                _lblDisplaysTitle.Text = "TARGET DISPLAYS TO BLACKOUT (OVERLAY MODE)";
                _lblDisplaysTitle.ForeColor = ColTextSecondary;

                // Re-enable display selection for overlay mode
                _clbDisplays.Enabled = true;
                _clbDisplays.BackColor = ColButtonDark;
                _clbDisplays.ForeColor = ColTextPrimary;

                _btnSelectAllDisplays.Enabled = true;
                _btnClearAllDisplays.Enabled = true;
                _btnRefreshDisplays.Enabled = true;

                _btnSelectAllDisplays.ForeColor = ColTextPrimary;
                _btnClearAllDisplays.ForeColor = ColTextPrimary;
                _btnRefreshDisplays.ForeColor = ColTextSecondary;
            }
            LoadDisplays();
        }

        private void ApplySettingsToUI()
        {
            _numMinutes.Value = Math.Max(1, Math.Min(180, _settings.TimeoutMinutes));
            _rbKeyboardOnly.Checked = (_settings.IdleMode == "KeyboardOnly");
            _rbKeyboardAndMouse.Checked = (_settings.IdleMode != "KeyboardOnly");
            _rbActionPowerOff.Checked = (_settings.ScreenAction == "HardwarePowerOff");
            _rbActionBlackout.Checked = (_settings.ScreenAction != "HardwarePowerOff");
            _chkStartWithWindows.Checked = _settings.StartWithWindows;
            _chkMinimizeToTray.Checked = _settings.MinimizeToTrayOnClose;
            _chkHotkey.Checked = _settings.HotkeyEnabled;

            _chkTeamsEnable.Checked = _settings.TeamsDetectionEnabled;
            if (_settings.TeamsPreventStatuses == null)
            {
                _settings.TeamsPreventStatuses = new List<string> { "InACall", "Presenting", "Busy" };
            }
            ApplyTeamsSettingsToUI();
            UpdateTeamsUI();

            _chkMediaEnable.Checked = _settings.MediaPlaybackDetectionEnabled;
            UpdateMediaUI();

            UpdateActionUI();
            UpdateStatusBadge();
        }

        private void ApplyTeamsSettingsToUI()
        {
            _applyingTeamsSettings = true;
            try
            {
                _chkTeamsInCall.Checked = _settings.TeamsPreventStatuses.Contains("InACall");
                _chkTeamsPresenting.Checked = _settings.TeamsPreventStatuses.Contains("Presenting");
                _chkTeamsBusy.Checked = _settings.TeamsPreventStatuses.Contains("Busy");
                _chkTeamsDnd.Checked = _settings.TeamsPreventStatuses.Contains("DoNotDisturb");
                _chkTeamsAway.Checked = _settings.TeamsPreventStatuses.Contains("Away");
            }
            finally
            {
                _applyingTeamsSettings = false;
            }
        }

        private void ChkTeamsEnable_CheckedChanged(object sender, EventArgs e)
        {
            _settings.TeamsDetectionEnabled = _chkTeamsEnable.Checked;
            _settings.Save();
            UpdateTeamsUI();
        }

        private bool _applyingTeamsSettings;

        private void TeamsStatusCheckbox_CheckedChanged(object sender, EventArgs e)
        {
            if (_applyingTeamsSettings) return;

            List<string> list = new List<string>();
            if (_chkTeamsInCall.Checked) list.Add("InACall");
            if (_chkTeamsPresenting.Checked) list.Add("Presenting");
            if (_chkTeamsBusy.Checked) list.Add("Busy");
            if (_chkTeamsDnd.Checked) list.Add("DoNotDisturb");
            if (_chkTeamsAway.Checked) list.Add("Away");

            _settings.TeamsPreventStatuses = list;
            _settings.Save();
            UpdateTeamsUI();
        }

        private void UpdateTeamsUI()
        {
            if (_teamsWatcher == null || _lblTeamsCurrentStatus == null) return;

            string statusName = _teamsWatcher.StatusDisplayName;
            _lblTeamsCurrentStatus.Text = "Current Teams Status: " + statusName;

            bool isBlocking = _settings.TeamsDetectionEnabled && 
                              _teamsWatcher.IsPreventingBlackout(_settings.TeamsPreventStatuses);

            if (isBlocking)
            {
                _lblTeamsCurrentStatus.ForeColor = ColAccent;
            }
            else
            {
                _lblTeamsCurrentStatus.ForeColor = Color.FromArgb(120, 180, 255);
            }

            bool enabled = _settings.TeamsDetectionEnabled;
            _chkTeamsInCall.Enabled = enabled;
            _chkTeamsPresenting.Enabled = enabled;
            _chkTeamsBusy.Enabled = enabled;
            _chkTeamsDnd.Enabled = enabled;
            _chkTeamsAway.Enabled = enabled;
        }

        private void ChkMediaEnable_CheckedChanged(object sender, EventArgs e)
        {
            _settings.MediaPlaybackDetectionEnabled = _chkMediaEnable.Checked;
            _settings.Save();
            UpdateMediaUI();
        }

        private void UpdateMediaUI()
        {
            if (_mediaWatcher == null || _lblMediaCurrentStatus == null) return;

            string statusName = _mediaWatcher.StatusDisplayName;
            _lblMediaCurrentStatus.Text = "Current Status: " + statusName;

            if (_settings.MediaPlaybackDetectionEnabled && _mediaWatcher.IsMediaPlaying)
            {
                _lblMediaCurrentStatus.ForeColor = ColAccent;
            }
            else
            {
                _lblMediaCurrentStatus.ForeColor = Color.FromArgb(120, 180, 255);
            }
        }

        private void NumMinutes_ValueChanged(object sender, EventArgs e)
        {
            _settings.TimeoutMinutes = (int)_numMinutes.Value;
            _settings.Save();
        }

        private void TriggerMode_CheckedChanged(object sender, EventArgs e)
        {
            _settings.IdleMode = _rbKeyboardOnly.Checked ? "KeyboardOnly" : "KeyboardAndMouse";
            _settings.Save();
        }

        private void CmbSensitivity_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_cmbSensitivity.SelectedIndex == 0) _settings.WakeSensitivityPixels = 4;
            else if (_cmbSensitivity.SelectedIndex == 2) _settings.WakeSensitivityPixels = 25;
            else _settings.WakeSensitivityPixels = 10;
            _settings.Save();
        }

        private void ChkHotkey_CheckedChanged(object sender, EventArgs e)
        {
            _settings.HotkeyEnabled = _chkHotkey.Checked;
            _settings.Save();
            UpdateHotkey();
        }

        private void UpdateHotkey()
        {
            if (_settings.HotkeyEnabled && !_isHotKeyRegistered)
            {
                _isHotKeyRegistered = RegisterHotKey(this.Handle, HOTKEY_ID, MOD_CONTROL | MOD_ALT, (int)Keys.B);
            }
            else if (!_settings.HotkeyEnabled && _isHotKeyRegistered)
            {
                UnregisterHotKey(this.Handle, HOTKEY_ID);
                _isHotKeyRegistered = false;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x02E0 && _uiReady) // WM_DPICHANGED
            {
                ApplyUiDpi((int)(m.WParam.ToInt64() & 0xffff));
                if (m.LParam != IntPtr.Zero)
                {
                    NativeRect rect = (NativeRect)Marshal.PtrToStructure(m.LParam, typeof(NativeRect));
                    Rectangle suggested = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
                    FitUiToWorkingArea(Screen.FromRectangle(suggested).WorkingArea);
                    Bounds = suggested;
                }
                return;
            }
            if (m.Msg == 0x0219 || m.Msg == 0x0218) // WM_DEVICECHANGE / WM_POWERBROADCAST
                DiagnosticLog.Write("windows.device-power", "message=" + m.Msg + " event=" + m.WParam.ToInt64());
            if (m.Msg == 0x007E) // WM_DISPLAYCHANGE
            {
                DiagnosticLog.Write("windows.display-change", "bitsPerPixel=" + m.WParam.ToInt64() +
                    " packedSize=" + m.LParam.ToInt64());
                if (_inputWatcher != null) _inputWatcher.ResetMousePosition();
                if (_blackoutManager != null) _blackoutManager.RefreshDisplayBounds();
            }

            if (m.Msg == BlackoutManager.WM_WAKE_BLACKOUT)
            {
                if (_blackoutManager != null) _blackoutManager.RequestWakeUp("watchdog-message");
                return;
            }

            if (Program.WM_SHOWME != 0 && (uint)m.Msg == Program.WM_SHOWME)
            {
                RestoreFromTray();
                return;
            }

            if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HOTKEY_ID)
            {
                if (_blackoutManager != null && _blackoutManager.IsBlackoutActive)
                    _blackoutManager.RequestWakeUp("hotkey");
                else
                    TriggerBlackoutNow("hotkey");
            }

            if (_inputWatcher != null)
            {
                _inputWatcher.ProcessWndProc(ref m);
            }

            base.WndProc(ref m);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            internal int Left, Top, Right, Bottom;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (_inputWatcher != null) _inputWatcher.RegisterInput(this.Handle);
            if (_blackoutManager != null) _blackoutManager.UpdateHostWindow(this.Handle);
            if (_settings != null) UpdateHotkey();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (_isHotKeyRegistered)
            {
                UnregisterHotKey(this.Handle, HOTKEY_ID);
                _isHotKeyRegistered = false;
            }
            base.OnHandleDestroyed(e);
        }

        private void UIUpdateTimer_Tick(object sender, EventArgs e)
        {
            if (_updateBusy)
            {
                _inputWatcher.ResetTimer();
                _lblCountdown.Text = "WAIT";
                _lblIdleDetails.Text = "Checking for updates. Idle protection resumes when finished.";
                return;
            }

            int controllers = _controllerWatcher.ConnectedCount;
            _lblControllerStatus.Text = controllers == 0
                ? "Controller: no Xbox-compatible gamepad connected"
                : string.Format("Controller: {0} connected - input counts in both idle modes", controllers);

            if (_blackoutManager.IsBlackoutActive)
            {
                _lblCountdown.Text = "00:00";
                _progressBar.Value = _progressBar.Maximum;
                _lblIdleDetails.Text = (_settings.ScreenAction == "HardwarePowerOff")
                    ? "Screens are in hardware standby (No Signal). Move mouse or press any key to resume."
                    : "Selected screens are pitch black. Move mouse or press any key to resume.";
                return;
            }

            // Cooldown guard: Never re-trigger blackout within 5 seconds of waking up!
            long msSinceWake = Environment.TickCount - _lastWakeTick;
            if (msSinceWake >= 0 && msSinceWake < 5000)
            {
                if (_inputWatcher != null) _inputWatcher.ResetTimer();
                return;
            }

            if (_isPaused)
            {
                _lblCountdown.Text = "PAUSED";
                _lblCountdown.ForeColor = ColWarning;
                _progressBar.Value = 0;
                _lblIdleDetails.Text = "Timer is paused. Click Resume to restart OLED saver.";
                return;
            }

            // Check if Video or Media playback prevents the screensaver from triggering
            if (_settings.MediaPlaybackDetectionEnabled && _mediaWatcher != null && _mediaWatcher.IsMediaPlaying)
            {
                if (_inputWatcher != null)
                {
                    _inputWatcher.ResetTimer();
                }

                _lblCountdown.Text = "PAUSED";
                _lblCountdown.ForeColor = Color.FromArgb(70, 160, 245);
                _progressBar.Value = 0;
                string mediaSource = !string.IsNullOrEmpty(_mediaWatcher.ActiveMediaSource) ? _mediaWatcher.ActiveMediaSource : "Active Playback";
                _lblIdleDetails.Text = string.Format("⏸ Paused by Video / Media ({0})", mediaSource);

                _lblStatusBadge.Text = "▶ MEDIA PLAYING";
                _lblStatusBadge.ForeColor = Color.FromArgb(120, 180, 255);
                _lblStatusBadge.BackColor = Color.FromArgb(20, 35, 60);

                string mediaTrayText = string.Format("OLED Saver - Playing ({0})", mediaSource);
                if (mediaTrayText.Length > 63) mediaTrayText = mediaTrayText.Substring(0, 63);
                _trayIcon.Text = mediaTrayText;
                return;
            }

            // Check if Microsoft Teams status prevents the screensaver from triggering
            if (_settings.TeamsDetectionEnabled && _teamsWatcher != null)
            {
                bool isBlocking = _teamsWatcher.IsPreventingBlackout(_settings.TeamsPreventStatuses);
                if (isBlocking)
                {
                    // Reset timer so it never counts down while Teams is in this status
                    if (_inputWatcher != null)
                    {
                        _inputWatcher.ResetTimer();
                    }

                    _lblCountdown.Text = "PAUSED";
                    _lblCountdown.ForeColor = Color.FromArgb(70, 160, 245);
                    _progressBar.Value = 0;
                    _lblIdleDetails.Text = string.Format("⏸ Paused by Microsoft Teams ({0})", _teamsWatcher.BlockingReasonDisplayName);

                    string badgeText = "⏸ TEAMS " + _teamsWatcher.PrimaryStatus.ToUpper();
                    if (badgeText.Length > 18) badgeText = "⏸ TEAMS ACTIVE";
                    _lblStatusBadge.Text = badgeText;
                    _lblStatusBadge.ForeColor = Color.FromArgb(120, 180, 255);
                    _lblStatusBadge.BackColor = Color.FromArgb(20, 35, 60);

                    string teamsTrayText = string.Format("OLED Saver - Paused ({0})", _teamsWatcher.PrimaryStatus);
                    if (teamsTrayText.Length > 63) teamsTrayText = teamsTrayText.Substring(0, 63);
                    _trayIcon.Text = teamsTrayText;
                    return;
                }
            }

            UpdateStatusBadge();
            TimeSpan idle = (_settings.IdleMode == "KeyboardOnly")
                ? _inputWatcher.GetKeyboardIdleTime()
                : _inputWatcher.GetSystemInputIdleTime();
            TimeSpan controllerIdle = _controllerWatcher.GetIdleTime();
            if (controllerIdle < idle) idle = controllerIdle;

            TimeSpan target = TimeSpan.FromMinutes(_settings.TimeoutMinutes);
            TimeSpan remaining = target - idle;

            if (remaining.TotalMilliseconds <= 0)
            {
                TriggerBlackoutNow("idle-timeout");
                return;
            }

            int remMin = (int)remaining.TotalMinutes;
            int remSec = remaining.Seconds;
            _lblCountdown.Text = string.Format("{0:D2}:{1:D2}", remMin, remSec);
            _lblCountdown.ForeColor = ColAccent;

            int idleMin = (int)idle.TotalMinutes;
            int idleSec = idle.Seconds;
            _lblIdleDetails.Text = string.Format("Idle: {0:D2}:{1:D2} • Target: {2} min ({3})",
                idleMin, idleSec, _settings.TimeoutMinutes, _settings.IdleMode == "KeyboardOnly" ? "No typing" : "No input");

            double pct = idle.TotalMilliseconds / target.TotalMilliseconds;
            if (pct < 0) pct = 0;
            if (pct > 1) pct = 1;
            _progressBar.Value = (int)(pct * _progressBar.Maximum);

            string actionLabel = (_settings.ScreenAction == "HardwarePowerOff") ? "Off" : "Blank";
            string trayText = string.Format("OLED Saver - {0} in {1:D2}:{2:D2}", actionLabel, remMin, remSec);
            if (trayText.Length > 63) trayText = trayText.Substring(0, 63);
            _trayIcon.Text = trayText;
        }

        public void TriggerBlackoutNow(string source = "manual")
        {
            if (_updateBusy) return;
            if (_blackoutManager.IsBlackoutActive) return;

            // Never re-trigger within 3 seconds of waking up
            long msSinceWake = Environment.TickCount - _lastWakeTick;
            if (msSinceWake >= 0 && msSinceWake < 3000) return;

            // Immediately reset idle timer so it never loops
            if (_inputWatcher != null)
            {
                _inputWatcher.ResetTimer();
            }

            List<string> targetDevices = new List<string>();
            foreach (DisplayInfo display in _displays)
                if (display.IsSelected) targetDevices.Add(display.DeviceName);
            bool allDisplays = targetDevices.Count == 0 || targetDevices.Count == _displays.Count;

            DiagnosticLog.Write("blackout.trigger", "source=" + source);
            LogDiagnosticContext();
            _blackoutManager.UseRawMouseInput = _inputWatcher.IsRawInputRegistered;
            _blackoutManager.StartAction(_settings.ScreenAction, targetDevices, allDisplays, _settings.WakeSensitivityPixels);
        }

        private void TogglePause()
        {
            _isPaused = !_isPaused;
            if (_isPaused)
            {
                _btnPauseResume.Text = "▶ Resume Timer";
                _btnPauseResume.BackColor = Color.FromArgb(70, 50, 15);
                _btnPauseResume.ForeColor = ColWarning;
            }
            else
            {
                _btnPauseResume.Text = "❚❚ Pause Timer";
                _btnPauseResume.BackColor = ColButtonDark;
                _btnPauseResume.ForeColor = ColTextPrimary;
                if (_inputWatcher != null) _inputWatcher.ResetTimer();
            }
            UpdateStatusBadge();
        }

        private void BtnPauseResume_Click(object sender, EventArgs e)
        {
            TogglePause();
        }

        private void UpdateStatusBadge()
        {
            if (_isPaused)
            {
                _lblStatusBadge.Text = "❚❚ PAUSED";
                _lblStatusBadge.ForeColor = ColWarning;
                _lblStatusBadge.BackColor = Color.FromArgb(48, 36, 12);
            }
            else if (_blackoutManager != null && _blackoutManager.IsBlackoutActive)
            {
                _lblStatusBadge.Text = (_blackoutManager.IsHardwarePowerOff) ? "● SCREENS OFF" : "● BLACKOUT";
                _lblStatusBadge.ForeColor = ColAccent;
                _lblStatusBadge.BackColor = Color.FromArgb(16, 45, 38);
            }
            else
            {
                _lblStatusBadge.Text = "● ACTIVE";
                _lblStatusBadge.ForeColor = ColAccent;
                _lblStatusBadge.BackColor = Color.FromArgb(16, 45, 38);
            }
        }

        protected override void SetVisibleCore(bool value)
        {
            if (_initialMinimized)
            {
                value = false;
                if (!this.IsHandleCreated) CreateHandle();
            }
            base.SetVisibleCore(value);
        }

        private void MainForm_Resize(object sender, EventArgs e)
        {
            if (this.WindowState == FormWindowState.Minimized && _settings.MinimizeToTrayOnClose)
            {
                this.Hide();
            }
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && _settings.MinimizeToTrayOnClose)
            {
                e.Cancel = true;
                this.Hide();
                _trayIcon.ShowBalloonTip(1500, "OLED Blackout Saver", "Running silently in background. Double-click tray icon to open.", ToolTipIcon.Info);
            }
        }

        private void RestoreFromTray()
        {
            _initialMinimized = false;
            this.Show();
            if (this.WindowState == FormWindowState.Minimized)
            {
                this.WindowState = FormWindowState.Normal;
            }
            this.BringToFront();
            this.Activate();
        }

        private void ExitApplication()
        {
            DiagnosticLog.Write("app.exit", "source=tray");
            _settings.MinimizeToTrayOnClose = false;
            if (_isHotKeyRegistered)
            {
                UnregisterHotKey(this.Handle, HOTKEY_ID);
                _isHotKeyRegistered = false;
            }
            if (_blackoutManager != null)
            {
                _blackoutManager.Dispose();
            }
            if (_inputWatcher != null)
            {
                _inputWatcher.Dispose();
            }
            if (_controllerWatcher != null) _controllerWatcher.Dispose();
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            Application.Exit();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_isHotKeyRegistered)
                {
                    UnregisterHotKey(this.Handle, HOTKEY_ID);
                }
                if (_uiUpdateTimer != null) _uiUpdateTimer.Dispose();
                if (_inputWatcher != null) _inputWatcher.Dispose();
                if (_controllerWatcher != null) _controllerWatcher.Dispose();
                if (_blackoutManager != null) _blackoutManager.Dispose();
                if (_teamsWatcher != null) _teamsWatcher.Dispose();
                if (_mediaWatcher != null) _mediaWatcher.Dispose();
                if (_trayIcon != null) _trayIcon.Dispose();
            }
            base.Dispose(disposing);
            if (disposing)
            {
                foreach (Font font in _uiFonts) font.Dispose();
                _uiFonts.Clear();
            }
        }
    }
}
