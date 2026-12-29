using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

// Read-only layout reference: dec32/sekiro-battle-instinct, src/game.rs and src/core.rs.
sealed class Equipment : IDisposable
{
    [DllImport("kernel32", SetLastError=true)] static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32")] static extern bool ReadProcessMemory(SafeProcessHandle process, IntPtr address, byte[] buffer, IntPtr size, out IntPtr read);
    public readonly int Pid;
    readonly SafeProcessHandle handle;
    readonly long root;
    readonly long worldRoot;
    readonly byte[] bytes = new byte[8];
    byte[] inventoryRows = new byte[0];

    public Equipment(Process game)
    {
        Pid = game.Id;
        root = game.MainModule.BaseAddress.ToInt64() + 0x3D5AAC0;
        worldRoot = game.MainModule.BaseAddress.ToInt64() + 0x3D7A1E0;
        handle = OpenProcess(0x10, false, Pid);
        if (handle.IsInvalid) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }
    long Read(long addr, int size)
    {
        IntPtr count;
        if (addr < 65536 || handle.IsInvalid || !ReadProcessMemory(handle, new IntPtr(addr), bytes, new IntPtr(size), out count) || count.ToInt32() != size) return -1;
        if (size == 1) return bytes[0];
        return size == 4 ? BitConverter.ToUInt32(bytes, 0) : BitConverter.ToInt64(bytes, 0);
    }
    public long Current(out long player)
    {
        long data = Read(root, 8);
        player = Read(data + 8, 8);
        long slot = Read(player + 0x31c, 1);
        if (slot < 0 || slot > 2) return -1;
        long index = Read(player + 0x29c + slot * 8, 4);
        if (index < 0 || index >= 65535) return -1;
        // EquipInventoryData 1.06 indexes key items first, then normal items.
        long inventory = player + 0x3f0;
        long keyCapacity = Read(inventory + 0x14, 4);
        if (keyCapacity < 0 || keyCapacity > 65535) return -1;
        bool key = index < keyCapacity;
        long position = key ? index : index - keyCapacity;
        if (!key && position >= Read(inventory + 4, 4)) return -1;
        long entries = Read(inventory + (key ? 0x18 : 8), 8);
        if (entries < 65536) return -1;
        long row = entries + 16 * position;
        long handleId = Read(row, 4);
        if (handleId < 0 || handleId != Read(player + 0x334 + slot * 8, 4)) return -1;
        return Read(row + 4, 4);
    }
    public void Dispose() { handle.Dispose(); }
    public long Wolf() { return Read(Read(worldRoot, 8) + 0x88, 8); }

    public long UsingItem(long wolf) { return Read(wolf + 0x11c4, 4); }
    public long Sen(long player) { return Read(player + 0x7c, 4); }

    // Active normal inventory accessor (Sekiro 1.06). Slots may be empty,
    // including the slot just vacated by spending the last consumable.
    public int ResourceCount(long player, int goods)
    {
        long inventory = player + 0x3f0;
        long capacity = Read(inventory + 4, 4);
        long rows = Read(inventory + 0x40, 8);
        if (capacity <= 0 || capacity > 8192 || rows < 65536) return -1;
        int size = (int)capacity * 16;
        if (inventoryRows.Length != size) inventoryRows = new byte[size];
        IntPtr count;
        if (!ReadProcessMemory(handle, new IntPtr(rows), inventoryRows, new IntPtr(size), out count) ||
            count.ToInt64() != size) return -1;
        int total = 0;
        for (int offset = 0; offset < size; offset += 16)
        {
            int id = BitConverter.ToInt32(inventoryRows, offset + 4);
            if (id != (0x40000000 | goods) && !(goods == 1000 && id == (0x40000000 | 1001))) continue;
            uint entry = BitConverter.ToUInt32(inventoryRows, offset);
            if (entry == 0 || entry == uint.MaxValue) continue;
            int qty = BitConverter.ToInt32(inventoryRows, offset + 8);
            if (qty < 0 || qty > 9999) return -1;
            total += qty;
        }
        return total;
    }

