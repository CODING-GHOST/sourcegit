using System.Diagnostics;
using System.IO.Compression;
using Package = SourceGit.Models.UpdatePackage;

internal static class Program
{
    // 双击时先检查并缓存新版，应用内启动时直接接管已验证的缓存。
    private static async Task<int> Main(string[] args)
    {
        var root = Package.Install;
        var restart = false;
        try
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            if (args.Length == 0)
            {
                Console.WriteLine("正在检查 SourceGit 更新…");
                var firstInstall = Package.Windows && !File.Exists(Path.Combine(root, Package.Main));
                var current = firstInstall ? null : InstalledVersion(root);
                var marker = Path.Combine(Package.Cache(root), "pending.json");
                if (!firstInstall && File.Exists(marker))
                {
                    var cached = Package.Parse(File.ReadAllText(marker));
                    var archivePath = Path.Combine(Package.Cache(root), cached.Archive);
                    if (cached.Number <= current || !File.Exists(archivePath))
                    {
                        File.Delete(marker);
                        File.Delete(archivePath);
                    }
                }

                // 单独复制助手时始终查询最新发布，避免安装旧缓存。
                if (firstInstall || !File.Exists(marker))
                {
                    var json = await Package.Client.GetStringAsync(Package.Latest);
                    var package = Package.Parse(json);
                    if (current != null && package.Number <= current)
                    {
                        Console.WriteLine("已是最新版本。");
                        return 0;
                    }
                    Console.WriteLine($"正在下载 {package.Tag}…");
                    await Package.Download(json);
                }
                Package.Launch(true);
                return 0;
            }

            if (args is not ["--manual" or "--apply", _, _])
                return 1;

            var manual = args[0] == "--manual";
            root = Path.GetFullPath(args[1]);
            var cache = Package.Cache(root);
            using var guard = File.Open(Path.Combine(cache, "install.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            var pending = Path.Combine(cache, "pending.json");
            var manifest = Path.Combine(cache, "installing.json");
            File.Move(pending, manifest, true);
            restart = !manual;
            if (!manual)
                WaitForExit(int.Parse(args[2]));
            var update = Package.Parse(File.ReadAllText(manifest));
            var archive = Path.Combine(cache, update.Archive);
            var mac = OperatingSystem.IsMacOS();
            var app = mac ? Path.GetFullPath(Path.Combine(root, "../..")) : root;
            if (mac && !app.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                throw new IOException("请先将 SourceGit.app 放入可写的应用目录。");

            var stage = Path.Combine(mac ? Path.GetDirectoryName(app)! : root, ".sourcegit-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(stage);
                using (var file = File.OpenRead(archive))
                {
                    update.Verify(file);
                    if (mac)
                    {
                        Run("/usr/bin/ditto", "-x", "-k", archive, stage);
                        Run("/usr/bin/codesign", "--verify", "--deep", "--strict", Path.Combine(stage, "SourceGit.app"));
                    }
                    else
                        ZipFile.ExtractToDirectory(file, stage);
                }

                var source = Path.Combine(stage, mac ? "SourceGit.app/Contents/MacOS" : "SourceGit");
                if (!File.Exists(Path.Combine(source, Package.Helper)) || !File.Exists(Path.Combine(source, Package.Main)))
                    throw new InvalidDataException("缺少主程序或更新程序。");
                var installing = manual && Package.Windows && !File.Exists(Path.Combine(root, Package.Main));
                if (!mac && (InstalledVersion(source) != update.Number || (!installing && InstalledVersion(root) >= update.Number)))
                    throw new InvalidDataException("安装包版本不符或已安装新版。");

                // 首次安装不关闭或启动任何实例。若目标目录已有同名文件，先确认覆盖。
                if (installing && ReadVersion(Environment.ProcessPath!) >= update.Number)
                    File.Delete(Path.Combine(source, Package.Helper));

                var confirm = installing
                    ? Directory.GetFiles(source).Any(file => File.Exists(Path.Combine(root, Path.GetFileName(file))))
                    : manual;
                if (confirm && !Confirm(installing
                    ? $"安装 {update.Tag} 到 {root} 将覆盖同名文件，是否继续？"
                    : $"已下载 {update.Tag}。关闭 {root} 中的 SourceGit 并更新？"))
                {
                    File.Move(manifest, pending);
                    return 0;
                }

                if (manual)
                    WaitForExit(int.Parse(args[2]));
                if (!mac && !installing)
                    CloseWindowsInstances(root);

                restart = !installing;
                if (mac)
                    ReplaceApp(app, Path.Combine(stage, "SourceGit.app"));
                else
                    ReplaceFiles(root, source, stage);
                File.Delete(manifest);
                File.Delete(archive);
                Console.WriteLine(installing ? $"已安装 {update.Tag} 到 {root}。" : "更新完成。");
            }
            finally
            {
                if (Directory.Exists(stage) && !Directory.Exists(Path.Combine(stage, "backup")))
                    Directory.Delete(stage, true);
            }
            return 0;
        }
        catch (Exception ex)
        {
            var message = ex switch
            {
                HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound } =>
                    "GitHub 暂未提供此平台的更新清单或安装包，请等待发布完成后重试。",
                HttpRequestException or TaskCanceledException => $"无法从 GitHub 下载更新，请检查网络连接。\n{ex.Message}",
                UnauthorizedAccessException => $"无法写入安装目录或更新缓存，请检查目录权限。\n{ex.Message}",
                _ => $"更新失败。\n{ex.Message}",
            };
            Console.Error.WriteLine(message);
            if (Package.Windows)
                MessageBoxW(IntPtr.Zero, message, "SourceGit", 0x10);
            else if (OperatingSystem.IsMacOS())
                Run("/usr/bin/osascript", "-e", "display alert \"SourceGit 更新失败，请检查安装目录权限或重新下载。\"");
            return 1;
        }
        finally
        {
            if (restart)
            {
                if (Package.Windows)
                    Process.Start(new ProcessStartInfo(Path.Combine(root, Package.Main)) { WorkingDirectory = root });
                else
                    Run("/usr/bin/open", Path.GetFullPath(Path.Combine(root, "../..")));
            }
        }
    }

    // 只对已存在的主程序读取安装版本。
    private static Version InstalledVersion(string root) => ReadVersion(Path.Combine(root, Package.Main));

    // 按文件版本比较，避免同版本的安装包把独立助手换回旧实现。
    private static Version ReadVersion(string path)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        return new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);
    }

    // 只通知本目录的窗口正常退出，超时不强杀。
    private static void CloseWindowsInstances(string root)
    {
        foreach (var process in Process.GetProcessesByName("SourceGit"))
        {
            using (process)
            {
                if (process.HasExited || !string.Equals(process.MainModule?.FileName, Path.Combine(root, Package.Main), StringComparison.OrdinalIgnoreCase))
                    continue;
                process.CloseMainWindow();
                if (!process.WaitForExit(30000))
                    throw new IOException("请先关闭 SourceGit 中打开的对话框。");
            }
        }
    }

    // 父进程可能已在助手启动之前退出。
    private static void WaitForExit(int id)
    {
        try
        {
            using var parent = Process.GetProcessById(id);
            if (!parent.WaitForExit(30000))
                throw new IOException("等待程序退出超时。");
        }
        catch (ArgumentException) { }
    }

    // 仅替换发行包内的文件，失败时按逆序恢复原件。
    private static void ReplaceFiles(string root, string source, string stage)
    {
        var backup = Directory.CreateDirectory(Path.Combine(stage, "backup")).FullName;
        var changed = new Stack<(string Target, string Original)>();
        try
        {
            foreach (var file in Directory.GetFiles(source))
            {
                var target = Path.Combine(root, Path.GetFileName(file));
                var original = Path.Combine(backup, Path.GetFileName(file));
                if (File.Exists(target))
                    File.Move(target, original);
                changed.Push((target, original));
                File.Move(file, target);
            }
        }
        catch
        {
            foreach (var (target, original) in changed)
            {
                File.Delete(target);
                if (File.Exists(original))
                    File.Move(original, target);
            }
            Directory.Delete(backup);
            throw;
        }
        Directory.Delete(backup, true);
    }

    // macOS 保持签名包完整，整体交换应用目录。
    private static void ReplaceApp(string app, string source)
    {
        var backup = Path.Combine(Path.GetDirectoryName(source)!, "backup");
        Directory.Move(app, backup);
        try
        {
            Directory.Move(source, app);
        }
        catch
        {
            Directory.Move(backup, app);
            throw;
        }
        Directory.Delete(backup, true);
    }

    // 通过系统工具检查应用并重新启动。
    private static void Run(string command, params string[] args)
    {
        var info = new ProcessStartInfo(command);
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new IOException(command);
    }

    // 手动运行时也须确认退出。
    private static bool Confirm(string text) => Package.Windows && MessageBoxW(IntPtr.Zero, text, "SourceGit", 0x124) == 6;

    // 独立助手使用系统对话框，避免依赖主程序的界面库。
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(IntPtr owner, string text, string title, uint flags);
}
