using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

// Read-only layout reference: dec32/sekiro-battle-instinct, src/game.rs and src/core.rs.
sealed class Equipment : IDisposable
{
    [DllImport("kernel32")] static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32")] static extern bool ReadProcessMemory(SafeProcessHandle process, IntPtr address, byte[] buffer, IntPtr size, out IntPtr read);
    public readonly int Pid;
    readonly SafeProcessHandle handle;
    readonly long root;
    readonly long worldRoot;
    readonly byte[] bytes = new byte[8];
    readonly byte[] positionBytes = new byte[12];

    public Equipment(Process game)
    {
        Pid = game.Id;
        root = game.MainModule.BaseAddress.ToInt64() + 0x3D5AAC0;
        worldRoot = game.MainModule.BaseAddress.ToInt64() + 0x3D7A1E0;
        handle = OpenProcess(0x10, false, Pid);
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
    long Modules()
    {
        long world = Read(worldRoot, 8);
        long wolf = Read(world + 0x88, 8);
        return Read(wolf + 0x1ff8, 8);
    }

    public bool Position(out float x, out float y, out float z)
    {
        x = y = z = 0;
        long physics = Read(Modules() + 0x68, 8);
        IntPtr count;
        if (physics < 65536 || handle.IsInvalid ||
            !ReadProcessMemory(handle, new IntPtr(physics + 0x80), positionBytes, new IntPtr(12), out count) ||
            count.ToInt64() != 12) return false;
        x = BitConverter.ToSingle(positionBytes, 0);
        y = BitConverter.ToSingle(positionBytes, 4);
        z = BitConverter.ToSingle(positionBytes, 8);
        return (Math.Abs(x) < 100000 && Math.Abs(y) < 100000 && Math.Abs(z) < 100000);
    }

    public long Animation()
    {
        long timeAct = Read(Modules() + 0x10, 8);
        // The Sekiro 1.06 TimeAct queue has ten 0x14-byte records.
        long next = Read(timeAct + 0xe8, 4);
        if (next < 0 || next >= 10) return -1;
        return Read(timeAct + 0x20 + ((next + 9) % 10) * 0x14, 4);
    }
}

enum HookEffect { Off, Launch, Catch, Ready }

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
    readonly EventWaitHandle[] signals = new EventWaitHandle[5];
    long previous = -1;
    long lastWall = -1000;
    readonly SlowWalkCadence walk = new SlowWalkCadence();
    readonly WalkStickGate stick = new WalkStickGate();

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

    internal void Update(long animation, long now, Equipment equipment, double stickRadius)
    {
        int current = Classify(animation);
        if (current >= 0 && current != Classify(previous) && signals[current] != null &&
            (current != 3 || now - lastWall >= 225))
        {
            signals[current].Set();
            if (current == 3) lastWall = now;
        }
        previous = animation;
        bool walkingInput = stick.Update(stickRadius);
        if (signals[4] != null)
        {
            float x, y, z;
            if (walkingInput && (animation == 790010 || animation >= 0 && animation < 500) &&
                equipment.Position(out x, out y, out z))
            {
                if (walk.Update(x, y, z, now)) signals[4].Set();
            }
            else walk.Reset();
        }
    }

    public void Dispose()
    {
        foreach (var signal in signals)
            if (signal != null) signal.Dispose();
    }
}

sealed class WalkStickGate
{
    bool walking;

    internal bool Update(double radius)
    {
        // Hysteresis filters drift near centre and fluctuations near the run boundary.
        walking = walking ? radius >= 0.08 && radius <= 0.94 : radius >= 0.13 && radius <= 0.88;
        return walking;
    }
}

sealed class SlowWalkCadence
{
    float x, y, z;
    long sampled = -1, moved = -1000, pulsed = -1000;
    double distance;

    internal void Reset()
    {
        sampled = -1;
        distance = 0;
    }

    internal bool Update(float nextX, float nextY, float nextZ, long now)
    {
        double dx = nextX - x, dz = nextZ - z;
        double horizontal = Math.Sqrt(dx * dx + dz * dz);
        double vertical = Math.Abs(nextY - y);
        long interval = sampled < 0 ? 0 : now - sampled;
        x = nextX; y = nextY; z = nextZ; sampled = now;
        if (interval <= 0 || interval > 220 || horizontal > 0.55)
        {
            distance = 0;
            return false;
        }
        if (vertical > Math.Max(0.07, 1.1 * horizontal)) return false;
        if (horizontal < 0.08 * interval / 1000.0)
        {
            if (now - moved > 170) distance = 0;
            return false;
        }
        moved = now;
        distance += horizontal;
        if (distance < 0.32 || now - pulsed < 300) return false;
        distance = 0;
        pulsed = now;
        return true;
    }
}