    long Modules()
    {
        long world = Read(worldRoot, 8);
        long wolf = Read(world + 0x88, 8);
        return Read(wolf + 0x1ff8, 8);
    }

    readonly byte[] clips = new byte[0xcc];
    public long Animation(out long recentUse)
    {
        recentUse = -1;
        long timeAct = Read(Modules() + 0x10, 8);
        IntPtr count;
        if (timeAct < 65536 || !ReadProcessMemory(handle, new IntPtr(timeAct + 0x20), clips,
            new IntPtr(clips.Length), out count) || count.ToInt32() != clips.Length) return -1;
        int next = BitConverter.ToInt32(clips, 0xc8);
        if (next < 0 || next >= 10) return -1;
        for (int back = 1; back <= 4; ++back) {
            int pos = ((next + 10 - back) % 10) * 0x14;
            int id = BitConverter.ToInt32(clips, pos);
            float elapsed = BitConverter.ToSingle(clips, pos + 8);
            if (PlayerFeedback.IsUseClip(id) &&
                elapsed >= 0 && elapsed <= 0.10f) { recentUse = id; break; }
        }
        return BitConverter.ToInt32(clips, ((next + 9) % 10) * 0x14);
    }
}

enum HookEffect { Off, Launch, Catch, Ready }

// Ordinals are shared with action_feedback.h through the named events.
enum ActionCue { Gourd, Buff, Confetti, Revive, Lightning, LightningEnd, Coin, Coins, Count, None }

sealed class PlayerFeedback : IDisposable
{
    readonly EventWaitHandle[] signals = new EventWaitHandle[(int)ActionCue.Count];
    long owner = -1;
    const int ReadGraceMs = 125;
    long lastRevive = -3000, lastReviveOwner = -1, lastCharge = -1;
    long balance = -1, heldSince = -1, lootUntil = -1, lastCoin = -1000;
    long lootMissingSince = -1;
    bool reviving;
    int pendingItem = -1, pendingResource = -1, lastCount = -1;
    long pendingUntil, lastCountTime;

