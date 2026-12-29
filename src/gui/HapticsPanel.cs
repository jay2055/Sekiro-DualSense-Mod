using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace DualSenseSfxHaptics;

public partial class MainForm
{
    const string ItemKey = @"Software\SekiroDualSense\Items";
    static readonly string[] LegacyNames = { "Gourd", "Buff", "Revive", "Lightning", "Sen" };
    static readonly string[] RowNames = { "喝葫芦", "增益道具", "回生", "空中接雷", "吸钱", "脚步与跳跃" };
    static readonly string[] PresetNames = { "自定义", "轻柔", "标准", "沉浸" };
    static readonly Color Selected = Color.FromArgb(52, 108, 170);
    static readonly Color Unselected = Color.FromArgb(56, 60, 70);
    readonly TrackBar[] sliders = new TrackBar[6];
    readonly Label[] amounts = new Label[6];
    readonly Button[] presets = new Button[4];
    readonly CheckBox priority = new();
    Panel installPage = null!, settingsPage = null!;
    Button installTab = null!, settingsTab = null!;
    bool updating, previewing;
    int selectedPreset;
    long custom;

    [DllImport("SekiroPreview.dll", CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    static extern int PlayPreview(int cue, int percent);

    void ShowHaptics(bool show)
    {
        installPage.Visible = !show;
        settingsPage.Visible = show;
        installTab.BackColor = show ? Unselected : Selected;
        settingsTab.BackColor = show ? Selected : Unselected;
        Msg(show ? "调整后自动保存，下一个动作生效。拉到 0 可单独关闭。" : "", MUTE);
    }

    void BuildHapticsPage()
    {
        settingsPage = new Panel { Location = new Point(20, 82), Size = new Size(720, 422), BackColor = PANEL };
        Controls.Add(settingsPage);
        for (int i = 0; i < presets.Length; i++) {
            int index = i;
            var button = MakeButton(PresetNames[i], 16 + i * 102, 12, 94, 34);
            button.Click += (_, _) => ApplyPreset(index);
            settingsPage.Controls.Add(button);
            presets[i] = button;
        }
        settingsPage.Controls.Add(new Label {
            Text = "试听", ForeColor = Color.FromArgb(150, 200, 255),
            Location = new Point(526, 19), AutoSize = true
        });
        for (int i = 0; i < sliders.Length; i++) {
            int row = i, y = 61 + i * 51;
            var title = new Label { Text = RowNames[i], Location = new Point(16, y + 6), AutoSize = true };
            var slider = new TrackBar {
                Minimum = 0, Maximum = 100, TickStyle = TickStyle.None, AutoSize = false,
                Location = new Point(126, y + 4), Size = new Size(310, 34), AccessibleName = RowNames[i]
            };
            var amount = new Label { Location = new Point(444, y + 6), AutoSize = true };
            sliders[i] = slider;
            amounts[i] = amount;
            slider.ValueChanged += (_, _) => {
                UpdateAmount(row);
                if (!updating) {
                    SelectPreset(0);
                    SaveProfile();
                }
            };
            settingsPage.Controls.AddRange(new Control[] { title, slider, amount });
        }
        AddPreview(0, 0, "葫芦");
        AddPreview(1, 1, "糖 / 降灵", 0);
        AddPreview(1, 2, "飞雪", 1);
        AddPreview(2, 3, "心跳");
        AddPreview(3, 4, "接雷");
        AddPreview(4, 6, "单笔", 0);
        AddPreview(4, 7, "连续", 1);
        AddPreview(5, 8, "脚步", 0);
        AddPreview(5, 9, "踩头", 1);

        priority.Text = "战斗优先    弹刀、格挡等动作发生时，暂时减弱脚步和吸钱震动";
        priority.AutoSize = true;
        priority.Location = new Point(18, 383);
        priority.CheckedChanged += (_, _) => { if (!updating) SaveProfile(); };
        settingsPage.Controls.Add(priority);
        LoadProfile();
    }

    void AddPreview(int row, int cue, string name, int column = -1)
    {
        int x = column == 1 ? 620 : 524;
        var button = MakeButton(name, x, 61 + row * 51, column < 0 ? 180 : 84, 34);
        button.AccessibleName = "试听" + name;
        button.Click += async (_, _) => await PreviewAsync(row, cue, name);
        settingsPage.Controls.Add(button);
    }

    // Six percentages in slider order, then priority and the selected preset.
    // A single aligned write also publishes this complete snapshot to the game.
    static long Pack(int[] levels, bool combatPriority, int preset)
    {
        long packed = ((long)preset << 56) | (combatPriority ? 1L << 48 : 0);
        for (int i = 0; i < levels.Length; i++) packed |= (long)Math.Clamp(levels[i], 0, 100) << (8 * i);
        return packed;
    }

    void LoadProfile()
    {
        using var key = Registry.CurrentUser.OpenSubKey(ItemKey);
        int feet = 30;
        try {
            var cfg = JsonNode.Parse(File.ReadAllText(HapticsConfigFile));
            feet = (int)Math.Round(((double?)cfg?["footstepGain"] ?? 0.3) * 100, MidpointRounding.AwayFromZero);
        } catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidOperationException) { }
        var legacy = LegacyNames.Select(k => key?.GetValue(k) is int value ? value : 100).Append(feet).ToArray();
        long initial = Pack(legacy, true, 0);
        long active = key?.GetValue("ProfileV1") is long current ? current : initial;
        custom = key?.GetValue("CustomV1") is long saved ? saved : initial;
        if ((active >> 56) == 0) custom = active;
        DisplayProfile(active);
    }

    void UpdateAmount(int row)
    {
        int value = sliders[row].Value;
        amounts[row].Text = value == 0 ? "关闭" : value + "%";
    }

    void SelectPreset(int index)
    {
        selectedPreset = index;
        for (int i = 0; i < presets.Length; i++)
            presets[i].BackColor = i == index ? Selected : Unselected;
    }

    void DisplayProfile(long packed)
    {
        updating = true;
        for (int i = 0; i < sliders.Length; i++) {
            sliders[i].Value = Math.Min(100, (int)((packed >> (8 * i)) & 255));
            UpdateAmount(i);
        }
        priority.Checked = (packed & (1L << 48)) != 0;
        SelectPreset(Math.Clamp((int)(packed >> 56), 0, presets.Length - 1));
        updating = false;
    }

    void ApplyPreset(int index)
    {
        long profile = index switch {
            1 => Pack(new[] { 55, 65, 60, 55, 45, 18 }, priority.Checked, index),
            2 => Pack(new[] { 80, 90, 85, 80, 75, 30 }, priority.Checked, index),
            3 => Pack(new[] { 95, 100, 100, 100, 100, 48 }, priority.Checked, index),
            _ => custom
        };
        DisplayProfile(profile);
        SaveProfile();
    }

    void SaveProfile()
    {
        long packed = Pack(sliders.Select(s => s.Value).ToArray(), priority.Checked, selectedPreset);
        if (selectedPreset == 0) custom = packed;
        try {
            using var key = Registry.CurrentUser.CreateSubKey(ItemKey);
            key.SetValue("CustomV1", custom, RegistryValueKind.QWord);
            key.SetValue("ProfileV1", packed, RegistryValueKind.QWord);
        } catch (Exception ex) {
            Msg("保存失败，" + ex.Message, BAD);
            return;
        }
        try {
            using var live = OpenGamePanel();
            if (live == null) { Msg("已保存，进入游戏后自动应用。", OK); return; }
            live.Write(0, packed);
            Msg("已同步到游戏，下一个动作生效。", OK);
        } catch (Exception ex) {
            Msg("设置已保存，游戏同步失败，" + ex.Message, BAD);
        }
    }

    static MemoryMappedViewAccessor? OpenGamePanel()
    {
        foreach (var game in Process.GetProcessesByName("sekiro")) {
            using (game) {
                try {
                    using var map = MemoryMappedFile.OpenExisting(
                        @"Local\SekiroDualSense-Panel-v1-" + game.Id, MemoryMappedFileRights.ReadWrite);
                    return map.CreateViewAccessor(0, 16);
                } catch (FileNotFoundException) { }
            }
        }
        return null;
    }

    async Task PreviewAsync(int row, int cue, string name)
    {
        if (previewing) return;
        int percent = sliders[row].Value;
        if (percent == 0) { Msg("该项已关闭，调高力度即可试听。", MUTE); return; }
        previewing = true;
        try {
            Msg($"正在试听{name}  ·  {percent}%", FG);
            using var live = OpenGamePanel();
            if (live != null) {
                if (live.ReadInt32(12) != 1) { Msg("手柄输出还未就绪，请检查 USB 连接。", BAD); return; }
                live.Write(8, cue + 1);
                for (int i = 0; i < 20 && live.ReadInt32(8) != 0; i++) await Task.Delay(25);
                if (live.ReadInt32(8) != 0 || live.ReadInt32(12) != 1) {
                    live.Write(8, 0);
                    Msg("游戏暂时无法输出震动，请检查手柄连接。", BAD);
                    return;
                }
            } else if (await Task.Run(() => PlayPreview(cue, percent)) != 0) {
                Msg("试听失败，请用 USB 连接 DualSense，并检查音频设备是否被占用。", BAD);
                return;
            }
            Msg($"已试听{name}  ·  {percent}%", OK);
        } catch (Exception ex) {
            Msg("试听失败，" + ex.Message, BAD);
        } finally { previewing = false; }
    }
}
