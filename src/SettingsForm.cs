// First-run wizard and settings window for CampusNetAutoLogin 1.1.
// Pure WinForms on .NET Framework 4.x: no extra packages or installer UI script.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using LoginFlow = CampusNetAutoLogin.Program.LoginFlow;

namespace CampusNetAutoLogin
{
    internal sealed class SettingsForm : Form
    {
        private static readonly Color Primary = Color.FromArgb(25, 103, 177);
        private static readonly Color PrimaryDisabled = Color.FromArgb(187, 204, 221);
        private static readonly Color Ink = Color.FromArgb(38, 50, 63);
        private static readonly Color Muted = Color.FromArgb(83, 96, 110);
        private static readonly Color Good = Color.FromArgb(0, 116, 72);
        private static readonly Color Warn = Color.FromArgb(164, 88, 0);
        private static readonly Color Bad = Color.FromArgb(176, 36, 36);

        private readonly TextBox _txtUser = new TextBox();
        private readonly TextBox _txtPass = new TextBox();
        private readonly CheckBox _chkShow = new CheckBox();
        private readonly ComboBox _cbService = new ComboBox();
        private readonly Button _btnDiscover = new Button();
        private readonly CheckBox _chkAutoStart = new CheckBox();
        private readonly Label _lblStatus = new Label();
        private readonly Button _btnSave = new Button();
        private readonly Button _btnStop = new Button();
        private readonly Button _btnClose = new Button();
        private readonly NumericUpDown _numLogDays = new NumericUpDown();
        private readonly NumericUpDown _numLogMaxMB = new NumericUpDown();
        private readonly Button _btnLogs = new Button();

        private LoginFlow _flow;
        private bool _discovered;
        private bool _busy;
        private bool _loading = true;
        private AppSettings _settings;
        private string _preferredValue;

        public SettingsForm()
        {
            BuildUi();
            LoadExisting();
            _loading = false;
            UpdateEnabledState();
        }

        private static Label MakeLabel(string text, int x, int y)
        {
            var l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Location = new Point(x, y);
            l.ForeColor = Ink;
            return l;
        }