    public PlayerFeedback(int pid)
    {
        for (int i = 0; i < signals.Length; ++i)
            EventWaitHandle.TryOpenExisting(@"Local\SekiroDualSense-Item-" + pid + "-" + i, out signals[i]);
    }
    public void SetOwner(long wolf)
    {
        if (wolf == owner) return;
        if (lastCharge >= 0) Send(ActionCue.LightningEnd);
        owner = wolf;
        reviving = false;
        lastCharge = -1;
        ResetLoot();
        ClearConsumable();
    }
    void Send(ActionCue cue)
    {
        if (cue != ActionCue.None && signals[(int)cue] != null) signals[(int)cue].Set();
    }
    internal static ActionCue AnimationCue(long clip)
    {
        switch (clip) {
            case 110030: case 110031: case 111030: case 111031: case 112050: case 112051:
            case 210610003: case 213610033: case 213610043: case 214610053: case 216610063:
            case 217610073: case 217610083: case 219610093: case 220610103: case 221610113:
            case 221610123: case 222610133: case 223610143: case 223610353: case 223610373:
            case 224610153: case 225610163: case 227610173: case 228610183: case 229610193:
            case 230610203: case 236610313: case 236610343: case 237610323: case 239610213:
            case 242610393: case 245610333: case 246610403: case 250610363: return ActionCue.Revive;
            case 102900: case 102910: case 102930: case 102940: return ActionCue.Lightning;
            case 102920: case 102950: return ActionCue.LightningEnd;
        }
        // The weapon bank may be present in the reported animation ID.
        if (clip / 1000000 == 50) clip %= 1000000;
        switch (clip) {
            case 122900: case 122901: case 122910: case 122911:
            case 132900: case 132901: case 132910: case 132911: return ActionCue.Lightning;
            case 308900: case 308901: case 308910: case 308911: return ActionCue.LightningEnd;
        }
        return ActionCue.None;
    }
    internal ActionCue Motion(long clip, long now)
    {
        ActionCue cue = AnimationCue(clip);
        bool revivalEdge = cue == ActionCue.Revive && !reviving;
        if (clip >= 0) reviving = cue == ActionCue.Revive;
        // Switching away and back can expose the same revival animation twice.
        if (revivalEdge && (owner != lastReviveOwner || now - lastRevive > 1800)) {
            lastRevive = now;
            lastReviveOwner = owner;
            if (lastCharge >= 0) { Send(ActionCue.LightningEnd); lastCharge = -1; }
            return cue;
        }
        if (cue == ActionCue.Lightning) {
            bool start = lastCharge < 0;
            lastCharge = now;
            return start ? cue : ActionCue.None;
        }
        if (lastCharge >= 0 && (cue == ActionCue.LightningEnd || now - lastCharge >= 100)) {
            lastCharge = -1;
            return ActionCue.LightningEnd;
        }
        return ActionCue.None;
    }
    void ResetLoot()
    {
        balance = heldSince = lootUntil = lootMissingSince = -1;
        lastCoin = -1000;
    }
    internal ActionCue Loot(long current, bool held, long clip, long now)
    {
        if (clip >= 250200 && clip <= 250211) {
            ResetLoot();
            return ActionCue.None;
        }
        if (lootMissingSince >= 0 && now - lootMissingSince > ReadGraceMs) ResetLoot();
        if (current < 0 || current > int.MaxValue || clip < 0) {
            if (lootMissingSince < 0) lootMissingSince = now;
            if (!held) heldSince = -1;
            return ActionCue.None;
        }
        lootMissingSince = -1;
        if (held) {
            if (heldSince < 0) heldSince = now;
            if (now - heldSince >= 200) lootUntil = now + 180;
        } else heldSince = -1;
        bool gained = balance >= 0 && current > balance && now <= lootUntil;
        balance = current;
        if (!gained) return ActionCue.None;
        bool cluster = now - lastCoin <= 320;
        lastCoin = now;
        return cluster ? ActionCue.Coins : ActionCue.Coin;
    }
    public void SampleWorld(long clip, long sen, bool held, long now)
    {
        Send(Motion(clip, now));
        Send(Loot(sen, held, clip, now));
    }
    static bool IsGourdUse(long clip)
    {
        // Standing, crouching, swimming and diving, including repeat drinks.
        return clip == 250000 || clip == 250001 || clip == 250010 || clip == 250011 ||
            clip == 250030 || clip == 250031 || clip == 250040 || clip == 250041;
    }
    internal static bool IsUseClip(long clip)
    {
        return IsGourdUse(clip) || (clip >= 250800 && clip <= 251300 && clip % 100 == 0);
    }
    static bool IsGourd(int goods)
    {
        return goods == 3000 || goods == 3300 || goods == 3310 || goods == 3320;
    }
    internal static int BuffResource(long raw, long animation)
    {
        if (animation < 250000 || animation >= 260000 || raw < 0x40000000 || raw > 0x4000ffff) return -1;
        int id = (int)(raw - 0x40000000);
        if (IsGourd(id)) return IsGourdUse(animation) ? id : -1;
        if (id == 3450) return animation == 251300 ? id : -1;
        if (id % 10 != 0 || id < 3350 || id > 3440) return -1;
        // Spiritfalls use the corresponding sugar animation and spend emblems.
        int first = id < 3400 ? 3350 : 3400;
        if (animation != 250800 + (id - first) * 10) return -1;
        return id < 3400 ? 1000 : id;
    }
    void ClearConsumable()
    {
        pendingItem = pendingResource = lastCount = -1;
    }
    internal int TrackConsumable(long item, long clip, long recentUse, long now)
    {
        bool emptyGourd = IsGourd(pendingResource) && item == pendingItem + 1;
        if (now > pendingUntil || (item != pendingItem && !emptyGourd && item > 0 && item < 0x7fffffff))
            ClearConsumable();

        // A failed item action takes precedence over a stale entry in the clip ring.
        bool itemAction = clip >= 250000 && clip < 260000;
        int resource = BuffResource(item, itemAction ? clip : recentUse);
        long action = clip % 1000000;
        if (itemAction && !IsUseClip(clip)) {
            ClearConsumable();
        } else if ((resource == 1000 || pendingResource == 1000) && action >= 300000 && action < 500000) {
            // A cancelled Spiritfall must not count a subsequent tool's emblem cost.
            ClearConsumable();
        } else if (resource >= 0) {
            if (item != pendingItem) lastCount = -1;
            pendingItem = (int)item;
            pendingResource = resource;
            pendingUntil = now + 1700;
        }
        return pendingResource;
    }
    internal ActionCue Spent(int count, long now)
    {
        if (pendingResource < 0 || count < 0) return ActionCue.None;
        bool used = count < lastCount && now - lastCountTime <= ReadGraceMs;
        lastCount = count;
        lastCountTime = now;
        if (!used) return ActionCue.None;
        if (IsGourd(pendingResource)) return ActionCue.Gourd;
        return pendingResource == 3450 ? ActionCue.Confetti : ActionCue.Buff;
    }
    public void SampleBuff(Equipment equipment, long player, long wolf, long animation, long recentUse, long now)
    {
        if (wolf <= 0 || player <= 0) return;
        int resource = TrackConsumable(equipment.UsingItem(wolf), animation, recentUse, now);
        if (resource < 0) return;
        int count = equipment.ResourceCount(player, resource);
        ActionCue cue = Spent(count, now);
        if (cue != ActionCue.None) {
            Send(cue);
            SekiroDualSense.Log("Item haptic requested: goods=" + (pendingItem & 0xffff) + ", remaining=" + count);
        }
    }
    public void Dispose()
    {
        foreach (var signal in signals) if (signal != null) signal.Dispose();
    }
}

