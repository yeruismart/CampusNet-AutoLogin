// First-run wizard and settings window for CampusNetAutoLogin 1.3.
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
        private readonly TextBox _txtLogDir = new TextBox();
        private readonly Button _btnBrowseLogs = new Button();
        private readonly Button _btnDefaultLogs = new Button();
        private readonly Button _btnApplyLogs = new Button();
        private readonly Button _btnExportLogs = new Button();
        private readonly Label _lblLogInfo = new Label();

        private LoginFlow _flow;
        private bool _discovered;
        private bool _busy;
        private bool _loading = true;
        private bool _settingLogDirectoryText;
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

        private static void StyleSecondaryButton(Button button, string accessibleName)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.BackColor = Color.FromArgb(237, 245, 253);
            button.ForeColor = Primary;
            button.FlatAppearance.BorderColor = Color.FromArgb(146, 185, 222);
            button.FlatAppearance.BorderSize = 1;
            button.AccessibleName = accessibleName;
        }

        private void BuildUi()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular, GraphicsUnit.Point);
            BackColor = Color.White;
            ClientSize = new Size(600, 696);
            Text = "校园网自动登录 · 设置";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = true;
            ShowIcon = true;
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

            _lblLogInfo.Text = "日志仅保存在本机，不上传。更改目录后，新日志写入新位置，旧日志留在原目录。";
            _lblLogInfo.AutoSize = false;
            _lblLogInfo.Location = new Point(28, 397);
            _lblLogInfo.Size = new Size(544, 22);
            _lblLogInfo.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            _lblLogInfo.ForeColor = Muted;
            _lblLogInfo.AccessibleName = "本地日志说明";
            Controls.Add(_lblLogInfo);

            Controls.Add(MakeLabel("日志目录", 28, 427));
            _txtLogDir.Location = new Point(94, 422);
            _txtLogDir.Size = new Size(386, 30);
            _txtLogDir.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point);
            _txtLogDir.MaxLength = 32000;
            _txtLogDir.AccessibleName = "日志保存目录（仅本机）";
            Controls.Add(_txtLogDir);
            _btnBrowseLogs.Text = "浏览…";
            _btnBrowseLogs.Location = new Point(486, 421);
            _btnBrowseLogs.Size = new Size(86, 32);
            StyleSecondaryButton(_btnBrowseLogs, "浏览并选择日志保存目录");
            Controls.Add(_btnBrowseLogs);

            Controls.Add(MakeLabel("日志保留", 28, 467));
            _numLogDays.Location = new Point(100, 462);
            _numLogDays.Size = new Size(58, 28);
            _numLogDays.Minimum = 1;
            _numLogDays.Maximum = 365;
            _numLogDays.Value = AppSettings.DefaultLogRetentionDays;
            _numLogDays.AccessibleName = "日志保留天数";
            Controls.Add(_numLogDays);
            Controls.Add(MakeLabel("天", 162, 467));

            Controls.Add(MakeLabel("最多占用", 208, 467));
            _numLogMaxMB.Location = new Point(288, 462);
            _numLogMaxMB.Size = new Size(58, 28);
            _numLogMaxMB.Minimum = 1;
            _numLogMaxMB.Maximum = 1024;
            _numLogMaxMB.Value = AppSettings.DefaultLogMaxTotalMB;
            _numLogMaxMB.AccessibleName = "日志最多占用 MB";
            Controls.Add(_numLogMaxMB);
            Controls.Add(MakeLabel("MB", 350, 467));

            _btnLogs.Text = "打开日志目录";
            _btnLogs.Location = new Point(28, 500);
            _btnLogs.Size = new Size(130, 32);
            StyleSecondaryButton(_btnLogs, "打开当前实际使用的本地日志文件夹");
            Controls.Add(_btnLogs);

            _btnExportLogs.Text = "导出日志…";
            _btnExportLogs.Location = new Point(164, 500);
            _btnExportLogs.Size = new Size(124, 32);
            StyleSecondaryButton(_btnExportLogs, "导出本地日志为 ZIP 压缩包");
            Controls.Add(_btnExportLogs);

            _btnDefaultLogs.Text = "恢复默认目录";
            _btnDefaultLogs.Location = new Point(294, 500);
            _btnDefaultLogs.Size = new Size(130, 32);
            StyleSecondaryButton(_btnDefaultLogs, "填入默认日志目录，尚不生效");
            Controls.Add(_btnDefaultLogs);

            _btnApplyLogs.Text = "应用日志设置";
            _btnApplyLogs.Location = new Point(430, 500);
            _btnApplyLogs.Size = new Size(142, 32);
            _btnApplyLogs.FlatStyle = FlatStyle.Flat;
            _btnApplyLogs.BackColor = Color.FromArgb(219, 235, 250);
            _btnApplyLogs.ForeColor = Primary;
            _btnApplyLogs.FlatAppearance.BorderColor = Primary;
            _btnApplyLogs.FlatAppearance.BorderSize = 1;
            _btnApplyLogs.AccessibleName = "应用并保存日志目录与保留策略，重启后台服务";
            Controls.Add(_btnApplyLogs);

            _lblStatus.Location = new Point(28, 545);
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
            _btnStop.Location = new Point(28, 626);
            _btnStop.Size = new Size(158, 42);
            _btnStop.ForeColor = Color.FromArgb(130, 48, 48);
            _btnStop.UseVisualStyleBackColor = true;
            _btnStop.AccessibleName = "停止后台服务";
            Controls.Add(_btnStop);

            _btnClose.Text = "关闭";
            _btnClose.Location = new Point(196, 626);
            _btnClose.Size = new Size(84, 42);
            _btnClose.UseVisualStyleBackColor = true;
            _btnClose.AccessibleName = "关闭设置窗口";
            Controls.Add(_btnClose);

            _btnSave.Text = "保存并登录";
            _btnSave.Location = new Point(290, 626);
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
            _btnExportLogs.Click += async delegate { await ExportLogsAsync(); };
            _btnBrowseLogs.Click += delegate { BrowseLogDirectory(); };
            _btnDefaultLogs.Click += delegate { RestoreDefaultLogDirectory(); };
            _btnApplyLogs.Click += async delegate { await ApplyLogSettingsAsync(); };
            _txtLogDir.TextChanged += OnLogDirectoryTextChanged;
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
            string initialLogDir = saved != null && !string.IsNullOrWhiteSpace(saved.LogDirectory) ? saved.LogDirectory : LocalLog.DefaultDirectoryPath;
            SetLogDirectoryText(initialLogDir);
            LocalLog.Configure((int)_numLogDays.Value, (int)_numLogMaxMB.Value, initialLogDir);
            RefreshLogInfo();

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
                _chkAutoStart.Checked = StartupManager.ComputeInitialAutoStartCheck(saved != null ? saved.AutoStart : null, StartupManager.GetStatus());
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

        private void SetLogDirectoryText(string text)
        {
            _settingLogDirectoryText = true;
            try { _txtLogDir.Text = text ?? ""; }
            finally { _settingLogDirectoryText = false; }
        }

        private void RefreshLogInfo()
        {
            if (LocalLog.IsUsingFallback)
            {
                _lblLogInfo.Text = "所设日志目录当前不可写，实际回退到：" + LocalLog.DirectoryPath + "。请更换目录后再应用。";
                _lblLogInfo.ForeColor = Warn;
            }
            else
            {
                _lblLogInfo.Text = "日志仅保存在本机，不上传。更改目录后，新日志写入新位置，旧日志留在原目录。";
                _lblLogInfo.ForeColor = Muted;
            }
        }

        private void MarkLogDirectoryPending()
        {
            _lblLogInfo.Text = "日志目录已修改，尚未生效。点击“应用日志设置”保存并切换（不影响账号和服务配置）。";
            _lblLogInfo.ForeColor = Warn;
            if (!_busy) SetStatus("日志目录文字已变化，尚未应用。确认路径后点击“应用日志设置”。", Muted);
        }

        private void OnLogDirectoryTextChanged(object sender, EventArgs e)
        {
            if (_settingLogDirectoryText || _loading) return;
            MarkLogDirectoryPending();
        }

        private void BrowseLogDirectory()
        {
            if (_busy) return;
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择日志保存目录（仅保存在本机，不上传）";
                dlg.ShowNewFolderButton = true;
                try
                {
                    string seed = Environment.ExpandEnvironmentVariables(_txtLogDir.Text.Trim().Trim('"').Trim());
                    while (!string.IsNullOrEmpty(seed) && !Directory.Exists(seed))
                    {
                        string parent = Path.GetDirectoryName(seed);
                        if (string.IsNullOrEmpty(parent) || string.Equals(parent, seed, StringComparison.OrdinalIgnoreCase)) { seed = ""; break; }
                        seed = parent;
                    }
                    if (!string.IsNullOrEmpty(seed)) dlg.SelectedPath = seed;
                }
                catch { }
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                SetLogDirectoryText(dlg.SelectedPath);
                MarkLogDirectoryPending();
            }
        }

        private void RestoreDefaultLogDirectory()
        {
            if (_busy) return;
            SetLogDirectoryText(LocalLog.DefaultDirectoryPath);
            MarkLogDirectoryPending();
        }

        private async Task ApplyLogSettingsAsync()
        {
            if (_busy) return;
            if (_settings == null)
            {
                SetStatus("还没有可用的账号与运营商配置。请先填写账号、密码，读取运营商并点击“保存并登录”；日志设置会一并保存。", Bad);
                return;
            }
            string normalized, error;
            if (!LocalLog.TryNormalizeDirectory(_txtLogDir.Text, out normalized, out error))
            {
                SetStatus("日志目录不可用：" + error, Bad);
                return;
            }
            int days = (int)_numLogDays.Value;
            int maxMB = (int)_numLogMaxMB.Value;
            string oldDir = LocalLog.DirectoryPath;
            SetLogDirectoryText(normalized);
            SetBusy(true);
            SetStatus("正在保存日志目录与保留设置并重启后台服务，请稍候……", Muted);
            bool saved = false;
            string failure = null;
            string warning = null;
            string newDir = normalized;
            try
            {
                var fresh = new AppSettings();
                fresh.Service = _settings.Service;
                fresh.ServiceName = _settings.ServiceName;
                fresh.AutoStart = _settings.AutoStart;
                fresh.LogRetentionDays = days;
                fresh.LogMaxTotalMB = maxMB;
                fresh.LogDirectory = normalized;
                Program.Log("ui: applying local log settings: dir=" + normalized + "; keepDays=" + days + "; maxMB=" + maxMB + "; previousDir=" + oldDir);
                ConfigStore.SaveSettings(fresh);
                LocalLog.Configure(days, maxMB, normalized);
                _settings = fresh;
                newDir = LocalLog.DirectoryPath;
                saved = true;
                Program.Log("ui: local log settings saved; logs=" + newDir + "; keepDays=" + days + "; maxMB=" + maxMB);
            }
            catch (Exception ex) { failure = ex.Message; }
            if (saved)
            {
                if (LocalLog.IsUsingFallback) warning = "所设目录不可写，实际回退到：" + LocalLog.DirectoryPath;
                try
                {
                    string daemonWarning = await Task.Run(delegate
                    {
                        if (!Program.StopDaemonForRestart(8000)) return "未能停止旧的后台服务，请稍后再试。";
                        return Program.StartDaemonAndVerify(4000);
                    });
                    if (daemonWarning != null) warning = warning == null ? daemonWarning : warning + "\r\n" + daemonWarning;
                }
                catch (Exception ex) { warning = warning == null ? ("重启后台服务失败：" + ex.Message) : warning + "\r\n重启后台服务失败：" + ex.Message; }
            }
            SetBusy(false);
            RefreshLogInfo();
            if (failure != null)
            {
                SetStatus("保存日志设置失败：" + failure, Bad);
                Program.Log("ui: saving local log settings failed: " + failure);
                MessageBox.Show(this, "日志设置没有保存成功。\r\n\r\n" + failure + "\r\n\r\n原有设置仍保持不变。", "日志设置未保存", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            if (warning != null)
            {
                SetStatus("日志设置已保存，但应用时出现提示：" + warning, Warn);
                Program.Log("ui: local log settings saved with warning: " + warning);
                MessageBox.Show(this, "日志设置已保存，但应用时出现提示：\r\n\r\n" + warning + "\r\n\r\n日志目录：" + newDir + "\r\n保留：" + days + " 天，最多占用 " + maxMB + " MB\r\n\r\n请稍后重试，或重新打开本程序检查后台服务。", "日志设置（有提示）", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            bool dirChanged = !string.Equals(Path.GetFullPath(oldDir).TrimEnd('\\'), Path.GetFullPath(newDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            string msg = "日志设置已保存并生效。\r\n\r\n日志目录：" + newDir + "\r\n保留：" + days + " 天，最多占用 " + maxMB + " MB\r\n后台服务：已重启，账号与运营商设置未改变";
            if (dirChanged) msg += "\r\n\r\n新日志将写入新目录。旧目录中已有的日志保留在原处，不会自动迁移或删除。";
            SetStatus("日志设置已应用。目录：" + newDir + "；保留 " + days + " 天，最多 " + maxMB + " MB。", Good);
            Program.Log("ui: local log settings applied; logs=" + newDir + "; keepDays=" + days + "; maxMB=" + maxMB);
            MessageBox.Show(this, msg, "日志设置已保存", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private async Task ExportLogsAsync()
        {
            if (_busy) return;
            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = "导出本地日志（仅本机，不上传）";
                dlg.Filter = "ZIP 压缩包 (*.zip)|*.zip";
                dlg.DefaultExt = "zip";
                dlg.AddExtension = true;
                dlg.OverwritePrompt = true;
                try
                {
                    string initial = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                    if (string.IsNullOrEmpty(initial) || !Directory.Exists(initial)) initial = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                    if (!string.IsNullOrEmpty(initial) && Directory.Exists(initial)) dlg.InitialDirectory = initial;
                }
                catch { }
                dlg.FileName = "CampusNetLogs-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string destination = dlg.FileName;
                SetBusy(true);
                SetStatus("正在打包当前日志，请稍候……", Muted);
                LogExportResult result = null;
                string error = null;
                try { result = await Task.Run(delegate { return LocalLog.ExportToZip(destination); }); }
                catch (Exception ex) { error = ex.Message; }
                SetBusy(false);
                if (error != null)
                {
                    SetStatus("导出日志失败：" + error, Bad);
                    Program.Log("ui: log export failed: " + error);
                    MessageBox.Show(this, "未能导出日志。\r\n\r\n" + error, "导出日志失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                long kb = (result.ArchiveBytes + 1023) / 1024;
                Program.Log("ui: log export success; files=" + result.FileCount.ToString() + "; bytes=" + result.ArchiveBytes.ToString() + "; destination=" + result.ArchivePath);
                SetStatus("已导出 " + result.FileCount + " 个日志文件（约 " + kb + " KB）到：" + result.ArchivePath, Good);
                string msg = "已导出 " + result.FileCount + " 个日志文件（约 " + kb + " KB）。\r\n\r\n保存位置：" + result.ArchivePath + "\r\n\r\nZIP 只包含当前日志目录中的本地日志及导出说明，不含账号、密码、凭据或设置文件，不会自动上传。";
                MessageBox.Show(this, msg, "日志导出成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
            _txtLogDir.Enabled = !busy;
            _btnBrowseLogs.Enabled = !busy;
            _btnDefaultLogs.Enabled = !busy;
            _btnApplyLogs.Enabled = !busy && _settings != null;
            _btnExportLogs.Enabled = !busy;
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
            _btnApplyLogs.Enabled = _settings != null;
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
            string logDirectory, logDirError;
            if (!LocalLog.TryNormalizeDirectory(_txtLogDir.Text, out logDirectory, out logDirError))
            {
                SetStatus("日志目录不可用：" + logDirError, Bad);
                return;
            }
            SetLogDirectoryText(logDirectory);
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
                fresh.AutoStart = _chkAutoStart.Checked;
                fresh.LogRetentionDays = (int)_numLogDays.Value;
                fresh.LogMaxTotalMB = (int)_numLogMaxMB.Value;
                fresh.LogDirectory = logDirectory;
                ConfigStore.SaveSettings(fresh);
                _settings = fresh;
                LocalLog.Configure(fresh.LogRetentionDays, fresh.LogMaxTotalMB, fresh.LogDirectory);
                Program.Log("ui: local log settings keepDays=" + fresh.LogRetentionDays + "; maxMB=" + fresh.LogMaxTotalMB + "; dir=" + LocalLog.DirectoryPath);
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
                if (_chkAutoStart.Checked)
                {
                    StartupEnableResult startupResult = StartupManager.Enable();
                    if (!string.IsNullOrEmpty(startupResult.WarningText))
                        warning = "开机自启未完全成功：" + startupResult.WarningText;
                }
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
            RefreshLogInfo();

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
