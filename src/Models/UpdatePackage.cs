using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

namespace SourceGit.Models
{
    internal record UpdatePackage(string Tag, string Digest)
    {
        internal const string Releases = "https://github.com/CODING-GHOST/sourcegit/releases";
        internal static string Latest => Releases + (OperatingSystem.IsMacOS() ? "/latest/download/update-mac.json" : "/latest/download/update.json");
        internal static readonly bool Windows = OperatingSystem.IsWindows();
        internal static readonly string Helper = Windows ? "SourceGit.Updater.exe" : "SourceGit.Updater";
        internal static readonly string Main = Windows ? "SourceGit.exe" : "SourceGit";
        internal static string Install => Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        internal static string Runtime => RuntimeInformation.RuntimeIdentifier;
        internal static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(10) };

        // 每个安装目录和架构独立缓存，防止便携版之间相互干扰。
        internal static string Cache(string root)
        {
            var key = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Windows ? root.ToUpperInvariant() : root)));
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SourceGit", "Updates", Runtime, key[..16]);
        }

        internal System.Version Number
        {
            get
            {
                var v = System.Version.Parse(Tag[1..]);
                return new System.Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
            }
        }
        internal string Archive => $"sourcegit_{Tag[1..]}.{Runtime}.zip";

        // 仅允许定制仓库固定命名的正式版。
        internal static UpdatePackage Parse(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var data = doc.RootElement;
            var tag = data.GetProperty("tag_name").GetString();
            var digest = data.GetProperty("hashes").GetProperty(Runtime).GetString();
            if (tag is not { Length: > 1 } || tag[0] != 'v' ||
                !System.Version.TryParse(tag[1..], out var version) || tag != "v" + version ||
                digest?.Length != 64 || Convert.FromHexString(digest).Length != 32)
                throw new InvalidDataException("更新清单无效。");

            return new UpdatePackage(tag, digest);
        }

        // 文件保持只读直至解压完成。
        internal void Verify(Stream file)
        {
            if (!Convert.ToHexString(SHA256.HashData(file)).Equals(Digest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新包校验失败，请重新下载。");
            file.Position = 0;
        }

        // 完整下载并验证后才写入待安装标记。
        internal static async Task<UpdatePackage> Download(string json)
        {
            var package = Parse(json);
            var cache = Cache(Install);
            Directory.CreateDirectory(cache);
            var temp = Path.Combine(cache, Path.GetRandomFileName());
            try
            {
                using (var output = File.Create(temp))
                {
                    using var input = await Client.GetStreamAsync($"{Releases}/download/{package.Tag}/{package.Archive}");
                    await input.CopyToAsync(output);
                    output.Position = 0;
                    package.Verify(output);
                }
                File.Move(temp, Path.Combine(cache, package.Archive), true);
                await File.WriteAllTextAsync(temp, json);
                File.Move(temp, Path.Combine(cache, "pending.json"), true);
                return package;
            }
            finally
            {
                File.Delete(temp);
            }
        }

        // 从独立副本运行，允许安装包同时更新助手自身。
        internal static void Launch(bool manual)
        {
            var folder = Directory.CreateDirectory(Path.Combine(Cache(Install), "runner"));
            var exe = Path.Combine(folder.FullName, Helper);
            File.Copy(Path.Combine(Install, Helper), exe, true);
            var info = new ProcessStartInfo(exe) { WorkingDirectory = folder.FullName };
            info.ArgumentList.Add(manual ? "--manual" : "--apply");
            info.ArgumentList.Add(Install);
            info.ArgumentList.Add(Environment.ProcessId.ToString());
            Process.Start(info);
        }

        // 仅首个正常启动的实例接管缓存，异常时仍可进入主界面。
        internal static bool TryApply(System.Version current)
        {
            try
            {
                var cache = Cache(Install);
                var marker = Path.Combine(cache, "pending.json");
                if (!File.Exists(marker))
                    return false;

                var package = Parse(File.ReadAllText(marker));
                var zip = Path.Combine(cache, package.Archive);
                if (package.Number <= current || !File.Exists(zip))
                {
                    File.Delete(marker);
                    File.Delete(zip);
                    return false;
                }
                Launch(false);
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                return false;
            }
        }
    }
}