static class Prosthetics
{
    // Each family includes the base tool followed by its upgrade rows.
    static readonly int[] lastUpgrade = {5, 3, 3, 3, 2, 3, 3, 2, 4, 2};
    // Shuriken, firecracker, flame vent, axe, mist raven, sabimaru, umbrella,
    // divine abduction, spear, finger whistle. Index zero releases the trigger.
    internal static readonly int[] Start = {0, 2, 5, 2, 4, 6, 3, 1, 4, 5, 7};
    internal static readonly int[] Strength = {0, 2, 4, 5, 6, 2, 3, 7, 4, 6, 2};
    internal static int Profile(long id)
    {
        if (id < 70000 || id > 79200 || id % 100 != 0) return 0;
        int family = (int)(id - 70000) / 1000;
        return (id % 1000) / 100 <= lastUpgrade[family] ? family + 1 : 0;
    }
}

sealed class MovementFeedback : IDisposable
{
    readonly EventWaitHandle[] signals = new EventWaitHandle[4];
    long previous = -1;
    long lastWall = -1000;

    internal MovementFeedback(int pid)
    {
        for (int i = 0; i < signals.Length; i++)
            EventWaitHandle.TryOpenExisting(@"Local\SekiroDualSense-Movement-" + pid + "-" + i, out signals[i]);
    }

    internal static int Classify(long animation)
    {
        if ((animation >= 201000 && animation <= 201009) ||
            (animation >= 201100 && animation <= 201109)) return 0;
        if (animation == 213115) return 1;
        if (animation == 201300) return 3;
        if ((animation >= 201040 && animation <= 201059) ||
            (animation >= 201140 && animation <= 201159)) return 2;
        return -1;
    }

