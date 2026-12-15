// Host facts (docs/DESIGN.md 4.14, V1, Z14): sw-mcp.json beside sw-mcp.exe, overridden by SWMCP_* environment variables. The
// defaults name no installation: no engineering share (deliver, exports into a delivered part's project folder and sw_render save_to
// outside the work folder are refused until share_root is set), no client machine's path for it, the work folder under the user's
// profile and the vendor library folder inside the work folder. No file in src/ or lib/ names a drive letter or a client path: an
// installation's own values live in its sw-mcp.json (tests/lint_paths.py checks the code).
// build.ps1 never writes or deletes sw-mcp.json; the installer (H4) or the user does.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace SwMcp
{
    public static class HostConfig
    {
        static readonly string[] Known = { "host", "share_root", "share_aliases", "share_on_mac", "work_dir", "vendor_root" };
        // ShareRoot ends in \ ("" when no share is configured); ShareOnMac ends in / ("" when none is configured, and unused without
        // a share).
        public static readonly string HostName, ShareRoot, ShareOnMac, WorkDir, Source;
        // The vendor library folder (DESIGN Y1): purchased parts' CAD files by part number, read and inserted, never written.
        public static readonly string VendorRoot;
        public static readonly string[] ShareAliases;
        // share_aliases was given with no share_root: the aliases have nothing to stand for, so they are left out (Line says so).
        static readonly bool AliasesIgnored;

        // An unknown key or an unreadable file throws here; Program.Main reads Line() first and stops naming the file.
        static HostConfig()
        {
            string f = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sw-mcp.json");
            Dictionary<string, object> j = new Dictionary<string, object>();
            List<string> from = new List<string>();
            if (File.Exists(f))
            {
                try { j = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(f)) ?? j; }
                catch (Exception e) { throw new Exception(f + " could not be read: " + e.Message); }
                foreach (string k in j.Keys) if (Array.IndexOf(Known, k) < 0) throw new Exception(f + ": unknown key '" + k + "' (known: " + string.Join(", ", Known) + ")");
                from.Add(f);
            }
            HostName = Get(j, "host", "SWMCP_HOST", System.Environment.MachineName, from);
            string sr = Get(j, "share_root", "SWMCP_SHARE_ROOT", "", from).Trim();
            ShareRoot = sr == "" ? "" : Dir(sr);
            string mac = Get(j, "share_on_mac", "SWMCP_SHARE_MAC", "", from).Trim();
            ShareOnMac = mac == "" ? "" : mac.EndsWith("/") ? mac : mac + "/";
            string w = Get(j, "work_dir", "SWMCP_WORK_DIR", Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile), "sw-mcp-work"), from);
            WorkDir = w.Length > 3 ? w.TrimEnd('\\') : w;
            string vr = Get(j, "vendor_root", "SWMCP_VENDOR_ROOT", Path.Combine(WorkDir, "vendor-library"), from);
            VendorRoot = vr.Length > 3 ? vr.TrimEnd('\\') : vr;
            List<string> al = new List<string>();
            foreach (string a in Get(j, "share_aliases", "SWMCP_SHARE_ALIASES", "", from).Split(';'))
            {
                if (a.Trim() == "") continue;
                if (ShareRoot == "") { AliasesIgnored = true; continue; }   // with no root, Canonical would turn a path into a relative one
                if (!string.Equals(Dir(a.Trim()), ShareRoot, StringComparison.OrdinalIgnoreCase)) al.Add(Dir(a.Trim()));
            }
            ShareAliases = al.ToArray();
            Source = from.Count == 0 ? "defaults" : string.Join(" and ", from.ToArray());
        }

        // The variable wins over the file, the file over the default. A JSON array (share_aliases) is joined with ';'.
        static string Get(Dictionary<string, object> j, string key, string env, string def, List<string> from)
        {
            string e = System.Environment.GetEnvironmentVariable(env); object v;
            if (!string.IsNullOrEmpty(e)) { if (!from.Contains(env)) from.Add(env); return System.Environment.ExpandEnvironmentVariables(e); }
            if (!j.TryGetValue(key, out v) || v == null) return def;
            string s;
            if (v is string) s = (string)v;
            else if (v is IEnumerable)
            {
                List<string> parts = new List<string>();
                foreach (object o in (IEnumerable)v) if (o != null) parts.Add(o.ToString());
                s = string.Join(";", parts.ToArray());
            }
            else s = v.ToString();
            return System.Environment.ExpandEnvironmentVariables(s);
        }

        static string Dir(string p) { return p.EndsWith("\\") ? p : p + "\\"; }

        // Whether an engineering share is configured (share_root). Without one, deliver, a bare export file name and sw_render save_to
        // outside the work folder are refused with NoShareRefusal; everything else works as before.
        public static bool HasShare { get { return ShareRoot != ""; } }

        // Whether results can print a file's path on the client machine (share_on_mac, with a share).
        public static bool HasMacPath { get { return ShareRoot != "" && ShareOnMac != ""; } }

        // The refusal when an action needs the share and none is configured: one sentence with what needs it, how to set it, and that
        // nothing was written. what is the sentence's subject, such as "deliver".
        public static string NoShareRefusal(string what)
        {
            return what + " needs the engineering share, and none is configured (set share_root in sw-mcp.json beside sw-mcp.exe, or SWMCP_SHARE_ROOT, to its drive letter or UNC path), so nothing was written.";
        }

        // The share root for a message, with its path on the client machine when that is known: "<root> (<mac> on the Mac)" or "<root>".
        public static string ShareWithMac { get { return ShareRoot + (HasMacPath ? " (" + ShareOnMac + " on the Mac)" : ""); } }

        // A path on the share as the client machine sees it, or "" when there is none (no share, no share_on_mac, or a path that is
        // not on the share).
        public static string MacPath(string winPath)
        {
            if (!HasMacPath) return "";
            string rel = ShareRelative(winPath);
            return rel == null ? "" : ShareOnMac + rel.Replace('\\', '/');
        }

        // " (on the Mac: <path>)" for a file on the share when its client machine's path is known, else "": what result lines append.
        public static string MacNote(string winPath)
        {
            string m = MacPath(winPath);
            return m == "" ? "" : " (on the Mac: " + m + ")";
        }

        // A path by one of the share's other spellings (an alias such as its UNC path) rewritten to start with ShareRoot. Any other
        // path is returned as it is, and every path when no share is configured (there are no aliases then).
        public static string Canonical(string p)
        {
            if (string.IsNullOrEmpty(p) || ShareRoot == "") return p;
            foreach (string a in ShareAliases)
            {
                if (p.StartsWith(a, StringComparison.OrdinalIgnoreCase)) return ShareRoot + p.Substring(a.Length);
                if (string.Equals(p, a.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return ShareRoot;
            }
            return p;
        }

        // The part of a path after the share root (by any spelling), or null when the path is not on the share or no share is
        // configured.
        public static string ShareRelative(string p)
        {
            if (ShareRoot == "") return null;
            p = Canonical(p);
            if (p == null) return null;
            if (string.Equals(p, ShareRoot.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return "";
            return p.StartsWith(ShareRoot, StringComparison.OrdinalIgnoreCase) ? p.Substring(ShareRoot.Length) : null;
        }

        // Whether this process sees the share root as a folder; false when none is configured. A disconnected drive or UNC root can
        // block for the SMB timeout, so the check gives up after 2 s and counts that as not reachable.
        public static bool ShareReachable()
        {
            string root = ShareRoot;
            if (root == "") return false;
            Task<bool> t = Task.Factory.StartNew<bool>(delegate { try { return Directory.Exists(root); } catch { return false; } });
            try { return t.Wait(2000) && t.Result; } catch { return false; }
        }

        // One line for sw_status, server.log and sw-mcp.exe config.
        public static string Line()
        {
            string share = ShareRoot == "" ? "share: none configured" + (AliasesIgnored ? " (share_aliases ignored without share_root)" : "")
                : "share " + ShareRoot + (ShareReachable() ? "" : " (NOT REACHABLE from this process)") + (ShareAliases.Length > 0 ? " (also " + string.Join(", ", ShareAliases) + ")" : "");
            return "host " + HostName + ", " + share + ", work " + WorkDir + " (from " + Source + "), vendor parts " + VendorRoot;   // t23 reads "share ..., work ... (from": new facts go after it
        }

        // One more source file for every sw_exec script (src/Exec.cs CompileScript): a script runs inside SOLIDWORKS and cannot see
        // this class, so the host settings the library needs are compiled into it as text. It implements the partial method
        // lib/Vendor.cs declares; its #line name keeps it among the library's files in a compile error.
        public static string ScriptFacts()
        {
            return "#line 1 \"lib/HostFacts.cs\"\nnamespace SwLib { public static partial class Vendor { static partial void HostFacts(ref string vendorRoot, ref string workDir) { vendorRoot = @\"" +
                VendorRoot.Replace("\"", "\"\"") + "\"; workDir = @\"" + WorkDir.Replace("\"", "\"\"") + "\"; } } }\n";
        }
    }
}

namespace SwLib
{
    // The same host settings for the library as sw-mcp.exe itself runs it (sw_inspect, the deliver refusal): lib/Vendor.cs.
    public static partial class Vendor
    {
        static partial void HostFacts(ref string vendorRoot, ref string workDir) { vendorRoot = SwMcp.HostConfig.VendorRoot; workDir = SwMcp.HostConfig.WorkDir; }
    }
}
