using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;
using NAudio.CoreAudioApi;

namespace DualSenseSfxHaptics;

public partial class MainForm : Form
{
    // ---- 颜色 ----
    static readonly Color OK = Color.FromArgb(46, 160, 67);
    static readonly Color BAD = Color.FromArgb(206, 84, 84);
    static readonly Color MUTE = Color.FromArgb(140, 140, 140);
    static readonly Color BG = Color.FromArgb(32, 34, 40);
    static readonly Color PANEL = Color.FromArgb(42, 45, 53);
    static readonly Color FG = Color.FromArgb(230, 232, 236);

    // ---- 控件 ----
    TextBox txtGamePath = null!;
    Label lblStTrigger = null!, lblStProxy = null!, lblStGame = null!, lblStPad = null!, lblStIconMod = null!;
    Button btnInstall = null!, btnUninstall = null!, btnConnect = null!;
    Button btnInstallIconMod = null!, btnUninstallIconMod = null!;
    Label lblMsg = null!;
    System.Windows.Forms.Timer statusTimer = null!;

    string ProxySrc => Path.Combine(AppContext.BaseDirectory, "proxy", "fmodex64.dll");
    string IconModSrcDir => Path.Combine(AppContext.BaseDirectory, "iconmod");
    string AppDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DualSenseSfxHaptics");
    string SettingsFile => Path.Combine(AppDir, "settings.txt");
    string HapticsConfigFile => Path.Combine(AppDir, "haptics.json");

    public MainForm()
    {
        Text = "只狼 · DualSense 触觉  v0.3.9";
        BackColor = BG;
        ForeColor = FG;
        Font = new Font("Microsoft YaHei UI", 9.5f);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(760, 554);

        EnsureDefaultHapticsConfig();
        BuildUi();

        txtGamePath.Text = LoadGamePath() ?? AutoDetectGame() ?? "";
        ShowHaptics(IsInstalled(txtGamePath.Text) && MatchesPackage(txtGamePath.Text));

        statusTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        statusTimer.Tick += (s, e) => RefreshStatus();
        statusTimer.Start();
        FormClosed += (_, _) => statusTimer.Dispose();
        RefreshStatus();
    }

