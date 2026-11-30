using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GeminiMcpManager
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main()
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    internal sealed class TsInfo
    {
        public bool LoggedIn;
        public string Dns = "";
        public bool Funnel;
        public string Detail = "";
    }

    internal sealed class MainForm : Form
    {
        private const int GatewayPort = 18767;
        private const int BackendPort = 18766;

        private readonly string _root;
        private readonly string _envFile;
        private readonly string _venvPy;
        private readonly string _stateDir;
        private readonly string _credFile;
        private readonly string _tailscale;

        private Label _lblTs;
        private Label _lblFunnel;
        private Label _lblSvc;
        private Label _lblPort;
        private TextBox _txtUrl;
        private TextBox _txtPw;
        private CheckBox _chkShow;
        private Button _btnStart;
        private Button _btnStop;
        private Button _btnRestart;
        private ComboBox _cmbMode;
        private TextBox _txtWs;
        private TextBox _txtLog;
        private Timer _timer;

        private Process _proc;
        private string _dns = "";
        private bool _closing;
        private NotifyIcon _tray;
        private bool _reallyExit;

        public MainForm()
        {
            _root = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            _envFile = Path.Combine(_root, ".env");
            _venvPy = Path.Combine(_root, ".venv", "Scripts", "python.exe");
            _stateDir = Path.Combine(_root, "state");
            _credFile = Path.Combine(_root, "CREDENTIALS.txt");
            _tailscale = FindTailscale();

            Text = "Gemini MCP 管理器";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(980, 700);
            ClientSize = new Size(1020, 760);
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Color.FromArgb(243, 244, 246);

            BuildUi();
            LoadCredentials();

            _timer = new Timer { Interval = 3000 };
            _timer.Tick += async (s, e) => await RefreshStateAsync();
            _timer.Start();

            Shown += async (s, e) =>
            {
                Log("管理器已启动。确认 Tailscale 已登录后点「启动服务」。");
                await RefreshStateAsync();
            };
            FormClosing += OnFormClosing;
            SetupTray();
        }

        private static string FindTailscale()
        {
            var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in pathVar.Split(';'))
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(dir)) continue;
                    var cand = Path.Combine(dir.Trim('"'), "tailscale.exe");
                    if (File.Exists(cand)) return cand;
                }
                catch { }
            }
            foreach (var cand in new[]
            {
                @"C:\Program Files\Tailscale\tailscale.exe",
                @"C:\Program Files (x86)\Tailscale\tailscale.exe"
            })
            {
                if (File.Exists(cand)) return cand;
            }
            return null;
        }

        // ---------------- UI ----------------
        private void BuildUi()
        {
            var header = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Color.FromArgb(243, 244, 246) };
            var title = new Label
            {
                Text = "Gemini MCP 管理器",
                Font = new Font("Microsoft YaHei UI", 14F, FontStyle.Bold),
                ForeColor = Color.FromArgb(17, 24, 39),
                AutoSize = true,
                Location = new Point(16, 12)
            };
            var btnRefresh = new Button
            {
                Text = "刷新状态",
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(8, 4, 8, 4),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            btnRefresh.Click += async (s, e) => await RefreshStateAsync();
            header.Controls.Add(title);
            header.Controls.Add(btnRefresh);
            Controls.Add(header);
            btnRefresh.Location = new Point(ClientSize.Width - btnRefresh.Width - 16, 12);

            int cardW = ClientSize.Width - 16;

            var pnlStatus = Card(8, 62, 76);
            _lblTs = StatusLabel(12, 12, "Tailscale: 检测中");
            _lblFunnel = StatusLabel(12, 42, "Funnel: 检测中");
            _lblSvc = StatusLabel(cardW / 2, 12, "服务: 检测中");
            _lblPort = StatusLabel(cardW / 2, 42, "端口: -");
            pnlStatus.Controls.Add(_lblTs);
            pnlStatus.Controls.Add(_lblFunnel);
            pnlStatus.Controls.Add(_lblSvc);
            pnlStatus.Controls.Add(_lblPort);
            Controls.Add(pnlStatus);

            var pnlCred = Card(8, 146, 96);
            var l1 = new Label { Text = "MCP URL", Location = new Point(12, 17), AutoSize = true, ForeColor = Color.FromArgb(17, 24, 39) };
            _txtUrl = new TextBox { Location = new Point(96, 14), Width = cardW - 96 - 84, ReadOnly = true, Font = new Font("Consolas", 9F), BackColor = Color.White, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            var b1 = BarButton("复制", cardW - 76, 12);
            b1.Click += (s, e) => CopyText(_txtUrl.Text);
            var l2 = new Label { Text = "授权密码", Location = new Point(12, 57), AutoSize = true, ForeColor = Color.FromArgb(17, 24, 39) };
            _txtPw = new TextBox { Location = new Point(96, 54), Width = cardW - 96 - 190, ReadOnly = true, Font = new Font("Consolas", 9F), UseSystemPasswordChar = true, BackColor = Color.White, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            _chkShow = new CheckBox { Text = "显示", AutoSize = true, Margin = new Padding(4, 6, 8, 0) };
            _chkShow.CheckedChanged += (s, e) => _txtPw.UseSystemPasswordChar = !_chkShow.Checked;
            var b2 = BarButton("复制", cardW - 76, 52);
            b2.Click += (s, e) => CopyText(_txtPw.Text);
            var pwBar = new FlowLayoutPanel
            {
                Location = new Point(cardW - 186, 52),
                Size = new Size(180, 30),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Color.White
            };
            pwBar.Controls.Add(_chkShow);
            pwBar.Controls.Add(b2);
            foreach (var c in new Control[] { l1, _txtUrl, b1, l2, _txtPw, pwBar }) pnlCred.Controls.Add(c);
            Controls.Add(pnlCred);

            var ctrl = new FlowLayoutPanel
            {
                Location = new Point(8, 250),
                Size = new Size(cardW, 44),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Color.Transparent
            };
            _btnStart = FlowButton("启动服务");
            _btnStop = FlowButton("停止服务");
            _btnRestart = FlowButton("重启服务");
            _btnStart.Click += async (s, e) => await StartServiceAsync();
            _btnStop.Click += (s, e) => StopService();
            _btnRestart.Click += async (s, e) => { StopService(); await Task.Delay(1200); await StartServiceAsync(); };
            var bWs = FlowButton("打开工作目录");
            bWs.Click += (s, e) => OpenPath(ReadEnv().TryGetValue("SCM_WORKSPACE", out var w) ? w : _root);
            var bState = FlowButton("打开状态目录");
            bState.Click += (s, e) => OpenPath(_stateDir);
            var bCred = FlowButton("查看凭据文件");
            bCred.Click += (s, e) => OpenPath(_credFile);
            ctrl.Controls.Add(_btnStart);
            ctrl.Controls.Add(_btnStop);
            ctrl.Controls.Add(_btnRestart);
            ctrl.Controls.Add(bWs);
            ctrl.Controls.Add(bState);
            ctrl.Controls.Add(bCred);
            Controls.Add(ctrl);

            var pnlCfg = Card(8, 300, 96);
            var l3 = new Label { Text = "权限模式", Location = new Point(12, 17), AutoSize = true, ForeColor = Color.FromArgb(17, 24, 39) };
            _cmbMode = new ComboBox { Location = new Point(96, 14), Width = 130, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbMode.Items.AddRange(new object[] { "safe", "trusted", "dangerous" });
            var bPw = BarButton("重新生成密码", cardW - 196, 12);
            bPw.Click += (s, e) => ResetPassword();
            var bEnv = BarButton("打开 .env", cardW - 92, 12);
            bEnv.Click += (s, e) => OpenPath(_envFile);
            var l4 = new Label { Text = "工作目录", Location = new Point(12, 57), AutoSize = true, ForeColor = Color.FromArgb(17, 24, 39) };
            _txtWs = new TextBox { Location = new Point(96, 54), Width = cardW - 96 - 190, Font = new Font("Consolas", 9F), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            var bBrowse = BarButton("浏览", cardW - 196, 52);
            bBrowse.Click += (s, e) => BrowseWorkspace();
            var bSave = BarButton("保存设置", cardW - 92, 52);
            bSave.Click += async (s, e) => await SaveSettingsAsync();
            foreach (var c in new Control[] { l3, _cmbMode, bPw, bEnv, l4, _txtWs, bBrowse, bSave }) pnlCfg.Controls.Add(c);
            Controls.Add(pnlCfg);

            var pnlLog = new Panel
            {
                Location = new Point(8, 404),
                Size = new Size(cardW, ClientSize.Height - 404 - 12),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };
            var lLog = new Label { Text = "服务日志", Location = new Point(10, 8), AutoSize = true, ForeColor = Color.FromArgb(17, 24, 39) };
            _txtLog = new TextBox
            {
                Location = new Point(10, 30),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.FromArgb(17, 24, 39),
                ForeColor = Color.FromArgb(209, 250, 229),
                Font = new Font("Consolas", 9F),
                BorderStyle = BorderStyle.None,
                WordWrap = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom
            };
            _txtLog.Size = new Size(pnlLog.Width - 20, pnlLog.Height - 40);
            pnlLog.Controls.Add(lLog);
            pnlLog.Controls.Add(_txtLog);
            Controls.Add(pnlLog);
        }

        private static Button FlowButton(string text)
        {
            return new Button
            {
                Text = text,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(10, 5, 10, 5),
                Margin = new Padding(0, 0, 6, 0)
            };
        }

        private static Button BarButton(string text, int x, int y)
        {
            return new Button
            {
                Text = text,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(8, 3, 8, 3),
                Location = new Point(x, y),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
        }

        private Panel Card(int x, int y, int h)
        {
            return new Panel
            {
                Location = new Point(x, y),
                Size = new Size(ClientSize.Width - x - 8, h),
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
        }

        private static Label StatusLabel(int x, int y, string text)
        {
            return new Label { Location = new Point(x, y), Text = text, AutoSize = true, ForeColor = Color.FromArgb(17, 24, 39) };
        }

        // ---------------- helpers ----------------
        private static bool PortOpen(int port)
        {
            try
            {
                using (var c = new TcpClient())
                {
                    var task = c.ConnectAsync("127.0.0.1", port);
                    return task.Wait(400) && c.Connected;
                }
            }
            catch { return false; }
        }

        private void Log(string msg)
        {
            if (_closing || IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string>(Log), msg); } catch { }
                return;
            }
            _txtLog.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + Environment.NewLine);
            if (_txtLog.TextLength > 200000) _txtLog.Clear();
        }

        private void CopyText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            try { Clipboard.SetText(text); Log("已复制到剪贴板。"); }
            catch (Exception ex) { Log("复制失败: " + ex.Message); }
        }

        private static void OpenPath(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path)) return;
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show("无法打开: " + ex.Message, "Gemini MCP 管理器"); }
        }

        private Dictionary<string, string> ReadEnv()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(_envFile)) return d;
            foreach (var raw in File.ReadAllLines(_envFile))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var idx = line.IndexOf('=');
                if (idx <= 0) continue;
                d[line.Substring(0, idx).Trim()] = line.Substring(idx + 1).Trim();
            }
            return d;
        }

        private void WriteEnv(Dictionary<string, string> updates)
        {
            var lines = File.Exists(_envFile) ? File.ReadAllLines(_envFile).ToList() : new List<string>();
            var outLines = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Length > 0 && !line.StartsWith("#") && line.IndexOf('=') > 0)
                {
                    var key = line.Substring(0, line.IndexOf('=')).Trim();
                    if (updates.ContainsKey(key))
                    {
                        outLines.Add(key + "=" + updates[key]);
                        seen.Add(key);
                        continue;
                    }
                }
                outLines.Add(raw);
            }
            foreach (var kv in updates)
            {
                if (!seen.Contains(kv.Key)) outLines.Add(kv.Key + "=" + kv.Value);
            }
            File.WriteAllLines(_envFile, outLines, new UTF8Encoding(false));
        }

        private void LoadCredentials()
        {
            var env = ReadEnv();
            _txtUrl.Text = (_dns.Length > 0 ? "https://" + _dns : (env.TryGetValue("CODING_TOOLS_MCP_SERVER_URL", out var o) ? o : "")).TrimEnd('/') + "/mcp";
            _txtPw.Text = env.TryGetValue("CODING_TOOLS_MCP_OAUTH_PASSWORD", out var p) ? p : "";
            if (env.TryGetValue("SCM_PERMISSION_MODE", out var m)) _cmbMode.SelectedItem = m; else _cmbMode.SelectedItem = "dangerous";
            if (env.TryGetValue("SCM_WORKSPACE", out var w)) _txtWs.Text = w;
        }

        // ---------------- state ----------------
        private async Task<TsInfo> GetTailscaleAsync()
        {
            if (_tailscale == null) return new TsInfo { Detail = "Tailscale 未安装" };
            try
            {
                var psi = new ProcessStartInfo(_tailscale, "status --json")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                using (var p = Process.Start(psi))
                {
                    var outTask = p.StandardOutput.ReadToEndAsync();
                    var errTask = p.StandardError.ReadToEndAsync();
                    var ok = await Task.Run(() => p.WaitForExit(8000));
                    if (!ok) { try { p.Kill(); } catch { } return new TsInfo { Detail = "Tailscale 响应超时" }; }
                    var text = await outTask;
                    await errTask;
                    if (p.ExitCode != 0) return new TsInfo { Detail = "Tailscale 未登录" };
                    var m = Regex.Match(text, "\"DNSName\"\\s*:\\s*\"([^\"]+)\"");
                    if (!m.Success) return new TsInfo { Detail = "Tailscale 未登录" };
                    var dns = m.Groups[1].Value.TrimEnd('.');
                    if (dns.Length == 0) return new TsInfo { Detail = "Tailscale 未登录" };
                    var funnel = await GetFunnelAsync();
                    return new TsInfo { LoggedIn = true, Dns = dns, Funnel = funnel, Detail = dns };
                }
            }
            catch (Exception ex) { return new TsInfo { Detail = "检测失败: " + ex.Message }; }
        }

        private async Task<bool> GetFunnelAsync()
        {
            try
            {
                var psi = new ProcessStartInfo(_tailscale, "funnel status")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    var outTask = p.StandardOutput.ReadToEndAsync();
                    await Task.Run(() => p.WaitForExit(6000));
                    var text = await outTask;
                    return text.IndexOf("Funnel on", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch { return false; }
        }

        private async Task RefreshStateAsync()
        {
            var ts = await GetTailscaleAsync();
            _dns = ts.Dns;
            _lblTs.Text = ts.LoggedIn ? "Tailscale: 已登录 " + ts.Dns : "Tailscale: " + ts.Detail;
            _lblTs.ForeColor = ts.LoggedIn ? Color.FromArgb(4, 120, 87) : Color.FromArgb(185, 28, 28);
            _lblFunnel.Text = ts.Funnel ? "Funnel: 已开启" : "Funnel: 未开启";
            _lblFunnel.ForeColor = ts.Funnel ? Color.FromArgb(4, 120, 87) : Color.FromArgb(180, 83, 9);
            var up = PortOpen(GatewayPort);
            _lblSvc.Text = up ? "服务: 运行中" : "服务: 已停止";
            _lblSvc.ForeColor = up ? Color.FromArgb(4, 120, 87) : Color.FromArgb(185, 28, 28);
            _lblPort.Text = "端口: 18767=" + (up ? "开" : "关") + " / 18766=" + (PortOpen(BackendPort) ? "开" : "关");
            LoadCredentials();
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            var running = (_proc != null && !_proc.HasExited) || PortOpen(GatewayPort);
            _btnStart.Enabled = !running;
            _btnStop.Enabled = running;
        }

        // ---------------- service ----------------
        private async Task StartServiceAsync()
        {
            if (_proc != null && !_proc.HasExited) return;
            if (!File.Exists(_venvPy))
            {
                MessageBox.Show("找不到虚拟环境 Python：\n" + _venvPy, "Gemini MCP 管理器");
                return;
            }
            var ts = await GetTailscaleAsync();
            if (!ts.LoggedIn)
            {
                MessageBox.Show("Tailscale 未就绪：" + ts.Detail + "\n\n请先运行 tailscale up 登录。", "Gemini MCP 管理器");
                return;
            }
            if (!ts.Funnel)
            {
                Log("Funnel 未开启，正在尝试开启 ...");
                await StartFunnelAsync();
            }
            var env = ReadEnv();
            var expected = "https://" + ts.Dns;
            env.TryGetValue("CODING_TOOLS_MCP_SERVER_URL", out var origin);
            if (!string.Equals(origin, expected, StringComparison.OrdinalIgnoreCase) && Directory.Exists(_stateDir))
            {
                MessageBox.Show("配置里的域名与当前 Tailscale 域名不一致：\n\n配置: " + origin + "\n当前: " + expected + "\n\nOAuth 状态绑定旧域名。请先停止服务并删除 state 目录，再重试。", "Gemini MCP 管理器");
                return;
            }
            if (!string.Equals(origin, expected, StringComparison.OrdinalIgnoreCase))
            {
                WriteEnv(new Dictionary<string, string> { { "CODING_TOOLS_MCP_SERVER_URL", expected } });
                Log("已写入新域名 " + expected);
            }
            try
            {
                var psi = new ProcessStartInfo(_venvPy, "-m server_control_mcp --env-file \"" + _envFile + "\" serve")
                {
                    WorkingDirectory = _root,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                _proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
                _proc.OutputDataReceived += (s, e) => { if (e.Data != null) Log(e.Data); };
                _proc.ErrorDataReceived += (s, e) => { if (e.Data != null) Log(e.Data); };
                _proc.Start();
                _proc.BeginOutputReadLine();
                _proc.BeginErrorReadLine();
                Log("服务已启动，PID " + _proc.Id);
                await Task.Delay(1500);
                await RefreshStateAsync();
            }
            catch (Exception ex)
            {
                Log("启动失败: " + ex.Message);
                MessageBox.Show("启动失败：\n" + ex.Message, "Gemini MCP 管理器");
            }
        }

        private async Task StartFunnelAsync()
        {
            try
            {
                var psi = new ProcessStartInfo(_tailscale, "funnel --bg " + GatewayPort)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    var outTask = p.StandardOutput.ReadToEndAsync();
                    var ok = await Task.Run(() => p.WaitForExit(12000));
                    if (!ok) { try { p.Kill(); } catch { } }
                    var text = await outTask;
                    if (text.IndexOf("not enabled", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        Log("Funnel 未在 tailnet 启用。请在 Tailscale 管理后台启用后再试。");
                        var m = Regex.Match(text, @"https://login\.tailscale\.com/\S+");
                        if (m.Success) OpenPath(m.Value);
                    }
                    else Log("Funnel 命令已执行。");
                }
            }
            catch (Exception ex) { Log("Funnel 启动失败: " + ex.Message); }
        }

        private void StopService()
        {
            var stopped = false;
            if (_proc != null && !_proc.HasExited)
            {
                try { Taskkill(_proc.Id); stopped = true; } catch (Exception ex) { Log("停止失败: " + ex.Message); }
            }
            if (PortOpen(GatewayPort))
            {
                try
                {
                    var psi = new ProcessStartInfo("netstat", "-ano -p tcp")
                    {
                        RedirectStandardOutput = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using (var p = Process.Start(psi))
                    {
                        var text = p.StandardOutput.ReadToEnd();
                        p.WaitForExit(4000);
                        foreach (var line in text.Split('\n'))
                        {
                            if (line.IndexOf(":" + GatewayPort, StringComparison.Ordinal) >= 0 &&
                                line.IndexOf("LISTEN", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                var parts = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                                if (parts.Length >= 5)
                                {
                                    int pid;
                                    if (int.TryParse(parts[parts.Length - 1], out pid))
                                    {
                                        try { Taskkill(pid); stopped = true; } catch { }
                                    }
                                }
                            }
                        }
                    }
                }
                catch { }
            }
            _proc = null;
            Log(stopped ? "服务已停止。" : "服务本来就没在运行。");
            UpdateButtons();
        }

        private static void Taskkill(int pid)
        {
            var psi = new ProcessStartInfo("taskkill", "/F /T /PID " + pid)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var p = Process.Start(psi)) { p.WaitForExit(6000); }
        }

        // ---------------- settings ----------------
        private void BrowseWorkspace()
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择 Gemini 的工作根目录";
                try { dlg.SelectedPath = _txtWs.Text; } catch { }
                if (dlg.ShowDialog(this) == DialogResult.OK) _txtWs.Text = dlg.SelectedPath;
            }
        }

        private async Task SaveSettingsAsync()
        {
            WriteEnv(new Dictionary<string, string>
            {
                { "SCM_PERMISSION_MODE", _cmbMode.SelectedItem as string ?? "dangerous" },
                { "SCM_WORKSPACE", _txtWs.Text.Trim() }
            });
            Log("设置已保存：模式=" + _cmbMode.SelectedItem + "，工作目录=" + _txtWs.Text.Trim());
            if (PortOpen(GatewayPort))
            {
                if (MessageBox.Show("设置已保存。需要重启服务才能生效，现在重启吗？", "Gemini MCP 管理器", MessageBoxButtons.YesNo) == DialogResult.Yes)
                {
                    StopService();
                    await Task.Delay(1200);
                    await StartServiceAsync();
                }
            }
            await Task.CompletedTask;
        }

        private void ResetPassword()
        {
            if (MessageBox.Show(
                "重新生成密码会立即断开 Gemini 的现有连接，并清除 OAuth 状态。\n之后需要在 Gemini 里重新添加应用、输入新密码。\n\n继续吗？",
                "Gemini MCP 管理器", MessageBoxButtons.YesNo) != DialogResult.Yes) return;

            var bytes = new byte[32];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            var pw = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

            var wasRunning = PortOpen(GatewayPort);
            StopService();
            WriteEnv(new Dictionary<string, string> { { "CODING_TOOLS_MCP_OAUTH_PASSWORD", pw } });
            try
            {
                if (Directory.Exists(_stateDir)) Directory.Delete(_stateDir, true);
                Log("OAuth 状态目录已清除。");
            }
            catch (Exception ex) { Log("清除状态失败: " + ex.Message); }

            LoadCredentials();
            UpdateCredFile();
            Log("新密码已生成：" + pw);
            MessageBox.Show("新密码已生成并写入配置：\n\n" + pw + "\n\nCREDENTIALS.txt 已同步更新，请在 Gemini 里重新授权。", "Gemini MCP 管理器");

            if (wasRunning)
            {
                var t = new Timer { Interval = 1200 };
                t.Tick += async (s, e) =>
                {
                    t.Stop();
                    t.Dispose();
                    await StartServiceAsync();
                };
                t.Start();
            }
        }

        private void UpdateCredFile()
        {
            try
            {
                if (!File.Exists(_credFile)) return;
                var text = File.ReadAllText(_credFile, Encoding.UTF8);
                var env = ReadEnv();
                if (env.TryGetValue("CODING_TOOLS_MCP_OAUTH_PASSWORD", out var pw))
                {
                    text = Regex.Replace(text, @"(授权密码\s*:\s*)\S+", m => m.Groups[1].Value + pw);
                }
                if (_dns.Length > 0)
                {
                    text = Regex.Replace(text, @"(MCP URL\s*:\s*)\S+", m => m.Groups[1].Value + "https://" + _dns + "/mcp");
                }
                File.WriteAllText(_credFile, text, new UTF8Encoding(false));
                Log("CREDENTIALS.txt 已同步更新。");
            }
            catch (Exception ex) { Log("更新凭据文件失败: " + ex.Message); }
        }

        private void SetupTray()
        {
            Icon icon;
            using (var bmp = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (var b = new SolidBrush(Color.FromArgb(16, 185, 129))) g.FillEllipse(b, 1, 1, 29, 29);
                    using (var font = new Font("Segoe UI", 15F, FontStyle.Bold))
                        g.DrawString("G", font, Brushes.White, new PointF(8, 3));
                }
                icon = Icon.FromHandle(bmp.GetHicon());
            }

            _tray = new NotifyIcon
            {
                Icon = icon,
                Text = "Gemini MCP 管理器",
                Visible = true
            };
            var menu = new ContextMenuStrip { Font = new Font("Microsoft YaHei UI", 9F) };
            menu.Items.Add("显示主窗口", null, (s, e) => ShowMain());
            menu.Items.Add(new ToolStripSeparator());
            var miStart = menu.Items.Add("启动服务", null, async (s, e) => await StartServiceAsync());
            var miStop = menu.Items.Add("停止服务", null, (s, e) => StopService());
            menu.Opening += (s, e) =>
            {
                var running = (_proc != null && !_proc.HasExited) || PortOpen(GatewayPort);
                miStart.Enabled = !running;
                miStop.Enabled = running;
            };
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, (s, e) => ExitApp());
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += (s, e) => ShowMain();
            _tray.BalloonTipTitle = "Gemini MCP 管理器";
            _tray.BalloonTipText = "已最小化到托盘，服务继续运行。右键托盘图标可控制。";
        }

        private void ShowMain()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        private void ExitApp()
        {
            var running = (_proc != null && !_proc.HasExited) || PortOpen(GatewayPort);
            if (running)
            {
                var answer = MessageBox.Show(
                    "MCP 服务正在运行。\n\n是：停止服务并退出\n否：保持服务运行并退出\n取消：返回",
                    "Gemini MCP 管理器", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (answer == DialogResult.Cancel) return;
                if (answer == DialogResult.Yes) StopService();
            }
            _reallyExit = true;
            if (_tray != null)
            {
                _tray.Visible = false;
                _tray.Dispose();
                _tray = null;
            }
            Close();
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (!_reallyExit)
            {
                e.Cancel = true;
                Hide();
                if (_tray != null) _tray.ShowBalloonTip(2000);
                return;
            }
            _closing = true;
        }
    }
}
