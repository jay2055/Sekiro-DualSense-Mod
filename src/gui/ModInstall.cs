using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace DualSenseSfxHaptics
{
    // Known Steam 1.06 engine and upstream v0.2 proxy, verified on a real installation.
    internal sealed class ModInstall
    {
        const string EngineHash = "172AF44F922D86FE41DCBF002EEAB490AFAF42E959387C6C34DB232D9593E042";
        const string UpstreamHash = "478192667762D61E163F3081E10FB7246F7887B2B6C8B067095B1EF306DF604F";
        readonly string game, package, active, original, helper, receipt;
        internal ModInstall(string gameDir, string payloadDir)
        {
            game = gameDir; package = payloadDir;
            active = Path.Combine(game, "fmodex64.dll");
            original = Path.Combine(game, "fmodex64_orig.dll");
            helper = Path.Combine(game, "SekiroDualSense.exe");
            receipt = Path.Combine(game, "SekiroDualSense.install");
        }
        internal static string Hash(string path)
        {
            if (!File.Exists(path)) return "";
            using (var sha = SHA256.Create())
            using (var file = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool MoveFileEx(string from, string to, uint flags);

        static void CopyAtomic(string source, string destination, bool usePackageMetadata = false)
        {
            string temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.Copy(source, temp);
                // File.Replace merges streams from the previous executable. A same-directory
                // rename preserves the package's own streams, including its origin metadata.
                if (usePackageMetadata) {
                    const uint replaceExisting = 1;
                    if (!MoveFileEx(temp, destination, replaceExisting))
                        throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                }
                else if (File.Exists(destination)) File.Replace(temp, destination, null);
                else File.Move(temp, destination);
            } finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        string[] Receipt()
        {
            if (!File.Exists(receipt)) return new string[0];
            var lines = File.ReadAllLines(receipt);
            if (lines.Length != 3 || lines[0] != "SekiroDualSense 1")
                throw new IOException("安装记录无法识别，请保留文件并检查游戏目录。");
            return lines;
        }
        internal void Install()
        {
            if (!File.Exists(Path.Combine(game, "sekiro.exe"))) throw new IOException("请选择含 sekiro.exe 的游戏目录。");
            string dll = Path.Combine(package, "fmodex64.dll"), exe = Path.Combine(package, "SekiroDualSense.exe");
            string newDll = Hash(dll), newExe = Hash(exe);
            if (newDll == "" || newExe == "") throw new IOException("安装包缺少代理或扳机程序。");
            var previous = Receipt();
            string current = Hash(active), backup = Hash(original), sidecar = Hash(helper);
            if (current != EngineHash && current != UpstreamHash && current != newDll &&
                !(previous.Length == 3 && current == previous[1]))
                throw new IOException("当前 FMOD 文件版本未知，请先还原已有模组。");
            if (backup != EngineHash && !(backup == "" && current == EngineHash))
                throw new IOException("原版 FMOD 备份缺失或版本不匹配。");
            if (sidecar != "" && sidecar != newExe && !(previous.Length == 3 && previous[2] == sidecar))
                throw new IOException("同名扳机程序属于其他版本，请先检查。");
            if (backup == "") CopyAtomic(active, original);
            // Keep the old receipt until both replacements succeed. Retrying the same package
            // accepts both the previous hash and the new hash after an interrupted update.
            CopyAtomic(exe, helper, true);
            if (current != newDll) CopyAtomic(dll, active);
            string tmp = Path.GetTempFileName();
            try {
                File.WriteAllLines(tmp, new[] {"SekiroDualSense 1", newDll, newExe});
                CopyAtomic(tmp, receipt);
            } finally { File.Delete(tmp); }
        }
        internal void Uninstall()
        {
            var saved = Receipt();
            if (saved.Length != 3 || Hash(original) != EngineHash) throw new IOException("找不到有效的安装记录或原版备份。");
            string current = Hash(active), sidecar = Hash(helper);
            if ((current != saved[1] && current != EngineHash) || (sidecar != "" && sidecar != saved[2]))
                throw new IOException("游戏文件已被其他程序修改，请先检查冲突。");
            if (current != EngineHash) CopyAtomic(original, active);
            if (sidecar != "") File.Delete(helper);
            File.Delete(receipt);
        }
    }
}