    internal void Update(long animation, long now)
    {
        int current = Classify(animation);
        if (current >= 0 && current != Classify(previous) && signals[current] != null &&
            (current != 3 || now - lastWall >= 225))
        {
            signals[current].Set();
            if (current == 3) lastWall = now;
        }
        previous = animation;
    }

    public void Dispose()
    {
        foreach (var signal in signals)
            if (signal != null) signal.Dispose();
    }
}

sealed class GrapplePulse
{
    long until, readyUntil;
    bool launching;
    public HookEffect Update(long animation, long now, bool ready)
    {
        if (animation == 202000 || animation == 202100)
        {
            readyUntil = 0;
            if (!launching) until = now + 220;
            launching = true;
            return now < until ? HookEffect.Launch : HookEffect.Off;
        }
        launching = false;
        if (animation == 202012 || animation == 202110 || animation == 202112)
            return HookEffect.Catch;
        // Bridge one missed green-marker scan, but never carry it across a focus change.
        if (ready) readyUntil = now + 100;
        return now < readyUntil ? HookEffect.Ready : HookEffect.Off;
    }
}

sealed class ToolResistance
{
    int profile;
    long lastValid;
    internal int Update(long item, long now)
    {
        if (item >= 0) {
            profile = Prosthetics.Profile(item);
            lastValid = now;
        } else if (now - lastValid > 100) profile = 0;
        return profile;
    }
}

// Trigger health is independent of the four-channel audio output.
sealed class TriggerStatus : IDisposable
{
    readonly MemoryMappedFile file;
    readonly MemoryMappedViewAccessor view;
    long next;
    public TriggerStatus(int pid)
    {
        try {
            file = MemoryMappedFile.CreateOrOpen(@"Local\SekiroDualSense-Triggers-" + pid, 12);
            view = file.CreateViewAccessor(0, 12);
        } catch (IOException e) { SekiroDualSense.Log("Trigger status: " + e.Message); }
        catch (UnauthorizedAccessException e) { SekiroDualSense.Log("Trigger status: " + e.Message); }
    }
    public void Publish(long now, bool connected, bool active, int profile, HookEffect pull)
    {
        if (view == null || now < next) return;
        next = now + 200;
        view.Write(4, !connected ? -1 : (!active ? -2 : profile));
        view.Write(8, (int)pull);
        view.Write(0, Environment.TickCount);
    }
    public void Dispose()
    {
        if (view != null) view.Dispose();
        if (file != null) file.Dispose();
    }
}

