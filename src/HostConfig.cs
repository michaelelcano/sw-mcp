// Host facts (docs/DESIGN.md 4.14, V1, Z14): sw-mcp.json beside sw-mcp.exe, overridden by SWMCP_* environment variables. The
// defaults name no installation and assume local storage: the project folder (where sw_session deliver puts finished parts, and
// where exports beside a delivered part and sw_render save_to may write) is Documents\sw-mcp-projects, created on first use; the
// work folder is under the user's profile and the vendor library folder inside the work folder. No file in src/ or lib/ names an
// installation's own folders: those live in its sw-mcp.json (tests/lint_paths.py checks the code). build.ps1 never writes or
// deletes sw-mcp.json; the installer (H4) or the user does.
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
        static readonly string[] Known = { "host", "project_root", "work_dir", "vendor_root" };
        // ProjectRoot ends in \.
        public static readonly string HostName, ProjectRoot, WorkDir, Source;
        // Whether ProjectRoot is the default (Documents\sw-mcp-projects), which sw_status marks "(default)".
        public static readonly bool ProjectRootIsDefault;
        // The vendor library folder (DESIGN Y1): purchased parts' CAD files by part number, read and inserted, never written.
        public static readonly string VendorRoot;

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
            string def = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), "sw-mcp-projects");
            string pr = Get(j, "project_root", "SWMCP_PROJECT_ROOT", "", from).Trim();
            ProjectRootIsDefault = pr == "";
            ProjectRoot = Dir(pr == "" ? def : pr);
            string w = Get(j, "work_dir", "SWMCP_WORK_DIR", Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile), "sw-mcp-work"), from);
            WorkDir = w.Length > 3 ? w.TrimEnd('\\') : w;
            string vr = Get(j, "vendor_root", "SWMCP_VENDOR_ROOT", Path.Combine(WorkDir, "vendor-library"), from);
            VendorRoot = vr.Length > 3 ? vr.TrimEnd('\\') : vr;
            Source = from.Count == 0 ? "defaults" : string.Join(" and ", from.ToArray());
        }

        // The variable wins over the file, the file over the default. A JSON array is joined with ';'.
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

        // The part of a path after the project root, or null when the path is not in the project folder.
        public static string ProjectRelative(string p)
        {
            if (p == null) return null;
            if (string.Equals(p, ProjectRoot.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return "";
            return p.StartsWith(ProjectRoot, StringComparison.OrdinalIgnoreCase) ? p.Substring(ProjectRoot.Length) : null;
        }

        // Whether this process sees the project root as a folder. A folder on a drive that is gone can block for a long time, so
        // the check gives up after 2 s.
        public static bool ProjectExists()
        {
            string root = ProjectRoot;
            Task<bool> t = Task.Factory.StartNew<bool>(delegate { try { return Directory.Exists(root); } catch { return false; } });
            try { return t.Wait(2000) && t.Result; } catch { return false; }
        }

        // The project root ready to write into, created when it is missing. Returns null when it is ready, else the reason it is not.
        public static string ProjectRootReady()
        {
            if (ProjectExists()) return null;
            try { Directory.CreateDirectory(ProjectRoot); return null; }
            catch (Exception e) { return "the project folder " + ProjectRoot + " (project_root) could not be created: " + e.Message; }
        }

        // One line for sw_status, server.log and sw-mcp.exe config.
        public static string Line()
        {
            string projects = "projects " + ProjectRoot + (ProjectRootIsDefault ? " (default" + (ProjectExists() ? ")" : ", created on first deliver)")
                : ProjectExists() ? "" : " (missing, created on first deliver)");
            return "host " + HostName + ", " + projects + ", work " + WorkDir + " (from " + Source + "), vendor parts " + VendorRoot;   // t23 reads "projects ..., work ... (from": new facts go after it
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
