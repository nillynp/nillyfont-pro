using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Windows.Forms;
using NillyShellAI;
using NillyHub;

namespace NillyFontPro
{
    internal sealed class FontProfile : IDisposable
    {
        private readonly FileStream _lease;
        private readonly string _owner = "";
        private bool _unreadable;
        internal bool ReloadProfile { get; private set; }

        internal void EndSession() { ReloadProfile = true; }

        internal bool Member
        {
            get
            {
                if (_owner == "" || _lease == null || !AccountScope.CanPersist || _owner != AccountScope.Key) return false;
                string current;
                return HubIdentity.Load(out current) != "" && current == _owner;
            }
        }

        private string ThemePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NillyHub", "profiles", _owner, "suite.theme"); }
        }

        internal void ChangeTheme()
        {
            Options.Dark = !Options.Dark;
            if (!Member) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ThemePath));
                WriteAtomic(ThemePath, Encoding.ASCII.GetBytes(Options.Dark ? "dark" : "light"));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void WriteAtomic(string file, byte[] data)
        {
            string tmp = Path.Combine(Path.GetDirectoryName(file), Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllBytes(tmp, data);
                if (File.Exists(file)) File.Replace(tmp, file, null);
                else File.Move(tmp, file);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }

        private byte[] Entropy(string path)
        {
            return Encoding.UTF8.GetBytes("NillyFontPro|" + _owner + "|" + Path.GetFileName(path));
        }

        private void WritePrivate(string path, byte[] plain)
        {
            try
            {
                if (!Member) throw new UnauthorizedAccessException();
                WriteAtomic(path, ProtectedData.Protect(plain, Entropy(path), DataProtectionScope.CurrentUser));
            }
            finally { Array.Clear(plain, 0, plain.Length); }
        }

        private byte[] ReadPrivate(string path)
        {
            if (!Member) throw new UnauthorizedAccessException();
            return ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy(path), DataProtectionScope.CurrentUser);
        }

        internal string SettingsPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NillyFontPro", "profiles", _owner, "settings.bin"); }
        }

        internal sealed class Preferences
        {
            internal bool Dark = true;
            internal bool GreekOnly = false;
            internal bool Bold = false;
            internal bool Italic = false;
            internal bool CompareMode = false;
            internal float SampleSize = 22f;
            internal string CompareA = "Segoe UI";
            internal string CompareB = "Georgia";
            internal string Specimen = "Χρωμοδομή · Nilly graphics — ΑΒΓΔΕΖΗΘ αβγδεζηθ 0123456789";
        }

        internal readonly Preferences Options;

        internal FontProfile()
        {
            try { _lease = AccountScope.Open(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (_lease != null && AccountScope.CanPersist) _owner = AccountScope.Key;
            Options = new Preferences();
            if (!Member) { _owner = ""; return; }

            try
            {
                if (File.Exists(ThemePath)) Options.Dark = File.ReadAllText(ThemePath).Trim() != "light";
                if (!File.Exists(SettingsPath)) return;
                byte[] b = ReadPrivate(SettingsPath);
                try
                {
                    using (var ms = new MemoryStream(b))
                    using (var br = new BinaryReader(ms, Encoding.UTF8))
                    {
                        if (b.Length < 4 || br.ReadByte() != 1) { _unreadable = true; return; }
                        byte flags = br.ReadByte();
                        Options.GreekOnly = (flags & 1) != 0;
                        Options.Bold = (flags & 2) != 0;
                        Options.Italic = (flags & 4) != 0;
                        Options.CompareMode = (flags & 8) != 0;
                        int sz = br.ReadByte();
                        if (sz >= 12 && sz <= 44) Options.SampleSize = sz;
                        string a = br.ReadString();
                        string cb = br.ReadString();
                        string sp = br.ReadString();
                        if (!string.IsNullOrEmpty(a) && a.Length <= 128) Options.CompareA = a;
                        if (!string.IsNullOrEmpty(cb) && cb.Length <= 128) Options.CompareB = cb;
                        if (sp != null && sp.Length <= 512) Options.Specimen = sp;
                    }
                }
                finally { Array.Clear(b, 0, b.Length); }
            }
            catch (IOException) { _unreadable = true; }
            catch (UnauthorizedAccessException) { _unreadable = true; }
            catch (CryptographicException) { _unreadable = true; }
        }

        internal bool SaveSettings()
        {
            if (!Member || _unreadable) return false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
                using (var ms = new MemoryStream())
                using (var bw = new BinaryWriter(ms, Encoding.UTF8))
                {
                    bw.Write((byte)1);
                    byte flags = 0;
                    if (Options.GreekOnly) flags |= 1;
                    if (Options.Bold) flags |= 2;
                    if (Options.Italic) flags |= 4;
                    if (Options.CompareMode) flags |= 8;
                    bw.Write(flags);
                    bw.Write((byte)Math.Max(12, Math.Min(44, (int)Math.Round(Options.SampleSize))));
                    string a = Options.CompareA ?? "Segoe UI"; if (a.Length > 128) a = a.Substring(0, 128);
                    string cb = Options.CompareB ?? "Georgia"; if (cb.Length > 128) cb = cb.Substring(0, 128);
                    string sp = Options.Specimen ?? ""; if (sp.Length > 512) sp = sp.Substring(0, 512);
                    bw.Write(a);
                    bw.Write(cb);
                    bw.Write(sp);
                    bw.Flush();
                    WritePrivate(SettingsPath, ms.ToArray());
                }
                return true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (CryptographicException) { }
            return false;
        }

        public void Dispose() { if (_lease != null) _lease.Dispose(); }

        internal void ManageAccount(Form owner)
        {
            if (Member && !SaveSettings())
            {
                MessageBox.Show(owner, "Δεν αποθηκεύτηκαν οι ρυθμίσεις.", "NillyFont Pro");
            }
            if (_lease == null)
            {
                MessageBox.Show(owner, "Ο λογαριασμός δεν είναι διαθέσιμος. Άνοιξε ξανά την εφαρμογή αφού κλείσεις το παράθυρο σύνδεσης της σουίτας.", "NillyFont Pro");
                return;
            }
            bool available = false;
            try
            {
                available = AccountScope.Change(_lease, delegate
                {
                    using (var dialog = new AccountDialog(Options.Dark, 1f, HubIdentity.Load(), delegate(string value, string scope)
                    {
                        if (value == "") HubIdentity.Forget(); else HubIdentity.Remember(value, scope);
                    }, HubIdentity.Post)) dialog.ShowDialog(owner);
                    return true;
                });
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            string next;
            HubIdentity.Load(out next);
            if (next != _owner || (next != "" && !Member))
            {
                ReloadProfile = true;
                return;
            }
            if (!available)
                MessageBox.Show(owner, "Κλείσε τις άλλες εφαρμογές της σουίτας που χρησιμοποιούν τον λογαριασμό και δοκίμασε ξανά.", "NillyFont Pro");
        }
    }
}
