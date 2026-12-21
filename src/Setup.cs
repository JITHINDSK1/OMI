// SPDX-License-Identifier: GPL-3.0-or-later
// OMI Setup Installer — Standalone 1-Click Installer published by JITHINDSK1
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("OMI Setup")]
[assembly: AssemblyProduct("OMI")]
[assembly: AssemblyCompany("JITHINDSK1")]
[assembly: AssemblyCopyright("Copyright (C) 2026 JITHINDSK1 - GPL-3.0-or-later")]
[assembly: AssemblyInformationalVersion("3.0.0-rc.1")]
[assembly: AssemblyVersion("3.0.0.0")]
[assembly: AssemblyFileVersion("3.0.0.0")]

namespace OmiSetup {
    public class SetupForm : Form {
        readonly ProgressBar progress;
        readonly Label lblStatus;
        readonly Label lblHeader;
        readonly Label lblSub;
        readonly Button btnClose;

        public SetupForm() {
            Text = "OMI Setup — Installer";
            Width = 480;
            Height = 280;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(22, 19, 14); // Silk Blend midnight tone
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);

            lblHeader = new Label {
                Text = "Installing OMI",
                Font = new Font("Segoe UI", 16f, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(24, 20),
                AutoSize = true
            };
            Controls.Add(lblHeader);

            lblSub = new Label {
                Text = "High-Performance Laptop Companion • Published by JITHINDSK1",
                Font = new Font("Segoe UI", 9f, FontStyle.Regular),
                ForeColor = Color.FromArgb(170, 185, 195),
                Location = new Point(26, 56),
                AutoSize = true
            };
            Controls.Add(lblSub);

            progress = new ProgressBar {
                Location = new Point(28, 105),
                Width = 408,
                Height = 22,
                Style = ProgressBarStyle.Continuous,
                Value = 10
            };
            Controls.Add(progress);

            lblStatus = new Label {
                Text = "Preparing installation...",
                ForeColor = Color.FromArgb(200, 210, 220),
                Location = new Point(26, 140),
                Width = 408,
                Height = 24
            };
            Controls.Add(lblStatus);

            btnClose = new Button {
                Text = "Close",
                Location = new Point(336, 190),
                Width = 100,
                Height = 32,
                Visible = false,
                BackColor = Color.FromArgb(40, 45, 55),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnClose.FlatAppearance.BorderColor = Color.FromArgb(80, 90, 105);
            btnClose.Click += (s, e) => Close();
            Controls.Add(btnClose);

            Shown += (s, e) => {
                var t = new Thread(RunInstall) { IsBackground = true };
                t.Start();
            };
        }

        void SetStatus(string msg, int pct) {
            if (InvokeRequired) {
                Invoke(new Action(() => SetStatus(msg, pct)));
                return;
            }
            lblStatus.Text = msg;
            progress.Value = Math.Max(0, Math.Min(100, pct));
        }

        void Finish(bool success, string msg) {
            if (InvokeRequired) {
                Invoke(new Action(() => Finish(success, msg)));
                return;
            }
            progress.Value = 100;
            lblStatus.Text = msg;
            lblStatus.ForeColor = success ? Color.FromArgb(100, 220, 130) : Color.FromArgb(255, 100, 100);
            btnClose.Visible = true;
            if (success) {
                Thread.Sleep(800);
                Close();
            }
        }

        void RunInstall() {
            try {
                // 2. Kill existing processes
                SetStatus("Stopping running OMI processes...", 40);
                StopProcesses();

                // 3. Extract OMI.exe and files to admin-protected Program Files\OMI
                SetStatus("Deploying OMI to Program Files...", 60);
                string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string installDir = Path.Combine(progFiles, "OMI");
                Directory.CreateDirectory(installDir);
                ApplyAdminOnlyWriteAcl(installDir);

                string progData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "OMI");
                Directory.CreateDirectory(progData);
                ApplyAdminOnlyWriteAcl(progData);

                // Migrate config files from legacy %LOCALAPPDATA%\Programs\OMI
                string oldInstallDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "OMI");
                MigrateLegacyConfig(oldInstallDir, progData);

                string targetExe = Path.Combine(installDir, "OMI.exe");
                ExtractResource("OMI.exe", targetExe);
                ExtractResource("uninstall.cmd", Path.Combine(installDir, "uninstall.cmd"));
                // Leave legacy files available for rollback.

                // 4. Create Shortcuts
                SetStatus("Creating shortcuts...", 80);
                CreateShortcuts(targetExe, installDir);
                // Preserve existing tasks. New logon tasks require the Settings toggle.

                // 5. Launch
                SetStatus("Launching OMI...", 95);
                Process.Start(new ProcessStartInfo(targetExe) { WorkingDirectory = installDir, UseShellExecute = true });

                Finish(true, "Installation completed successfully! OMI is running in your tray.");
            } catch (Exception ex) {
                Finish(false, "Setup failed: " + ex.Message);
            }
        }