sealed class GrapplePulse
{
    long until;
    bool launching;
    public HookEffect Update(long animation, long now, bool ready)
    {
        if (animation == 202000 || animation == 202100)
        {
            if (!launching) until = now + 220;
            launching = true;
            return now < until ? HookEffect.Launch : HookEffect.Off;
        }
        launching = false;
        if (animation == 202012 || animation == 202110 || animation == 202112)
            return HookEffect.Catch;
        return ready ? HookEffect.Ready : HookEffect.Off;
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
    [DllImport("SDL3")] static extern int SDL_hid_read_timeout(IntPtr device, byte[] data, UIntPtr size, int timeout);
    [DllImport("SDL3")] static extern int SDL_hid_close(IntPtr device);
    IntPtr device;
    int applied = -1;
    HookEffect appliedPull;
    readonly Stopwatch retry = new Stopwatch();
    readonly byte[] input = new byte[64];
    long lastStickReport = -1000;
    double stickRadius;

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
    internal double ReadStick(long now)
    {
        if (device == IntPtr.Zero) return -1;
        for (int read = 0; read < 64; ++read)
        {
            int size = SDL_hid_read_timeout(device, input, (UIntPtr)input.Length, 0);
            if (size < 0) return -1;
            if (size == 0) break;
            if (size < 64 || input[0] != 1) continue;
            int x = input[1] - 128, y = input[2] - 128;
            stickRadius = Math.Sqrt(x * x + y * y) / 127.0;
            lastStickReport = now;
        }
        return now - lastStickReport <= 150 ? stickRadius : -1;
    }

    public void Apply(int profile, HookEffect pull = HookEffect.Off)
    {
        if (device == IntPtr.Zero)
        {
            if (retry.IsRunning && retry.ElapsedMilliseconds < 1500) return;
            retry.Restart();
            if (!Connect()) return;
            SekiroDualSense.Log("USB DualSense connected");
        }
        // Steam Input may refresh its own output reports while the pad is in use.
        int refresh = profile != 0 || pull != HookEffect.Off ? 25 : 1000;
        if (profile == applied && appliedPull == pull && retry.ElapsedMilliseconds < refresh) return;
        byte[] report = Report(profile, pull);
        if (SDL_hid_write(device, report, (UIntPtr)report.Length) >= report.Length)
        {
            if (profile != applied || pull != appliedPull)
                SekiroDualSense.Log("USB report accepted: R2=" + profile + ", L2=" + pull);
            applied = profile;
            appliedPull = pull;
            retry.Restart();
        }
        else
        {
            SekiroDualSense.Log("USB write failed; reconnecting");
            SDL_hid_close(device);
            device = IntPtr.Zero;
            lastStickReport = -1000;
            applied = -1;
            retry.Restart();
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
        try { File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss.fff ") + message + Environment.NewLine); }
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
                using (var movement = new MovementFeedback(pid)) Follow(game, equipment, output, marker, movement);
            }
        }
        return 0;
    }
    static void Follow(Process game, Equipment equipment, Trigger output, GrappleMarker marker, MovementFeedback movement)
    {
        long owner = -1;
        var clock = Stopwatch.StartNew();
        var grapple = new GrapplePulse();
        bool? previousActive = null;
        long previousItem = -1;
        while (!game.HasExited)
        {
            long player;
            long item = equipment.Current(out player);
            if (player != owner) { owner = player; grapple = new GrapplePulse(); }
            int foreground;
            IntPtr window = GetForegroundWindow();
            GetWindowThreadProcessId(window, out foreground);
            bool active = foreground == equipment.Pid;
            if (active != previousActive)
            {
                Log(active ? "Game gained focus" : "Game lost focus");
                previousActive = active;
            }
            if (item != previousItem) Log("Equipped param: " + item);
            previousItem = item;
            int profile = active ? Prosthetics.Profile(item) : 0;
            long now = clock.ElapsedMilliseconds;
            bool playing = active && player > 0;
            bool ready = marker.Visible(playing ? window : IntPtr.Zero, now);
            long animation = playing ? equipment.Animation() : -1;
            double stickRadius = output.ReadStick(now);
            movement.Update(animation, now, equipment, playing ? stickRadius : -1);
            HookEffect pull = grapple.Update(animation, now, ready);
            output.Apply(profile, pull);
            Thread.Sleep(25);
        }
    }
    static int Main(string[] args)
    {
        try { return Run(args); }
        catch (Exception e) { Log(e.ToString()); return 1; }
    }
}
