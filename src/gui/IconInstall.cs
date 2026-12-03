using System;
using System.Collections.Generic;
using System.IO;

namespace DualSenseSfxHaptics
{
    internal sealed class IconInstall
    {
        // Fixed order in the v1 receipt. Never take destination paths from a receipt.
        static readonly string[] Files = { "dinput8.dll", "modengine.ini", @"mods\menu\hi\01_common.tpf.dcx" };
        readonly string game, package, receipt;
        internal IconInstall(string dir, string source)
        {
            game = dir; package = source; receipt = Path.Combine(dir, "SekiroDualSense.icons");
        }
        internal bool HasReceipt { get { return File.Exists(receipt); } }

        FileStream Lock()
        {
            if (!File.Exists(Path.Combine(game, "sekiro.exe"))) throw new IOException("请选择含 sekiro.exe 的游戏目录。");
            return new FileStream(receipt + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite,
                FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        // "-" denotes shared, preexisting content. Each managed entry stores the
        // old and planned hashes until its atomic replacement has completed.
        string[] Read()
        {
            if (!HasReceipt) return new string[Files.Length];
            var lines = File.ReadAllLines(receipt);
            if (lines.Length != Files.Length + 1 || lines[0] != "SekiroDualSense icons 1") throw new IOException("图标安装记录无效。");
            var entries = new string[Files.Length];
            Array.Copy(lines, 1, entries, 0, entries.Length);
            foreach (var entry in entries)
                if (entry != "-" && !System.Text.RegularExpressions.Regex.IsMatch(entry, @"\A(?:[A-F0-9]{64})?\|[A-F0-9]{64}\z"))
                    throw new IOException("图标安装记录无效。");
            return entries;
        }
        static void Atomic(string path, Action<string> write)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                write(temp);
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            } finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        void Save(string[] entries)
        {
            var lines = new List<string> { "SekiroDualSense icons 1" };
            lines.AddRange(entries);
            Atomic(receipt, path => File.WriteAllLines(path, lines));
        }
        static bool Owned(string entry, string hash)
        {
            return entry != null && entry != "-" && Array.IndexOf(entry.Split('|'), hash) >= 0;
        }
        internal void Install()
        {
            using (Lock()) {
                var previous = Read();
                var plan = new string[Files.Length];
                var settled = new string[Files.Length];
                for (int i = 0; i < Files.Length; ++i) {
                    string source = ModInstall.Hash(Path.Combine(package, Files[i]));
                    if (source == "") throw new IOException("安装包缺少 " + Files[i]);
                    string dest = ModInstall.Hash(Path.Combine(game, Files[i]));
                    if (dest != "" && !Owned(previous[i], dest)) {
                        if (dest != source) throw new IOException("已存在其他或手动修改的文件：" + Files[i]);
                        plan[i] = settled[i] = "-";
                    } else {
                        plan[i] = dest + "|" + source;
                        settled[i] = "|" + source;
                    }
                }
                Save(plan);
                for (int i = 0; i < Files.Length; ++i) {
                    if (plan[i] == "-") continue;
                    string dest = Path.Combine(game, Files[i]), source = Path.Combine(package, Files[i]);
                    var hashes = plan[i].Split('|');
                    string current = ModInstall.Hash(dest);
                    if (current == hashes[1]) continue;
                    if (current != hashes[0]) throw new IOException("安装时文件发生变化：" + Files[i]);
                    Atomic(dest, temp => File.Copy(source, temp));
                }
                Save(settled);
            }
        }
        internal void Uninstall()
        {
            using (Lock()) {
                if (!HasReceipt) throw new IOException("找不到本工具的图标安装记录。");
                var entries = Read();
                for (int i = 0; i < Files.Length; ++i) {
                    string path = Path.Combine(game, Files[i]);
                    if (entries[i] != "-" && File.Exists(path) && Owned(entries[i], ModInstall.Hash(path)))
                        File.Delete(path);
                }
                File.Delete(receipt);
            }
        }
    }
}
