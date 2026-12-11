using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

[assembly: AssemblyVersion("1.3.0.0")]

namespace SolvedStreak
{
    internal sealed class ReleaseAsset
    {
        public string name { get; set; }
        public string digest { get; set; }
        public long size { get; set; }
    }

    internal sealed class GitHubRelease
    {
        public string tag_name { get; set; }
        public bool draft { get; set; }
        public bool prerelease { get; set; }
        public ReleaseAsset[] assets { get; set; }
    }

    internal static class Updates
    {
        const string Repo = "11ones/solved.ac-streak-checker";
        const string ZipName = "SolvedStreak-Windows-x64.zip";
        const int MaxBytes = 64 * 1024 * 1024;
        static readonly string[] RuntimeFiles = {
            "SolvedStreak.exe", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll",
            "runtimes/win-x64/native/WebView2Loader.dll"
        };
        internal static readonly Version LocalVersion = typeof(Updates).Assembly.GetName().Version;

        internal static bool IsCached(string root, string exe)
        {
            var folder = Directory.GetParent(Path.GetDirectoryName(exe));
            Guid id;
            return folder != null && String.Equals(folder.FullName, root, StringComparison.OrdinalIgnoreCase)
                && Guid.TryParseExact(Path.GetFileName(Path.GetDirectoryName(exe)), "N", out id);
        }

        internal static void Activate(string root, string exe)
        {
            if (!IsCached(root, exe)) return;
            string pointer = Path.Combine(root, "current.txt");
            string id = Path.GetFileName(Path.GetDirectoryName(exe));
            if (File.Exists(pointer) && File.ReadAllText(pointer) == id) return;
            string temp = pointer + ".tmp";
            File.WriteAllText(temp, id);
            if (File.Exists(pointer)) File.Replace(temp, pointer, null);
            else File.Move(temp, pointer);
        }

        internal static string Installed(string root)
        {
            string pointer = Path.Combine(root, "current.txt");
            Guid id;
            if (!File.Exists(pointer) || !Guid.TryParseExact(File.ReadAllText(pointer), "N", out id)) return null;
            string dir = Path.Combine(root, id.ToString("N"));
            string exe = Path.Combine(dir, RuntimeFiles[0]);
            if (!RuntimeFiles.All(name => File.Exists(Path.Combine(dir, name)))) return null;
            return AssemblyName.GetAssemblyName(exe).Version > LocalVersion ? exe : null;
        }

        internal static Version NewerVersion(GitHubRelease release, Version running)
        {
            if (release == null || release.draft || release.prerelease || String.IsNullOrEmpty(release.tag_name)
                || !release.tag_name.StartsWith("v", StringComparison.Ordinal)) return null;
            Version tag;
            if (!Version.TryParse(release.tag_name.Substring(1), out tag) || tag.Build < 0 || tag.Revision >= 0
                || "v" + tag.ToString(3) != release.tag_name) return null;
            var version = new Version(tag.Major, tag.Minor, tag.Build, 0);
            return version > running ? version : null;
        }

        static HttpClient Client(int seconds, int maxBytes)
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(seconds), MaxResponseContentBufferSize = maxBytes };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("SolvedStreak/" + LocalVersion.ToString(3));
            return client;
        }

        internal static async Task<string> DownloadNewer(string root)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            string json;
            using (var api = Client(5, 1024 * 1024))
                json = await api.GetStringAsync("https://api.github.com/repos/" + Repo + "/releases/latest").ConfigureAwait(false);
            var release = new JavaScriptSerializer().Deserialize<GitHubRelease>(json);
            Version version = NewerVersion(release, LocalVersion);
            if (version == null || release.assets == null) return null;
            var asset = release.assets.SingleOrDefault(a => a.name == ZipName);
            if (asset == null || asset.size <= 0 || asset.size > MaxBytes || asset.digest == null ||
                asset.digest.Length != 71 || !asset.digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("릴리스 ZIP의 검증 정보가 없습니다.");
            string url = "https://github.com/" + Repo + "/releases/download/" + release.tag_name + "/" + ZipName;
            using (var download = Client(30, MaxBytes))
            {
                var bytes = await download.GetByteArrayAsync(url).ConfigureAwait(false);
                return Stage(root, version, asset, bytes);
            }
        }

        internal static string Stage(string root, Version version, ReleaseAsset asset, byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                string digest = "sha256:" + BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
                if (bytes.Length != asset.size || !String.Equals(digest, asset.digest, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("릴리스 ZIP 검증에 실패했습니다.");
            }
            string directory = Path.Combine(root, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                using (var archive = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read))
                {
                    long total = 0;
                    foreach (var entry in archive.Entries)
                    {
                        string name = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                        bool isDirectory = name.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal);
                        string[] parts = name.TrimEnd(Path.DirectorySeparatorChar).Split(Path.DirectorySeparatorChar);
                        if (parts.Any(p => String.IsNullOrEmpty(p) || p.EndsWith(".") || p.EndsWith(" ") ||
                            p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) || entry.Length > MaxBytes - total)
                            throw new InvalidDataException("릴리스에 잘못된 파일 경로 또는 크기가 있습니다.");
                        total += entry.Length;
                        string path = Path.GetFullPath(Path.Combine(directory, name));
                        if (!path.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("릴리스 파일 경로가 올바르지 않습니다.");
                        if (isDirectory) { Directory.CreateDirectory(path); continue; }
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        using (var input = entry.Open())
                        using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) input.CopyTo(output);
                    }
                }
                string exe = Path.Combine(directory, RuntimeFiles[0]);
                if (!RuntimeFiles.All(name => File.Exists(Path.Combine(directory, name))))
                    throw new InvalidDataException("릴리스에 필요한 파일이 없습니다.");
                var assembly = AssemblyName.GetAssemblyName(exe);
                if (assembly.Name != "SolvedStreak" || assembly.Version != version ||
                    assembly.ProcessorArchitecture != ProcessorArchitecture.Amd64)
                    throw new InvalidDataException("실행 파일이 릴리스 버전과 일치하지 않습니다.");
                return exe;
            }
            catch { Directory.Delete(directory, true); throw; }
        }

        internal static Process Launch(string exe, string mode)
        {
            return Process.Start(new ProcessStartInfo(exe, mode) {
                UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)
            });
        }
    }
}