        private void BuildUi()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular, GraphicsUnit.Point);
            BackColor = Color.White;
            ClientSize = new Size(600, 611);
            Text = "校园网自动登录 · 设置";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = true;
            ShowIcon = false;
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(AppPaths.ExePath); } catch { }

            var header = new Panel();
            header.Location = new Point(0, 0);
            header.Size = new Size(600, 82);
            header.BackColor = Primary;
            Controls.Add(header);

            var title = new Label();
            title.Text = "校园网自动登录";
            title.ForeColor = Color.White;
            title.BackColor = Color.Transparent;
            title.AutoSize = true;
            title.Font = new Font("Microsoft YaHei UI", 18F, FontStyle.Bold, GraphicsUnit.Point);
            title.Location = new Point(26, 13);
            header.Controls.Add(title);

            var subtitle = new Label();
            subtitle.Text = "一次设置 · 开机自动认证 · 掉线自动重连 · 后台静默运行";
            subtitle.ForeColor = Color.FromArgb(221, 237, 252);
            subtitle.BackColor = Color.Transparent;
            subtitle.AutoSize = true;
            subtitle.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point);
            subtitle.Location = new Point(29, 51);
            header.Controls.Add(subtitle);

            var intro = new Label();
            intro.Text = "首次设置只需三步：填写账号密码 → 读取可用运营商并选择 → 保存并登录。之后会在后台自动认证。";
            intro.Location = new Point(28, 96);
            intro.Size = new Size(544, 44);
            intro.ForeColor = Muted;
            intro.AutoSize = false;
            Controls.Add(intro);

            Controls.Add(MakeLabel("校园网账号", 28, 148));
            _txtUser.Location = new Point(28, 170);
            _txtUser.Size = new Size(544, 30);
            _txtUser.Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Regular, GraphicsUnit.Point);
            _txtUser.MaxLength = 100;
            _txtUser.AccessibleName = "校园网账号";
            Controls.Add(_txtUser);

            Controls.Add(MakeLabel("密码", 28, 212));
            _txtPass.Location = new Point(28, 234);
            _txtPass.Size = new Size(544, 30);
            _txtPass.Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Regular, GraphicsUnit.Point);
            _txtPass.MaxLength = 256;
            _txtPass.UseSystemPasswordChar = true;
            _txtPass.AccessibleName = "密码";
            Controls.Add(_txtPass);

            _chkShow.Text = "显示密码";
            _chkShow.AutoSize = true;
            _chkShow.Location = new Point(28, 267);
            _chkShow.ForeColor = Muted;
            Controls.Add(_chkShow);

            Controls.Add(MakeLabel("运营商", 28, 298));
            _cbService.Location = new Point(28, 319);
            _cbService.Size = new Size(312, 30);
            _cbService.DropDownStyle = ComboBoxStyle.DropDownList;
            _cbService.Font = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Regular, GraphicsUnit.Point);
            _cbService.IntegralHeight = false;
            _cbService.MaxDropDownItems = 8;
            _cbService.AccessibleName = "运营商";
            Controls.Add(_cbService);

            _btnDiscover.Text = "读取可用运营商";
            _btnDiscover.Location = new Point(350, 318);
            _btnDiscover.Size = new Size(222, 32);
            _btnDiscover.FlatStyle = FlatStyle.Flat;
            _btnDiscover.BackColor = Color.FromArgb(237, 245, 253);
            _btnDiscover.ForeColor = Primary;
            _btnDiscover.FlatAppearance.BorderColor = Color.FromArgb(146, 185, 222);
            _btnDiscover.FlatAppearance.BorderSize = 1;
            _btnDiscover.AccessibleName = "读取可用运营商";
            Controls.Add(_btnDiscover);

            _chkAutoStart.Text = "登录 Windows 后自动启动（推荐）";
            _chkAutoStart.AutoSize = true;
            _chkAutoStart.Location = new Point(28, 369);
            _chkAutoStart.ForeColor = Ink;
            Controls.Add(_chkAutoStart);

            var logInfo = new Label();
            logInfo.Text = "日志仅保存在本机：" + LocalLog.DirectoryPath + "（到期自动清理）";
            logInfo.AutoSize = false;
            logInfo.AutoEllipsis = true;
            logInfo.Location = new Point(28, 397);
            logInfo.Size = new Size(544, 21);
            logInfo.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            logInfo.ForeColor = Muted;
            logInfo.AccessibleName = "本地日志文件夹";
            Controls.Add(logInfo);

            Controls.Add(MakeLabel("日志保留", 28, 421));
            _numLogDays.Location = new Point(109, 417);
            _numLogDays.Size = new Size(60, 28);
            _numLogDays.Minimum = 1;
            _numLogDays.Maximum = 365;
            _numLogDays.Value = AppSettings.DefaultLogRetentionDays;
            _numLogDays.AccessibleName = "日志保留天数";
            Controls.Add(_numLogDays);
            Controls.Add(MakeLabel("天", 175, 421));

            Controls.Add(MakeLabel("最多占用", 220, 421));
            _numLogMaxMB.Location = new Point(300, 417);
            _numLogMaxMB.Size = new Size(60, 28);
            _numLogMaxMB.Minimum = 1;
            _numLogMaxMB.Maximum = 1024;
            _numLogMaxMB.Value = AppSettings.DefaultLogMaxTotalMB;
            _numLogMaxMB.AccessibleName = "日志最多占用 MB";
            Controls.Add(_numLogMaxMB);
            Controls.Add(MakeLabel("MB", 366, 421));

            _btnLogs.Text = "打开日志文件夹";
            _btnLogs.Location = new Point(424, 416);
            _btnLogs.Size = new Size(148, 30);
            _btnLogs.FlatStyle = FlatStyle.Flat;
            _btnLogs.BackColor = Color.FromArgb(237, 245, 253);
            _btnLogs.ForeColor = Primary;
            _btnLogs.FlatAppearance.BorderColor = Color.FromArgb(146, 185, 222);
            _btnLogs.FlatAppearance.BorderSize = 1;
            _btnLogs.AccessibleName = "打开本地日志文件夹";
            Controls.Add(_btnLogs);

            _lblStatus.Location = new Point(28, 460);
            _lblStatus.Size = new Size(544, 68);
            _lblStatus.BackColor = Color.FromArgb(247, 250, 253);
            _lblStatus.ForeColor = Muted;
            _lblStatus.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            _lblStatus.Padding = new Padding(9, 6, 9, 4);
            _lblStatus.TextAlign = ContentAlignment.TopLeft;
            _lblStatus.AutoEllipsis = true;
            _lblStatus.AccessibleName = "状态提示";
            Controls.Add(_lblStatus);

            _btnStop.Text = "停止后台服务";
            _btnStop.Location = new Point(28, 541);
            _btnStop.Size = new Size(158, 42);
            _btnStop.ForeColor = Color.FromArgb(130, 48, 48);
            _btnStop.UseVisualStyleBackColor = true;
            _btnStop.AccessibleName = "停止后台服务";
            Controls.Add(_btnStop);

            _btnClose.Text = "关闭";
            _btnClose.Location = new Point(196, 541);
            _btnClose.Size = new Size(84, 42);
            _btnClose.UseVisualStyleBackColor = true;
            _btnClose.AccessibleName = "关闭设置窗口";
            Controls.Add(_btnClose);

            _btnSave.Text = "保存并登录";
            _btnSave.Location = new Point(290, 541);
            _btnSave.Size = new Size(282, 42);
            _btnSave.Font = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point);
            _btnSave.FlatStyle = FlatStyle.Flat;
            _btnSave.FlatAppearance.BorderSize = 0;
            _btnSave.ForeColor = Color.White;
            _btnSave.BackColor = Primary;
            _btnSave.AccessibleName = "保存并登录";
            Controls.Add(_btnSave);

            _txtUser.TextChanged += OnInputsChanged;
            _txtPass.TextChanged += OnInputsChanged;
            _chkShow.CheckedChanged += delegate { _txtPass.UseSystemPasswordChar = !_chkShow.Checked; };
            _btnDiscover.Click += async delegate { await DiscoverAsync(); };
            _btnSave.Click += async delegate { await SaveAsync(); };
            _btnStop.Click += async delegate { await StopDaemonAsync(); };
            _btnClose.Click += delegate { Close(); };
            _btnLogs.Click += delegate { OpenLogsFolder(); };
            ResumeLayout(false);
            PerformLayout();
        }

        private void SetStatus(string text, Color color)
        {
            _lblStatus.Text = text ?? "";
            _lblStatus.ForeColor = color;
        }

        private void LoadExisting()
        {
            string user = "";
            string pass = "";
            bool haveCreds = ConfigStore.TryLoadCredentials(out user, out pass);
            AppSettings saved = null;
            string loadError = null;
            try { saved = ConfigStore.LoadSettings(); }
            catch (Exception ex) { loadError = ex.Message; }
            _settings = saved;
            int keepDays = saved != null ? saved.LogRetentionDays : AppSettings.DefaultLogRetentionDays;
            int maxMB = saved != null ? saved.LogMaxTotalMB : AppSettings.DefaultLogMaxTotalMB;
            _numLogDays.Value = Math.Max((int)_numLogDays.Minimum, Math.Min((int)_numLogDays.Maximum, keepDays));
            _numLogMaxMB.Value = Math.Max((int)_numLogMaxMB.Minimum, Math.Min((int)_numLogMaxMB.Maximum, maxMB));
            LocalLog.Configure((int)_numLogDays.Value, (int)_numLogMaxMB.Value);

            if (haveCreds)
            {
                _txtUser.Text = user;
                _txtPass.Text = pass;
                _txtPass.UseSystemPasswordChar = true;
                string value = saved != null && !string.IsNullOrEmpty(saved.Service) ? saved.Service : "ctcc";
                string name = saved != null && !string.IsNullOrEmpty(saved.ServiceName) ? saved.ServiceName : Program.KnownProviderName(value);
                var option = new ProviderOption(value, name);
                _preferredValue = option.Value;
                _cbService.Items.Add(option);
                _cbService.SelectedIndex = 0;
                _btnDiscover.Text = "重新读取运营商";
                _chkAutoStart.Checked = StartupManager.IsEnabled();
                if (saved == null)
                    SetStatus("已载入 v1.0 的账号与密码（密码已隐藏）。旧版固定使用电信（ctcc）；你可以点击“重新读取运营商”切换，然后保存并登录。", Muted);
                else
                    SetStatus("已载入现有设置。要更换运营商或修改账号密码，修改后点击“保存并登录”；只关闭窗口不会改变后台服务。", Muted);
            }
            else
            {
                _chkAutoStart.Checked = true;
                _btnDiscover.Text = "读取可用运营商";
                if (loadError != null)
                    SetStatus("检测到无法读取的运营商设置：" + loadError + "。请重新填写账号密码并读取运营商。", Bad);
                else
                    SetStatus("请填写校园网账号和密码，然后点击“读取可用运营商”。程序会先验证账号，并读取门户当前实际提供的运营商列表。", Muted);
            }
        }

        private void DisposeFlow()
        {
            if (_flow != null)
            {
                try { _flow.Dispose(); } catch { }
                _flow = null;
            }
        }

        private void OnInputsChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            if (_flow != null || _discovered)
            {
                DisposeFlow();
                _discovered = false;
                _cbService.Items.Clear();
                _cbService.SelectedIndex = -1;
                _btnDiscover.Text = "读取可用运营商";
                SetStatus("账号或密码已更改，之前的运营商列表已失效。请重新点击“读取可用运营商”。", Muted);
            }
            UpdateEnabledState();
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            _txtUser.Enabled = !busy;
            _txtPass.Enabled = !busy;
            _chkShow.Enabled = !busy;
            _chkAutoStart.Enabled = !busy;
            _numLogDays.Enabled = !busy;
            _numLogMaxMB.Enabled = !busy;
            _btnLogs.Enabled = !busy;
            _btnStop.Enabled = !busy;
            _btnClose.Enabled = !busy;
            _btnDiscover.Enabled = !busy;
            _cbService.Enabled = !busy && _cbService.Items.Count > 0;
            _btnSave.Enabled = !busy && _cbService.SelectedItem is ProviderOption;
            _btnSave.BackColor = _btnSave.Enabled ? Primary : PrimaryDisabled;
            UseWaitCursor = busy;
            if (!busy) UpdateEnabledState();
        }

        private void UpdateEnabledState()
        {
            if (_busy) return;
            bool hasChoice = _cbService.SelectedItem is ProviderOption;
            _cbService.Enabled = _cbService.Items.Count > 0;
            _btnDiscover.Enabled = true;
            _btnSave.Enabled = hasChoice;
            _btnSave.BackColor = hasChoice ? Primary : PrimaryDisabled;
        }

        private async Task DiscoverAsync()
        {
            if (_busy) return;
            string user = _txtUser.Text.Trim();
            string pass = _txtPass.Text;
            if (user.Length == 0 || pass.Length == 0)
            {
                SetStatus("请先填写校园网账号和密码。", Bad);
                return;
            }
            ProviderOption current = _cbService.SelectedItem as ProviderOption;
            if (current != null) _preferredValue = current.Value;
            else if (_settings != null && !string.IsNullOrEmpty(_settings.Service)) _preferredValue = _settings.Service;

            DisposeFlow();
            _discovered = false;
            _cbService.Items.Clear();
            _cbService.SelectedIndex = -1;
            SetBusy(true);
            SetStatus("正在连接校园网门户并验证账号，请稍候……", Muted);
            Program.Log("ui: reading provider list (serviceLogin not called)");
            LoginFlow flow = null;
            List<ProviderOption> options = null;
            string error = null;
            try
            {
                KeyValuePair<LoginFlow, List<ProviderOption>> result = await Task.Run(delegate
                {
                    var f = new LoginFlow();
                    try
                    {
                        List<ProviderOption> opts = f.Prepare(user, pass);
                        return new KeyValuePair<LoginFlow, List<ProviderOption>>(f, opts);
                    }
                    catch { f.Dispose(); throw; }
                });
                flow = result.Key;
                options = result.Value;
            }
            catch (Exception ex) { error = ex.Message; }

            if (error != null)
            {
                if (flow != null) flow.Dispose();
                _flow = null;
                _discovered = false;
                _btnDiscover.Text = "读取可用运营商";
                SetBusy(false);
                SetStatus("读取运营商失败：" + error, Bad);
                Program.Log("ui: discover failed: " + error);
                return;
            }

            _flow = flow;
            _discovered = true;
            _btnDiscover.Text = "重新读取运营商";
            foreach (ProviderOption o in options) _cbService.Items.Add(o);
            int chosenIndex = -1;
            if (!string.IsNullOrEmpty(_preferredValue))
                for (int i = 0; i < _cbService.Items.Count; i++)
                {
                    var o = _cbService.Items[i] as ProviderOption;
                    if (o != null && string.Equals(o.Value, _preferredValue, StringComparison.OrdinalIgnoreCase)) { chosenIndex = i; break; }
                }
            if (chosenIndex >= 0) _cbService.SelectedIndex = chosenIndex;
            SetBusy(false);
            if (chosenIndex >= 0)
            {
                var picked = _cbService.SelectedItem as ProviderOption;
                SetStatus("账号验证成功，共 " + options.Count + " 个运营商。当前选中“" + (picked == null ? "" : picked.Name) + "”，确认后点击“保存并登录”。", Good);
            }
            else
                SetStatus("账号验证成功，共 " + options.Count + " 个运营商。请在列表中选择你的运营商，然后点击“保存并登录”。", Good);
            Program.Log("ui: provider list loaded (" + options.Count.ToString() + " options)");
        }

        private static ProviderOption FindOption(List<ProviderOption> options, string value)
        {
            if (options == null) return null;
            foreach (ProviderOption o in options)
                if (string.Equals(o.Value, value, StringComparison.OrdinalIgnoreCase)) return o;
            return null;
        }

        private async Task SaveAsync()
        {
            if (_busy) return;
            string user = _txtUser.Text.Trim();
            string pass = _txtPass.Text;
            if (user.Length == 0 || pass.Length == 0)
            {
                SetStatus("校园网账号和密码不能为空。", Bad);
                return;
            }
            ProviderOption chosen = _cbService.SelectedItem as ProviderOption;
            if (chosen == null)
            {
                SetStatus("请先点击“读取可用运营商”，然后选择你的运营商。", Bad);
                return;
            }
            LoginFlow prepared = _flow;
            bool needPrepare = prepared == null;
            SetBusy(true);
            SetStatus(needPrepare ? "正在验证账号并测试所选运营商的登录，请稍候……" : "正在提交所选运营商并测试联网，请稍候……", Muted);

            bool loginOk = false;
            string loginError = null;
            try
            {
                await Task.Run(delegate
                {
                    if (needPrepare)
                    {
                        using (var f = new LoginFlow())
                        {
                            List<ProviderOption> opts = f.Prepare(user, pass);
                            ProviderOption offered = FindOption(opts, chosen.Value);
                            if (offered == null) throw new Exception("门户本次未提供运营商“" + chosen.Name + "”，请重新读取运营商列表后再选择。");
                            f.Complete(offered.Value);
                        }
                    }
                    else
                    {
                        ProviderOption offered = FindOption(prepared.Options, chosen.Value);
                        if (offered == null) throw new Exception("门户本次未提供运营商“" + chosen.Name + "”，请重新读取运营商列表后再选择。");
                        prepared.Complete(offered.Value);
                    }
                });
                loginOk = true;
            }
            catch (Exception ex) { loginError = ex.Message; }

            if (!loginOk)
            {
                if (prepared != null)
                {
                    prepared.Dispose();
                    if (object.ReferenceEquals(_flow, prepared)) _flow = null;
                }
                SetBusy(false);
                SetStatus("登录测试失败：" + loginError, Bad);
                Program.Log("ui: login test failed: " + loginError);
                return;
            }
            if (prepared != null)
            {
                prepared.Dispose();
                if (object.ReferenceEquals(_flow, prepared)) _flow = null;
            }

            string saveError = null;
            try
            {
                ConfigStore.SaveCredentials(user, pass);
                var fresh = new AppSettings();
                fresh.Service = chosen.Value;
                fresh.ServiceName = chosen.Name;
                fresh.LogRetentionDays = (int)_numLogDays.Value;
                fresh.LogMaxTotalMB = (int)_numLogMaxMB.Value;
                ConfigStore.SaveSettings(fresh);
                _settings = fresh;
                LocalLog.Configure(fresh.LogRetentionDays, fresh.LogMaxTotalMB);
                Program.Log("ui: local log policy keepDays=" + fresh.LogRetentionDays + "; maxMB=" + fresh.LogMaxTotalMB);
            }
            catch (Exception ex) { saveError = ex.Message; }
            if (saveError != null)
            {
                SetBusy(false);
                SetStatus("已通过登录测试，但保存本机设置失败：" + saveError, Bad);
                Program.Log("ui: saving configuration failed: " + saveError);
                return;
            }

            string warning = null;
            try
            {
                if (_chkAutoStart.Checked) StartupManager.Enable();
                else StartupManager.Disable();
            }
            catch (Exception ex)
            {
                warning = "设置开机自启失败：" + ex.Message;
                Program.Log("ui: startup shortcut failed: " + ex.Message);
            }

            string daemonWarning = await Task.Run(delegate
            {
                if (!Program.StopDaemonForRestart(8000)) return "未能停止旧的后台服务，请稍后再试。";
                return Program.StartDaemonAndVerify(4000);
            });
            if (daemonWarning != null)
            {
                if (warning != null) warning += "\r\n";
                warning += daemonWarning;
                Program.Log("ui: daemon start/stop warning: " + daemonWarning);
            }
            SetBusy(false);

            string msg = "设置已保存，登录测试成功。\r\n\r\n运营商：" + chosen.Name + " (" + chosen.Value + ")\r\n开机自启：" + (_chkAutoStart.Checked ? "已启用" : "未启用")
                + "\r\n日志目录：" + LocalLog.DirectoryPath
                + "\r\n日志保留：" + _settings.LogRetentionDays + " 天，最多占用 " + _settings.LogMaxTotalMB + " MB（仅保存在本机）";
            if (warning == null)
            {
                msg += "\r\n后台服务：已启动\r\n\r\n关闭此窗口后，程序会在后台静默运行；掉线后自动重连。";
                Program.Log("ui: settings saved; service=" + chosen.Value + "; autoStart=" + _chkAutoStart.Checked);
                MessageBox.Show(this, msg, "设置成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                _loading = true;
                Close();
            }
            else
            {
                msg += "\r\n\r\n但有以下提示需要处理：\r\n" + warning + "\r\n\r\n本次已登录成功，设置也已保存。请重新打开本程序检查后台服务或开机自启状态。";
                SetStatus("设置已保存，但有一条提示：" + warning, Warn);
                Program.Log("ui: settings saved with warning: " + warning);
                MessageBox.Show(this, msg, "设置已保存（有提示）", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OpenLogsFolder()
        {
            try
            {
                string dir = LocalLog.DirectoryPath;
                Directory.CreateDirectory(dir);
                Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch (Exception ex)
            {
                SetStatus("无法打开日志文件夹：" + ex.Message + "\r\n路径：" + LocalLog.DirectoryPath, Bad);
            }
        }

        private async Task StopDaemonAsync()
        {
            if (_busy) return;
            var answer = MessageBox.Show(this, "将停止当前后台自动登录服务。\r\n\r\n如果仍启用开机自启，下次登录 Windows 后会再次启动；本次登录期间不会自动重连。\r\n\r\n确定要停止吗？", "停止后台服务", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;
            SetBusy(true);
            SetStatus("正在停止后台服务……", Muted);
            bool stopped = false;
            try { stopped = await Task.Run(delegate { return Program.StopDaemonForRestart(8000); }); }
            catch { stopped = false; }
            SetBusy(false);
            if (stopped)
            {
                SetStatus("后台服务已停止。本次登录期间不会自动重连；要重新启用，请点击“保存并登录”。", Warn);
                Program.Log("ui: daemon stopped by user");
            }
            else
            {
                SetStatus("未能在限定时间内停止后台服务。请稍后再试，或点击“打开日志文件夹”查看当天日志。", Bad);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_busy)
            {
                e.Cancel = true;
                return;
            }
            DisposeFlow();
            _loading = true;
            try { _txtPass.Text = ""; } catch { }
            base.OnFormClosing(e);
        }

        // Test-only helper used by --ui-preview to populate a realistic post-discovery state.
        private void SetPreviewOptions()
        {
            _discovered = true;
            _btnDiscover.Text = "重新读取运营商";
            _cbService.Items.Clear();
            _cbService.Items.Add(new ProviderOption("ctcc", "电信"));
            _cbService.Items.Add(new ProviderOption("cmcc", "移动"));
            _cbService.Items.Add(new ProviderOption("unicom", "联通"));
            _cbService.SelectedIndex = 0;
            SetStatus("账号验证成功，共 3 个运营商。当前选中“电信”，确认后点击“保存并登录”。", Good);
            UpdateEnabledState();
        }

        internal static void RenderPreview(string outputPath, bool withOptions)
        {
            if (string.IsNullOrEmpty(outputPath)) throw new ArgumentException("missing preview output path");
            using (var f = new SettingsForm())
            {
                if (withOptions) f.SetPreviewOptions();
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(-2400, 80);
                f.ShowInTaskbar = false;
                f.Show();
                Application.DoEvents();
                using (var bmp = new Bitmap(f.Width, f.Height))
                {
                    f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                    bmp.Save(outputPath, ImageFormat.Png);
                }
                f.Close();
            }
        }
    }
}
