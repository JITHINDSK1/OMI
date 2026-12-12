// SPDX-License-Identifier: GPL-3.0-or-later
// Ohman — the update path: ask GitHub for the newest release of the project's own repository, download its
// Ohman.exe beside the running one, and on request put it in place of the running one and hand over to it.
// Nothing is sent but the requests themselves; no identifiers, no telemetry. Checked at most once a day.
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;

namespace Ohman {

    /// <summary>The newest published release: the version, and where its executable is.</summary>
    public sealed class Release {
        public string Tag;              // "1.0.6", never with the leading v
        public string AssetUrl;         // browser_download_url of the bare exe
        public string Sha256Url;        // browser_download_url of SHA256SUMS.txt
        public long Size;               // its exact length, the one thing the download can be measured against
    }

    public static class Update {
        public const string Repo = "JITHINDSK1/OMI";
        public static string ReleasesUrl { get { return "https://github.com/" + Repo + "/releases/latest"; } }
        const string AssetName = "OMI.exe";
        public static string LastError = "";

        // ---------- where the pieces live ----------
        static string Dir { get { return AppDomain.CurrentDomain.BaseDirectory; } }
        /// <summary>The running executable. Its name is what the autostart task and every shortcut already point
        /// at, so the new build has to end up here rather than beside it.</summary>
        public static string ExePath {
            get {
                try { string p = Assembly.GetEntryAssembly().Location; if (!string.IsNullOrEmpty(p)) return p; } catch { }
                try { return Process.GetCurrentProcess().MainModule.FileName; } catch { return null; }
            }
        }
        /// <summary>The downloaded build, kept beside the running one rather than in %TEMP%: the same volume makes
        /// putting it in place a rename instead of a copy, and writing it here is the only proof worth having that
        /// the folder can be written to at all.</summary>
        public static string StagePath { get { return Path.Combine(Dir, Program.FileStem + ".update.exe"); } }
        /// <summary>The build we replaced, kept until the new one is running.</summary>
        public static string OldPath { get { return Path.Combine(Dir, Program.FileStem + ".old.exe"); } }

        /// <summary>False when this build must never replace itself. The development tree is the case that
        /// matters: OMI.exe builds to the repository root, so a working copy would otherwise overwrite the
        /// binary being worked on the first time it saw a published release.</summary>
        public static bool CanReplace {
            get {
                try {
                    if (Directory.Exists(Path.Combine(Dir, "src"))) return false;
                    string exe = ExePath;
                    return !string.IsNullOrEmpty(exe) && File.Exists(exe);
                } catch { return false; }
            }
        }