sealed class Trigger : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct HidInfo
    {
        public IntPtr path;
        public ushort vendor, product;
        public IntPtr serial;
        public ushort release;
        public IntPtr manufacturer, productName;
        public ushort usagePage, usage;
        public int number, ifaceClass, subclass, protocol, bus;
        public IntPtr next;
    }
    [DllImport("kernel32", CharSet=CharSet.Unicode)] static extern IntPtr LoadLibraryW(string path);
    [DllImport("SDL3")] static extern IntPtr SDL_hid_enumerate(ushort vendor, ushort product);
    [DllImport("SDL3")] static extern void SDL_hid_free_enumeration(IntPtr list);
    [DllImport("SDL3")] static extern IntPtr SDL_hid_open_path(IntPtr path);
    [DllImport("SDL3")] static extern int SDL_hid_write(IntPtr device, byte[] data, UIntPtr size);
    [DllImport("SDL3")] static extern int SDL_hid_read_timeout(IntPtr device, [Out] byte[] data, UIntPtr size, int milliseconds);
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    readonly byte[] input = new byte[64];
    long lastSquare = -1000;
    public bool PickupHeld(long now)
    {
        for (int i = 0; device != IntPtr.Zero && i < 64; ++i) {
            int n = SDL_hid_read_timeout(device, input, (UIntPtr)input.Length, 0);
            if (n <= 0) { if (n < 0) lastSquare = -1000; break; }
            if (n > 8 && input[0] == 1) lastSquare = (input[8] & 0x10) != 0 ? now : -1000;
        }
        return (device != IntPtr.Zero && now - lastSquare < 150) || GetAsyncKeyState(0x45) < 0;
    }
    [DllImport("SDL3")] static extern int SDL_hid_close(IntPtr device);
    IntPtr device;
    int applied = -1;
    HookEffect appliedPull;
    readonly Stopwatch clock = Stopwatch.StartNew();
    long nextConnect, nextRefresh;
    int failedOpens;
    public bool Connected { get { return device != IntPtr.Zero && applied >= 0; } }

    internal static int RetryDelay(int failures)
    {
        if (failures <= 0) return 125;
        if (failures == 1) return 250;
        return failures == 2 ? 500 : 1000;
    }

    public Trigger()
    {
        string steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        if (steam == null) steam = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        if (LoadLibraryW(Path.Combine(steam, "SDL3.dll")) == IntPtr.Zero)
            throw new IOException("无法加载 Steam 的 64 位 SDL3.dll。");
    }
    bool Connect()
    {
        IntPtr list = SDL_hid_enumerate(0x054c, 0x0ce6);
        try
        {
            for (IntPtr p = list; p != IntPtr.Zero;)
            {
                HidInfo info = (HidInfo)Marshal.PtrToStructure(p, typeof(HidInfo));
                if (info.bus == 1 && info.usagePage == 1 && info.usage == 5)
                {
                    device = SDL_hid_open_path(info.path);
                    if (device != IntPtr.Zero) return true;
                }
                p = info.next;
            }
            return false;
        }
        finally { SDL_hid_free_enumeration(list); }
    }
    internal static byte[] Report(int profile, HookEffect pull)
    {
        byte[] b = new byte[48];
        b[0] = 2; b[1] = 12; // Enable both adaptive trigger fields.
        b[11] = b[22] = 5;
        if (profile != 0) Feedback(b, 11, Prosthetics.Start[profile], Prosthetics.Strength[profile]);
        // A quick tap may already be fully depressed when the launch begins.
        if (pull == HookEffect.Launch)
        {
            Feedback(b, 22, 0, 8);
            b[22] = 0x26; // Zoned trigger vibration.
            b[31] = 32;
        }
        if (pull == HookEffect.Catch || pull == HookEffect.Ready) Feedback(b, 22, 0, 8);
        return b;
    }
    static void Feedback(byte[] b, int offset, int start, int strength)
    {
        b[offset] = 0x21;
        int mask = 0, forces = 0;
        for (int zone = start; zone < 10; zone++)
        {
            mask |= 1 << zone;
            forces |= (strength - 1) << (3 * zone);
        }
        b[offset + 1] = (byte)mask; b[offset + 2] = (byte)(mask >> 8);
        Array.Copy(BitConverter.GetBytes(forces), 0, b, offset + 3, 4);
    }
    public void Apply(int profile, HookEffect pull = HookEffect.Off)
    {
        long now = clock.ElapsedMilliseconds;
        if (device == IntPtr.Zero)
        {
            if (now < nextConnect) return;
            if (!Connect()) {
                if (failedOpens == 0) SekiroDualSense.Log("Waiting for USB DualSense");
                nextConnect = now + RetryDelay(++failedOpens);
                return;
            }
            failedOpens = 0;
            SekiroDualSense.Log("USB DualSense connected");
        }
        // Steam Input may refresh its own output reports while the pad is in use.
        int refresh = profile != 0 || pull != HookEffect.Off ? 25 : 500;
        if (profile == applied && appliedPull == pull && now < nextRefresh) return;
        byte[] report = Report(profile, pull);
        if (SDL_hid_write(device, report, (UIntPtr)report.Length) >= report.Length)
        {
            if (profile != applied || pull != appliedPull)
                SekiroDualSense.Log("USB report accepted: R2=" + profile + ", L2=" + pull);
            applied = profile;
            appliedPull = pull;
            nextRefresh = now + refresh;
        }
        else
        {
            SekiroDualSense.Log("USB write failed; reconnecting");
            SDL_hid_close(device);
            device = IntPtr.Zero;
            applied = -1;
            lastSquare = -1000;
            nextConnect = clock.ElapsedMilliseconds + RetryDelay(0);
        }
    }
    public void Dispose()
    {
        if (device == IntPtr.Zero) return;
        byte[] off = Report(0, HookEffect.Off);
        SDL_hid_write(device, off, (UIntPtr)off.Length);
        SDL_hid_close(device);
    }
}

