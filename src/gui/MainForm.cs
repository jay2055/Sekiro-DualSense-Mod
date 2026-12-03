using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;
using NAudio.CoreAudioApi;

namespace DualSenseSfxHaptics;

public class MainForm : Form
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
    Label lblStProxy = null!, lblStGame = null!, lblStPad = null!, lblStIconMod = null!;
    Button btnInstall = null!, btnUninstall = null!;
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
        Text = "DualSense 音效触觉  首发测试版";
        BackColor = BG;
        ForeColor = FG;
        Font = new Font("Microsoft YaHei UI", 9.5f);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(760, 552);

        BuildUi();

        txtGamePath.Text = LoadGamePath() ?? AutoDetectGame() ?? "";
        EnsureDefaultHapticsConfig();

        statusTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        statusTimer.Tick += (s, e) => RefreshStatus();
        statusTimer.Start();
        RefreshStatus();
    }

    // ============================ UI ============================
    void BuildUi()
    {
        int x = 20, w = ClientSize.Width - 40, y = 16;

        var title = new Label {
            Text = "DualSense 音效触觉",
            Font = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold),
            ForeColor = FG, AutoSize = false, Location = new Point(x, y), Size = new Size(w, 32),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        Controls.Add(title);
        var sub = new Label {
            Text = "USB DualSense · 自适应扳机、战斗触觉与脚步",
            ForeColor = MUTE, Location = new Point(x, y + 34), Size = new Size(w, 20),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        Controls.Add(sub);
        y += 66;

        // ---- 游戏路径 ----
        var gp = MakePanel("游戏目录（只狼 Sekiro）", x, y, w, 92);
        gp.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(gp);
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
        var sp = MakePanel("状态", x, y, w, 118);
        sp.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(sp);
        lblStProxy = MakeStatusLine(sp, 30);
        lblStGame = MakeStatusLine(sp, 52);
        lblStPad = MakeStatusLine(sp, 74);
        lblStIconMod = MakeStatusLine(sp, 96);
        y += 130;

        // ---- 安装按钮 ----
        btnInstall = MakeButton("安装到游戏", x, y, 222, 40, accent: true);
        btnInstall.Click += (s, e) => DoInstall();
        btnInstall.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        Controls.Add(btnInstall);
        btnUninstall = MakeButton("卸载 / 还原", x + 238, y, 222, 40);
        btnUninstall.Click += (s, e) => DoUninstall();
        btnUninstall.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        Controls.Add(btnUninstall);
        y += 54;

        // ---- PS5 按键图标（可选，第三方 Mod Engine + PS5 Glyphs） ----
        var mp = MakePanel("PS5 按键图标（可选，第三方：Mod Engine + PS5 Glyphs，见 iconmod\\CREDITS.txt）", x, y, w, 78);
        mp.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(mp);
        btnInstallIconMod = MakeButton("安装图标模组", 14, 30, 176, 34, accent: true);
        btnInstallIconMod.Click += (s, e) => DoInstallIconMod();
        mp.Controls.Add(btnInstallIconMod);
        btnUninstallIconMod = MakeButton("卸载图标模组", 200, 30, 176, 34);
        btnUninstallIconMod.Click += (s, e) => DoUninstallIconMod();
        mp.Controls.Add(btnUninstallIconMod);
        y += 90;

        var footsteps = MakePanel("脚步与跳跃力度（下次启动游戏生效）", x, y, w, 66);
        Controls.Add(footsteps);
        var strength = new TrackBar { Minimum = 0, Maximum = 100, TickFrequency = 10,
            Location = new Point(12, 25), Size = new Size(350, 35) };
        var amount = new Label { Location = new Point(375, 30), AutoSize = true, ForeColor = FG };
        footsteps.Controls.Add(strength);
        footsteps.Controls.Add(amount);
        try {
            var cfg = File.Exists(HapticsConfigFile) ? JsonNode.Parse(File.ReadAllText(HapticsConfigFile)) : null;
            strength.Value = (int)Math.Round(Math.Clamp((double?)cfg?["footstepGain"] ?? 0.3, 0, 1) * 100);
        } catch { strength.Value = 30; }
        amount.Text = strength.Value == 0 ? "关闭" : strength.Value + "%";
        strength.ValueChanged += (s, e) => {
            try {
                var cfg = JsonNode.Parse(File.ReadAllText(HapticsConfigFile)) as JsonObject
                    ?? throw new IOException("触觉配置格式错误");
                var effects = cfg["effects"];
                cfg.Remove("effects");
                cfg["footstepGain"] = strength.Value / 100.0;
                if (effects != null) cfg["effects"] = effects;
                string temp = HapticsConfigFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try {
                    File.WriteAllText(temp, cfg.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                    File.Move(temp, HapticsConfigFile, true);
                } finally { if (File.Exists(temp)) File.Delete(temp); }
                amount.Text = strength.Value == 0 ? "关闭" : strength.Value + "%";
            } catch (Exception ex) { Msg("脚步设置未保存：" + ex.Message, BAD); }
        };
        y += 72;
        // ---- 消息 ----
        lblMsg = new Label {
            Location = new Point(x, y), Size = new Size(w, 40), ForeColor = MUTE,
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
        bool gameRunning = Process.GetProcessesByName("sekiro").Length > 0;
        bool iconModInstalled = IsIconModInstalled(dir);
        bool iconModBundled = Directory.Exists(IconModSrcDir);

        bool pad = false;
        try { pad = DetectDualSense(); } catch { }

        SetDot(lblStProxy, installed, installed ? "代理已安装到游戏 ✓" :
            (Directory.Exists(dir) ? "代理未安装（点\"安装到游戏\"）" : "先选择游戏目录"));
        SetDot(lblStGame, gameRunning ? (bool?)true : null,
            gameRunning ? "只狼正在运行" : "只狼未运行");
        SetDot(lblStPad, pad, pad ? "DualSense 已连接（音频设备）" : "未检测到 DualSense（请 USB 连接）");
        SetDot(lblStIconMod, iconModInstalled ? (bool?)true : null,
            iconModInstalled ? "PS5 按键图标已安装" : "PS5 按键图标未安装（可选）");

        // 按钮可用性
        btnInstall.Enabled = proxyBundled && Directory.Exists(dir) && !gameRunning;
        btnInstall.Text = installed ? "修复 / 更新" : "安装到游戏";
        btnUninstall.Enabled = installed && !gameRunning;
        btnInstallIconMod.Enabled = iconModBundled && Directory.Exists(dir) && !gameRunning;
        btnUninstallIconMod.Enabled = iconModInstalled && !gameRunning;

        if (!proxyBundled) Msg("⚠ 找不到打包的代理 DLL（proxy\\fmodex64.dll）。请先编译 fmod_probe。", BAD);
        else if (gameRunning && !installed) Msg("只狼运行中，安装/卸载需先关闭游戏。", MUTE);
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
            if ((d.FriendlyName ?? "").IndexOf("DualSense", StringComparison.OrdinalIgnoreCase) >= 0) return true;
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