        // ---------- asking ----------
        /// <summary>The newest release, or null when the check failed.</summary>
        public static Release Latest() {
            try {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;      // TLS 1.2: GitHub refuses anything older
                var req = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + Repo + "/releases/latest");
                req.UserAgent = Program.AppName + "/" + Program.Version;                 // GitHub rejects requests without one
                req.Accept = "application/vnd.github+json";
                req.Timeout = req.ReadWriteTimeout = 8000;
                string body;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream())) body = sr.ReadToEnd();
                string tag = Field(body, "tag_name", 0);
                if (tag != null) {
                    var r = new Release { Tag = tag.TrimStart('v', 'V') };
                    int at = FindAsset(body, AssetName);
                    if (at < 0) at = FindAsset(body, "Ohman.exe");
                    if (at >= 0) {
                        r.AssetUrl = Field(body, "browser_download_url", at);
                        long n;
                        if (long.TryParse(Number(body, "size", at) ?? "", NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) r.Size = n;
                    }
                    int sumAt = FindAsset(body, "SHA256SUMS.txt");
                    if (sumAt >= 0) r.Sha256Url = Field(body, "browser_download_url", sumAt);
                    Log.Write("update check: latest release " + r.Tag + ", running " + Program.Version
                        + (r.AssetUrl == null ? " (no " + AssetName + " asset on it)" : ""));
                    return r;
                }
            } catch (Exception ex) { Log.Write("update api check failed (" + ex.Message + "), trying web fallback"); }
            return LatestWebFallback();
        }

        static Release LatestWebFallback() {
            try {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                var req = (HttpWebRequest)WebRequest.Create(ReleasesUrl);
                req.UserAgent = Program.AppName + "/" + Program.Version;
                req.AllowAutoRedirect = true;
                req.Timeout = req.ReadWriteTimeout = 8000;
                string landed;
                using (var resp = (HttpWebResponse)req.GetResponse()) {
                    landed = resp.ResponseUri != null ? resp.ResponseUri.ToString() : null;
                }
                if (string.IsNullOrEmpty(landed) || !IsGitHubHttpsUrl(landed)) return null;
                int idx = landed.IndexOf("/releases/tag/", StringComparison.OrdinalIgnoreCase);
                if (idx < 0) return null;
                string rawTag = landed.Substring(idx + "/releases/tag/".Length);
                int cut = rawTag.IndexOfAny(new[] { '?', '#', '/' });
                if (cut >= 0) rawTag = rawTag.Substring(0, cut);
                rawTag = Uri.UnescapeDataString(rawTag).Trim();
                if (string.IsNullOrEmpty(rawTag)) return null;
                string ver = rawTag.TrimStart('v', 'V');
                var r = new Release {
                    Tag = ver,
                    AssetUrl = "https://github.com/" + Repo + "/releases/download/" + rawTag + "/" + AssetName,
                    Sha256Url = "https://github.com/" + Repo + "/releases/download/" + rawTag + "/SHA256SUMS.txt"
                };
                Log.Write("update check (web fallback): latest release " + r.Tag + ", running " + Program.Version);
                return r;
            } catch (Exception ex) { Log.Write("update check failed: " + ex.Message); return null; }
        }

        static int FindAsset(string json, string name) {
            int pos = 0;
            while (pos < json.Length) {
                int k = json.IndexOf("\"name\"", pos, StringComparison.Ordinal);
                if (k < 0) return -1;
                string val = Field(json, "name", k);
                if (string.Equals(val, name, StringComparison.OrdinalIgnoreCase)) return k;
                pos = k + 6;
            }
            return -1;
        }

        /// <summary>The newest release tag ("1.0.6"), or null when the check failed.</summary>
        public static string LatestTag() { var r = Latest(); return r == null ? null : r.Tag; }

        /// <summary>The string value of a JSON field at or after <paramref name="from"/>.</summary>
        static string Field(string json, string name, int from) {
            int i = json.IndexOf("\"" + name + "\"", from, StringComparison.Ordinal);
            if (i < 0) return null;
            i = json.IndexOf(':', i);
            if (i < 0) return null;
            i = json.IndexOf('"', i);
            if (i < 0) return null;
            int end = json.IndexOf('"', i + 1);
            if (end < 0) return null;
            return json.Substring(i + 1, end - i - 1);
        }
        /// <summary>The digits of an unquoted JSON number at or after <paramref name="from"/>.</summary>
        static string Number(string json, string name, int from) {
            int i = json.IndexOf("\"" + name + "\"", from, StringComparison.Ordinal);
            if (i < 0) return null;
            i = json.IndexOf(':', i);
            if (i < 0) return null;
            int j = i + 1;
            while (j < json.Length && (json[j] == ' ' || json[j] == '\t' || json[j] == '\r' || json[j] == '\n')) j++;
            int s = j;
            while (j < json.Length && char.IsDigit(json[j])) j++;
            return j > s ? json.Substring(s, j - s) : null;
        }

        // ---------- downloading ----------
        /// <summary>Download the release's executable beside ours and check it is what it says it is. True when
        /// there is now a staged build ready to go in. Failure is quiet on purpose: nothing has been offered to
        /// the owner yet, and the next check will try again.</summary>
        static bool IsGitHubHttpsUrl(string url) {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
            if (!string.Equals(u.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
            string host = u.Host;
            return host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(".github.com", StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);
        }

        static string FetchExpectedSha256(string shaUrl) {
            if (!IsGitHubHttpsUrl(shaUrl)) return null;
            var req = (HttpWebRequest)WebRequest.Create(shaUrl);
            req.UserAgent = Program.AppName + "/" + Program.Version;
            req.Timeout = req.ReadWriteTimeout = 10000;
            using (var resp = (HttpWebResponse)req.GetResponse()) {
                if (!IsGitHubHttpsUrl(resp.ResponseUri.ToString())) return null;
                using (var sr = new StreamReader(resp.GetResponseStream())) {
                    string line;
                    while ((line = sr.ReadLine()) != null) {
                        string t = line.Trim();
                        if (t.Length < 66) continue;
                        if (t.IndexOf(AssetName, StringComparison.OrdinalIgnoreCase) >= 0) {
                            string hex = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)[0].Trim();
                            if (hex.Length == 64) return hex.ToLowerInvariant();
                        }
                    }
                }
            }
            return null;
        }

        public static bool Stage(Release r) {
            LastError = "";
            if (r == null || string.IsNullOrEmpty(r.AssetUrl) || !IsGitHubHttpsUrl(r.AssetUrl) || !CanReplace) {
                LastError = !CanReplace ? "Development tree build cannot self-replace" : "No compatible HTTPS release asset";
                return false;
            }
            if (string.IsNullOrEmpty(r.Sha256Url) || !IsGitHubHttpsUrl(r.Sha256Url)) {
                LastError = "Release has no SHA256SUMS.txt";
                Log.Write("update rejected: release has no SHA256SUMS.txt");
                return false;
            }
            if (!Newer(r.Tag, Program.Version)) return false;
            string part = StagePath + ".part";
            try {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                string expectedSha = FetchExpectedSha256(r.Sha256Url);
                if (string.IsNullOrEmpty(expectedSha)) throw new Exception("SHA256SUMS.txt missing " + AssetName + " hash");
                var req = (HttpWebRequest)WebRequest.Create(r.AssetUrl);
                req.UserAgent = Program.AppName + "/" + Program.Version;
                req.Timeout = 15000;
                req.ReadWriteTimeout = 60000;
                using (var resp = (HttpWebResponse)req.GetResponse()) {
                    if (!IsGitHubHttpsUrl(resp.ResponseUri.ToString()))
                        throw new Exception("redirected to " + resp.ResponseUri);
                    using (var src = resp.GetResponseStream())
                    using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None)) {
                        var buf = new byte[64 * 1024];
                        int n;
                        while ((n = src.Read(buf, 0, buf.Length)) > 0) dst.Write(buf, 0, n);
                    }
                }
                if (!Verify(part, r, expectedSha)) throw new Exception(string.IsNullOrEmpty(LastError) ? ("cryptographic/version verification failed for " + AssetName + " " + r.Tag) : LastError);
                try { if (File.Exists(StagePath)) File.Delete(StagePath); } catch { }
                File.Move(part, StagePath);
                Log.Write("update " + r.Tag + " staged and verified (SHA-256 + Authenticode)");
                return true;
            } catch (Exception ex) {
                if (string.IsNullOrEmpty(LastError)) LastError = ex.Message;
                Log.Write("update download failed: " + ex.Message);
                try { if (File.Exists(part)) File.Delete(part); } catch { }
                return false;
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WINTRUST_FILE_INFO {
            public uint cbStruct;
            public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct WINTRUST_DATA {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
        }
        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, ref Guid pgActionID, ref WINTRUST_DATA pWVTData);

        static bool VerifyAuthenticode(string path) {
            Guid action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
            var fi = new WINTRUST_FILE_INFO { cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)), pcwszFilePath = path };
            IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf(fi));
            try {
                Marshal.StructureToPtr(fi, pFile, false);
                var wd = new WINTRUST_DATA {
                    cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_DATA)),
                    dwUIChoice = 2,          // WTD_UI_NONE
                    fdwRevocationChecks = 0, // WTD_REVOKE_NONE
                    dwUnionChoice = 1,       // WTD_CHOICE_FILE
                    pFile = pFile,
                    dwStateAction = 0
                };
                int hr = WinVerifyTrust(IntPtr.Zero, ref action, ref wd);
                if (hr != 0) return false;
                return VerifySignerIdentity(path);
            } finally {
                Marshal.DestroyStructure(pFile, typeof(WINTRUST_FILE_INFO));
                Marshal.FreeHGlobal(pFile);
            }
        }

        static bool VerifySignerIdentity(string path) {
            try {
                using (var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path))) {
                    string exe = typeof(Update).Assembly.Location;
                    if (!string.IsNullOrEmpty(exe) && File.Exists(exe)) {
                        try {
                            using (var selfCert = new X509Certificate2(X509Certificate.CreateFromSignedFile(exe))) {
                                if (!string.IsNullOrEmpty(selfCert.Thumbprint) &&
                                    string.Equals(cert.Thumbprint, selfCert.Thumbprint, StringComparison.OrdinalIgnoreCase))
                                    return true;
                            }
                        } catch { }
                    }
                    string subj = cert.Subject ?? "";
                    Log.Write("update: rejected unexpected signer '" + subj + "' (" + cert.Thumbprint + ")");
                    return false;
                }
            } catch (Exception ex) {
                Log.Write("update: signer inspection failed: " + ex.Message);
                return false;
            }
        }

        static string ComputeSha256(string path) {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(path)) {
                byte[] hash = sha.ComputeHash(fs);
                var sb = new System.Text.StringBuilder(64);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        static bool Verify(string path, Release r, string expectedSha256) {
            var fi = new FileInfo(path);
            if (r.Size > 0 && fi.Length != r.Size) { Log.Write("update: " + fi.Length + " bytes, the release says " + r.Size); return false; }
            string actualSha = ComputeSha256(path);
            if (!string.Equals(actualSha, expectedSha256, StringComparison.OrdinalIgnoreCase)) {
                Log.Write("update: SHA-256 mismatch (got " + actualSha + ", expected " + expectedSha256 + ")");
                return false;
            }
            if (!VerifyAuthenticode(path)) {
                LastError = "Authenticode signature is not trusted on this PC";
                Log.Write("update: Authenticode signature check failed");
                return false;
            }
            string v = VersionOf(path);
            if (string.IsNullOrEmpty(v)) { Log.Write("update: the download has no version resource"); return false; }
            if (v != r.Tag && !v.StartsWith(r.Tag + ".", StringComparison.Ordinal)) {
                Log.Write("update: the download says " + v + ", the release says " + r.Tag);
                return false;
            }
            return true;
        }
        static string VersionOf(string path) {
            try { string v = FileVersionInfo.GetVersionInfo(path).ProductVersion; return v == null ? null : v.Trim(); } catch { return null; }
        }

        /// <summary>The version staged and ready to go in, or null when there is nothing worth offering.</summary>
        public static string Staged() {
            try {
                if (!CanReplace || !File.Exists(StagePath)) return null;
                string v = VersionOf(StagePath);
                return Newer(v, Program.Version) ? v : null;
            } catch { return null; }
        }

        // ---------- putting it in place ----------
        /// <summary>Swap the staged build in and start it. The caller exits straight after; until it does, the new
        /// process is sitting on the single-instance mutex waiting for it.</summary>
        public static bool Swap(out string error) {
            error = null;
            string exe = ExePath, stage = StagePath, old = OldPath;
            bool renamed = false, moved = false;
            try {
                if (string.IsNullOrEmpty(exe)) throw new Exception("cannot find the running executable");
                if (!File.Exists(stage)) throw new Exception("nothing staged");
                if (!VerifyAuthenticode(stage)) throw new Exception("staged update failed Authenticode verification");
                if (!Newer(VersionOf(stage), Program.Version)) throw new Exception("staged update is not newer than running version");
                try { if (File.Exists(old)) File.Delete(old); } catch { }
                // Windows will not delete a running image but it will rename one, and that is the whole trick:
                // the new build takes the name the autostart task and every shortcut already point at, and the
                // one it replaced is still on disk to go back to.
                File.Move(exe, old); renamed = true;
                File.Move(stage, exe); moved = true;
                // UseShellExecute = false is CreateProcess: the child inherits our elevated token, so its
                // requireAdministrator manifest costs no second UAC prompt, and the shell's attachment check -
                // the thing that raises SmartScreen - never runs. The file carries no mark of the web either;
                // that is stamped by browsers, not by writing a file.
                Process child = Process.Start(new ProcessStartInfo(exe, "--updated") { UseShellExecute = false, WorkingDirectory = Dir });
                // Starting is not running. A build that cannot load - blocked at image load, or simply broken -
                // can come back from CreateProcess and be gone a moment later, and the catch below would never
                // see it. There is no race to lose by waiting: the child spends its first seconds parked on the
                // single-instance mutex waiting for this process, so it is alive unless something killed it.
                if (child != null && child.WaitForExit(2000))
                    throw new Exception("the new build exited immediately (code " + child.ExitCode + ")");
                Log.Write("update: replaced " + Path.GetFileName(exe) + ", started the new build");
                return true;
            } catch (Exception ex) {
                // Back to the build we know runs. Smart App Control refusing an unsigned image it has not seen
                // before would land here, and there is nothing to be done about that from inside the process.
                error = ex.Message;
                Log.Write("update swap failed: " + ex.Message);
                try { if (moved) File.Move(exe, stage); } catch { }
                try { if (renamed) File.Move(old, exe); } catch { }
                return false;
            }
        }

        /// <summary>Remove the build we replaced. Runs on a background thread at startup: the process that put it
        /// there is a moment from exiting and still holds the file until it does.</summary>
        public static void CleanOld() {
            try {
                string old = OldPath;
                for (int i = 0; i < 20 && File.Exists(old); i++) {
                    try { File.Delete(old); } catch { Thread.Sleep(250); }
                }
                if (File.Exists(old)) Log.Write("update: " + Path.GetFileName(old) + " is still in use, leaving it");
                else Log.Write("update: removed the build we replaced");
            } catch { }
        }

        // ---------- comparing ----------
        /// <summary>True when a is a newer version than b ("1.10" &gt; "1.9"). Unparsable values are never newer.</summary>
        public static bool Newer(string a, string b) {
            Version candidate, current;
            string tag = (a ?? "").TrimStart('v', 'V');
            string running = (b ?? "").TrimStart('v', 'V');
            if (!System.Text.RegularExpressions.Regex.IsMatch(tag, @"^[0-9]+(\.[0-9]+){1,3}\z") ||
                !Version.TryParse(tag, out candidate) || !Version.TryParse(running.Split('-')[0], out current)) return false;
            return candidate > current || (candidate == current && running.Contains("-"));
        }

        /// <summary>"3 days ago", "2 hours ago", "just now" — the design's phrasing for the last check.</summary>
        public static string Ago(DateTime when) {
            if (when == DateTime.MinValue) return "never checked";
            var d = DateTime.Now - when;
            if (d.TotalMinutes < 2) return "checked just now";
            if (d.TotalHours < 1) return "checked " + (int)d.TotalMinutes + " min ago";
            if (d.TotalHours < 24) return "checked " + (int)d.TotalHours + (d.TotalHours < 2 ? " hour ago" : " hours ago");
            int days = (int)d.TotalDays;
            return "checked " + days + (days == 1 ? " day ago" : " days ago");
        }
    }
}