    // ============================ UI ============================
    void BuildUi()
    {
        int x = 20, w = ClientSize.Width - 40, y = 16;

        var title = new Label {
            Text = "只狼 · DualSense 触觉",
            Font = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold),
            ForeColor = FG, AutoSize = false, Location = new Point(x, y), Size = new Size(460, 32),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        Controls.Add(title);
        var sub = new Label {
            Text = "v0.3.9  ·  USB 有线连接",
            ForeColor = MUTE, Location = new Point(x, y + 34), Size = new Size(460, 20),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        Controls.Add(sub);
        installTab = MakeButton("安装与设备", 498, 22, 116, 36);
        settingsTab = MakeButton("震动设置", 624, 22, 116, 36);
        installTab.Click += (_, _) => ShowHaptics(false);
        settingsTab.Click += (_, _) => ShowHaptics(true);
        Controls.AddRange(new Control[] { installTab, settingsTab });
        installPage = new Panel { Location = new Point(0, 82), Size = new Size(ClientSize.Width, 424) };
        Controls.Add(installPage);
        y = 0;

        // ---- 游戏路径 ----
        var gp = MakePanel("游戏目录（只狼 Sekiro）", x, y, w, 92);
        gp.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        installPage.Controls.Add(gp);
        txtGamePath = new TextBox {
            Location = new Point(14, 30), Size = new Size(gp.Width - 28, 26),
            BackColor = Color.FromArgb(28, 30, 36), ForeColor = FG, BorderStyle = BorderStyle.FixedSingle,
            ReadOnly = true, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        gp.Controls.Add(txtGamePath);
        var btnBrowse = MakeButton("浏览…", 14, 60, 90);
        btnBrowse.Click += (s, e) => BrowseGame();
        gp.Controls.Add(btnBrowse);
        var btnAuto = MakeButton("自动检测", 112, 60, 90);
        btnAuto.Click += (s, e) => { var g = AutoDetectGame(); if (g != null) { txtGamePath.Text = g; SaveGamePath(g); RefreshStatus(); } else Msg("没自动找到只狼，请点\"浏览\"手动选游戏目录", BAD); };
        gp.Controls.Add(btnAuto);
        y += 104;

        // ---- 状态 ----
        var sp = MakePanel("状态", x, y, w, 144);
        sp.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        installPage.Controls.Add(sp);
        lblStProxy = MakeStatusLine(sp, 30);
        lblStGame = MakeStatusLine(sp, 52);
        lblStPad = MakeStatusLine(sp, 74);
        lblStTrigger = MakeStatusLine(sp, 96);
        lblStIconMod = MakeStatusLine(sp, 118);
        y += 156;

        // ---- 安装按钮 ----
        btnInstall = MakeButton("安装到游戏", x, y, 222, 40, accent: true);
        btnInstall.Click += (s, e) => DoInstall();
        btnInstall.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        installPage.Controls.Add(btnInstall);
        btnUninstall = MakeButton("卸载 / 还原", x + 238, y, 222, 40);
        btnUninstall.Click += (s, e) => DoUninstall();
        btnUninstall.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        installPage.Controls.Add(btnUninstall);
        btnConnect = MakeButton("连接扳机", x + 476, y, 222, 40);
        btnConnect.Click += (_, _) => ConnectTriggers();
        installPage.Controls.Add(btnConnect);
        y += 54;

        // ---- PS5 按键图标（可选，第三方 Mod Engine + PS5 Glyphs） ----
        var mp = MakePanel("PS5 按键图标（可选，第三方：Mod Engine + PS5 Glyphs，见 iconmod\\CREDITS.txt）", x, y, w, 78);
        mp.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        installPage.Controls.Add(mp);
        btnInstallIconMod = MakeButton("安装图标模组", 14, 30, 176, 34, accent: true);
        btnInstallIconMod.Click += (s, e) => DoInstallIconMod();
        mp.Controls.Add(btnInstallIconMod);
        btnUninstallIconMod = MakeButton("卸载图标模组", 200, 30, 176, 34);
        btnUninstallIconMod.Click += (s, e) => DoUninstallIconMod();
        mp.Controls.Add(btnUninstallIconMod);
        BuildHapticsPage();
        // ---- 消息 ----
        lblMsg = new Label {
            Location = new Point(x, 516), Size = new Size(w, 36), ForeColor = MUTE,
            TextAlign = ContentAlignment.TopLeft,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        Controls.Add(lblMsg);
    }

    // ============================ 音效配置 ============================
    // 不再暴露"音效管理"界面——直接用引擎内置白名单，装上就是全部该震的都震，不用手动勾。
    void EnsureDefaultHapticsConfig()
    {
        Directory.CreateDirectory(AppDir);
        if (File.Exists(HapticsConfigFile)) return;
        var root = new JsonObject {
            ["enabled"] = true,
            ["defaultGain"] = 1.0,
            ["footstepGain"] = 0.3,
            ["dumpEnabled"] = false,
            ["useBuiltinDefaults"] = true,
            ["effects"] = new JsonObject()
        };
        File.WriteAllText(HapticsConfigFile, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    Panel MakePanel(string title, int x, int y, int w, int h)
    {
        var p = new Panel { Location = new Point(x, y), Size = new Size(w, h), BackColor = PANEL };
        p.Paint += (s, e) => {
            using var pen = new Pen(Color.FromArgb(60, 63, 72));
            e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1);
        };
        var t = new Label { Text = title, ForeColor = Color.FromArgb(150, 200, 255),
            Location = new Point(12, 6), AutoSize = true, Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold) };
        p.Controls.Add(t);
        return p;
    }

    Label MakeStatusLine(Panel parent, int y)
    {
        var l = new Label { Location = new Point(14, y), Size = new Size(parent.Width - 28, 20), ForeColor = MUTE, Text = "…" };
        parent.Controls.Add(l);
        return l;
    }

    Button MakeButton(string text, int x, int y, int w, int h = 28, bool accent = false)
    {
        var b = new Button {
            Text = text, Location = new Point(x, y), Size = new Size(w, h),
            FlatStyle = FlatStyle.Flat, ForeColor = FG,
            BackColor = accent ? Color.FromArgb(52, 108, 170) : Color.FromArgb(56, 60, 70),
            UseVisualStyleBackColor = false, Cursor = Cursors.Hand
        };
        b.FlatAppearance.BorderColor = Color.FromArgb(80, 84, 94);
        return b;
    }

    // ============================ 状态刷新 ============================
    void RefreshStatus()
    {
        string dir = txtGamePath.Text.Trim();
        bool proxyBundled = File.Exists(ProxySrc) && File.Exists(Path.Combine(Path.GetDirectoryName(ProxySrc)!, "SekiroDualSense.exe"));
        bool installed = IsInstalled(dir);
        using var game = Process.GetProcessesByName("sekiro").FirstOrDefault();
        bool gameRunning = game != null;
        bool iconModInstalled = IsIconModInstalled(dir);
        bool iconModBundled = Directory.Exists(IconModSrcDir);

        bool pad = false;
        try { pad = DetectDualSense(); } catch { }

        bool current = installed && proxyBundled && MatchesPackage(dir);
        SetDot(lblStProxy, current, current ? "已安装 v0.3.9" :
            installed ? "游戏文件与本面板版本不一致，请退出游戏后点「修复 / 更新」" :
            (Directory.Exists(dir) ? "代理未安装（点\"安装到游戏\"）" : "先选择游戏目录"));
        SetDot(lblStGame, gameRunning ? (bool?)true : null,
            gameRunning ? "只狼正在运行" : "只狼未运行");
        SetDot(lblStPad, pad, pad ? "已检测到 DualSense 音频设备" : "未检测到 DualSense（请 USB 连接）");
        UpdateOutputStatus(game);
        SetDot(lblStIconMod, iconModInstalled ? (bool?)true : null,
            iconModInstalled ? "PS5 按键图标已安装" : "PS5 按键图标未安装（可选）");

        // 按钮可用性
        btnInstall.Enabled = proxyBundled && Directory.Exists(dir) && !gameRunning;
        btnInstall.Text = installed ? "修复 / 更新" : "安装到游戏";
        btnUninstall.Enabled = installed && !gameRunning;
        btnConnect.Enabled = gameRunning && current && !triggerResponding;
        btnInstallIconMod.Enabled = iconModBundled && Directory.Exists(dir) && !gameRunning;
        btnUninstallIconMod.Enabled = iconModInstalled && !gameRunning;

        if (!proxyBundled) Msg("⚠ 找不到打包的代理 DLL（proxy\\fmodex64.dll）。请先编译 fmod_probe。", BAD);
        else if (gameRunning && !installed) Msg("只狼运行中，安装/卸载需先关闭游戏。", MUTE);
    }

    (string, DateTime, DateTime, DateTime, DateTime) lastFiles;
    bool matchesPackage;
    bool triggerResponding;

    bool MatchesPackage(string dir)
    {
        string worker = Path.Combine(Path.GetDirectoryName(ProxySrc)!, "SekiroDualSense.exe");
        string dll = Path.Combine(dir, "fmodex64.dll");
        string exe = Path.Combine(dir, "SekiroDualSense.exe");
        try {
            var stamp = (dir, File.GetLastWriteTimeUtc(dll), File.GetLastWriteTimeUtc(exe),
                File.GetLastWriteTimeUtc(ProxySrc), File.GetLastWriteTimeUtc(worker));
            if (stamp == lastFiles) return matchesPackage;
            matchesPackage = File.Exists(dll) && File.Exists(exe) &&
                ModInstall.Hash(dll) == ModInstall.Hash(ProxySrc) && ModInstall.Hash(exe) == ModInstall.Hash(worker);
            lastFiles = stamp;
            return matchesPackage;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    void UpdateOutputStatus(Process? game)
    {
        triggerResponding = false;
        if (game == null) {
            SetDot(lblStTrigger, null, "启动游戏后检查 L2 / R2 扳机连接");
            return;
        }
        try {
            using var live = OpenGamePanel();
            if (live != null) {
                bool ready = live.ReadInt32(12) == 1;
                SetDot(lblStPad, ready, ready ? "握把震动已就绪" : "握把震动正在连接，请检查 USB 和音频设备");
            }
            using var map = MemoryMappedFile.OpenExisting(
                @"Local\SekiroDualSense-Triggers-" + game.Id, MemoryMappedFileRights.Read);
            using var status = map.CreateViewAccessor(0, 12, MemoryMappedFileAccess.Read);
            int age = unchecked(Environment.TickCount - status.ReadInt32(0));
            int profile = status.ReadInt32(4);
            triggerResponding = age <= 3000;
            if (age > 3000) SetDot(lblStTrigger, false, "扳机后台暂时没有响应");
            else if (profile == -1) SetDot(lblStTrigger, false, "扳机正在重新连接 USB 手柄");
            else if (profile == -2) SetDot(lblStTrigger, true, "扳机已连接，切回游戏后恢复阻力");
            else {
                string l2 = status.ReadInt32(8) == 0 ? "待命" : "钩绳已激活";
                string r2 = profile > 0 ? "忍具阻力已激活" : "等待装备忍具";
                SetDot(lblStTrigger, true, $"扳机已连接  ·  L2 {l2}  ·  R2 {r2}");
            }
        } catch (FileNotFoundException) {
            SetDot(lblStTrigger, null, "等待扳机后台启动，进入游戏后仍未连接可点「连接扳机」");
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) {
            SetDot(lblStTrigger, false, "暂时无法读取扳机状态");
        }
    }

    void ConnectTriggers()
    {
        try {
            using var game = Process.GetProcessesByName("sekiro").FirstOrDefault();
            if (game == null) { Msg("请先启动只狼。", MUTE); return; }
            var dir = Path.GetDirectoryName(game.MainModule?.FileName);
            if (dir == null || !MatchesPackage(dir)) {
                Msg("请退出游戏后用本面板修复安装。", BAD);
                return;
            }
            using var helper = Process.Start(new ProcessStartInfo {
                FileName = Path.Combine(dir, "SekiroDualSense.exe"),
                Arguments = "--game-pid " + game.Id,
                WorkingDirectory = dir,
                UseShellExecute = true
            });
            Msg("已请求连接，请查看上方扳机状态。", MUTE);
        } catch (Exception ex) { Msg("扳机连接失败，" + ex.Message, BAD); }
    }

    void SetDot(Label lbl, bool? ok, string text)
    {
        Color c = ok == true ? OK : ok == false ? BAD : MUTE;
        lbl.ForeColor = c;
        lbl.Text = (ok == true ? "● " : ok == false ? "● " : "○ ") + text;
    }

    void Msg(string text, Color color) { lblMsg.ForeColor = color; lblMsg.Text = text; }

    // ============================ 安装/卸载 ============================
    bool IsInstalled(string dir)
    {
        return Directory.Exists(dir) && File.Exists(Path.Combine(dir, "SekiroDualSense.install"));
    }

    void ChangeInstall(bool install)
    {
        try {
            if (Process.GetProcessesByName("sekiro").Length > 0) { Msg("请先关闭只狼。", BAD); return; }
            var mod = new ModInstall(txtGamePath.Text.Trim(), Path.GetDirectoryName(ProxySrc)!);
            if (install) mod.Install(); else mod.Uninstall();
            Msg(install ? "安装完成。下次从 Steam 进入游戏自动生效。" : "已还原原版音频引擎。", OK);
        } catch (Exception ex) { Msg(ex.Message, BAD); }
        RefreshStatus();
    }

    void DoInstall() => ChangeInstall(true);
    void DoUninstall() => ChangeInstall(false);
    // ============================ 设备检测 ============================
    static bool DetectDualSense()
    {
        using var en = new MMDeviceEnumerator();
        foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (d) {
                if ((d.FriendlyName ?? "").IndexOf("DualSense", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
        }
        return false;
    }

    // ============================ PS5 按键图标模组（可选，第三方） ============================
    bool IsIconModInstalled(string dir)
    {
        return new IconInstall(dir, IconModSrcDir).HasReceipt;
    }

    void DoInstallIconMod()
    {
        string dir = txtGamePath.Text.Trim();
        try {
            if (Process.GetProcessesByName("sekiro").Length > 0) { Msg("请先关闭只狼再安装图标模组。", BAD); return; }
            new IconInstall(dir, IconModSrcDir).Install();
            Msg("✓ PS5 图标模组已安装（Mod Engine + PS5 Glyphs），下次启动只狼生效。", OK);
        }
        catch (UnauthorizedAccessException) { Msg("权限不足：请以管理员身份运行后重试。", BAD); }
        catch (Exception ex) { Msg("安装图标模组失败：" + ex.Message, BAD); }
        RefreshStatus();
    }

    void DoUninstallIconMod()
    {
        string dir = txtGamePath.Text.Trim();
        try {
            if (Process.GetProcessesByName("sekiro").Length > 0) { Msg("请先关闭只狼再卸载图标模组。", BAD); return; }
            new IconInstall(dir, IconModSrcDir).Uninstall();
            Msg("✓ 图标卸载完成，已保留共享文件及手动修改的文件。", OK);
        }
        catch (UnauthorizedAccessException) { Msg("权限不足：请以管理员身份运行后重试。", BAD); }
        catch (Exception ex) { Msg("卸载图标模组失败：" + ex.Message, BAD); }
        RefreshStatus();
    }

    // ============================ 游戏路径 ============================
    void BrowseGame()
    {
        using var fbd = new FolderBrowserDialog { Description = "选择只狼安装目录（包含 sekiro.exe）" };
        if (Directory.Exists(txtGamePath.Text)) fbd.SelectedPath = txtGamePath.Text;
        if (fbd.ShowDialog() == DialogResult.OK) {
            string dir = fbd.SelectedPath;
            if (!File.Exists(Path.Combine(dir, "sekiro.exe")))
                Msg("提醒：该目录下没找到 sekiro.exe，请确认选对了。", BAD);
            txtGamePath.Text = dir; SaveGamePath(dir); RefreshStatus();
        }
    }

    static string? AutoDetectGame()
    {
        var cands = new System.Collections.Generic.List<string>();
        try {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (k?.GetValue("SteamPath") is string steam) {
                cands.Add(Path.Combine(steam, "steamapps", "common", "Sekiro"));
                string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdf))
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s*\"(.+?)\""))
                        cands.Add(Path.Combine(m.Groups[1].Value.Replace(@"\\", @"\"), "steamapps", "common", "Sekiro"));
            }
        } catch { }
        cands.Add(@"C:\Program Files (x86)\Steam\steamapps\common\Sekiro");
        foreach (var drive in DriveInfo.GetDrives())
            try { if (drive.IsReady) cands.Add(Path.Combine(drive.Name, "SteamLibrary", "steamapps", "common", "Sekiro")); } catch { }
        foreach (var c in cands)
            try { if (File.Exists(Path.Combine(c, "sekiro.exe"))) return c; } catch { }
        return null;
    }

    string? LoadGamePath()
    {
        try { if (File.Exists(SettingsFile)) { var s = File.ReadAllText(SettingsFile).Trim(); if (Directory.Exists(s)) return s; } } catch { }
        return null;
    }
    void SaveGamePath(string dir)
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!); File.WriteAllText(SettingsFile, dir); } catch { }
    }
}
