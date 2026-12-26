using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace RemoteDesk
{
    class ConnectResult
    {
        public bool Ok;
        public string Error;
    }

    // ------------------------------------------------------------------ Главное окно (новый интерфейс)
    class MainForm : Form
    {
        // Палитра
        static readonly Color BgColor = Color.FromArgb(243, 245, 249);
        static readonly Color SidebarColor = Color.FromArgb(30, 37, 50);
        static readonly Color SideItemColor = Color.FromArgb(38, 47, 64);
        static readonly Color SideHoverColor = Color.FromArgb(49, 60, 80);
        static readonly Color SideDownColor = Color.FromArgb(56, 69, 92);
        static readonly Color AccentColor = Color.FromArgb(45, 108, 223);
        static readonly Color AccentHoverColor = Color.FromArgb(58, 120, 235);
        static readonly Color AccentDownColor = Color.FromArgb(36, 92, 195);
        static readonly Color DangerColor = Color.FromArgb(192, 57, 43);
        static readonly Color DangerHoverColor = Color.FromArgb(208, 74, 59);
        static readonly Color DangerDownColor = Color.FromArgb(165, 45, 33);
        static readonly Color SecondaryColor = Color.FromArgb(232, 237, 245);
        static readonly Color SecondaryHoverColor = Color.FromArgb(218, 227, 240);
        static readonly Color SecondaryDownColor = Color.FromArgb(205, 216, 232);
        static readonly Color TextDark = Color.FromArgb(30, 37, 50);
        static readonly Color TextMuted = Color.FromArgb(107, 118, 134);
        static readonly Color TextFaint = Color.FromArgb(138, 148, 163);
        static readonly Color GreenColor = Color.FromArgb(30, 142, 62);
        static readonly Color SideText = Color.FromArgb(201, 210, 224);
        static readonly Color SideMuted = Color.FromArgb(154, 164, 178);

        // Каркас
        Panel sidebar;
        Panel content;
        Panel pnlConnectPage;
        Panel pnlServerPage;
        Button btnNavConnect;
        Button btnNavServer;
        Label lblSideStatus;
        Button btnTray;
        Button btnAbout;
        Button btnExitSide;

        // Страница «Подключиться»
        Panel pnlLoginArea;
        Panel pnlViewArea;
        Panel pnlLoginCard;
        Panel pnlChat;
        Panel pnlChatCard;
        Panel pnlClientInput;
        Label lblTitleConnect;
        Label lblSubConnect;
        Label lblHint;
        Label lblEmptyHint;
        Label lblHostCaption;
        Label lblPassCaption;
        Label lblClientStatus;
        TextBox txtHost;
        TextBox txtClientPassword;
        TextBox txtClientChatLog;
        TextBox txtClientChatInput;
        CheckBox chkShowClientPassword;
        Button btnConnect;
        Button btnClientChatSend;
        ScreenView view;

        // Страница «Принять подключение»
        Panel pnlServerCard;
        Panel pnlServerChat;
        Panel pnlServerChatCard;
        Panel pnlServerInput;
        Label lblTitleServer;
        Label lblSubServer;
        Label lblPortCaption;
        Label lblPwdCaption;
        Label lblServerStatus;
        Label lblAddresses;
        Label lblServerHint;
        Label lblLogCaption;
        Label lblServerChatCaption;
        Label lblFirewall;
        Button btnFirewall;
        System.Windows.Forms.Timer firewallTimer;
        Panel pnlPermissionsCard;
        Label lblAllowCaption;
        Label lblPermissionsHint;
        CheckBox chkAllowMouse;
        CheckBox chkAllowKeyboard;
        CheckBox chkAllowChat;
        Button btnViewOnly;
        bool allowMouse = true;
        bool allowKeyboard = true;
        bool allowChat = true;
        bool loading;
        NumericUpDown numPort;
        TextBox txtServerPassword;
        TextBox txtServerLog;
        TextBox txtServerChatLog;
        TextBox txtServerChatInput;
        CheckBox chkShowServerPassword;
        Button btnCopyPassword;
        Button btnCopyAddress;
        Button btnServerStart;
        Button btnServerChatSend;

        // Логика
        RemoteServer server;
        RemoteClient client;
        NotifyIcon tray;
        ContextMenuStrip trayMenu;
        bool exiting;
        bool balloonShown;
        bool selftestMode;
        bool forceStartServer;
        bool autoFirewallPrompted;
        HashSet<int> vkSent;

        public MainForm(bool selftest)
        {
            selftestMode = selftest;
            vkSent = new HashSet<int>();

            Text = "RemoteDesk — удалённый доступ";
            ClientSize = new Size(1040, 680);
            MinimumSize = new Size(1060, 720);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9);
            BackColor = BgColor;
            Icon = SystemIcons.Application;

            BuildSidebar();

            content = new Panel();
            content.Dock = DockStyle.Fill;
            content.BackColor = BgColor;

            pnlConnectPage = new Panel();
            pnlConnectPage.Dock = DockStyle.Fill;
            pnlConnectPage.BackColor = BgColor;
            pnlServerPage = new Panel();
            pnlServerPage.Dock = DockStyle.Fill;
            pnlServerPage.BackColor = BgColor;
            pnlServerPage.Visible = false;

            BuildConnectPage();
            BuildServerPage();

            content.Controls.Add(pnlConnectPage);
            content.Controls.Add(pnlServerPage);
            Controls.Add(content);
            Controls.Add(sidebar);

            trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("Открыть", null, delegate { ShowFromTray(); });
            trayMenu.Items.Add("Выход", null, delegate { ExitProgram(); });
            tray = new NotifyIcon();
            tray.Icon = SystemIcons.Application;
            tray.Text = "RemoteDesk — удалённый доступ";
            tray.ContextMenuStrip = trayMenu;
            tray.DoubleClick += delegate { ShowFromTray(); };
            tray.Visible = true;

            server = new RemoteServer();
            server.OnLog += delegate(string m) { PostToUi(delegate { AppendServerLog(m); }); };
            server.OnClientConnected += delegate
            {
                PostToUi(delegate
                {
                    AppendServerLog("К этому компьютеру подключился пользователь.");
                    UpdateServerStatus();
                    try { tray.ShowBalloonTip(2500, "RemoteDesk", "К этому компьютеру подключился пользователь.", ToolTipIcon.Info); } catch { }
                });
            };
            server.OnClientDisconnected += delegate(string reason)
            {
                PostToUi(delegate
                {
                    AppendServerLog("Пользователь отключился: " + reason);
                    UpdateServerStatus();
                });
            };
            server.OnChat += delegate(string text)
            {
                PostToUi(delegate { AppendServerChat("Клиент: " + text); });
            };

            LoadSettings();
            ShowPage(false);
            LayoutServerPage();
            UpdateFirewallStatus();

            firewallTimer = new System.Windows.Forms.Timer();
            firewallTimer.Interval = 4000;
            firewallTimer.Tick += delegate
            {
                if (pnlServerPage.Visible) UpdateFirewallStatus();
            };
            firewallTimer.Start();

            Shown += delegate
            {
                LayoutServerPage();
                UpdateFirewallStatus();
                if (!selftestMode || forceStartServer) StartServer();
                MaybeAutoRequestFirewall();
            };
            FormClosing += OnFormClosing;
            FormClosed += OnFormClosed;
        }

        // Для автотестов интерфейса (--selftest-gui --page-server --start-server)
        public void ShowServerPageForTest()
        {
            ShowPage(true);
        }

        public void EnableServerForTest()
        {
            forceStartServer = true;
        }

        public void SetPortForTest(int port)
        {
            numPort.Value = port;
        }

        // ---------------------------------------------------------- Помощники оформления
        static void SetButtonStyle(Button b, Color back, Color fore, Color hover, Color down)
        {
            b.BackColor = back;
            b.ForeColor = fore;
            b.FlatAppearance.MouseOverBackColor = hover;
            b.FlatAppearance.MouseDownBackColor = down;
        }

        static Button MakeFlatButton(string text, Color back, Color fore, Color hover, Color down)
        {
            Button b = new Button();
            b.Text = text;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = back;
            b.ForeColor = fore;
            b.FlatAppearance.MouseOverBackColor = hover;
            b.FlatAppearance.MouseDownBackColor = down;
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            return b;
        }

        static Label MakeLabel(string text, int x, int y, Font font, Color color)
        {
            Label l = new Label();
            l.Text = text;
            l.Location = new Point(x, y);
            l.AutoSize = true;
            l.Font = font;
            l.ForeColor = color;
            l.BackColor = Color.Transparent;
            return l;
        }

        static TextBox MakeInput(int x, int y, int w, int h)
        {
            TextBox t = new TextBox();
            t.Location = new Point(x, y);
            t.Size = new Size(w, h);
            t.Font = new Font("Segoe UI", 10);
            t.BorderStyle = BorderStyle.FixedSingle;
            t.BackColor = Color.White;
            return t;
        }

        // ---------------------------------------------------------- Боковое меню
        void BuildSidebar()
        {
            sidebar = new Panel();
            sidebar.Dock = DockStyle.Left;
            sidebar.Width = 220;
            sidebar.BackColor = SidebarColor;

            Label logo = new Label();
            logo.Text = "RemoteDesk";
            logo.Font = new Font("Segoe UI", 15, FontStyle.Bold);
            logo.ForeColor = Color.White;
            logo.BackColor = Color.Transparent;
            logo.AutoSize = true;
            logo.Location = new Point(20, 24);
            sidebar.Controls.Add(logo);

            Label logoSub = new Label();
            logoSub.Text = "удалённый доступ";
            logoSub.Font = new Font("Segoe UI", 8);
            logoSub.ForeColor = SideMuted;
            logoSub.BackColor = Color.Transparent;
            logoSub.AutoSize = true;
            logoSub.Location = new Point(22, 62);
            sidebar.Controls.Add(logoSub);

            btnNavConnect = MakeFlatButton("Подключиться", SideItemColor, SideText, SideHoverColor, SideDownColor);
            btnNavConnect.Location = new Point(12, 104);
            btnNavConnect.Size = new Size(196, 44);
            btnNavConnect.Font = new Font("Segoe UI", 10);
            btnNavConnect.TextAlign = ContentAlignment.MiddleLeft;
            btnNavConnect.Padding = new Padding(16, 0, 0, 0);
            btnNavConnect.Click += delegate { ShowPage(false); };
            sidebar.Controls.Add(btnNavConnect);

            btnNavServer = MakeFlatButton("Принять подключение", SideItemColor, SideText, SideHoverColor, SideDownColor);
            btnNavServer.Location = new Point(12, 156);
            btnNavServer.Size = new Size(196, 44);
            btnNavServer.Font = new Font("Segoe UI", 10);
            btnNavServer.TextAlign = ContentAlignment.MiddleLeft;
            btnNavServer.Padding = new Padding(16, 0, 0, 0);
            btnNavServer.Click += delegate { ShowPage(true); };
            sidebar.Controls.Add(btnNavServer);

            lblSideStatus = new Label();
            lblSideStatus.AutoSize = false;
            lblSideStatus.Location = new Point(20, 512);
            lblSideStatus.Size = new Size(194, 20);
            lblSideStatus.Text = "Приём: выключен";
            lblSideStatus.Font = new Font("Segoe UI", 8.5f);
            lblSideStatus.ForeColor = SideMuted;
            lblSideStatus.BackColor = Color.Transparent;
            lblSideStatus.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            sidebar.Controls.Add(lblSideStatus);

            btnTray = MakeFlatButton("Свернуть в трей", SideItemColor, SideText, SideHoverColor, SideDownColor);
            btnTray.Location = new Point(12, 540);
            btnTray.Size = new Size(196, 34);
            btnTray.Font = new Font("Segoe UI", 9);
            btnTray.TextAlign = ContentAlignment.MiddleLeft;
            btnTray.Padding = new Padding(16, 0, 0, 0);
            btnTray.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            btnTray.Click += delegate { HideToTray(); };
            sidebar.Controls.Add(btnTray);

            btnAbout = MakeFlatButton("О программе", SideItemColor, SideText, SideHoverColor, SideDownColor);
            btnAbout.Location = new Point(12, 580);
            btnAbout.Size = new Size(196, 34);
            btnAbout.Font = new Font("Segoe UI", 9);
            btnAbout.TextAlign = ContentAlignment.MiddleLeft;
            btnAbout.Padding = new Padding(16, 0, 0, 0);
            btnAbout.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            btnAbout.Click += delegate
            {
                MessageBox.Show(this,
                    "RemoteDesk — удалённый доступ к рабочему столу.\n\nПросмотр экрана, управление мышью и клавиатурой, чат.\nСоединение: TCP + TLS 1.2, вход по паролю.\n\nВерсия 1.1",
                    "О программе", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            sidebar.Controls.Add(btnAbout);

            btnExitSide = MakeFlatButton("Выход", SideItemColor, SideText, SideHoverColor, SideDownColor);
            btnExitSide.Location = new Point(12, 620);
            btnExitSide.Size = new Size(196, 34);
            btnExitSide.Font = new Font("Segoe UI", 9);
            btnExitSide.TextAlign = ContentAlignment.MiddleLeft;
            btnExitSide.Padding = new Padding(16, 0, 0, 0);
            btnExitSide.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            btnExitSide.Click += delegate { ExitProgram(); };
            sidebar.Controls.Add(btnExitSide);
        }

        void ShowPage(bool serverPage)
        {
            pnlConnectPage.Visible = !serverPage;
            pnlServerPage.Visible = serverPage;
            StyleNavButton(btnNavConnect, !serverPage);
            StyleNavButton(btnNavServer, serverPage);
            if (serverPage)
            {
                LayoutServerPage();
                UpdateFirewallStatus();
            }
        }

        static void StyleNavButton(Button b, bool active)
        {
            if (active) SetButtonStyle(b, AccentColor, Color.White, AccentHoverColor, AccentDownColor);
            else SetButtonStyle(b, SideItemColor, SideText, SideHoverColor, SideDownColor);
        }

        // ---------------------------------------------------------- Страница «Подключиться»
        void BuildConnectPage()
        {
            pnlLoginArea = new Panel();
            pnlLoginArea.Dock = DockStyle.Top;
            pnlLoginArea.Height = 314;
            pnlLoginArea.BackColor = BgColor;

            lblTitleConnect = MakeLabel("Подключиться к другому компьютеру", 24, 20, new Font("Segoe UI", 14, FontStyle.Bold), TextDark);
            pnlLoginArea.Controls.Add(lblTitleConnect);

            lblSubConnect = MakeLabel("Введите адрес и пароль, которые показаны на управляемом компьютере", 24, 56, new Font("Segoe UI", 9), TextMuted);
            pnlLoginArea.Controls.Add(lblSubConnect);

            pnlLoginCard = new Panel();
            pnlLoginCard.BackColor = Color.White;
            pnlLoginCard.Location = new Point(24, 90);
            pnlLoginCard.Size = new Size(772, 204);
            pnlLoginArea.Controls.Add(pnlLoginCard);

            lblHostCaption = MakeLabel("Адрес (IP или IP:порт)", 20, 16, new Font("Segoe UI", 8.5f), TextMuted);
            pnlLoginCard.Controls.Add(lblHostCaption);

            txtHost = MakeInput(20, 38, 300, 26);
            pnlLoginCard.Controls.Add(txtHost);

            lblPassCaption = MakeLabel("Пароль", 340, 16, new Font("Segoe UI", 8.5f), TextMuted);
            pnlLoginCard.Controls.Add(lblPassCaption);

            txtClientPassword = MakeInput(340, 38, 200, 26);
            txtClientPassword.MaxLength = 64;
            txtClientPassword.UseSystemPasswordChar = true;
            pnlLoginCard.Controls.Add(txtClientPassword);

            chkShowClientPassword = new CheckBox();
            chkShowClientPassword.Text = "Показать";
            chkShowClientPassword.Location = new Point(552, 42);
            chkShowClientPassword.AutoSize = true;
            chkShowClientPassword.ForeColor = TextMuted;
            chkShowClientPassword.BackColor = Color.White;
            chkShowClientPassword.Font = new Font("Segoe UI", 8.5f);
            chkShowClientPassword.CheckedChanged += delegate
            {
                txtClientPassword.UseSystemPasswordChar = !chkShowClientPassword.Checked;
            };
            pnlLoginCard.Controls.Add(chkShowClientPassword);

            btnConnect = MakeFlatButton("Подключиться", AccentColor, Color.White, AccentHoverColor, AccentDownColor);
            btnConnect.Location = new Point(20, 92);
            btnConnect.Size = new Size(180, 42);
            btnConnect.Font = new Font("Segoe UI", 10, FontStyle.Bold);
            btnConnect.Click += delegate { ToggleConnect(); };
            pnlLoginCard.Controls.Add(btnConnect);

            lblClientStatus = MakeLabel("", 218, 104, new Font("Segoe UI", 9), TextMuted);
            pnlLoginCard.Controls.Add(lblClientStatus);

            lblHint = MakeLabel("Пример: 192.168.1.5:5566. Проверить на этом же компьютере: 127.0.0.1:5566", 20, 164, new Font("Segoe UI", 8), TextFaint);
            pnlLoginCard.Controls.Add(lblHint);

            pnlLoginArea.Resize += delegate
            {
                pnlLoginCard.Width = Math.Max(620, pnlLoginArea.ClientSize.Width - 48);
            };

            // Заглушка, пока нет подключения
            lblEmptyHint = new Label();
            lblEmptyHint.Dock = DockStyle.Fill;
            lblEmptyHint.TextAlign = ContentAlignment.MiddleCenter;
            lblEmptyHint.Text = "Здесь появится экран удалённого компьютера после подключения";
            lblEmptyHint.ForeColor = TextFaint;
            lblEmptyHint.Font = new Font("Segoe UI", 10);
            lblEmptyHint.BackColor = BgColor;

            // Область просмотра и чат (скрыта до подключения)
            pnlViewArea = new Panel();
            pnlViewArea.Dock = DockStyle.Fill;
            pnlViewArea.BackColor = BgColor;
            pnlViewArea.Visible = false;

            view = new ScreenView();
            view.Dock = DockStyle.Fill;
            view.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (client == null || !client.IsConnected || !client.AllowMouse) return;
                int fx, fy;
                if (!view.TryMapPoint(e.X, e.Y, out fx, out fy)) return;
                client.SendMouseMove(fx, fy);
            };
            view.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (client == null || !client.IsConnected) return;
                view.Focus();
                if (!client.AllowMouse) return;
                int fx, fy;
                if (view.TryMapPoint(e.X, e.Y, out fx, out fy)) client.SendMouseMove(fx, fy);
                int b = e.Button == MouseButtons.Right ? 2 : (e.Button == MouseButtons.Middle ? 3 : 1);
                client.SendMouseButton(b, true);
            };
            view.MouseUp += delegate(object s, MouseEventArgs e)
            {
                if (client == null || !client.IsConnected || !client.AllowMouse) return;
                int b = e.Button == MouseButtons.Right ? 2 : (e.Button == MouseButtons.Middle ? 3 : 1);
                client.SendMouseButton(b, false);
            };
            view.MouseWheel += delegate(object s, MouseEventArgs e)
            {
                if (client == null || !client.IsConnected || !client.AllowMouse) return;
                client.SendMouseWheel(e.Delta);
            };
            view.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (client == null || !client.IsConnected || !client.AllowKeyboard) return;
                int vk = e.KeyValue;
                bool ctrlAlt = (Control.ModifierKeys & (Keys.Control | Keys.Alt)) != 0;
                bool win = (Native.GetAsyncKeyState(0x5B) & 0x8000) != 0 || (Native.GetAsyncKeyState(0x5C) & 0x8000) != 0;
                bool sendAsVk = IsModifierKey(vk) || IsSpecialKey(vk) || ctrlAlt || win;
                if (sendAsVk)
                {
                    client.SendKey(vk, true);
                    vkSent.Add(vk);
                    e.SuppressKeyPress = true;
                }
                e.Handled = true;
            };
            view.KeyPress += delegate(object s, KeyPressEventArgs e)
            {
                if (client == null || !client.IsConnected || !client.AllowKeyboard) return;
                if (char.IsControl(e.KeyChar)) return;
                client.SendUnicode(e.KeyChar);
                e.Handled = true;
            };
            view.KeyUp += delegate(object s, KeyEventArgs e)
            {
                if (client == null || !client.IsConnected) return;
                int vk = e.KeyValue;
                if (vkSent.Remove(vk)) client.SendKey(vk, false);
                e.Handled = true;
            };
            pnlViewArea.Controls.Add(view);

            pnlChat = new Panel();
            pnlChat.Dock = DockStyle.Bottom;
            pnlChat.Height = 128;
            pnlChat.BackColor = BgColor;
            pnlChat.Padding = new Padding(24, 8, 24, 16);

            pnlChatCard = new Panel();
            pnlChatCard.Dock = DockStyle.Fill;
            pnlChatCard.BackColor = Color.White;
            pnlChatCard.Padding = new Padding(12, 8, 12, 10);

            pnlClientInput = new Panel();
            pnlClientInput.Dock = DockStyle.Bottom;
            pnlClientInput.Height = 30;

            txtClientChatInput = new TextBox();
            txtClientChatInput.Dock = DockStyle.Fill;
            txtClientChatInput.BorderStyle = BorderStyle.FixedSingle;
            txtClientChatInput.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    SendClientChat();
                }
            };

            btnClientChatSend = MakeFlatButton("Отправить", SecondaryColor, TextDark, SecondaryHoverColor, SecondaryDownColor);
            btnClientChatSend.Dock = DockStyle.Right;
            btnClientChatSend.Width = 120;
            btnClientChatSend.Font = new Font("Segoe UI", 9);
            btnClientChatSend.Click += delegate { SendClientChat(); };

            pnlClientInput.Controls.Add(txtClientChatInput);
            pnlClientInput.Controls.Add(btnClientChatSend);

            txtClientChatLog = new TextBox();
            txtClientChatLog.Dock = DockStyle.Fill;
            txtClientChatLog.Multiline = true;
            txtClientChatLog.ReadOnly = true;
            txtClientChatLog.BorderStyle = BorderStyle.None;
            txtClientChatLog.BackColor = Color.White;
            txtClientChatLog.ScrollBars = ScrollBars.Vertical;

            pnlChatCard.Controls.Add(txtClientChatLog);
            pnlChatCard.Controls.Add(pnlClientInput);
            pnlChat.Controls.Add(pnlChatCard);

            pnlViewArea.Controls.Add(pnlChat);

            pnlConnectPage.Controls.Add(pnlViewArea);
            pnlConnectPage.Controls.Add(lblEmptyHint);
            pnlConnectPage.Controls.Add(pnlLoginArea);
        }

        // ---------------------------------------------------------- Страница «Принять подключение»
        void BuildServerPage()
        {
            lblTitleServer = MakeLabel("Принять подключение", 24, 16, new Font("Segoe UI", 14, FontStyle.Bold), TextDark);
            pnlServerPage.Controls.Add(lblTitleServer);

            lblSubServer = MakeLabel("Запустите приём на этом компьютере и сообщите адрес и пароль тому, кто будет подключаться", 24, 46, new Font("Segoe UI", 9), TextMuted);
            pnlServerPage.Controls.Add(lblSubServer);

            btnServerStart = MakeFlatButton("Запустить приём", AccentColor, Color.White, AccentHoverColor, AccentDownColor);
            btnServerStart.Location = new Point(606, 20);
            btnServerStart.Size = new Size(190, 42);
            btnServerStart.Font = new Font("Segoe UI", 10, FontStyle.Bold);
            btnServerStart.Click += delegate { ToggleServer(); };
            pnlServerPage.Controls.Add(btnServerStart);

            pnlServerCard = new Panel();
            pnlServerCard.BackColor = Color.White;
            pnlServerCard.Location = new Point(24, 78);
            pnlServerCard.Size = new Size(772, 186);
            pnlServerPage.Controls.Add(pnlServerCard);

            lblPortCaption = MakeLabel("Порт", 20, 12, new Font("Segoe UI", 8.5f), TextMuted);
            pnlServerCard.Controls.Add(lblPortCaption);

            numPort = new NumericUpDown();
            numPort.Location = new Point(20, 32);
            numPort.Size = new Size(90, 26);
            numPort.Font = new Font("Segoe UI", 10);
            numPort.BorderStyle = BorderStyle.FixedSingle;
            numPort.Minimum = 1024;
            numPort.Maximum = 65535;
            numPort.Value = 5566;
            pnlServerCard.Controls.Add(numPort);

            lblPwdCaption = MakeLabel("Пароль", 130, 12, new Font("Segoe UI", 8.5f), TextMuted);
            pnlServerCard.Controls.Add(lblPwdCaption);

            txtServerPassword = MakeInput(130, 32, 220, 26);
            txtServerPassword.MaxLength = 64;
            txtServerPassword.UseSystemPasswordChar = true;
            pnlServerCard.Controls.Add(txtServerPassword);

            chkShowServerPassword = new CheckBox();
            chkShowServerPassword.Text = "Показать";
            chkShowServerPassword.Location = new Point(362, 36);
            chkShowServerPassword.AutoSize = true;
            chkShowServerPassword.ForeColor = TextMuted;
            chkShowServerPassword.BackColor = Color.White;
            chkShowServerPassword.Font = new Font("Segoe UI", 8.5f);
            chkShowServerPassword.CheckedChanged += delegate
            {
                txtServerPassword.UseSystemPasswordChar = !chkShowServerPassword.Checked;
            };
            pnlServerCard.Controls.Add(chkShowServerPassword);

            btnCopyPassword = MakeFlatButton("Копировать", SecondaryColor, TextDark, SecondaryHoverColor, SecondaryDownColor);
            btnCopyPassword.Location = new Point(452, 28);
            btnCopyPassword.Size = new Size(128, 30);
            btnCopyPassword.Font = new Font("Segoe UI", 8.5f);
            btnCopyPassword.Click += delegate { CopyPassword(); };
            pnlServerCard.Controls.Add(btnCopyPassword);

            btnCopyAddress = MakeFlatButton("Копировать адрес", SecondaryColor, TextDark, SecondaryHoverColor, SecondaryDownColor);
            btnCopyAddress.Location = new Point(588, 28);
            btnCopyAddress.Size = new Size(160, 30);
            btnCopyAddress.Font = new Font("Segoe UI", 8.5f);
            btnCopyAddress.Click += delegate { CopyAddress(); };
            pnlServerCard.Controls.Add(btnCopyAddress);

            lblServerStatus = MakeLabel("● Приём выключен", 20, 84, new Font("Segoe UI", 9.5f, FontStyle.Bold), TextFaint);
            pnlServerCard.Controls.Add(lblServerStatus);

            lblAddresses = new Label();
            lblAddresses.AutoSize = false;
            lblAddresses.Location = new Point(20, 108);
            lblAddresses.Size = new Size(732, 34);
            lblAddresses.Font = new Font("Segoe UI", 9.5f);
            lblAddresses.ForeColor = TextFaint;
            lblAddresses.BackColor = Color.White;
            lblAddresses.Text = "Запустите приём, чтобы увидеть адреса для подключения.";
            pnlServerCard.Controls.Add(lblAddresses);

            lblFirewall = MakeLabel("● Брандмауэр: проверка…", 20, 150, new Font("Segoe UI", 9), TextMuted);
            pnlServerCard.Controls.Add(lblFirewall);

            btnFirewall = MakeFlatButton("Разрешить доступ", AccentColor, Color.White, AccentHoverColor, AccentDownColor);
            btnFirewall.Location = new Point(572, 144);
            btnFirewall.Size = new Size(180, 30);
            btnFirewall.Font = new Font("Segoe UI", 9);
            btnFirewall.Visible = false;
            btnFirewall.Click += delegate { RunElevatedFirewallSetup(); };
            pnlServerCard.Controls.Add(btnFirewall);

            // Что разрешено подключающемуся пользователю
            pnlPermissionsCard = new Panel();
            pnlPermissionsCard.BackColor = Color.White;
            pnlPermissionsCard.Location = new Point(24, 272);
            pnlPermissionsCard.Size = new Size(772, 104);
            pnlServerPage.Controls.Add(pnlPermissionsCard);

            lblAllowCaption = MakeLabel("Что разрешено подключающемуся пользователю:", 16, 10, new Font("Segoe UI", 8.5f), TextMuted);
            pnlPermissionsCard.Controls.Add(lblAllowCaption);

            chkAllowMouse = new CheckBox();
            chkAllowMouse.Text = "Управление мышью";
            chkAllowMouse.Location = new Point(16, 34);
            chkAllowMouse.AutoSize = true;
            chkAllowMouse.Checked = true;
            chkAllowMouse.ForeColor = TextDark;
            chkAllowMouse.BackColor = Color.White;
            chkAllowMouse.Font = new Font("Segoe UI", 9);
            chkAllowMouse.CheckedChanged += delegate { SyncPermissionsFromUi(true); };
            pnlPermissionsCard.Controls.Add(chkAllowMouse);

            chkAllowKeyboard = new CheckBox();
            chkAllowKeyboard.Text = "Управление клавиатурой";
            chkAllowKeyboard.Location = new Point(190, 34);
            chkAllowKeyboard.AutoSize = true;
            chkAllowKeyboard.Checked = true;
            chkAllowKeyboard.ForeColor = TextDark;
            chkAllowKeyboard.BackColor = Color.White;
            chkAllowKeyboard.Font = new Font("Segoe UI", 9);
            chkAllowKeyboard.CheckedChanged += delegate { SyncPermissionsFromUi(true); };
            pnlPermissionsCard.Controls.Add(chkAllowKeyboard);

            chkAllowChat = new CheckBox();
            chkAllowChat.Text = "Чат";
            chkAllowChat.Location = new Point(392, 34);
            chkAllowChat.AutoSize = true;
            chkAllowChat.Checked = true;
            chkAllowChat.ForeColor = TextDark;
            chkAllowChat.BackColor = Color.White;
            chkAllowChat.Font = new Font("Segoe UI", 9);
            chkAllowChat.CheckedChanged += delegate { SyncPermissionsFromUi(true); };
            pnlPermissionsCard.Controls.Add(chkAllowChat);

            btnViewOnly = MakeFlatButton("Только просмотр", SecondaryColor, TextDark, SecondaryHoverColor, SecondaryDownColor);
            btnViewOnly.Location = new Point(480, 30);
            btnViewOnly.Size = new Size(150, 28);
            btnViewOnly.Font = new Font("Segoe UI", 9);
            btnViewOnly.Click += delegate
            {
                loading = true;
                chkAllowMouse.Checked = false;
                chkAllowKeyboard.Checked = false;
                loading = false;
                SyncPermissionsFromUi(true);
            };
            pnlPermissionsCard.Controls.Add(btnViewOnly);

            lblPermissionsHint = MakeLabel("Просмотр экрана включён всегда. Изменения применяются сразу, в том числе к уже подключённому пользователю.", 16, 68, new Font("Segoe UI", 8), TextFaint);
            pnlPermissionsCard.Controls.Add(lblPermissionsHint);

            lblServerHint = MakeLabel("Подключаться могут пользователи в той же сети Wi‑Fi или локальной сети. Пароль и порт можно изменить, когда приём остановлен.", 16, 84, new Font("Segoe UI", 8), TextFaint);
            pnlPermissionsCard.Controls.Add(lblServerHint);

            lblLogCaption = MakeLabel("Журнал событий", 24, 390, new Font("Segoe UI", 9, FontStyle.Bold), TextMuted);
            pnlServerPage.Controls.Add(lblLogCaption);

            txtServerLog = new TextBox();
            txtServerLog.Multiline = true;
            txtServerLog.ReadOnly = true;
            txtServerLog.ScrollBars = ScrollBars.Vertical;
            txtServerLog.BorderStyle = BorderStyle.FixedSingle;
            txtServerLog.BackColor = Color.White;
            txtServerLog.Font = new Font("Consolas", 9);
            txtServerLog.Location = new Point(24, 414);
            txtServerLog.Size = new Size(772, 96);
            pnlServerPage.Controls.Add(txtServerLog);

            lblServerChatCaption = MakeLabel("Чат с подключённым пользователем", 24, 520, new Font("Segoe UI", 9, FontStyle.Bold), TextMuted);
            pnlServerPage.Controls.Add(lblServerChatCaption);

            pnlServerChat = new Panel();
            pnlServerChat.BackColor = BgColor;
            pnlServerChat.Location = new Point(24, 546);
            pnlServerChat.Size = new Size(772, 118);
            pnlServerPage.Controls.Add(pnlServerChat);

            pnlServerChatCard = new Panel();
            pnlServerChatCard.Dock = DockStyle.Fill;
            pnlServerChatCard.BackColor = Color.White;
            pnlServerChatCard.Padding = new Padding(12, 8, 12, 10);

            pnlServerInput = new Panel();
            pnlServerInput.Dock = DockStyle.Bottom;
            pnlServerInput.Height = 30;

            txtServerChatInput = new TextBox();
            txtServerChatInput.Dock = DockStyle.Fill;
            txtServerChatInput.BorderStyle = BorderStyle.FixedSingle;
            txtServerChatInput.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    SendServerChat();
                }
            };

            btnServerChatSend = MakeFlatButton("Отправить", SecondaryColor, TextDark, SecondaryHoverColor, SecondaryDownColor);
            btnServerChatSend.Dock = DockStyle.Right;
            btnServerChatSend.Width = 120;
            btnServerChatSend.Font = new Font("Segoe UI", 9);
            btnServerChatSend.Click += delegate { SendServerChat(); };

            pnlServerInput.Controls.Add(txtServerChatInput);
            pnlServerInput.Controls.Add(btnServerChatSend);

            txtServerChatLog = new TextBox();
            txtServerChatLog.Dock = DockStyle.Fill;
            txtServerChatLog.Multiline = true;
            txtServerChatLog.ReadOnly = true;
            txtServerChatLog.BorderStyle = BorderStyle.None;
            txtServerChatLog.BackColor = Color.White;
            txtServerChatLog.ScrollBars = ScrollBars.Vertical;

            pnlServerChatCard.Controls.Add(txtServerChatLog);
            pnlServerChatCard.Controls.Add(pnlServerInput);
            pnlServerChat.Controls.Add(pnlServerChatCard);

            pnlServerPage.Resize += delegate { LayoutServerPage(); };
        }

        void LayoutServerPage()
        {
            if (pnlServerPage == null || pnlServerChat == null) return;
            int w = pnlServerPage.ClientSize.Width;
            int h = pnlServerPage.ClientSize.Height;
            if (w <= 0 || h <= 0) return;
            int cw = Math.Max(620, w - 48);
            pnlServerCard.Width = cw;
            pnlPermissionsCard.Width = cw;
            btnServerStart.Left = 24 + cw - btnServerStart.Width;
            btnServerStart.Top = 20;
            btnFirewall.Left = 24 + cw - 20 - btnFirewall.Width;
            btnFirewall.Top = 144;
            btnViewOnly.Left = 24 + cw - 20 - btnViewOnly.Width;
            btnViewOnly.Top = 30;
            lblAddresses.Width = Math.Max(200, cw - 40);
            pnlServerChat.Left = 24;
            pnlServerChat.Width = cw;
            pnlServerChat.Top = h - 16 - pnlServerChat.Height;
            lblServerChatCaption.Top = pnlServerChat.Top - 26;
            lblLogCaption.Top = 390;
            txtServerLog.Left = 24;
            txtServerLog.Width = cw;
            txtServerLog.Top = 414;
            txtServerLog.Height = Math.Max(50, lblServerChatCaption.Top - 10 - 414);
        }

        // ---------------------------------------------------------- Помощники логики
        void PostToUi(Action a)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                if (InvokeRequired) BeginInvoke(a);
                else a();
            }
            catch { }
        }

        static void AppendLine(TextBox box, string text)
        {
            if (box == null) return;
            if (box.TextLength > 40000) box.Text = box.Text.Substring(box.TextLength - 20000);
            box.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + text + "\r\n");
            box.SelectionStart = box.TextLength;
            box.ScrollToCaret();
        }

        static void AppendChat(TextBox box, string text)
        {
            if (box == null) return;
            if (box.TextLength > 40000) box.Text = box.Text.Substring(box.TextLength - 20000);
            box.AppendText("[" + DateTime.Now.ToString("HH:mm") + "] " + text + "\r\n");
            box.SelectionStart = box.TextLength;
            box.ScrollToCaret();
        }

        void AppendServerLog(string text) { AppendLine(txtServerLog, text); }
        void AppendServerChat(string text) { AppendChat(txtServerChatLog, text); }
        void AppendClientChat(string text) { AppendChat(txtClientChatLog, text); }

        static bool IsModifierKey(int vk)
        {
            if (vk == 0x10 || vk == 0x11 || vk == 0x12) return true;
            if (vk == 0x5B || vk == 0x5C) return true;
            if (vk >= 0xA0 && vk <= 0xA5) return true;
            return false;
        }

        static bool IsSpecialKey(int vk)
        {
            if (vk == 0x08 || vk == 0x09 || vk == 0x0D || vk == 0x1B) return true;
            if (vk >= 0x21 && vk <= 0x28) return true;
            if (vk == 0x2D || vk == 0x2E) return true;
            if (vk >= 0x60 && vk <= 0x6F) return true;
            if (vk >= 0x70 && vk <= 0x87) return true;
            if (vk == 0x90 || vk == 0x91 || vk == 0x2C) return true;
            if (vk >= 0xA6 && vk <= 0xB7) return true;
            if (vk == 0x5D) return true;
            return false;
        }

        // ---------------------------------------------------------- Сервер: управление
        void ToggleServer()
        {
            if (server.IsRunning) StopServer();
            else StartServer();
        }

        void StartServer()
        {
            int port = (int)numPort.Value;
            string pwd = txtServerPassword.Text;
            if (pwd.Length == 0)
            {
                AppendServerLog("Задайте пароль для подключения — без пароля приём не запускается.");
                return;
            }
            try
            {
                server.Start(port, pwd);
            }
            catch (Exception ex)
            {
                AppendServerLog("Не удалось запустить приём: " + ex.Message);
                lblServerStatus.Text = "● Приём не запущен: " + ex.Message;
                lblServerStatus.ForeColor = DangerColor;
                return;
            }
            SaveSettings();
            numPort.Enabled = false;
            txtServerPassword.Enabled = false;
            chkShowServerPassword.Enabled = false;
            btnServerStart.Text = "Остановить приём";
            SetButtonStyle(btnServerStart, DangerColor, Color.White, DangerHoverColor, DangerDownColor);
            lblAddresses.ForeColor = TextDark;
            lblAddresses.Text = "Адреса для подключения: " + GetAddressesText(port);
            UpdateServerStatus();
            UpdateFirewallStatus();
            MaybeAutoRequestFirewall();
            AppendServerLog("Приём включён на порту " + port + ". Адреса: " + GetAddressesText(port));
        }

        void StopServer()
        {
            if (server.IsRunning) server.Stop();
            numPort.Enabled = true;
            txtServerPassword.Enabled = true;
            chkShowServerPassword.Enabled = true;
            btnServerStart.Text = "Запустить приём";
            SetButtonStyle(btnServerStart, AccentColor, Color.White, AccentHoverColor, AccentDownColor);
            lblAddresses.ForeColor = TextFaint;
            lblAddresses.Text = "Запустите приём, чтобы увидеть адреса для подключения.";
            UpdateServerStatus();
            AppendServerLog("Приём остановлен.");
        }

        void UpdateServerStatus()
        {
            if (server == null || !server.IsRunning)
            {
                lblServerStatus.Text = "● Приём выключен";
                lblServerStatus.ForeColor = TextFaint;
                lblSideStatus.Text = "Приём: выключен";
                lblSideStatus.ForeColor = SideMuted;
                return;
            }
            int port = (int)numPort.Value;
            string s = "● Приём включён · порт " + port + " · ";
            if (server.HasClient) s += "пользователь подключён";
            else s += "ожидание подключения";
            lblServerStatus.Text = s;
            lblServerStatus.ForeColor = GreenColor;
            lblSideStatus.Text = "Приём: включён";
            lblSideStatus.ForeColor = Color.FromArgb(127, 209, 139);
        }

        static bool IsVirtualAdapter(string name, string description)
        {
            string s = ((name ?? "") + " " + (description ?? "")).ToLowerInvariant();
            string[] bad = new string[] { "vpn", "radmin", "tap", "tun", "virtual", "vmware", "virtualbox", "hyper-v", "vethernet", "zerotier", "zero tier", "tailscale", "hamachi", "wireguard", "loopback", "bluetooth", "pseudo", "teredo", "isatap" };
            for (int i = 0; i < bad.Length; i++) if (s.Contains(bad[i])) return true;
            return false;
        }

        static bool ListContainsKey(List<KeyValuePair<string, string>> list, string key)
        {
            for (int i = 0; i < list.Count; i++) if (list[i].Key == key) return true;
            return false;
        }

        static List<KeyValuePair<string, string>> GetLanAddresses(int port)
        {
            // Основной список: физические Ethernet/Wi-Fi адаптеры ("ip:port" -> имя адаптера).
            // Виртуальные/VPN-адаптеры (Radmin VPN, TAP, Hyper-V и т.п.) в основной список не попадают:
            // по ним пользователи обычной Wi-Fi-сети не подключатся.
            List<KeyValuePair<string, string>> main = new List<KeyValuePair<string, string>>();
            List<KeyValuePair<string, string>> other = new List<KeyValuePair<string, string>>();
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    bool virt = IsVirtualAdapter(ni.Name, ni.Description);
                    NetworkInterfaceType t = ni.NetworkInterfaceType;
                    bool physicalType = (t == NetworkInterfaceType.Ethernet || t == NetworkInterfaceType.Wireless80211 || t == NetworkInterfaceType.GigabitEthernet || t == NetworkInterfaceType.FastEthernetT || t == NetworkInterfaceType.FastEthernetFx);
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = ua.Address.ToString();
                        if (ip.StartsWith("169.254.") || ip.StartsWith("127.")) continue;
                        string ipPort = ip + ":" + port;
                        KeyValuePair<string, string> entry = new KeyValuePair<string, string>(ipPort, ni.Name);
                        if (physicalType && !virt)
                        {
                            if (!ListContainsKey(main, ipPort)) main.Add(entry);
                        }
                        else
                        {
                            if (!ListContainsKey(other, ipPort)) other.Add(entry);
                        }
                    }
                }
            }
            catch { }
            if (main.Count > 0) return main;
            if (other.Count > 0) return other;
            List<KeyValuePair<string, string>> fallback = new List<KeyValuePair<string, string>>();
            fallback.Add(new KeyValuePair<string, string>("127.0.0.1:" + port, "этот компьютер"));
            return fallback;
        }

        static string GetAddressesText(int port)
        {
            List<KeyValuePair<string, string>> list = GetLanAddresses(port);
            List<string> parts = new List<string>();
            for (int i = 0; i < list.Count; i++)
            {
                if (i >= 4) break;
                parts.Add(list[i].Key + " (" + list[i].Value + ")");
            }
            return string.Join(", ", parts.ToArray());
        }

        void SendServerChat()
        {
            string text = txtServerChatInput.Text.Trim();
            if (text.Length == 0) return;
            if (!allowChat)
            {
                AppendServerLog("Чат запрещён в разрешениях.");
                return;
            }
            if (server == null || !server.HasClient)
            {
                AppendServerLog("Чат: нет подключённого пользователя.");
                return;
            }
            if (server.SendChat(text))
            {
                AppendServerChat("Вы: " + text);
                txtServerChatInput.Clear();
            }
            else
            {
                AppendServerLog("Чат: не удалось отправить сообщение.");
            }
        }

        // ---------------------------------------------------------- Копирование адреса и пароля
        void FlashButton(Button b, string text)
        {
            string original = b.Tag as string;
            if (original == null) { original = b.Text; b.Tag = original; }
            b.Text = text;
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            t.Interval = 1400;
            t.Tick += delegate
            {
                t.Stop();
                t.Dispose();
                if (!b.IsDisposed) b.Text = original;
            };
            t.Start();
        }

        void CopyToClipboard(string text, Button source)
        {
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                Clipboard.SetText(text);
            }
            catch
            {
                AppendServerLog("Не удалось скопировать в буфер обмена.");
                return;
            }
            FlashButton(source, "Скопировано");
        }

        void CopyPassword()
        {
            CopyToClipboard(txtServerPassword.Text, btnCopyPassword);
        }

        void CopyAddress()
        {
            List<KeyValuePair<string, string>> list = GetLanAddresses((int)numPort.Value);
            if (list.Count == 0) return;
            CopyToClipboard(list[0].Key, btnCopyAddress);
        }

        // ---------------------------------------------------------- Доступ по сети (брандмауэр)
        void UpdateFirewallStatus()
        {
            if (lblFirewall == null) return;
            bool? ok = FirewallHelper.HasAllowRule(Application.ExecutablePath, (int)numPort.Value);
            if (ok == true)
            {
                lblFirewall.Text = "● Брандмауэр: входящие подключения разрешены";
                lblFirewall.ForeColor = GreenColor;
                btnFirewall.Visible = false;
            }
            else if (ok == false)
            {
                lblFirewall.Text = "● Брандмауэр: входящие подключения не разрешены";
                lblFirewall.ForeColor = Color.FromArgb(196, 110, 0);
                btnFirewall.Text = "Разрешить доступ";
                btnFirewall.Visible = true;
            }
            else
            {
                lblFirewall.Text = "● Брандмауэр: не удалось проверить";
                lblFirewall.ForeColor = TextFaint;
                btnFirewall.Text = "Разрешить доступ";
                btnFirewall.Visible = true;
            }
        }

        void MaybeAutoRequestFirewall()
        {
            // При открытии приложения (и при старте приёма) доступ в брандмауэре
            // открывается автоматически: если разрешающего правила нет, один раз
            // за запуск запрашиваются права администратора (UAC) и добавляются
            // правила только для локальной сети (Wi-Fi / LAN).
            if (selftestMode || autoFirewallPrompted) return;
            bool? ok = FirewallHelper.HasAllowRule(Application.ExecutablePath, (int)numPort.Value);
            if (ok == true) return;
            autoFirewallPrompted = true;
            AppendServerLog("Доступ в брандмауэре не найден — автоматически запрашиваю права администратора (UAC) для подключений по Wi‑Fi и локальной сети.");
            RunElevatedFirewallSetup();
        }

        void RunElevatedFirewallSetup()
        {
            int port = (int)numPort.Value;
            string exe = Application.ExecutablePath;
            string script = FirewallHelper.BuildSetupScript(exe, port);
            btnFirewall.Enabled = false;
            AppendServerLog("Запуск настройки брандмауэра — подтвердите запрос администратора (UAC).");
            Thread th = new Thread(delegate(object state)
            {
                int code = -1;
                string error = null;
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -Command \"" + script + "\"");
                    psi.UseShellExecute = true;
                    psi.Verb = "runas";
                    psi.WindowStyle = ProcessWindowStyle.Hidden;
                    Process pr = Process.Start(psi);
                    if (pr != null && pr.WaitForExit(180000)) code = pr.ExitCode;
                }
                catch (Exception ex) { error = ex.Message; }
                PostToUi(delegate
                {
                    btnFirewall.Enabled = true;
                    if (code == 0)
                    {
                        AppendServerLog("Доступ в брандмауэре разрешён (только для локальной сети).");
                    }
                    else
                    {
                        string why = error != null ? error : (code == -1 ? "подтверждение UAC не получено" : "код " + code);
                        AppendServerLog("Настройка брандмауэра не выполнена: " + why);
                    }
                    UpdateFirewallStatus();
                });
            });
            th.IsBackground = true;
            th.Start();
        }

        // ---------------------------------------------------------- Разрешения для подключающегося
        void SyncPermissionsFromUi(bool log)
        {
            allowMouse = chkAllowMouse.Checked;
            allowKeyboard = chkAllowKeyboard.Checked;
            allowChat = chkAllowChat.Checked;
            if (server != null)
            {
                server.AllowMouse = allowMouse;
                server.AllowKeyboard = allowKeyboard;
                server.AllowChat = allowChat;
            }
            if (txtServerChatInput != null) txtServerChatInput.Enabled = allowChat;
            if (btnServerChatSend != null) btnServerChatSend.Enabled = allowChat;
            if (!log || loading) return;
            if (server != null && server.HasClient) server.SendPermissions();
            if (!selftestMode) SaveSettings();
            AppendServerLog("Разрешения для подключающегося: мышь — " + (allowMouse ? "да" : "нет") + ", клавиатура — " + (allowKeyboard ? "да" : "нет") + ", чат — " + (allowChat ? "да" : "нет") + ".");
        }

        // ---------------------------------------------------------- Клиент: управление
        void ToggleConnect()
        {
            if (client != null && client.IsConnected)
            {
                DisconnectClient("Отключено пользователем");
                return;
            }
            string hostPort = txtHost.Text.Trim();
            if (hostPort.Length == 0)
            {
                MessageBox.Show(this, "Укажите адрес сервера в виде IP:порт, например 192.168.1.10:5566", "RemoteDesk", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string host = hostPort;
            int port = 5566;
            int idx = hostPort.LastIndexOf(':');
            if (idx > 0)
            {
                string p = hostPort.Substring(idx + 1);
                int parsed;
                if (!int.TryParse(p, out parsed) || parsed < 1 || parsed > 65535)
                {
                    MessageBox.Show(this, "Неверный порт в адресе: " + p, "RemoteDesk", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                port = parsed;
                host = hostPort.Substring(0, idx);
            }
            if (host.Length == 0)
            {
                MessageBox.Show(this, "Не указан адрес сервера.", "RemoteDesk", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (client != null)
            {
                try { client.Close(); } catch { }
                client = null;
            }
            string password = txtClientPassword.Text;
            SetConnectingUi();
            lblClientStatus.Text = "Подключение к " + host + ":" + port + "…";
            RemoteClient nc = new RemoteClient();
            ConnectResult res = new ConnectResult();
            nc.OnFrame += OnClientFrame;
            nc.OnChat += delegate(string text) { PostToUi(delegate { AppendClientChat("Собеседник: " + text); }); };
            nc.OnPermissions += delegate(bool m, bool k, bool c)
            {
                PostToUi(delegate
                {
                    if (object.ReferenceEquals(client, nc)) ApplyClientPermissions(m, k, c);
                });
            };
            nc.OnDisconnected += delegate(string reason)
            {
                PostToUi(delegate
                {
                    if (object.ReferenceEquals(client, nc)) DisconnectClient(reason);
                });
            };
            client = nc;
            string h2 = host;
            int p2 = port;
            string pw2 = password;
            Thread th = new Thread(delegate(object state)
            {
                try { res.Ok = nc.Connect(h2, p2, pw2, out res.Error); }
                catch (Exception ex) { res.Ok = false; res.Error = ex.Message; }
                PostToUi(delegate
                {
                    if (!object.ReferenceEquals(client, nc))
                    {
                        try { nc.Close(); } catch { }
                        return;
                    }
                    OnClientConnectFinished(res, h2, p2);
                });
            });
            th.IsBackground = true;
            th.Start();
        }

        void SetConnectingUi()
        {
            txtHost.Enabled = false;
            txtClientPassword.Enabled = false;
            chkShowClientPassword.Enabled = false;
            btnConnect.Text = "Подключение…";
            btnConnect.Enabled = false;
        }

        void SetConnectedUi(bool connected)
        {
            txtHost.Enabled = !connected;
            txtClientPassword.Enabled = !connected;
            chkShowClientPassword.Enabled = !connected;
            btnConnect.Text = connected ? "Отключиться" : "Подключиться";
            btnConnect.Enabled = true;
            if (connected) SetButtonStyle(btnConnect, DangerColor, Color.White, DangerHoverColor, DangerDownColor);
            else SetButtonStyle(btnConnect, AccentColor, Color.White, AccentHoverColor, AccentDownColor);
            pnlLoginArea.Visible = !connected;
            lblEmptyHint.Visible = !connected;
            pnlViewArea.Visible = connected;
            if (!connected)
            {
                txtClientChatInput.Enabled = true;
                btnClientChatSend.Enabled = true;
            }
        }

        void OnClientConnectFinished(ConnectResult res, string host, int port)
        {
            if (res.Ok)
            {
                SetConnectedUi(true);
                lblClientStatus.Text = "Подключено: " + host + ":" + port;
                AppendClientChat("Подключено к " + host + ":" + port);
                view.Focus();
                SaveSettings();
            }
            else
            {
                SetConnectedUi(false);
                lblClientStatus.Text = "Не подключено";
                AppendClientChat("Не удалось подключиться: " + res.Error);
                MessageBox.Show(this, "Не удалось подключиться: " + res.Error, "RemoteDesk", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void DisconnectClient(string reason)
        {
            RemoteClient c = client;
            client = null;
            if (c != null)
            {
                try { c.Close(); } catch { }
            }
            vkSent.Clear();
            view.ClearFrame();
            SetConnectedUi(false);
            lblClientStatus.Text = "Не подключено" + (string.IsNullOrEmpty(reason) ? "" : " · " + reason);
            if (!string.IsNullOrEmpty(reason)) AppendClientChat("Соединение закрыто: " + reason);
        }

        void OnClientFrame(byte[] jpeg, int w, int h)
        {
            Image img = null;
            try
            {
                using (MemoryStream ms = new MemoryStream(jpeg))
                {
                    using (Image tmp = Image.FromStream(ms))
                    {
                        img = new Bitmap(tmp);
                    }
                }
            }
            catch { return; }
            PostToUi(delegate
            {
                if (client == null) { img.Dispose(); return; }
                view.SetFrame(img, w, h);
            });
        }

        void ApplyClientPermissions(bool mouse, bool keyboard, bool chat)
        {
            txtClientChatInput.Enabled = chat;
            btnClientChatSend.Enabled = chat;
            string s = "Владелец удалённого ПК разрешил: мышь — " + (mouse ? "да" : "нет") + ", клавиатура — " + (keyboard ? "да" : "нет") + ", чат — " + (chat ? "да" : "нет") + ".";
            if (!mouse && !keyboard) s += " Управление запрещено, доступен только просмотр.";
            AppendClientChat(s);
        }

        void SendClientChat()
        {
            string text = txtClientChatInput.Text.Trim();
            if (text.Length == 0) return;
            if (client == null || !client.IsConnected)
            {
                AppendClientChat("Нет подключения — сообщение не отправлено.");
                return;
            }
            if (!client.AllowChat)
            {
                AppendClientChat("Чат запрещён владельцем удалённого компьютера.");
                return;
            }
            client.SendChat(text);
            AppendClientChat("Вы: " + text);
            txtClientChatInput.Clear();
        }

        // ---------------------------------------------------------- Настройки
        void LoadSettings()
        {
            Dictionary<string, string> d = AppSettings.Load();
            int port = 5566;
            string s;
            if (d.TryGetValue("port", out s))
            {
                int p;
                if (int.TryParse(s, out p) && p >= 1024 && p <= 65535) port = p;
            }
            string password = "";
            if (d.TryGetValue("password", out s)) password = s ?? "";
            if (password.Length == 0) password = GeneratePassword(8);
            numPort.Value = port;
            txtServerPassword.Text = password;
            if (d.TryGetValue("host", out s)) txtHost.Text = s ?? "";
            allowMouse = ReadBoolSetting(d, "allow_mouse", true);
            allowKeyboard = ReadBoolSetting(d, "allow_keyboard", true);
            allowChat = ReadBoolSetting(d, "allow_chat", true);
            loading = true;
            chkAllowMouse.Checked = allowMouse;
            chkAllowKeyboard.Checked = allowKeyboard;
            chkAllowChat.Checked = allowChat;
            loading = false;
            SyncPermissionsFromUi(false);
        }

        static bool ReadBoolSetting(Dictionary<string, string> d, string key, bool def)
        {
            string s;
            if (!d.TryGetValue(key, out s)) return def;
            s = (s ?? "").Trim().ToLowerInvariant();
            if (s == "1" || s == "true" || s == "да") return true;
            if (s == "0" || s == "false" || s == "нет") return false;
            return def;
        }

        void SaveSettings()
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            d["port"] = ((int)numPort.Value).ToString();
            d["password"] = txtServerPassword.Text;
            d["host"] = txtHost.Text;
            d["allow_mouse"] = allowMouse ? "1" : "0";
            d["allow_keyboard"] = allowKeyboard ? "1" : "0";
            d["allow_chat"] = allowChat ? "1" : "0";
            AppSettings.Save(d);
        }

        static string GeneratePassword(int len)
        {
            const string chars = "abcdefghjkmnpqrstuvwxyz23456789";
            byte[] buf = new byte[len];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(buf);
            }
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < len; i++) sb.Append(chars[buf[i] % chars.Length]);
            return sb.ToString();
        }

        // ---------------------------------------------------------- Трей и закрытие
        void HideToTray()
        {
            Hide();
            if (!balloonShown && !selftestMode)
            {
                try
                {
                    tray.ShowBalloonTip(2500, "RemoteDesk", "Программа свёрнута в трей и продолжает работать. Двойной щелчок по значку — открыть окно.", ToolTipIcon.Info);
                }
                catch { }
                balloonShown = true;
            }
        }

        void ShowFromTray()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        public void ExitProgram()
        {
            exiting = true;
            Close();
        }

        void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (!exiting)
            {
                e.Cancel = true;
                HideToTray();
            }
        }

        void OnFormClosed(object sender, FormClosedEventArgs e)
        {
            try { if (firewallTimer != null) firewallTimer.Stop(); } catch { }
            try { if (server != null) server.Stop(); } catch { }
            try { if (client != null) client.Close(); } catch { }
            if (!selftestMode) SaveSettings();
            try
            {
                tray.Visible = false;
                tray.Dispose();
            }
            catch { }
        }
    }
}