        static void StopProcesses() {
            // Give the host a chance to restore OEM cooling and release its devices.
            foreach (string name in new[] { "OMI", "Ohman" }) {
                foreach (var process in Process.GetProcessesByName(name)) using (process) {
                    try {
                        using (var signal = EventWaitHandle.OpenExisting(name + "_Exit")) signal.Set();
                    } catch (WaitHandleCannotBeOpenedException) { }
                    if (!process.WaitForExit(10000))
                        throw new InvalidOperationException("Exit " + name + " from its tray menu before installing.");
                }
            }
        }

        static void ExtractResource(string name, string targetPath) {
            var asm = Assembly.GetExecutingAssembly();
            using (var st = asm.GetManifestResourceStream(name)) {
                if (st == null) throw new InvalidDataException("Missing embedded payload " + name);
                // Never truncate an existing file through a link or trust a loose sidecar.
                string temp = targetPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try {
                    using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write)) st.CopyTo(fs);
                    if (File.Exists(targetPath)) {
                        if ((File.GetAttributes(targetPath) & FileAttributes.ReparsePoint) != 0)
                            throw new InvalidOperationException("Refusing linked target " + targetPath);
                        File.Replace(temp, targetPath, null);
                    } else File.Move(temp, targetPath);
                } finally {
                    if (File.Exists(temp)) File.Delete(temp);
                }
            }
        }

        static void CreateShortcuts(string targetExe, string workingDir) {
            try {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                dynamic shell = Activator.CreateInstance(shellType);

                // Desktop shortcut
                string desk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "OMI.lnk");
                dynamic sc1 = shell.CreateShortcut(desk);
                sc1.TargetPath = targetExe;
                sc1.WorkingDirectory = workingDir;
                sc1.Description = "OMI Hardware Control • JITHINDSK1";
                sc1.Save();

                // Start Menu shortcut
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string startMenu = Path.Combine(appData, @"Microsoft\Windows\Start Menu\Programs\OMI.lnk");
                dynamic sc2 = shell.CreateShortcut(startMenu);
                sc2.TargetPath = targetExe;
                sc2.WorkingDirectory = workingDir;
                sc2.Description = "OMI Hardware Control • JITHINDSK1";
                sc2.Save();
            } catch { }
        }

        static void ApplyAdminOnlyWriteAcl(string dir) {
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Cannot install through a linked directory.");
            var ds = new System.Security.AccessControl.DirectorySecurity();
            ds.SetAccessRuleProtection(true, false);
            var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
            var owner = Directory.GetAccessControl(dir).GetOwner(typeof(SecurityIdentifier));
            if (!owner.Equals(admins) && !owner.Equals(system) && !owner.Equals(WindowsIdentity.GetCurrent().User))
                throw new UnauthorizedAccessException("Unexpected owner of installation directory.");
            var flags = System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit;
            ds.ResetAccessRule(new System.Security.AccessControl.FileSystemAccessRule(admins, System.Security.AccessControl.FileSystemRights.FullControl, flags, System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
            ds.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(system, System.Security.AccessControl.FileSystemRights.FullControl, flags, System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
            ds.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(users, System.Security.AccessControl.FileSystemRights.ReadAndExecute, flags, System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
            Directory.SetAccessControl(dir, ds);
        }

        static void MigrateLegacyConfig(string oldDir, string newDir) {
            try {
                if (!Directory.Exists(oldDir)) return;
                string[] files = { "omi.state", "profiles.json", "lighting_presets.json" };
                foreach (string f in files) {
                    string src = Path.Combine(oldDir, f);
                    string dst = Path.Combine(newDir, f);
                    if (File.Exists(src) && !File.Exists(dst)) File.Copy(src, dst, false);
                }
            } catch { }
        }


    }

    static class Program {
        [STAThread]
        static void Main(string[] args) {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm());
        }
    }
}