static class SekiroDualSense
{
    static readonly string LogPath = Path.Combine(Path.GetTempPath(), "sekiro-dualsense.log");
    internal static void Log(string message)
    {
        try { File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ") + message + Environment.NewLine); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern bool SetProcessDPIAware();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    static int Run(string[] args)
    {
        SetProcessDPIAware();
        int pid;
        if (args.Length != 2 || args[0] != "--game-pid" || !int.TryParse(args[1], out pid)) return 2;
        bool first;
        using (var instance = new Mutex(true, @"Local\SekiroDualSense-" + pid, out first))
        {
            if (!first) return 0;
            using (var game = Process.GetProcessById(pid))
            {
                Log("Attached to game PID " + pid);
                if (!game.ProcessName.Equals("sekiro", StringComparison.OrdinalIgnoreCase) ||
                    game.MainModule.FileVersionInfo.FileVersion != "1.6.0.0") return 2;
                using (var output = new Trigger())
                using (var equipment = new Equipment(game))
                using (var marker = new GrappleMarker())
                using (var movement = new MovementFeedback(pid))
                using (var actions = new PlayerFeedback(pid))
                using (var status = new TriggerStatus(pid)) Follow(game, equipment, output, marker, movement, actions, status);
            }
        }
        return 0;
    }
    static void Follow(Process game, Equipment equipment, Trigger output, GrappleMarker marker, MovementFeedback movement, PlayerFeedback actions, TriggerStatus status)
    {
        long owner = -1;
        var clock = Stopwatch.StartNew();
        var grapple = new GrapplePulse();
        var resistance = new ToolResistance();
        bool? previousActive = null;
        long previousItem = -1;
        while (!game.HasExited)
        {
            long player;
            long item = equipment.Current(out player);
            int foreground;
            IntPtr window = GetForegroundWindow();
            GetWindowThreadProcessId(window, out foreground);
            bool active = foreground == equipment.Pid;
            if (player != owner || active != previousActive) {
                owner = player;
                grapple = new GrapplePulse();
                resistance = new ToolResistance();
                actions.SetOwner(-1);
            }
            if (active != previousActive)
            {
                Log(active ? "Game gained focus" : "Game lost focus");
                previousActive = active;
            }
            if (item != previousItem) Log("Equipped param: " + item);
            previousItem = item;
            long now = clock.ElapsedMilliseconds;
            bool playing = active && player > 0;
            int profile = playing ? resistance.Update(item, now) : 0;
            bool ready = marker.Visible(playing ? window : IntPtr.Zero, now);
            long recentUse = -1;
            long animation = playing ? equipment.Animation(out recentUse) : -1;
            movement.Update(animation, now);
            HookEffect pull = grapple.Update(animation, now, ready);
            output.Apply(profile, pull);
            status.Publish(now, output.Connected, active, profile, pull);
            long wolf = playing ? equipment.Wolf() : -1;
            actions.SetOwner(wolf);
            if (wolf > 0) actions.SampleWorld(animation, equipment.Sen(player), output.PickupHeld(now), now);
            actions.SampleBuff(equipment, player, wolf, animation, recentUse, now);
            Thread.Sleep(25);
        }
    }
    static int Main(string[] args)
    {
        try { return Run(args); }
        catch (Exception e) { Log(e.ToString()); return 1; }
    }
}
