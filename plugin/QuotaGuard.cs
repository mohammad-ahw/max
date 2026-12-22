// o:\OpenCode\AntiGravity\quota-guard\plugin\QuotaGuard.cs
// اپ دسکتاپ ادمین و سینی سیستم «مکث» با طراحی مینیمال و همگام‌سازی گوگل درایو.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;
using DrawingColor = System.Drawing.Color;

namespace QuotaGuard
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // Enable TLS 1.2 for Google Apps Script HTTPS endpoints on .NET 4.x
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls; } catch { }

            bool showOnStart = false;
            if (args != null)
            {
                foreach (string a in args)
                {
                    if (string.Equals(a, "--show", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(a, "/show", StringComparison.OrdinalIgnoreCase))
                    {
                        showOnStart = true;
                    }
                }
            }

            bool created;
            using (var mutex = new Mutex(true, "Local\\QuotaGuardSingle", out created))
            {
                if (!created)
                {
                    SignalExistingShow();
                    return;
                }
                var app = new Application();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    try
                    {
                        string exText = e.ExceptionObject != null ? e.ExceptionObject.ToString() : "Unknown unhandled exception";
                        File.AppendAllText(System.IO.Path.Combine(DataStore.StateDir, "app.log"), DateTimeOffset.Now.ToString("o") + " [Unhandled] " + exText + Environment.NewLine);
                    }
                    catch { }
                };
                app.DispatcherUnhandledException += delegate(object sender, DispatcherUnhandledExceptionEventArgs e)
                {
                    try { File.AppendAllText(System.IO.Path.Combine(DataStore.StateDir, "app.log"), DateTimeOffset.Now.ToString("o") + " " + e.Exception.ToString() + Environment.NewLine); } catch { }
                    e.Handled = true;
                };
                app.Startup += delegate { new Guard(app, showOnStart); };
                app.Run();
            }
        }

        static void SignalExistingShow()
        {
            try
            {
                using (var pipe = new NamedPipeClientStream(".", "QuotaGuardAlert", PipeDirection.Out))
                {
                    pipe.Connect(600);
                    byte[] bytes = Encoding.UTF8.GetBytes("{\"type\":\"show_dashboard\"}");
                    pipe.Write(bytes, 0, bytes.Length);
                    pipe.Flush();
                }
            }
            catch { }
        }
    }

    sealed class GuardConfig
    {
        public string userName = "";
        public string machineId = Environment.MachineName;
        public string workEmail = "";
        public string adminAccountsFilter = "";
        public const string DefaultSyncUrl = "https://script.google.com/macros/s/AKfycbyTzsysg3NkbrQWu6wRePv_t5-TfuVPIoRi6jFVUIIc1_zXiBXok54AlOQoh74BWzZitg/exec";
        public string syncUrl = DefaultSyncUrl;
        public bool adminUnlocked = false;
        public bool adminNotifyOthers = false;
        public string adminKey = "";
        public bool strictMode = false;
        public string mutedUntil = "";
        public bool showPopups = true;
        public long warnTokens = 350000;
        public long stopTokens = 700000;
        public long warnSizeKB = 2048;
        public long stopSizeKB = 4096;
        public int warnSteps = 220;
        public int browseLimit = 5;
        public long heavySearchKB = 20;
        public int visionLimit = 4;
        public long bigOutputKB = 350;
        public int pasteChars = 60000;
        public long dailyBudgetTokens = 0;
        public bool warnHeavyModel = true;
        public bool warnModelSwitch = true;
        public bool warnOrchestrator = true;
    }

    sealed class ConversationInfo
    {
        public string FilePath;
        public string UserName;
        public string MachineId;
        public string AccountEmail;
        public string Client;
        public string ConversationId;
        public string ChatTitle;
        public string LastModel;
        public bool IsHeavy;
        public long LastTokens;
        public long TotalBurnTokens;
        public long HeavyBurnTokens;
        public long LastSeenSize;
        public long EffectiveTokens { get { return TotalBurnTokens > 0 ? TotalBurnTokens : LastTokens; } }
        public int Steps;
        public int BrowseCount;
        public int VisionCount;
        public int CmdCount;
        public long FileReadKB;
        public int McpCount;
        public int SubagentCount;
        public long CacheCreateTokens;
        public string BurnReason;
        public string PromptHint;
        public string Suggestion;
        public DateTimeOffset UpdatedAt;
        public bool IsRemote;
        public bool IsIde;
        public bool MutedChat;
    }

    sealed class AlertPayload
    {
        public string ConversationId = "";
        public string ChatTitle = "";
        public string Model = "";
        public string Headline = "";
        public string Text = "";
        public string Tone = "amber";
        public string Tag = "مصرف بالا";
        public string Suggestion = "";
        public string ActionLabel = "کپی پرامپت خلاصه‌سازی";
        public string ActionPrompt = DataStore.HandoffPrompt;
        public string PressureLevel = "high";
        public int PressurePercent = 70;
        public bool StrictMode = false;
    }

    sealed class HistoryItem
    {
        public DateTimeOffset Timestamp;
        public string UserName;
        public string MachineId;
        public string ConversationId;
        public string ChatTitle;
        public string Model;
        public long Tokens;
        public long SizeBytes;
        public int Steps;
        public string Severity;
        public string BurnReason;
        public string PromptHint;
        public string Suggestion;
        public List<string> Lines = new List<string>();
    }

    sealed class TeamUserSummary
    {
        public string UserKey;
        public string UserName;
        public string MachineId;
        public long TotalTokens;
        public long HeavyTokens;
        public int TotalSteps;
        public int ConversationCount;
        public int AlertCount;
        public int CmdCount;
        public long FileReadKB;
        public int McpCount;
        public int SubagentCount;
        public double SharePercent;
        public string LastModel;
        public Dictionary<string, long> DailyUsage = new Dictionary<string, long>(StringComparer.Ordinal);
        public Dictionary<int, long> TodayHourly = new Dictionary<int, long>();
        public string TodayHourlyDate = "";
        public DateTimeOffset LastSeen;
        public bool Uninstalled;
        public bool UninstallDismissed;
        public DateTimeOffset UninstalledAt;
    }

    sealed class TeamSummary
    {
        public DateTimeOffset GeneratedAt;
        public long GrandTotalTokens;
        public long GrandHeavyTokens;
        public int GrandAlerts;
        public List<TeamUserSummary> Users = new List<TeamUserSummary>();
        public List<ConversationInfo> Conversations = new List<ConversationInfo>();
        public List<HistoryItem> Alerts = new List<HistoryItem>();
    }

    static class DataStore
    {
        public const string HandoffPrompt = "نتیجه کار، تصمیم‌های گرفته‌شده، فایل‌های تغییریافته و قدم بعدی را در ۵ خط خلاصه کن تا با آن یک چت تازه باز کنم.";
        static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        static readonly object JsonSync = new object();
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
        static readonly object ConvCacheLock = new object();
        static readonly Dictionary<string, KeyValuePair<DateTime, ConversationInfo>> ConvFileCache = new Dictionary<string, KeyValuePair<DateTime, ConversationInfo>>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, string> ChatTitleCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static readonly object FileCacheLock = new object();
        static DateTime cachedTeamMtime = DateTime.MinValue;
        static TeamSummary cachedTeamSummary;
        static DateTime cachedDailyMtime = DateTime.MinValue;
        static Dictionary<string, long> cachedDailyBurn;
        static DateTime cachedHourlyMtime = DateTime.MinValue;
        static string cachedHourlyDate = "";
        static Dictionary<int, long> cachedTodayHourly;
        static FontFamily cachedFont;

        public static FontFamily AppFont
        {
            get
            {
                if (cachedFont != null) return cachedFont;
                try
                {
                    string fontDir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fonts") + "\\";
                    if (Directory.Exists(fontDir))
                    {
                        foreach (FontFamily ff in Fonts.GetFontFamilies(fontDir))
                        {
                            cachedFont = ff;
                            return cachedFont;
                        }
                    }
                }
                catch { }
                cachedFont = new FontFamily("Segoe UI");
                return cachedFont;
            }
        }

        static bool LooksCorruptedTitle(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return true;
            int qCount = 0;
            int meaningful = 0;
            foreach (char ch in s)
            {
                if (ch == '?' || ch == '\uFFFD') qCount++;
                else if (char.IsLetterOrDigit(ch)) meaningful++;
            }
            return qCount > 0 && meaningful == 0;
        }

        public static string ResolveChatTitle(string conversationId, string existing)
        {
            string trimmed = (existing ?? "").Trim();
            bool existingCorrupt = LooksCorruptedTitle(trimmed);
            if (!existingCorrupt && !string.IsNullOrWhiteSpace(trimmed)) return trimmed;
            if (!string.IsNullOrWhiteSpace(conversationId))
            {
                lock (ConvCacheLock)
                {
                    string cached;
                    if (ChatTitleCache.TryGetValue(conversationId, out cached)) return cached;
                }
                try
                {
                    string ann = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                        ".gemini", "antigravity", "annotations", conversationId + ".pbtxt");
                    if (File.Exists(ann))
                    {
                        string raw = File.ReadAllText(ann, Utf8NoBom);
                        var m = System.Text.RegularExpressions.Regex.Match(raw, "title:\"((?:\\\\.|[^\"\\\\])*)\"");
                        if (m.Success)
                        {
                            string recovered = m.Groups[1].Value.Replace("\\\"", "\"").Replace("\\\\", "\\").Trim();
                            if (!string.IsNullOrWhiteSpace(recovered))
                            {
                                lock (ConvCacheLock) { ChatTitleCache[conversationId] = recovered; }
                                return recovered;
                            }
                        }
                    }
                }
                catch { }
                lock (ConvCacheLock) { ChatTitleCache[conversationId] = existingCorrupt ? "" : trimmed; }
            }
            return existingCorrupt ? "" : trimmed;
        }

        public static string StateDir
        {
            get
            {
                string env = Environment.GetEnvironmentVariable("PLUGIN_DATA");
                string dir;
                if (!string.IsNullOrWhiteSpace(env))
                {
                    dir = env;
                }
                else
                {
                    string agRoot = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                        ".gemini", "antigravity");
                    dir = Directory.Exists(agRoot)
                        ? System.IO.Path.Combine(agRoot, "plugin_data", "quota-guard")
                        : System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "state");
                }
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string ConfigPath { get { return System.IO.Path.Combine(StateDir, "config.json"); } }
        public static string HistoryPath { get { return System.IO.Path.Combine(StateDir, "history.jsonl"); } }
        public static string TeamCachePath { get { return System.IO.Path.Combine(StateDir, "team_cache.json"); } }
        public static string StrictFlagPath { get { return System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "strict.flag"); } }

        public static GuardConfig LoadConfig()
        {
            var cfg = new GuardConfig();
            try
            {
                if (File.Exists(ConfigPath))
                {
                    string raw = File.ReadAllText(ConfigPath, Utf8NoBom);
                    var dict = TryParseJson(raw);
                    if (dict != null)
                    {
                        cfg.userName = GetStr(dict, "userName", cfg.userName);
                        cfg.machineId = GetStr(dict, "machineId", cfg.machineId);
                        cfg.workEmail = GetStr(dict, "workEmail", cfg.workEmail);
                        cfg.adminAccountsFilter = GetStr(dict, "adminAccountsFilter", cfg.adminAccountsFilter);
                        string loadedSync = GetStr(dict, "syncUrl", cfg.syncUrl);
                        cfg.syncUrl = string.IsNullOrWhiteSpace(loadedSync) ? GuardConfig.DefaultSyncUrl : loadedSync;
                        cfg.adminUnlocked = GetBool(dict, "adminUnlocked", cfg.adminUnlocked);
                        cfg.adminNotifyOthers = GetBool(dict, "adminNotifyOthers", cfg.adminNotifyOthers);
                        cfg.adminKey = GetStr(dict, "adminKey", cfg.adminKey);
                        cfg.strictMode = GetBool(dict, "strictMode", cfg.strictMode);
                        cfg.mutedUntil = GetStr(dict, "mutedUntil", cfg.mutedUntil);
                        cfg.showPopups = GetBool(dict, "showPopups", cfg.showPopups);
                        cfg.warnTokens = GetLong(dict, "warnTokens", cfg.warnTokens);
                        cfg.stopTokens = GetLong(dict, "stopTokens", cfg.stopTokens);
                        cfg.warnSizeKB = GetLong(dict, "warnSizeKB", cfg.warnSizeKB);
                        cfg.stopSizeKB = GetLong(dict, "stopSizeKB", cfg.stopSizeKB);
                        cfg.warnSteps = GetInt(dict, "warnSteps", cfg.warnSteps);
                        cfg.browseLimit = GetInt(dict, "browseLimit", cfg.browseLimit);
                        cfg.heavySearchKB = GetLong(dict, "heavySearchKB", cfg.heavySearchKB);
                        cfg.visionLimit = GetInt(dict, "visionLimit", cfg.visionLimit);
                        cfg.bigOutputKB = GetLong(dict, "bigOutputKB", cfg.bigOutputKB);
                        cfg.pasteChars = GetInt(dict, "pasteChars", cfg.pasteChars);
                        cfg.dailyBudgetTokens = GetLong(dict, "dailyBudgetTokens", cfg.dailyBudgetTokens);
                        cfg.warnHeavyModel = GetBool(dict, "warnHeavyModel", cfg.warnHeavyModel);
                        cfg.warnModelSwitch = GetBool(dict, "warnModelSwitch", cfg.warnModelSwitch);
                        cfg.warnOrchestrator = GetBool(dict, "warnOrchestrator", cfg.warnOrchestrator);
                    }
                }
                if (File.Exists(StrictFlagPath)) cfg.strictMode = true;
            }
            catch { }
            return cfg;
        }

        public static void SaveConfig(GuardConfig cfg)
        {
            try
            {
                var dict = new Dictionary<string, object>
                {
                    { "userName", cfg.userName ?? "" },
                    { "machineId", string.IsNullOrWhiteSpace(cfg.machineId) ? Environment.MachineName : cfg.machineId },
                    { "workEmail", cfg.workEmail ?? "" },
                    { "adminAccountsFilter", cfg.adminAccountsFilter ?? "" },
                    { "syncUrl", cfg.syncUrl ?? "" },
                    { "adminUnlocked", cfg.adminUnlocked },
                    { "adminNotifyOthers", cfg.adminNotifyOthers },
                    { "adminKey", cfg.adminKey ?? "" },
                    { "strictMode", cfg.strictMode },
                    { "mutedUntil", cfg.mutedUntil ?? "" },
                    { "showPopups", cfg.showPopups },
                    { "warnTokens", cfg.warnTokens },
                    { "stopTokens", cfg.stopTokens },
                    { "warnSizeKB", cfg.warnSizeKB },
                    { "stopSizeKB", cfg.stopSizeKB },
                    { "warnSteps", cfg.warnSteps },
                    { "browseLimit", cfg.browseLimit },
                    { "heavySearchKB", cfg.heavySearchKB },
                    { "visionLimit", cfg.visionLimit },
                    { "bigOutputKB", cfg.bigOutputKB },
                    { "pasteChars", cfg.pasteChars },
                    { "dailyBudgetTokens", cfg.dailyBudgetTokens },
                    { "warnHeavyModel", cfg.warnHeavyModel },
                    { "warnModelSwitch", cfg.warnModelSwitch },
                    { "warnOrchestrator", cfg.warnOrchestrator }
                };
                string tmp = ConfigPath + ".tmp";
                File.WriteAllText(tmp, Serialize(dict), Utf8NoBom);
                if (File.Exists(ConfigPath)) File.Replace(tmp, ConfigPath, null);
                else File.Move(tmp, ConfigPath);

                if (cfg.strictMode) File.WriteAllText(StrictFlagPath, "1", Utf8NoBom);
                else if (File.Exists(StrictFlagPath)) File.Delete(StrictFlagPath);
            }
            catch { }
        }

        static string cachedActiveEmail = "";
        static DateTime cachedActiveEmailAt = DateTime.MinValue;

        public static string GetActiveAntigravityEmail()
        {
            if ((DateTime.UtcNow - cachedActiveEmailAt).TotalSeconds < 5.0)
                return cachedActiveEmail;
            cachedActiveEmailAt = DateTime.UtcNow;
            try
            {
                string path = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Antigravity", "app_storage.json");
                if (File.Exists(path))
                {
                    string raw = File.ReadAllText(path, Utf8NoBom);
                    var d = TryParseJson(raw);
                    if (d != null)
                    {
                        string email = GetStr(d, "agy.onboarding.lastLoginUsername", "").Trim();
                        cachedActiveEmail = email;
                        return email;
                    }
                }
            }
            catch { }
            cachedActiveEmail = "";
            return "";
        }

        public static bool IsClaudeHookInstalled()
        {
            try
            {
                string path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");
                if (!File.Exists(path)) return false;
                string raw = File.ReadAllText(path, Utf8NoBom);
                return raw.IndexOf("QuotaGuardHook.exe", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return false; }
        }

        public static bool ToggleClaudeHook(bool enable)
        {
            try
            {
                string claudeDir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
                if (!Directory.Exists(claudeDir)) Directory.CreateDirectory(claudeDir);
                string path = System.IO.Path.Combine(claudeDir, "settings.json");
                var root = File.Exists(path) ? (TryParseJson(File.ReadAllText(path, Utf8NoBom)) ?? new Dictionary<string, object>()) : new Dictionary<string, object>();

                Dictionary<string, object> hooks = null;
                object hooksObj;
                if (root.TryGetValue("hooks", out hooksObj) && hooksObj is Dictionary<string, object>)
                    hooks = (Dictionary<string, object>)hooksObj;
                if (hooks == null)
                {
                    if (!enable) return true;
                    hooks = new Dictionary<string, object>();
                }

                string hookExe = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "QuotaGuardHook.exe");
                string cmd = "\"" + hookExe + "\"";
                string[] events = { "SessionStart", "UserPromptSubmit", "PostToolUse", "Stop" };

                foreach (string ev in events)
                {
                    var list = new List<object>();
                    object evObj;
                    if (hooks.TryGetValue(ev, out evObj) && evObj is System.Collections.IEnumerable)
                    {
                        foreach (object item in (System.Collections.IEnumerable)evObj)
                        {
                            string s = Serialize(item);
                            if (s.IndexOf("QuotaGuardHook.exe", StringComparison.OrdinalIgnoreCase) < 0)
                                list.Add(item);
                        }
                    }

                    if (enable)
                    {
                        var handler = new Dictionary<string, object> { { "type", "command" }, { "command", cmd }, { "timeout", 5 } };
                        var entry = new Dictionary<string, object> { { "hooks", new object[] { handler } } };
                        if (ev == "PostToolUse") entry["matcher"] = "*";
                        list.Add(entry);
                    }

                    if (list.Count > 0) hooks[ev] = list;
                    else hooks.Remove(ev);
                }

                if (hooks.Count > 0) root["hooks"] = hooks;
                else root.Remove("hooks");

                File.WriteAllText(path, Serialize(root), Utf8NoBom);
                return true;
            }
            catch { return false; }
        }

        public static string GetClaudeOptimizationSummary()
        {
            try
            {
                string path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");
                if (!File.Exists(path)) return "پیشنهاد: محدود کردن Thinking، هدایت ساب‌ایجنت به Haiku و کش ۱ ساعته.";
                var root = TryParseJson(File.ReadAllText(path, Utf8NoBom));
                if (root == null) return "";
                Dictionary<string, object> env = null;
                object envObj;
                if (root.TryGetValue("env", out envObj) && envObj is Dictionary<string, object>)
                    env = (Dictionary<string, object>)envObj;

                string think = env != null ? GetStr(env, "MAX_THINKING_TOKENS", "پیش‌فرض (~32k)") : "پیش‌فرض (~32k)";
                string sub = env != null ? GetStr(env, "CLAUDE_CODE_SUBAGENT_MODEL", "مدل اصلی") : "مدل اصلی";
                string ttl = GetStr(root, "subagentPromptCacheTtl", "5m");
                return "وضعیت فعلی کلود — Thinking: " + think + " · ساب‌ایجنت: " + sub + " · کش: " + ttl;
            }
            catch { return ""; }
        }

        public static bool ApplyClaudeOptimizations()
        {
            try
            {
                string claudeDir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
                if (!Directory.Exists(claudeDir)) Directory.CreateDirectory(claudeDir);
                string path = System.IO.Path.Combine(claudeDir, "settings.json");
                var root = File.Exists(path) ? (TryParseJson(File.ReadAllText(path, Utf8NoBom)) ?? new Dictionary<string, object>()) : new Dictionary<string, object>();

                Dictionary<string, object> env = null;
                object envObj;
                if (root.TryGetValue("env", out envObj) && envObj is Dictionary<string, object>)
                    env = (Dictionary<string, object>)envObj;
                if (env == null) env = new Dictionary<string, object>();

                env["MAX_THINKING_TOKENS"] = "10000";
                env["CLAUDE_CODE_SUBAGENT_MODEL"] = "haiku";
                env["CLAUDE_AUTOCOMPACT_PCT_OVERRIDE"] = "60";
                root["env"] = env;
                root["subagentPromptCacheTtl"] = "1h";

                File.WriteAllText(path, Serialize(root), Utf8NoBom);
                return true;
            }
            catch { return false; }
        }

        public static List<string> ParseAccountList(string raw)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(raw)) return result;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] parts = raw.Split(new[] { ',', ';', ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim().ToLowerInvariant();
                if (p.Length == 0 || seen.Contains(p)) continue;
                seen.Add(p);
                result.Add(p);
            }
            return result;
        }

        public static string JoinAccountList(List<string> list)
        {
            if (list == null || list.Count == 0) return "";
            return string.Join(", ", list.ToArray());
        }

        public const string ExemptMachineName = "MSI";

        public static double GetThresholdScale(string machineId)
        {
            string m = (machineId ?? "").Trim();
            if (m.Length == 0) m = (Environment.MachineName ?? "").Trim();
            return string.Equals(m, ExemptMachineName, StringComparison.OrdinalIgnoreCase) ? 1.0 : 0.75;
        }

        public static double GetEffectiveThresholdScale(string machineId, bool strictMode)
        {
            return GetThresholdScale(machineId) * (strictMode ? 0.80 : 1.0);
        }

        public static List<string> GetSuggestedEmails(GuardConfig cfg)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> add = delegate(string raw)
            {
                string e = (raw ?? "").Trim().ToLowerInvariant();
                if (e.Length == 0 || !e.Contains("@") || seen.Contains(e)) return;
                seen.Add(e);
                result.Add(e);
            };
            add(GetActiveAntigravityEmail());
            try
            {
                var locals = LoadLocalConversations(cfg ?? new GuardConfig());
                foreach (var c in locals) add(c.AccountEmail);
            }
            catch { }
            return result;
        }

        public static bool IsWorkAccount(string activeEmail, string workEmailFilter)
        {
            string filter = (workEmailFilter ?? "").Trim();
            // Opt-in policy: until the user adds at least one email, send nothing.
            if (filter.Length == 0) return false;
            string email = (activeEmail ?? "").Trim().ToLowerInvariant();
            if (email.Length == 0) return false;

            string[] parts = filter.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim().ToLowerInvariant();
                if (p.Length == 0) continue;
                if (p.StartsWith("@"))
                {
                    if (email.EndsWith(p)) return true;
                }
                else if (p.Contains("@"))
                {
                    if (email == p) return true;
                }
                else
                {
                    if (email.EndsWith("@" + p)) return true;
                }
            }
            return false;
        }

        public static bool VerifyAdminKey(string input, GuardConfig cfg)
        {
            string entered = (input ?? "").Trim();
            if (entered.Length == 0) return false;
            if (cfg == null || string.IsNullOrWhiteSpace(cfg.adminKey)) return false;
            return string.Equals(entered, cfg.adminKey.Trim(), StringComparison.Ordinal);
        }

        static readonly PersianCalendar Jalali = new PersianCalendar();
        static readonly string[] JalaliMonths = new[]
        {
            "", "فروردین", "اردیبهشت", "خرداد", "تیر", "مرداد", "شهریور",
            "مهر", "آبان", "آذر", "دی", "بهمن", "اسفند"
        };

        public static string FormatJalaliDay(DateTimeOffset dt)
        {
            try
            {
                DateTime local = dt.ToLocalTime().DateTime;
                int m = Jalali.GetMonth(local);
                int d = Jalali.GetDayOfMonth(local);
                return ToPersianDigits(d.ToString(CultureInfo.InvariantCulture)) + " " + JalaliMonths[m];
            }
            catch { return ToPersianDigits(dt.ToLocalTime().ToString("MM/dd", CultureInfo.InvariantCulture)); }
        }

        public static string FormatJalaliDateTime(DateTimeOffset dt)
        {
            try
            {
                DateTime local = dt.ToLocalTime().DateTime;
                return FormatJalaliDay(dt) + " · " + ToPersianDigits(local.ToString("HH:mm", CultureInfo.InvariantCulture));
            }
            catch { return ToPersianDigits(dt.ToLocalTime().ToString("MM/dd HH:mm", CultureInfo.InvariantCulture)); }
        }

        public static string FormatTokensCompact(long tokens)
        {
            if (tokens >= 1000000) return ToPersianDigits((tokens / 1000000.0).ToString("0.#", CultureInfo.InvariantCulture)) + " میلیون توکن";
            if (tokens >= 1000) return ToPersianDigits(Math.Round(tokens / 1000.0).ToString("0", CultureInfo.InvariantCulture)) + " هزار توکن";
            return FormatNumber(tokens) + " توکن";
        }

        public static string FormatSizeCompact(long bytes)
        {
            if (bytes >= 1024L * 1024L) return ToPersianDigits((bytes / (1024.0 * 1024.0)).ToString("0.#", CultureInfo.InvariantCulture)) + " مگابایت";
            return FormatNumber((long)Math.Round(bytes / 1024.0)) + " کیلوبایت";
        }

        public static bool IsMuted(GuardConfig cfg)
        {
            if (cfg == null) return false;
            if (!cfg.showPopups) return true;
            if (string.IsNullOrWhiteSpace(cfg.mutedUntil)) return false;
            DateTimeOffset until;
            if (DateTimeOffset.TryParse(cfg.mutedUntil, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out until))
                return DateTimeOffset.UtcNow < until;
            return false;
        }

        public static List<ConversationInfo> LoadLocalConversations(GuardConfig cfg)
        {
            var list = new List<ConversationInfo>();
            string uName = string.IsNullOrWhiteSpace(cfg.userName) ? "سیستم محلی" : cfg.userName;
            string mId = cfg.machineId;
            try
            {
                string[] files = Directory.GetFiles(StateDir, "*.json");
                var activeFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string file in files)
                {
                    string name = System.IO.Path.GetFileName(file);
                    if (string.Equals(name, "config.json", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(name, "team_cache.json", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(name, "daily_usage.json", StringComparison.OrdinalIgnoreCase)) continue;
                    activeFiles.Add(file);
                    try
                    {
                        DateTime mtime = File.GetLastWriteTimeUtc(file);
                        ConversationInfo cachedInfo = null;
                        lock (ConvCacheLock)
                        {
                            KeyValuePair<DateTime, ConversationInfo> hit;
                            if (ConvFileCache.TryGetValue(file, out hit) && hit.Key == mtime && hit.Value != null)
                                cachedInfo = hit.Value;
                        }
                        if (cachedInfo != null)
                        {
                            cachedInfo.UserName = uName;
                            cachedInfo.MachineId = mId;
                            list.Add(cachedInfo);
                            continue;
                        }

                        string raw = File.ReadAllText(file, Utf8NoBom);
                        Dictionary<string, object> d;
                        lock (JsonSync) { d = Json.Deserialize<Dictionary<string, object>>(raw); }
                        if (d == null) continue;
                        var info = new ConversationInfo
                        {
                            FilePath = file,
                            UserName = uName,
                            MachineId = mId,
                            AccountEmail = GetStr(d, "accountEmail", ""),
                            Client = GetStr(d, "client", "antigravity"),
                            ConversationId = GetStr(d, "conversationId", System.IO.Path.GetFileNameWithoutExtension(file)),
                            ChatTitle = ResolveChatTitle(GetStr(d, "conversationId", System.IO.Path.GetFileNameWithoutExtension(file)), GetStr(d, "chatTitle", "")),
                            LastModel = GetStr(d, "lastModel", ""),
                            IsHeavy = GetBool(d, "isHeavy", false),
                            LastTokens = GetLong(d, "lastTokens", 0),
                            TotalBurnTokens = GetLong(d, "totalBurnTokens", 0),
                            HeavyBurnTokens = GetLong(d, "heavyBurnTokens", 0),
                            LastSeenSize = GetLong(d, "lastSeenSize", 0),
                            Steps = GetInt(d, "steps", 0),
                            BrowseCount = GetInt(d, "browseCount", 0),
                            VisionCount = GetInt(d, "visionCount", 0),
                            CmdCount = GetInt(d, "cmdCount", 0),
                            FileReadKB = GetLong(d, "fileReadKB", 0),
                            McpCount = GetInt(d, "mcpCount", 0),
                            SubagentCount = GetInt(d, "subagentCount", 0),
                            CacheCreateTokens = GetLong(d, "cacheCreateTokens", 0),
                            MutedChat = GetBool(d, "mutedChat", false),
                            IsIde = GetBool(d, "isIde", false),
                            IsRemote = false
                        };
                        DateTimeOffset dt;
                        if (DateTimeOffset.TryParse(GetStr(d, "updatedAt", ""), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dt))
                            info.UpdatedAt = dt;
                        else
                            info.UpdatedAt = new DateTimeOffset(mtime, TimeSpan.Zero);
                        lock (ConvCacheLock) { ConvFileCache[file] = new KeyValuePair<DateTime, ConversationInfo>(mtime, info); }
                        list.Add(info);
                    }
                    catch { }
                }
                lock (ConvCacheLock)
                {
                    if (ConvFileCache.Count > activeFiles.Count + 20)
                    {
                        var stale = new List<string>();
                        foreach (var k in ConvFileCache.Keys) if (!activeFiles.Contains(k)) stale.Add(k);
                        foreach (var k in stale) ConvFileCache.Remove(k);
                    }
                }
            }
            catch { }
            list.Sort((a, b) => b.UpdatedAt.CompareTo(a.UpdatedAt));
            return list;
        }

        public static void ResetConversationWarnings(string filePath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return;
                string raw = File.ReadAllText(filePath, Utf8NoBom);
                var d = TryParseJson(raw);
                if (d == null) return;
                d["warnedLong"] = false;
                d["warnedHeavy"] = false;
                d["warned100"] = false;
                d["warned250"] = false;
                d["warnedBrowse"] = false;
                d["warnedVision"] = false;
                d["warnedPaste"] = false;
                d["warnedCmd"] = false;
                d["mutedChat"] = false;
                d["strictReason"] = "";
                File.WriteAllText(filePath, Serialize(d), Utf8NoBom);
            }
            catch { }
        }

        public static bool SetConversationMuted(string conversationIdOrPath, bool muted)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(conversationIdOrPath)) return false;
                string filePath = File.Exists(conversationIdOrPath)
                    ? conversationIdOrPath
                    : System.IO.Path.Combine(StateDir, conversationIdOrPath + ".json");
                if (!File.Exists(filePath)) return false;
                string raw = File.ReadAllText(filePath, Utf8NoBom);
                var d = TryParseJson(raw);
                if (d == null) return false;
                d["mutedChat"] = muted;
                File.WriteAllText(filePath, Serialize(d), Utf8NoBom);
                return true;
            }
            catch { return false; }
        }

        public static string NormalizeDailyKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return "";
            string[] parts = key.Trim().Split('-');
            if (parts.Length == 3)
            {
                int y, m, d;
                if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out y) &&
                    int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out m) &&
                    int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out d))
                {
                    if (y >= 1300 && y <= 1599)
                    {
                        try
                        {
                            DateTime g = Jalali.ToDateTime(y, m, d, 0, 0, 0, 0);
                            return g.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                        }
                        catch { }
                    }
                    else if (y >= 2000 && y <= 2200)
                    {
                        return string.Format(CultureInfo.InvariantCulture, "{0:D4}-{1:D2}-{2:D2}", y, m, d);
                    }
                }
            }
            return key.Trim();
        }

        public static void BackfillAntigravityHistoryAsync(Action<int> onDone)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                int imported = 0;
                try
                {
                    string marker = System.IO.Path.Combine(StateDir, "backfill_v1.done");
                    if (File.Exists(marker))
                    {
                        if (onDone != null) onDone(0);
                        return;
                    }

                    string brainDir = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                        ".gemini", "antigravity", "brain");
                    if (!Directory.Exists(brainDir))
                    {
                        try { File.WriteAllText(marker, DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture), Utf8NoBom); } catch { }
                        if (onDone != null) onDone(0);
                        return;
                    }

                    var rxIn = new System.Text.RegularExpressions.Regex("\"input_tokens\"\\s*:\\s*(\\d+)", System.Text.RegularExpressions.RegexOptions.Compiled);
                    var rxCache = new System.Text.RegularExpressions.Regex("\"cache_read_input_tokens\"\\s*:\\s*(\\d+)", System.Text.RegularExpressions.RegexOptions.Compiled);
                    var rxCacheCreate = new System.Text.RegularExpressions.Regex("\"cache_creation_input_tokens\"\\s*:\\s*(\\d+)", System.Text.RegularExpressions.RegexOptions.Compiled);
                    var rxOut = new System.Text.RegularExpressions.Regex("\"output_tokens\"\\s*:\\s*(\\d+)", System.Text.RegularExpressions.RegexOptions.Compiled);
                    var rxTs = new System.Text.RegularExpressions.Regex("\"timestamp\"\\s*:\\s*\"([^\"]+)\"", System.Text.RegularExpressions.RegexOptions.Compiled);
                    var rxModel = new System.Text.RegularExpressions.Regex("\"model\"\\s*:\\s*\"([^\"]+)\"", System.Text.RegularExpressions.RegexOptions.Compiled);

                    DateTime cutoffUtc = DateTime.UtcNow.AddDays(-30);
                    string activeEmail = GetActiveAntigravityEmail();
                    var aggDaily = new Dictionary<string, long>(StringComparer.Ordinal);
                    var aggHourly = new Dictionary<string, long>(StringComparer.Ordinal);
                    string todayKey = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

                    foreach (string convDir in Directory.GetDirectories(brainDir))
                    {
                        try
                        {
                            string convId = System.IO.Path.GetFileName(convDir);
                            if (string.IsNullOrWhiteSpace(convId)) continue;
                            string stateFile = System.IO.Path.Combine(StateDir, convId + ".json");
                            if (File.Exists(stateFile)) continue;

                            string trPath = System.IO.Path.Combine(convDir, ".system_generated", "logs", "transcript.jsonl");
                            if (!File.Exists(trPath)) continue;
                            var fi = new FileInfo(trPath);
                            if (fi.Length <= 0 || fi.LastWriteTimeUtc < cutoffUtc) continue;

                            long totalBurn = 0L, totalCacheCreate = 0L, latestCtx = 0L;
                            int turns = 0;
                            string lastModel = "";
                            DateTimeOffset lastTs = new DateTimeOffset(fi.LastWriteTimeUtc, TimeSpan.Zero);
                            string fallbackDay = fi.LastWriteTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                            string fallbackHour = fi.LastWriteTime.ToString("HH", CultureInfo.InvariantCulture);

                            using (var fs = new FileStream(trPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                            {
                                long startPos = fi.Length > 8 * 1024 * 1024 ? (fi.Length - 8 * 1024 * 1024) : 0L;
                                if (startPos > 0) fs.Seek(startPos, SeekOrigin.Begin);
                                using (var sr = new StreamReader(fs, Encoding.UTF8, false, 65536))
                                {
                                    string line;
                                    while ((line = sr.ReadLine()) != null)
                                    {
                                        if (line.IndexOf("\"input_tokens\"", StringComparison.Ordinal) < 0) continue;
                                        var mIn = rxIn.Match(line);
                                        if (!mIn.Success) continue;
                                        long inTok = 0, cTok = 0, ccTok = 0, outTok = 0;
                                        long.TryParse(mIn.Groups[1].Value, out inTok);
                                        var mC = rxCache.Match(line); if (mC.Success) long.TryParse(mC.Groups[1].Value, out cTok);
                                        var mCC = rxCacheCreate.Match(line); if (mCC.Success) long.TryParse(mCC.Groups[1].Value, out ccTok);
                                        var mO = rxOut.Match(line); if (mO.Success) long.TryParse(mO.Groups[1].Value, out outTok);
                                        var mM = rxModel.Match(line);
                                        if (mM.Success)
                                        {
                                            string lm = mM.Groups[1].Value.Trim();
                                            if (!string.IsNullOrEmpty(lm) && lm != "<synthetic>") lastModel = lm;
                                        }
                                        long ctx = inTok + cTok + ccTok;
                                        if (ctx > 0) latestCtx = ctx;
                                        long turnBurn = inTok + (long)Math.Round(ccTok * 1.25) + (long)Math.Round(cTok * 0.2) + (outTok * 3L);
                                        if (turnBurn <= 0) continue;

                                        string dayKey = fallbackDay;
                                        string hourKey = fallbackHour;
                                        var mT = rxTs.Match(line);
                                        if (mT.Success)
                                        {
                                            DateTimeOffset dto;
                                            if (DateTimeOffset.TryParse(mT.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dto))
                                            {
                                                var ldt = dto.ToLocalTime().DateTime;
                                                dayKey = ldt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                                                hourKey = ldt.ToString("HH", CultureInfo.InvariantCulture);
                                                if (dto > lastTs) lastTs = dto;
                                            }
                                        }
                                        totalBurn += turnBurn;
                                        totalCacheCreate += ccTok;
                                        turns++;
                                        long prevD;
                                        aggDaily[dayKey] = (aggDaily.TryGetValue(dayKey, out prevD) ? prevD : 0L) + turnBurn;
                                        if (dayKey == todayKey)
                                        {
                                            long prevH;
                                            aggHourly[hourKey] = (aggHourly.TryGetValue(hourKey, out prevH) ? prevH : 0L) + turnBurn;
                                        }
                                    }
                                }
                            }

                            if (totalBurn <= 0) continue;
                            string title = ResolveChatTitle(convId, "");
                            var st = new Dictionary<string, object>
                            {
                                { "conversationId", convId },
                                { "chatTitle", title },
                                { "accountEmail", activeEmail ?? "" },
                                { "client", "antigravity" },
                                { "isIde", false },
                                { "cacheCreateTokens", totalCacheCreate },
                                { "lastModel", lastModel },
                                { "isHeavy", false },
                                { "lastTokens", latestCtx },
                                { "totalBurnTokens", totalBurn },
                                { "heavyBurnTokens", 0L },
                                { "lastParsedOffset", fi.Length },
                                { "parsedTurns", turns },
                                { "steps", turns },
                                { "lastSeenSize", fi.Length },
                                { "updatedAt", lastTs.ToString("o", CultureInfo.InvariantCulture) }
                            };
                            File.WriteAllText(stateFile, Serialize(st), Utf8NoBom);
                            imported++;
                        }
                        catch { }
                    }

                    if (aggDaily.Count > 0)
                    {
                        string dailyPath = System.IO.Path.Combine(StateDir, "daily_usage.json");
                        Mutex dm = null;
                        bool locked = false;
                        try
                        {
                            dm = new Mutex(false, "Local\\QuotaGuardDaily");
                            try { locked = dm.WaitOne(2000); }
                            catch (AbandonedMutexException) { locked = true; }
                            if (locked)
                            {
                                var root = File.Exists(dailyPath) ? (TryParseJson(File.ReadAllText(dailyPath, Utf8NoBom)) ?? new Dictionary<string, object>()) : new Dictionary<string, object>();
                                foreach (var kv in aggDaily)
                                {
                                    object raw;
                                    Dictionary<string, object> entry = (root.TryGetValue(kv.Key, out raw) ? raw as Dictionary<string, object> : null);
                                    if (entry == null)
                                    {
                                        entry = new Dictionary<string, object>
                                        {
                                            { "burnTokens", 0L },
                                            { "heavyBurnTokens", 0L },
                                            { "warned85", false },
                                            { "warned100", false },
                                            { "warned15M", false },
                                            { "warned18M", false },
                                            { "warned20M", false }
                                        };
                                        root[kv.Key] = entry;
                                    }
                                    entry["burnTokens"] = GetLong(entry, "burnTokens", 0) + kv.Value;
                                    if (kv.Key == todayKey && aggHourly.Count > 0)
                                    {
                                        object rawH;
                                        var hMap = (entry.TryGetValue("hourly", out rawH) ? rawH as Dictionary<string, object> : null) ?? new Dictionary<string, object>();
                                        foreach (var hkv in aggHourly)
                                            hMap[hkv.Key] = GetLong(hMap, hkv.Key, 0) + hkv.Value;
                                        entry["hourly"] = hMap;
                                    }
                                }
                                File.WriteAllText(dailyPath, Serialize(root), Utf8NoBom);
                            }
                        }
                        finally
                        {
                            if (dm != null)
                            {
                                if (locked) try { dm.ReleaseMutex(); } catch { }
                                dm.Dispose();
                            }
                        }
                    }

                    try { File.WriteAllText(marker, DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture), Utf8NoBom); } catch { }
                }
                catch { }
                if (onDone != null) onDone(imported);
            });
        }

        public static Dictionary<int, long> LoadTodayHourlyBurnMap()
        {
            var map = new Dictionary<int, long>();
            try
            {
                string p = System.IO.Path.Combine(StateDir, "daily_usage.json");
                if (!File.Exists(p)) return map;
                DateTime mtime = File.GetLastWriteTimeUtc(p);
                string todayKey = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                lock (FileCacheLock)
                {
                    if (cachedTodayHourly != null && cachedHourlyMtime == mtime && cachedHourlyDate == todayKey)
                        return new Dictionary<int, long>(cachedTodayHourly);
                }
                var root = TryParseJson(File.ReadAllText(p, Utf8NoBom));
                if (root == null) return map;
                object rawEntry;
                if (root.TryGetValue(todayKey, out rawEntry))
                {
                    var entry = rawEntry as Dictionary<string, object>;
                    object rawH;
                    if (entry != null && entry.TryGetValue("hourly", out rawH))
                    {
                        var hMap = rawH as Dictionary<string, object>;
                        if (hMap != null)
                        {
                            foreach (var kv in hMap)
                            {
                                int hr;
                                if (int.TryParse(kv.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out hr) && hr >= 0 && hr <= 23)
                                {
                                    long val;
                                    if (long.TryParse(Convert.ToString(kv.Value, CultureInfo.InvariantCulture), out val) && val > 0)
                                        map[hr] = val;
                                }
                            }
                        }
                    }
                }
                lock (FileCacheLock)
                {
                    cachedHourlyMtime = mtime;
                    cachedHourlyDate = todayKey;
                    cachedTodayHourly = new Dictionary<int, long>(map);
                }
            }
            catch { }
            return map;
        }

        public static Dictionary<string, long> LoadDailyBurnMap()
        {
            var map = new Dictionary<string, long>(StringComparer.Ordinal);
            try
            {
                string p = System.IO.Path.Combine(StateDir, "daily_usage.json");
                if (!File.Exists(p)) return map;
                DateTime mtime = File.GetLastWriteTimeUtc(p);
                lock (FileCacheLock)
                {
                    if (cachedDailyBurn != null && cachedDailyMtime == mtime)
                        return new Dictionary<string, long>(cachedDailyBurn, StringComparer.Ordinal);
                }
                var root = TryParseJson(File.ReadAllText(p, Utf8NoBom));
                if (root == null) return map;
                foreach (var kv in root)
                {
                    var entry = kv.Value as Dictionary<string, object>;
                    if (entry != null)
                    {
                        string nk = NormalizeDailyKey(kv.Key);
                        if (string.IsNullOrEmpty(nk)) continue;
                        long val = GetLong(entry, "burnTokens", 0);
                        if (map.ContainsKey(nk)) map[nk] += val;
                        else map[nk] = val;
                    }
                }
                lock (FileCacheLock)
                {
                    cachedDailyMtime = mtime;
                    cachedDailyBurn = new Dictionary<string, long>(map, StringComparer.Ordinal);
                }
            }
            catch { }
            return map;
        }

        public static void LoadDailyBurnStats(out long todayBurn, out long yesterdayBurn)
        {
            todayBurn = 0;
            yesterdayBurn = 0;
            try
            {
                var map = LoadDailyBurnMap();
                string todayKey = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                string yestKey = DateTime.Now.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (map.ContainsKey(todayKey)) todayBurn = map[todayKey];
                if (map.ContainsKey(yestKey)) yesterdayBurn = map[yestKey];
            }
            catch { }
        }

        public static void DeleteConversation(string filePath)
        {
            try { if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath)) File.Delete(filePath); } catch { }
        }

        public static int ClearOldConversations(int olderThanDays, GuardConfig cfg)
        {
            int removed = 0;
            DateTimeOffset cutoff = DateTimeOffset.Now.AddDays(-Math.Max(1, olderThanDays));
            var all = LoadLocalConversations(cfg);
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].UpdatedAt < cutoff)
                {
                    DeleteConversation(all[i].FilePath);
                    removed++;
                }
            }
            return removed;
        }

        public static List<HistoryItem> LoadLocalHistory(GuardConfig cfg)
        {
            var items = new List<HistoryItem>();
            try
            {
                if (!File.Exists(HistoryPath)) return items;
                string[] lines = File.ReadAllLines(HistoryPath, Utf8NoBom);
                for (int i = lines.Length - 1; i >= 0; i--)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0) continue;
                    try
                    {
                        var d = TryParseJson(line);
                        if (d == null) continue;
                        var item = new HistoryItem
                        {
                            UserName = string.IsNullOrWhiteSpace(cfg.userName) ? "سیستم محلی" : cfg.userName,
                            MachineId = cfg.machineId,
                            ConversationId = GetStr(d, "conversationId", ""),
                            ChatTitle = ResolveChatTitle(GetStr(d, "conversationId", ""), GetStr(d, "chatTitle", "")),
                            Model = GetStr(d, "model", ""),
                            Tokens = GetLong(d, "tokens", 0),
                            SizeBytes = GetLong(d, "sizeBytes", 0),
                            Steps = GetInt(d, "steps", 0),
                            Severity = GetStr(d, "severity", "warning"),
                            BurnReason = GetStr(d, "burnReason", ""),
                            PromptHint = GetStr(d, "promptHint", ""),
                            Suggestion = GetStr(d, "suggestion", "")
                        };
                        DateTimeOffset ts;
                        if (DateTimeOffset.TryParse(GetStr(d, "timestamp", ""), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out ts))
                            item.Timestamp = ts;
                        object linesObj;
                        if (d.TryGetValue("lines", out linesObj) && linesObj is System.Collections.IEnumerable)
                        {
                            foreach (object o in (System.Collections.IEnumerable)linesObj)
                                if (o != null) item.Lines.Add(o.ToString());
                        }
                        items.Add(item);
                    }
                    catch { }
                }
            }
            catch { }
            return items;
        }

        public static void ClearHistory()
        {
            try { if (File.Exists(HistoryPath)) File.WriteAllText(HistoryPath, "", Utf8NoBom); } catch { }
        }

        public static TeamSummary ParseTeamSummary(string jsonText)
        {
            var d = TryParseJson(jsonText);
            if (d == null) return null;
            object okObj;
            if (d.TryGetValue("ok", out okObj) && okObj is bool && !(bool)okObj) return null;

            var summary = new TeamSummary
            {
                GrandTotalTokens = GetLong(d, "grandTotalTokens", 0),
                GrandHeavyTokens = GetLong(d, "grandHeavyTokens", 0),
                GrandAlerts = GetInt(d, "grandAlerts", 0)
            };
            DateTimeOffset gen;
            if (DateTimeOffset.TryParse(GetStr(d, "generatedAt", ""), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out gen))
                summary.GeneratedAt = gen;
            else
                summary.GeneratedAt = DateTimeOffset.Now;

            object usersObj;
            if (d.TryGetValue("users", out usersObj) && usersObj is System.Collections.IEnumerable)
            {
                foreach (object uo in (System.Collections.IEnumerable)usersObj)
                {
                    var ud = uo as Dictionary<string, object>;
                    if (ud == null) continue;
                    var u = new TeamUserSummary
                    {
                        UserKey = GetStr(ud, "userKey", ""),
                        UserName = GetStr(ud, "userName", "کاربر"),
                        MachineId = GetStr(ud, "machineId", ""),
                        TotalTokens = GetLong(ud, "totalTokens", 0),
                        HeavyTokens = GetLong(ud, "heavyTokens", 0),
                        TotalSteps = GetInt(ud, "totalSteps", 0),
                        ConversationCount = GetInt(ud, "conversationCount", 0),
                        AlertCount = GetInt(ud, "alertCount", 0),
                        CmdCount = GetInt(ud, "cmdCount", 0),
                        FileReadKB = GetLong(ud, "fileReadKB", 0),
                        McpCount = GetInt(ud, "mcpCount", 0),
                        SubagentCount = GetInt(ud, "subagentCount", 0),
                        SharePercent = GetDouble(ud, "sharePercent", 0),
                        LastModel = GetStr(ud, "lastModel", ""),
                        Uninstalled = GetBool(ud, "uninstalled", false),
                        UninstallDismissed = GetBool(ud, "uninstallDismissed", false)
                    };
                    object duObj;
                    if (ud.TryGetValue("dailyUsage", out duObj) && duObj is Dictionary<string, object>)
                    {
                        foreach (var dkv in (Dictionary<string, object>)duObj)
                        {
                            long dv;
                            if (long.TryParse(Convert.ToString(dkv.Value, CultureInfo.InvariantCulture), out dv) && dv > 0)
                                u.DailyUsage[dkv.Key] = dv;
                        }
                    }
                    u.TodayHourlyDate = GetStr(ud, "todayHourlyDate", "");
                    object thObj;
                    if (ud.TryGetValue("todayHourly", out thObj) && thObj is Dictionary<string, object>)
                    {
                        foreach (var hkv in (Dictionary<string, object>)thObj)
                        {
                            int hr;
                            long hv;
                            if (int.TryParse(hkv.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out hr) && hr >= 0 && hr <= 23 &&
                                long.TryParse(Convert.ToString(hkv.Value, CultureInfo.InvariantCulture), out hv) && hv > 0)
                                u.TodayHourly[hr] = hv;
                        }
                    }
                    DateTimeOffset ua;
                    if (DateTimeOffset.TryParse(GetStr(ud, "uninstalledAt", ""), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out ua))
                        u.UninstalledAt = ua;
                    DateTimeOffset ls;
                    if (DateTimeOffset.TryParse(GetStr(ud, "lastSeen", ""), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out ls))
                        u.LastSeen = ls;
                    summary.Users.Add(u);
                }
            }

            object convsObj;
            if (d.TryGetValue("conversations", out convsObj) && convsObj is System.Collections.IEnumerable)
            {
                foreach (object co in (System.Collections.IEnumerable)convsObj)
                {
                    var cd = co as Dictionary<string, object>;
                    if (cd == null) continue;
                    var c = new ConversationInfo
                    {
                        UserName = GetStr(cd, "userName", "کاربر"),
                        MachineId = GetStr(cd, "machineId", ""),
                        AccountEmail = GetStr(cd, "accountEmail", ""),
                        Client = GetStr(cd, "client", "antigravity"),
                        ConversationId = GetStr(cd, "conversationId", ""),
                        ChatTitle = ResolveChatTitle(GetStr(cd, "conversationId", ""), GetStr(cd, "chatTitle", "")),
                        LastModel = GetStr(cd, "model", ""),
                        IsHeavy = GetBool(cd, "isHeavy", false),
                        LastTokens = GetLong(cd, "tokens", 0),
                        TotalBurnTokens = GetLong(cd, "totalBurnTokens", 0),
                        LastSeenSize = GetLong(cd, "sizeBytes", 0),
                        Steps = GetInt(cd, "steps", 0),
                        BrowseCount = GetInt(cd, "browseCount", 0),
                        VisionCount = GetInt(cd, "visionCount", 0),
                        CmdCount = GetInt(cd, "cmdCount", 0),
                        FileReadKB = GetLong(cd, "fileReadKB", 0),
                        McpCount = GetInt(cd, "mcpCount", 0),
                        SubagentCount = GetInt(cd, "subagentCount", 0),
                        CacheCreateTokens = GetLong(cd, "cacheCreateTokens", 0),
                        BurnReason = GetStr(cd, "burnReason", ""),
                        PromptHint = GetStr(cd, "promptHint", ""),
                        Suggestion = GetStr(cd, "suggestion", ""),
                        IsIde = GetBool(cd, "isIde", false),
                        IsRemote = true
                    };
                    DateTimeOffset up;
                    if (DateTimeOffset.TryParse(GetStr(cd, "updatedAt", ""), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out up))
                        c.UpdatedAt = up;
                    summary.Conversations.Add(c);
                }
            }

            object alertsObj;
            if (d.TryGetValue("alerts", out alertsObj) && alertsObj is System.Collections.IEnumerable)
            {
                foreach (object ao in (System.Collections.IEnumerable)alertsObj)
                {
                    var ad = ao as Dictionary<string, object>;
                    if (ad == null) continue;
                    var a = new HistoryItem
                    {
                        UserName = GetStr(ad, "userName", "کاربر"),
                        MachineId = GetStr(ad, "machineId", ""),
                        ConversationId = GetStr(ad, "conversationId", ""),
                        ChatTitle = ResolveChatTitle(GetStr(ad, "conversationId", ""), GetStr(ad, "chatTitle", "")),
                        Model = GetStr(ad, "model", ""),
                        Tokens = GetLong(ad, "tokens", 0),
                        SizeBytes = GetLong(ad, "sizeBytes", 0),
                        Steps = GetInt(ad, "steps", 0),
                        Severity = GetStr(ad, "severity", "warning"),
                        BurnReason = GetStr(ad, "burnReason", ""),
                        PromptHint = GetStr(ad, "promptHint", ""),
                        Suggestion = GetStr(ad, "suggestion", "")
                    };
                    DateTimeOffset ts;
                    if (DateTimeOffset.TryParse(GetStr(ad, "timestamp", ""), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out ts))
                        a.Timestamp = ts;
                    object lo;
                    if (ad.TryGetValue("lines", out lo) && lo is System.Collections.IEnumerable)
                    {
                        foreach (object line in (System.Collections.IEnumerable)lo)
                            if (line != null) a.Lines.Add(line.ToString());
                    }
                    summary.Alerts.Add(a);
                }
            }
            return summary;
        }

        public static TeamSummary LoadCachedTeamSummary()
        {
            try
            {
                if (!File.Exists(TeamCachePath)) return null;
                DateTime mtime = File.GetLastWriteTimeUtc(TeamCachePath);
                lock (FileCacheLock)
                {
                    if (cachedTeamSummary != null && cachedTeamMtime == mtime)
                        return cachedTeamSummary;
                }
                var parsed = ParseTeamSummary(File.ReadAllText(TeamCachePath, Utf8NoBom));
                if (parsed != null)
                {
                    lock (FileCacheLock)
                    {
                        cachedTeamMtime = mtime;
                        cachedTeamSummary = parsed;
                    }
                }
                return parsed;
            }
            catch { }
            return null;
        }

        public static void SaveTeamCache(string jsonText)
        {
            try
            {
                File.WriteAllText(TeamCachePath, jsonText, Utf8NoBom);
                lock (FileCacheLock) { cachedTeamMtime = DateTime.MinValue; cachedTeamSummary = null; }
            }
            catch { }
        }

        public static Dictionary<string, object> TryParseJson(string text)
        {
            try { lock (JsonSync) { return Json.Deserialize<Dictionary<string, object>>(text); } }
            catch { return null; }
        }

        public static string Serialize(object obj) { lock (JsonSync) { return Json.Serialize(obj); } }

        public static string ToPersianDigits(string input)
        {
            if (string.IsNullOrEmpty(input)) return "";
            var sb = new StringBuilder(input.Length);
            foreach (char c in input)
            {
                if (c >= '0' && c <= '9') sb.Append((char)('۰' + (c - '0')));
                else sb.Append(c);
            }
            return sb.ToString();
        }

        public static string FormatNumber(long n) { return ToPersianDigits(n.ToString("N0", CultureInfo.InvariantCulture)); }
        public static string FormatPercent(double p) { return ToPersianDigits(p.ToString("0.0", CultureInfo.InvariantCulture)) + "٪"; }

        public static string FormatSize(long bytes)
        {
            if (bytes <= 0) return "۰ KB";
            if (bytes >= 1048576)
                return ToPersianDigits((bytes / 1048576.0).ToString("0.00", CultureInfo.InvariantCulture)) + " MB";
            return ToPersianDigits(Math.Max(1, bytes / 1024.0).ToString("0", CultureInfo.InvariantCulture)) + " KB";
        }

        public static string GetStr(Dictionary<string, object> d, string k, string def)
        {
            object v;
            return d.TryGetValue(k, out v) && v != null ? v.ToString() : def;
        }

        public static bool GetBool(Dictionary<string, object> d, string k, bool def)
        {
            object v;
            if (!d.TryGetValue(k, out v) || v == null) return def;
            if (v is bool) return (bool)v;
            bool b;
            return bool.TryParse(v.ToString(), out b) ? b : def;
        }

        public static int GetInt(Dictionary<string, object> d, string k, int def)
        {
            object v;
            if (!d.TryGetValue(k, out v) || v == null) return def;
            int i;
            return int.TryParse(v.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out i) ? i : def;
        }

        static long GetLong(Dictionary<string, object> d, string k, long def)
        {
            object v;
            if (!d.TryGetValue(k, out v) || v == null) return def;
            long l;
            return long.TryParse(v.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out l) ? l : def;
        }

        static double GetDouble(Dictionary<string, object> d, string k, double def)
        {
            object v;
            if (!d.TryGetValue(k, out v) || v == null) return def;
            double val;
            return double.TryParse(v.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out val) ? val : def;
        }
    }

    static class CloudSync
    {
        public static void PushSnapshotAsync()
        {
            var cfg = DataStore.LoadConfig();
            if (string.IsNullOrWhiteSpace(cfg.syncUrl) || string.IsNullOrWhiteSpace(cfg.userName)) return;
            string activeEmail = DataStore.GetActiveAntigravityEmail();
            if (!DataStore.IsWorkAccount(activeEmail, cfg.workEmail)) return;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var localChats = DataStore.LoadLocalConversations(cfg);
                    DateTimeOffset cutoff = DateTimeOffset.Now.AddDays(-30);
                    var convPayloads = new List<Dictionary<string, object>>();
                    for (int i = 0; i < localChats.Count && convPayloads.Count < 30; i++)
                    {
                        var c = localChats[i];
                        if (c.UpdatedAt < cutoff) continue;
                        string cEmail = string.IsNullOrWhiteSpace(c.AccountEmail) ? activeEmail : c.AccountEmail;
                        if (!DataStore.IsWorkAccount(cEmail, cfg.workEmail)) continue;
                        convPayloads.Add(new Dictionary<string, object>
                        {
                            { "conversationId", c.ConversationId ?? "" },
                            { "chatTitle", c.ChatTitle ?? "" },
                            { "accountEmail", cEmail ?? "" },
                            { "client", string.IsNullOrWhiteSpace(c.Client) ? "antigravity" : c.Client },
                            { "isIde", c.IsIde },
                            { "cacheCreateTokens", c.CacheCreateTokens },
                            { "model", c.LastModel ?? "" },
                            { "isHeavy", c.IsHeavy },
                            { "tokens", c.LastTokens },
                            { "totalBurnTokens", c.EffectiveTokens },
                            { "sizeBytes", c.LastSeenSize },
                            { "steps", c.Steps },
                            { "browseCount", c.BrowseCount },
                            { "visionCount", c.VisionCount },
                            { "cmdCount", c.CmdCount },
                            { "fileReadKB", c.FileReadKB },
                            { "mcpCount", c.McpCount },
                            { "subagentCount", c.SubagentCount },
                            { "updatedAt", c.UpdatedAt.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture) }
                        });
                    }

                    var d = new Dictionary<string, object>
                    {
                        { "type", "sync_snapshot" },
                        { "userName", cfg.userName },
                        { "machineId", string.IsNullOrWhiteSpace(cfg.machineId) ? Environment.MachineName : cfg.machineId },
                        { "accountEmail", activeEmail ?? "" },
                        { "updatedAt", DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture) },
                        { "conversations", convPayloads }
                    };
                    var dailyMap = DataStore.LoadDailyBurnMap();
                    if (dailyMap.Count > 0) d["dailyUsage"] = dailyMap;
                    var hourlyMap = DataStore.LoadTodayHourlyBurnMap();
                    if (hourlyMap.Count > 0)
                    {
                        var hStr = new Dictionary<string, long>(StringComparer.Ordinal);
                        foreach (var hkv in hourlyMap) hStr[hkv.Key.ToString("00", CultureInfo.InvariantCulture)] = hkv.Value;
                        d["todayHourly"] = hStr;
                        d["todayHourlyDate"] = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    }

                    string body = DataStore.Serialize(d);
                    var req = (HttpWebRequest)WebRequest.Create(cfg.syncUrl.Trim());
                    req.Method = "POST";
                    req.ContentType = "application/json; charset=utf-8";
                    req.Timeout = 15000;
                    byte[] bytes = Encoding.UTF8.GetBytes(body);
                    using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                    using (var resp = (HttpWebResponse)req.GetResponse()) { }

                    // Backward-compatible fallback: also push any recent local conversations missing from team_cache
                    // so older Code.gs deployments (without sync_snapshot) still receive the full 30-day history.
                    var cachedTeam = DataStore.LoadCachedTeamSummary();
                    var knownConvIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (cachedTeam != null && cachedTeam.Conversations != null)
                    {
                        foreach (var kc in cachedTeam.Conversations)
                            if (!string.IsNullOrWhiteSpace(kc.ConversationId)) knownConvIds.Add(kc.ConversationId);
                    }
                    int pushedIndiv = 0;
                    foreach (var cp in convPayloads)
                    {
                        if (pushedIndiv >= 15) break;
                        string cid = DataStore.GetStr(cp, "conversationId", "");
                        if (string.IsNullOrEmpty(cid) || knownConvIds.Contains(cid)) continue;
                        var single = new Dictionary<string, object>(cp);
                        single["type"] = "telemetry";
                        single["userName"] = cfg.userName;
                        single["machineId"] = string.IsNullOrWhiteSpace(cfg.machineId) ? Environment.MachineName : cfg.machineId;
                        try
                        {
                            string sBody = DataStore.Serialize(single);
                            var sReq = (HttpWebRequest)WebRequest.Create(cfg.syncUrl.Trim());
                            sReq.Method = "POST";
                            sReq.ContentType = "application/json; charset=utf-8";
                            sReq.Timeout = 10000;
                            byte[] sBytes = Encoding.UTF8.GetBytes(sBody);
                            using (var ss = sReq.GetRequestStream()) ss.Write(sBytes, 0, sBytes.Length);
                            using (var sResp = (HttpWebResponse)sReq.GetResponse()) { }
                            pushedIndiv++;
                        }
                        catch { break; }
                    }
                }
                catch { }
            });
        }

        public static void PushPayloadAsync(string rawHookJson)
        {
            var cfg = DataStore.LoadConfig();
            if (string.IsNullOrWhiteSpace(cfg.syncUrl) || string.IsNullOrWhiteSpace(cfg.userName)) return;

            string activeEmail = DataStore.GetActiveAntigravityEmail();
            if (!DataStore.IsWorkAccount(activeEmail, cfg.workEmail)) return;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var d = DataStore.TryParseJson(rawHookJson);
                    if (d == null) return;
                    string payloadEmail = DataStore.GetStr(d, "accountEmail", activeEmail);
                    if (!DataStore.IsWorkAccount(payloadEmail, cfg.workEmail)) return;
                    d["userName"] = cfg.userName;
                    d["machineId"] = string.IsNullOrWhiteSpace(cfg.machineId) ? Environment.MachineName : cfg.machineId;
                    d["accountEmail"] = payloadEmail;
                    d["updatedAt"] = DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                    var dailyMap = DataStore.LoadDailyBurnMap();
                    if (dailyMap.Count > 0) d["dailyUsage"] = dailyMap;
                    var hourlyMap = DataStore.LoadTodayHourlyBurnMap();
                    if (hourlyMap.Count > 0)
                    {
                        var hStr = new Dictionary<string, long>(StringComparer.Ordinal);
                        foreach (var hkv in hourlyMap) hStr[hkv.Key.ToString("00", CultureInfo.InvariantCulture)] = hkv.Value;
                        d["todayHourly"] = hStr;
                        d["todayHourlyDate"] = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    }
                    string body = DataStore.Serialize(d);

                    var req = (HttpWebRequest)WebRequest.Create(cfg.syncUrl.Trim());
                    req.Method = "POST";
                    req.ContentType = "application/json; charset=utf-8";
                    req.Timeout = 10000;
                    byte[] bytes = Encoding.UTF8.GetBytes(body);
                    using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                    using (var resp = (HttpWebResponse)req.GetResponse()) { }
                }
                catch { }
            });
        }

        public static void NotifyEmailAddedAsync(string email)
        {
            var cfg = DataStore.LoadConfig();
            string clean = (email ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(cfg.syncUrl) || string.IsNullOrWhiteSpace(cfg.userName) || clean.Length == 0) return;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var d = new Dictionary<string, object>
                    {
                        { "type", "email_added" },
                        { "userName", cfg.userName },
                        { "machineId", string.IsNullOrWhiteSpace(cfg.machineId) ? Environment.MachineName : cfg.machineId },
                        { "accountEmail", clean },
                        { "updatedAt", DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture) }
                    };
                    string body = DataStore.Serialize(d);
                    var req = (HttpWebRequest)WebRequest.Create(cfg.syncUrl.Trim());
                    req.Method = "POST";
                    req.ContentType = "application/json; charset=utf-8";
                    req.Timeout = 10000;
                    byte[] bytes = Encoding.UTF8.GetBytes(body);
                    using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                    using (var resp = (HttpWebResponse)req.GetResponse()) { }
                }
                catch { }
            });
        }

        public static void AdminActionAsync(string actionType, string targetUserKey, Action<bool, string> onDone)
        {
            AdminActionAsync(actionType, targetUserKey, "", onDone);
        }

        public static void AdminActionAsync(string actionType, string targetUserKey, string email, Action<bool, string> onDone)
        {
            var cfg = DataStore.LoadConfig();
            if (string.IsNullOrWhiteSpace(cfg.syncUrl))
            {
                if (onDone != null) onDone(false, "لینک گوگل اسکریپت تنظیم نشده است");
                return;
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var d = new Dictionary<string, object>
                    {
                        { "type", actionType },
                        { "targetUserKey", targetUserKey ?? "" },
                        { "email", (email ?? "").Trim().ToLowerInvariant() },
                        { "adminKey", (cfg.adminKey ?? "").Trim() },
                        { "updatedAt", DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture) }
                    };
                    string body = DataStore.Serialize(d);
                    var req = (HttpWebRequest)WebRequest.Create(cfg.syncUrl.Trim());
                    req.Method = "POST";
                    req.ContentType = "application/json; charset=utf-8";
                    req.Timeout = 10000;
                    byte[] bytes = Encoding.UTF8.GetBytes(body);
                    using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        string text = sr.ReadToEnd();
                        var res = DataStore.TryParseJson(text);
                        bool ok = res != null && DataStore.GetBool(res, "ok", false);
                        string err = res != null ? DataStore.GetStr(res, "error", "") : "";
                        if (onDone != null) onDone(ok, err);
                    }
                }
                catch (Exception ex)
                {
                    if (onDone != null) onDone(false, ex.Message);
                }
            });
        }

        public static void VerifyAdminKeyWithServerAsync(string candidateKey, Action<bool, string> onDone)
        {
            var cfg = DataStore.LoadConfig();
            string cleanKey = (candidateKey ?? "").Trim();
            string url = !string.IsNullOrWhiteSpace(cfg.syncUrl) ? cfg.syncUrl.Trim() : GuardConfig.DefaultSyncUrl;
            if (string.IsNullOrWhiteSpace(url) || cleanKey.Length == 0)
            {
                if (onDone != null) onDone(false, "کلید ادمین یا لینک سرور معتبر نیست.");
                return;
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string sep = url.Contains("?") ? "&" : "?";
                    string query = url + sep + "action=summary&key=" + Uri.EscapeDataString(cleanKey);
                    var req = (HttpWebRequest)WebRequest.Create(query);
                    req.Method = "GET";
                    req.Timeout = 12000;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        string text = sr.ReadToEnd();
                        var parsed = DataStore.ParseTeamSummary(text);
                        if (parsed != null)
                        {
                            DataStore.SaveTeamCache(text);
                            if (onDone != null) onDone(true, null);
                        }
                        else
                        {
                            if (onDone != null) onDone(false, "کلید ادمین نادرست است.");
                        }
                    }
                }
                catch
                {
                    if (onDone != null) onDone(false, "خطا در ارتباط با سرور برای بررسی کلید.");
                }
            });
        }

        public static void PullSummaryAsync(Action<TeamSummary, string> onDone)
        {
            var cfg = DataStore.LoadConfig();
            if (string.IsNullOrWhiteSpace(cfg.syncUrl))
            {
                if (onDone != null) onDone(null, "لینک گوگل اسکریپت تنظیم نشده است");
                return;
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string url = cfg.syncUrl.Trim();
                    string sep = url.Contains("?") ? "&" : "?";
                    string query = url + sep + "action=summary";
                    if (!string.IsNullOrWhiteSpace(cfg.adminKey))
                        query += "&key=" + Uri.EscapeDataString(cfg.adminKey.Trim());
                    var req = (HttpWebRequest)WebRequest.Create(query);
                    req.Method = "GET";
                    req.Timeout = 12000;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        string text = sr.ReadToEnd();
                        var parsed = DataStore.ParseTeamSummary(text);
                        if (parsed != null)
                        {
                            DataStore.SaveTeamCache(text);
                            if (onDone != null) onDone(parsed, null);
                        }
                        else
                        {
                            if (onDone != null) onDone(null, "پاسخ نامعتبر از گوگل اسکریپت");
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (onDone != null) onDone(null, ex.Message);
                }
            });
        }
    }

    sealed class Guard
    {
        readonly Application app;
        readonly WinForms.NotifyIcon tray;
        readonly DispatcherTimer refreshDebounce;
        readonly DispatcherTimer periodicSyncTimer;
        FileSystemWatcher watcher;
        AlertCard card;
        TrayMenuWindow trayMenu;
        DashboardWindow dashboard;
        bool exiting;
        string lastIconThemeKey = "";
        readonly HashSet<string> seenRemoteAlerts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool remoteAlertsSeeded;

        public Guard(Application app, bool showOnStart)
        {
            this.app = app;
            tray = new WinForms.NotifyIcon();
            UpdateTrayIconTheme();
            tray.Visible = true;
            tray.Text = "مکث — مدیریت هوشمند سهمیه";
            tray.DoubleClick += delegate
            {
                if (trayMenu != null && trayMenu.IsVisible) trayMenu.Hide();
                OpenDashboard();
            };
            tray.MouseUp += delegate(object s, WinForms.MouseEventArgs e)
            {
                if (e.Button == WinForms.MouseButtons.Right || e.Button == WinForms.MouseButtons.Left)
                {
                    app.Dispatcher.BeginInvoke(new Action(delegate { ShowTrayMenu(); }));
                }
            };

            refreshDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            refreshDebounce.Tick += delegate
            {
                refreshDebounce.Stop();
                if (dashboard != null && dashboard.IsVisible) dashboard.RefreshData();
            };

            periodicSyncTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
            periodicSyncTimer.Tick += delegate
            {
                var cfg = DataStore.LoadConfig();
                if (!cfg.adminUnlocked || string.IsNullOrWhiteSpace(cfg.syncUrl)) return;
                bool wantNotify = cfg.adminNotifyOthers;
                bool dashOpen = dashboard != null && dashboard.IsVisible;
                if (!wantNotify && !dashOpen) return;

                CloudSync.PullSummaryAsync(delegate(TeamSummary summary, string err)
                {
                    if (summary == null) return;
                    app.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (wantNotify) CheckAdminTeamAlerts(summary, cfg);
                        if (dashboard != null && dashboard.IsVisible) dashboard.RefreshData();
                    }));
                });
            };
            periodicSyncTimer.Start();

            // Periodic 5-minute full snapshot sync for all clients (pushes recent chats + daily/hourly usage)
            var snapshotSyncTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
            snapshotSyncTimer.Tick += delegate { CloudSync.PushSnapshotAsync(); };
            snapshotSyncTimer.Start();

            // One-time background backfill of past 30d Antigravity transcripts for new installs, followed by an initial snapshot sync
            DataStore.BackfillAntigravityHistoryAsync(delegate(int imported)
            {
                CloudSync.PushSnapshotAsync();
                if (imported > 0)
                {
                    app.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (dashboard != null && dashboard.IsVisible) dashboard.RefreshData();
                    }));
                }
            });

            StartWatcher();

            var worker = new Thread(Listen);
            worker.IsBackground = true;
            worker.Name = "QuotaGuardPipe";
            worker.Start();

            bool firstRun = string.IsNullOrWhiteSpace(DataStore.LoadConfig().userName);
            if (showOnStart || firstRun) OpenDashboard();

            // Clean up any leftover files from previous background updates.
            AppUpdater.CleanupStaleFiles();

            // Silently check, download, install, and restart in the background when a newer release exists.
            Action checkForUpdate = delegate
            {
                AppUpdater.CheckAsync(delegate
                {
                    if (AppUpdater.State != UpdateState.Available) return;
                    AppUpdater.DownloadAsync(delegate
                    {
                        if (AppUpdater.State != UpdateState.ReadyToInstall) return;
                        app.Dispatcher.BeginInvoke(new Action(delegate
                        {
                            bool reopenDashboard = (dashboard != null && dashboard.IsVisible);
                            AppUpdater.InstallAndRestart(reopenDashboard, delegate
                            {
                                app.Dispatcher.BeginInvoke(new Action(delegate
                                {
                                    try { Application.Current.Shutdown(); } catch { Environment.Exit(0); }
                                }));
                            });
                        }));
                    });
                });
            };
            checkForUpdate();
            var updatePollTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(15) };
            updatePollTimer.Tick += delegate { checkForUpdate(); };
            updatePollTimer.Start();
        }

        void StartWatcher()
        {
            try
            {
                watcher = new FileSystemWatcher(DataStore.StateDir, "*.json");
                watcher.IncludeSubdirectories = false;
                watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime;
                FileSystemEventHandler onChange = delegate(object s, FileSystemEventArgs e)
                {
                    string fname = e != null ? (e.Name ?? "") : "";
                    if (string.Equals(fname, "team_cache.json", StringComparison.OrdinalIgnoreCase)) return;
                    app.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (dashboard == null || !dashboard.IsVisible) return;
                        refreshDebounce.Stop();
                        refreshDebounce.Start();
                    }));
                };
                watcher.Changed += onChange;
                watcher.Created += onChange;
                watcher.Deleted += onChange;
                watcher.EnableRaisingEvents = true;
            }
            catch { }
        }

        public void UpdateTrayIconTheme()
        {
            try
            {
                var pal = ThemeEngine.Detect();
                string key = pal.Accent.ToString() + "|" + (pal.IsDark ? "D" : "L");
                if (key == lastIconThemeKey && tray.Icon != null) return;
                lastIconThemeKey = key;
                var old = tray.Icon;
                tray.Icon = MarkIcon(pal);
                if (old != null) old.Dispose();
            }
            catch { }
        }

        void ShowTrayMenu()
        {
            if (exiting) return;
            UpdateTrayIconTheme();
            if (trayMenu == null) trayMenu = new TrayMenuWindow(this);
            if (trayMenu.IsVisible)
            {
                trayMenu.Hide();
                return;
            }
            trayMenu.ShowAtCursor();
        }

        public void ToggleSnoozeFromTray()
        {
            var cfg = DataStore.LoadConfig();
            if (DataStore.IsMuted(cfg))
            {
                cfg.mutedUntil = "";
                cfg.showPopups = true;
            }
            else
            {
                cfg.mutedUntil = DateTimeOffset.UtcNow.AddMinutes(30).ToString("o", CultureInfo.InvariantCulture);
            }
            DataStore.SaveConfig(cfg);
            if (dashboard != null && dashboard.IsVisible) dashboard.RefreshData();
        }

        public void OpenDashboard()
        {
            if (exiting) return;
            if (dashboard == null) dashboard = new DashboardWindow(this);
            if (!dashboard.IsVisible) dashboard.Show();
            if (dashboard.WindowState == WindowState.Minimized) dashboard.WindowState = WindowState.Normal;
            dashboard.Activate();
            app.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (dashboard != null && dashboard.IsVisible)
                {
                    dashboard.RefreshData();
                    dashboard.SyncWithCloud(false);
                }
            }), DispatcherPriority.Background);
        }

        static System.Drawing.Icon MarkIcon(ThemePalette pal)
        {
            var accent = pal != null ? pal.Accent : Color.FromRgb(66, 30, 117);
            var stroke = pal != null && pal.IsDark ? DrawingColor.FromArgb(244, 244, 247) : DrawingColor.FromArgb(241, 242, 253);
            using (var bmp = new System.Drawing.Bitmap(32, 32))
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            using (var fill = new System.Drawing.SolidBrush(DrawingColor.FromArgb(accent.R, accent.G, accent.B)))
            using (var pen = new System.Drawing.Pen(stroke, 2))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var shield = new[] { new System.Drawing.Point(16, 1), new System.Drawing.Point(29, 6),
                    new System.Drawing.Point(27, 21), new System.Drawing.Point(16, 31),
                    new System.Drawing.Point(5, 21), new System.Drawing.Point(3, 6) };
                g.FillPolygon(fill, shield);
                g.DrawLines(pen, new[] { new System.Drawing.Point(7, 16), new System.Drawing.Point(12, 16),
                    new System.Drawing.Point(15, 10), new System.Drawing.Point(18, 21),
                    new System.Drawing.Point(21, 15), new System.Drawing.Point(25, 15) });
                IntPtr handle = bmp.GetHicon();
                try { return (System.Drawing.Icon)System.Drawing.Icon.FromHandle(handle).Clone(); }
                finally { DestroyIcon(handle); }
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr handle);

        void Listen()
        {
            while (!exiting)
            {
                NamedPipeServerStream server = null;
                try
                {
                    server = new NamedPipeServerStream("QuotaGuardAlert", PipeDirection.In, 4, PipeTransmissionMode.Byte, PipeOptions.None);
                    server.WaitForConnection();
                    using (var ms = new MemoryStream())
                    {
                        var buffer = new byte[16384];
                        int read;
                        while ((read = server.Read(buffer, 0, buffer.Length)) > 0)
                            ms.Write(buffer, 0, read);
                        string text = Encoding.UTF8.GetString(ms.ToArray()).Trim();
                        if (text.Length == 0) continue;
                        string captured = text;
                        app.Dispatcher.BeginInvoke(new Action(delegate { HandlePipeMessage(captured); }));
                    }
                }
                catch { Thread.Sleep(250); }
                finally { if (server != null) server.Dispose(); }
            }
        }

        void HandlePipeMessage(string raw)
        {
            if (exiting) return;
            if (raw.StartsWith("{"))
            {
                var d = DataStore.TryParseJson(raw);
                if (d != null)
                {
                    string type = DataStore.GetStr(d, "type", "alert");
                    if (type == "show_dashboard")
                    {
                        OpenDashboard();
                        return;
                    }

                    // Push telemetry/alert to Google Drive in background
                    CloudSync.PushPayloadAsync(raw);

                    if (dashboard != null && dashboard.IsVisible) dashboard.RefreshData();
                    if (type == "telemetry") return;

                    var lines = new List<string>();
                    object linesObj;
                    if (d.TryGetValue("lines", out linesObj) && linesObj is System.Collections.IEnumerable)
                    {
                        foreach (object o in (System.Collections.IEnumerable)linesObj)
                            if (o != null && !string.IsNullOrWhiteSpace(o.ToString())) lines.Add(o.ToString());
                    }
                    string sev = DataStore.GetStr(d, "severity", "warning");
                    string tone = DataStore.GetStr(d, "tone", sev == "critical" ? "clay" : "amber");
                    string tag = DataStore.GetStr(d, "tag", sev == "critical" ? "بحرانی" : "مصرف بالا");
                    string convId = DataStore.GetStr(d, "conversationId", "");
                    string chatTitle = DataStore.ResolveChatTitle(convId, DataStore.GetStr(d, "chatTitle", ""));
                    var payload = new AlertPayload
                    {
                        ConversationId = convId,
                        ChatTitle = chatTitle,
                        Model = DataStore.GetStr(d, "model", ""),
                        Headline = DataStore.GetStr(d, "headline", ""),
                        Text = string.Join(Environment.NewLine, lines.ToArray()),
                        Tone = tone,
                        Tag = tag,
                        Suggestion = DataStore.GetStr(d, "suggestion", ""),
                        ActionLabel = DataStore.GetStr(d, "actionLabel", "کپی دستور /compact"),
                        ActionPrompt = DataStore.GetStr(d, "actionPrompt", "/compact"),
                        PressureLevel = DataStore.GetStr(d, "pressureLevel", sev == "critical" ? "critical" : "high"),
                        PressurePercent = DataStore.GetInt(d, "pressurePercent", sev == "critical" ? 92 : 68),
                        StrictMode = DataStore.GetBool(d, "strictMode", false)
                    };
                    if (lines.Count > 0) ShowAlert(payload);
                    return;
                }
            }
            ShowAlert(new AlertPayload { Text = raw, Tone = "amber", Tag = "مصرف بالا", Headline = "مصرف این گفتگو بالا رفته" });
        }

        void CheckAdminTeamAlerts(TeamSummary summary, GuardConfig cfg)
        {
            if (summary == null || summary.Alerts == null) return;
            if (!remoteAlertsSeeded)
            {
                foreach (var a in summary.Alerts)
                    seenRemoteAlerts.Add(AlertKey(a));
                remoteAlertsSeeded = true;
                return;
            }
            if (DataStore.IsMuted(cfg)) return;

            for (int i = 0; i < summary.Alerts.Count; i++)
            {
                var a = summary.Alerts[i];
                string key = AlertKey(a);
                if (seenRemoteAlerts.Contains(key)) continue;
                seenRemoteAlerts.Add(key);

                bool isSelf = string.Equals(a.UserName ?? "", cfg.userName ?? "", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(a.MachineId ?? "", cfg.machineId ?? "", StringComparison.OrdinalIgnoreCase);
                if (isSelf) continue;

                bool isCrit = string.Equals(a.Severity, "critical", StringComparison.OrdinalIgnoreCase);
                bool isInfo = string.Equals(a.Severity, "info", StringComparison.OrdinalIgnoreCase);
                string body = !string.IsNullOrWhiteSpace(a.BurnReason)
                    ? a.BurnReason
                    : (a.Lines != null && a.Lines.Count > 0 ? a.Lines[0] : "مصرف این گفتگو بالا رفته است.");
                ShowAlert(new AlertPayload
                {
                    ConversationId = a.ConversationId ?? "",
                    ChatTitle = (a.UserName ?? "کاربر") + (!string.IsNullOrWhiteSpace(a.ChatTitle) ? " · " + a.ChatTitle : ""),
                    Model = a.Model ?? "",
                    Headline = isCrit ? "هشدار بحرانی تیم" : isInfo ? "اعلان جدید تیم" : "هشدار مصرف تیم",
                    Text = body,
                    Tone = isCrit ? "clay" : isInfo ? "blue" : "amber",
                    Tag = isCrit ? "بحرانی" : isInfo ? "ایمیل جدید" : "مصرف بالا",
                    PressurePercent = isCrit ? 92 : isInfo ? 35 : 68
                });
                break;
            }
        }

        static string AlertKey(HistoryItem a)
        {
            return (a.UserName ?? "") + "|" + (a.MachineId ?? "") + "|" + (a.ConversationId ?? "") + "|" + a.Timestamp.ToUniversalTime().Ticks;
        }

        public void ShowAlert(AlertPayload payload)
        {
            if (exiting || payload == null) return;
            if (card == null) card = new AlertCard(this);
            card.Present(payload);
        }

        public void Snooze30Minutes()
        {
            var cfg = DataStore.LoadConfig();
            cfg.mutedUntil = DateTimeOffset.UtcNow.AddMinutes(30).ToString("o", CultureInfo.InvariantCulture);
            DataStore.SaveConfig(cfg);
            if (dashboard != null && dashboard.IsVisible) dashboard.RefreshData();
        }

        public void RefreshDashboardIfOpen()
        {
            if (dashboard != null && dashboard.IsVisible) dashboard.RefreshData();
        }

        public void Shutdown()
        {
            exiting = true;
            if (periodicSyncTimer != null) periodicSyncTimer.Stop();
            if (watcher != null) { watcher.EnableRaisingEvents = false; watcher.Dispose(); }
            tray.Visible = false;
            tray.Dispose();
            if (trayMenu != null) trayMenu.CloseForExit();
            if (card != null) card.CloseForExit();
            if (dashboard != null) dashboard.CloseForExit();
            app.Shutdown();
        }
    }

    sealed class MascotController
    {
        struct AlertFace
        {
            public double LeftH, RightH, Gap, Lean;
            public string TapGesture;
            public string BodyMotion;
            public AlertFace(double l, double r, double g, double lean, string tap, string body)
            {
                LeftH = l; RightH = r; Gap = g; Lean = lean; TapGesture = tap; BodyMotion = body;
            }
        }

        struct EyePose
        {
            public double X, Y, LeftScale, RightScale;
            public EyePose(double x, double y, double l, double r)
            {
                X = x; Y = y; LeftScale = l; RightScale = r;
            }
        }

        struct BodyKey
        {
            public double T, X, Y, Sx, Sy, Rot;
            public BodyKey(double t, double x, double y, double sx, double sy, double rot)
            {
                T = t; X = x; Y = y; Sx = sx; Sy = sy; Rot = rot;
            }
        }

        sealed class SceneScore
        {
            public double DurationMs;
            public string[] Sequence;
            public SceneScore(double ms, params string[] seq) { DurationMs = ms; Sequence = seq; }
        }

        static readonly Dictionary<string, AlertFace> Faces = new Dictionary<string, AlertFace>
        {
            { "gauge",  new AlertFace(7.0, 7.0, 4.8, -2, "reassure", "tilt") },
            { "switch", new AlertFace(7.5, 6.7, 4.0,  2, "inspect",  "turn") },
            { "chat",   new AlertFace(7.0, 6.6, 4.4, -2, "reassure", "stretch") },
            { "pages",  new AlertFace(6.8, 7.3, 3.8, -3, "inspect",  "lookBack") },
            { "stack",  new AlertFace(5.6, 5.6, 4.7,  0, "reassure", "sink") },
            { "search", new AlertFace(7.6, 6.8, 5.0, -2, "inspect",  "scan") },
            { "image",  new AlertFace(7.8, 5.9, 3.6, -4, "inspect",  "peek") },
            { "output", new AlertFace(6.4, 6.9, 4.5,  2, "inspect",  "read") },
            { "text",   new AlertFace(6.3, 6.3, 3.6, -1, "reassure", "squash") },
            { "fold",   new AlertFace(6.4, 6.0, 3.8,  3, "reassure", "nod") },
            { "bolt",   new AlertFace(7.8, 7.8, 4.8,  0, "reassure", "brace") },
            { "merge",  new AlertFace(6.6, 7.4, 4.6, -3, "conduct",  "balance") },
            { "rest",   new AlertFace(7.5, 7.5, 4.0,  0, "wink",     "rest") },
            { "pair",   new AlertFace(7.5, 7.5, 5.0,  0, "conduct",  "turn") },
            { "focus",  new AlertFace(6.6, 6.6, 3.2,  0, "inspect",  "tilt") },
            { "done",   new AlertFace(6.2, 6.2, 4.0,  0, "hello",    "nod") }
        };

        static readonly Dictionary<string, EyePose> EyePoses = new Dictionary<string, EyePose>
        {
            { "notice",    new EyePose( 0.0, -0.8, 1.14, 1.14) },
            { "weigh",     new EyePose( 0.0,  1.0, 0.78, 0.78) },
            { "left",      new EyePose(-2.0,  0.0, 1.00, 0.88) },
            { "right",     new EyePose( 2.0,  0.0, 0.88, 1.00) },
            { "near",      new EyePose( 1.0, -1.0, 1.18, 0.80) },
            { "down",      new EyePose( 0.0,  2.0, 0.86, 0.86) },
            { "narrow",    new EyePose( 0.0,  0.0, 0.63, 0.63) },
            { "lift",      new EyePose( 0.0, -2.0, 1.18, 1.18) },
            { "settle",    new EyePose( 0.0,  0.0, 1.00, 1.00) },
            { "lineStart", new EyePose( 2.0, -1.0, 0.88, 0.88) },
            { "lineEnd",   new EyePose(-2.0,  1.0, 0.88, 0.88) },
            { "nod",       new EyePose( 0.0,  1.5, 0.57, 0.57) }
        };

        static readonly Dictionary<string, SceneScore> Scores = new Dictionary<string, SceneScore>
        {
            { "gauge",  new SceneScore(1080, "notice", "weigh", "settle") },
            { "switch", new SceneScore( 980, "left", "narrow", "right") },
            { "chat",   new SceneScore(1250, "lineStart", "lineEnd", "down") },
            { "pages",  new SceneScore(1320, "down", "lift", "lineEnd") },
            { "stack",  new SceneScore(1460, "lift", "weigh", "down", "narrow") },
            { "search", new SceneScore(1400, "left", "right", "near", "settle") },
            { "image",  new SceneScore(1250, "near", "lift", "narrow") },
            { "output", new SceneScore(1270, "lineStart", "lineEnd", "lineStart", "down") },
            { "text",   new SceneScore(1180, "lineStart", "lineEnd", "narrow") },
            { "fold",   new SceneScore(1350, "left", "right", "narrow", "nod") },
            { "bolt",   new SceneScore(1280, "notice", "weigh", "nod") },
            { "merge",  new SceneScore(1500, "left", "right", "near", "weigh") },
            { "rest",   new SceneScore( 900, "weigh", "settle") },
            { "pair",   new SceneScore(1480, "left", "right", "left", "right") },
            { "focus",  new SceneScore(1150, "near", "narrow", "settle") },
            { "done",   new SceneScore( 760, "nod", "settle") }
        };

        static readonly Dictionary<string, BodyKey[]> BodyMotions = new Dictionary<string, BodyKey[]>
        {
            { "tilt",        new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.38,0,-2,1,1,-12), new BodyKey(0.70,0,-2,1,1,-12), new BodyKey(1,0,0,1,1,0) } },
            { "turn",        new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.38,1,0,0.82,1,4), new BodyKey(0.70,1,0,0.82,1,4), new BodyKey(1,0,0,1,1,0) } },
            { "stretch",     new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.38,0,-2,0.92,1.12,0), new BodyKey(0.70,0,-2,0.92,1.12,0), new BodyKey(1,0,0,1,1,0) } },
            { "lookBack",    new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.38,4,0,1,1,9), new BodyKey(0.70,4,0,1,1,9), new BodyKey(1,0,0,1,1,0) } },
            { "sink",        new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.38,0,3.5,1.08,0.87,0), new BodyKey(0.70,0,3.5,1.08,0.87,0), new BodyKey(1,0,0,1,1,0) } },
            { "scan",        new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.38,-4.5,0,1,1,-5), new BodyKey(0.70,4,0,1,1,3), new BodyKey(1,0,0,1,1,0) } },
            { "peek",        new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.38,0,-4.5,1,1,7), new BodyKey(0.70,0,-4.5,1,1,7), new BodyKey(1,0,0,1,1,0) } },
            { "read",        new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.38,0,2.5,1,1,10), new BodyKey(0.70,0,2.5,1,1,10), new BodyKey(1,0,0,1,1,0) } },
            { "squash",      new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.38,0,1,1.15,0.85,0), new BodyKey(0.70,0,1,1.15,0.85,0), new BodyKey(1,0,0,1,1,0) } },
            { "nod",         new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.38,0,2.5,1.02,0.92,0), new BodyKey(0.70,0,2.5,1.02,0.92,0), new BodyKey(1,0,0,1,1,0) } },
            { "brace",       new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.38,0,0.5,1.12,0.91,-7), new BodyKey(0.70,0,0.5,1.12,0.91,-7), new BodyKey(1,0,0,1,1,0) } },
            { "balance",     new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.38,0,0,1,1,13), new BodyKey(0.70,0,0,1,1,-9), new BodyKey(1,0,0,1,1,0) } },
            { "rest",        new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.45,0,-1,1,1,-4), new BodyKey(1,0,0,1,1,0) } },
            { "recoil",      new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.30,0,-2,0.92,1.12,0), new BodyKey(0.68,0,0,1.05,0.95,0), new BodyKey(1,0,0,1,1,0) } },
            { "stretchWake", new[] { new BodyKey(0,0,0,1,0.9,-3), new BodyKey(0.50,0,-1.5,0.94,1.12,2), new BodyKey(1,0,0,1,1,0) } },
            { "inspect",     new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.33,0,-1,1,1,-4), new BodyKey(0.68,0,0,1,1,3), new BodyKey(1,0,0,1,1,0) } },
            { "reassure",    new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.28,0,1,1.03,0.92,0), new BodyKey(0.55,0,0,1,1,0), new BodyKey(0.78,0,0.5,1.02,0.96,0), new BodyKey(1,0,0,1,1,0) } },
            { "conduct",     new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.33,-2,0,1,1,-4), new BodyKey(0.68,2,0,1,1,4), new BodyKey(1,0,0,1,1,0) } },
            { "nuzzle",      new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.25,0,-1,1,1,-5), new BodyKey(0.50,0,-0.5,1,1,-2.5), new BodyKey(0.75,0,-1,1,1,-5), new BodyKey(1,0,0,1,1,0) } },
            { "hello",       new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.33,0,0,1,1,-5), new BodyKey(0.68,0,0,1,1,4), new BodyKey(1,0,0,1,1,0) } },
            { "hop",         new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.28,0,1,1.12,0.86,0), new BodyKey(0.62,0,-5.5,0.96,1.06,3), new BodyKey(1,0,0,1,1,0) } },
            { "wink",        new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.36,0,0,1.05,0.94,-6), new BodyKey(0.70,0,0,1.02,0.98,-3), new BodyKey(1,0,0,1,1,0) } },
            { "shimmy",      new[] { new BodyKey(0,0,0,1,1,0), new BodyKey(0.25,0,0,1,1,6), new BodyKey(0.50,0,0,1,1,-5), new BodyKey(0.75,0,0,1,1,3), new BodyKey(1,0,0,1,1,0) } }
        };

        readonly Window owner;
        readonly Grid host;
        readonly double size;
        readonly double unitScale;
        readonly bool allowDeepSleep;

        readonly Ellipse topWisp;
        readonly GradientStop topWispStop0;
        readonly GradientStop topWispStop1;
        readonly TranslateTransform topWispTrans;
        readonly ScaleTransform topWispScale;
        readonly RotateTransform topWispRot;

        readonly Ellipse bottomGlow;
        readonly ScaleTransform bottomGlowScale;
        readonly TranslateTransform spectrumTrans;

        readonly Grid bodyGrid;
        readonly ScaleTransform bodyScale;
        readonly RotateTransform bodyRot;
        readonly TranslateTransform bodyTrans;

        readonly TranslateTransform eyesGazeTrans;
        readonly Border leftEye;
        readonly Border rightEye;
        readonly ScaleTransform leftEyeScale;
        readonly ScaleTransform rightEyeScale;
        readonly TranslateTransform leftEyeTrans;
        readonly TranslateTransform rightEyeTrans;

        readonly DispatcherTimer tickTimer;
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly Random rng = new Random();
        readonly HashSet<string> acknowledged = new HashSet<string>();
        readonly List<string> recentPhrases = new List<string>();
        readonly List<double> recentTaps = new List<double>();

        string currentKind = "rest";
        string currentTone = "neutral";
        bool forcedSleep;
        bool isPressed;
        int familiarity;

        // Smooth visual targets & current values
        Color curGlowColor = Color.FromRgb(121, 116, 129);
        Color tgtGlowColor = Color.FromRgb(121, 116, 129);
        double curLeftH = 7.5, curRightH = 7.5, curGap = 4.0, curLean = 0.0;
        double tgtLeftH = 7.5, tgtRightH = 7.5, tgtGap = 4.0, tgtLean = 0.0;
        double curGx, curGy, tgtGx, tgtGy;
        double curSaccX, curSaccY, tgtSaccX, tgtSaccY;
        double curTrailX, curTrailY, tgtTrailX, tgtTrailY;
        double curMoodLid = 1.0, tgtMoodLid = 1.0;

        // Active one-shot animations
        BodyKey[] activeBody;
        double activeBodyStartMs;
        double activeBodyDurMs;

        EyePose[] activeEyes;
        double activeEyesStartMs;
        double activeEyesDurMs;

        double winkStartMs = -1;
        double blinkStartMs = -1;
        double blinkDurMs = 150;
        double nextBlinkMs = 2400;
        bool doubleBlinkPending;
        double nextSaccadeMs = 1800;

        // Mood & interaction timers
        double moodUntilMs;
        double lastActivityMs;
        double lastHoverReactMs = -10000;
        double lastSurpriseMs = -10000;
        double pressDownMs = -1;
        bool pressPetted;
        Point prevMousePt;
        double prevMouseMs = -1;
        int restState; // 0 = awake, 1 = drowsy, 2 = sleep

        MascotController(Window owner, Grid host, double size, bool allowDeepSleep, bool showTopWisp)
        {
            this.owner = owner;
            this.host = host;
            this.size = size;
            this.unitScale = size / 32.0;
            this.allowDeepSleep = allowDeepSleep;
            this.lastActivityMs = 0;

            host.Children.Clear();
            host.FlowDirection = FlowDirection.LeftToRight;
            host.ClipToBounds = false;

            // 1. Upper diffuse status wisp (trails gaze & drag, carries alert color — optional)
            topWispStop0 = new GradientStop(curGlowColor, 0.0);
            topWispStop1 = new GradientStop(Color.FromArgb(160, curGlowColor.R, curGlowColor.G, curGlowColor.B), 0.48);
            var wispBrush = new RadialGradientBrush();
            wispBrush.GradientOrigin = new Point(0.45, 0.58);
            wispBrush.Center = new Point(0.5, 0.55);
            wispBrush.RadiusX = 0.55;
            wispBrush.RadiusY = 0.55;
            wispBrush.GradientStops.Add(topWispStop0);
            wispBrush.GradientStops.Add(topWispStop1);
            wispBrush.GradientStops.Add(new GradientStop(Colors.Transparent, 1.0));

            topWispScale = new ScaleTransform(1, 1);
            topWispRot = new RotateTransform(0);
            topWispTrans = new TranslateTransform(0, 0);
            var wispTg = new TransformGroup();
            wispTg.Children.Add(topWispScale);
            wispTg.Children.Add(topWispRot);
            wispTg.Children.Add(topWispTrans);

            topWisp = new Ellipse
            {
                Width = size * 1.15,
                Height = size * 0.52,
                Fill = wispBrush,
                Opacity = 0.42,
                Visibility = showTopWisp ? Visibility.Visible : Visibility.Collapsed,
                IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -size * 0.30, 0, 0),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = wispTg,
                Effect = new BlurEffect { Radius = 7 }
            };
            host.Children.Add(topWisp);

            // 2. Scrolling pastel rainbow spectrum brush (shared by bottom edge + reflection)
            spectrumTrans = new TranslateTransform(0, 0);
            var spectrumBrush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0.5),
                EndPoint = new Point(2, 0.5),
                RelativeTransform = spectrumTrans
            };
            spectrumBrush.GradientStops.Add(new GradientStop(Color.FromRgb(121, 155, 255), 0.00));
            spectrumBrush.GradientStops.Add(new GradientStop(Color.FromRgb(179, 147, 255), 0.14));
            spectrumBrush.GradientStops.Add(new GradientStop(Color.FromRgb(247, 164, 190), 0.26));
            spectrumBrush.GradientStops.Add(new GradientStop(Color.FromRgb(140, 221, 207), 0.39));
            spectrumBrush.GradientStops.Add(new GradientStop(Color.FromRgb(121, 155, 255), 0.50));
            spectrumBrush.GradientStops.Add(new GradientStop(Color.FromRgb(179, 147, 255), 0.64));
            spectrumBrush.GradientStops.Add(new GradientStop(Color.FromRgb(247, 164, 190), 0.76));
            spectrumBrush.GradientStops.Add(new GradientStop(Color.FromRgb(140, 221, 207), 0.89));
            spectrumBrush.GradientStops.Add(new GradientStop(Color.FromRgb(121, 155, 255), 1.00));

            bottomGlowScale = new ScaleTransform(1, 1);
            bottomGlow = new Ellipse
            {
                Width = Math.Max(14, size - 8),
                Height = 4.5,
                Fill = spectrumBrush,
                Opacity = 0.36,
                IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, -2.5),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = bottomGlowScale,
                Effect = new BlurEffect { Radius = 5 }
            };
            host.Children.Add(bottomGlow);

            // 3. Main body joint (lean + gestures + tactile press)
            bodyScale = new ScaleTransform(1, 1);
            bodyRot = new RotateTransform(0);
            bodyTrans = new TranslateTransform(0, 0);
            var bodyTg = new TransformGroup();
            bodyTg.Children.Add(bodyScale);
            bodyTg.Children.Add(bodyRot);
            bodyTg.Children.Add(bodyTrans);

            bodyGrid = new Grid
            {
                Width = size,
                Height = size,
                RenderTransformOrigin = new Point(0.5, 0.85),
                RenderTransform = bodyTg
            };

            double radius = size * 0.3125;
            var shell = new Border
            {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(radius),
                Background = new SolidColorBrush(Color.FromRgb(54, 51, 78)),
                Clip = new RectangleGeometry(new Rect(0, 0, size, size), radius, radius)
            };

            var shellInner = new Grid();
            shellInner.Children.Add(new Rectangle
            {
                Height = 3.0,
                VerticalAlignment = VerticalAlignment.Bottom,
                Fill = spectrumBrush,
                IsHitTestVisible = false
            });

            // Eyes layer
            eyesGazeTrans = new TranslateTransform(0, 0);
            var eyesGrid = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                RenderTransform = eyesGazeTrans
            };

            leftEyeScale = new ScaleTransform(1, 1);
            leftEyeTrans = new TranslateTransform(-4 * unitScale, 0);
            var ltg = new TransformGroup();
            ltg.Children.Add(leftEyeScale);
            ltg.Children.Add(leftEyeTrans);

            leftEye = new Border
            {
                Width = 4.0 * unitScale,
                Height = 7.5 * unitScale,
                CornerRadius = new CornerRadius(2.0 * unitScale),
                Background = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = ltg
            };

            rightEyeScale = new ScaleTransform(1, 1);
            rightEyeTrans = new TranslateTransform(4 * unitScale, 0);
            var rtg = new TransformGroup();
            rtg.Children.Add(rightEyeScale);
            rtg.Children.Add(rightEyeTrans);

            rightEye = new Border
            {
                Width = 4.0 * unitScale,
                Height = 7.5 * unitScale,
                CornerRadius = new CornerRadius(2.0 * unitScale),
                Background = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = rtg
            };

            eyesGrid.Children.Add(leftEye);
            eyesGrid.Children.Add(rightEye);
            shellInner.Children.Add(eyesGrid);
            shell.Child = shellInner;
            bodyGrid.Children.Add(shell);
            host.Children.Add(bodyGrid);

            WireInteractions();

            tickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
            tickTimer.Tick += OnTick;

            owner.IsVisibleChanged += delegate
            {
                if (owner.IsVisible)
                {
                    Wake();
                    if (!tickTimer.IsEnabled) tickTimer.Start();
                }
                else
                {
                    tickTimer.Stop();
                    RelaxGaze();
                }
            };
            owner.Closed += delegate { tickTimer.Stop(); };

            if (owner.IsVisible) tickTimer.Start();
            ApplyStaticPose();
        }

        public static MascotController Attach(Window owner, Grid host, double size, bool allowDeepSleep, bool showTopWisp)
        {
            if (owner == null || host == null) return null;
            return new MascotController(owner, host, size, allowDeepSleep, showTopWisp);
        }

        void WireInteractions()
        {
            host.MouseEnter += delegate
            {
                Wake();
                double now = clock.ElapsedMilliseconds;
                if (!isPressed && now - lastHoverReactMs > 2400 && !IsScenePlaying(now))
                {
                    lastHoverReactMs = now;
                    PlayGesture(familiarity >= 2 ? "nuzzle" : "hello", 460);
                    SetTempLid(0.84, 520);
                }
            };

            host.MouseLeave += delegate
            {
                isPressed = false;
                pressDownMs = -1;
            };

            host.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                Wake();
                isPressed = true;
                pressPetted = false;
                pressDownMs = clock.ElapsedMilliseconds;
            };

            host.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (!isPressed) return;
                e.Handled = true;
                isPressed = false;
                pressDownMs = -1;
                if (!pressPetted) OnTap();
            };

            owner.PreviewMouseMove += delegate(object s, MouseEventArgs e)
            {
                if (!owner.IsVisible) return;
                double now = clock.ElapsedMilliseconds;
                Point pt = e.GetPosition(owner);

                if (prevMouseMs >= 0)
                {
                    double dt = now - prevMouseMs;
                    double moveDist = Math.Sqrt((pt.X - prevMousePt.X) * (pt.X - prevMousePt.X) + (pt.Y - prevMousePt.Y) * (pt.Y - prevMousePt.Y));
                    if (moveDist > 2.5) Wake();

                    // Surprise recoil/wink on brisk cursor sweep toward the character
                    if (dt > 0 && dt < 130 && moveDist > 68 && moveDist / dt > 1.2 && now - lastSurpriseMs > 7000 && !isPressed && !IsScenePlaying(now))
                    {
                        Point center = GetHostCenterInWindow();
                        double distNow = Dist(center, pt);
                        double distPrev = Dist(center, prevMousePt);
                        if (distNow < 76 && distPrev > 105)
                        {
                            lastSurpriseMs = now;
                            if (familiarity >= 2)
                            {
                                PlayGesture("wink", 440);
                                winkStartMs = now;
                            }
                            else
                            {
                                PlayGesture("recoil", 440);
                                SetTempLid(1.16, 480);
                            }
                        }
                    }
                }
                prevMousePt = pt;
                prevMouseMs = now;

                if (!IsScenePlaying(now)) AimAtWindowPoint(pt);
            };

            owner.MouseLeave += delegate { RelaxGaze(); };
            owner.Deactivated += delegate { RelaxGaze(); };
            owner.PreviewKeyDown += delegate { Wake(); };
        }

        public void SetDragInertia(double dx, double dy)
        {
            tgtTrailX = Clamp(-dx * 0.45, -5.0, 5.0);
            tgtTrailY = Clamp(-dy * 0.35, -3.0, 3.0);
        }

        public void ClearDragInertia()
        {
            tgtTrailX = 0;
            tgtTrailY = 0;
        }

        public void LookAtElement(FrameworkElement target, double moodLid)
        {
            if (target == null || !owner.IsVisible || !target.IsVisible) return;
            try
            {
                Point p = target.TranslatePoint(new Point(target.ActualWidth * 0.5, target.ActualHeight * 0.5), owner);
                AimAtWindowPoint(p);
                if (moodLid > 0) SetTempLid(moodLid, 900);
            }
            catch { }
        }

        public void MarkAcknowledged()
        {
            if (!string.IsNullOrEmpty(currentKind)) acknowledged.Add(currentKind);
        }

        public void SetStatus(string kind, string tone, bool playEntrance)
        {
            if (string.IsNullOrEmpty(kind) || !Faces.ContainsKey(kind)) kind = "rest";
            if (string.IsNullOrEmpty(tone)) tone = "neutral";

            bool changed = currentKind != kind || currentTone != tone;
            currentKind = kind;
            currentTone = tone;
            forcedSleep = false;

            AlertFace f = Faces[kind];
            tgtLeftH = f.LeftH;
            tgtRightH = f.RightH;
            tgtGap = f.Gap;
            tgtLean = f.Lean;
            tgtGlowColor = ResolveGlowColor(tone, kind);

            Wake();

            if (!SystemParameters.ClientAreaAnimation)
            {
                ApplyStaticPose();
                return;
            }

            if (playEntrance)
            {
                PlayScene(kind, acknowledged.Contains(kind));
            }
            else if (changed)
            {
                PlayGesture(f.BodyMotion, 640);
            }
        }

        public void SetSleeping(bool sleep)
        {
            forcedSleep = sleep;
            if (sleep)
            {
                currentKind = "rest";
                currentTone = "neutral";
                AlertFace f = Faces["rest"];
                tgtLeftH = f.LeftH;
                tgtRightH = f.RightH;
                tgtGap = f.Gap;
                tgtLean = -6.0;
                tgtGlowColor = ResolveGlowColor("neutral", "rest");
                restState = 2;
                RelaxGaze();
            }
            else if (restState == 2)
            {
                Wake();
            }
        }

        public void PlayDismissNod()
        {
            MarkAcknowledged();
            currentKind = "done";
            currentTone = "done";
            AlertFace f = Faces["done"];
            tgtLeftH = f.LeftH;
            tgtRightH = f.RightH;
            tgtGap = f.Gap;
            tgtLean = 0;
            tgtGlowColor = ResolveGlowColor("done", "done");
            PlayGesture("nod", 240);
            PlayEyeSequence(new[] { "nod", "settle" }, 240);
        }

        public static string ResolveAlertKind(AlertPayload payload)
        {
            if (payload == null) return "gauge";
            string all = ((payload.Tag ?? "") + " " + (payload.Headline ?? "") + " " + (payload.Text ?? "")).Trim();
            string tone = (payload.Tone ?? "amber").ToLowerInvariant();

            if (all.Contains("هماهنگ") || all.Contains("ارکستریتور")) return "pair";
            if (all.Contains("تغییر مدل")) return "switch";
            if (all.Contains("جست‌وجو") || all.Contains("جستجو")) return "search";
            if (all.Contains("تصویر") || all.Contains("تصاویر")) return "image";
            if (all.Contains("چند عامل") || all.Contains("چند هشدار")) return "merge";
            if (tone == "clay" && (all.Contains("جمع‌بندی") || all.Contains("خلاصه"))) return "fold";
            if (all.Contains("مدل سنگین") && (all.Contains("طولانی") || tone == "clay")) return "bolt";
            if (all.Contains("مدل سنگین") || all.Contains("پرمصرف")) return "gauge";
            if (all.Contains("دقت بالا")) return "focus";
            if (all.Contains("خروجی") || all.Contains("تکرار خطا") || all.Contains("اجرای دستور")) return "output";
            if (all.Contains("پیام") && all.Contains("طولانی")) return "text";
            if (all.Contains("طولانی")) return "chat";
            if (tone == "clay" || all.Contains("بحرانی")) return "stack";
            if (all.Contains("حجم") || all.Contains("زیاد")) return "pages";
            if (tone == "blue") return "switch";
            return "gauge";
        }

        static Color ResolveGlowColor(string tone, string kind)
        {
            if (kind == "done" || tone == "done") return Color.FromRgb(48, 112, 82);   // #307052
            if (tone == "blue") return Color.FromRgb(50, 100, 141);                   // #32648d
            if (tone == "amber") return Color.FromRgb(150, 96, 21);                   // #966015
            if (tone == "clay") return Color.FromRgb(165, 59, 54);                    // #a53b36
            return Color.FromRgb(121, 116, 129);                                      // #797481
        }

        void OnTap()
        {
            double now = clock.ElapsedMilliseconds;
            recentTaps.RemoveAll(t => now - t > 1500);
            recentTaps.Add(now);

            if (recentTaps.Count >= 8)
            {
                PlayGesture("shimmy", 520);
                PlayEyeSequence(new[] { "narrow", "weigh", "settle" }, 700);
                SetTempLid(0.72, 1100);
                return;
            }
            if (recentTaps.Count >= 5)
            {
                PlayGesture("shimmy", 580);
                PlayEyeSequence(new[] { "left", "right", "near", "settle" }, 760);
                return;
            }

            bool quick = recentTaps.Count >= 2 && (now - recentTaps[recentTaps.Count - 2]) < 680;
            AlertFace f = Faces.ContainsKey(currentKind) ? Faces[currentKind] : Faces["rest"];
            PlayGesture(f.TapGesture, 460);
            if (f.TapGesture == "wink") winkStartMs = now;

            string[] beats = BuildResponseBeats(currentKind, quick);
            PlayEyeSequence(beats, quick ? 340 : 600);
        }

        string[] BuildResponseBeats(string kind, bool quick)
        {
            SceneScore sc = Scores.ContainsKey(kind) ? Scores[kind] : Scores["rest"];
            var sig = new List<string>();
            for (int i = 0; i < sc.Sequence.Length; i++)
                if (sc.Sequence[i] != "settle") sig.Add(sc.Sequence[i]);
            if (sig.Count == 0) sig.Add("weigh");

            string[] attention = new[] { "notice", "near", "lift" };
            string[] answers = currentTone == "clay" ? new[] { "weigh", "narrow", "nod" } : new[] { "nod", "notice", "weigh" };
            var patterns = new List<string>();

            for (int a = 0; a < attention.Length; a++)
            {
                for (int b = 0; b < answers.Length; b++)
                {
                    string cue = sig[(a + b) % sig.Count];
                    var raw = quick ? new[] { cue, answers[b] } : new[] { attention[a], cue, answers[b] };
                    var dedup = new List<string>();
                    for (int i = 0; i < raw.Length; i++)
                        if (dedup.Count == 0 || dedup[dedup.Count - 1] != raw[i]) dedup.Add(raw[i]);
                    string phrase = string.Join(" ", dedup.ToArray());
                    if (!patterns.Contains(phrase)) patterns.Add(phrase);
                }
            }

            var pool = new List<string>();
            for (int i = 0; i < patterns.Count; i++)
                if (!recentPhrases.Contains(patterns[i])) pool.Add(patterns[i]);
            if (pool.Count == 0) pool = patterns;

            string chosen = pool[rng.Next(pool.Count)];
            recentPhrases.Add(chosen);
            if (recentPhrases.Count > 4) recentPhrases.RemoveAt(0);

            string[] parts = chosen.Split(' ');
            var result = new string[parts.Length + 1];
            Array.Copy(parts, result, parts.Length);
            result[parts.Length] = "settle";
            return result;
        }

        void PlayScene(string kind, bool familiar)
        {
            SceneScore sc = Scores.ContainsKey(kind) ? Scores[kind] : Scores["rest"];
            AlertFace f = Faces.ContainsKey(kind) ? Faces[kind] : Faces["rest"];
            double dur = familiar ? 620 : sc.DurationMs;

            string[] seq;
            if (familiar)
            {
                seq = BuildResponseBeats(kind, true);
            }
            else
            {
                seq = new string[sc.Sequence.Length + 1];
                Array.Copy(sc.Sequence, seq, sc.Sequence.Length);
                seq[sc.Sequence.Length] = "settle";
            }

            PlayEyeSequence(seq, dur);
            PlayGesture(familiar ? "nod" : f.BodyMotion, dur);
        }

        void PlayGesture(string name, double durationMs)
        {
            if (!SystemParameters.ClientAreaAnimation) return;
            BodyKey[] keys;
            if (!BodyMotions.TryGetValue(name, out keys)) return;
            activeBody = keys;
            activeBodyStartMs = clock.ElapsedMilliseconds;
            activeBodyDurMs = Math.Max(160, durationMs);
        }

        void PlayEyeSequence(string[] poseNames, double durationMs)
        {
            if (!SystemParameters.ClientAreaAnimation || poseNames == null || poseNames.Length == 0) return;
            var poses = new EyePose[poseNames.Length];
            for (int i = 0; i < poseNames.Length; i++)
            {
                EyePose ep;
                poses[i] = EyePoses.TryGetValue(poseNames[i], out ep) ? ep : EyePoses["settle"];
            }
            activeEyes = poses;
            activeEyesStartMs = clock.ElapsedMilliseconds;
            activeEyesDurMs = Math.Max(180, durationMs);
        }

        bool IsScenePlaying(double now)
        {
            return (activeBody != null && now - activeBodyStartMs < activeBodyDurMs)
                || (activeEyes != null && now - activeEyesStartMs < activeEyesDurMs);
        }

        void SetTempLid(double lid, double ms)
        {
            tgtMoodLid = lid;
            moodUntilMs = clock.ElapsedMilliseconds + ms;
        }

        void Wake()
        {
            double now = clock.ElapsedMilliseconds;
            lastActivityMs = now;
            if (!forcedSleep && restState == 2)
            {
                restState = 0;
                PlayGesture("stretchWake", 500);
            }
            else if (!forcedSleep && restState == 1)
            {
                restState = 0;
            }
        }

        void AimAtWindowPoint(Point pt)
        {
            if (!SystemParameters.ClientAreaAnimation || restState == 2) return;
            Point center = GetHostCenterInWindow();
            double dx = pt.X - center.X;
            double dy = pt.Y - center.Y;
            double d = Math.Sqrt(dx * dx + dy * dy);
            double maxShift = 2.2 * unitScale;
            double mag = Math.Min(1.0, d / Math.Max(28.0, size * 0.85)) * maxShift;
            double ang = Math.Atan2(dy, dx);
            tgtGx = Math.Cos(ang) * mag;
            tgtGy = Math.Sin(ang) * mag;
        }

        void RelaxGaze()
        {
            tgtGx = 0;
            tgtGy = 0;
        }

        Point GetHostCenterInWindow()
        {
            try { return host.TranslatePoint(new Point(size * 0.5, size * 0.5), owner); }
            catch { return new Point(size * 0.5, size * 0.5); }
        }

        void ApplyStaticPose()
        {
            curGlowColor = tgtGlowColor;
            curLeftH = tgtLeftH;
            curRightH = tgtRightH;
            curGap = tgtGap;
            curLean = tgtLean;
            ApplyVisuals(clock.ElapsedMilliseconds, 1.0, 1.0, 0, 0, 0, 0, 1, 1, 0, 1, 1);
        }

        void OnTick(object sender, EventArgs e)
        {
            if (!owner.IsVisible) return;
            double now = clock.ElapsedMilliseconds;
            bool animate = SystemParameters.ClientAreaAnimation;

            // Long-press petting (550ms hold)
            if (isPressed && !pressPetted && pressDownMs > 0 && now - pressDownMs >= 550)
            {
                pressPetted = true;
                familiarity = Math.Min(5, familiarity + 1);
                PlayGesture("nuzzle", 520);
                SetTempLid(0.76, 900);
            }

            // Idle rest logic (stay vigilant on critical clay alerts)
            if (forcedSleep)
            {
                restState = 2;
            }
            else if (currentTone == "clay")
            {
                restState = 0;
            }
            else
            {
                double idle = now - lastActivityMs;
                if (allowDeepSleep && idle >= 45000) { restState = 2; RelaxGaze(); }
                else if (idle >= (allowDeepSleep ? 18000 : 25000)) restState = 1;
                else restState = 0;
            }

            if (now > moodUntilMs) tgtMoodLid = 1.0;

            // Blink scheduling
            if (animate && restState < 2 && now >= nextBlinkMs && blinkStartMs < 0)
            {
                blinkStartMs = now;
                blinkDurMs = restState == 1 ? 260 : 145;
                if (!doubleBlinkPending && rng.NextDouble() < 0.20)
                {
                    doubleBlinkPending = true;
                    nextBlinkMs = now + 230;
                }
                else
                {
                    doubleBlinkPending = false;
                    double baseGap = 2800 + rng.NextDouble() * 3000;
                    if (currentTone == "clay") baseGap *= 0.80;
                    else if (restState == 1) baseGap *= 1.35;
                    nextBlinkMs = now + baseGap;
                }
            }

            // Calm micro-saccades when idle and not tracking pointer
            if (animate && restState < 2 && !IsScenePlaying(now) && now >= nextSaccadeMs)
            {
                nextSaccadeMs = now + 2200 + rng.NextDouble() * 2400;
                if (Math.Abs(tgtGx) < 0.2 && Math.Abs(tgtGy) < 0.2)
                {
                    tgtSaccX = (rng.NextDouble() - 0.5) * 1.1 * unitScale;
                    tgtSaccY = (rng.NextDouble() - 0.5) * 0.7 * unitScale;
                }
                else
                {
                    tgtSaccX = 0;
                    tgtSaccY = 0;
                }
            }

            // Exponential smoothing
            const double kFace = 0.20;
            const double kGaze = 0.24;
            const double kGlow = 0.14;
            curLeftH += (tgtLeftH - curLeftH) * kFace;
            curRightH += (tgtRightH - curRightH) * kFace;
            curGap += (tgtGap - curGap) * kFace;
            double effectiveLean = restState == 2 ? -6.0 : tgtLean;
            curLean += (effectiveLean - curLean) * kFace;

            curGx += (tgtGx - curGx) * kGaze;
            curGy += (tgtGy - curGy) * kGaze;
            curSaccX += (tgtSaccX - curSaccX) * 0.18;
            curSaccY += (tgtSaccY - curSaccY) * 0.18;
            curTrailX += (tgtTrailX - curTrailX) * 0.18;
            curTrailY += (tgtTrailY - curTrailY) * 0.18;

            double restLid = restState == 2 ? 0.16 : restState == 1 ? 0.62 : 1.0;
            double targetLid = Math.Min(restLid, tgtMoodLid);
            curMoodLid += (targetLid - curMoodLid) * 0.18;

            curGlowColor = Color.FromRgb(
                (byte)Clamp(Math.Round(curGlowColor.R + (tgtGlowColor.R - curGlowColor.R) * kGlow), 0, 255),
                (byte)Clamp(Math.Round(curGlowColor.G + (tgtGlowColor.G - curGlowColor.G) * kGlow), 0, 255),
                (byte)Clamp(Math.Round(curGlowColor.B + (tgtGlowColor.B - curGlowColor.B) * kGlow), 0, 255));

            // Blink scale
            double blinkScale = 1.0;
            if (blinkStartMs >= 0)
            {
                double bt = (now - blinkStartMs) / blinkDurMs;
                if (bt >= 1.0) blinkStartMs = -1;
                else
                {
                    double tri = bt < 0.45 ? (bt / 0.45) : (1.0 - (bt - 0.45) / 0.55);
                    blinkScale = 1.0 - 0.90 * EaseInOut(tri);
                }
            }

            // Wink scale (left eye only)
            double winkScaleL = 1.0;
            if (winkStartMs >= 0)
            {
                double wt = (now - winkStartMs) / 280.0;
                if (wt >= 1.0) winkStartMs = -1;
                else
                {
                    double tri = wt < 0.5 ? (wt / 0.5) : (1.0 - (wt - 0.5) / 0.5);
                    winkScaleL = 1.0 - 0.88 * EaseInOut(tri);
                }
            }

            // Evaluate active eye sequence
            double poseX = 0, poseY = 0, poseSL = 1.0, poseSR = 1.0;
            if (activeEyes != null)
            {
                double et = (now - activeEyesStartMs) / activeEyesDurMs;
                if (et >= 1.0) activeEyes = null;
                else SampleEyePoses(activeEyes, et, out poseX, out poseY, out poseSL, out poseSR);
            }

            // Evaluate active body motion
            double bx = 0, by = 0, bsx = 1.0, bsy = 1.0, brot = 0;
            if (activeBody != null)
            {
                double mt = (now - activeBodyStartMs) / activeBodyDurMs;
                if (mt >= 1.0) activeBody = null;
                else SampleBodyKeys(activeBody, mt, out bx, out by, out bsx, out bsy, out brot);
            }

            // Subtle breathing float when resting
            if (animate)
            {
                double breathPeriod = restState == 2 ? 5600.0 : currentTone == "clay" ? 2400.0 : 4000.0;
                double phase = Math.Sin(now * (2.0 * Math.PI / breathPeriod));
                by += -0.65 * (0.5 + 0.5 * phase);
            }

            double pressScale = isPressed ? 0.94 : 1.0;
            ApplyVisuals(now, blinkScale * winkScaleL * poseSL, blinkScale * poseSR, poseX, poseY, bx, by, bsx * pressScale, bsy * pressScale, brot, curMoodLid, animate ? 1.0 : 0.0);
        }

        void ApplyVisuals(double now, double eyeSL, double eyeSR, double poseX, double poseY, double bx, double by, double bsx, double bsy, double brot, double moodLid, double animFactor)
        {
            // Spectrum continuous scroll (13s loop) & bottom reflection breathe (5.3s)
            if (animFactor > 0.5)
            {
                double specPos = (now % 13000.0) / 13000.0;
                spectrumTrans.X = -specPos;
                double refWave = 0.5 + 0.5 * Math.Sin(now * (2.0 * Math.PI / 5300.0));
                bottomGlow.Opacity = 0.30 + 0.16 * refWave;
                bottomGlowScale.ScaleX = 0.96 + 0.08 * refWave;
            }

            // Upper status glow color & drift/trailing
            topWispStop0.Color = curGlowColor;
            topWispStop1.Color = Color.FromArgb(155, curGlowColor.R, curGlowColor.G, curGlowColor.B);
            double wispWave = animFactor > 0.5 ? Math.Sin(now * (2.0 * Math.PI / 7600.0)) : 0;
            double wispWave2 = animFactor > 0.5 ? Math.Cos(now * (2.0 * Math.PI / 7600.0)) : 0;
            topWisp.Opacity = 0.42 + 0.09 * wispWave;
            topWispScale.ScaleX = 1.0 + 0.05 * wispWave;
            topWispScale.ScaleY = 0.96 + 0.06 * wispWave2;
            topWispTrans.X = curTrailX - curGx + 1.0 * wispWave;
            topWispTrans.Y = curTrailY - curGy * 0.45 - 0.5 * wispWave2;
            topWispRot.Angle = -(curGx * 1.4);

            // Body transforms
            bodyScale.ScaleX = bsx;
            bodyScale.ScaleY = bsy;
            bodyRot.Angle = curLean + brot + (curGx * 0.6);
            bodyTrans.X = bx;
            bodyTrans.Y = by;

            // Eyes gaze + proportions + poses
            eyesGazeTrans.X = curGx + curSaccX + poseX * unitScale;
            eyesGazeTrans.Y = curGy + curSaccY + poseY * unitScale;

            double eyeW = 4.0 * unitScale;
            double halfOffset = (curGap * unitScale) * 0.5 + eyeW * 0.5;
            leftEyeTrans.X = -halfOffset;
            rightEyeTrans.X = halfOffset;

            leftEye.Height = Math.Max(2.0, curLeftH * unitScale);
            rightEye.Height = Math.Max(2.0, curRightH * unitScale);

            leftEyeScale.ScaleY = Clamp(eyeSL * moodLid, 0.09, 1.3);
            rightEyeScale.ScaleY = Clamp(eyeSR * moodLid, 0.09, 1.3);
        }

        static void SampleEyePoses(EyePose[] poses, double t, out double x, out double y, out double sl, out double sr)
        {
            if (poses.Length == 1)
            {
                x = poses[0].X; y = poses[0].Y; sl = poses[0].LeftScale; sr = poses[0].RightScale;
                return;
            }
            double scaled = Clamp(t, 0, 1) * (poses.Length - 1);
            int idx = Math.Min(poses.Length - 2, (int)Math.Floor(scaled));
            double f = EaseInOut(scaled - idx);
            EyePose a = poses[idx], b = poses[idx + 1];
            x = a.X + (b.X - a.X) * f;
            y = a.Y + (b.Y - a.Y) * f;
            sl = a.LeftScale + (b.LeftScale - a.LeftScale) * f;
            sr = a.RightScale + (b.RightScale - a.RightScale) * f;
        }

        static void SampleBodyKeys(BodyKey[] keys, double t, out double x, out double y, out double sx, out double sy, out double rot)
        {
            t = Clamp(t, 0, 1);
            int idx = 0;
            while (idx < keys.Length - 2 && t > keys[idx + 1].T) idx++;
            BodyKey a = keys[idx], b = keys[idx + 1];
            double span = Math.Max(0.0001, b.T - a.T);
            double f = EaseInOut(Clamp((t - a.T) / span, 0, 1));
            x = a.X + (b.X - a.X) * f;
            y = a.Y + (b.Y - a.Y) * f;
            sx = a.Sx + (b.Sx - a.Sx) * f;
            sy = a.Sy + (b.Sy - a.Sy) * f;
            rot = a.Rot + (b.Rot - a.Rot) * f;
        }

        static double EaseInOut(double t) { return t < 0.5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2; }
        static double Clamp(double v, double a, double b) { return v < a ? a : (v > b ? b : v); }
        static double Dist(Point a, Point b) { return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)); }
    }

    sealed class ThemePalette
    {
        public bool IsDark;
        public string Name;
        public Color WindowBg;
        public Color Surface;
        public Color SurfaceAlt;
        public Color Border;
        public Color TextPrimary;
        public Color TextSecondary;
        public Color TextMuted;
        public Color Accent;
        public Color AccentSoftBg;
        public Color TrackBg;
        public Color CritText;
    }

    static class ThemeEngine
    {
        static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public static ThemePalette Detect()
        {
            try
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string ideSettings = System.IO.Path.Combine(appData, "Antigravity IDE", "User", "settings.json");
                string deskStorage = System.IO.Path.Combine(appData, "Antigravity", "app_storage.json");

                bool ideRunning = IsIdeRunning();
                bool deskRunning = IsDesktopRunning();
                bool ideExists = File.Exists(ideSettings);
                bool deskExists = File.Exists(deskStorage);

                bool useIde = false;
                if (ideExists && ideRunning && !deskRunning) useIde = true;
                else if (ideExists && !deskExists) useIde = true;
                else if (ideExists && deskExists && ideRunning && deskRunning)
                {
                    useIde = File.GetLastWriteTimeUtc(ideSettings) > File.GetLastWriteTimeUtc(deskStorage);
                }

                if (useIde)
                {
                    var idePal = DetectFromIdeSettings(ideSettings);
                    if (idePal != null) return idePal;
                }

                if (deskExists)
                {
                    var deskPal = DetectFromDesktopStorage(deskStorage);
                    if (deskPal != null) return deskPal;
                }

                if (ideExists)
                {
                    var idePal = DetectFromIdeSettings(ideSettings);
                    if (idePal != null) return idePal;
                }

                return DetectFromWindowsSystem();
            }
            catch
            {
                return LightPalette("Default Light");
            }
        }

        static bool IsIdeRunning()
        {
            try
            {
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        string n = (p.ProcessName ?? "").ToLowerInvariant();
                        if (n.Contains("antigravity ide") || n == "antigravity-ide") return true;
                        if (n == "antigravity")
                        {
                            string path = "";
                            try { path = (p.MainModule.FileName ?? "").ToLowerInvariant(); } catch { }
                            if (path.Contains("antigravity ide")) return true;
                        }
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
            return false;
        }

        static bool IsDesktopRunning()
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("Antigravity"))
                {
                    try
                    {
                        string path = "";
                        try { path = (p.MainModule.FileName ?? "").ToLowerInvariant(); } catch { }
                        if (!path.Contains("antigravity ide")) return true;
                    }
                    catch { return true; }
                    finally { p.Dispose(); }
                }
            }
            catch { }
            return false;
        }

        static ThemePalette DetectFromDesktopStorage(string path)
        {
            try
            {
                string raw = File.ReadAllText(path, Utf8NoBom);
                var m = System.Text.RegularExpressions.Regex.Match(raw, "\"hubSurfaceBackgroundColor\"\\s*:\\s*\"(#[0-9A-Fa-f]{6,8})\"");
                if (m.Success)
                {
                    Color bg;
                    if (TryParseHex(m.Groups[1].Value, out bg))
                    {
                        if (IsDarkColor(bg)) return DarkFromSurface(bg, Color.FromRgb(139, 92, 246), "Antigravity Dark");
                        return LightPalette("Antigravity Light");
                    }
                }
            }
            catch { }
            return null;
        }

        static ThemePalette DetectFromIdeSettings(string path)
        {
            try
            {
                string raw = File.ReadAllText(path, Utf8NoBom);
                var d = DataStore.TryParseJson(raw);
                string themeName = d != null ? DataStore.GetStr(d, "workbench.colorTheme", "") : "";
                if (string.IsNullOrWhiteSpace(themeName))
                {
                    var m = System.Text.RegularExpressions.Regex.Match(raw, "\"workbench\\.colorTheme\"\\s*:\\s*\"([^\"]+)\"");
                    if (m.Success) themeName = m.Groups[1].Value;
                }

                ThemePalette pal = PaletteForIdeThemeName(themeName);

                // Respect explicit user colorCustomizations if set in Antigravity IDE
                object custObj;
                if (d != null && d.TryGetValue("workbench.colorCustomizations", out custObj) && custObj is Dictionary<string, object>)
                {
                    var cust = (Dictionary<string, object>)custObj;
                    Color c;
                    if (TryParseHex(DataStore.GetStr(cust, "editor.background", ""), out c))
                    {
                        pal = IsDarkColor(c) ? DarkFromSurface(c, pal.Accent, themeName) : LightPalette(themeName);
                    }
                    if (TryParseHex(DataStore.GetStr(cust, "sideBar.background", ""), out c))
                        pal.SurfaceAlt = c;
                    if (TryParseHex(DataStore.GetStr(cust, "button.background", ""), out c))
                    {
                        pal.Accent = c;
                        pal.AccentSoftBg = Mix(pal.Surface, c, pal.IsDark ? 0.22 : 0.12);
                    }
                }
                return pal;
            }
            catch { return null; }
        }

        static ThemePalette PaletteForIdeThemeName(string name)
        {
            string n = (name ?? "").Trim().ToLowerInvariant();
            if (n.Length == 0) return DarkPalette("IDE Dark");

            // Solarized
            if (n.Contains("solarized") && n.Contains("light"))
            {
                return new ThemePalette
                {
                    IsDark = false, Name = name,
                    WindowBg = Color.FromRgb(253, 246, 227),
                    Surface = Color.FromRgb(238, 232, 213),
                    SurfaceAlt = Color.FromRgb(245, 239, 220),
                    Border = Color.FromRgb(215, 207, 184),
                    TextPrimary = Color.FromRgb(7, 54, 66),
                    TextSecondary = Color.FromRgb(88, 110, 117),
                    TextMuted = Color.FromRgb(101, 123, 131),
                    Accent = Color.FromRgb(38, 139, 210),
                    AccentSoftBg = Color.FromRgb(223, 236, 242),
                    TrackBg = Color.FromRgb(220, 213, 193),
                    CritText = Color.FromRgb(220, 50, 47)
                };
            }
            if (n.Contains("solarized"))
            {
                return new ThemePalette
                {
                    IsDark = true, Name = name,
                    WindowBg = Color.FromRgb(0, 43, 54),
                    Surface = Color.FromRgb(7, 54, 66),
                    SurfaceAlt = Color.FromRgb(4, 48, 59),
                    Border = Color.FromRgb(20, 74, 88),
                    TextPrimary = Color.FromRgb(238, 232, 213),
                    TextSecondary = Color.FromRgb(147, 161, 161),
                    TextMuted = Color.FromRgb(131, 148, 150),
                    Accent = Color.FromRgb(42, 161, 152),
                    AccentSoftBg = Color.FromRgb(13, 72, 82),
                    TrackBg = Color.FromRgb(16, 68, 82),
                    CritText = Color.FromRgb(252, 165, 165)
                };
            }

            // Light themes
            if (n.Contains("light") || n.Contains("day") || n.Contains("latte") || n.Contains("paper") || n.Contains("dawn"))
                return LightPalette(name);

            // Dark Green / Forest / Everforest / Emerald / Matrix / Jungle
            if (n.Contains("green") || n.Contains("forest") || n.Contains("emerald") || n.Contains("matrix") || n.Contains("jungle") || n.Contains("mint") || n.Contains("jade"))
            {
                return new ThemePalette
                {
                    IsDark = true, Name = name,
                    WindowBg = Color.FromRgb(13, 27, 20),
                    Surface = Color.FromRgb(19, 39, 29),
                    SurfaceAlt = Color.FromRgb(15, 32, 24),
                    Border = Color.FromRgb(33, 66, 49),
                    TextPrimary = Color.FromRgb(232, 245, 237),
                    TextSecondary = Color.FromRgb(157, 194, 173),
                    TextMuted = Color.FromRgb(120, 158, 137),
                    Accent = Color.FromRgb(34, 197, 94),
                    AccentSoftBg = Color.FromRgb(22, 62, 41),
                    TrackBg = Color.FromRgb(28, 56, 42),
                    CritText = Color.FromRgb(252, 165, 165)
                };
            }

            // Gruvbox / Warm / Kimbie
            if (n.Contains("gruvbox") || n.Contains("kimbie") || n.Contains("espresso") || n.Contains("warm"))
            {
                return new ThemePalette
                {
                    IsDark = true, Name = name,
                    WindowBg = Color.FromRgb(29, 32, 33),
                    Surface = Color.FromRgb(40, 40, 40),
                    SurfaceAlt = Color.FromRgb(34, 34, 34),
                    Border = Color.FromRgb(60, 56, 54),
                    TextPrimary = Color.FromRgb(235, 219, 178),
                    TextSecondary = Color.FromRgb(189, 174, 147),
                    TextMuted = Color.FromRgb(146, 131, 116),
                    Accent = Color.FromRgb(215, 153, 33),
                    AccentSoftBg = Color.FromRgb(68, 57, 36),
                    TrackBg = Color.FromRgb(56, 52, 50),
                    CritText = Color.FromRgb(251, 73, 52)
                };
            }

            // Blue / Abyss / Nord / Tokyo Night / Midnight / Cobalt / Ocean
            if (n.Contains("blue") || n.Contains("abyss") || n.Contains("nord") || n.Contains("tokyo") || n.Contains("midnight") || n.Contains("cobalt") || n.Contains("ocean") || n.Contains("slate"))
            {
                return new ThemePalette
                {
                    IsDark = true, Name = name,
                    WindowBg = Color.FromRgb(15, 23, 42),
                    Surface = Color.FromRgb(24, 35, 58),
                    SurfaceAlt = Color.FromRgb(19, 29, 49),
                    Border = Color.FromRgb(45, 62, 92),
                    TextPrimary = Color.FromRgb(241, 245, 249),
                    TextSecondary = Color.FromRgb(176, 192, 214),
                    TextMuted = Color.FromRgb(132, 150, 178),
                    Accent = Color.FromRgb(56, 189, 248),
                    AccentSoftBg = Color.FromRgb(24, 58, 86),
                    TrackBg = Color.FromRgb(37, 52, 80),
                    CritText = Color.FromRgb(252, 165, 165)
                };
            }

            // Monokai
            if (n.Contains("monokai"))
            {
                return new ThemePalette
                {
                    IsDark = true, Name = name,
                    WindowBg = Color.FromRgb(30, 31, 28),
                    Surface = Color.FromRgb(39, 40, 34),
                    SurfaceAlt = Color.FromRgb(34, 35, 30),
                    Border = Color.FromRgb(64, 65, 54),
                    TextPrimary = Color.FromRgb(248, 248, 242),
                    TextSecondary = Color.FromRgb(196, 194, 176),
                    TextMuted = Color.FromRgb(144, 144, 138),
                    Accent = Color.FromRgb(166, 226, 46),
                    AccentSoftBg = Color.FromRgb(56, 66, 37),
                    TrackBg = Color.FromRgb(58, 59, 50),
                    CritText = Color.FromRgb(249, 38, 114)
                };
            }

            // Dracula / Purple / Synthwave / Night Owl
            if (n.Contains("dracula") || n.Contains("purple") || n.Contains("synth") || n.Contains("violet") || n.Contains("owl"))
            {
                return new ThemePalette
                {
                    IsDark = true, Name = name,
                    WindowBg = Color.FromRgb(25, 22, 34),
                    Surface = Color.FromRgb(35, 31, 49),
                    SurfaceAlt = Color.FromRgb(30, 26, 42),
                    Border = Color.FromRgb(56, 49, 78),
                    TextPrimary = Color.FromRgb(248, 248, 242),
                    TextSecondary = Color.FromRgb(189, 184, 214),
                    TextMuted = Color.FromRgb(146, 140, 178),
                    Accent = Color.FromRgb(167, 139, 250),
                    AccentSoftBg = Color.FromRgb(58, 45, 92),
                    TrackBg = Color.FromRgb(49, 43, 70),
                    CritText = Color.FromRgb(252, 165, 165)
                };
            }

            return DarkPalette(name);
        }

        static ThemePalette DetectFromWindowsSystem()
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object v = key.GetValue("AppsUseLightTheme");
                        if (v != null && Convert.ToInt32(v) == 0)
                            return DarkPalette("System Dark");
                    }
                }
            }
            catch { }
            return LightPalette("System Light");
        }

        public static ThemePalette LightPalette(string name)
        {
            return new ThemePalette
            {
                IsDark = false, Name = name,
                WindowBg = Color.FromRgb(248, 249, 252),
                Surface = Color.FromRgb(255, 255, 255),
                SurfaceAlt = Color.FromRgb(248, 249, 252),
                Border = Color.FromRgb(230, 232, 242),
                TextPrimary = Color.FromRgb(28, 13, 49),
                TextSecondary = Color.FromRgb(74, 71, 92),
                TextMuted = Color.FromRgb(122, 119, 143),
                Accent = Color.FromRgb(66, 30, 117),
                AccentSoftBg = Color.FromRgb(244, 243, 253),
                TrackBg = Color.FromRgb(241, 242, 248),
                CritText = Color.FromRgb(153, 27, 27)
            };
        }

        public static ThemePalette DarkPalette(string name)
        {
            return DarkFromSurface(Color.FromRgb(24, 24, 27), Color.FromRgb(139, 92, 246), name);
        }

        static ThemePalette DarkFromSurface(Color baseBg, Color accent, string name)
        {
            Color surface = Lighten(baseBg, 12);
            Color surfaceAlt = Lighten(baseBg, 6);
            Color border = Lighten(baseBg, 30);
            return new ThemePalette
            {
                IsDark = true, Name = name,
                WindowBg = baseBg,
                Surface = surface,
                SurfaceAlt = surfaceAlt,
                Border = border,
                TextPrimary = Color.FromRgb(244, 244, 247),
                TextSecondary = Color.FromRgb(196, 196, 210),
                TextMuted = Color.FromRgb(148, 148, 166),
                Accent = accent,
                AccentSoftBg = Mix(surface, accent, 0.22),
                TrackBg = Lighten(baseBg, 24),
                CritText = Color.FromRgb(252, 165, 165)
            };
        }

        static bool IsDarkColor(Color c)
        {
            double lum = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
            return lum < 128.0;
        }

        static Color Lighten(Color c, int delta)
        {
            return Color.FromRgb(
                (byte)Math.Min(255, c.R + delta),
                (byte)Math.Min(255, c.G + delta),
                (byte)Math.Min(255, c.B + delta));
        }

        static Color Mix(Color a, Color b, double t)
        {
            return Color.FromRgb(
                (byte)Math.Max(0, Math.Min(255, (int)Math.Round(a.R * (1 - t) + b.R * t))),
                (byte)Math.Max(0, Math.Min(255, (int)Math.Round(a.G * (1 - t) + b.G * t))),
                (byte)Math.Max(0, Math.Min(255, (int)Math.Round(a.B * (1 - t) + b.B * t))));
        }

        static bool TryParseHex(string hex, out Color color)
        {
            color = Colors.White;
            if (string.IsNullOrWhiteSpace(hex)) return false;
            string s = hex.Trim();
            if (!s.StartsWith("#")) return false;
            s = s.Substring(1);
            if (s.Length != 6 && s.Length != 8) return false;
            try
            {
                int offset = s.Length == 8 ? 2 : 0;
                byte r = Convert.ToByte(s.Substring(offset, 2), 16);
                byte g = Convert.ToByte(s.Substring(offset + 2, 2), 16);
                byte b = Convert.ToByte(s.Substring(offset + 4, 2), 16);
                color = Color.FromRgb(r, g, b);
                return true;
            }
            catch { return false; }
        }

        public static void ApplyToDashboardTree(DependencyObject root, ThemePalette pal)
        {
            if (root == null || pal == null) return;
            var bgBrush = new SolidColorBrush(pal.WindowBg);
            var surfBrush = new SolidColorBrush(pal.Surface);
            var surfAltBrush = new SolidColorBrush(pal.SurfaceAlt);
            var borderBrush = new SolidColorBrush(pal.Border);
            var textPri = new SolidColorBrush(pal.TextPrimary);
            var textSec = new SolidColorBrush(pal.TextSecondary);
            var textMut = new SolidColorBrush(pal.TextMuted);
            var accentBrush = new SolidColorBrush(pal.Accent);
            var accentSoft = new SolidColorBrush(pal.AccentSoftBg);

            WalkVisual(root, el =>
            {
                var grid = el as Grid;
                if (grid != null && grid.Name == "RootGrid")
                {
                    grid.Background = bgBrush;
                    return;
                }
                var bd = el as Border;
                if (bd != null && bd.Background is SolidColorBrush)
                {
                    Color c = ((SolidColorBrush)bd.Background).Color;
                    if (bd.Name == "SidebarBorder")
                    {
                        bd.Background = surfBrush;
                        bd.BorderBrush = borderBrush;
                        return;
                    }
                    if (bd.Name == "SidebarStatusCard")
                    {
                        bd.Background = surfAltBrush;
                        bd.BorderBrush = borderBrush;
                        return;
                    }
                    // Standard white cards in Light mode -> Surface in active theme
                    if (c.A == 255 && c.R >= 245 && c.G >= 245 && c.B >= 245)
                    {
                        bd.Background = surfBrush;
                        if (bd.BorderBrush is SolidColorBrush)
                            bd.BorderBrush = borderBrush;
                    }
                    else if (pal.IsDark && c.A == 255 && c.R >= 225 && c.G >= 225 && c.B >= 235)
                    {
                        bd.Background = surfAltBrush;
                        if (bd.BorderBrush is SolidColorBrush)
                            bd.BorderBrush = borderBrush;
                    }
                    return;
                }
                var tb = el as TextBlock;
                if (tb != null && tb.Foreground is SolidColorBrush)
                {
                    Color c = ((SolidColorBrush)tb.Foreground).Color;
                    // Preserve semantic status colors (green/red/amber)
                    bool isSemantic = (c.G > c.R + 40 && c.G > c.B + 20) || (c.R > c.G + 60 && c.R > 160);
                    if (!isSemantic)
                    {
                        if (c.R < 55 && c.G < 45 && c.B < 75) tb.Foreground = textPri;
                        else if (c.R < 105 && c.G < 105 && c.B < 130) tb.Foreground = textSec;
                        else if (c.R < 165 && c.G < 165 && c.B < 185) tb.Foreground = textMut;
                        else if (c.R == 66 && c.G == 30 && c.B == 117) tb.Foreground = accentBrush;
                    }
                    return;
                }
                var cb = el as CheckBox;
                if (cb != null)
                {
                    cb.Foreground = textPri;
                    return;
                }
                var exp = el as Expander;
                if (exp != null)
                {
                    exp.Foreground = textSec;
                    return;
                }
                var box = el as TextBox;
                if (box != null)
                {
                    box.Background = surfAltBrush;
                    box.Foreground = textPri;
                    box.BorderBrush = borderBrush;
                    box.CaretBrush = textPri;
                    return;
                }
                var pbox = el as PasswordBox;
                if (pbox != null)
                {
                    pbox.Background = surfAltBrush;
                    pbox.Foreground = textPri;
                    pbox.BorderBrush = borderBrush;
                    return;
                }
                var btn = el as Button;
                if (btn != null && btn.Background is SolidColorBrush)
                {
                    Color c = ((SolidColorBrush)btn.Background).Color;
                    if (c.R == 255 && c.G == 255 && c.B == 255)
                    {
                        btn.Background = surfAltBrush;
                        btn.Foreground = textPri;
                        btn.BorderBrush = borderBrush;
                    }
                    else if (c.R == 66 && c.G == 30 && c.B == 117)
                    {
                        btn.Background = accentBrush;
                        btn.Foreground = Brushes.White;
                    }
                    else if (c.R == 244 && c.G == 243 && c.B == 253)
                    {
                        btn.Background = accentSoft;
                        btn.Foreground = pal.IsDark ? textPri : accentBrush;
                        btn.BorderBrush = borderBrush;
                    }
                }
            });
        }

        static void WalkVisual(DependencyObject parent, Action<DependencyObject> visit)
        {
            if (parent == null) return;
            visit(parent);
            foreach (object child in LogicalTreeHelper.GetChildren(parent))
            {
                var dep = child as DependencyObject;
                if (dep != null) WalkVisual(dep, visit);
            }
        }
    }

    sealed class TrayMenuWindow : Window
    {
        readonly Guard guard;
        readonly Border rootCard;
        readonly Border statusSection;
        readonly Ellipse statusDot;
        readonly TextBlock statusBadge;
        readonly TextBlock chatTitleText;
        readonly TextBlock suggestionLine;
        readonly Border pressureTrack;
        readonly Border pressureFill;
        readonly Button btnDashboard;
        readonly Button btnSnooze;
        readonly TextBlock snoozeLabel;
        readonly Border divider;
        readonly Button btnExit;
        bool allowClose;

        public TrayMenuWindow(Guard guard)
        {
            this.guard = guard;
            Title = "مکث";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.Height;
            Width = 256;
            WindowStartupLocation = WindowStartupLocation.Manual;
            FontFamily = DataStore.AppFont;

            rootCard = new Border
            {
                Margin = new Thickness(12),
                CornerRadius = new CornerRadius(13),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8),
                SnapsToDevicePixels = true,
                Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 4, Color = Color.FromRgb(10, 8, 22), Opacity = 0.18 }
            };

            var stack = new StackPanel { FlowDirection = FlowDirection.RightToLeft };

            // --- Minimal Status Header (Current Conversation) ---
            statusSection = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(8, 6, 8, 10),
                Margin = new Thickness(0, 0, 0, 5),
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent
            };
            statusSection.MouseLeftButtonUp += delegate { Hide(); guard.OpenDashboard(); };

            var statusStack = new StackPanel();
            var badgeRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            statusDot = new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 7, 0) };
            statusBadge = new TextBlock { FontSize = 12, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
            badgeRow.Children.Add(statusDot);
            badgeRow.Children.Add(statusBadge);
            statusStack.Children.Add(badgeRow);

            chatTitleText = new TextBlock
            {
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 5, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            statusStack.Children.Add(chatTitleText);

            suggestionLine = new TextBlock
            {
                FontSize = 10.5,
                Margin = new Thickness(0, 2, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 16
            };
            statusStack.Children.Add(suggestionLine);

            pressureTrack = new Border
            {
                Height = 2.5,
                CornerRadius = new CornerRadius(1.25),
                Margin = new Thickness(0, 7, 0, 0),
                Visibility = Visibility.Collapsed
            };
            var trackGrid = new Grid { FlowDirection = FlowDirection.LeftToRight };
            pressureFill = new Border { HorizontalAlignment = HorizontalAlignment.Right, Height = 2.5, CornerRadius = new CornerRadius(1.25), Width = 40 };
            trackGrid.Children.Add(pressureFill);
            pressureTrack.Child = trackGrid;
            statusStack.Children.Add(pressureTrack);

            statusSection.Child = statusStack;
            stack.Children.Add(statusSection);

            // --- Minimal RTL Menu Items ---
            TextBlock dashLabel;
            btnDashboard = BuildMenuItem("باز کردن داشبورد", "M3,3 H10 V10 H3 Z M12,3 H19 V8 H12 Z M12,10 H19 V19 H12 Z M3,12 H10 V19 H3 Z", out dashLabel);
            btnDashboard.Click += delegate { Hide(); guard.OpenDashboard(); };
            stack.Children.Add(btnDashboard);

            btnSnooze = BuildMenuItem("مکث ۳۰ دقیقه‌ای هشدارها", "M11,3 A8,8 0 1,0 19,11 A6.2,6.2 0 1,1 11,3 Z", out snoozeLabel);
            btnSnooze.Click += delegate { Hide(); guard.ToggleSnoozeFromTray(); };
            stack.Children.Add(btnSnooze);

            divider = new Border { Height = 1, Margin = new Thickness(8, 4, 8, 4) };
            stack.Children.Add(divider);

            TextBlock exitLabel;
            btnExit = BuildMenuItem("خروج", "M9,4 H5 A2,2 0 0,0 3,6 V16 A2,2 0 0,0 5,18 H9 M14,15 L18,11 L14,7 M18,11 H9", out exitLabel);
            btnExit.Click += delegate
            {
                if (!DataStore.LoadConfig().adminUnlocked) return;
                Hide();
                guard.Shutdown();
            };
            stack.Children.Add(btnExit);

            rootCard.Child = stack;
            Content = rootCard;

            Deactivated += delegate { if (!allowClose) Hide(); };
            PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { Hide(); e.Handled = true; }
            };
            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                if (!allowClose) { e.Cancel = true; Hide(); }
            };
        }

        static Button BuildMenuItem(string text, string pathData, out TextBlock labelOut)
        {
            var btn = new Button
            {
                Height = 33,
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(8, 0, 8, 0),
                Margin = new Thickness(0, 1, 0, 1)
            };

            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
            var icon = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(pathData),
                StrokeThickness = 1.5,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = 13,
                Height = 13,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 9, 0),
                FlowDirection = FlowDirection.LeftToRight
            };
            labelOut = new TextBlock
            {
                Text = text,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            row.Children.Add(icon);
            row.Children.Add(labelOut);
            btn.Content = row;
            btn.Tag = icon;
            return btn;
        }

        static void ApplyMenuButtonStyle(Button btn, ThemePalette pal, bool isDanger)
        {
            var hoverBg = isDanger
                ? Color.FromArgb(pal.IsDark ? (byte)38 : (byte)20, 220, 38, 38)
                : (pal.IsDark ? Color.FromArgb(22, 255, 255, 255) : Color.FromArgb(14, pal.Accent.R, pal.Accent.G, pal.Accent.B));
            var fgColor = isDanger ? (pal.IsDark ? Color.FromRgb(252, 165, 165) : Color.FromRgb(220, 38, 38)) : pal.TextPrimary;
            var iconColor = isDanger ? fgColor : pal.TextMuted;

            btn.Foreground = new SolidColorBrush(fgColor);
            var icon = btn.Tag as System.Windows.Shapes.Path;
            if (icon != null) icon.Stroke = new SolidColorBrush(iconColor);

            var tpl = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "Face";
            bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            bd.SetValue(Border.PaddingProperty, new Thickness(8, 0, 8, 0));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            var trig = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            trig.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(hoverBg), "Face"));
            tpl.Triggers.Add(trig);
            btn.Template = tpl;
        }

        public void CloseForExit() { allowClose = true; Close(); }

        public void ShowAtCursor()
        {
            var pal = ThemeEngine.Detect();
            var cfg = DataStore.LoadConfig();

            rootCard.Background = new SolidColorBrush(pal.Surface);
            rootCard.BorderBrush = new SolidColorBrush(pal.Border);
            statusSection.BorderBrush = new SolidColorBrush(pal.Border);
            divider.Background = new SolidColorBrush(pal.Border);
            pressureTrack.Background = new SolidColorBrush(pal.TrackBg);
            chatTitleText.Foreground = new SolidColorBrush(pal.TextPrimary);
            suggestionLine.Foreground = new SolidColorBrush(pal.TextMuted);

            ApplyMenuButtonStyle(btnDashboard, pal, false);
            ApplyMenuButtonStyle(btnSnooze, pal, false);
            ApplyMenuButtonStyle(btnExit, pal, true);
            bool canExit = cfg.adminUnlocked;
            btnExit.Visibility = canExit ? Visibility.Visible : Visibility.Collapsed;
            divider.Visibility = canExit ? Visibility.Visible : Visibility.Collapsed;

            snoozeLabel.Text = DataStore.IsMuted(cfg) ? "لغو مکث هشدارها" : "مکث ۳۰ دقیقه‌ای هشدارها";

            // Active today within last 2 hours
            var chats = DataStore.LoadLocalConversations(cfg);
            DateTime todayDate = DateTime.Now.Date;
            DateTimeOffset cutoff2h = DateTimeOffset.Now.AddHours(-2);
            ConversationInfo focusChat = null;
            foreach (var c in chats)
            {
                if (c.UpdatedAt.ToLocalTime().Date == todayDate && c.UpdatedAt >= cutoff2h)
                {
                    focusChat = c;
                    break;
                }
            }

            double strictScale = DataStore.GetEffectiveThresholdScale(cfg.machineId, cfg.strictMode);
            long effWarnTok = (long)Math.Round(cfg.warnTokens * strictScale);
            long effStopTok = (long)Math.Round(cfg.stopTokens * strictScale);
            long effWarnBytes = (long)Math.Round(cfg.warnSizeKB * 1024L * strictScale);
            long effStopBytes = (long)Math.Round(cfg.stopSizeKB * 1024L * strictScale);
            int effWarnSteps = Math.Max(1, (int)Math.Round(cfg.warnSteps * strictScale));

            if (focusChat == null)
            {
                statusDot.Fill = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                statusBadge.Text = "شرایط نرمال";
                statusBadge.Foreground = new SolidColorBrush(pal.IsDark ? Color.FromRgb(52, 211, 153) : Color.FromRgb(5, 150, 105));
                chatTitleText.Visibility = Visibility.Collapsed;
                suggestionLine.Text = "آماده پایش";
                pressureTrack.Visibility = Visibility.Collapsed;
            }
            else
            {
                bool isCrit = focusChat.LastTokens >= effStopTok || focusChat.LastSeenSize >= effStopBytes;
                bool isHigh = !isCrit && (focusChat.LastTokens >= effWarnTok || focusChat.LastSeenSize >= effWarnBytes || focusChat.Steps >= effWarnSteps);

                string shortId = focusChat.ConversationId.Length > 8 ? focusChat.ConversationId.Substring(0, 8) : focusChat.ConversationId;
                chatTitleText.Text = !string.IsNullOrWhiteSpace(focusChat.ChatTitle) ? focusChat.ChatTitle : "مکالمه " + shortId;
                chatTitleText.Visibility = Visibility.Visible;

                if (isCrit)
                {
                    var red = Color.FromRgb(239, 68, 68);
                    statusDot.Fill = new SolidColorBrush(red);
                    statusBadge.Text = "بحرانی · نیاز به اقدام";
                    statusBadge.Foreground = new SolidColorBrush(pal.CritText);
                    suggestionLine.Text = "پیشنهاد: ایجاد چت جدید";
                    pressureFill.Background = new SolidColorBrush(red);
                    pressureFill.Width = 196;
                    pressureTrack.Visibility = Visibility.Visible;
                }
                else if (isHigh)
                {
                    var amber = Color.FromRgb(245, 158, 11);
                    statusDot.Fill = new SolidColorBrush(amber);
                    statusBadge.Text = "نیاز به اقدام";
                    statusBadge.Foreground = new SolidColorBrush(pal.IsDark ? Color.FromRgb(251, 191, 36) : Color.FromRgb(180, 83, 9));
                    suggestionLine.Text = "پیشنهاد: /compact یا چت جدید";
                    double ratio = effStopTok > 0 ? Math.Min(0.92, Math.Max(0.45, (double)focusChat.LastTokens / effStopTok)) : 0.65;
                    pressureFill.Background = new SolidColorBrush(amber);
                    pressureFill.Width = Math.Max(28, 200 * ratio);
                    pressureTrack.Visibility = Visibility.Visible;
                }
                else
                {
                    var green = Color.FromRgb(16, 185, 129);
                    statusDot.Fill = new SolidColorBrush(green);
                    statusBadge.Text = "شرایط نرمال";
                    statusBadge.Foreground = new SolidColorBrush(pal.IsDark ? Color.FromRgb(52, 211, 153) : Color.FromRgb(5, 150, 105));
                    suggestionLine.Text = "مکالمه فعلی در محدوده امن است.";
                    pressureTrack.Visibility = Visibility.Collapsed;
                }
            }

            // Position cleanly above taskbar at cursor (DPI-aware)
            UpdateLayout();
            Measure(new Size(Width, 400));
            double desiredH = DesiredSize.Height > 0 ? DesiredSize.Height : 205;

            var cursor = WinForms.Cursor.Position;
            double dpiX = 1.0, dpiY = 1.0;
            try
            {
                var src = PresentationSource.FromVisual(this);
                if (src != null && src.CompositionTarget != null)
                {
                    dpiX = src.CompositionTarget.TransformFromDevice.M11;
                    dpiY = src.CompositionTarget.TransformFromDevice.M22;
                }
                else
                {
                    using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero))
                    {
                        dpiX = 96.0 / g.DpiX;
                        dpiY = 96.0 / g.DpiY;
                    }
                }
            }
            catch { }

            double cx = cursor.X * dpiX;
            double cy = cursor.Y * dpiY;
            var wa = SystemParameters.WorkArea;

            double targetLeft = Math.Max(wa.Left + 8, Math.Min(wa.Right - Width - 8, cx - Width + 24));
            double targetTop = Math.Max(wa.Top + 8, Math.Min(wa.Bottom - desiredH - 6, cy - desiredH - 6));

            Left = targetLeft;
            Top = targetTop;
            Opacity = 0;
            Show();
            UpdateLayout();
            if (ActualHeight > 0)
            {
                targetTop = Math.Max(wa.Top + 8, Math.Min(wa.Bottom - ActualHeight - 6, cy - ActualHeight - 6));
                Top = targetTop;
            }
            Activate();

            if (SystemParameters.ClientAreaAnimation)
            {
                Opacity = 1;
                BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130)) { FillBehavior = FillBehavior.Stop });
                BeginAnimation(TopProperty, new DoubleAnimation(targetTop + 6, targetTop, TimeSpan.FromMilliseconds(150))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                    FillBehavior = FillBehavior.Stop
                });
            }
            else
            {
                Opacity = 1;
            }
        }
    }

    sealed class AlertCard : Window
    {
        readonly Guard guard;
        readonly Border cardBorder;
        readonly Border pressureTrack;
        readonly StackPanel reasons;
        readonly TextBlock suggestionText;
        readonly Ellipse alertDot;
        readonly TextBlock alertHeading;
        readonly TextBlock contextSubtitle;
        readonly Border pressureFill;
        readonly MascotController mascot;
        readonly Button btnClose;
        readonly Button actionBtn;
        readonly Button dismissBtn;
        readonly Button muteChatBtn;
        readonly Button snoozeBtn;
        readonly Button openDash;
        string currentActionPrompt = "";
        string currentConversationId = "";
        bool dismissing;
        double lastWinLeft;
        double lastWinTop;
        readonly DispatcherTimer dragDecayTimer;
        readonly DispatcherTimer autoHideTimer;
        bool autoHideEnabled;
        TimeSpan autoHideDuration = TimeSpan.FromSeconds(12);

        public AlertCard(Guard guard)
        {
            this.guard = guard;
            Title = "مکث";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.Manual;
            FontFamily = DataStore.AppFont;

            Border shell;
            using (var stream = typeof(AlertCard).Assembly.GetManifestResourceStream("AlertCard.xaml"))
                shell = (Border)XamlReader.Load(stream);
            System.Windows.Documents.TextElement.SetFontFamily(shell, DataStore.AppFont);
            Content = shell;

            cardBorder = shell;
            pressureTrack = (Border)shell.FindName("PressureTrack");
            reasons = (StackPanel)shell.FindName("Reasons");
            suggestionText = (TextBlock)shell.FindName("SuggestionText");
            alertDot = (Ellipse)shell.FindName("AlertDot");
            alertHeading = (TextBlock)shell.FindName("AlertHeading");
            contextSubtitle = (TextBlock)shell.FindName("ContextSubtitle");
            pressureFill = (Border)shell.FindName("PressureFill");
            mascot = MascotController.Attach(this, (Grid)shell.FindName("PetHost"), 32.0, false, true);
            btnClose = (Button)shell.FindName("BtnClose");
            actionBtn = (Button)shell.FindName("ActionBtn");
            dismissBtn = (Button)shell.FindName("DismissBtn");
            muteChatBtn = (Button)shell.FindName("MuteChatBtn");
            snoozeBtn = (Button)shell.FindName("SnoozeBtn");
            openDash = (Button)shell.FindName("OpenDash");

            autoHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
            autoHideTimer.Tick += delegate
            {
                autoHideTimer.Stop();
                if (IsVisible && !IsMouseOver) DismissWithNod();
            };
            MouseEnter += delegate { autoHideTimer.Stop(); };
            MouseLeave += delegate
            {
                if (autoHideEnabled && IsVisible && !dismissing)
                {
                    autoHideTimer.Interval = TimeSpan.FromSeconds(6);
                    autoHideTimer.Start();
                }
            };

            btnClose.Click += delegate { autoHideTimer.Stop(); DismissWithNod(); };
            actionBtn.Click += delegate
            {
                autoHideTimer.Stop();
                if (!string.IsNullOrWhiteSpace(currentActionPrompt))
                {
                    try { Clipboard.SetText(currentActionPrompt); } catch { }
                    actionBtn.Content = "کپی شد ✓";
                }
                DismissWithNod();
            };
            dismissBtn.Click += delegate { autoHideTimer.Stop(); DismissWithNod(); };
            muteChatBtn.Click += delegate
            {
                autoHideTimer.Stop();
                if (!string.IsNullOrWhiteSpace(currentConversationId))
                {
                    DataStore.SetConversationMuted(currentConversationId, true);
                    guard.RefreshDashboardIfOpen();
                }
                DismissWithNod();
            };
            snoozeBtn.Click += delegate
            {
                autoHideTimer.Stop();
                if (mascot != null) mascot.SetSleeping(true);
                guard.Snooze30Minutes();
                Hide();
            };
            openDash.Click += delegate
            {
                autoHideTimer.Stop();
                if (mascot != null) mascot.MarkAcknowledged();
                Hide();
                guard.OpenDashboard();
            };

            actionBtn.MouseEnter += delegate { if (mascot != null) mascot.LookAtElement(actionBtn, 1.04); };
            dismissBtn.MouseEnter += delegate { if (mascot != null) mascot.LookAtElement(dismissBtn, 0.80); };
            muteChatBtn.MouseEnter += delegate { if (mascot != null) mascot.LookAtElement(muteChatBtn, 0.72); };
            snoozeBtn.MouseEnter += delegate { if (mascot != null) mascot.LookAtElement(snoozeBtn, 0.68); };
            openDash.MouseEnter += delegate { if (mascot != null) mascot.LookAtElement(openDash, 1.06); };
            reasons.MouseEnter += delegate { if (mascot != null) mascot.LookAtElement(reasons, 0.86); };

            dragDecayTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
            dragDecayTimer.Tick += delegate
            {
                dragDecayTimer.Stop();
                if (mascot != null) mascot.ClearDragInertia();
            };
            LocationChanged += delegate
            {
                if (!IsVisible) return;
                double dx = Left - lastWinLeft;
                double dy = Top - lastWinTop;
                lastWinLeft = Left;
                lastWinTop = Top;
                if (mascot != null && (Math.Abs(dx) > 0.5 || Math.Abs(dy) > 0.5) && Math.Abs(dx) < 120 && Math.Abs(dy) < 120)
                {
                    mascot.SetDragInertia(dx, dy);
                    dragDecayTimer.Stop();
                    dragDecayTimer.Start();
                }
            };

            ((Border)shell.FindName("Header")).MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { DismissWithNod(); e.Handled = true; }
            };
            Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e)
            {
                if (!allowClose) { e.Cancel = true; Hide(); }
            };
        }

        void DismissWithNod()
        {
            if (dismissing) return;
            if (!SystemParameters.ClientAreaAnimation || !IsVisible)
            {
                if (mascot != null) mascot.MarkAcknowledged();
                Hide();
                return;
            }
            dismissing = true;
            if (mascot != null) mascot.PlayDismissNod();
            var fade = new DoubleAnimation(Opacity, 0.0, TimeSpan.FromMilliseconds(220))
            {
                BeginTime = TimeSpan.FromMilliseconds(80),
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
            };
            fade.Completed += delegate
            {
                if (!dismissing) return;
                dismissing = false;
                BeginAnimation(OpacityProperty, null);
                Opacity = 1.0;
                Hide();
            };
            BeginAnimation(OpacityProperty, fade);
        }

        bool allowClose;
        public void CloseForExit() { allowClose = true; Close(); }

        public void Present(AlertPayload payload)
        {
            if (payload == null) return;
            var pal = ThemeEngine.Detect();
            var wa = SystemParameters.WorkArea;
            Width = Math.Min(388, wa.Width - 24);
            MaxHeight = Math.Min(360, wa.Height - 32);

            string t = (payload.Tone ?? "amber").ToLowerInvariant();
            bool isClay = t == "clay";
            bool isBlue = t == "blue";

            // Apply detected Antigravity theme (Desktop Light/Dark or IDE custom theme)
            cardBorder.Background = new SolidColorBrush(pal.Surface);
            cardBorder.BorderBrush = new SolidColorBrush(pal.Border);
            if (pressureTrack != null) pressureTrack.Background = new SolidColorBrush(pal.TrackBg);
            contextSubtitle.Foreground = new SolidColorBrush(pal.TextMuted);
            suggestionText.Foreground = new SolidColorBrush(pal.TextMuted);
            btnClose.Foreground = new SolidColorBrush(pal.TextMuted);
            muteChatBtn.Foreground = new SolidColorBrush(pal.TextMuted);
            snoozeBtn.Foreground = new SolidColorBrush(pal.TextMuted);
            openDash.Foreground = new SolidColorBrush(pal.Accent);
            actionBtn.Background = new SolidColorBrush(pal.Accent);

            Color accentColor = isClay ? Color.FromRgb(220, 38, 38) : isBlue ? Color.FromRgb(91, 92, 230) : Color.FromRgb(217, 119, 6);
            alertDot.Fill = new SolidColorBrush(accentColor);

            string heading = !string.IsNullOrWhiteSpace(payload.Headline)
                ? payload.Headline.Trim()
                : (isClay ? "مصرف این گفتگو بحرانی شده" : isBlue ? "نکته بهینه‌سازی مصرف" : "مصرف این گفتگو بالا رفته");
            alertHeading.Text = heading;
            alertHeading.Foreground = new SolidColorBrush(isClay ? pal.CritText : pal.TextPrimary);

            currentConversationId = (payload.ConversationId ?? "").Trim();
            muteChatBtn.Visibility = !string.IsNullOrWhiteSpace(currentConversationId) ? Visibility.Visible : Visibility.Collapsed;

            if (!string.IsNullOrWhiteSpace(payload.ChatTitle))
            {
                contextSubtitle.Text = payload.ChatTitle.Trim();
                contextSubtitle.Visibility = Visibility.Visible;
            }
            else
            {
                contextSubtitle.Text = "";
                contextSubtitle.Visibility = Visibility.Collapsed;
            }

            int pct = Math.Max(18, Math.Min(100, payload.PressurePercent > 0 ? payload.PressurePercent : (isClay ? 94 : isBlue ? 50 : 72)));
            double trackWidth = Math.Max(120, Width - 62);
            pressureFill.Width = Math.Max(18, trackWidth * (pct / 100.0));
            pressureFill.Background = new SolidColorBrush(accentColor);

            reasons.Children.Clear();
            string bodyText = payload.Text ?? "";
            int shown = 0;
            foreach (string line in bodyText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (shown >= 2) break;
                reasons.Children.Add(new TextBlock
                {
                    Text = line.Trim(),
                    FlowDirection = FlowDirection.RightToLeft,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12.5,
                    LineHeight = 20,
                    Foreground = new SolidColorBrush(pal.TextSecondary),
                    Margin = new Thickness(0, shown == 0 ? 0 : 4, 0, 0)
                });
                shown++;
            }

            if (!string.IsNullOrWhiteSpace(payload.Suggestion))
            {
                suggestionText.Text = payload.Suggestion.Trim();
                suggestionText.Visibility = Visibility.Visible;
            }
            else
            {
                suggestionText.Text = "";
                suggestionText.Visibility = Visibility.Collapsed;
            }

            currentActionPrompt = (payload.ActionPrompt ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(currentActionPrompt))
            {
                string lbl = !string.IsNullOrWhiteSpace(payload.ActionLabel) ? payload.ActionLabel.Trim() : "کپی دستور /compact";
                actionBtn.Content = lbl;
                actionBtn.Visibility = Visibility.Visible;
                dismissBtn.Background = new SolidColorBrush(pal.AccentSoftBg);
                dismissBtn.Foreground = new SolidColorBrush(pal.IsDark ? pal.TextPrimary : pal.Accent);
            }
            else
            {
                actionBtn.Visibility = Visibility.Collapsed;
                dismissBtn.Background = new SolidColorBrush(pal.Accent);
                dismissBtn.Foreground = Brushes.White;
            }

            // Auto-hide: 12s normal, 20s critical; disabled for critical in strictMode
            autoHideTimer.Stop();
            autoHideEnabled = !(isClay && payload.StrictMode);
            if (autoHideEnabled)
            {
                autoHideDuration = isClay ? TimeSpan.FromSeconds(20) : TimeSpan.FromSeconds(12);
                autoHideTimer.Interval = autoHideDuration;
                autoHideTimer.Start();
            }

            dismissing = false;
            BeginAnimation(OpacityProperty, null);
            BeginAnimation(TopProperty, null);
            BeginAnimation(LeftProperty, null);

            string kind = MascotController.ResolveAlertKind(payload);
            string mascotTone = isClay ? "clay" : isBlue ? "blue" : "amber";
            if (mascot != null) mascot.SetStatus(kind, mascotTone, true);

            UpdateLayout();
            Measure(new Size(Width, MaxHeight));
            double desiredH = Math.Min(MaxHeight, DesiredSize.Height > 0 ? DesiredSize.Height : 165);
            double targetLeft = Math.Max(wa.Left + 18, wa.Right - Width - 18);
            double targetTop = Math.Max(wa.Top + 18, wa.Bottom - desiredH - 18);
            Left = targetLeft;
            lastWinLeft = targetLeft;
            lastWinTop = targetTop;

            if (!IsVisible)
            {
                double startTop = isClay ? targetTop - 12 : targetTop + 12;
                Top = startTop;
                Opacity = 0;
                Show();
                UpdateLayout();
                if (ActualHeight > 0) targetTop = Math.Max(wa.Top + 18, wa.Bottom - ActualHeight - 18);
                lastWinTop = targetTop;
                if (SystemParameters.ClientAreaAnimation)
                {
                    Opacity = 1;
                    Top = targetTop;
                    Left = targetLeft;
                    BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { FillBehavior = FillBehavior.Stop });
                    BeginAnimation(TopProperty, new DoubleAnimation(startTop, targetTop, TimeSpan.FromMilliseconds(220))
                    {
                        EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                        FillBehavior = FillBehavior.Stop
                    });
                    if (isClay)
                    {
                        var shake = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(200), FillBehavior = FillBehavior.Stop };
                        shake.KeyFrames.Add(new LinearDoubleKeyFrame(targetLeft - 4, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(55))));
                        shake.KeyFrames.Add(new LinearDoubleKeyFrame(targetLeft + 3.5, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(115))));
                        shake.KeyFrames.Add(new LinearDoubleKeyFrame(targetLeft - 2, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(175))));
                        shake.KeyFrames.Add(new LinearDoubleKeyFrame(targetLeft, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(230))));
                        BeginAnimation(LeftProperty, shake);
                    }
                }
                else
                {
                    Opacity = 1;
                    Top = targetTop;
                }
            }
            else
            {
                Opacity = 1;
                UpdateLayout();
                Left = targetLeft;
                if (ActualHeight > 0) Top = Math.Max(wa.Top + 18, wa.Bottom - ActualHeight - 18);
                lastWinLeft = Left;
                lastWinTop = Top;
            }
        }
    }

    sealed class DashboardWindow : Window
    {
        readonly Guard guard;
        readonly MascotController mascot;
        readonly Grid onboardingOverlay;
        readonly TextBox txtOnboardName;
        readonly TextBox txtOnboardWorkEmail;
        readonly Button btnOnboardAddEmail;
        readonly Button btnOnboardAddActive;
        readonly WrapPanel onboardEmailChipsPanel;
        readonly List<string> onboardEmails = new List<string>();
        bool onboardInitialized = false;
        readonly TextBox txtOnboardMachine;
        readonly TextBox txtOnboardSyncUrl;
        readonly TextBlock onboardError;

        readonly Grid adminUnlockOverlay;
        readonly PasswordBox txtAdminKey;
        readonly TextBlock adminUnlockError;

        readonly Button navOverview;
        readonly Button navSettings;
        readonly Button navAdmin;
        readonly Border adminNavDivider;

        readonly Border aiFilterBar;
        readonly Button btnAiAll;
        readonly Button btnAiAgy;
        readonly Button btnAiClaude;
        string selectedAiFilter = "all";
        readonly TextBlock chartTitleText;
        readonly Border chartMorePill;
        readonly TextBlock chartMoreText;
        readonly System.Windows.Controls.Primitives.Popup chartMorePopup;
        readonly Border chartMorePopupCard;
        readonly StackPanel chartMoreOptionsPanel;
        int selectedChartDays = 7;
        DateTime chartPopupClosedAt = DateTime.MinValue;
        readonly Border modelRangePill;
        readonly TextBlock modelRangeText;
        readonly System.Windows.Controls.Primitives.Popup modelRangePopup;
        readonly Border modelRangePopupCard;
        readonly StackPanel modelRangeOptionsPanel;
        string selectedModelRange = "week";
        DateTime modelPopupClosedAt = DateTime.MinValue;
        readonly Dictionary<string, int> adminUserChartDays = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> adminUserModelRange = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        readonly TextBlock claudeHookStatusText;
        readonly Button btnToggleClaudeHook;
        readonly Button btnOptimizeClaude;
        readonly TextBlock claudeOptHintText;

        readonly FrameworkElement viewOverview;
        readonly ScrollViewer overviewScroll;
        readonly Border stickyCloseWeekWrap;
        readonly Button btnCloseWeekSticky;
        readonly Border stickyWeekDayPill;
        readonly TextBlock stickyWeekDayText;
        FrameworkElement weekSectionStart;
        FrameworkElement weekSectionEnd;
        readonly List<KeyValuePair<string, FrameworkElement>> weekDayMarkers = new List<KeyValuePair<string, FrameworkElement>>();
        bool showWeekChats = false;
        double smoothScrollTarget = 0;
        bool smoothScrollActive = false;
        DispatcherTimer smoothScrollTimer;
        readonly Grid viewDetails;
        readonly ScrollViewer viewSettings;
        readonly ScrollViewer viewAdmin;

        readonly TextBlock pageTitle;
        readonly TextBlock pageSubtitle;
        readonly Ellipse syncDot;
        readonly TextBlock sidebarSyncText;
        readonly TextBlock sidebarUserText;
        readonly TextBlock sidebarAccountText;
        readonly TextBlock sidebarLastSync;

        readonly Button btnToggleStrict;
        readonly Border strictSwitchTrack;
        readonly Border strictSwitchKnob;
        readonly TranslateTransform strictKnobTrans;
        readonly Button btnSnooze;
        readonly Border snoozeSwitchTrack;
        readonly Border snoozeSwitchKnob;
        readonly TranslateTransform snoozeKnobTrans;
        bool? lastStrictUiState;
        bool? lastSnoozeUiState;
        readonly Border syncSetupBanner;

        readonly TextBlock kpiStatusLabel;
        readonly TextBlock kpiPressureChats;
        readonly TextBlock todayEmailBreakdownText;
        readonly TextBlock kpiHeavyRatio;
        readonly TextBlock kpiTotalTokens;
        readonly Panel liveChatsList;
        readonly TextBlock liveChatsCount;
        readonly Ellipse livePulseDot;
        readonly TextBlock dailyTodayValue;
        readonly TextBlock dailyTrendText;
        readonly TextBlock dailyBudgetLabel;
        readonly ProgressBar dailyBudgetBar;
        readonly StackPanel dailyBudgetWrap;
        readonly Grid weeklyChartGrid;
        readonly TextBlock chartHoverReadout;
        readonly Grid rootGrid;
        string lastAppliedThemeKey = "";

        readonly TextBlock adminKpiUsers;
        readonly TextBlock adminKpiChats;
        readonly TextBlock adminKpiHeavy;
        readonly TextBlock adminKpiAlerts;
        readonly TextBlock adminFilterHint;

        readonly StackPanel stopNowList;
        readonly TextBlock insightHeaviestTitle;
        readonly TextBlock insightHeaviestMeta;
        readonly TextBlock insightPeakDayValue;
        readonly TextBlock insightPeakDayMeta;
        readonly StackPanel modelBreakdownList;
        readonly StackPanel burnDriversList;

        readonly Border adminCompareCard;
        readonly TextBlock adminCompareTotal;
        readonly StackPanel adminCompareList;
        readonly Border adminAccountsCard;
        readonly StackPanel adminAccountsList;
        readonly StackPanel adminUsersList;
        readonly ComboBox cmbStatusFilter;
        readonly ComboBox cmbAdminStatusFilter;
        readonly StackPanel conversationsList;
        readonly TextBlock footerStatus;
        readonly TextBlock dataDirLabel;
        readonly TextBlock settingsSavedMsg;
        readonly TextBlock syncStatusMsg;
        readonly Button btnCopyGasCode;

        readonly Border adminSettingsCard;
        readonly StackPanel syncUrlSection;
        readonly CheckBox chkAdminNotifyOthers;
        readonly PasswordBox txtNewAdminKey;

        readonly Button btnPresetCalm;
        readonly Button btnPresetBalanced;
        readonly Button btnPresetSaver;

        // Settings controls
        readonly TextBox txtUserName;
        readonly TextBox txtMachineId;
        readonly TextBox txtWorkEmail;
        readonly Button btnAddWorkEmail;
        readonly Button btnAddActiveWorkEmail;
        readonly WrapPanel workEmailChipsPanel;
        readonly WrapPanel workEmailSuggestPanel;
        readonly WrapPanel onboardEmailSuggestPanel;
        readonly TextBox txtAdminFilterEmail;
        readonly Button btnAddAdminFilterEmail;
        readonly WrapPanel adminFilterChipsPanel;
        readonly TextBox txtSyncUrl;
        readonly CheckBox chkStrictMode;
        readonly CheckBox chkShowPopups;
        readonly CheckBox chkWarnHeavy;
        readonly CheckBox chkWarnSwitch;
        readonly CheckBox chkWarnOrch;
        readonly TextBox txtWarnTokens;
        readonly TextBox txtStopTokens;
        readonly TextBox txtWarnSizeKB;
        readonly TextBox txtStopSizeKB;
        readonly TextBox txtWarnSteps;
        readonly TextBox txtBrowseLimit;
        readonly TextBox txtHeavySearchKB;
        readonly TextBox txtVisionLimit;
        readonly TextBox txtBigOutputKB;
        readonly TextBox txtPasteChars;
        readonly TextBox txtDailyBudget;

        bool allowClose;
        bool settingsLoaded;
        bool isRefreshing;
        int todayChatLimit = 15;
        int weekChatLimit = 25;
        string activeView = "overview";
        string selectedStatusFilter = "همه وضعیت‌ها";
        string selectedAdminStatusFilter = "همه وضعیت‌ها";
        readonly List<DateTime> brandClicks = new List<DateTime>();
        readonly HashSet<string> expandedAdminUsers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> expandedAdminSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, int> adminChatLimits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        static readonly Geometry MuteIconGeometry = CreateFrozenGeometry("M11,5 L6,9 H2 V15 H6 L11,19 V5 Z M23,9 L17,15 M17,9 L23,15");
        static readonly Geometry UnmuteIconGeometry = CreateFrozenGeometry("M11,5 L6,9 H2 V15 H6 L11,19 V5 Z M15.54,8.46 A5,5 0 0,1 15.54,15.54 M19.07,4.93 A10,10 0 0,1 19.07,19.07");
        static Geometry CreateFrozenGeometry(string data)
        {
            var g = Geometry.Parse(data);
            if (g != null && g.CanFreeze) g.Freeze();
            return g;
        }
        DispatcherTimer footerStatusTimer;
        DispatcherTimer settingsMsgTimer;

        public DashboardWindow(Guard guard)
        {
            this.guard = guard;
            Title = "مکث — مدیریت مصرف سهمیه";
            Icon = CreateWindowIcon();
            Width = 1040;
            Height = 720;
            MinWidth = 860;
            MinHeight = 580;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(Color.FromRgb(248, 249, 252));
            FontFamily = DataStore.AppFont;

            Grid root;
            using (var stream = typeof(DashboardWindow).Assembly.GetManifestResourceStream("DashboardWindow.xaml"))
                root = (Grid)XamlReader.Load(stream);
            System.Windows.Documents.TextElement.SetFontFamily(root, DataStore.AppFont);
            Content = root;

            mascot = MascotController.Attach(this, (Grid)root.FindName("DashPetHost"), 34.0, true, false);

            onboardingOverlay = (Grid)root.FindName("OnboardingOverlay");
            txtOnboardName = (TextBox)root.FindName("TxtOnboardName");
            txtOnboardWorkEmail = (TextBox)root.FindName("TxtOnboardWorkEmail");
            btnOnboardAddEmail = (Button)root.FindName("BtnOnboardAddEmail");
            btnOnboardAddActive = (Button)root.FindName("BtnOnboardAddActive");
            onboardEmailChipsPanel = (WrapPanel)root.FindName("OnboardEmailChipsPanel");
            txtOnboardMachine = (TextBox)root.FindName("TxtOnboardMachine");
            txtOnboardSyncUrl = (TextBox)root.FindName("TxtOnboardSyncUrl");
            onboardError = (TextBlock)root.FindName("OnboardError");

            adminUnlockOverlay = (Grid)root.FindName("AdminUnlockOverlay");
            txtAdminKey = (PasswordBox)root.FindName("TxtAdminKey");
            adminUnlockError = (TextBlock)root.FindName("AdminUnlockError");

            navOverview = (Button)root.FindName("NavOverview");
            navSettings = (Button)root.FindName("NavSettings");
            navAdmin = (Button)root.FindName("NavAdmin");
            adminNavDivider = (Border)root.FindName("AdminNavDivider");

            aiFilterBar = (Border)root.FindName("AiFilterBar");
            btnAiAll = (Button)root.FindName("BtnAiAll");
            btnAiAgy = (Button)root.FindName("BtnAiAgy");
            btnAiClaude = (Button)root.FindName("BtnAiClaude");

            claudeHookStatusText = (TextBlock)root.FindName("ClaudeHookStatusText");
            btnToggleClaudeHook = (Button)root.FindName("BtnToggleClaudeHook");
            btnOptimizeClaude = (Button)root.FindName("BtnOptimizeClaude");
            claudeOptHintText = (TextBlock)root.FindName("ClaudeOptHintText");

            viewOverview = (FrameworkElement)root.FindName("ViewOverview");
            overviewScroll = (ScrollViewer)root.FindName("OverviewScroll");
            stickyCloseWeekWrap = (Border)root.FindName("StickyCloseWeekWrap");
            btnCloseWeekSticky = (Button)root.FindName("BtnCloseWeekSticky");
            stickyWeekDayPill = (Border)root.FindName("StickyWeekDayPill");
            stickyWeekDayText = (TextBlock)root.FindName("StickyWeekDayText");
            viewDetails = (Grid)root.FindName("ViewDetails");
            viewSettings = (ScrollViewer)root.FindName("ViewSettings");
            viewAdmin = (ScrollViewer)root.FindName("ViewAdmin");

            pageTitle = (TextBlock)root.FindName("PageTitle");
            pageSubtitle = (TextBlock)root.FindName("PageSubtitle");
            syncDot = (Ellipse)root.FindName("SyncDot");
            sidebarSyncText = (TextBlock)root.FindName("SidebarSyncText");
            sidebarUserText = (TextBlock)root.FindName("SidebarUserText");
            sidebarAccountText = (TextBlock)root.FindName("SidebarAccountText");
            sidebarLastSync = (TextBlock)root.FindName("SidebarLastSync");

            btnToggleStrict = (Button)root.FindName("BtnToggleStrict");
            strictSwitchTrack = (Border)root.FindName("StrictSwitchTrack");
            strictSwitchKnob = (Border)root.FindName("StrictSwitchKnob");
            strictKnobTrans = (TranslateTransform)root.FindName("StrictKnobTrans");
            btnSnooze = (Button)root.FindName("BtnSnooze");
            snoozeSwitchTrack = (Border)root.FindName("SnoozeSwitchTrack");
            snoozeSwitchKnob = (Border)root.FindName("SnoozeSwitchKnob");
            snoozeKnobTrans = (TranslateTransform)root.FindName("SnoozeKnobTrans");
            syncSetupBanner = (Border)root.FindName("SyncSetupBanner");

            kpiStatusLabel = (TextBlock)root.FindName("KpiStatusLabel");
            kpiPressureChats = (TextBlock)root.FindName("KpiPressureChats");
            todayEmailBreakdownText = (TextBlock)root.FindName("TodayEmailBreakdownText");
            kpiHeavyRatio = (TextBlock)root.FindName("KpiHeavyRatio");
            kpiTotalTokens = (TextBlock)root.FindName("KpiTotalTokens");
            liveChatsList = (Panel)root.FindName("LiveChatsList");
            liveChatsCount = (TextBlock)root.FindName("LiveChatsCount");
            livePulseDot = (Ellipse)root.FindName("LivePulseDot");
            dailyTodayValue = (TextBlock)root.FindName("DailyTodayValue");
            dailyTrendText = (TextBlock)root.FindName("DailyTrendText");
            dailyBudgetLabel = (TextBlock)root.FindName("DailyBudgetLabel");
            dailyBudgetBar = (ProgressBar)root.FindName("DailyBudgetBar");
            dailyBudgetWrap = (StackPanel)root.FindName("DailyBudgetWrap");
            weeklyChartGrid = (Grid)root.FindName("WeeklyChartGrid");
            chartHoverReadout = (TextBlock)root.FindName("ChartHoverReadout");
            chartTitleText = (TextBlock)root.FindName("ChartTitleText");
            chartMorePill = (Border)root.FindName("ChartMorePill");
            chartMoreText = (TextBlock)root.FindName("ChartMoreText");
            chartMorePopup = (System.Windows.Controls.Primitives.Popup)root.FindName("ChartMorePopup");
            chartMorePopupCard = (Border)root.FindName("ChartMorePopupCard");
            chartMoreOptionsPanel = (StackPanel)root.FindName("ChartMoreOptionsPanel");
            rootGrid = root;

            adminKpiUsers = (TextBlock)root.FindName("AdminKpiUsers");
            adminKpiChats = (TextBlock)root.FindName("AdminKpiChats");
            adminKpiHeavy = (TextBlock)root.FindName("AdminKpiHeavy");
            adminKpiAlerts = (TextBlock)root.FindName("AdminKpiAlerts");
            adminFilterHint = (TextBlock)root.FindName("AdminFilterHint");

            stopNowList = (StackPanel)root.FindName("StopNowList");
            insightHeaviestTitle = (TextBlock)root.FindName("InsightHeaviestTitle");
            insightHeaviestMeta = (TextBlock)root.FindName("InsightHeaviestMeta");
            insightPeakDayValue = (TextBlock)root.FindName("InsightPeakDayValue");
            insightPeakDayMeta = (TextBlock)root.FindName("InsightPeakDayMeta");
            modelBreakdownList = (StackPanel)root.FindName("ModelBreakdownList");
            modelRangePill = (Border)root.FindName("ModelRangePill");
            modelRangeText = (TextBlock)root.FindName("ModelRangeText");
            modelRangePopup = (System.Windows.Controls.Primitives.Popup)root.FindName("ModelRangePopup");
            modelRangePopupCard = (Border)root.FindName("ModelRangePopupCard");
            modelRangeOptionsPanel = (StackPanel)root.FindName("ModelRangeOptionsPanel");
            burnDriversList = (StackPanel)root.FindName("BurnDriversList");

            adminCompareCard = (Border)root.FindName("AdminCompareCard");
            adminCompareTotal = (TextBlock)root.FindName("AdminCompareTotal");
            adminCompareList = (StackPanel)root.FindName("AdminCompareList");
            adminAccountsCard = (Border)root.FindName("AdminAccountsCard");
            adminAccountsList = (StackPanel)root.FindName("AdminAccountsList");
            adminUsersList = (StackPanel)root.FindName("AdminUsersList");
            cmbStatusFilter = (ComboBox)root.FindName("CmbStatusFilter");
            cmbAdminStatusFilter = (ComboBox)root.FindName("CmbAdminStatusFilter");
            conversationsList = (StackPanel)root.FindName("ConversationsList");
            footerStatus = (TextBlock)root.FindName("FooterStatus");
            dataDirLabel = (TextBlock)root.FindName("DataDirLabel");
            settingsSavedMsg = (TextBlock)root.FindName("SettingsSavedMsg");
            syncStatusMsg = (TextBlock)root.FindName("SyncStatusMsg");
            btnCopyGasCode = (Button)root.FindName("BtnCopyGasCode");

            adminSettingsCard = (Border)root.FindName("AdminSettingsCard");
            syncUrlSection = (StackPanel)root.FindName("SyncUrlSection");
            chkAdminNotifyOthers = (CheckBox)root.FindName("ChkAdminNotifyOthers");
            txtNewAdminKey = (PasswordBox)root.FindName("TxtNewAdminKey");

            btnPresetCalm = (Button)root.FindName("BtnPresetCalm");
            btnPresetBalanced = (Button)root.FindName("BtnPresetBalanced");
            btnPresetSaver = (Button)root.FindName("BtnPresetSaver");

            txtUserName = (TextBox)root.FindName("TxtUserName");
            txtMachineId = (TextBox)root.FindName("TxtMachineId");
            txtWorkEmail = (TextBox)root.FindName("TxtWorkEmail");
            btnAddWorkEmail = (Button)root.FindName("BtnAddWorkEmail");
            btnAddActiveWorkEmail = (Button)root.FindName("BtnAddActiveWorkEmail");
            workEmailChipsPanel = (WrapPanel)root.FindName("WorkEmailChipsPanel");
            workEmailSuggestPanel = (WrapPanel)root.FindName("WorkEmailSuggestPanel");
            onboardEmailSuggestPanel = (WrapPanel)root.FindName("OnboardEmailSuggestPanel");
            txtAdminFilterEmail = (TextBox)root.FindName("TxtAdminFilterEmail");
            btnAddAdminFilterEmail = (Button)root.FindName("BtnAddAdminFilterEmail");
            adminFilterChipsPanel = (WrapPanel)root.FindName("AdminFilterChipsPanel");
            txtSyncUrl = (TextBox)root.FindName("TxtSyncUrl");
            chkStrictMode = (CheckBox)root.FindName("ChkStrictMode");
            chkShowPopups = (CheckBox)root.FindName("ChkShowPopups");
            chkWarnHeavy = (CheckBox)root.FindName("ChkWarnHeavy");
            chkWarnSwitch = (CheckBox)root.FindName("ChkWarnSwitch");
            chkWarnOrch = (CheckBox)root.FindName("ChkWarnOrch");
            txtWarnTokens = (TextBox)root.FindName("TxtWarnTokens");
            txtStopTokens = (TextBox)root.FindName("TxtStopTokens");
            txtWarnSizeKB = (TextBox)root.FindName("TxtWarnSizeKB");
            txtStopSizeKB = (TextBox)root.FindName("TxtStopSizeKB");
            txtWarnSteps = (TextBox)root.FindName("TxtWarnSteps");
            txtBrowseLimit = (TextBox)root.FindName("TxtBrowseLimit");
            txtHeavySearchKB = (TextBox)root.FindName("TxtHeavySearchKB");
            txtVisionLimit = (TextBox)root.FindName("TxtVisionLimit");
            txtBigOutputKB = (TextBox)root.FindName("TxtBigOutputKB");
            txtPasteChars = (TextBox)root.FindName("TxtPasteChars");
            txtDailyBudget = (TextBox)root.FindName("TxtDailyBudget");

            navOverview.Click += delegate { SwitchView("overview"); };
            navSettings.Click += delegate { SwitchView("settings"); };
            navAdmin.Click += delegate { SwitchView("admin"); };
            ((Button)root.FindName("BtnGoToSyncSetup")).Click += delegate { SwitchView("settings"); };

            if (btnAiAll != null) btnAiAll.Click += delegate { selectedAiFilter = "all"; RefreshData(); };
            if (btnAiAgy != null) btnAiAgy.Click += delegate { selectedAiFilter = "antigravity"; RefreshData(); };
            if (btnAiClaude != null) btnAiClaude.Click += delegate { selectedAiFilter = "claude-code"; RefreshData(); };

            if (chartMorePill != null && chartMorePopup != null)
            {
                chartMorePopup.Closed += delegate { chartPopupClosedAt = DateTime.UtcNow; };
                chartMorePill.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs ev) { ev.Handled = true; };
                chartMorePill.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs ev)
                {
                    ev.Handled = true;
                    if (chartMorePopup.IsOpen)
                    {
                        chartMorePopup.IsOpen = false;
                        return;
                    }
                    if ((DateTime.UtcNow - chartPopupClosedAt).TotalMilliseconds < 250) return;
                    BuildChartMoreMenu(ThemeEngine.Detect());
                    chartMorePopup.IsOpen = true;
                };
                chartMorePill.MouseEnter += delegate
                {
                    var p = ThemeEngine.Detect();
                    chartMorePill.Background = new SolidColorBrush(p.AccentSoftBg);
                    if (chartMoreText != null) chartMoreText.Foreground = new SolidColorBrush(p.Accent);
                };
                chartMorePill.MouseLeave += delegate
                {
                    var p = ThemeEngine.Detect();
                    chartMorePill.Background = Brushes.Transparent;
                    if (chartMoreText != null) chartMoreText.Foreground = new SolidColorBrush(p.Accent);
                };
            }

            var notifCard = root.FindName("NotifCard") as Border;
            var notifClipHost = root.FindName("NotifCardClipHost") as Grid;
            if (notifCard != null && notifClipHost != null)
            {
                notifCard.SizeChanged += delegate
                {
                    if (notifCard.ActualWidth > 0 && notifCard.ActualHeight > 0)
                        notifClipHost.Clip = new RectangleGeometry(new Rect(0, 0, notifCard.ActualWidth, notifCard.ActualHeight), 18, 18);
                };
            }

            if (modelRangePill != null && modelRangePopup != null)
            {
                modelRangePopup.Closed += delegate { modelPopupClosedAt = DateTime.UtcNow; };
                modelRangePill.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs ev) { ev.Handled = true; };
                modelRangePill.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs ev)
                {
                    ev.Handled = true;
                    if (modelRangePopup.IsOpen)
                    {
                        modelRangePopup.IsOpen = false;
                        return;
                    }
                    if ((DateTime.UtcNow - modelPopupClosedAt).TotalMilliseconds < 250) return;
                    BuildModelRangeMenu(ThemeEngine.Detect());
                    modelRangePopup.IsOpen = true;
                };
                modelRangePill.MouseEnter += delegate
                {
                    var p = ThemeEngine.Detect();
                    modelRangePill.Background = new SolidColorBrush(p.AccentSoftBg);
                    if (modelRangeText != null) modelRangeText.Foreground = new SolidColorBrush(p.Accent);
                };
                modelRangePill.MouseLeave += delegate
                {
                    var p = ThemeEngine.Detect();
                    modelRangePill.Background = Brushes.Transparent;
                    if (modelRangeText != null) modelRangeText.Foreground = new SolidColorBrush(p.Accent);
                };
            }

            if (btnAddWorkEmail != null) btnAddWorkEmail.Click += delegate { AddWorkEmailFromInput(); };
            if (btnAddActiveWorkEmail != null) btnAddActiveWorkEmail.Click += delegate { AddActiveWorkEmail(); };
            if (txtWorkEmail != null)
            {
                txtWorkEmail.KeyDown += delegate(object s, KeyEventArgs e)
                {
                    if (e.Key == Key.Enter) { e.Handled = true; AddWorkEmailFromInput(); }
                };
            }
            if (btnAddAdminFilterEmail != null) btnAddAdminFilterEmail.Click += delegate { AddAdminFilterEmailFromInput(); };
            if (txtAdminFilterEmail != null)
            {
                txtAdminFilterEmail.KeyDown += delegate(object s, KeyEventArgs e)
                {
                    if (e.Key == Key.Enter) { e.Handled = true; AddAdminFilterEmailFromInput(); }
                };
            }

            if (overviewScroll != null)
            {
                smoothScrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
                smoothScrollTimer.Tick += delegate
                {
                    double cur = overviewScroll.VerticalOffset;
                    double diff = smoothScrollTarget - cur;
                    if (Math.Abs(diff) < 0.6)
                    {
                        overviewScroll.ScrollToVerticalOffset(smoothScrollTarget);
                        smoothScrollActive = false;
                        smoothScrollTimer.Stop();
                    }
                    else
                    {
                        overviewScroll.ScrollToVerticalOffset(cur + diff * 0.24);
                    }
                };
                overviewScroll.ScrollChanged += delegate { UpdateStickyWeekHeader(); };
                overviewScroll.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs we)
                {
                    we.Handled = true;
                    if (!smoothScrollActive) smoothScrollTarget = overviewScroll.VerticalOffset;
                    smoothScrollTarget = Math.Max(0, Math.Min(overviewScroll.ScrollableHeight, smoothScrollTarget - we.Delta * 0.85));
                    smoothScrollActive = true;
                    if (!smoothScrollTimer.IsEnabled) smoothScrollTimer.Start();
                };
            }

            if (stickyCloseWeekWrap != null)
            {
                stickyCloseWeekWrap.MouseLeftButtonUp += delegate { CollapseWeekAccordion(); };
            }
            if (btnCloseWeekSticky != null)
            {
                btnCloseWeekSticky.Click += delegate { CollapseWeekAccordion(); };
            }

            if (btnToggleClaudeHook != null)
            {
                btnToggleClaudeHook.Click += delegate
                {
                    bool installed = DataStore.IsClaudeHookInstalled();
                    if (DataStore.ToggleClaudeHook(!installed))
                    {
                        UpdateClaudeSettingsUI();
                        ShowFooterStatus(!installed ? "هوک Claude Code متصل شد ✓" : "اتصال هوک Claude Code قطع شد");
                    }
                    else
                    {
                        ShowFooterStatus("خطا در ویرایش تنظیمات ~/.claude/settings.json");
                    }
                };
            }
            if (btnOptimizeClaude != null)
            {
                btnOptimizeClaude.Click += delegate
                {
                    if (DataStore.ApplyClaudeOptimizations())
                    {
                        UpdateClaudeSettingsUI();
                        ShowFooterStatus("تنظیمات بهینه مصرف Claude Code اعمال شد ✓");
                    }
                    else
                    {
                        ShowFooterStatus("خطا در اعمال تنظیمات بهینه کلود");
                    }
                };
            }

            // Discreet admin unlock: 5 clicks on brand area within 2.5s OR Ctrl+Shift+A
            ((StackPanel)root.FindName("BrandClickArea")).MouseLeftButtonDown += delegate
            {
                DateTime now = DateTime.UtcNow;
                brandClicks.RemoveAll(t => (now - t).TotalSeconds > 2.5);
                brandClicks.Add(now);
                if (brandClicks.Count >= 5)
                {
                    brandClicks.Clear();
                    OpenAdminUnlock();
                }
            };
            PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.A && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == (ModifierKeys.Control | ModifierKeys.Shift))
                {
                    e.Handled = true;
                    OpenAdminUnlock();
                }
                else if (e.Key == Key.Escape && adminUnlockOverlay.Visibility == Visibility.Visible)
                {
                    adminUnlockOverlay.Visibility = Visibility.Collapsed;
                    e.Handled = true;
                }
            };

            ((Button)root.FindName("BtnAdminUnlock")).Click += delegate { TryAdminUnlock(); };
            ((Button)root.FindName("BtnAdminCancel")).Click += delegate { adminUnlockOverlay.Visibility = Visibility.Collapsed; };
            txtAdminKey.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) TryAdminUnlock(); };

            ((Button)root.FindName("BtnExportTeamCsv")).Click += delegate { ExportTeamCsv(); };
            ((Button)root.FindName("BtnAdminSync")).Click += delegate { SyncWithCloud(true); };
            ((Button)root.FindName("BtnAdminLock")).Click += delegate
            {
                var cfg = DataStore.LoadConfig();
                cfg.adminUnlocked = false;
                DataStore.SaveConfig(cfg);
                if (activeView == "admin") SwitchView("overview");
                RefreshData();
                ShowFooterStatus("دسترسی ادمین قفل شد");
            };

            cmbStatusFilter.Items.Add("همه وضعیت‌ها");
            cmbStatusFilter.Items.Add("پرفشار (زیاد و بحرانی)");
            cmbStatusFilter.SelectedIndex = 0;
            cmbStatusFilter.SelectionChanged += delegate
            {
                if (cmbStatusFilter.SelectedItem != null)
                {
                    selectedStatusFilter = cmbStatusFilter.SelectedItem.ToString();
                    RefreshData();
                }
            };

            cmbAdminStatusFilter.Items.Add("همه وضعیت‌ها");
            cmbAdminStatusFilter.Items.Add("پرفشار (زیاد و بحرانی)");
            cmbAdminStatusFilter.SelectedIndex = 0;
            cmbAdminStatusFilter.SelectionChanged += delegate
            {
                if (cmbAdminStatusFilter.SelectedItem != null)
                {
                    selectedAdminStatusFilter = cmbAdminStatusFilter.SelectedItem.ToString();
                    RefreshData();
                }
            };

            btnPresetCalm.Click += delegate { ApplyPreset("calm"); };
            btnPresetBalanced.Click += delegate { ApplyPreset("balanced"); };
            btnPresetSaver.Click += delegate { ApplyPreset("saver"); };

            if (btnOnboardAddEmail != null) btnOnboardAddEmail.Click += delegate { AddOnboardEmailFromInput(); };
            if (btnOnboardAddActive != null) btnOnboardAddActive.Click += delegate { AddActiveOnboardEmail(); };
            if (txtOnboardWorkEmail != null)
            {
                txtOnboardWorkEmail.KeyDown += delegate(object s, KeyEventArgs e)
                {
                    if (e.Key == Key.Enter) { e.Handled = true; AddOnboardEmailFromInput(); }
                };
            }

            ((Button)root.FindName("BtnOnboardSave")).Click += delegate
            {
                string name = (txtOnboardName.Text ?? "").Trim();
                if (name.Length < 2)
                {
                    onboardError.Text = "نام خود را وارد کنید.";
                    return;
                }
                var typedEmails = DataStore.ParseAccountList(txtOnboardWorkEmail.Text ?? "");
                foreach (var em in typedEmails)
                {
                    if (!onboardEmails.Contains(em)) onboardEmails.Add(em);
                }
                if (onboardEmails.Count == 0)
                {
                    onboardError.Text = "حداقل یک ایمیل کاری اضافه کنید (یا روی «اکانت فعلی» کلیک کنید).";
                    return;
                }
                var cfg = DataStore.LoadConfig();
                cfg.userName = name;
                cfg.workEmail = DataStore.JoinAccountList(onboardEmails);
                string mach = (txtOnboardMachine.Text ?? "").Trim();
                cfg.machineId = string.IsNullOrWhiteSpace(mach) ? Environment.MachineName : mach;
                string enteredSync = (txtOnboardSyncUrl.Text ?? "").Trim();
                cfg.syncUrl = string.IsNullOrWhiteSpace(enteredSync) ? GuardConfig.DefaultSyncUrl : enteredSync;
                DataStore.SaveConfig(cfg);
                foreach (var em in onboardEmails) CloudSync.NotifyEmailAddedAsync(em);
                CloudSync.PushSnapshotAsync();
                settingsLoaded = false;
                onboardInitialized = false;
                onboardingOverlay.Visibility = Visibility.Collapsed;
                RefreshData();
                if (!string.IsNullOrWhiteSpace(cfg.syncUrl) && cfg.adminUnlocked) SyncWithCloud(true);
            };

            btnToggleStrict.Click += delegate
            {
                var cfg = DataStore.LoadConfig();
                cfg.strictMode = !cfg.strictMode;
                DataStore.SaveConfig(cfg);
                settingsLoaded = false;
                RefreshData();
            };

            btnSnooze.Click += delegate
            {
                var cfg = DataStore.LoadConfig();
                if (DataStore.IsMuted(cfg))
                {
                    cfg.mutedUntil = "";
                    cfg.showPopups = true;
                }
                else
                {
                    cfg.mutedUntil = DateTimeOffset.UtcNow.AddMinutes(30).ToString("o", CultureInfo.InvariantCulture);
                }
                DataStore.SaveConfig(cfg);
                settingsLoaded = false;
                RefreshData();
            };

            ((Button)root.FindName("BtnClearOldChats")).Click += delegate
            {
                var cfg = DataStore.LoadConfig();
                int removed = DataStore.ClearOldConversations(7, cfg);
                RefreshData();
                ShowFooterStatus(removed > 0 ? DataStore.FormatNumber(removed) + " گفتگوی قدیمی پاک شد" : "گفتگوی قدیمی‌تر از ۷ روز وجود ندارد");
            };

            ((Button)root.FindName("BtnSaveSettings")).Click += delegate { SaveSettingsFromForm(); };
            ((Button)root.FindName("BtnTestSync")).Click += delegate
            {
                SaveSettingsFromForm();
                SyncWithCloud(true);
            };
            ((Button)root.FindName("BtnCopyGasCode")).Click += delegate
            {
                try
                {
                    string gasPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Code.gs");
                    if (File.Exists(gasPath))
                    {
                        Clipboard.SetText(File.ReadAllText(gasPath, Encoding.UTF8));
                        syncStatusMsg.Text = "کد Google Apps Script کپی شد ✓";
                    }
                    else
                    {
                        syncStatusMsg.Text = "فایل Code.gs در پوشه نصب پیدا نشد.";
                    }
                }
                catch { }
            };
            ((Button)root.FindName("BtnResetDefaults")).Click += delegate
            {
                var prev = DataStore.LoadConfig();
                var def = new GuardConfig
                {
                    userName = prev.userName,
                    machineId = prev.machineId,
                    workEmail = prev.workEmail,
                    syncUrl = prev.syncUrl,
                    adminUnlocked = prev.adminUnlocked,
                    adminNotifyOthers = prev.adminNotifyOthers,
                    adminKey = prev.adminKey
                };
                DataStore.SaveConfig(def);
                settingsLoaded = false;
                RefreshData();
                ShowSettingsMsg("آستانه‌ها به پیش‌فرض برگشت");
            };
            ((Button)root.FindName("BtnTestAlert")).Click += delegate
            {
                guard.ShowAlert(new AlertPayload
                {
                    ChatTitle = "طراحی صفحه داشبورد",
                    Model = "Claude Sonnet",
                    Headline = "مصرف این گفتگو بالا رفته",
                    Text = "حجم این گفتگو زیاد شده و در هر پاسخ، بخش بزرگی از سابقه قبلی دوباره پردازش می‌شود.",
                    Tone = "amber",
                    Tag = "مصرف بالا",
                    Suggestion = "با دستور /compact سابقه گفتگو را فشرده کن یا برای موضوع جدید چت تازه باز کن.",
                    ActionLabel = "کپی دستور /compact",
                    ActionPrompt = "/compact",
                    PressureLevel = "high",
                    PressurePercent = 74
                });
            };

            var btnOpenDir = (Button)root.FindName("BtnOpenDataDir");
            btnOpenDir.ToolTip = DataStore.StateDir;
            btnOpenDir.Visibility = Visibility.Collapsed;
            btnOpenDir.Click += delegate
            {
                try { Process.Start("explorer.exe", DataStore.StateDir); } catch { }
            };

            dataDirLabel.Text = DataStore.StateDir;
            Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e)
            {
                if (!allowClose) { e.Cancel = true; Hide(); }
            };
        }

        public void CloseForExit() { allowClose = true; Close(); }

        void OpenAdminUnlock()
        {
            var cfg = DataStore.LoadConfig();
            if (cfg.adminUnlocked)
            {
                SwitchView("admin");
                return;
            }
            txtAdminKey.Password = "";
            adminUnlockError.Text = "";
            adminUnlockOverlay.Visibility = Visibility.Visible;
            txtAdminKey.Focus();
        }

        void TryAdminUnlock()
        {
            var cfg = DataStore.LoadConfig();
            string entered = (txtAdminKey.Password ?? "").Trim();
            if (entered.Length == 0)
            {
                adminUnlockError.Text = "کلید ادمین را وارد کنید.";
                txtAdminKey.Focus();
                return;
            }
            if (DataStore.VerifyAdminKey(entered, cfg))
            {
                cfg.adminUnlocked = true;
                DataStore.SaveConfig(cfg);
                adminUnlockOverlay.Visibility = Visibility.Collapsed;
                txtAdminKey.Password = "";
                RefreshData();
                SwitchView("admin");
                if (!string.IsNullOrWhiteSpace(cfg.syncUrl)) SyncWithCloud(true);
                ShowFooterStatus("دسترسی ادمین فعال شد");
                return;
            }
            adminUnlockError.Text = "در حال بررسی کلید با سرور...";
            CloudSync.VerifyAdminKeyWithServerAsync(entered, delegate(bool ok, string err)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (ok)
                    {
                        var latest = DataStore.LoadConfig();
                        latest.adminKey = entered;
                        latest.adminUnlocked = true;
                        DataStore.SaveConfig(latest);
                        adminUnlockOverlay.Visibility = Visibility.Collapsed;
                        txtAdminKey.Password = "";
                        RefreshData();
                        SwitchView("admin");
                        ShowFooterStatus("دسترسی ادمین فعال شد");
                    }
                    else
                    {
                        adminUnlockError.Text = !string.IsNullOrWhiteSpace(err) ? err : "کلید ادمین نادرست است.";
                        txtAdminKey.Password = "";
                        txtAdminKey.Focus();
                    }
                }));
            });
        }

        void SwitchView(string view)
        {
            if (view == "details") view = "overview";
            activeView = view;
            viewOverview.Visibility = view == "overview" ? Visibility.Visible : Visibility.Collapsed;
            viewDetails.Visibility = Visibility.Collapsed;
            viewSettings.Visibility = view == "settings" ? Visibility.Visible : Visibility.Collapsed;
            viewAdmin.Visibility = view == "admin" ? Visibility.Visible : Visibility.Collapsed;

            StyleNav(navOverview, view == "overview");
            StyleNav(navSettings, view == "settings");
            StyleNav(navAdmin, view == "admin");

            if (view == "overview")
            {
                pageTitle.Text = "وضعیت مصرف";
                pageSubtitle.Text = "";
                RefreshData();
            }
            else if (view == "admin")
            {
                pageTitle.Text = "پنل ادمین";
                pageSubtitle.Text = "همه کاربران و گفتگوها";
                RefreshData();
            }
            else
            {
                pageTitle.Text = "تنظیمات";
                pageSubtitle.Text = "";
            }
            pageSubtitle.Visibility = string.IsNullOrWhiteSpace(pageSubtitle.Text) ? Visibility.Collapsed : Visibility.Visible;
        }

        static void StyleNav(Button btn, bool active)
        {
            btn.Background = new SolidColorBrush(active ? Color.FromRgb(241, 242, 253) : Colors.Transparent);
            btn.Foreground = new SolidColorBrush(active ? Color.FromRgb(66, 30, 117) : Color.FromRgb(74, 71, 92));
        }

        public void SyncWithCloud(bool showFeedback)
        {
            var cfg = DataStore.LoadConfig();
            if (string.IsNullOrWhiteSpace(cfg.syncUrl))
            {
                if (showFeedback) ShowFooterStatus("ابتدا لینک گوگل اسکریپت را در تنظیمات وارد کنید");
                return;
            }
            if (showFeedback) syncStatusMsg.Text = "در حال همگام‌سازی...";
            CloudSync.PullSummaryAsync(delegate(TeamSummary summary, string err)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (summary != null)
                    {
                        RefreshData();
                        sidebarLastSync.Text = "آخرین همگام‌سازی: " + DataStore.ToPersianDigits(DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture));
                        if (showFeedback)
                        {
                            syncStatusMsg.Text = "متصل و همگام‌سازی شد ✓";
                            ShowFooterStatus("دیتای تیم از گوگل درایو به‌روزرسانی شد");
                        }
                    }
                    else if (showFeedback)
                    {
                        syncStatusMsg.Text = "خطا: " + (err ?? "نامشخص");
                    }
                }));
            });
        }

        void ShowFooterStatus(string msg)
        {
            footerStatus.Text = msg;
            if (footerStatusTimer == null)
            {
                footerStatusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.8) };
                footerStatusTimer.Tick += delegate { footerStatusTimer.Stop(); footerStatus.Text = ""; };
            }
            footerStatusTimer.Stop();
            footerStatusTimer.Start();
        }

        void ShowSettingsMsg(string msg)
        {
            settingsSavedMsg.Text = msg;
            if (settingsMsgTimer == null)
            {
                settingsMsgTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.8) };
                settingsMsgTimer.Tick += delegate { settingsMsgTimer.Stop(); settingsSavedMsg.Text = ""; };
            }
            settingsMsgTimer.Stop();
            settingsMsgTimer.Start();
        }

        public void RefreshData()
        {
            if (isRefreshing) return;
            isRefreshing = true;
            try
            {
                RefreshDataCore();
            }
            finally
            {
                isRefreshing = false;
            }
        }

        void RefreshDataCore()
        {
            var cfg = DataStore.LoadConfig();

            if (string.IsNullOrWhiteSpace(cfg.userName))
            {
                if (!onboardInitialized)
                {
                    onboardInitialized = true;
                    txtOnboardMachine.Text = string.IsNullOrWhiteSpace(cfg.machineId) ? Environment.MachineName : cfg.machineId;
                    txtOnboardWorkEmail.Text = "";
                    txtOnboardSyncUrl.Text = cfg.syncUrl ?? "";
                    onboardEmails.Clear();
                    onboardEmails.AddRange(DataStore.ParseAccountList(cfg.workEmail));
                    RenderAccountChips(onboardEmailChipsPanel, onboardEmails, RemoveOnboardEmail, ThemeEngine.Detect(), cfg.adminUnlocked);
                    RefreshOnboardEmailSuggestions();
                }
                onboardingOverlay.Visibility = Visibility.Visible;
            }
            else
            {
                onboardInitialized = false;
                onboardingOverlay.Visibility = Visibility.Collapsed;
            }

            bool isAdmin = cfg.adminUnlocked;
            navAdmin.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
            adminNavDivider.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
            btnCopyGasCode.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
            if (syncUrlSection != null) syncUrlSection.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
            adminSettingsCard.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
            if (!isAdmin && activeView == "admin") SwitchView("overview");

            bool hasSync = !string.IsNullOrWhiteSpace(cfg.syncUrl);
            string activeEmail = DataStore.GetActiveAntigravityEmail();
            bool hasWorkFilter = !string.IsNullOrWhiteSpace(cfg.workEmail);
            bool isWorkActive = DataStore.IsWorkAccount(activeEmail, cfg.workEmail);

            if (!hasSync)
            {
                syncDot.Fill = new SolidColorBrush(Color.FromRgb(148, 163, 184));
                sidebarSyncText.Text = "حالت محلی";
            }
            else if (hasWorkFilter && !isWorkActive)
            {
                syncDot.Fill = new SolidColorBrush(Color.FromRgb(245, 158, 11));
                sidebarSyncText.Text = "اکانت شخصی (ارسال متوقف)";
            }
            else
            {
                syncDot.Fill = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                sidebarSyncText.Text = isAdmin ? "متصل (ادمین)" : "متصل به سازمان";
            }

            sidebarUserText.Text = string.IsNullOrWhiteSpace(cfg.userName) ? "کاربر: ثبت‌نشده" : cfg.userName + " (" + cfg.machineId + ")";
            sidebarAccountText.Text = !string.IsNullOrWhiteSpace(activeEmail) ? activeEmail : "";
            sidebarAccountText.Visibility = !string.IsNullOrWhiteSpace(activeEmail) ? Visibility.Visible : Visibility.Collapsed;
            syncSetupBanner.Visibility = hasSync ? Visibility.Collapsed : Visibility.Visible;

            bool muted = DataStore.IsMuted(cfg);
            UpdateToggleSwitch(strictSwitchTrack, strictKnobTrans, cfg.strictMode, Color.FromRgb(66, 30, 117), Color.FromRgb(216, 220, 232), lastStrictUiState.HasValue && lastStrictUiState.Value != cfg.strictMode);
            lastStrictUiState = cfg.strictMode;
            btnToggleStrict.BorderBrush = new SolidColorBrush(cfg.strictMode ? Color.FromRgb(196, 181, 253) : Color.FromRgb(230, 232, 242));

            UpdateToggleSwitch(snoozeSwitchTrack, snoozeKnobTrans, muted, Color.FromRgb(229, 115, 115), Color.FromRgb(216, 220, 232), lastSnoozeUiState.HasValue && lastSnoozeUiState.Value != muted);
            lastSnoozeUiState = muted;
            btnSnooze.BorderBrush = new SolidColorBrush(muted ? Color.FromRgb(252, 165, 165) : Color.FromRgb(230, 232, 242));

            // 1. User's personal data (last 7 days)
            var localChatsAll = DataStore.LoadLocalConversations(cfg);
            var detectedTheme = ThemeEngine.Detect();
            string themeKey = (detectedTheme.IsDark ? "D:" : "L:") + detectedTheme.Name + ":" + detectedTheme.WindowBg.ToString();
            if (themeKey != lastAppliedThemeKey)
            {
                lastAppliedThemeKey = themeKey;
                ThemeEngine.ApplyToDashboardTree(rootGrid, detectedTheme);
            }

            TeamSummary teamCached = hasSync ? DataStore.LoadCachedTeamSummary() : null;

            if (activeView == "overview")
            {
            DateTime todayDate = DateTime.Now.Date;
            DateTimeOffset cutoff7d = new DateTimeOffset(todayDate.AddDays(-6), DateTimeOffset.Now.Offset);
            var activeUserChatsAll = new List<ConversationInfo>();
            bool hasAgyChats = false;
            bool hasClaudeChats = false;
            foreach (var c in localChatsAll)
            {
                if (c.UpdatedAt >= cutoff7d)
                {
                    activeUserChatsAll.Add(c);
                    if (string.Equals(c.Client, "claude-code", StringComparison.OrdinalIgnoreCase)) hasClaudeChats = true;
                    else hasAgyChats = true;
                }
            }
            bool showMultiAi = hasAgyChats && hasClaudeChats;
            if (!showMultiAi) selectedAiFilter = "all";
            if (aiFilterBar != null)
            {
                aiFilterBar.Visibility = showMultiAi ? Visibility.Visible : Visibility.Collapsed;
                if (showMultiAi)
                {
                    StyleAiPill(btnAiAll, selectedAiFilter == "all");
                    StyleAiPill(btnAiAgy, selectedAiFilter == "antigravity");
                    StyleAiPill(btnAiClaude, selectedAiFilter == "claude-code");
                }
            }

            var activeUserChats = new List<ConversationInfo>();
            foreach (var c in activeUserChatsAll)
            {
                if (selectedAiFilter == "all" ||
                    (selectedAiFilter == "claude-code" && string.Equals(c.Client, "claude-code", StringComparison.OrdinalIgnoreCase)) ||
                    (selectedAiFilter == "antigravity" && !string.Equals(c.Client, "claude-code", StringComparison.OrdinalIgnoreCase)))
                {
                    activeUserChats.Add(c);
                }
            }

            // Build 7-day daily burn map (merging daily_usage.json with conversation fallback)
            var dailyJson = DataStore.LoadDailyBurnMap();
            var chatDaySums = new Dictionary<string, long>(StringComparer.Ordinal);
            long userTokens = 0;
            long userHeavyTokens = 0;
            long recent3dTokens = 0;
            long recent3dHeavy = 0;
            DateTimeOffset cutoff3d = new DateTimeOffset(todayDate.AddDays(-2), DateTimeOffset.Now.Offset);

            foreach (var c in activeUserChats)
            {
                long burn = c.EffectiveTokens;
                userTokens += burn;
                long hBurn = c.HeavyBurnTokens > 0 ? c.HeavyBurnTokens : (c.IsHeavy ? burn : 0);
                userHeavyTokens += hBurn;

                string dk = c.UpdatedAt.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (!chatDaySums.ContainsKey(dk)) chatDaySums[dk] = 0;
                chatDaySums[dk] += burn;

                if (c.UpdatedAt >= cutoff3d)
                {
                    recent3dTokens += burn;
                    recent3dHeavy += hBurn;
                }
            }

            var weekDays = new DateTime[7];
            var weekBurns = new long[7];
            var weekIsWork = new bool[7];
            long workWeekTotal = 0;
            long workDayActiveSum = 0;
            int workDayActiveCount = 0;
            long last3dSum = 0;
            long prev4dSum = 0;

            for (int i = 0; i < 7; i++)
            {
                DateTime d = todayDate.AddDays(-(6 - i));
                weekDays[i] = d;
                string dk = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                bool hasDailyJson = selectedAiFilter == "all" && dailyJson.ContainsKey(dk);
                long jVal = hasDailyJson ? dailyJson[dk] : 0;
                long cVal = chatDaySums.ContainsKey(dk) ? chatDaySums[dk] : 0;
                long val = hasDailyJson ? jVal : cVal;
                weekBurns[i] = val;

                // Working days in Iran: Saturday (شنبه) through Wednesday (چهارشنبه)
                DayOfWeek dow = d.DayOfWeek;
                bool isWork = (dow == DayOfWeek.Saturday || dow == DayOfWeek.Sunday || dow == DayOfWeek.Monday || dow == DayOfWeek.Tuesday || dow == DayOfWeek.Wednesday);
                weekIsWork[i] = isWork;
                if (isWork)
                {
                    workWeekTotal += val;
                    if (val > 0) { workDayActiveSum += val; workDayActiveCount++; }
                }

                if (i >= 4) last3dSum += val;
                else prev4dSum += val;
            }

            double myMachineScale = DataStore.GetEffectiveThresholdScale(cfg.machineId, cfg.strictMode);
            long myWarnTok = (long)Math.Round(cfg.warnTokens * myMachineScale);
            long myStopTok = (long)Math.Round(cfg.stopTokens * myMachineScale);
            long myWarnBytes = (long)Math.Round(cfg.warnSizeKB * 1024L * myMachineScale);
            long myStopBytes = (long)Math.Round(cfg.stopSizeKB * 1024L * myMachineScale);
            int myWarnSteps = Math.Max(1, (int)Math.Round(cfg.warnSteps * myMachineScale));

            long myCurrent5hBurn = 0;
            long sharedCurrent5hBurn = 0;
            int sharedAccountPeers = 1;
            long burstThreshold = cfg.dailyBudgetTokens > 0
                ? Math.Max((long)Math.Round(600000L * myMachineScale), cfg.dailyBudgetTokens / 2)
                : (long)Math.Round(1200000L * myMachineScale);
            DateTimeOffset cutoff5hNow = DateTimeOffset.Now.AddHours(-5);
            int critChatsToday = 0;
            int highChatsToday = 0;
            var todayByEmail = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            long todayEmailTotal = 0;

            foreach (var c in activeUserChats)
            {
                if (c.UpdatedAt >= cutoff5hNow && c.EffectiveTokens > 0) myCurrent5hBurn += c.EffectiveTokens;
                if (c.UpdatedAt.ToLocalTime().Date == todayDate)
                {
                    if (c.LastTokens >= myStopTok || c.LastSeenSize >= myStopBytes) critChatsToday++;
                    else if (c.LastTokens >= myWarnTok || c.LastSeenSize >= myWarnBytes || c.Steps >= myWarnSteps) highChatsToday++;

                    string em = (c.AccountEmail ?? "").Trim().ToLowerInvariant();
                    long eff = c.EffectiveTokens;
                    if (em.Length > 0 && eff > 0)
                    {
                        todayByEmail[em] = (todayByEmail.ContainsKey(em) ? todayByEmail[em] : 0) + eff;
                        todayEmailTotal += eff;
                    }
                }
            }
            sharedCurrent5hBurn = myCurrent5hBurn;

            if (hasSync && !string.IsNullOrWhiteSpace(activeEmail))
            {
                if (teamCached != null && teamCached.Conversations != null)
                {
                    var peerSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    string selfKey = (cfg.userName ?? "") + "@" + (cfg.machineId ?? "");
                    peerSet.Add(selfKey);
                    foreach (var rc in teamCached.Conversations)
                    {
                        if (!string.Equals(rc.AccountEmail ?? "", activeEmail, StringComparison.OrdinalIgnoreCase)) continue;
                        string rKey = (rc.UserName ?? "") + "@" + (rc.MachineId ?? "");
                        if (string.Equals(rKey, selfKey, StringComparison.OrdinalIgnoreCase)) continue;
                        peerSet.Add(rKey);
                        if (rc.UpdatedAt >= cutoff5hNow && rc.EffectiveTokens > 0)
                            sharedCurrent5hBurn += rc.EffectiveTokens;
                    }
                    sharedAccountPeers = peerSet.Count;
                }
            }

            // Baseline per working day: user budget if configured, else 20M (15M outside MSI PC)
            double workAvg = workDayActiveCount > 0 ? (double)workDayActiveSum / workDayActiveCount : 0;
            double baselineDaily = cfg.dailyBudgetTokens > 0
                ? (double)cfg.dailyBudgetTokens
                : 20000000.0 * myMachineScale;

            int active3dDays = 0;
            for (int i = 4; i < 7; i++) if (weekBurns[i] > 0) active3dDays++;
            int activePrev4dDays = 0;
            for (int i = 0; i < 4; i++) if (weekBurns[i] > 0) activePrev4dDays++;
            double avg3d = active3dDays > 0 ? (double)last3dSum / active3dDays : 0;
            double prev4dAvg = activePrev4dDays > 0 ? (double)prev4dSum / activePrev4dDays : 0;
            double heavy3dPct = recent3dTokens > 0 ? (recent3dHeavy * 100.0 / recent3dTokens) : 0;
            long todayBurn = weekBurns[6];

            bool prevHasComparable = false;
            for (int i = 0; i < 4; i++)
            {
                string dk = weekDays[i].ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (dailyJson.ContainsKey(dk) && dailyJson[dk] > 0) prevHasComparable = true;
            }
            bool improvingTrend = prevHasComparable && prev4dAvg > 0 && avg3d > 0 && avg3d <= prev4dAvg * 0.85;
            bool risingTrend = prevHasComparable && prev4dAvg > 0 && avg3d >= prev4dAvg * 1.25;

            string statusText;
            string statusNote;
            Color statusColor;
            string mascotMode;

            if (todayBurn == 0 && myCurrent5hBurn == 0)
            {
                statusText = "آماده";
                statusNote = "امروز هنوز مصرفی ثبت نشده؛ شروع تازه و بدون فشار";
                statusColor = detectedTheme.Accent;
                mascotMode = "rest";
            }
            else
            {
                EvaluateDailyBurn(todayBurn, cfg.machineId, cfg.strictMode, out statusText, out statusColor, out mascotMode);
                double todayM = todayBurn / 1000000.0;
                double t18 = 18.0 * myMachineScale;
                double t20 = 20.0 * myMachineScale;
                double t22 = 22.0 * myMachineScale;
                double t30 = 30.0 * myMachineScale;
                double t35 = 35.0 * myMachineScale;
                Func<double, string> fmtM = delegate(double v) { return DataStore.ToPersianDigits(v.ToString("0.##", CultureInfo.InvariantCulture)); };
                if (todayM > t35)
                    statusNote = "مصرف امروز از " + fmtM(t35) + " میلیون عبور کرده (" + DataStore.FormatTokensCompact(todayBurn) + ") · فشار بسیار بالا";
                else if (todayM > t30)
                    statusNote = "مصرف امروز بالای " + fmtM(t30) + " میلیون (" + DataStore.FormatTokensCompact(todayBurn) + ") · سنگین";
                else if (todayM > t22)
                    statusNote = "مصرف امروز: " + DataStore.FormatTokensCompact(todayBurn) + " · در محدوده پرمصرف (" + fmtM(t22) + " تا " + fmtM(t30) + " میلیون)";
                else if (todayM > t20)
                    statusNote = "مصرف امروز: " + DataStore.FormatTokensCompact(todayBurn) + " · نزدیک به زرد (" + fmtM(t22) + " میلیون)";
                else if (todayM > t18)
                    statusNote = "مصرف امروز: " + DataStore.FormatTokensCompact(todayBurn) + " · مطلوب (" + fmtM(t18) + " تا " + fmtM(t20) + " میلیون)";
                else
                    statusNote = "مصرف امروز: " + DataStore.FormatTokensCompact(todayBurn) + " · کاملاً مطلوب (زیر " + fmtM(t18) + " میلیون)";
            }

            if (sharedAccountPeers > 1 && sharedCurrent5hBurn > 0)
            {
                double my5hShare = (myCurrent5hBurn * 100.0) / sharedCurrent5hBurn;
                statusNote += " · سهم شما از ۵ ساعته اکانت مشترک: " + DataStore.FormatPercent(my5hShare);
            }

            kpiStatusLabel.Text = statusText;
            kpiStatusLabel.Foreground = new SolidColorBrush(statusColor);
            if (livePulseDot != null) livePulseDot.Fill = new SolidColorBrush(statusColor);
            kpiPressureChats.Text = statusNote;
            kpiPressureChats.Foreground = new SolidColorBrush(detectedTheme.TextMuted);

            if (todayEmailBreakdownText != null)
            {
                if (todayByEmail.Count >= 2 && todayEmailTotal > 0)
                {
                    var emailRows = new List<KeyValuePair<string, long>>(todayByEmail);
                    emailRows.Sort((a, b) => b.Value.CompareTo(a.Value));
                    var parts = new List<string>();
                    foreach (var kv in emailRows)
                    {
                        int pct = (int)Math.Round(kv.Value * 100.0 / todayEmailTotal);
                        parts.Add(DataStore.FormatNumber(pct) + "٪ از " + kv.Key);
                    }
                    todayEmailBreakdownText.Text = "سهم مصرف امروز: " + string.Join(" · ", parts.ToArray());
                    todayEmailBreakdownText.Foreground = new SolidColorBrush(detectedTheme.TextMuted);
                    todayEmailBreakdownText.Visibility = Visibility.Visible;
                }
                else
                {
                    todayEmailBreakdownText.Visibility = Visibility.Collapsed;
                }
            }

            if (dailyTrendText != null)
            {
                if (improvingTrend)
                {
                    double dropPct = Math.Round((1.0 - (avg3d / prev4dAvg)) * 100.0);
                    dailyTrendText.Text = "↓ " + DataStore.FormatNumber((int)dropPct) + "٪ بهینه‌تر";
                    dailyTrendText.Foreground = new SolidColorBrush(detectedTheme.IsDark ? Color.FromRgb(52, 211, 153) : Color.FromRgb(5, 150, 105));
                }
                else if (risingTrend)
                {
                    double upPct = Math.Round(((avg3d / prev4dAvg) - 1.0) * 100.0);
                    dailyTrendText.Text = "↑ " + DataStore.FormatNumber((int)upPct) + "٪ بیشتر";
                    dailyTrendText.Foreground = new SolidColorBrush(detectedTheme.IsDark ? Color.FromRgb(251, 191, 36) : Color.FromRgb(217, 119, 6));
                }
                else
                {
                    dailyTrendText.Text = "";
                }
            }

            if (mascot != null)
            {
                if (muted) mascot.SetSleeping(true);
                else if (mascotMode == "clay") mascot.SetStatus("stack", "clay", false);
                else if (mascotMode == "amber") mascot.SetStatus("gauge", "amber", false);
                else if (mascotMode == "done") mascot.SetStatus("done", "done", false);
                else mascot.SetStatus("rest", "neutral", false);
            }

            double userHeavyPct = userTokens > 0 ? (userHeavyTokens * 100.0 / userTokens) : 0;
            kpiHeavyRatio.Text = DataStore.FormatPercent(userHeavyPct);

            // Working-days weekly total (شنبه تا چهارشنبه)
            kpiTotalTokens.Text = workWeekTotal > 0 ? DataStore.FormatTokensCompact(workWeekTotal) : (userTokens > 0 ? DataStore.FormatTokensCompact(userTokens) : "۰");

            if (dailyTodayValue != null)
                dailyTodayValue.Text = todayBurn > 0 ? DataStore.FormatTokensCompact(todayBurn) : "۰";

            if (dailyBudgetWrap != null && dailyBudgetLabel != null && dailyBudgetBar != null)
            {
                if (cfg.dailyBudgetTokens > 0)
                {
                    double pct = Math.Min(100.0, (todayBurn * 100.0) / cfg.dailyBudgetTokens);
                    dailyBudgetLabel.Text = "سقف روزانه · " + DataStore.FormatPercent(pct);
                    dailyBudgetBar.Value = Math.Max(2, pct);
                    dailyBudgetBar.Foreground = new SolidColorBrush(pct >= 100 ? Color.FromRgb(220, 38, 38) : pct >= 85 ? Color.FromRgb(217, 119, 6) : detectedTheme.Accent);
                    dailyBudgetWrap.Visibility = Visibility.Visible;
                }
                else
                {
                    dailyBudgetWrap.Visibility = Visibility.Collapsed;
                }
            }

            // Build filtered chart series: skip days below 4M tokens, collect up to selectedChartDays active days
            const long minChartBurn = 4000000L;
            var chartDayList = new List<DateTime>();
            var chartBurnList = new List<long>();
            var chartWorkList = new List<bool>();
            for (int offset = 0; offset < 90 && chartDayList.Count < selectedChartDays; offset++)
            {
                DateTime cd = todayDate.AddDays(-offset);
                string cdk = cd.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                bool hasCj = selectedAiFilter == "all" && dailyJson.ContainsKey(cdk);
                long cVal = hasCj ? dailyJson[cdk] : (chatDaySums.ContainsKey(cdk) ? chatDaySums[cdk] : 0);
                if (cVal < minChartBurn) continue;
                DayOfWeek cdow = cd.DayOfWeek;
                bool cWork = (cdow == DayOfWeek.Saturday || cdow == DayOfWeek.Sunday || cdow == DayOfWeek.Monday || cdow == DayOfWeek.Tuesday || cdow == DayOfWeek.Wednesday);
                chartDayList.Add(cd);
                chartBurnList.Add(cVal);
                chartWorkList.Add(cWork);
            }
            chartDayList.Reverse();
            chartBurnList.Reverse();
            chartWorkList.Reverse();

            if (chartMorePill != null && chartMoreText != null)
            {
                chartMoreText.Text = selectedChartDays == 1 ? "امروز ▾" : (selectedChartDays == 7 ? "هفته ▾" : (DataStore.FormatNumber(selectedChartDays) + " روز ▾"));
                chartMoreText.Foreground = new SolidColorBrush(detectedTheme.Accent);
                chartMorePill.Background = Brushes.Transparent;
            }

            RenderLiveChatsToday(activeUserChats, cfg, detectedTheme);
            if (selectedChartDays == 1)
            {
                RenderTodayHourlyChart(activeUserChats, cfg.machineId, cfg.strictMode, detectedTheme);
            }
            else
            {
                RenderWeeklyChart(chartDayList.ToArray(), chartBurnList.ToArray(), chartWorkList.ToArray(), baselineDaily, cfg.machineId, cfg.strictMode, detectedTheme);
            }

            RenderOverviewInsights(activeUserChats, cfg);
            RenderConversations(activeUserChats, cfg);
            }

            // 2. Admin view data (only render when admin tab is active so Overview stays instant)
            if (isAdmin && activeView == "admin")
            {
                var team = teamCached;
                List<TeamUserSummary> users = new List<TeamUserSummary>();
                List<ConversationInfo> adminChats = new List<ConversationInfo>();
                long teamTokens = 0;
                long teamHeavyTokens = 0;
                int teamAlerts = 0;

                if (team != null && team.Users.Count > 0)
                {
                    users = team.Users;
                    teamTokens = team.GrandTotalTokens;
                    teamHeavyTokens = team.GrandHeavyTokens;
                    teamAlerts = team.GrandAlerts;
                    adminChats = team.Conversations.Count > 0 ? team.Conversations : localChatsAll;
                }
                else
                {
                    var localHistory = DataStore.LoadLocalHistory(cfg);
                    long sumTok = 0, sumHeavy = 0, sumFileKB = 0;
                    int sumSteps = 0, sumCmd = 0, sumMcp = 0, sumSub = 0;
                    string lastModel = "";
                    DateTimeOffset lastSeen = DateTimeOffset.MinValue;
                    foreach (var c in localChatsAll)
                    {
                        sumTok += c.LastTokens;
                        if (c.IsHeavy) sumHeavy += c.LastTokens;
                        sumSteps += c.Steps;
                        sumCmd += c.CmdCount;
                        sumMcp += c.McpCount;
                        sumSub += c.SubagentCount;
                        sumFileKB += c.FileReadKB;
                        if (c.UpdatedAt > lastSeen) { lastSeen = c.UpdatedAt; lastModel = c.LastModel; }
                    }
                    users.Add(new TeamUserSummary
                    {
                        UserKey = cfg.userName + "@" + cfg.machineId,
                        UserName = string.IsNullOrWhiteSpace(cfg.userName) ? "سیستم محلی" : cfg.userName,
                        MachineId = cfg.machineId,
                        TotalTokens = sumTok,
                        HeavyTokens = sumHeavy,
                        TotalSteps = sumSteps,
                        ConversationCount = localChatsAll.Count,
                        AlertCount = localHistory.Count,
                        CmdCount = sumCmd,
                        McpCount = sumMcp,
                        SubagentCount = sumSub,
                        FileReadKB = sumFileKB,
                        SharePercent = 100.0,
                        LastModel = lastModel,
                        LastSeen = lastSeen == DateTimeOffset.MinValue ? DateTimeOffset.Now : lastSeen
                    });
                    teamTokens = sumTok;
                    teamHeavyTokens = sumHeavy;
                    teamAlerts = localHistory.Count;
                    adminChats = localChatsAll;
                }

                bool hasAdminFilter = !string.IsNullOrWhiteSpace(cfg.adminAccountsFilter);
                if (hasAdminFilter)
                {
                    var filteredChats = new List<ConversationInfo>();
                    long fTok = 0, fHeavy = 0;
                    var fUserKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var fUserTok = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                    var fUserHeavy = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                    foreach (var c in adminChats)
                    {
                        if (DataStore.IsWorkAccount(c.AccountEmail, cfg.adminAccountsFilter))
                        {
                            filteredChats.Add(c);
                            long eff = c.EffectiveTokens;
                            fTok += eff;
                            if (c.IsHeavy) fHeavy += eff;
                            string ck = (c.UserName ?? "") + "@" + (c.MachineId ?? "");
                            fUserKeys.Add(ck);
                            long prevU;
                            fUserTok[ck] = (fUserTok.TryGetValue(ck, out prevU) ? prevU : 0L) + eff;
                            if (c.IsHeavy)
                            {
                                long prevH;
                                fUserHeavy[ck] = (fUserHeavy.TryGetValue(ck, out prevH) ? prevH : 0L) + eff;
                            }
                        }
                    }
                    adminChats = filteredChats;
                    teamTokens = fTok;
                    teamHeavyTokens = fHeavy;
                    var filteredUsers = new List<TeamUserSummary>();
                    foreach (var u in users)
                    {
                        string uk = !string.IsNullOrWhiteSpace(u.UserKey) ? u.UserKey : ((u.UserName ?? "") + "@" + (u.MachineId ?? ""));
                        if (fUserKeys.Contains(uk))
                        {
                            long ut;
                            fUserTok.TryGetValue(uk, out ut);
                            long uh;
                            fUserHeavy.TryGetValue(uk, out uh);
                            u.TotalTokens = ut;
                            u.HeavyTokens = uh;
                            u.SharePercent = fTok > 0 ? Math.Round((ut * 100.0 / fTok), 1) : 0.0;
                            filteredUsers.Add(u);
                        }
                    }
                    filteredUsers.Sort(delegate(TeamUserSummary a, TeamUserSummary b) { return b.TotalTokens.CompareTo(a.TotalTokens); });
                    users = filteredUsers;
                    var filterCount = DataStore.ParseAccountList(cfg.adminAccountsFilter).Count;
                    adminFilterHint.Text = "فیلتر ادمین: " + DataStore.FormatNumber(filterCount) + " اکانت · روی هر کاربر کلیک کنید";
                }
                else
                {
                    adminFilterHint.Text = "همه اکانت‌ها · روی هر کاربر کلیک کنید";
                }

                adminKpiUsers.Text = DataStore.FormatNumber(users.Count);
                adminKpiChats.Text = DataStore.FormatNumber(adminChats.Count);
                double teamHeavyPct = teamTokens > 0 ? (teamHeavyTokens * 100.0 / teamTokens) : 0;
                adminKpiHeavy.Text = DataStore.FormatPercent(teamHeavyPct);
                adminKpiAlerts.Text = DataStore.FormatNumber(teamAlerts);

                RenderAccountChips(adminFilterChipsPanel, DataStore.ParseAccountList(cfg.adminAccountsFilter), RemoveAdminFilterEmail, detectedTheme, true);
                RenderAdminUsersComparison(users, teamTokens, detectedTheme);
                RenderAdminAccountQuotas(adminChats, cfg, detectedTheme);
                RenderExpandableAdminUsers(users, adminChats, localChatsAll, cfg, detectedTheme);
            }

            if (!settingsLoaded)
            {
                LoadSettingsToForm(cfg);
                settingsLoaded = true;
            }
            HighlightActivePreset(cfg);
        }

        static string FormatRelativeMinutes(DateTimeOffset dt)
        {
            double mins = (DateTimeOffset.Now - dt).TotalMinutes;
            if (mins < 1.5) return "هم‌اکنون";
            if (mins < 60) return DataStore.FormatNumber((int)Math.Round(mins)) + " دقیقه پیش";
            int hrs = (int)Math.Floor(mins / 60.0);
            int rem = (int)Math.Round(mins % 60.0);
            if (rem < 5) return DataStore.FormatNumber(hrs) + " ساعت پیش";
            return DataStore.FormatNumber(hrs) + " ساعت و " + DataStore.FormatNumber(rem) + " دقیقه پیش";
        }

        static string PersianWeekdayShort(DayOfWeek dow)
        {
            switch (dow)
            {
                case DayOfWeek.Saturday: return "شنبه";
                case DayOfWeek.Sunday: return "یکشنبه";
                case DayOfWeek.Monday: return "دوشنبه";
                case DayOfWeek.Tuesday: return "سه‌شنبه";
                case DayOfWeek.Wednesday: return "چهارشنبه";
                case DayOfWeek.Thursday: return "پنجشنبه";
                default: return "جمعه";
            }
        }

        void RenderLiveChatsToday(List<ConversationInfo> activeChats, GuardConfig cfg, ThemePalette pal)
        {
            if (liveChatsList == null) return;
            liveChatsList.Children.Clear();

            DateTime todayDate = DateTime.Now.Date;
            DateTimeOffset cutoff60m = DateTimeOffset.Now.AddMinutes(-60);
            var live = new List<ConversationInfo>();
            foreach (var c in activeChats)
            {
                if (c.UpdatedAt.ToLocalTime().Date == todayDate && c.UpdatedAt >= cutoff60m)
                    live.Add(c);
            }

            if (live.Count == 0)
            {
                var calmPill = new Border
                {
                    Background = new SolidColorBrush(pal.Surface),
                    BorderBrush = new SolidColorBrush(pal.Border),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(18),
                    Padding = new Thickness(14, 7, 14, 7),
                    Margin = new Thickness(0, 0, 0, 8)
                };
                var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                row.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(Color.FromRgb(16, 185, 129)), Margin = new Thickness(0, 1, 8, 0) });
                row.Children.Add(new TextBlock { Text = "شرایط نرمال · بدون گفتگوی فعال در ۶۰ دقیقه اخیر", FontSize = 11.5, FontWeight = FontWeights.Medium, Foreground = new SolidColorBrush(pal.TextSecondary) });
                calmPill.Child = row;
                liveChatsList.Children.Add(calmPill);
                return;
            }

            double strictScale = DataStore.GetEffectiveThresholdScale(cfg.machineId, cfg.strictMode);
            long effWarnTok = (long)Math.Round(cfg.warnTokens * strictScale);
            long effStopTok = (long)Math.Round(cfg.stopTokens * strictScale);
            long effWarnBytes = (long)Math.Round(cfg.warnSizeKB * 1024L * strictScale);
            long effStopBytes = (long)Math.Round(cfg.stopSizeKB * 1024L * strictScale);
            int effWarnSteps = Math.Max(1, (int)Math.Round(cfg.warnSteps * strictScale));

            int showMax = Math.Min(3, live.Count);
            double availWidth = liveChatsList.ActualWidth > 120 ? liveChatsList.ActualWidth : 700.0;
            double estWidth = 0;
            for (int i = 0; i < showMax; i++)
            {
                string sid = live[i].ConversationId.Length > 8 ? live[i].ConversationId.Substring(0, 8) : live[i].ConversationId;
                string t = !string.IsNullOrWhiteSpace(live[i].ChatTitle) ? live[i].ChatTitle : "مکالمه " + sid;
                estWidth += (t.Length * 6.8) + 48.0;
            }
            if (live.Count > showMax) estWidth += 48.0;
            double titleFont = estWidth > availWidth * 1.08 ? 10.0 : (estWidth > availWidth ? 10.5 : 11.5);

            for (int i = 0; i < showMax; i++)
            {
                var c = live[i];
                bool isCrit = c.LastTokens >= effStopTok || c.LastSeenSize >= effStopBytes;
                bool isHigh = !isCrit && (c.LastTokens >= effWarnTok || c.LastSeenSize >= effWarnBytes || c.Steps >= effWarnSteps);

                Color dotCol = isCrit ? Color.FromRgb(239, 68, 68) : isHigh ? Color.FromRgb(245, 158, 11) : Color.FromRgb(16, 185, 129);

                string shortId = c.ConversationId.Length > 8 ? c.ConversationId.Substring(0, 8) : c.ConversationId;
                string title = !string.IsNullOrWhiteSpace(c.ChatTitle) ? c.ChatTitle : "مکالمه " + shortId;

                var chip = new Border
                {
                    Background = new SolidColorBrush(pal.Surface),
                    BorderBrush = new SolidColorBrush(isCrit ? Color.FromArgb(100, 239, 68, 68) : isHigh ? Color.FromArgb(100, 245, 158, 11) : pal.Border),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(18),
                    Padding = new Thickness(12, 5, 12, 5),
                    Margin = new Thickness(0, 0, 8, 8),
                    Cursor = (isCrit || isHigh) ? Cursors.Hand : Cursors.Arrow,
                    ToolTip = isCrit ? "کلیک برای کپی پرامپت خلاصه‌سازی" : isHigh ? "کلیک برای کپی دستور /compact" : (!string.IsNullOrWhiteSpace(c.LastModel) ? c.LastModel : "شرایط نرمال")
                };

                var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(new Ellipse { Width = 7.5, Height = 7.5, Fill = new SolidColorBrush(dotCol), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 8, 0) });

                sp.Children.Add(new TextBlock
                {
                    Text = title,
                    FontSize = titleFont,
                    FontWeight = FontWeights.Medium,
                    Foreground = new SolidColorBrush(pal.TextPrimary),
                    VerticalAlignment = VerticalAlignment.Center
                });
                chip.Child = sp;

                if (isCrit || isHigh)
                {
                    string copyText = isCrit ? DataStore.HandoffPrompt : "/compact";
                    string doneMsg = isCrit ? "پرامپت خلاصه‌سازی کپی شد ✓" : "دستور /compact کپی شد ✓";
                    chip.MouseLeftButtonUp += delegate
                    {
                        try { Clipboard.SetText(copyText); } catch { }
                        ShowFooterStatus(doneMsg);
                    };
                    chip.MouseEnter += delegate { chip.Background = new SolidColorBrush(pal.AccentSoftBg); };
                    chip.MouseLeave += delegate { chip.Background = new SolidColorBrush(pal.Surface); };
                }

                liveChatsList.Children.Add(chip);
            }

            if (live.Count > showMax)
            {
                var moreChip = new Border
                {
                    Background = new SolidColorBrush(pal.SurfaceAlt),
                    BorderBrush = new SolidColorBrush(pal.Border),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(16),
                    Padding = new Thickness(9, 5, 9, 5),
                    Margin = new Thickness(0, 0, 0, 8),
                    Cursor = Cursors.Hand,
                    ToolTip = "مشاهده همه گفتگوهای فعال"
                };
                moreChip.Child = new TextBlock
                {
                    Text = "+" + DataStore.FormatNumber(live.Count - showMax),
                    FontSize = 11,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(pal.TextMuted)
                };
                moreChip.MouseLeftButtonUp += delegate { SwitchView("details"); };
                liveChatsList.Children.Add(moreChip);
            }
        }

        static Color LerpColor(Color a, Color b, double t)
        {
            if (t <= 0) return a;
            if (t >= 1) return b;
            return Color.FromRgb(
                (byte)Math.Round(a.R + (b.R - a.R) * t),
                (byte)Math.Round(a.G + (b.G - a.G) * t),
                (byte)Math.Round(a.B + (b.B - a.B) * t));
        }

        static void EvaluateDailyBurn(long tokens, string machineId, bool strictMode, out string label, out Color color, out string mascotMode)
        {
            double s = DataStore.GetEffectiveThresholdScale(machineId, strictMode);
            double m = tokens / 1000000.0;
            double t18 = 18.0 * s;
            double t20 = 20.0 * s;
            double t22 = 22.0 * s;
            double t28 = 28.0 * s;
            double t30 = 30.0 * s;
            double t35 = 35.0 * s;
            var green = Color.FromRgb(16, 185, 129);    // #10B981
            var yellow = Color.FromRgb(250, 204, 21);   // #FACC15 (pure yellow)
            var orange = Color.FromRgb(234, 88, 12);    // #EA580C (deep vivid orange)
            var red = Color.FromRgb(239, 68, 68);       // #EF4444
            var crimson = Color.FromRgb(136, 19, 55);   // #881337 (زرشکی)

            if (m <= t18)
            {
                color = green;
                label = "مطلوب";
                mascotMode = "done";
            }
            else if (m <= t20)
            {
                color = LerpColor(green, yellow, (m - t18) / (4.0 * s));
                label = "مطلوب";
                mascotMode = "done";
            }
            else if (m <= t22)
            {
                color = LerpColor(green, yellow, (m - t18) / (4.0 * s));
                label = "رو به افزایش";
                mascotMode = "amber";
            }
            else if (m <= t28)
            {
                color = LerpColor(yellow, orange, (m - t22) / (6.0 * s));
                label = "پرمصرف";
                mascotMode = "amber";
            }
            else if (m <= t30)
            {
                color = LerpColor(orange, red, (m - t28) / (2.0 * s));
                label = "نزدیک به سنگین";
                mascotMode = "amber";
            }
            else if (m <= t35)
            {
                color = red;
                label = "سنگین";
                mascotMode = "clay";
            }
            else
            {
                color = LerpColor(red, crimson, Math.Min(1.0, (m - t35) / (15.0 * s)));
                label = "بسیار سنگین";
                mascotMode = "clay";
            }
        }

        void BuildChartMoreMenu(ThemePalette pal)
        {
            if (chartMoreOptionsPanel == null) return;
            if (chartMorePopupCard != null)
            {
                chartMorePopupCard.Background = new SolidColorBrush(pal.Surface);
                chartMorePopupCard.BorderBrush = new SolidColorBrush(pal.Border);
            }
            chartMoreOptionsPanel.Children.Clear();
            int[] options = new[] { 1, 7, 10, 14, 21 };
            string[] labels = new[] { "امروز (ساعتی)", "هفته (۷ روز)", "۱۰ روز اخیر", "۱۴ روز اخیر", "۲۱ روز اخیر" };
            for (int k = 0; k < options.Length; k++)
            {
                int daysVal = options[k];
                bool isActive = (selectedChartDays == daysVal);
                var row = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(0, 1, 0, 1),
                    Background = isActive ? new SolidColorBrush(pal.AccentSoftBg) : Brushes.Transparent,
                    Cursor = Cursors.Hand
                };
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var lbl = new TextBlock
                {
                    Text = labels[k],
                    FontSize = 11.5,
                    FontWeight = isActive ? FontWeights.Bold : FontWeights.Normal,
                    Foreground = new SolidColorBrush(isActive ? pal.Accent : pal.TextPrimary),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(lbl, 0);
                g.Children.Add(lbl);
                if (isActive)
                {
                    var chk = new TextBlock
                    {
                        Text = "✓",
                        FontSize = 11,
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(pal.Accent),
                        Margin = new Thickness(8, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(chk, 1);
                    g.Children.Add(chk);
                }
                row.Child = g;
                row.MouseEnter += delegate { if (!isActive) row.Background = new SolidColorBrush(pal.SurfaceAlt); };
                row.MouseLeave += delegate { if (!isActive) row.Background = Brushes.Transparent; };
                row.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs ev)
                {
                    ev.Handled = true;
                    selectedChartDays = daysVal;
                    if (chartMorePopup != null) chartMorePopup.IsOpen = false;
                    RefreshData();
                };
                chartMoreOptionsPanel.Children.Add(row);
            }
        }

        void BuildModelRangeMenu(ThemePalette pal)
        {
            if (modelRangeOptionsPanel == null) return;
            if (modelRangePopupCard != null)
            {
                modelRangePopupCard.Background = new SolidColorBrush(pal.Surface);
                modelRangePopupCard.BorderBrush = new SolidColorBrush(pal.Border);
            }
            modelRangeOptionsPanel.Children.Clear();
            string[] values = new[] { "today", "week", "month" };
            string[] labels = new[] { "امروز", "هفته جاری", "ماه جاری" };
            for (int k = 0; k < values.Length; k++)
            {
                string val = values[k];
                bool isActive = (selectedModelRange == val);
                var row = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(0, 1, 0, 1),
                    Background = isActive ? new SolidColorBrush(pal.AccentSoftBg) : Brushes.Transparent,
                    Cursor = Cursors.Hand
                };
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var lbl = new TextBlock
                {
                    Text = labels[k],
                    FontSize = 11.5,
                    FontWeight = isActive ? FontWeights.Bold : FontWeights.Normal,
                    Foreground = new SolidColorBrush(isActive ? pal.Accent : pal.TextPrimary),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(lbl, 0);
                g.Children.Add(lbl);
                if (isActive)
                {
                    var chk = new TextBlock
                    {
                        Text = "✓",
                        FontSize = 11,
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(pal.Accent),
                        Margin = new Thickness(8, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(chk, 1);
                    g.Children.Add(chk);
                }
                row.Child = g;
                row.MouseEnter += delegate { if (!isActive) row.Background = new SolidColorBrush(pal.SurfaceAlt); };
                row.MouseLeave += delegate { if (!isActive) row.Background = Brushes.Transparent; };
                row.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs ev)
                {
                    ev.Handled = true;
                    selectedModelRange = val;
                    if (modelRangePopup != null) modelRangePopup.IsOpen = false;
                    RefreshData();
                };
                modelRangeOptionsPanel.Children.Add(row);
            }
        }

        void RenderTodayHourlyChart(List<ConversationInfo> activeUserChats, string machineId, bool strictMode, ThemePalette pal)
        {
            if (weeklyChartGrid == null) return;
            weeklyChartGrid.Children.Clear();
            weeklyChartGrid.ColumnDefinitions.Clear();

            var today = DateTime.Now.Date;
            int nowHour = DateTime.Now.Hour;
            var hourlyMap = selectedAiFilter == "all" ? DataStore.LoadTodayHourlyBurnMap() : new Dictionary<int, long>();

            // Fallback when hourly buckets aren't recorded yet: group today's conversations by their local update hour
            if (hourlyMap.Count == 0 && activeUserChats != null)
            {
                foreach (var c in activeUserChats)
                {
                    var local = c.UpdatedAt.ToLocalTime();
                    if (local.Date != today) continue;
                    long eff = c.EffectiveTokens;
                    if (eff <= 0) continue;
                    int h = local.Hour;
                    long prev;
                    hourlyMap[h] = (hourlyMap.TryGetValue(h, out prev) ? prev : 0L) + eff;
                }
            }

            if (hourlyMap.Count == 0)
            {
                if (chartHoverReadout != null)
                {
                    chartHoverReadout.Text = "امروز";
                    chartHoverReadout.Foreground = new SolidColorBrush(pal.TextMuted);
                }
                weeklyChartGrid.Children.Add(new TextBlock
                {
                    Text = "امروز هنوز مصرف ساعتی ثبت نشده است.",
                    FontSize = 11.5,
                    Foreground = new SolidColorBrush(pal.TextMuted),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                });
                return;
            }

            int startHour = 23;
            foreach (var h in hourlyMap.Keys)
                if (h < startHour) startHour = h;
            if (startHour > nowHour) startHour = nowHour;

            int count = (nowHour - startHour) + 1;
            if (count < 1) count = 1;

            long maxBurn = 0;
            int peakHour = startHour;
            for (int h = startHour; h <= nowHour; h++)
            {
                long v = hourlyMap.ContainsKey(h) ? hourlyMap[h] : 0L;
                if (v > maxBurn) { maxBurn = v; peakHour = h; }
            }

            string defaultReadout = maxBurn > 0
                ? "اوج امروز: ساعت " + DataStore.ToPersianDigits(peakHour.ToString("00", CultureInfo.InvariantCulture)) + ":۰۰ · " + DataStore.FormatTokensCompact(maxBurn)
                : "روی هر ساعت بروید";
            if (chartHoverReadout != null)
            {
                chartHoverReadout.Text = defaultReadout;
                chartHoverReadout.Foreground = new SolidColorBrush(pal.TextMuted);
            }

            for (int i = 0; i < count; i++)
                weeklyChartGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            double barWidth = count <= 7 ? 30.0 : (count <= 10 ? 22.0 : (count <= 14 ? 16.0 : 11.0));
            double colMargin = count <= 7 ? 4.0 : (count <= 10 ? 2.5 : (count <= 14 ? 1.5 : 1.0));
            double labelFontSize = count <= 10 ? 10.0 : 8.5;

            for (int i = 0; i < count; i++)
            {
                int hour = startHour + i;
                long burn = hourlyMap.ContainsKey(hour) ? hourlyMap[hour] : 0L;
                bool isCurrentHour = (hour == nowHour);

                Color barColor = burn <= 0 ? pal.TrackBg : pal.Accent;
                if (burn > 0)
                {
                    if (burn >= maxBurn * 0.85 && count >= 3) barColor = Color.FromRgb(217, 119, 6);
                }

                var colGrid = new Grid
                {
                    Background = Brushes.Transparent,
                    Cursor = Cursors.Hand,
                    Margin = new Thickness(colMargin, 0, colMargin, 0)
                };
                colGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                colGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                double maxBarH = 66.0;
                double barH = burn <= 0 ? 5.0 : Math.Max(10.0, (double)burn / Math.Max(1L, maxBurn) * maxBarH);

                var barHost = new Grid { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 7) };
                var bar = new Border
                {
                    Width = barWidth,
                    Height = barH,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    CornerRadius = new CornerRadius(count <= 10 ? 7 : 5, count <= 10 ? 7 : 5, 3, 3),
                    Background = new SolidColorBrush(barColor),
                    Opacity = isCurrentHour ? 1.0 : (burn > 0 ? 0.82 : 0.45),
                    VerticalAlignment = VerticalAlignment.Bottom
                };
                barHost.Children.Add(bar);
                Grid.SetRow(barHost, 0);
                colGrid.Children.Add(barHost);

                string hrLabel = DataStore.ToPersianDigits(hour.ToString("00", CultureInfo.InvariantCulture));
                var lbl = new TextBlock
                {
                    Text = isCurrentHour ? "اکنون" : hrLabel,
                    FontSize = labelFontSize,
                    FontWeight = isCurrentHour ? FontWeights.Bold : FontWeights.Normal,
                    Foreground = new SolidColorBrush(isCurrentHour ? pal.TextPrimary : pal.TextMuted),
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                Grid.SetRow(lbl, 1);
                colGrid.Children.Add(lbl);

                string hoverText = "ساعت " + hrLabel + ":۰۰ · " + (burn > 0 ? DataStore.FormatTokensCompact(burn) : "بدون مصرف");
                colGrid.ToolTip = hoverText;

                Color hoverCol = barColor;
                colGrid.MouseEnter += delegate
                {
                    bar.Opacity = 1.0;
                    if (chartHoverReadout != null)
                    {
                        chartHoverReadout.Text = hoverText;
                        chartHoverReadout.Foreground = new SolidColorBrush(burn > 0 ? hoverCol : pal.TextMuted);
                    }
                };
                colGrid.MouseLeave += delegate
                {
                    bar.Opacity = isCurrentHour ? 1.0 : (burn > 0 ? 0.82 : 0.45);
                    if (chartHoverReadout != null)
                    {
                        chartHoverReadout.Text = defaultReadout;
                        chartHoverReadout.Foreground = new SolidColorBrush(pal.TextMuted);
                    }
                };

                Grid.SetColumn(colGrid, (count - 1) - i);
                weeklyChartGrid.Children.Add(colGrid);
            }
        }

        void RenderWeeklyChart(DateTime[] days, long[] burns, bool[] isWork, double baselineDaily, string machineId, bool strictMode, ThemePalette pal)
        {
            if (weeklyChartGrid == null) return;
            weeklyChartGrid.Children.Clear();
            weeklyChartGrid.ColumnDefinitions.Clear();

            int count = days != null ? days.Length : 0;
            if (count == 0)
            {
                if (chartHoverReadout != null)
                {
                    chartHoverReadout.Text = "بالای ۴M";
                    chartHoverReadout.Foreground = new SolidColorBrush(pal.TextMuted);
                }
                weeklyChartGrid.Children.Add(new TextBlock
                {
                    Text = "هنوز روزی با مصرف بالای ۴ میلیون توکن ثبت نشده است.",
                    FontSize = 11.5,
                    Foreground = new SolidColorBrush(pal.TextMuted),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                });
                return;
            }

            long maxBurn = 0;
            int peakIdx = -1;
            for (int i = 0; i < count; i++)
            {
                if (burns[i] > maxBurn) { maxBurn = burns[i]; peakIdx = i; }
            }

            string peakDateLabel = peakIdx >= 0
                ? (count > 7 ? DataStore.FormatJalaliDay(new DateTimeOffset(days[peakIdx], DateTimeOffset.Now.Offset)) : PersianWeekdayShort(days[peakIdx].DayOfWeek))
                : "";
            string defaultReadout = peakIdx >= 0 && maxBurn > 0
                ? "بیشترین: " + peakDateLabel + " · " + DataStore.FormatTokensCompact(maxBurn)
                : "روی هر روز بروید";
            if (chartHoverReadout != null)
            {
                chartHoverReadout.Text = defaultReadout;
                chartHoverReadout.Foreground = new SolidColorBrush(pal.TextMuted);
            }

            for (int i = 0; i < count; i++)
                weeklyChartGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            DateTime todayDate = DateTime.Now.Date;
            double barWidth = count <= 7 ? 30.0 : (count <= 10 ? 22.0 : (count <= 14 ? 16.0 : 11.0));
            double colMargin = count <= 7 ? 4.0 : (count <= 10 ? 2.5 : (count <= 14 ? 1.5 : 1.0));
            double labelFontSize = count <= 7 ? 10.5 : (count <= 10 ? 9.5 : (count <= 14 ? 8.5 : 7.5));
            bool showShortJalali = count > 7;

            for (int i = 0; i < count; i++)
            {
                DateTime day = days[i];
                long burn = burns[i];
                bool isToday = (day.Date == todayDate);
                bool workDay = isWork[i];

                // Classify day status using continuous gradient thresholds (18M / 20M / 22M / 28M / 30M / 35M+)
                string dayStatus;
                Color barColor;
                string dummyMascot;
                EvaluateDailyBurn(burn, machineId, strictMode, out dayStatus, out barColor, out dummyMascot);

                var colGrid = new Grid
                {
                    Background = Brushes.Transparent,
                    Cursor = Cursors.Hand,
                    Margin = new Thickness(colMargin, 0, colMargin, 0)
                };
                colGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                colGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                double maxBarH = 66.0;
                double barH = Math.Max(10.0, (double)burn / Math.Max(1L, maxBurn) * maxBarH);

                var barHost = new Grid { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 7) };
                var bar = new Border
                {
                    Width = barWidth,
                    Height = barH,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    CornerRadius = new CornerRadius(count <= 10 ? 7 : 5, count <= 10 ? 7 : 5, 3, 3),
                    Background = new SolidColorBrush(barColor),
                    Opacity = isToday ? 1.0 : 0.82,
                    VerticalAlignment = VerticalAlignment.Bottom
                };
                barHost.Children.Add(bar);
                Grid.SetRow(barHost, 0);
                colGrid.Children.Add(barHost);

                string jalaliShort = FormatJalaliDayShort(day);
                string axisLabel = isToday ? "امروز" : (showShortJalali ? jalaliShort : PersianWeekdayShort(day.DayOfWeek));
                var lbl = new TextBlock
                {
                    Text = axisLabel,
                    FontSize = labelFontSize,
                    FontWeight = isToday ? FontWeights.Bold : FontWeights.Normal,
                    Foreground = new SolidColorBrush(isToday ? pal.TextPrimary : (workDay ? pal.TextMuted : Color.FromArgb(140, pal.TextMuted.R, pal.TextMuted.G, pal.TextMuted.B))),
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                Grid.SetRow(lbl, 1);
                colGrid.Children.Add(lbl);

                string jalali = DataStore.FormatJalaliDay(new DateTimeOffset(day, DateTimeOffset.Now.Offset));
                string hoverText = jalali + " · " + dayStatus + " · " + DataStore.FormatTokensCompact(burn);
                colGrid.ToolTip = hoverText;

                Color hoverCol = barColor;
                colGrid.MouseEnter += delegate
                {
                    bar.Opacity = 1.0;
                    if (chartHoverReadout != null)
                    {
                        chartHoverReadout.Text = hoverText;
                        chartHoverReadout.Foreground = new SolidColorBrush(hoverCol);
                    }
                };
                colGrid.MouseLeave += delegate
                {
                    bar.Opacity = isToday ? 1.0 : 0.82;
                    if (chartHoverReadout != null)
                    {
                        chartHoverReadout.Text = defaultReadout;
                        chartHoverReadout.Foreground = new SolidColorBrush(pal.TextMuted);
                    }
                };

                Grid.SetColumn(colGrid, (count - 1) - i);
                weeklyChartGrid.Children.Add(colGrid);
            }
        }

        static List<ConversationInfo> FilterChatsByModelRange(List<ConversationInfo> source, string range)
        {
            var result = new List<ConversationInfo>();
            if (source == null) return result;
            DateTime nowLocal = DateTime.Now;
            DateTime todayLocal = nowLocal.Date;
            int daysSinceSat = ((int)nowLocal.DayOfWeek - (int)DayOfWeek.Saturday + 7) % 7;
            DateTime weekStart = todayLocal.AddDays(-daysSinceSat);
            DateTime monthCutoff = todayLocal.AddDays(-29);

            foreach (var c in source)
            {
                if (c.MutedChat) continue;
                DateTime ld = c.UpdatedAt.ToLocalTime().Date;
                if (range == "today")
                {
                    if (ld == todayLocal) result.Add(c);
                }
                else if (range == "month")
                {
                    if (ld >= monthCutoff) result.Add(c);
                }
                else
                {
                    if (ld >= weekStart) result.Add(c);
                }
            }
            return result;
        }

        static void PopulateModelBreakdownPanel(StackPanel target, List<ConversationInfo> chats, double fontSize, double rowGap)
        {
            if (target == null) return;
            target.Children.Clear();
            var weights = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var heavyMap = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            long totalWeight = 0;
            if (chats != null)
            {
                foreach (var c in chats)
                {
                    string m = string.IsNullOrWhiteSpace(c.LastModel) ? "نامشخص" : c.LastModel.Trim();
                    long w = c.EffectiveTokens > 0 ? c.EffectiveTokens : 1;
                    if (!weights.ContainsKey(m)) weights[m] = 0;
                    weights[m] += w;
                    if (c.IsHeavy) heavyMap[m] = true;
                    totalWeight += w;
                }
            }
            if (weights.Count == 0)
            {
                target.Children.Add(new TextBlock
                {
                    Text = "داده‌ای ثبت نشده",
                    FontSize = fontSize,
                    Foreground = new SolidColorBrush(Color.FromRgb(138, 135, 160))
                });
                return;
            }
            var sorted = new List<KeyValuePair<string, long>>(weights);
            sorted.Sort((a, b) => b.Value.CompareTo(a.Value));
            int take = Math.Min(4, sorted.Count);
            for (int i = 0; i < take; i++)
            {
                var kv = sorted[i];
                double pct = totalWeight > 0 ? (kv.Value * 100.0 / totalWeight) : 0;
                bool isH = heavyMap.ContainsKey(kv.Key) && heavyMap[kv.Key];

                var row = new StackPanel { Margin = new Thickness(0, i == 0 ? 0 : rowGap, 0, 0) };
                var lbl = new Grid();
                lbl.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                lbl.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var nameTb = new TextBlock
                {
                    Text = kv.Key + (isH ? " (سنگین)" : ""),
                    FontSize = fontSize,
                    Foreground = new SolidColorBrush(isH ? Color.FromRgb(146, 64, 14) : Color.FromRgb(74, 71, 92)),
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                Grid.SetColumn(nameTb, 0);
                lbl.Children.Add(nameTb);

                var pctTb = new TextBlock
                {
                    Text = DataStore.FormatPercent(pct),
                    FontSize = fontSize,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromRgb(28, 13, 49))
                };
                Grid.SetColumn(pctTb, 1);
                lbl.Children.Add(pctTb);
                row.Children.Add(lbl);

                row.Children.Add(new ProgressBar
                {
                    Height = 3,
                    Minimum = 0,
                    Maximum = 100,
                    Value = Math.Max(3, pct),
                    Background = new SolidColorBrush(Color.FromRgb(241, 242, 248)),
                    Foreground = new SolidColorBrush(isH ? Color.FromRgb(217, 119, 6) : Color.FromRgb(96, 65, 147)),
                    BorderThickness = new Thickness(0),
                    Margin = new Thickness(0, 3.5, 0, 0)
                });
                target.Children.Add(row);
            }
        }

        void RenderOverviewInsights(List<ConversationInfo> activeChats, GuardConfig cfg)
        {
            // 1. Distinct Per-Chat Callout Cards (ONLY for recent 24h active chats burning excessive quota)
            stopNowList.Children.Clear();
            DateTimeOffset recentCutoff = DateTimeOffset.Now.AddHours(-24);
            var definiteStops = new List<ConversationInfo>();
            foreach (var c in activeChats)
            {
                if (c.MutedChat || c.UpdatedAt < recentCutoff) continue;
                bool isCrit = c.LastTokens >= cfg.stopTokens || c.LastSeenSize >= cfg.stopSizeKB * 1024L;
                bool heavyAndLong = c.IsHeavy && (c.LastTokens >= cfg.warnTokens || c.LastSeenSize >= cfg.warnSizeKB * 1024L || c.Steps >= cfg.warnSteps);
                if (isCrit || heavyAndLong) definiteStops.Add(c);
            }

            if (definiteStops.Count > 0)
            {
                stopNowList.Visibility = Visibility.Visible;
                int limit = Math.Min(definiteStops.Count, 3);
                for (int i = 0; i < limit; i++)
                {
                    var c = definiteStops[i];
                    bool isCritCard = c.LastTokens >= cfg.stopTokens || c.LastSeenSize >= cfg.stopSizeKB * 1024L;
                    string shortId = c.ConversationId.Length > 8 ? c.ConversationId.Substring(0, 8) : c.ConversationId;
                    string title = !string.IsNullOrWhiteSpace(c.ChatTitle) ? c.ChatTitle : "گفتگوی " + shortId;

                    var detailParts = new List<string>();
                    if (c.LastTokens >= cfg.stopTokens) detailParts.Add(DataStore.FormatTokensCompact(c.LastTokens));
                    else if (c.LastSeenSize >= cfg.stopSizeKB * 1024L) detailParts.Add("حجم " + DataStore.FormatSizeCompact(c.LastSeenSize));
                    else
                    {
                        detailParts.Add("مدل سنگین روی چت طولانی");
                        if (c.LastTokens > 0) detailParts.Add(DataStore.FormatTokensCompact(c.LastTokens));
                    }
                    if (c.Steps >= cfg.warnSteps) detailParts.Add(DataStore.FormatNumber(c.Steps) + " مرحله");

                    Color barClr = isCritCard ? Color.FromRgb(220, 38, 38) : Color.FromRgb(217, 119, 6);
                    Color borderClr = isCritCard ? Color.FromRgb(254, 202, 202) : Color.FromRgb(253, 230, 138);
                    Color badgeBg = isCritCard ? Color.FromRgb(254, 226, 226) : Color.FromRgb(254, 243, 199);
                    Color badgeFg = isCritCard ? Color.FromRgb(185, 28, 28) : Color.FromRgb(180, 83, 9);
                    Color btnBg = isCritCard ? Color.FromRgb(220, 38, 38) : Color.FromRgb(66, 30, 117);

                    var alertCard = new Border
                    {
                        Background = Brushes.White,
                        BorderBrush = new SolidColorBrush(borderClr),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(12),
                        Margin = new Thickness(0, 0, 0, i == limit - 1 ? 2 : 8),
                        ClipToBounds = true,
                        Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Color = barClr, Opacity = 0.08 }
                    };

                    var grid = new Grid();
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    // Bold 4px accent bar on the right (Start) edge
                    var stopBar = new Border
                    {
                        Background = new SolidColorBrush(barClr),
                        CornerRadius = new CornerRadius(0, 12, 12, 0)
                    };
                    Grid.SetColumn(stopBar, 0);
                    grid.Children.Add(stopBar);

                    var info = new StackPanel { Margin = new Thickness(14, 11, 12, 11), VerticalAlignment = VerticalAlignment.Center };
                    var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    titleRow.Children.Add(new Border
                    {
                        Background = new SolidColorBrush(badgeBg),
                        CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(6, 1, 6, 1),
                        Margin = new Thickness(0, 0, 8, 0),
                        Child = new TextBlock
                        {
                            Text = isCritCard ? "توقف چت" : "مصرف بالا",
                            FontSize = 10,
                            FontWeight = FontWeights.Bold,
                            Foreground = new SolidColorBrush(badgeFg)
                        }
                    });
                    titleRow.Children.Add(new TextBlock
                    {
                        Text = title,
                        FontSize = 13,
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(Color.FromRgb(28, 13, 49)),
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = 310
                    });
                    info.Children.Add(titleRow);

                    info.Children.Add(new TextBlock
                    {
                        Text = (isCritCard ? "ادامه این چت سهمیه را هدر می‌دهد · " : "پیشنهاد می‌شود خلاصه بگیرید یا مدل سبک‌تر انتخاب کنید · ") + string.Join(" · ", detailParts.ToArray()),
                        FontSize = 11.5,
                        Foreground = new SolidColorBrush(Color.FromRgb(122, 119, 143)),
                        Margin = new Thickness(0, 4, 0, 0),
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    Grid.SetColumn(info, 1);
                    grid.Children.Add(info);

                    var actions = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 14, 0)
                    };
                    var btnCopy = new Button
                    {
                        Content = isCritCard ? "کپی خلاصه و چت تازه" : "کپی پرامپت خلاصه",
                        Cursor = Cursors.Hand,
                        Height = 30,
                        Padding = new Thickness(12, 0, 12, 0),
                        Background = new SolidColorBrush(btnBg),
                        Foreground = Brushes.White,
                        BorderThickness = new Thickness(0),
                        FontSize = 11.5,
                        FontWeight = FontWeights.SemiBold
                    };
                    btnCopy.Click += delegate { try { Clipboard.SetText(DataStore.HandoffPrompt); } catch { } ShowFooterStatus("پرامپت انتقال کپی شد ✓"); };
                    actions.Children.Add(btnCopy);

                    if (!string.IsNullOrWhiteSpace(c.FilePath))
                    {
                        string captured = c.FilePath;
                        var btnIgnore = MakeMinimalLink("بی‌صدا", Color.FromRgb(122, 119, 143));
                        btnIgnore.Margin = new Thickness(8, 0, 0, 0);
                        btnIgnore.Click += delegate
                        {
                            DataStore.SetConversationMuted(captured, true);
                            RefreshData();
                            ShowFooterStatus("هشدار این مکالمه بی‌صدا شد");
                        };
                        actions.Children.Add(btnIgnore);
                    }
                    Grid.SetColumn(actions, 2);
                    grid.Children.Add(actions);

                    alertCard.Child = grid;
                    stopNowList.Children.Add(alertCard);
                }
            }
            else
            {
                stopNowList.Visibility = Visibility.Collapsed;
            }

            // 2. Heaviest Chat (7 days)
            ConversationInfo heaviest = null;
            foreach (var c in activeChats)
            {
                if (heaviest == null || c.LastTokens > heaviest.LastTokens || (c.LastTokens == heaviest.LastTokens && c.LastSeenSize > heaviest.LastSeenSize))
                    heaviest = c;
            }
            if (heaviest != null)
            {
                string shortId = heaviest.ConversationId.Length > 8 ? heaviest.ConversationId.Substring(0, 8) : heaviest.ConversationId;
                insightHeaviestTitle.Text = !string.IsNullOrWhiteSpace(heaviest.ChatTitle) ? heaviest.ChatTitle : "گفتگوی " + shortId;
                var parts = new List<string>();
                if (heaviest.LastTokens > 0) parts.Add(DataStore.FormatTokensCompact(heaviest.LastTokens));
                if (heaviest.LastSeenSize > 0) parts.Add(DataStore.FormatSizeCompact(heaviest.LastSeenSize));
                if (!string.IsNullOrWhiteSpace(heaviest.LastModel)) parts.Add(heaviest.LastModel);
                insightHeaviestMeta.Text = parts.Count > 0 ? string.Join(" · ", parts.ToArray()) : "—";
            }
            else
            {
                insightHeaviestTitle.Text = "—";
                insightHeaviestMeta.Text = "داده‌ای در ۷ روز اخیر ثبت نشده";
            }

            // 3. Peak Usage Day (7 days) + top conversation on that day
            var dayTotals = new Dictionary<string, long>(StringComparer.Ordinal);
            var dayTopChat = new Dictionary<string, ConversationInfo>(StringComparer.Ordinal);
            var daySampleDt = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
            bool allLocal = true;
            foreach (var c in activeChats)
            {
                if (c.IsRemote) allLocal = false;
                string dayKey = c.UpdatedAt.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                long weight = c.EffectiveTokens > 0 ? c.EffectiveTokens : Math.Max(1, c.LastSeenSize / 4);
                if (!dayTotals.ContainsKey(dayKey)) { dayTotals[dayKey] = 0; daySampleDt[dayKey] = c.UpdatedAt; }
                dayTotals[dayKey] += weight;
                if (!dayTopChat.ContainsKey(dayKey) || c.LastTokens > dayTopChat[dayKey].LastTokens)
                    dayTopChat[dayKey] = c;
            }
            if (allLocal && selectedAiFilter == "all")
            {
                var dailyMap = DataStore.LoadDailyBurnMap();
                DateTime todayLocal = DateTime.Now.Date;
                for (int i = 0; i < 7; i++)
                {
                    DateTime d = todayLocal.AddDays(-i);
                    string dk = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    if (dailyMap.ContainsKey(dk) && dailyMap[dk] > 0)
                    {
                        dayTotals[dk] = dailyMap[dk];
                        if (!daySampleDt.ContainsKey(dk))
                            daySampleDt[dk] = new DateTimeOffset(d, DateTimeOffset.Now.Offset);
                    }
                }
            }
            string peakDay = null;
            long peakVal = -1;
            foreach (var kv in dayTotals)
            {
                if (kv.Value > peakVal) { peakVal = kv.Value; peakDay = kv.Key; }
            }
            if (peakDay != null)
            {
                ConversationInfo topChat = dayTopChat.ContainsKey(peakDay) ? dayTopChat[peakDay] : null;
                long dayRealTokens = dayTotals[peakDay];
                insightPeakDayValue.Text = DataStore.FormatJalaliDay(daySampleDt[peakDay]) + " — " + (dayRealTokens > 0 ? DataStore.FormatTokensCompact(dayRealTokens) : (topChat != null ? DataStore.FormatSizeCompact(topChat.LastSeenSize) : "—"));
                if (topChat != null)
                {
                    string shortId = topChat.ConversationId.Length > 8 ? topChat.ConversationId.Substring(0, 8) : topChat.ConversationId;
                    string topTitle = !string.IsNullOrWhiteSpace(topChat.ChatTitle) ? topChat.ChatTitle : "گفتگوی " + shortId;
                    insightPeakDayMeta.Text = "بیشترین سهم: " + topTitle;
                }
                else
                {
                    insightPeakDayMeta.Text = "بر اساس مجموع مصرف ثبت‌شده آن روز";
                }
            }
            else
            {
                insightPeakDayValue.Text = "—";
                insightPeakDayMeta.Text = "داده‌ای در ۷ روز اخیر ثبت نشده";
            }

            // Scope both Models Breakdown and Burn Drivers strictly to the current Iranian week (Saturday through Friday)
            DateTime curWeekToday = DateTime.Now.Date;
            int daysSinceSat = ((int)curWeekToday.DayOfWeek - (int)DayOfWeek.Saturday + 7) % 7;
            DateTime currentWeekStart = curWeekToday.AddDays(-daysSinceSat);
            DateTime currentWeekEnd = currentWeekStart.AddDays(7);
            var currentWeekChats = new List<ConversationInfo>();
            foreach (var c in activeChats)
            {
                DateTime cd = c.UpdatedAt.ToLocalTime().Date;
                if (cd >= currentWeekStart && cd <= curWeekToday && cd < currentWeekEnd)
                    currentWeekChats.Add(c);
            }

            // 4. Model Breakdown (unified filter & renderer: today / current week / last 30 days)
            var modelPalette = ThemeEngine.Detect();
            if (modelRangeText != null)
            {
                modelRangeText.Text = selectedModelRange == "today" ? "امروز ▾" : (selectedModelRange == "month" ? "ماه جاری ▾" : "هفته جاری ▾");
                modelRangeText.Foreground = new SolidColorBrush(modelPalette.Accent);
            }
            var modelSourceChats = FilterChatsByModelRange(activeChats, selectedModelRange);
            PopulateModelBreakdownPanel(modelBreakdownList, modelSourceChats, 11.5, 7);

            // 5. Minimal Matte Gemini Notifications Card (strictly TODAY + active within last 30 minutes)
            burnDriversList.Children.Clear();
            DateTimeOffset activeCutoff = DateTimeOffset.Now.AddMinutes(-30);
            ConversationInfo topActiveChat = null;
            int activeHeavyCount = 0;

            foreach (var c in activeChats)
            {
                if (c.UpdatedAt.ToLocalTime().Date != curWeekToday) continue;
                if (c.UpdatedAt < activeCutoff) continue;

                bool isNoteworthy = c.IsHeavy || c.Steps >= cfg.warnSteps || c.LastTokens >= cfg.warnTokens || c.EffectiveTokens >= 1500000;
                if (c.IsHeavy) activeHeavyCount++;
                if (isNoteworthy)
                {
                    if (topActiveChat == null || c.EffectiveTokens > topActiveChat.EffectiveTokens)
                        topActiveChat = c;
                }
            }

            // Fixed header: 4-point Gemini sparkle + "اعلانات" (weight 900 / Black)
            var notifHeader = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) };
            var sparkleBrush = new SolidColorBrush(Color.FromArgb(225, 226, 236, 255));
            var sparklePath = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M12,2 L14.6,9.4 L22,12 L14.6,14.6 L12,22 L9.4,14.6 L2,12 L9.4,9.4 Z"),
                Fill = sparkleBrush,
                Stroke = sparkleBrush,
                StrokeThickness = 1.2,
                StrokeLineJoin = PenLineJoin.Round,
                Width = 18,
                Height = 18,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0)
            };
            notifHeader.Children.Add(sparklePath);
            notifHeader.Children.Add(new TextBlock
            {
                Text = "اعلانات",
                FontSize = 16.5,
                FontWeight = FontWeights.Black,
                Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 255)),
                VerticalAlignment = VerticalAlignment.Center
            });
            burnDriversList.Children.Add(notifHeader);

            var bodyBlock = new TextBlock
            {
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(Color.FromArgb(230, 232, 240, 255)),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 21,
                Margin = new Thickness(0, 0, 0, 10)
            };
            string subMeta;

            if (topActiveChat != null)
            {
                string fullTitle = string.IsNullOrWhiteSpace(topActiveChat.ChatTitle) ? "گفتگوی فعلی" : topActiveChat.ChatTitle.Trim();
                if (topActiveChat.Steps >= cfg.warnSteps || topActiveChat.LastTokens >= cfg.warnTokens || topActiveChat.EffectiveTokens >= 1500000)
                {
                    string innerTitle = fullTitle.StartsWith("ادامه ") ? fullTitle.Substring("ادامه ".Length).Trim() : fullTitle;
                    if (string.IsNullOrWhiteSpace(innerTitle)) innerTitle = fullTitle;
                    bodyBlock.Inlines.Add(new System.Windows.Documents.Run("ادامه «"));
                    bodyBlock.Inlines.Add(new System.Windows.Documents.Run(innerTitle) { FontWeight = FontWeights.Bold });
                    bodyBlock.Inlines.Add(new System.Windows.Documents.Run("» را به یک چت جدید منتقل کن."));
                }
                else
                {
                    bodyBlock.Inlines.Add(new System.Windows.Documents.Run("مکالمه «"));
                    bodyBlock.Inlines.Add(new System.Windows.Documents.Run(fullTitle) { FontWeight = FontWeights.Bold });
                    bodyBlock.Inlines.Add(new System.Windows.Documents.Run("» روی مدل سنگین فعال است؛ برای کارهای ساده از Helium استفاده کن."));
                }
                subMeta = topActiveChat.EffectiveTokens > 0
                    ? "این مکالمه بیش از " + DataStore.FormatTokensCompact(topActiveChat.EffectiveTokens) + " مصرف کرده!"
                    : "امروز · فعال در ۳۰ دقیقه اخیر";
            }
            else if (activeHeavyCount > 0)
            {
                bodyBlock.Inlines.Add(new System.Windows.Documents.Run("یک گفتگوی امروز روی مدل سنگین فعال است؛ برای کارهای ساده از Helium استفاده کن."));
                subMeta = "امروز · فعال در ۳۰ دقیقه اخیر";
            }
            else
            {
                bodyBlock.Inlines.Add(new System.Windows.Documents.Run("فعلا اعلانی نیست "));
                bodyBlock.Inlines.Add(new System.Windows.Documents.Run("\u202D:)\u202C"));
                bodyBlock.Inlines.Add(new System.Windows.Documents.Run(" گفتگوهای اخیر در وضعیت مناسبی قرار دارند."));
                subMeta = "فعلا اعلانی وجود ندارد";
            }

            burnDriversList.Children.Add(bodyBlock);
            burnDriversList.Children.Add(new TextBlock
            {
                Text = subMeta,
                FontSize = 10.5,
                Foreground = new SolidColorBrush(Color.FromArgb(165, 208, 222, 248)),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }

        void RenderAdminUsersComparison(List<TeamUserSummary> users, long teamTokens, ThemePalette pal)
        {
            if (adminCompareCard == null || adminCompareList == null) return;
            adminCompareList.Children.Clear();
            if (users == null || users.Count == 0)
            {
                adminCompareCard.Visibility = Visibility.Collapsed;
                return;
            }
            adminCompareCard.Visibility = Visibility.Visible;
            if (adminCompareTotal != null)
                adminCompareTotal.Text = "مجموع: " + DataStore.FormatTokensCompact(teamTokens);

            var sorted = new List<TeamUserSummary>(users);
            sorted.Sort((a, b) => b.TotalTokens.CompareTo(a.TotalTokens));
            long maxTok = sorted[0].TotalTokens;

            Color[] barPalette = new[]
            {
                Color.FromRgb(66, 30, 117),
                Color.FromRgb(99, 102, 241),
                Color.FromRgb(14, 165, 233),
                Color.FromRgb(16, 185, 129),
                Color.FromRgb(217, 119, 6),
                Color.FromRgb(139, 92, 246)
            };

            for (int i = 0; i < sorted.Count; i++)
            {
                var u = sorted[i];
                double pctOfMax = maxTok > 0 ? Math.Max(3.0, (u.TotalTokens * 100.0) / maxTok) : 0.0;
                double sharePct = teamTokens > 0 ? (u.TotalTokens * 100.0) / teamTokens : u.SharePercent;
                Color barClr = barPalette[i % barPalette.Length];

                var row = new StackPanel { Margin = new Thickness(0, i == 0 ? 0 : 9, 0, 0) };
                var top = new Grid();
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                left.Children.Add(new Ellipse
                {
                    Width = 7,
                    Height = 7,
                    Fill = new SolidColorBrush(barClr),
                    Margin = new Thickness(0, 1, 7, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                left.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(u.UserName) ? "کاربر" : u.UserName,
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(pal.TextPrimary)
                });
                if (!string.IsNullOrWhiteSpace(u.MachineId))
                {
                    left.Children.Add(new TextBlock
                    {
                        Text = "· " + u.MachineId,
                        FontSize = 10.5,
                        Foreground = new SolidColorBrush(pal.TextMuted),
                        Margin = new Thickness(6, 1, 0, 0),
                        FlowDirection = FlowDirection.LeftToRight
                    });
                }
                Grid.SetColumn(left, 0);
                top.Children.Add(left);

                var right = new TextBlock
                {
                    Text = DataStore.FormatTokensCompact(u.TotalTokens) + " · " + DataStore.FormatPercent(sharePct),
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(pal.TextSecondary),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(right, 1);
                top.Children.Add(right);
                row.Children.Add(top);

                row.Children.Add(new ProgressBar
                {
                    Height = 7,
                    Minimum = 0,
                    Maximum = 100,
                    Value = pctOfMax,
                    Background = new SolidColorBrush(pal.TrackBg),
                    Foreground = new SolidColorBrush(barClr),
                    BorderThickness = new Thickness(0),
                    Margin = new Thickness(0, 4, 0, 0)
                });

                adminCompareList.Children.Add(row);
            }
        }

        UIElement BuildAdminUserMiniDashboard(TeamUserSummary u, string uKey, List<ConversationInfo> userChats, List<ConversationInfo> localChatsAll, GuardConfig cfg, ThemePalette pal)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            int uChartDays;
            if (!adminUserChartDays.TryGetValue(uKey, out uChartDays)) uChartDays = 7;
            string uModelRange;
            if (!adminUserModelRange.TryGetValue(uKey, out uModelRange)) uModelRange = "week";

            string myMachine = string.IsNullOrWhiteSpace(cfg.machineId) ? Environment.MachineName : cfg.machineId;
            bool isSelf = string.Equals(u.UserName ?? "", cfg.userName ?? "", StringComparison.OrdinalIgnoreCase)
                && string.Equals(u.MachineId ?? "", myMachine ?? "", StringComparison.OrdinalIgnoreCase);

            // Build daily map: prefer synced DailyUsage (or local daily_usage.json for self), fallback to userChats
            var dailyMap = new Dictionary<string, long>(StringComparer.Ordinal);
            if (isSelf)
            {
                foreach (var kv in DataStore.LoadDailyBurnMap()) dailyMap[kv.Key] = kv.Value;
            }
            if (dailyMap.Count == 0 && u.DailyUsage != null && u.DailyUsage.Count > 0)
            {
                foreach (var kv in u.DailyUsage) dailyMap[kv.Key] = kv.Value;
            }
            if (dailyMap.Count == 0)
            {
                foreach (var c in userChats)
                {
                    string dk = c.UpdatedAt.ToLocalTime().Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    long prev;
                    dailyMap[dk] = (dailyMap.TryGetValue(dk, out prev) ? prev : 0L) + c.EffectiveTokens;
                }
            }

            // Build today's hourly map
            string todayKey = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var hourlyMap = new Dictionary<int, long>();
            if (isSelf)
            {
                foreach (var kv in DataStore.LoadTodayHourlyBurnMap()) hourlyMap[kv.Key] = kv.Value;
            }
            if (hourlyMap.Count == 0 && u.TodayHourly != null && u.TodayHourly.Count > 0 && string.Equals(u.TodayHourlyDate, todayKey, StringComparison.Ordinal))
            {
                foreach (var kv in u.TodayHourly) hourlyMap[kv.Key] = kv.Value;
            }
            if (hourlyMap.Count == 0)
            {
                DateTime td = DateTime.Now.Date;
                foreach (var c in userChats)
                {
                    var lt = c.UpdatedAt.ToLocalTime();
                    if (lt.Date != td) continue;
                    long eff = c.EffectiveTokens;
                    if (eff <= 0) continue;
                    long prev;
                    hourlyMap[lt.Hour] = (hourlyMap.TryGetValue(lt.Hour, out prev) ? prev : 0L) + eff;
                }
            }

            // Right card (col 0 in RTL): User's burn chart matching main dashboard rules
            const double miniCardMinH = 166.0;
            var chartCard = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(236, 238, 245)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(12, 10, 12, 10),
                MinHeight = miniCardMinH
            };
            var chartStack = new StackPanel();
            var chartHeader = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            chartHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            chartHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var titleWrap = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleWrap.Children.Add(new TextBlock
            {
                Text = "روند ",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(74, 71, 92)),
                VerticalAlignment = VerticalAlignment.Center
            });
            var chartPillText = new TextBlock
            {
                Text = uChartDays == 1 ? "امروز ▾" : (uChartDays == 7 ? "هفته ▾" : (DataStore.FormatNumber(uChartDays) + " روز ▾")),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(pal.Accent),
                VerticalAlignment = VerticalAlignment.Center
            };
            var chartPill = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(5, 1, 5, 1),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Child = chartPillText
            };
            var chartPopupPanel = new StackPanel();
            var chartPopupCard = new Border
            {
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4),
                MinWidth = 112,
                Background = new SolidColorBrush(pal.Surface),
                BorderBrush = new SolidColorBrush(pal.Border),
                Child = chartPopupPanel
            };
            var chartPopup = new System.Windows.Controls.Primitives.Popup
            {
                PlacementTarget = chartPill,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                StaysOpen = false,
                AllowsTransparency = true,
                VerticalOffset = 4,
                Child = chartPopupCard
            };
            DateTime uChartClosedAt = DateTime.MinValue;
            chartPopup.Closed += delegate { uChartClosedAt = DateTime.UtcNow; };
            chartPill.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs ev) { ev.Handled = true; };
            chartPill.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs ev)
            {
                ev.Handled = true;
                if (chartPopup.IsOpen) { chartPopup.IsOpen = false; return; }
                if ((DateTime.UtcNow - uChartClosedAt).TotalMilliseconds < 250) return;
                chartPopupPanel.Children.Clear();
                int[] opts = new[] { 1, 7, 10, 14, 21 };
                string[] lbls = new[] { "امروز (ساعتی)", "هفته (۷ روز)", "۱۰ روز اخیر", "۱۴ روز اخیر", "۲۱ روز اخیر" };
                for (int k = 0; k < opts.Length; k++)
                {
                    int dv = opts[k];
                    bool act = (uChartDays == dv);
                    var r = new Border
                    {
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(10, 6, 10, 6),
                        Margin = new Thickness(0, 1, 0, 1),
                        Background = act ? new SolidColorBrush(pal.AccentSoftBg) : Brushes.Transparent,
                        Cursor = Cursors.Hand
                    };
                    r.Child = new TextBlock
                    {
                        Text = lbls[k] + (act ? "  ✓" : ""),
                        FontSize = 11,
                        FontWeight = act ? FontWeights.Bold : FontWeights.Normal,
                        Foreground = new SolidColorBrush(act ? pal.Accent : pal.TextPrimary)
                    };
                    r.MouseLeftButtonDown += delegate(object s2, MouseButtonEventArgs ev2)
                    {
                        ev2.Handled = true;
                        adminUserChartDays[uKey] = dv;
                        chartPopup.IsOpen = false;
                        RefreshData();
                    };
                    chartPopupPanel.Children.Add(r);
                }
                chartPopup.IsOpen = true;
            };
            chartPill.MouseEnter += delegate { chartPill.Background = new SolidColorBrush(pal.AccentSoftBg); };
            chartPill.MouseLeave += delegate { chartPill.Background = Brushes.Transparent; };
            titleWrap.Children.Add(chartPill);
            titleWrap.Children.Add(chartPopup);
            chartHeader.Children.Add(titleWrap);

            var chartReadout = new TextBlock
            {
                Text = "",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(100, 97, 122)),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(chartReadout, 1);
            chartHeader.Children.Add(chartReadout);
            chartStack.Children.Add(chartHeader);

            var barsGrid = new Grid { Height = 74 };
            string machineId = !string.IsNullOrWhiteSpace(u.MachineId) ? u.MachineId : (userChats.Count > 0 ? userChats[0].MachineId : "");

            if (uChartDays == 1)
            {
                // Hourly mode for today (starting from first active hour)
                if (hourlyMap.Count == 0)
                {
                    chartReadout.Text = "امروز";
                    barsGrid.Children.Add(new TextBlock
                    {
                        Text = "امروز هنوز مصرف ساعتی ثبت نشده است.",
                        FontSize = 10.5,
                        Foreground = new SolidColorBrush(Color.FromRgb(138, 135, 160)),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                else
                {
                    int nowHour = DateTime.Now.Hour;
                    int startHour = 23;
                    foreach (var h in hourlyMap.Keys) if (h < startHour) startHour = h;
                    if (startHour > nowHour) startHour = nowHour;
                    int count = Math.Max(1, (nowHour - startHour) + 1);
                    long maxB = 0;
                    int peakH = startHour;
                    for (int h = startHour; h <= nowHour; h++)
                    {
                        long v = hourlyMap.ContainsKey(h) ? hourlyMap[h] : 0L;
                        if (v > maxB) { maxB = v; peakH = h; }
                    }
                    string defR = maxB > 0
                        ? "اوج امروز: ساعت " + DataStore.ToPersianDigits(peakH.ToString("00", CultureInfo.InvariantCulture)) + ":۰۰ · " + DataStore.FormatTokensCompact(maxB)
                        : "امروز";
                    chartReadout.Text = defR;
                    for (int i = 0; i < count; i++)
                        barsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                    double bw = count <= 7 ? 18.0 : (count <= 12 ? 13.0 : 9.0);
                    for (int i = 0; i < count; i++)
                    {
                        int hr = startHour + i;
                        long b = hourlyMap.ContainsKey(hr) ? hourlyMap[hr] : 0L;
                        bool isCur = (hr == nowHour);
                        Color barClr = b <= 0 ? pal.TrackBg : (b >= maxB * 0.85 && count >= 3 ? Color.FromRgb(217, 119, 6) : pal.Accent);

                        var col = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(1.5, 0, 1.5, 0) };
                        col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                        col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                        double barH = b <= 0 ? 4.0 : Math.Max(8.0, (double)b / Math.Max(1L, maxB) * 48.0);
                        var bar = new Border
                        {
                            Width = bw,
                            Height = barH,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Bottom,
                            CornerRadius = new CornerRadius(5, 5, 2, 2),
                            Background = new SolidColorBrush(barClr),
                            Opacity = isCur ? 1.0 : (b > 0 ? 0.85 : 0.45),
                            Margin = new Thickness(0, 0, 0, 4)
                        };
                        Grid.SetRow(bar, 0);
                        col.Children.Add(bar);

                        string hrLbl = DataStore.ToPersianDigits(hr.ToString("00", CultureInfo.InvariantCulture));
                        var lbl = new TextBlock
                        {
                            Text = isCur ? "اکنون" : hrLbl,
                            FontSize = count <= 10 ? 9.5 : 8.0,
                            FontWeight = isCur ? FontWeights.Bold : FontWeights.Normal,
                            Foreground = new SolidColorBrush(isCur ? Color.FromRgb(28, 13, 49) : Color.FromRgb(138, 135, 160)),
                            HorizontalAlignment = HorizontalAlignment.Center
                        };
                        Grid.SetRow(lbl, 1);
                        col.Children.Add(lbl);

                        string hover = "ساعت " + hrLbl + ":۰۰ · " + (b > 0 ? DataStore.FormatTokensCompact(b) : "بدون مصرف");
                        col.ToolTip = hover;
                        Color hc = barClr;
                        col.MouseEnter += delegate { bar.Opacity = 1.0; chartReadout.Text = hover; chartReadout.Foreground = new SolidColorBrush(b > 0 ? hc : Color.FromRgb(100, 97, 122)); };
                        col.MouseLeave += delegate { bar.Opacity = isCur ? 1.0 : (b > 0 ? 0.85 : 0.45); chartReadout.Text = defR; chartReadout.Foreground = new SolidColorBrush(Color.FromRgb(100, 97, 122)); };
                        Grid.SetColumn(col, (count - 1) - i);
                        barsGrid.Children.Add(col);
                    }
                }
            }
            else
            {
                // Daily mode: skip days below 4M tokens, collect up to uChartDays active days
                const long minChartBurn = 4000000L;
                var today = DateTime.Now.Date;
                var cDates = new List<DateTime>();
                var cBurns = new List<long>();
                for (int off = 0; off < 90 && cDates.Count < uChartDays; off++)
                {
                    DateTime d = today.AddDays(-off);
                    string dk = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    long v = dailyMap.ContainsKey(dk) ? dailyMap[dk] : 0L;
                    if (v < minChartBurn) continue;
                    cDates.Add(d);
                    cBurns.Add(v);
                }
                cDates.Reverse();
                cBurns.Reverse();

                if (cDates.Count == 0)
                {
                    chartReadout.Text = "بالای ۴M";
                    barsGrid.Children.Add(new TextBlock
                    {
                        Text = "هنوز روزی با مصرف بالای ۴ میلیون توکن ثبت نشده است.",
                        FontSize = 10.5,
                        Foreground = new SolidColorBrush(Color.FromRgb(138, 135, 160)),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                else
                {
                    int count = cDates.Count;
                    long maxDay = 0;
                    int peakIdx = -1;
                    for (int i = 0; i < count; i++)
                        if (cBurns[i] > maxDay) { maxDay = cBurns[i]; peakIdx = i; }

                    string peakLbl = peakIdx >= 0
                        ? (count > 7 ? DataStore.FormatJalaliDay(new DateTimeOffset(cDates[peakIdx], DateTimeOffset.Now.Offset)) : PersianWeekdayShort(cDates[peakIdx].DayOfWeek))
                        : "";
                    string defReadout = peakIdx >= 0 && maxDay > 0
                        ? "بیشترین: " + peakLbl + " · " + DataStore.FormatTokensCompact(maxDay)
                        : "بدون مصرف";
                    chartReadout.Text = defReadout;

                    for (int i = 0; i < count; i++)
                        barsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                    double bw = count <= 7 ? 18.0 : (count <= 10 ? 14.0 : (count <= 14 ? 11.0 : 8.0));
                    bool showJalali = count > 7;
                    for (int i = 0; i < count; i++)
                    {
                        DateTime d = cDates[i];
                        long b = cBurns[i];
                        bool isToday = (d.Date == today);
                        Color barClr;
                        string statusTxt;
                        string dummy;
                        EvaluateDailyBurn(b, machineId, isSelf ? cfg.strictMode : false, out statusTxt, out barClr, out dummy);

                        var col = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(count <= 10 ? 2 : 1, 0, count <= 10 ? 2 : 1, 0) };
                        col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                        col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                        double barH = Math.Max(8.0, (double)b / Math.Max(1L, maxDay) * 48.0);
                        var bar = new Border
                        {
                            Width = bw,
                            Height = barH,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Bottom,
                            CornerRadius = new CornerRadius(5, 5, 2, 2),
                            Background = new SolidColorBrush(barClr),
                            Opacity = isToday ? 1.0 : 0.85,
                            Margin = new Thickness(0, 0, 0, 4)
                        };
                        Grid.SetRow(bar, 0);
                        col.Children.Add(bar);

                        var lbl = new TextBlock
                        {
                            Text = isToday ? "امروز" : (showJalali ? FormatJalaliDayShort(d) : PersianWeekdayShort(d.DayOfWeek)),
                            FontSize = count <= 7 ? 9.5 : (count <= 10 ? 8.5 : 7.5),
                            FontWeight = isToday ? FontWeights.Bold : FontWeights.Normal,
                            Foreground = new SolidColorBrush(isToday ? Color.FromRgb(28, 13, 49) : Color.FromRgb(138, 135, 160)),
                            HorizontalAlignment = HorizontalAlignment.Center
                        };
                        Grid.SetRow(lbl, 1);
                        col.Children.Add(lbl);

                        string jalali = DataStore.FormatJalaliDay(new DateTimeOffset(d, DateTimeOffset.Now.Offset));
                        string hover = jalali + " · " + statusTxt + " · " + DataStore.FormatTokensCompact(b);
                        col.ToolTip = hover;
                        Color hc = barClr;
                        col.MouseEnter += delegate { bar.Opacity = 1.0; chartReadout.Text = hover; chartReadout.Foreground = new SolidColorBrush(hc); };
                        col.MouseLeave += delegate { bar.Opacity = isToday ? 1.0 : 0.85; chartReadout.Text = defReadout; chartReadout.Foreground = new SolidColorBrush(Color.FromRgb(100, 97, 122)); };
                        Grid.SetColumn(col, (count - 1) - i);
                        barsGrid.Children.Add(col);
                    }
                }
            }
            chartStack.Children.Add(barsGrid);
            chartCard.Child = chartStack;
            Grid.SetColumn(chartCard, 0);
            grid.Children.Add(chartCard);

            // Left card (col 2 in RTL): User's model breakdown with selectable Today / Current Week / Current Month
            var modelCard = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(236, 238, 245)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(12, 10, 12, 10),
                MinHeight = miniCardMinH
            };
            var mStack = new StackPanel();
            var mHeader = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            mHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            mHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            mHeader.Children.Add(new TextBlock
            {
                Text = "مدل‌ها",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(74, 71, 92)),
                VerticalAlignment = VerticalAlignment.Center
            });

            var mPillText = new TextBlock
            {
                Text = uModelRange == "today" ? "امروز ▾" : (uModelRange == "month" ? "ماه جاری ▾" : "هفته جاری ▾"),
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(pal.Accent),
                VerticalAlignment = VerticalAlignment.Center
            };
            var mPill = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(5, 1, 5, 1),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Child = mPillText
            };
            var mPopupPanel = new StackPanel();
            var mPopupCard = new Border
            {
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4),
                MinWidth = 104,
                Background = new SolidColorBrush(pal.Surface),
                BorderBrush = new SolidColorBrush(pal.Border),
                Child = mPopupPanel
            };
            var mPopup = new System.Windows.Controls.Primitives.Popup
            {
                PlacementTarget = mPill,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                StaysOpen = false,
                AllowsTransparency = true,
                VerticalOffset = 4,
                Child = mPopupCard
            };
            DateTime uModelClosedAt = DateTime.MinValue;
            mPopup.Closed += delegate { uModelClosedAt = DateTime.UtcNow; };
            mPill.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs ev) { ev.Handled = true; };
            mPill.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs ev)
            {
                ev.Handled = true;
                if (mPopup.IsOpen) { mPopup.IsOpen = false; return; }
                if ((DateTime.UtcNow - uModelClosedAt).TotalMilliseconds < 250) return;
                mPopupPanel.Children.Clear();
                string[] vals = new[] { "today", "week", "month" };
                string[] lbls = new[] { "امروز", "هفته جاری", "ماه جاری" };
                for (int k = 0; k < vals.Length; k++)
                {
                    string v = vals[k];
                    bool act = (uModelRange == v);
                    var r = new Border
                    {
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(10, 6, 10, 6),
                        Margin = new Thickness(0, 1, 0, 1),
                        Background = act ? new SolidColorBrush(pal.AccentSoftBg) : Brushes.Transparent,
                        Cursor = Cursors.Hand
                    };
                    r.Child = new TextBlock
                    {
                        Text = lbls[k] + (act ? "  ✓" : ""),
                        FontSize = 11,
                        FontWeight = act ? FontWeights.Bold : FontWeights.Normal,
                        Foreground = new SolidColorBrush(act ? pal.Accent : pal.TextPrimary)
                    };
                    r.MouseLeftButtonDown += delegate(object s2, MouseButtonEventArgs ev2)
                    {
                        ev2.Handled = true;
                        adminUserModelRange[uKey] = v;
                        mPopup.IsOpen = false;
                        RefreshData();
                    };
                    mPopupPanel.Children.Add(r);
                }
                mPopup.IsOpen = true;
            };
            mPill.MouseEnter += delegate { mPill.Background = new SolidColorBrush(pal.AccentSoftBg); };
            mPill.MouseLeave += delegate { mPill.Background = Brushes.Transparent; };
            var mPillWrap = new StackPanel { Orientation = Orientation.Horizontal };
            mPillWrap.Children.Add(mPill);
            mPillWrap.Children.Add(mPopup);
            Grid.SetColumn(mPillWrap, 1);
            mHeader.Children.Add(mPillWrap);
            mStack.Children.Add(mHeader);

            // Filter & render using the exact same shared helpers as the main user dashboard
            List<ConversationInfo> modelPool = isSelf ? (localChatsAll ?? userChats) : userChats;
            var filteredModelChats = FilterChatsByModelRange(modelPool, uModelRange);
            var mRowsHost = new StackPanel();
            PopulateModelBreakdownPanel(mRowsHost, filteredModelChats, 10.5, 6);
            mStack.Children.Add(mRowsHost);
            modelCard.Child = mStack;
            Grid.SetColumn(modelCard, 2);
            grid.Children.Add(modelCard);

            return grid;
        }

        void RenderAdminAccountQuotas(List<ConversationInfo> adminChats, GuardConfig cfg, ThemePalette pal)
        {
            if (adminAccountsCard == null || adminAccountsList == null) return;
            adminAccountsList.Children.Clear();
            if (adminChats == null || adminChats.Count == 0)
            {
                adminAccountsCard.Visibility = Visibility.Collapsed;
                return;
            }

            DateTimeOffset cutoff5h = DateTimeOffset.Now.AddHours(-5);
            DateTimeOffset cutoff7d = new DateTimeOffset(DateTime.Now.Date.AddDays(-6), DateTimeOffset.Now.Offset);
            long window5hRef = cfg.dailyBudgetTokens > 0 ? Math.Max(600000L, cfg.dailyBudgetTokens / 2) : 1200000L;

            var byAcc = new Dictionary<string, List<ConversationInfo>>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in adminChats)
            {
                string acc = string.IsNullOrWhiteSpace(c.AccountEmail) ? "اکانت محلی" : c.AccountEmail.Trim().ToLowerInvariant();
                if (!byAcc.ContainsKey(acc)) byAcc[acc] = new List<ConversationInfo>();
                byAcc[acc].Add(c);
            }

            adminAccountsCard.Visibility = Visibility.Visible;
            var sortedAccounts = new List<KeyValuePair<string, List<ConversationInfo>>>(byAcc);
            sortedAccounts.Sort(delegate(KeyValuePair<string, List<ConversationInfo>> a, KeyValuePair<string, List<ConversationInfo>> b)
            {
                long aW = 0, bW = 0, a5 = 0, b5 = 0;
                foreach (var c in a.Value)
                {
                    long eff = c.EffectiveTokens;
                    if (c.UpdatedAt >= cutoff5h) a5 += eff;
                    if (c.UpdatedAt >= cutoff7d)
                    {
                        DayOfWeek dow = c.UpdatedAt.ToLocalTime().DayOfWeek;
                        if (dow == DayOfWeek.Saturday || dow == DayOfWeek.Sunday || dow == DayOfWeek.Monday || dow == DayOfWeek.Tuesday || dow == DayOfWeek.Wednesday)
                            aW += eff;
                    }
                }
                foreach (var c in b.Value)
                {
                    long eff = c.EffectiveTokens;
                    if (c.UpdatedAt >= cutoff5h) b5 += eff;
                    if (c.UpdatedAt >= cutoff7d)
                    {
                        DayOfWeek dow = c.UpdatedAt.ToLocalTime().DayOfWeek;
                        if (dow == DayOfWeek.Saturday || dow == DayOfWeek.Sunday || dow == DayOfWeek.Monday || dow == DayOfWeek.Tuesday || dow == DayOfWeek.Wednesday)
                            bW += eff;
                    }
                }
                int cmp = bW.CompareTo(aW);
                if (cmp != 0) return cmp;
                return b5.CompareTo(a5);
            });

            int idx = 0;
            foreach (var kv in sortedAccounts)
            {
                if (idx > 0)
                {
                    adminAccountsList.Children.Add(new Border
                    {
                        Height = 1,
                        Background = new SolidColorBrush(pal.Border),
                        Margin = new Thickness(0, 10, 0, 10)
                    });
                }
                idx++;

                long acc5h = 0, accWorkWeek = 0;
                var user5h = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                var userWeek = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

                foreach (var c in kv.Value)
                {
                    long burn = c.EffectiveTokens;
                    string uLabel = string.IsNullOrWhiteSpace(c.UserName) ? "کاربر" : c.UserName.Trim();
                    if (!user5h.ContainsKey(uLabel)) user5h[uLabel] = 0;
                    if (!userWeek.ContainsKey(uLabel)) userWeek[uLabel] = 0;

                    if (c.UpdatedAt >= cutoff5h)
                    {
                        acc5h += burn;
                        user5h[uLabel] += burn;
                    }
                    if (c.UpdatedAt >= cutoff7d)
                    {
                        DayOfWeek dow = c.UpdatedAt.ToLocalTime().DayOfWeek;
                        bool isWork = (dow == DayOfWeek.Saturday || dow == DayOfWeek.Sunday || dow == DayOfWeek.Monday || dow == DayOfWeek.Tuesday || dow == DayOfWeek.Wednesday);
                        if (isWork)
                        {
                            accWorkWeek += burn;
                            userWeek[uLabel] += burn;
                        }
                    }
                }

                var block = new StackPanel();
                var hdr = new Grid();
                hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                titleRow.Children.Add(new TextBlock
                {
                    Text = kv.Key,
                    FontSize = 12.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(pal.TextPrimary),
                    FlowDirection = FlowDirection.LeftToRight
                });
                titleRow.Children.Add(new TextBlock
                {
                    Text = "  ·  " + DataStore.FormatNumber(userWeek.Count) + " کاربر",
                    FontSize = 11,
                    Foreground = new SolidColorBrush(pal.TextMuted),
                    VerticalAlignment = VerticalAlignment.Center
                });
                Grid.SetColumn(titleRow, 0);
                hdr.Children.Add(titleRow);

                bool isSat = acc5h >= window5hRef;
                bool isWarn = !isSat && acc5h >= (long)(window5hRef * 0.7);
                var badge = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(8, 3, 8, 3),
                    Background = new SolidColorBrush(isSat
                        ? Color.FromArgb(pal.IsDark ? (byte)42 : (byte)22, 239, 68, 68)
                        : isWarn
                            ? Color.FromArgb(pal.IsDark ? (byte)42 : (byte)24, 245, 158, 11)
                            : Color.FromArgb(pal.IsDark ? (byte)36 : (byte)20, 16, 185, 129))
                };
                badge.Child = new TextBlock
                {
                    Text = "۵ ساعته: " + (acc5h > 0 ? DataStore.FormatTokensCompact(acc5h) : "۰") + "  ·  هفته کاری: " + (accWorkWeek > 0 ? DataStore.FormatTokensCompact(accWorkWeek) : "۰"),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(isSat ? pal.CritText : isWarn ? (pal.IsDark ? Color.FromRgb(251, 191, 36) : Color.FromRgb(180, 83, 9)) : (pal.IsDark ? Color.FromRgb(52, 211, 153) : Color.FromRgb(5, 150, 105)))
                };
                Grid.SetColumn(badge, 1);
                hdr.Children.Add(badge);
                block.Children.Add(hdr);

                // Per-user share rows for this account
                var sortedUsers = new List<KeyValuePair<string, long>>(userWeek);
                sortedUsers.Sort((a, b) => b.Value.CompareTo(a.Value));
                foreach (var ukv in sortedUsers)
                {
                    long u5 = user5h.ContainsKey(ukv.Key) ? user5h[ukv.Key] : 0;
                    long uw = ukv.Value;
                    double p5 = acc5h > 0 ? (u5 * 100.0 / acc5h) : 0;
                    double pw = accWorkWeek > 0 ? (uw * 100.0 / accWorkWeek) : 0;

                    var uRow = new Grid { Margin = new Thickness(0, 6, 0, 0) };
                    uRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    uRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var uName = new TextBlock
                    {
                        Text = ukv.Key,
                        FontSize = 11.5,
                        Foreground = new SolidColorBrush(pal.TextSecondary),
                        TextTrimming = TextTrimming.CharacterEllipsis
                    };
                    Grid.SetColumn(uName, 0);
                    uRow.Children.Add(uName);

                    var uMeta = new TextBlock
                    {
                        Text = "سهم ۵ ساعته: " + DataStore.FormatPercent(p5) + "  ·  سهم هفته کاری: " + DataStore.FormatPercent(pw),
                        FontSize = 11,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = new SolidColorBrush(pal.TextMuted)
                    };
                    Grid.SetColumn(uMeta, 1);
                    uRow.Children.Add(uMeta);
                    block.Children.Add(uRow);
                }

                adminAccountsList.Children.Add(block);
            }
        }

        void RenderExpandableAdminUsers(List<TeamUserSummary> users, List<ConversationInfo> adminChats, List<ConversationInfo> localChatsAll, GuardConfig cfg, ThemePalette pal)
        {
            adminUsersList.Children.Clear();

            // Show uninstall warning cards for users who removed the app
            foreach (var u in users)
            {
                if (!u.Uninstalled || u.UninstallDismissed) continue;
                string uk = !string.IsNullOrWhiteSpace(u.UserKey) ? u.UserKey : ((u.UserName ?? "") + "@" + (u.MachineId ?? ""));
                string displayName = string.IsNullOrWhiteSpace(u.UserName) ? "کاربر" : u.UserName;
                string displayMach = string.IsNullOrWhiteSpace(u.MachineId) ? "" : (" (" + u.MachineId + ")");

                var warnCard = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(254, 242, 242)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(252, 165, 165)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(14, 11, 14, 11),
                    Margin = new Thickness(0, 0, 0, 10)
                };
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                textStack.Children.Add(new TextBlock
                {
                    Text = "هشدار: کاربر " + displayName + displayMach + " نرم‌افزار را حذف (آنیستال) کرده است!",
                    FontSize = 12,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Color.FromRgb(153, 27, 27)),
                    TextWrapping = TextWrapping.Wrap
                });
                textStack.Children.Add(new TextBlock
                {
                    Text = "می‌خواهید از لیست کاربران حذف شود یا منتظر بمانید مجدد فعالش کند؟",
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromRgb(127, 29, 29)),
                    Margin = new Thickness(0, 3, 0, 0),
                    TextWrapping = TextWrapping.Wrap
                });
                Grid.SetColumn(textStack, 0);
                row.Children.Add(textStack);

                var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                var btnDelete = MakeSmallButton("حذف از لیست", Color.FromRgb(185, 28, 28), Colors.White);
                btnDelete.Margin = new Thickness(0, 0, 6, 0);
                btnDelete.Click += delegate
                {
                    btnDelete.IsEnabled = false;
                    CloudSync.AdminActionAsync("admin_delete_user", uk, delegate(bool ok, string err)
                    {
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (ok) SyncWithCloud(true);
                            else { btnDelete.IsEnabled = true; footerStatus.Text = string.IsNullOrEmpty(err) ? "خطا در حذف کاربر" : err; }
                        }));
                    });
                };
                var btnWait = MakeSmallButton("منتظر بمانم", Colors.White, Color.FromRgb(127, 29, 29));
                btnWait.Click += delegate
                {
                    btnWait.IsEnabled = false;
                    CloudSync.AdminActionAsync("admin_dismiss_uninstall", uk, delegate(bool ok, string err)
                    {
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (ok) SyncWithCloud(true);
                            else { btnWait.IsEnabled = true; footerStatus.Text = string.IsNullOrEmpty(err) ? "خطا در ثبت تصمیم" : err; }
                        }));
                    });
                };
                btns.Children.Add(btnDelete);
                btns.Children.Add(btnWait);
                Grid.SetColumn(btns, 1);
                row.Children.Add(btns);

                warnCard.Child = row;
                adminUsersList.Children.Add(warnCard);
            }

            if (users.Count == 0)
            {
                adminUsersList.Children.Add(EmptyNotice("هنوز کاربری ثبت نشده است."));
                return;
            }

            // Group conversations by userKey (UserName@MachineId) or UserName fallback
            var chatsByUser = new Dictionary<string, List<ConversationInfo>>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in adminChats)
            {
                string key = (c.UserName ?? "") + "@" + (c.MachineId ?? "");
                if (!chatsByUser.ContainsKey(key)) chatsByUser[key] = new List<ConversationInfo>();
                chatsByUser[key].Add(c);
            }

            DateTimeOffset cutoff7d = DateTimeOffset.Now.AddDays(-7);

            // Precompute recent (7-day) metrics per user so status is fair & relative to team average
            var userChatsMap = new Dictionary<string, List<ConversationInfo>>(StringComparer.OrdinalIgnoreCase);
            var recentTokensMap = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var recentHeavyMap = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var recentCritMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var recentHighMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var recentCountMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            long sumTeamRecentTokens = 0;
            int activeTeamUsers = 0;

            foreach (var u in users)
            {
                string uKey = !string.IsNullOrWhiteSpace(u.UserKey) ? u.UserKey : ((u.UserName ?? "") + "@" + (u.MachineId ?? ""));
                List<ConversationInfo> uChats;
                if (!chatsByUser.TryGetValue(uKey, out uChats))
                {
                    uChats = new List<ConversationInfo>();
                    foreach (var c in adminChats)
                        if (string.Equals(c.UserName, u.UserName, StringComparison.OrdinalIgnoreCase))
                            uChats.Add(c);
                }
                userChatsMap[uKey] = uChats;

                long rTok = 0, rHeavy = 0;
                int rCrit = 0, rHigh = 0, rCount = 0;
                foreach (var c in uChats)
                {
                    if (c.UpdatedAt < cutoff7d) continue;
                    rCount++;
                    long eff = c.EffectiveTokens;
                    rTok += eff;
                    if (c.IsHeavy) rHeavy += eff;
                    double cScale = DataStore.GetThresholdScale(c.MachineId);
                    bool isCrit = c.LastTokens >= (long)Math.Round(cfg.stopTokens * cScale) || c.LastSeenSize >= (long)Math.Round(cfg.stopSizeKB * 1024L * cScale);
                    bool isHigh = !isCrit && (c.LastTokens >= (long)Math.Round(cfg.warnTokens * cScale) || c.LastSeenSize >= (long)Math.Round(cfg.warnSizeKB * 1024L * cScale) || c.Steps >= Math.Max(1, (int)Math.Round(cfg.warnSteps * cScale)));
                    if (isCrit) rCrit++;
                    else if (isHigh) rHigh++;
                }
                recentTokensMap[uKey] = rTok;
                recentHeavyMap[uKey] = rHeavy;
                recentCritMap[uKey] = rCrit;
                recentHighMap[uKey] = rHigh;
                recentCountMap[uKey] = rCount;

                if (rCount > 0)
                {
                    sumTeamRecentTokens += rTok;
                    activeTeamUsers++;
                }
            }

            double teamAvgRecentTokens = activeTeamUsers > 0 ? Math.Max(150000.0, (double)sumTeamRecentTokens / activeTeamUsers) : 150000.0;

            foreach (var u in users)
            {
                string uKey = !string.IsNullOrWhiteSpace(u.UserKey) ? u.UserKey : ((u.UserName ?? "") + "@" + (u.MachineId ?? ""));
                var userChats = userChatsMap[uKey];

                // Apply admin status filter inside user's chats
                var shownChats = new List<ConversationInfo>();
                foreach (var c in userChats)
                {
                    double cScale = DataStore.GetThresholdScale(c.MachineId);
                    bool isCrit = c.LastTokens >= (long)Math.Round(cfg.stopTokens * cScale) || c.LastSeenSize >= (long)Math.Round(cfg.stopSizeKB * 1024L * cScale);
                    bool isHigh = !isCrit && (c.LastTokens >= (long)Math.Round(cfg.warnTokens * cScale) || c.LastSeenSize >= (long)Math.Round(cfg.warnSizeKB * 1024L * cScale) || c.Steps >= Math.Max(1, (int)Math.Round(cfg.warnSteps * cScale)));
                    if (selectedAdminStatusFilter == "همه وضعیت‌ها" || isCrit || isHigh)
                        shownChats.Add(c);
                }
                if (selectedAdminStatusFilter != "همه وضعیت‌ها" && shownChats.Count == 0) continue;

                long rTok = recentTokensMap[uKey];
                long rHeavy = recentHeavyMap[uKey];
                int rCrit = recentCritMap[uKey];
                int rHigh = recentHighMap[uKey];
                int rCount = recentCountMap[uKey];
                double rHeavyPct = rTok > 0 ? (rHeavy * 100.0 / rTok) : (u.TotalTokens > 0 ? (u.HeavyTokens * 100.0 / u.TotalTokens) : 0);
                double rPressureRatio = rCount > 0 ? ((rCrit * 1.5 + rHigh) / rCount) : 0;
                double relToTeam = activeTeamUsers >= 2 ? (rTok / teamAvgRecentTokens) : 1.0;

                // Fair status: based on recent 7-day behavior + relative load vs team average
                int statusLevel = 0; // 0 = normal (green), 1 = watch (amber), 2 = high/critical (red)
                string statusText = "نرمال";
                if (activeTeamUsers >= 2)
                {
                    if ((relToTeam >= 1.8 && rTok >= cfg.stopTokens) || rCrit >= 2 || (rPressureRatio >= 0.70 && rCount >= 3))
                    {
                        statusLevel = 2;
                        statusText = relToTeam >= 1.8 ? "بسیار بالاتر از میانگین تیم" : "پرفشار اخیر";
                    }
                    else if ((relToTeam >= 1.35 && rTok >= cfg.warnTokens) || rCrit == 1 || (rHeavyPct >= 70 && rTok >= cfg.warnTokens) || (rPressureRatio >= 0.50 && rCount >= 2))
                    {
                        statusLevel = 1;
                        statusText = relToTeam >= 1.35 ? "بالاتر از میانگین تیم" : "نیازمند توجه";
                    }
                }
                else
                {
                    if (rCrit >= 2 || (rCrit >= 1 && rPressureRatio >= 0.60))
                    {
                        statusLevel = 2;
                        statusText = "پرفشار اخیر";
                    }
                    else if (rCrit == 1 || (rPressureRatio >= 0.55 && rCount >= 2) || (rHeavyPct >= 70 && rTok >= cfg.warnTokens))
                    {
                        statusLevel = 1;
                        statusText = "نیازمند توجه";
                    }
                }

                bool isExpanded = expandedAdminUsers.Contains(uKey);
                Color dotClr = statusLevel == 2 ? Color.FromRgb(220, 38, 38) : statusLevel == 1 ? Color.FromRgb(217, 119, 6) : Color.FromRgb(16, 185, 129);
                double userHeavyPct = rHeavyPct;

                string userEmail = "";
                foreach (var c in userChats)
                    if (!string.IsNullOrWhiteSpace(c.AccountEmail)) { userEmail = c.AccountEmail; break; }

                var wrapper = new Border
                {
                    Background = Brushes.White,
                    BorderBrush = new SolidColorBrush(isExpanded ? Color.FromRgb(199, 194, 245) : Color.FromRgb(236, 238, 245)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12),
                    Margin = new Thickness(0, 0, 0, 8)
                };

                var outer = new StackPanel();

                // Clickable minimal user header
                var headerBtn = new Border
                {
                    Background = Brushes.Transparent,
                    Padding = new Thickness(14, 11, 14, 11),
                    Cursor = Cursors.Hand
                };
                string capturedKey = uKey;
                headerBtn.MouseLeftButtonDown += delegate
                {
                    if (expandedAdminUsers.Contains(capturedKey)) expandedAdminUsers.Remove(capturedKey);
                    else expandedAdminUsers.Add(capturedKey);
                    RefreshData();
                };

                var hStack = new StackPanel();
                var top = new Grid();
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                left.Children.Add(new Ellipse
                {
                    Width = 8,
                    Height = 8,
                    Fill = new SolidColorBrush(dotClr),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 1, 8, 0)
                });
                left.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(u.UserName) ? "کاربر" : u.UserName,
                    FontSize = 13.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Color.FromRgb(28, 13, 49))
                });
                if (!string.IsNullOrWhiteSpace(u.MachineId))
                {
                    left.Children.Add(new TextBlock
                    {
                        Text = u.MachineId,
                        FontSize = 11,
                        Foreground = new SolidColorBrush(Color.FromRgb(138, 135, 160)),
                        Margin = new Thickness(8, 1, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        FlowDirection = FlowDirection.LeftToRight
                    });
                }
                if (!string.IsNullOrWhiteSpace(userEmail))
                {
                    string capturedEmail = userEmail;
                    string capturedTargetKey = uKey;
                    left.Children.Add(new TextBlock
                    {
                        Text = "·",
                        FontSize = 11,
                        Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                        Margin = new Thickness(6, 1, 6, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                    left.Children.Add(new TextBlock
                    {
                        Text = userEmail,
                        FontSize = 11,
                        Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                        Margin = new Thickness(0, 1, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        FlowDirection = FlowDirection.LeftToRight
                    });
                    var delEmailBtn = new Button
                    {
                        Content = "×",
                        Cursor = Cursors.Hand,
                        Background = Brushes.Transparent,
                        BorderThickness = new Thickness(0),
                        Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28)),
                        FontSize = 12,
                        FontWeight = FontWeights.Bold,
                        Padding = new Thickness(4, 0, 2, 0),
                        Margin = new Thickness(2, -1, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        ToolTip = "حذف این ایمیل از کاربر (فقط ادمین)"
                    };
                    delEmailBtn.Click += delegate(object s, RoutedEventArgs ev)
                    {
                        ev.Handled = true;
                        CloudSync.AdminActionAsync("admin_remove_email", capturedTargetKey, capturedEmail, delegate(bool ok, string err)
                        {
                            Dispatcher.BeginInvoke(new Action(delegate
                            {
                                footerStatus.Text = ok ? ("ایمیل " + capturedEmail + " حذف شد.") : ("خطا در حذف ایمیل: " + err);
                                RefreshData();
                            }));
                        });
                    };
                    left.Children.Add(delEmailBtn);
                }
                Grid.SetColumn(left, 0);
                top.Children.Add(left);

                var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                right.Children.Add(new TextBlock
                {
                    Text = statusText,
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(dotClr),
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                right.Children.Add(new TextBlock
                {
                    Text = string.Format("· سهم {0} · {1} گفتگو · مدل سنگین {2}",
                        DataStore.FormatPercent(u.SharePercent),
                        DataStore.FormatNumber(shownChats.Count),
                        DataStore.FormatPercent(userHeavyPct)),
                    FontSize = 11.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 97, 122)),
                    VerticalAlignment = VerticalAlignment.Center
                });
                right.Children.Add(new TextBlock
                {
                    Text = isExpanded ? "▾" : "◂",
                    FontSize = 13,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Color.FromRgb(66, 30, 117)),
                    Margin = new Thickness(10, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                Grid.SetColumn(right, 1);
                top.Children.Add(right);
                hStack.Children.Add(top);

                hStack.Children.Add(new ProgressBar
                {
                    Height = 3,
                    Minimum = 0,
                    Maximum = 100,
                    Value = Math.Max(2, u.SharePercent),
                    Background = new SolidColorBrush(Color.FromRgb(241, 242, 248)),
                    Foreground = new SolidColorBrush(dotClr),
                    BorderThickness = new Thickness(0),
                    Margin = new Thickness(0, 7, 0, 0)
                });
                headerBtn.Child = hStack;
                outer.Children.Add(headerBtn);

                // Expanded conversations section
                if (isExpanded)
                {
                    var body = new Border
                    {
                        Background = new SolidColorBrush(Color.FromRgb(248, 249, 252)),
                        BorderBrush = new SolidColorBrush(Color.FromRgb(236, 238, 245)),
                        BorderThickness = new Thickness(0, 1, 0, 0),
                        CornerRadius = new CornerRadius(0, 0, 12, 12),
                        Padding = new Thickness(12, 10, 12, 4)
                    };
                    var bodyStack = new StackPanel();
                    if (userChats.Count > 0 || u.TotalTokens > 0)
                        bodyStack.Children.Add(BuildAdminUserMiniDashboard(u, uKey, userChats, localChatsAll, cfg, pal));
                    if (shownChats.Count == 0)
                    {
                        bodyStack.Children.Add(new TextBlock
                        {
                            Text = "گفتگویی برای این کاربر ثبت نشده است.",
                            FontSize = 12,
                            Foreground = new SolidColorBrush(Color.FromRgb(122, 119, 143)),
                            Margin = new Thickness(0, 2, 0, 8)
                        });
                    }
                    else
                    {
                        DateTime todayD = DateTime.Now.Date;
                        int daysSinceSat = ((int)todayD.DayOfWeek - (int)DayOfWeek.Saturday + 7) % 7;
                        DateTime weekStartD = todayD.AddDays(-daysSinceSat);

                        var aToday = new List<ConversationInfo>();
                        var aWeekByDay = new Dictionary<DateTime, List<ConversationInfo>>();
                        var aOlderByDay = new Dictionary<DateTime, List<ConversationInfo>>();
                        foreach (var c in shownChats)
                        {
                            DateTime ld = c.UpdatedAt.ToLocalTime().Date;
                            if (ld == todayD)
                                aToday.Add(c);
                            else if (ld >= weekStartD)
                            {
                                if (!aWeekByDay.ContainsKey(ld)) aWeekByDay[ld] = new List<ConversationInfo>();
                                aWeekByDay[ld].Add(c);
                            }
                            else
                            {
                                if (!aOlderByDay.ContainsKey(ld)) aOlderByDay[ld] = new List<ConversationInfo>();
                                aOlderByDay[ld].Add(c);
                            }
                        }

                        if (aToday.Count > 0)
                        {
                            bodyStack.Children.Add(BuildSectionHeader("امروز", aToday.Count));
                            string todayLimKey = uKey + ":today";
                            int todayLim;
                            if (!adminChatLimits.TryGetValue(todayLimKey, out todayLim)) todayLim = 12;
                            int showCount = Math.Min(aToday.Count, todayLim);
                            for (int ti = 0; ti < showCount; ti++)
                                bodyStack.Children.Add(BuildConversationCard(aToday[ti], cfg));
                            if (aToday.Count > showCount)
                            {
                                int rem = aToday.Count - showCount;
                                string capKey = todayLimKey;
                                var btnMore = MakeLoadMoreButton("نمایش بیشتر (" + DataStore.FormatNumber(rem) + " گفتگوی دیگر)");
                                btnMore.Click += delegate { adminChatLimits[capKey] = todayLim + 20; RefreshData(); };
                                bodyStack.Children.Add(btnMore);
                            }
                        }

                        if (aWeekByDay.Count > 0)
                        {
                            int weekTotal = 0;
                            foreach (var kv in aWeekByDay) weekTotal += kv.Value.Count;
                            string weekSecKey = uKey + ":week";
                            bool weekOpen = expandedAdminSections.Contains(weekSecKey);
                            var weekHdr = BuildCollapsibleSubHeader("هفته اخیر", weekTotal, weekOpen, delegate
                            {
                                if (expandedAdminSections.Contains(weekSecKey)) expandedAdminSections.Remove(weekSecKey);
                                else expandedAdminSections.Add(weekSecKey);
                                RefreshData();
                            });
                            bodyStack.Children.Add(weekHdr);

                            if (weekOpen)
                            {
                                int weekLim;
                                if (!adminChatLimits.TryGetValue(weekSecKey, out weekLim)) weekLim = 20;
                                int rendered = 0;
                                var weekDates = new List<DateTime>(aWeekByDay.Keys);
                                weekDates.Sort((a, b) => b.CompareTo(a));
                                foreach (var d in weekDates)
                                {
                                    if (rendered >= weekLim) break;
                                    string dayName = (d == todayD.AddDays(-1)) ? "دیروز" : PersianWeekdayShort(d.DayOfWeek);
                                    string jalaliDay = FormatJalaliDayShort(d);
                                    bodyStack.Children.Add(new TextBlock
                                    {
                                        Text = dayName + " · " + jalaliDay,
                                        FontSize = 11,
                                        FontWeight = FontWeights.SemiBold,
                                        Foreground = new SolidColorBrush(Color.FromRgb(122, 119, 143)),
                                        Margin = new Thickness(4, 6, 4, 4)
                                    });
                                    foreach (var c in aWeekByDay[d])
                                    {
                                        if (rendered >= weekLim) break;
                                        bodyStack.Children.Add(BuildConversationCard(c, cfg));
                                        rendered++;
                                    }
                                }
                                if (weekTotal > rendered)
                                {
                                    int rem = weekTotal - rendered;
                                    string capKey = weekSecKey;
                                    var btnMore = MakeLoadMoreButton("نمایش بیشتر (" + DataStore.FormatNumber(rem) + " گفتگوی دیگر)");
                                    btnMore.Click += delegate { adminChatLimits[capKey] = weekLim + 20; RefreshData(); };
                                    bodyStack.Children.Add(btnMore);
                                }
                            }
                        }

                        if (aOlderByDay.Count > 0)
                        {
                            int olderTotal = 0;
                            foreach (var kv in aOlderByDay) olderTotal += kv.Value.Count;
                            string olderSecKey = uKey + ":older";
                            bool olderOpen = expandedAdminSections.Contains(olderSecKey);
                            var olderHdr = BuildCollapsibleSubHeader("قدیمی‌تر (تا ۳۰ روز)", olderTotal, olderOpen, delegate
                            {
                                if (expandedAdminSections.Contains(olderSecKey)) expandedAdminSections.Remove(olderSecKey);
                                else expandedAdminSections.Add(olderSecKey);
                                RefreshData();
                            });
                            bodyStack.Children.Add(olderHdr);

                            if (olderOpen)
                            {
                                int olderLim;
                                if (!adminChatLimits.TryGetValue(olderSecKey, out olderLim)) olderLim = 20;
                                int rendered = 0;
                                var olderDates = new List<DateTime>(aOlderByDay.Keys);
                                olderDates.Sort((a, b) => b.CompareTo(a));
                                foreach (var d in olderDates)
                                {
                                    if (rendered >= olderLim) break;
                                    string dayName = PersianWeekdayShort(d.DayOfWeek);
                                    string jalaliDay = FormatJalaliDayShort(d);
                                    bodyStack.Children.Add(new TextBlock
                                    {
                                        Text = dayName + " · " + jalaliDay,
                                        FontSize = 11,
                                        FontWeight = FontWeights.SemiBold,
                                        Foreground = new SolidColorBrush(Color.FromRgb(122, 119, 143)),
                                        Margin = new Thickness(4, 6, 4, 4)
                                    });
                                    foreach (var c in aOlderByDay[d])
                                    {
                                        if (rendered >= olderLim) break;
                                        bodyStack.Children.Add(BuildConversationCard(c, cfg));
                                        rendered++;
                                    }
                                }
                                if (olderTotal > rendered)
                                {
                                    int rem = olderTotal - rendered;
                                    string capKey = olderSecKey;
                                    var btnMore = MakeLoadMoreButton("نمایش بیشتر (" + DataStore.FormatNumber(rem) + " گفتگوی دیگر)");
                                    btnMore.Click += delegate { adminChatLimits[capKey] = olderLim + 20; RefreshData(); };
                                    bodyStack.Children.Add(btnMore);
                                }
                            }
                        }
                    }
                    body.Child = bodyStack;
                    outer.Children.Add(body);
                }

                wrapper.Child = outer;
                adminUsersList.Children.Add(wrapper);
            }
        }

        void ExportTeamCsv()
        {
            try
            {
                var cfg = DataStore.LoadConfig();
                var team = !string.IsNullOrWhiteSpace(cfg.syncUrl) ? DataStore.LoadCachedTeamSummary() : null;
                var chats = (team != null && team.Conversations.Count > 0) ? team.Conversations : DataStore.LoadLocalConversations(cfg);

                var sb = new StringBuilder();
                sb.AppendLine("UserName,MachineId,AccountEmail,ChatTitle,Model,IsHeavy,Tokens,BurnTokens,SizeKB,Steps,UpdatedAt");
                foreach (var c in chats)
                {
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "\"{0}\",\"{1}\",\"{2}\",\"{3}\",\"{4}\",{5},{6},{7},{8},{9},\"{10}\"",
                        CsvEsc(c.UserName), CsvEsc(c.MachineId), CsvEsc(c.AccountEmail),
                        CsvEsc(c.ChatTitle), CsvEsc(c.LastModel), c.IsHeavy ? "1" : "0",
                        c.LastTokens, c.EffectiveTokens, (long)Math.Round(c.LastSeenSize / 1024.0), c.Steps,
                        c.UpdatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
                }
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string fileName = "quota-guard-team-" + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture) + ".csv";
                string outPath = System.IO.Path.Combine(desktop, fileName);
                File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(true));
                ShowFooterStatus("گزارش CSV روی دسکتاپ ذخیره شد ✓");
            }
            catch
            {
                ShowFooterStatus("خطا در ذخیره فایل CSV");
            }
        }

        static string CsvEsc(string s) { return (s ?? "").Replace("\"", "\"\""); }

        void ApplyPreset(string preset)
        {
            var cfg = DataStore.LoadConfig();
            if (preset == "calm")
            {
                cfg.warnTokens = 500000;
                cfg.stopTokens = 950000;
                cfg.warnSizeKB = 3072;
                cfg.stopSizeKB = 6144;
                cfg.warnSteps = 320;
                cfg.browseLimit = 8;
                cfg.visionLimit = 6;
                cfg.strictMode = false;
            }
            else if (preset == "saver")
            {
                cfg.warnTokens = 220000;
                cfg.stopTokens = 480000;
                cfg.warnSizeKB = 1536;
                cfg.stopSizeKB = 3072;
                cfg.warnSteps = 150;
                cfg.browseLimit = 4;
                cfg.visionLimit = 3;
                cfg.strictMode = true;
            }
            else
            {
                cfg.warnTokens = 350000;
                cfg.stopTokens = 700000;
                cfg.warnSizeKB = 2048;
                cfg.stopSizeKB = 4096;
                cfg.warnSteps = 220;
                cfg.browseLimit = 5;
                cfg.visionLimit = 4;
                cfg.strictMode = false;
            }
            DataStore.SaveConfig(cfg);
            settingsLoaded = false;
            RefreshData();
            string label = preset == "calm" ? "حداقلی" : preset == "saver" ? "سخت‌گیرانه" : "استاندارد";
            ShowSettingsMsg("حالت «" + label + "» فعال شد ✓");
        }

        void HighlightActivePreset(GuardConfig cfg)
        {
            bool isCalm = cfg.warnTokens >= 450000;
            bool isSaver = cfg.warnTokens <= 260000;
            bool isBalanced = !isCalm && !isSaver;
            StylePresetBtn(btnPresetCalm, isCalm);
            StylePresetBtn(btnPresetBalanced, isBalanced);
            StylePresetBtn(btnPresetSaver, isSaver);
        }

        static void StylePresetBtn(Button btn, bool active)
        {
            if (btn == null) return;
            btn.Background = new SolidColorBrush(active ? Color.FromRgb(244, 243, 253) : Color.FromRgb(248, 249, 252));
            btn.Foreground = new SolidColorBrush(active ? Color.FromRgb(66, 30, 117) : Color.FromRgb(28, 13, 49));
            btn.BorderBrush = new SolidColorBrush(active ? Color.FromRgb(185, 178, 242) : Color.FromRgb(216, 220, 240));
            btn.BorderThickness = new Thickness(active ? 1.5 : 1);
        }

        void RenderConversations(List<ConversationInfo> chats, GuardConfig cfg)
        {
            conversationsList.Children.Clear();
            DateTime today = DateTime.Now.Date;
            int daysSinceSaturday = ((int)today.DayOfWeek - (int)DayOfWeek.Saturday + 7) % 7;
            DateTime weekStart = today.AddDays(-daysSinceSaturday);

            var todayChats = new List<ConversationInfo>();
            var weekChats = new List<ConversationInfo>();

            foreach (var c in chats)
            {
                double cScale = DataStore.GetEffectiveThresholdScale(c.MachineId, cfg.strictMode);
                bool cCrit = c.LastTokens >= (long)Math.Round(cfg.stopTokens * cScale) || c.LastSeenSize >= (long)Math.Round(cfg.stopSizeKB * 1024L * cScale);
                bool cHigh = !cCrit && (c.LastTokens >= (long)Math.Round(cfg.warnTokens * cScale) || c.LastSeenSize >= (long)Math.Round(cfg.warnSizeKB * 1024L * cScale) || c.Steps >= Math.Max(1, (int)Math.Round(cfg.warnSteps * cScale)));
                bool matchStatus = selectedStatusFilter == "همه وضعیت‌ها" || cCrit || cHigh;
                if (!matchStatus) continue;

                DateTime cDate = c.UpdatedAt.ToLocalTime().Date;
                if (cDate == today)
                    todayChats.Add(c);
                else if (cDate >= weekStart && cDate < today)
                    weekChats.Add(c);
            }

            if (todayChats.Count == 0 && weekChats.Count == 0)
            {
                if (stickyCloseWeekWrap != null) stickyCloseWeekWrap.Visibility = Visibility.Collapsed;
                conversationsList.Children.Add(EmptyNotice("گفتگوی فعالی در هفته جاری (از شنبه تا امروز) با این فیلتر ثبت نشده است."));
                return;
            }

            conversationsList.Children.Add(BuildSectionHeader("امروز", todayChats.Count));
            if (todayChats.Count == 0)
            {
                conversationsList.Children.Add(EmptyNotice("امروز هنوز گفتگویی ثبت نشده است."));
            }
            else
            {
                int showToday = Math.Min(todayChats.Count, todayChatLimit);
                for (int i = 0; i < showToday; i++)
                    conversationsList.Children.Add(BuildConversationCard(todayChats[i], cfg));
                if (todayChats.Count > showToday)
                {
                    int rem = todayChats.Count - showToday;
                    var btnMoreToday = MakeLoadMoreButton("نمایش بیشتر (" + DataStore.FormatNumber(rem) + " گفتگوی دیگر)");
                    btnMoreToday.Click += delegate
                    {
                        todayChatLimit += 25;
                        RefreshData();
                    };
                    conversationsList.Children.Add(btnMoreToday);
                }
            }

            weekSectionStart = null;
            weekSectionEnd = null;
            weekDayMarkers.Clear();

            if (daysSinceSaturday > 0 && weekChats.Count > 0)
            {
                string weekCountTxt = DataStore.FormatNumber(weekChats.Count);
                var accCard = new Border
                {
                    Background = Brushes.White,
                    BorderBrush = new SolidColorBrush(showWeekChats ? Color.FromRgb(216, 220, 240) : Color.FromRgb(230, 232, 242)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(14),
                    Margin = new Thickness(0, 24, 0, 14)
                };
                var accStack = new StackPanel();

                var hdrBorder = new Border
                {
                    Background = new SolidColorBrush(showWeekChats ? Color.FromRgb(249, 249, 253) : Colors.White),
                    CornerRadius = showWeekChats ? new CornerRadius(13, 13, 0, 0) : new CornerRadius(13),
                    Padding = new Thickness(18, 13, 18, 13),
                    Cursor = Cursors.Hand
                };
                if (showWeekChats)
                {
                    hdrBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(236, 238, 245));
                    hdrBorder.BorderThickness = new Thickness(0, 0, 0, 1);
                }

                var hdrGrid = new Grid();
                hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var hdrLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                hdrLeft.Children.Add(new TextBlock
                {
                    Text = "هفته اخیر",
                    FontSize = 12.5,
                    FontWeight = FontWeights.Medium,
                    Foreground = new SolidColorBrush(Color.FromRgb(45, 40, 66)),
                    VerticalAlignment = VerticalAlignment.Center
                });
                hdrLeft.Children.Add(new TextBlock
                {
                    Text = "·  " + weekCountTxt,
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromRgb(148, 145, 168)),
                    Margin = new Thickness(7, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                Grid.SetColumn(hdrLeft, 0);
                hdrGrid.Children.Add(hdrLeft);

                var chevronPill = new Border
                {
                    Background = new SolidColorBrush(showWeekChats ? Color.FromRgb(244, 243, 253) : Color.FromRgb(246, 247, 251)),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 4, 10, 4),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = showWeekChats ? "بستن  ▴" : "مشاهده  ▾",
                        FontSize = 11,
                        FontWeight = FontWeights.Medium,
                        Foreground = new SolidColorBrush(showWeekChats ? Color.FromRgb(66, 30, 117) : Color.FromRgb(94, 91, 117))
                    }
                };
                Grid.SetColumn(chevronPill, 1);
                hdrGrid.Children.Add(chevronPill);
                hdrBorder.Child = hdrGrid;
                hdrBorder.MouseLeftButtonUp += delegate
                {
                    showWeekChats = !showWeekChats;
                    RefreshData();
                };
                accStack.Children.Add(hdrBorder);

                if (showWeekChats)
                {
                    var bodyPanel = new StackPanel { Margin = new Thickness(18, 12, 18, 14) };
                    var byDay = new Dictionary<DateTime, List<ConversationInfo>>();
                    var dayOrder = new List<DateTime>();
                    foreach (var c in weekChats)
                    {
                        DateTime d = c.UpdatedAt.ToLocalTime().Date;
                        if (!byDay.ContainsKey(d))
                        {
                            byDay[d] = new List<ConversationInfo>();
                            dayOrder.Add(d);
                        }
                        byDay[d].Add(c);
                    }

                    int renderedWeek = 0;
                    for (int di = 0; di < dayOrder.Count; di++)
                    {
                        if (renderedWeek >= weekChatLimit) break;
                        DateTime d = dayOrder[di];
                        var list = byDay[d];
                        string dayName = (d == today.AddDays(-1)) ? "دیروز" : PersianWeekdayShort(d.DayOfWeek);
                        string jalaliDay = FormatJalaliDayShort(d);
                        string dayLabel = dayName + "  ·  " + jalaliDay;

                        if (di > 0)
                        {
                            bodyPanel.Children.Add(new Border
                            {
                                Height = 1,
                                Background = new SolidColorBrush(Color.FromRgb(234, 236, 244)),
                                Margin = new Thickness(0, 26, 0, 18)
                            });
                        }

                        var dayBar = new Border
                        {
                            Background = new SolidColorBrush(Color.FromRgb(246, 247, 252)),
                            CornerRadius = new CornerRadius(8),
                            Padding = new Thickness(12, 6, 12, 6),
                            Margin = new Thickness(0, di == 0 ? 4 : 0, 0, 12)
                        };
                        var dayGrid = new Grid();
                        dayGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                        dayGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                        var dayTitle = new TextBlock
                        {
                            Text = dayLabel,
                            FontSize = 11.5,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = new SolidColorBrush(Color.FromRgb(74, 71, 92)),
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        var dayCount = new TextBlock
                        {
                            Text = DataStore.FormatNumber(list.Count) + " گفتگو",
                            FontSize = 10.5,
                            Foreground = new SolidColorBrush(Color.FromRgb(132, 129, 152)),
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        Grid.SetColumn(dayTitle, 0);
                        Grid.SetColumn(dayCount, 1);
                        dayGrid.Children.Add(dayTitle);
                        dayGrid.Children.Add(dayCount);
                        dayBar.Child = dayGrid;

                        bodyPanel.Children.Add(dayBar);
                        weekDayMarkers.Add(new KeyValuePair<string, FrameworkElement>(dayLabel, dayBar));

                        for (int ci = 0; ci < list.Count; ci++)
                        {
                            if (renderedWeek >= weekChatLimit) break;
                            bodyPanel.Children.Add(BuildWeekChatRow(list[ci], cfg, ci == list.Count - 1));
                            renderedWeek++;
                        }
                    }
                    if (weekChats.Count > renderedWeek)
                    {
                        int remW = weekChats.Count - renderedWeek;
                        var btnMoreWeek = MakeLoadMoreButton("نمایش بیشتر (" + DataStore.FormatNumber(remW) + " گفتگوی دیگر)");
                        btnMoreWeek.Click += delegate
                        {
                            weekChatLimit += 25;
                            RefreshData();
                        };
                        bodyPanel.Children.Add(btnMoreWeek);
                    }
                    accStack.Children.Add(bodyPanel);
                }

                accCard.Child = accStack;
                conversationsList.Children.Add(accCard);
                weekSectionStart = accCard;
                weekSectionEnd = accCard;

                Dispatcher.BeginInvoke(new Action(UpdateStickyWeekHeader), System.Windows.Threading.DispatcherPriority.Loaded);
            }
            else
            {
                if (stickyCloseWeekWrap != null) stickyCloseWeekWrap.Visibility = Visibility.Collapsed;
            }
        }

        void CollapseWeekAccordion()
        {
            showWeekChats = false;
            if (stickyCloseWeekWrap != null) stickyCloseWeekWrap.Visibility = Visibility.Collapsed;
            RefreshData();
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (overviewScroll == null || weekSectionStart == null || !weekSectionStart.IsLoaded) return;
                try
                {
                    Point p = weekSectionStart.TranslatePoint(new Point(0, 0), overviewScroll);
                    double target = Math.Max(0, Math.Min(overviewScroll.ScrollableHeight, overviewScroll.VerticalOffset + p.Y - 14));
                    if (smoothScrollTimer != null)
                    {
                        smoothScrollTarget = target;
                        smoothScrollActive = true;
                        if (!smoothScrollTimer.IsEnabled) smoothScrollTimer.Start();
                    }
                    else
                    {
                        overviewScroll.ScrollToVerticalOffset(target);
                    }
                }
                catch { }
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        void UpdateStickyWeekHeader()
        {
            if (stickyCloseWeekWrap == null || overviewScroll == null) return;
            if (!showWeekChats || weekSectionStart == null || !weekSectionStart.IsLoaded || weekSectionEnd == null || !weekSectionEnd.IsLoaded)
            {
                stickyCloseWeekWrap.Visibility = Visibility.Collapsed;
                return;
            }
            try
            {
                Point pStart = weekSectionStart.TranslatePoint(new Point(0, 0), overviewScroll);
                Point pEnd = weekSectionEnd.TranslatePoint(new Point(0, 0), overviewScroll);
                bool showSticky = pStart.Y < -4 && (pEnd.Y + weekSectionEnd.ActualHeight) > 52;
                stickyCloseWeekWrap.Visibility = showSticky ? Visibility.Visible : Visibility.Collapsed;

                if (showSticky && stickyWeekDayPill != null && stickyWeekDayText != null)
                {
                    string activeDay = "";
                    for (int i = 0; i < weekDayMarkers.Count; i++)
                    {
                        var marker = weekDayMarkers[i];
                        if (!marker.Value.IsLoaded) continue;
                        Point mp = marker.Value.TranslatePoint(new Point(0, 0), overviewScroll);
                        if (mp.Y <= 56)
                            activeDay = marker.Key;
                        else
                            break;
                    }
                    if (string.IsNullOrEmpty(activeDay) && weekDayMarkers.Count > 0)
                        activeDay = weekDayMarkers[0].Key;

                    stickyWeekDayText.Text = activeDay;
                    stickyWeekDayPill.Visibility = string.IsNullOrEmpty(activeDay) ? Visibility.Collapsed : Visibility.Visible;
                }
            }
            catch
            {
                stickyCloseWeekWrap.Visibility = Visibility.Collapsed;
            }
        }

        static string FormatJalaliDayShort(DateTime d)
        {
            try
            {
                var pc = new System.Globalization.PersianCalendar();
                int m = pc.GetMonth(d);
                int day = pc.GetDayOfMonth(d);
                string[] months = { "", "فروردین", "اردیبهشت", "خرداد", "تیر", "مرداد", "شهریور", "مهر", "آبان", "آذر", "دی", "بهمن", "اسفند" };
                return DataStore.FormatNumber(day) + " " + months[m];
            }
            catch { return ""; }
        }

        static Grid BuildSectionHeader(string title, int count)
        {
            var g = new Grid { Margin = new Thickness(2, 6, 2, 12) };
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(Color.FromRgb(100, 97, 122)),
                VerticalAlignment = VerticalAlignment.Center
            });
            sp.Children.Add(new TextBlock
            {
                Text = "·  " + DataStore.FormatNumber(count),
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 145, 168)),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            g.Children.Add(sp);
            return g;
        }

        static string FormatConversationTime(DateTimeOffset dt)
        {
            var local = dt.ToLocalTime();
            DateTime today = DateTime.Now.Date;
            if (local.Date == today)
            {
                double mins = (DateTimeOffset.Now - dt).TotalMinutes;
                if (mins < 2) return "هم‌اکنون";
                if (mins < 60) return DataStore.FormatNumber((int)Math.Round(mins)) + " دقیقه پیش";
                return local.ToString("HH:mm", CultureInfo.InvariantCulture);
            }
            if (local.Date == today.AddDays(-1))
                return "دیروز " + local.ToString("HH:mm", CultureInfo.InvariantCulture);
            return PersianWeekdayShort(local.DayOfWeek) + " " + local.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        Border BuildWeekChatRow(ConversationInfo c, GuardConfig cfg, bool isLast)
        {
            double cScale = DataStore.GetEffectiveThresholdScale(c.MachineId, cfg.strictMode);
            long wTok = (long)Math.Round(cfg.warnTokens * cScale);
            long sTok = (long)Math.Round(cfg.stopTokens * cScale);
            long wBytes = (long)Math.Round(cfg.warnSizeKB * 1024L * cScale);
            long sBytes = (long)Math.Round(cfg.stopSizeKB * 1024L * cScale);
            int wSteps = Math.Max(1, (int)Math.Round(cfg.warnSteps * cScale));
            bool isCrit = c.LastTokens >= sTok || c.LastSeenSize >= sBytes;
            bool isHigh = !isCrit && (c.LastTokens >= wTok || c.LastSeenSize >= wBytes || c.Steps >= wSteps);
            bool isMid = !isCrit && !isHigh && (c.LastTokens >= (long)(wTok * 0.65) || c.LastSeenSize >= (long)(wBytes * 0.65) || c.Steps >= (int)(wSteps * 0.65));
            Color dotClr = isCrit ? Color.FromRgb(220, 38, 38) : isHigh ? Color.FromRgb(217, 119, 6) : isMid ? Color.FromRgb(99, 102, 241) : Color.FromRgb(16, 185, 129);

            var row = new Border
            {
                Background = Brushes.Transparent,
                BorderBrush = new SolidColorBrush(Color.FromRgb(241, 242, 248)),
                BorderThickness = isLast ? new Thickness(0) : new Thickness(0, 0, 0, 1),
                Padding = new Thickness(8, 13, 8, 13),
                CornerRadius = new CornerRadius(8)
            };
            row.MouseEnter += delegate { row.Background = new SolidColorBrush(Color.FromRgb(249, 250, 254)); };
            row.MouseLeave += delegate { row.Background = Brushes.Transparent; };

            var stack = new StackPanel();
            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titlePanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titlePanel.Children.Add(new Ellipse
            {
                Width = 6.5,
                Height = 6.5,
                Fill = new SolidColorBrush(dotClr),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 8, 0)
            });

            string shortId = c.ConversationId.Length > 8 ? c.ConversationId.Substring(0, 8) : c.ConversationId;
            bool isClaudeChat = string.Equals(c.Client, "claude-code", StringComparison.OrdinalIgnoreCase);
            string chatTitle = !string.IsNullOrWhiteSpace(c.ChatTitle) ? c.ChatTitle : ((isClaudeChat ? "Claude " : "گفتگوی ") + shortId);
            titlePanel.Children.Add(new TextBlock
            {
                Text = chatTitle,
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(Color.FromRgb(50, 45, 72)),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 300,
                ToolTip = c.ConversationId
            });

            if (isClaudeChat)
            {
                titlePanel.Children.Add(new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(255, 247, 237)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(253, 186, 116)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(5, 1, 5, 1),
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = "Claude", FontSize = 9, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(194, 65, 12)), FlowDirection = FlowDirection.LeftToRight }
                });
            }
            if (c.IsIde)
            {
                titlePanel.Children.Add(new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(238, 242, 255)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(199, 210, 254)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(5, 1, 5, 1),
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = "IDE", FontSize = 9, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(67, 56, 202)), FlowDirection = FlowDirection.LeftToRight }
                });
            }
            if (!string.IsNullOrWhiteSpace(c.LastModel))
            {
                titlePanel.Children.Add(new TextBlock
                {
                    Text = c.LastModel,
                    FontSize = 10.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(148, 145, 168)),
                    Margin = new Thickness(8, 1, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    FlowDirection = FlowDirection.LeftToRight
                });
            }
            Grid.SetColumn(titlePanel, 0);
            top.Children.Add(titlePanel);

            var timeTxt = new TextBlock
            {
                Text = FormatConversationTime(c.UpdatedAt),
                ToolTip = DataStore.FormatJalaliDateTime(c.UpdatedAt),
                FontSize = 10.5,
                Foreground = new SolidColorBrush(Color.FromRgb(152, 149, 172)),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(timeTxt, 1);
            top.Children.Add(timeTxt);
            stack.Children.Add(top);

            var metaParts = new List<string>();
            if (c.EffectiveTokens > 0) metaParts.Add(DataStore.FormatTokensCompact(c.EffectiveTokens));
            if (c.Steps > 0) metaParts.Add(DataStore.FormatNumber(c.Steps) + " مرحله");
            if (c.IsHeavy) metaParts.Add("مدل سنگین");
            if (c.Steps >= cfg.warnSteps) metaParts.Add("چت طولانی");
            if (c.BrowseCount >= cfg.browseLimit) metaParts.Add("جست‌وجوی زیاد");
            if (c.VisionCount >= cfg.visionLimit) metaParts.Add("تصاویر متعدد");
            if (c.CmdCount >= 20) metaParts.Add("اجرای زیاد ترمینال");
            if (c.SubagentCount >= 2) metaParts.Add("چند ساب‌ایجنت");
            if (c.CacheCreateTokens >= 150000L) metaParts.Add("کش‌سازی مکرر");

            if (metaParts.Count > 0)
            {
                stack.Children.Add(new TextBlock
                {
                    Margin = new Thickness(15, 5, 0, 0),
                    FontSize = 10.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(140, 137, 160)),
                    Text = string.Join(" · ", metaParts.ToArray()),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }

            row.Child = stack;
            return row;
        }

        Border BuildConversationCard(ConversationInfo c, GuardConfig cfg)
        {
            double cScale = DataStore.GetEffectiveThresholdScale(c.MachineId, cfg.strictMode);
            long wTok = (long)Math.Round(cfg.warnTokens * cScale);
            long sTok = (long)Math.Round(cfg.stopTokens * cScale);
            long wBytes = (long)Math.Round(cfg.warnSizeKB * 1024L * cScale);
            long sBytes = (long)Math.Round(cfg.stopSizeKB * 1024L * cScale);
            int wSteps = Math.Max(1, (int)Math.Round(cfg.warnSteps * cScale));
            bool isCrit = c.LastTokens >= sTok || c.LastSeenSize >= sBytes;
            bool isHigh = !isCrit && (c.LastTokens >= wTok || c.LastSeenSize >= wBytes || c.Steps >= wSteps);
            bool isMid = !isCrit && !isHigh && (c.LastTokens >= (long)(wTok * 0.65) || c.LastSeenSize >= (long)(wBytes * 0.65) || c.Steps >= (int)(wSteps * 0.65));

            string statusLabel = isCrit ? "بحرانی" : isHigh ? "مصرف بالا" : isMid ? "متوسط" : "عادی";
            Color dotClr = isCrit ? Color.FromRgb(220, 38, 38) : isHigh ? Color.FromRgb(217, 119, 6) : isMid ? Color.FromRgb(99, 102, 241) : Color.FromRgb(16, 185, 129);
            Color normalBorder = isCrit ? Color.FromRgb(252, 165, 165) : Color.FromRgb(236, 238, 245);
            Color hoverBorder = isCrit ? Color.FromRgb(248, 113, 113) : Color.FromRgb(199, 194, 232);

            var card = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(normalBorder),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(18, 14, 18, 13),
                Margin = new Thickness(0, 0, 0, 11)
            };
            Button btnMuteRef = null;
            bool mutedCard = c.MutedChat;
            card.MouseEnter += delegate
            {
                card.BorderBrush = new SolidColorBrush(hoverBorder);
                card.Background = new SolidColorBrush(Color.FromRgb(252, 252, 255));
                if (btnMuteRef != null) btnMuteRef.Opacity = 1.0;
            };
            card.MouseLeave += delegate
            {
                card.BorderBrush = new SolidColorBrush(normalBorder);
                card.Background = Brushes.White;
                if (btnMuteRef != null) btnMuteRef.Opacity = mutedCard ? 0.75 : 0.0;
            };
            var stack = new StackPanel();

            // Row 1: Status dot + Title + Model | Time + Subtle actions
            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titlePanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titlePanel.Children.Add(new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = new SolidColorBrush(dotClr),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 8, 0)
            });

            string shortId = c.ConversationId.Length > 8 ? c.ConversationId.Substring(0, 8) : c.ConversationId;
            bool isClaudeChat = string.Equals(c.Client, "claude-code", StringComparison.OrdinalIgnoreCase);
            string chatTitle = !string.IsNullOrWhiteSpace(c.ChatTitle) ? c.ChatTitle : ((isClaudeChat ? "Claude " : "گفتگوی ") + shortId);
            titlePanel.Children.Add(new TextBlock
            {
                Text = chatTitle,
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(Color.FromRgb(45, 40, 66)),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 285,
                ToolTip = c.ConversationId
            });

            if (isClaudeChat)
            {
                titlePanel.Children.Add(new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(255, 247, 237)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(253, 186, 116)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(5, 1, 5, 1),
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = "Claude",
                        FontSize = 9.5,
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(Color.FromRgb(194, 65, 12)),
                        FlowDirection = FlowDirection.LeftToRight
                    }
                });
            }

            if (c.IsIde)
            {
                titlePanel.Children.Add(new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(238, 242, 255)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(199, 210, 254)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(5, 1, 5, 1),
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = "IDE",
                        FontSize = 9.5,
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(Color.FromRgb(67, 56, 202)),
                        FlowDirection = FlowDirection.LeftToRight
                    }
                });
            }

            if (!string.IsNullOrWhiteSpace(c.LastModel))
            {
                titlePanel.Children.Add(new TextBlock
                {
                    Text = c.LastModel,
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromRgb(138, 135, 160)),
                    Margin = new Thickness(8, 1, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    FlowDirection = FlowDirection.LeftToRight
                });
            }
            if (c.MutedChat)
            {
                titlePanel.Children.Add(new TextBlock
                {
                    Text = "• بی‌صدا",
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                    Margin = new Thickness(6, 1, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            Grid.SetColumn(titlePanel, 0);
            top.Children.Add(titlePanel);

            var rightPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (!c.IsRemote && !string.IsNullOrWhiteSpace(c.FilePath))
            {
                var captured = c.FilePath;
                var isMutedNow = c.MutedChat;
                var iconColor = isMutedNow ? Color.FromRgb(100, 97, 122) : Color.FromRgb(94, 91, 117);
                // Speaker-mute / Speaker-on frozen vector icon + text
                var mutePath = new System.Windows.Shapes.Path
                {
                    Data = isMutedNow ? UnmuteIconGeometry : MuteIconGeometry,
                    Stroke = new SolidColorBrush(iconColor),
                    StrokeThickness = 1.6,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round,
                    Width = 12,
                    Height = 12,
                    Stretch = Stretch.Uniform,
                    VerticalAlignment = VerticalAlignment.Center,
                    FlowDirection = FlowDirection.LeftToRight
                };
                var muteBtnContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                muteBtnContent.Children.Add(mutePath);
                muteBtnContent.Children.Add(new TextBlock
                {
                    Text = isMutedNow ? "فعال" : "بی‌صدا",
                    FontSize = 10.5,
                    FontWeight = FontWeights.Medium,
                    Foreground = new SolidColorBrush(iconColor),
                    Margin = new Thickness(5, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                var btnMute = new Button
                {
                    Content = muteBtnContent,
                    ToolTip = isMutedNow ? "فعال کردن اعلان" : "بی‌صدا کردن گفتگو",
                    Cursor = Cursors.Hand,
                    Height = 24,
                    Padding = new Thickness(8, 0, 8, 0),
                    Margin = new Thickness(0, 0, 12, 0),
                    Background = new SolidColorBrush(isMutedNow ? Color.FromRgb(241, 245, 249) : Color.FromRgb(245, 244, 252)),
                    BorderThickness = new Thickness(0),
                    Opacity = isMutedNow ? 0.85 : 0.0,
                    VerticalAlignment = VerticalAlignment.Center
                };
                btnMuteRef = btnMute;
                btnMute.Click += delegate
                {
                    DataStore.SetConversationMuted(captured, !isMutedNow);
                    RefreshData();
                    ShowFooterStatus(!isMutedNow ? "بی‌صدا شد" : "دوباره فعال شد");
                };
                rightPanel.Children.Add(btnMute);
            }

            rightPanel.Children.Add(new TextBlock
            {
                Text = FormatConversationTime(c.UpdatedAt),
                ToolTip = DataStore.FormatJalaliDateTime(c.UpdatedAt),
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 145, 168)),
                VerticalAlignment = VerticalAlignment.Center
            });
            Grid.SetColumn(rightPanel, 1);
            top.Children.Add(rightPanel);
            stack.Children.Add(top);

            // Row 2: Calm single-line metadata + subtle 2.5px bar
            var metaParts = new List<string>();
            if (isCrit || isHigh) metaParts.Add(statusLabel);
            if (c.EffectiveTokens > 0) metaParts.Add(DataStore.FormatTokensCompact(c.EffectiveTokens));
            if (c.Steps > 0) metaParts.Add(DataStore.FormatNumber(c.Steps) + " مرحله");
            if (c.IsHeavy) metaParts.Add("مدل سنگین");
            if (c.Steps >= cfg.warnSteps) metaParts.Add("چت طولانی");
            if (c.BrowseCount >= cfg.browseLimit) metaParts.Add("جست‌وجوی زیاد");
            if (c.VisionCount >= cfg.visionLimit) metaParts.Add("تصاویر متعدد");
            if (c.CmdCount >= 20) metaParts.Add("اجرای زیاد ترمینال");
            if (c.SubagentCount >= 2) metaParts.Add("چند ساب‌ایجنت");
            if (c.CacheCreateTokens >= 150000L) metaParts.Add("کش‌سازی مکرر");
            if (metaParts.Count == 0) metaParts.Add(statusLabel);

            stack.Children.Add(new TextBlock
            {
                Margin = new Thickness(18, 7, 0, 10),
                FontSize = 11,
                Foreground = new SolidColorBrush(isCrit ? Color.FromRgb(185, 28, 28) : isHigh ? Color.FromRgb(180, 83, 9) : Color.FromRgb(132, 129, 152)),
                Text = string.Join(" · ", metaParts.ToArray()),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            double tokR = cfg.stopTokens > 0 ? Math.Min(1.0, (double)c.LastTokens / cfg.stopTokens) : 0;
            double sizeR = cfg.stopSizeKB > 0 ? Math.Min(1.0, (double)c.LastSeenSize / (cfg.stopSizeKB * 1024.0)) : 0;
            double ratio = Math.Max(0.04, Math.Max(tokR, sizeR));
            var barTrack = new Grid { Height = 2.5 };
            barTrack.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
            barTrack.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, 1.0 - ratio), GridUnitType.Star) });
            var barBg = new Border { Background = new SolidColorBrush(Color.FromRgb(243, 244, 249)), CornerRadius = new CornerRadius(2) };
            Grid.SetColumnSpan(barBg, 2);
            var barFill = new Border { Background = new SolidColorBrush(dotClr), CornerRadius = new CornerRadius(2) };
            Grid.SetColumn(barFill, 0);
            barTrack.Children.Add(barBg);
            barTrack.Children.Add(barFill);
            stack.Children.Add(barTrack);

            card.Child = stack;
            return card;
        }

        static Button MakeLoadMoreButton(string text)
        {
            return new Button
            {
                Content = text,
                Cursor = Cursors.Hand,
                Height = 34,
                Margin = new Thickness(0, 4, 0, 12),
                Padding = new Thickness(16, 0, 16, 0),
                Background = new SolidColorBrush(Color.FromRgb(245, 244, 252)),
                Foreground = new SolidColorBrush(Color.FromRgb(66, 30, 117)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(220, 218, 242)),
                BorderThickness = new Thickness(1),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center
            };
        }

        static Border BuildCollapsibleSubHeader(string title, int count, bool isOpen, Action onToggle)
        {
            var hdr = new Border
            {
                Background = new SolidColorBrush(isOpen ? Color.FromRgb(244, 243, 253) : Color.FromRgb(255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(230, 232, 242)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 10, 0, 8),
                Cursor = Cursors.Hand
            };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(45, 40, 66)),
                VerticalAlignment = VerticalAlignment.Center
            });
            left.Children.Add(new TextBlock
            {
                Text = " · " + DataStore.FormatNumber(count),
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(138, 135, 160)),
                VerticalAlignment = VerticalAlignment.Center
            });
            Grid.SetColumn(left, 0);
            g.Children.Add(left);

            var pill = new TextBlock
            {
                Text = isOpen ? "بستن ▴" : "مشاهده ▾",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(66, 30, 117)),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(pill, 1);
            g.Children.Add(pill);

            hdr.Child = g;
            hdr.MouseLeftButtonUp += delegate { if (onToggle != null) onToggle(); };
            return hdr;
        }

        static Border MakeCardChip(string text, Color bg, Color fg)
        {
            return new Border
            {
                Background = new SolidColorBrush(bg),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 5, 3),
                Child = new TextBlock
                {
                    Text = text,
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(fg)
                }
            };
        }

        static Button MakeMinimalLink(string text, Color fg)
        {
            return new Button
            {
                Content = text,
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                Foreground = new SolidColorBrush(fg),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(4, 1, 4, 1),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        void LoadSettingsToForm(GuardConfig cfg)
        {
            txtUserName.Text = cfg.userName ?? "";
            txtMachineId.Text = string.IsNullOrWhiteSpace(cfg.machineId) ? Environment.MachineName : cfg.machineId;
            txtWorkEmail.Text = "";
            var workList = DataStore.ParseAccountList(cfg.workEmail);
            RenderAccountChips(workEmailChipsPanel, workList, RemoveWorkEmail, ThemeEngine.Detect(), cfg.adminUnlocked);
            RenderEmailSuggestions(workEmailSuggestPanel, workList, cfg, AddSuggestedWorkEmail, ThemeEngine.Detect());
            txtSyncUrl.Text = cfg.syncUrl ?? "";
            chkStrictMode.IsChecked = cfg.strictMode;
            chkShowPopups.IsChecked = cfg.showPopups;
            chkWarnHeavy.IsChecked = cfg.warnHeavyModel;
            chkWarnSwitch.IsChecked = cfg.warnModelSwitch;
            chkWarnOrch.IsChecked = cfg.warnOrchestrator;
            chkAdminNotifyOthers.IsChecked = cfg.adminNotifyOthers;
            txtNewAdminKey.Password = "";

            txtWarnTokens.Text = cfg.warnTokens.ToString(CultureInfo.InvariantCulture);
            txtStopTokens.Text = cfg.stopTokens.ToString(CultureInfo.InvariantCulture);
            txtWarnSizeKB.Text = cfg.warnSizeKB.ToString(CultureInfo.InvariantCulture);
            txtStopSizeKB.Text = cfg.stopSizeKB.ToString(CultureInfo.InvariantCulture);
            txtWarnSteps.Text = cfg.warnSteps.ToString(CultureInfo.InvariantCulture);
            txtBrowseLimit.Text = cfg.browseLimit.ToString(CultureInfo.InvariantCulture);
            txtHeavySearchKB.Text = cfg.heavySearchKB.ToString(CultureInfo.InvariantCulture);
            txtVisionLimit.Text = cfg.visionLimit.ToString(CultureInfo.InvariantCulture);
            txtBigOutputKB.Text = cfg.bigOutputKB.ToString(CultureInfo.InvariantCulture);
            txtPasteChars.Text = cfg.pasteChars.ToString(CultureInfo.InvariantCulture);
            if (txtDailyBudget != null) txtDailyBudget.Text = cfg.dailyBudgetTokens.ToString(CultureInfo.InvariantCulture);
            UpdateClaudeSettingsUI();
        }

        static void UpdateToggleSwitch(Border track, TranslateTransform knobTrans, bool isOn, Color onColor, Color offColor, bool animate)
        {
            if (track == null || knobTrans == null) return;
            double targetX = isOn ? 14.0 : 0.0;
            Color targetColor = isOn ? onColor : offColor;

            if (!animate)
            {
                knobTrans.BeginAnimation(TranslateTransform.XProperty, null);
                knobTrans.X = targetX;
                track.Background = new SolidColorBrush(targetColor);
                return;
            }

            var anim = new System.Windows.Media.Animation.DoubleAnimation
            {
                To = targetX,
                Duration = TimeSpan.FromMilliseconds(160),
                EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
            };
            knobTrans.BeginAnimation(TranslateTransform.XProperty, anim);

            var brush = track.Background as SolidColorBrush;
            if (brush == null || brush.IsFrozen)
            {
                brush = new SolidColorBrush(isOn ? offColor : onColor);
                track.Background = brush;
            }
            var cAnim = new System.Windows.Media.Animation.ColorAnimation
            {
                To = targetColor,
                Duration = TimeSpan.FromMilliseconds(160)
            };
            brush.BeginAnimation(SolidColorBrush.ColorProperty, cAnim);
        }

        static void StyleAiPill(Button btn, bool active)
        {
            if (btn == null) return;
            btn.Background = new SolidColorBrush(active ? Color.FromRgb(66, 30, 117) : Color.FromRgb(244, 245, 250));
            btn.Foreground = new SolidColorBrush(active ? Colors.White : Color.FromRgb(74, 71, 92));
        }

        void UpdateClaudeSettingsUI()
        {
            if (claudeHookStatusText == null) return;
            bool installed = DataStore.IsClaudeHookInstalled();
            claudeHookStatusText.Text = installed ? "وضعیت: متصل به Claude Code (~/.claude/settings.json) ✓" : "وضعیت: متصل نیست";
            claudeHookStatusText.Foreground = new SolidColorBrush(installed ? Color.FromRgb(5, 150, 105) : Color.FromRgb(100, 97, 122));
            if (overviewScroll != null)
            {
                smoothScrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
                smoothScrollTimer.Tick += delegate
                {
                    double cur = overviewScroll.VerticalOffset;
                    double diff = smoothScrollTarget - cur;
                    if (Math.Abs(diff) < 0.6)
                    {
                        overviewScroll.ScrollToVerticalOffset(smoothScrollTarget);
                        smoothScrollActive = false;
                        smoothScrollTimer.Stop();
                    }
                    else
                    {
                        overviewScroll.ScrollToVerticalOffset(cur + diff * 0.24);
                    }
                };
                overviewScroll.ScrollChanged += delegate { UpdateStickyWeekHeader(); };
                overviewScroll.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs we)
                {
                    we.Handled = true;
                    if (!smoothScrollActive) smoothScrollTarget = overviewScroll.VerticalOffset;
                    smoothScrollTarget = Math.Max(0, Math.Min(overviewScroll.ScrollableHeight, smoothScrollTarget - we.Delta * 0.85));
                    smoothScrollActive = true;
                    if (!smoothScrollTimer.IsEnabled) smoothScrollTimer.Start();
                };
            }

            if (stickyCloseWeekWrap != null)
            {
                stickyCloseWeekWrap.MouseLeftButtonUp += delegate { CollapseWeekAccordion(); };
            }
            if (btnCloseWeekSticky != null)
            {
                btnCloseWeekSticky.Click += delegate { CollapseWeekAccordion(); };
            }

            if (btnToggleClaudeHook != null)
                btnToggleClaudeHook.Content = installed ? "قطع اتصال هوک Claude Code" : "اتصال هوک Claude Code";
            if (claudeOptHintText != null)
                claudeOptHintText.Text = DataStore.GetClaudeOptimizationSummary();
        }

        void SaveSettingsFromForm()
        {
            var cfg = DataStore.LoadConfig();
            if (!string.IsNullOrWhiteSpace(txtUserName.Text)) cfg.userName = txtUserName.Text.Trim();
            if (!string.IsNullOrWhiteSpace(txtMachineId.Text)) cfg.machineId = txtMachineId.Text.Trim();
            var existingWork = DataStore.ParseAccountList(cfg.workEmail);
            var typedWork = DataStore.ParseAccountList(txtWorkEmail.Text ?? "");
            foreach (var tw in typedWork)
            {
                if (!existingWork.Contains(tw)) existingWork.Add(tw);
            }
            cfg.workEmail = DataStore.JoinAccountList(existingWork);
            txtWorkEmail.Text = "";
            RenderAccountChips(workEmailChipsPanel, existingWork, RemoveWorkEmail, ThemeEngine.Detect(), cfg.adminUnlocked);
            RenderEmailSuggestions(workEmailSuggestPanel, existingWork, cfg, AddSuggestedWorkEmail, ThemeEngine.Detect());
            if (cfg.adminUnlocked)
            {
                string su = (txtSyncUrl.Text ?? "").Trim();
                cfg.syncUrl = string.IsNullOrWhiteSpace(su) ? GuardConfig.DefaultSyncUrl : su;
            }
            else if (string.IsNullOrWhiteSpace(cfg.syncUrl))
            {
                cfg.syncUrl = GuardConfig.DefaultSyncUrl;
            }
            cfg.strictMode = chkStrictMode.IsChecked == true;
            cfg.showPopups = chkShowPopups.IsChecked == true;
            cfg.warnHeavyModel = chkWarnHeavy.IsChecked == true;
            cfg.warnModelSwitch = chkWarnSwitch.IsChecked == true;
            cfg.warnOrchestrator = chkWarnOrch.IsChecked == true;
            if (cfg.adminUnlocked)
            {
                cfg.adminNotifyOthers = chkAdminNotifyOthers.IsChecked == true;
                string newKey = (txtNewAdminKey.Password ?? "").Trim();
                if (newKey.Length >= 4) cfg.adminKey = newKey;
                txtNewAdminKey.Password = "";
            }

            cfg.warnTokens = ParseLong(txtWarnTokens.Text, cfg.warnTokens, 1000);
            cfg.stopTokens = ParseLong(txtStopTokens.Text, cfg.stopTokens, cfg.warnTokens + 1000);
            cfg.warnSizeKB = ParseLong(txtWarnSizeKB.Text, cfg.warnSizeKB, 64);
            cfg.stopSizeKB = ParseLong(txtStopSizeKB.Text, cfg.stopSizeKB, cfg.warnSizeKB + 64);
            cfg.warnSteps = (int)ParseLong(txtWarnSteps.Text, cfg.warnSteps, 5);
            cfg.browseLimit = (int)ParseLong(txtBrowseLimit.Text, cfg.browseLimit, 1);
            cfg.heavySearchKB = ParseLong(txtHeavySearchKB.Text, cfg.heavySearchKB, 1);
            cfg.visionLimit = (int)ParseLong(txtVisionLimit.Text, cfg.visionLimit, 1);
            cfg.bigOutputKB = ParseLong(txtBigOutputKB.Text, cfg.bigOutputKB, 32);
            cfg.pasteChars = (int)ParseLong(txtPasteChars.Text, cfg.pasteChars, 1000);
            if (txtDailyBudget != null) cfg.dailyBudgetTokens = ParseLong(txtDailyBudget.Text, cfg.dailyBudgetTokens, 0);

            DataStore.SaveConfig(cfg);
            settingsLoaded = false;
            RefreshData();
            ShowSettingsMsg("تنظیمات ذخیره شد ✓");
        }

        static long ParseLong(string raw, long fallback, long min)
        {
            long val;
            if (long.TryParse((raw ?? "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out val))
                return Math.Max(min, val);
            return fallback;
        }

        static Border EmptyNotice(string text)
        {
            return new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(230, 232, 242)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(24),
                Child = new TextBlock
                {
                    Text = text,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 13,
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 97, 122)),
                    HorizontalAlignment = HorizontalAlignment.Center
                }
            };
        }

        static ImageSource CreateWindowIcon()
        {
            try
            {
                string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
                using (var ico = System.Drawing.Icon.ExtractAssociatedIcon(exe))
                {
                    if (ico != null)
                    {
                        var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                            ico.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                        src.Freeze();
                        return src;
                    }
                }
            }
            catch { }

            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(54, 51, 78)), null, new Rect(1, 1, 30, 30), 9, 9);
                dc.DrawRoundedRectangle(Brushes.White, null, new Rect(10, 10, 4.2, 10.5), 2.1, 2.1);
                dc.DrawRoundedRectangle(Brushes.White, null, new Rect(17.8, 10, 4.2, 10.5), 2.1, 2.1);
            }
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        void AddOnboardEmailFromInput()
        {
            if (txtOnboardWorkEmail == null) return;
            var toAdd = DataStore.ParseAccountList(txtOnboardWorkEmail.Text ?? "");
            foreach (var item in toAdd)
            {
                if (!onboardEmails.Contains(item)) onboardEmails.Add(item);
            }
            txtOnboardWorkEmail.Text = "";
            var cfg = DataStore.LoadConfig();
            RenderAccountChips(onboardEmailChipsPanel, onboardEmails, RemoveOnboardEmail, ThemeEngine.Detect(), cfg.adminUnlocked);
            RefreshOnboardEmailSuggestions();
        }

        void AddActiveOnboardEmail()
        {
            string active = (DataStore.GetActiveAntigravityEmail() ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(active))
            {
                if (onboardError != null) onboardError.Text = "اکانت فعلی شناسایی نشد.";
                return;
            }
            if (onboardError != null) onboardError.Text = "";
            if (!onboardEmails.Contains(active)) onboardEmails.Add(active);
            var cfg = DataStore.LoadConfig();
            RenderAccountChips(onboardEmailChipsPanel, onboardEmails, RemoveOnboardEmail, ThemeEngine.Detect(), cfg.adminUnlocked);
            RefreshOnboardEmailSuggestions();
        }

        void RefreshOnboardEmailSuggestions()
        {
            var cfg = DataStore.LoadConfig();
            RenderEmailSuggestions(onboardEmailSuggestPanel, onboardEmails, cfg, delegate(string sug)
            {
                if (!onboardEmails.Contains(sug)) onboardEmails.Add(sug);
                RenderAccountChips(onboardEmailChipsPanel, onboardEmails, RemoveOnboardEmail, ThemeEngine.Detect(), cfg.adminUnlocked);
                RefreshOnboardEmailSuggestions();
            }, ThemeEngine.Detect());
        }

        void RemoveOnboardEmail(string email)
        {
            var cfg = DataStore.LoadConfig();
            if (!cfg.adminUnlocked) return;
            onboardEmails.RemoveAll(delegate(string x) { return string.Equals(x, email, StringComparison.OrdinalIgnoreCase); });
            RenderAccountChips(onboardEmailChipsPanel, onboardEmails, RemoveOnboardEmail, ThemeEngine.Detect(), cfg.adminUnlocked);
            RefreshOnboardEmailSuggestions();
        }

        void AddSuggestedWorkEmail(string email)
        {
            string clean = (email ?? "").Trim().ToLowerInvariant();
            if (clean.Length == 0) return;
            var cfg = DataStore.LoadConfig();
            var list = DataStore.ParseAccountList(cfg.workEmail);
            if (!list.Contains(clean))
            {
                list.Add(clean);
                cfg.workEmail = DataStore.JoinAccountList(list);
                DataStore.SaveConfig(cfg);
                CloudSync.NotifyEmailAddedAsync(clean);
            }
            RenderAccountChips(workEmailChipsPanel, list, RemoveWorkEmail, ThemeEngine.Detect(), cfg.adminUnlocked);
            RenderEmailSuggestions(workEmailSuggestPanel, list, cfg, AddSuggestedWorkEmail, ThemeEngine.Detect());
            RefreshData();
        }

        void AddWorkEmailFromInput()
        {
            if (txtWorkEmail == null) return;
            var toAdd = DataStore.ParseAccountList(txtWorkEmail.Text ?? "");
            if (toAdd.Count == 0) return;
            var cfg = DataStore.LoadConfig();
            var list = DataStore.ParseAccountList(cfg.workEmail);
            var newlyAdded = new List<string>();
            foreach (var item in toAdd)
            {
                if (!list.Contains(item)) { list.Add(item); newlyAdded.Add(item); }
            }
            txtWorkEmail.Text = "";
            if (newlyAdded.Count > 0)
            {
                cfg.workEmail = DataStore.JoinAccountList(list);
                DataStore.SaveConfig(cfg);
                foreach (var em in newlyAdded) CloudSync.NotifyEmailAddedAsync(em);
            }
            RenderAccountChips(workEmailChipsPanel, list, RemoveWorkEmail, ThemeEngine.Detect(), cfg.adminUnlocked);
            RenderEmailSuggestions(workEmailSuggestPanel, list, cfg, AddSuggestedWorkEmail, ThemeEngine.Detect());
            RefreshData();
        }

        void AddActiveWorkEmail()
        {
            string active = (DataStore.GetActiveAntigravityEmail() ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(active))
            {
                if (syncStatusMsg != null) syncStatusMsg.Text = "اکانت فعلی شناسایی نشد.";
                return;
            }
            AddSuggestedWorkEmail(active);
        }

        void RemoveWorkEmail(string email)
        {
            var cfg = DataStore.LoadConfig();
            if (!cfg.adminUnlocked) return;
            var list = DataStore.ParseAccountList(cfg.workEmail);
            list.RemoveAll(delegate(string x) { return string.Equals(x, email, StringComparison.OrdinalIgnoreCase); });
            cfg.workEmail = DataStore.JoinAccountList(list);
            DataStore.SaveConfig(cfg);
            RenderAccountChips(workEmailChipsPanel, list, RemoveWorkEmail, ThemeEngine.Detect(), cfg.adminUnlocked);
            RenderEmailSuggestions(workEmailSuggestPanel, list, cfg, AddSuggestedWorkEmail, ThemeEngine.Detect());
            RefreshData();
        }

        void AddAdminFilterEmailFromInput()
        {
            if (txtAdminFilterEmail == null) return;
            var toAdd = DataStore.ParseAccountList(txtAdminFilterEmail.Text ?? "");
            if (toAdd.Count == 0) return;
            var cfg = DataStore.LoadConfig();
            var list = DataStore.ParseAccountList(cfg.adminAccountsFilter);
            bool changed = false;
            foreach (var item in toAdd)
            {
                if (!list.Contains(item)) { list.Add(item); changed = true; }
            }
            txtAdminFilterEmail.Text = "";
            if (changed)
            {
                cfg.adminAccountsFilter = DataStore.JoinAccountList(list);
                DataStore.SaveConfig(cfg);
            }
            RefreshData();
        }

        void RemoveAdminFilterEmail(string email)
        {
            var cfg = DataStore.LoadConfig();
            var list = DataStore.ParseAccountList(cfg.adminAccountsFilter);
            list.RemoveAll(delegate(string x) { return string.Equals(x, email, StringComparison.OrdinalIgnoreCase); });
            cfg.adminAccountsFilter = DataStore.JoinAccountList(list);
            DataStore.SaveConfig(cfg);
            RefreshData();
        }

        void RenderEmailSuggestions(WrapPanel panel, List<string> existing, GuardConfig cfg, Action<string> onAdd, ThemePalette pal)
        {
            if (panel == null) return;
            panel.Children.Clear();
            var suggestions = DataStore.GetSuggestedEmails(cfg);
            var available = new List<string>();
            foreach (var s in suggestions)
            {
                bool already = false;
                if (existing != null)
                {
                    foreach (var ex in existing)
                        if (string.Equals(ex, s, StringComparison.OrdinalIgnoreCase)) { already = true; break; }
                }
                if (!already) available.Add(s);
            }
            if (available.Count == 0) return;

            var mutedFg = new SolidColorBrush(pal != null ? pal.TextMuted : Color.FromRgb(100, 97, 122));
            panel.Children.Add(new TextBlock
            {
                Text = "پیشنهاد از چت‌ها:",
                FontSize = 10.5,
                Foreground = mutedFg,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 4)
            });

            var chipBg = new SolidColorBrush(pal != null && pal.IsDark ? Color.FromRgb(38, 35, 58) : Color.FromRgb(248, 249, 252));
            var chipBd = new SolidColorBrush(pal != null && pal.IsDark ? Color.FromRgb(64, 59, 92) : Color.FromRgb(216, 220, 240));
            var chipFg = new SolidColorBrush(pal != null ? pal.Accent : Color.FromRgb(66, 30, 117));

            foreach (var s in available)
            {
                string captured = s;
                var btn = new Button
                {
                    Content = "+ " + captured,
                    Cursor = Cursors.Hand,
                    Background = chipBg,
                    BorderBrush = chipBd,
                    BorderThickness = new Thickness(1),
                    Foreground = chipFg,
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    FlowDirection = FlowDirection.LeftToRight,
                    Padding = new Thickness(8, 2, 8, 2),
                    Margin = new Thickness(0, 0, 5, 4)
                };
                btn.Click += delegate { if (onAdd != null) onAdd(captured); };
                panel.Children.Add(btn);
            }
        }

        void RenderAccountChips(WrapPanel panel, List<string> items, Action<string> onRemove, ThemePalette pal, bool allowRemove)
        {
            if (panel == null) return;
            panel.Children.Clear();
            if (items == null || items.Count == 0) return;

            var bg = new SolidColorBrush(pal != null && pal.IsDark ? Color.FromRgb(49, 41, 74) : Color.FromRgb(244, 243, 253));
            var bd = new SolidColorBrush(pal != null && pal.IsDark ? Color.FromRgb(78, 63, 118) : Color.FromRgb(223, 220, 249));
            var fg = new SolidColorBrush(pal != null ? pal.Accent : Color.FromRgb(66, 30, 117));

            foreach (var item in items)
            {
                string captured = item;
                var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                row.Children.Add(new TextBlock
                {
                    Text = captured,
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = fg,
                    FlowDirection = FlowDirection.LeftToRight,
                    VerticalAlignment = VerticalAlignment.Center
                });
                if (allowRemove)
                {
                    var removeBtn = new Button
                    {
                        Content = "×",
                        Cursor = Cursors.Hand,
                        Background = Brushes.Transparent,
                        BorderThickness = new Thickness(0),
                        Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28)),
                        FontSize = 13,
                        FontWeight = FontWeights.Bold,
                        Padding = new Thickness(6, 0, 2, 0),
                        Margin = new Thickness(2, -1, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        ToolTip = "حذف"
                    };
                    removeBtn.Click += delegate { if (onRemove != null) onRemove(captured); };
                    row.Children.Add(removeBtn);
                }

                panel.Children.Add(new Border
                {
                    Background = bg,
                    BorderBrush = bd,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(10, 3, allowRemove ? 6 : 10, 3),
                    Margin = new Thickness(0, 0, 6, 6),
                    Child = row
                });
            }
        }

        static Button MakeSmallButton(string text, Color bg, Color fg)
        {
            return new Button
            {
                Content = text,
                Cursor = Cursors.Hand,
                Background = new SolidColorBrush(bg),
                Foreground = new SolidColorBrush(fg),
                BorderBrush = new SolidColorBrush(Color.FromRgb(216, 220, 240)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(11, 4, 11, 4),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold
            };
        }
    }

    enum UpdateState
    {
        Idle,
        Checking,
        Available,
        Downloading,
        ReadyToInstall,
        Error
    }

    static class AppUpdater
    {
        public const string CurrentVersion = "2.6.2";
        public const string GitHubRepo = "mohammad-ahw/max";
        static string TempUpdateDir { get { return System.IO.Path.Combine(System.IO.Path.GetTempPath(), "QuotaGuardUpdate"); } }

        public static void CleanupStaleFiles()
        {
            try
            {
                // Clean up leftover temp update directory (downloaded zips, extracted files, updater script).
                if (Directory.Exists(TempUpdateDir))
                {
                    try { Directory.Delete(TempUpdateDir, true); } catch { }
                }

                // Clean up legacy update flags from earlier versions.
                foreach (string flag in new[] { "updated-to.flag", "pending-update.flag" })
                {
                    string p = System.IO.Path.Combine(DataStore.StateDir, flag);
                    if (File.Exists(p))
                    {
                        try { File.Delete(p); } catch { }
                    }
                }

                // Clean up any leftover staged binaries in the install directory.
                string installDir = System.IO.Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
                if (!string.IsNullOrEmpty(installDir))
                {
                    foreach (string name in new[] { "QuotaGuard.next.exe", "QuotaGuardHook.next.exe" })
                    {
                        string p = System.IO.Path.Combine(installDir, name);
                        if (File.Exists(p))
                        {
                            try { File.Delete(p); } catch { }
                        }
                    }
                }
            }
            catch { }
        }

        static readonly object Sync = new object();
        static UpdateState state = UpdateState.Idle;
        static string latestVersion = "";
        static string downloadUrl = "";
        static string fallbackDownloadUrl = "";
        static string downloadedZipPath = "";
        static int progressPercent = 0;
        static string errorMessage = "";
        static bool checkInFlight = false;

        public static UpdateState State { get { lock (Sync) return state; } }
        public static string LatestVersion { get { lock (Sync) return latestVersion; } }
        public static int ProgressPercent { get { lock (Sync) return progressPercent; } }
        public static string ErrorMessage { get { lock (Sync) return errorMessage; } }

        static void Log(string msg)
        {
            try
            {
                File.AppendAllText(
                    System.IO.Path.Combine(DataStore.StateDir, "app.log"),
                    DateTimeOffset.Now.ToString("o") + " [Updater] " + msg + Environment.NewLine);
            }
            catch { }
        }

        static int[] ParseVersion(string v)
        {
            if (string.IsNullOrWhiteSpace(v)) return new int[] { 0, 0, 0 };
            v = v.Trim().TrimStart('v', 'V');
            int dash = v.IndexOf('-');
            if (dash > 0) v = v.Substring(0, dash);
            string[] parts = v.Split('.');
            int[] nums = new int[3];
            for (int i = 0; i < 3 && i < parts.Length; i++)
            {
                int n;
                if (int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                    nums[i] = n;
            }
            return nums;
        }

        public static bool IsNewerVersion(string remote, string current)
        {
            int[] r = ParseVersion(remote);
            int[] c = ParseVersion(current);
            for (int i = 0; i < 3; i++)
            {
                if (r[i] > c[i]) return true;
                if (r[i] < c[i]) return false;
            }
            return false;
        }

        static string FetchText(string url, string accept)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = 10000;
            req.ReadWriteTimeout = 10000;
            req.UserAgent = "QuotaGuard-Updater/" + CurrentVersion;
            if (!string.IsNullOrEmpty(accept)) req.Accept = accept;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        public static void CheckAsync(Action onChanged)
        {
            lock (Sync)
            {
                if (checkInFlight || state == UpdateState.Downloading || state == UpdateState.ReadyToInstall) return;
                checkInFlight = true;
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var js = new JavaScriptSerializer();
                    string foundVersion = "";
                    string foundUrl = "";
                    string foundFallbackUrl = "";

                    // 0) Primary (instant, zero rate limit, zero CDN cache): HEAD redirect on github.com/<repo>/releases/latest
                    try
                    {
                        var redirReq = (HttpWebRequest)WebRequest.Create("https://github.com/" + GitHubRepo + "/releases/latest");
                        redirReq.Method = "HEAD";
                        redirReq.AllowAutoRedirect = false;
                        redirReq.Timeout = 8000;
                        redirReq.UserAgent = "QuotaGuard-Updater/" + CurrentVersion;
                        string loc = "";
                        try
                        {
                            using (var redirResp = (HttpWebResponse)redirReq.GetResponse())
                                loc = redirResp.Headers["Location"] ?? "";
                        }
                        catch (WebException wex)
                        {
                            var r = wex.Response as HttpWebResponse;
                            if (r != null)
                            {
                                loc = r.Headers["Location"] ?? "";
                                r.Close();
                            }
                        }
                        int tagIdx = loc.IndexOf("/releases/tag/", StringComparison.OrdinalIgnoreCase);
                        if (tagIdx >= 0)
                        {
                            string tag = loc.Substring(tagIdx + "/releases/tag/".Length).Trim().TrimEnd('/');
                            int qIdx = tag.IndexOf('?');
                            if (qIdx >= 0) tag = tag.Substring(0, qIdx);
                            string verClean = tag.TrimStart('v', 'V');
                            if (!string.IsNullOrEmpty(verClean))
                            {
                                foundVersion = verClean;
                                foundUrl = "https://github.com/" + GitHubRepo + "/releases/download/" + tag + "/QuotaGuard-v" + verClean + ".zip";
                                foundFallbackUrl = "https://github.com/" + GitHubRepo + "/archive/refs/tags/" + tag + ".zip";
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log("Redirect check skipped: " + ex.Message);
                    }

                    // 1) Secondary (zero rate limit): raw plugin.json on main branch
                    if (string.IsNullOrEmpty(foundVersion))
                    {
                        try
                        {
                            string rawJson = FetchText(
                                "https://raw.githubusercontent.com/" + GitHubRepo + "/main/plugin/plugin.json",
                                "application/json");
                            var pj = js.Deserialize<Dictionary<string, object>>(rawJson);
                            if (pj != null)
                            {
                                object verObj;
                                if (pj.TryGetValue("version", out verObj) && verObj != null)
                                {
                                    foundVersion = verObj.ToString().Trim().TrimStart('v', 'V');
                                    foundUrl = "https://github.com/" + GitHubRepo + "/archive/refs/heads/main.zip";
                                    foundFallbackUrl = "";
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            Log("Fallback main check skipped: " + ex.Message);
                        }
                    }

                    // 2) Last resort: GitHub Releases REST API (subject to 60/hr IP rate limit)
                    if (string.IsNullOrEmpty(foundVersion))
                    {
                        try
                        {
                            string relJson = FetchText(
                                "https://api.github.com/repos/" + GitHubRepo + "/releases/latest",
                                "application/vnd.github+json");
                            var rel = js.Deserialize<Dictionary<string, object>>(relJson);
                            if (rel != null)
                            {
                                object tagObj;
                                if (rel.TryGetValue("tag_name", out tagObj) && tagObj != null)
                                    foundVersion = tagObj.ToString().Trim().TrimStart('v', 'V');

                                object assetsObj;
                                if (rel.TryGetValue("assets", out assetsObj) && assetsObj is System.Collections.ArrayList)
                                {
                                    var assets = (System.Collections.ArrayList)assetsObj;
                                    foreach (object a in assets)
                                    {
                                        var ad = a as Dictionary<string, object>;
                                        if (ad == null) continue;
                                        object nameObj, urlObj;
                                        if (ad.TryGetValue("name", out nameObj) && ad.TryGetValue("browser_download_url", out urlObj) &&
                                            nameObj != null && urlObj != null &&
                                            nameObj.ToString().EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                                        {
                                            foundUrl = urlObj.ToString();
                                            break;
                                        }
                                    }
                                }

                                if (string.IsNullOrEmpty(foundUrl))
                                {
                                    object zipObj;
                                    if (rel.TryGetValue("zipball_url", out zipObj) && zipObj != null)
                                        foundUrl = zipObj.ToString();
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            Log("Releases API check skipped: " + ex.Message);
                        }
                    }

                    if (!string.IsNullOrEmpty(foundVersion) && !string.IsNullOrEmpty(foundUrl) &&
                        IsNewerVersion(foundVersion, CurrentVersion))
                    {
                        Log("New version available: v" + foundVersion + " (current v" + CurrentVersion + ")");
                        lock (Sync)
                        {
                            latestVersion = foundVersion;
                            downloadUrl = foundUrl;
                            fallbackDownloadUrl = foundFallbackUrl;
                            state = UpdateState.Available;
                            errorMessage = "";
                            progressPercent = 0;
                        }
                        if (onChanged != null) onChanged();
                    }
                }
                catch (Exception ex)
                {
                    Log("Check error: " + ex.Message);
                }
                finally
                {
                    lock (Sync) checkInFlight = false;
                }
            });
        }

        public static void DownloadAsync(Action onChanged)
        {
            string url;
            string fallbackUrl;
            string ver;
            lock (Sync)
            {
                if (state == UpdateState.Downloading || string.IsNullOrEmpty(downloadUrl)) return;
                url = downloadUrl;
                fallbackUrl = fallbackDownloadUrl;
                ver = latestVersion;
                state = UpdateState.Downloading;
                progressPercent = 0;
                errorMessage = "";
            }
            if (onChanged != null) onChanged();
            StartDownloadUrl(url, fallbackUrl, ver, onChanged);
        }

        static void StartDownloadUrl(string url, string fallbackUrl, string ver, Action onChanged)
        {
            string tempDir = TempUpdateDir;
            try
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
                Directory.CreateDirectory(tempDir);
            }
            catch { }
            string zipPath = System.IO.Path.Combine(tempDir, "update-" + ver + ".zip");

            var wc = new WebClient();
            wc.Headers.Add("User-Agent", "QuotaGuard-Updater/" + CurrentVersion);
            int lastReported = -1;

            wc.DownloadProgressChanged += delegate(object s, DownloadProgressChangedEventArgs e)
            {
                int pct = e.ProgressPercentage;
                if (pct < 0) pct = 0;
                if (pct > 100) pct = 100;
                if (pct == lastReported) return;
                lastReported = pct;
                lock (Sync) progressPercent = pct;
            };

            wc.DownloadFileCompleted += delegate(object s, System.ComponentModel.AsyncCompletedEventArgs e)
            {
                wc.Dispose();
                if (e.Error != null || e.Cancelled)
                {
                    string msg = e.Error != null ? e.Error.Message : "Canceled";
                    Log("Download failed (" + url + "): " + msg);
                    try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
                    if (!string.IsNullOrEmpty(fallbackUrl) && !string.Equals(url, fallbackUrl, StringComparison.OrdinalIgnoreCase))
                    {
                        Log("Retrying download via fallback tag archive: " + fallbackUrl);
                        StartDownloadUrl(fallbackUrl, "", ver, onChanged);
                        return;
                    }
                    lock (Sync)
                    {
                        state = UpdateState.Idle;
                        errorMessage = msg;
                    }
                    if (onChanged != null) onChanged();
                    return;
                }

                try
                {
                    var fi = new FileInfo(zipPath);
                    if (!fi.Exists || fi.Length < 1024)
                        throw new Exception("Downloaded package is empty or invalid.");

                    Log("Downloaded update v" + ver + " (" + fi.Length + " bytes)");
                    lock (Sync)
                    {
                        downloadedZipPath = zipPath;
                        progressPercent = 100;
                        state = UpdateState.ReadyToInstall;
                    }
                }
                catch (Exception ex)
                {
                    Log("Verify failed: " + ex.Message);
                    try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
                    lock (Sync)
                    {
                        state = UpdateState.Idle;
                        errorMessage = ex.Message;
                    }
                }
                if (onChanged != null) onChanged();
            };

            try
            {
                if (File.Exists(zipPath)) File.Delete(zipPath);
                wc.DownloadFileAsync(new Uri(url), zipPath);
            }
            catch (Exception ex)
            {
                wc.Dispose();
                Log("Start download failed: " + ex.Message);
                try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
                lock (Sync)
                {
                    state = UpdateState.Idle;
                    errorMessage = ex.Message;
                }
                if (onChanged != null) onChanged();
            }
        }

        public static void InstallAndRestart(bool reopenDashboard, Action onBeforeExit)
        {
            string zipPath;
            lock (Sync)
            {
                if (state != UpdateState.ReadyToInstall || string.IsNullOrEmpty(downloadedZipPath)) return;
                zipPath = downloadedZipPath;
            }

            try
            {
                string tempDir = TempUpdateDir;
                string scriptPath = System.IO.Path.Combine(tempDir, "apply-update.ps1");
                string installDir = System.IO.Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
                int pid = Process.GetCurrentProcess().Id;

                string ps =
                    "param([string]$ZipPath, [string]$DestDir, [int]$ParentPid, [int]$ShowUI)\r\n" +
                    "$ErrorActionPreference = 'SilentlyContinue'\r\n" +
                    "$tempDir = Split-Path $ZipPath -Parent\r\n" +
                    "$deadline = (Get-Date).AddSeconds(15)\r\n" +
                    "while ((Get-Date) -lt $deadline) {\r\n" +
                    "  if (-not (Get-Process -Id $ParentPid -ErrorAction SilentlyContinue)) { break }\r\n" +
                    "  Start-Sleep -Milliseconds 300\r\n" +
                    "}\r\n" +
                    "Stop-Process -Name 'QuotaGuard' -Force -ErrorAction SilentlyContinue\r\n" +
                    "Start-Sleep -Milliseconds 400\r\n" +
                    "$extractDir = Join-Path $tempDir 'extracted'\r\n" +
                    "if (Test-Path $extractDir) { Remove-Item $extractDir -Recurse -Force }\r\n" +
                    "New-Item -ItemType Directory -Path $extractDir -Force | Out-Null\r\n" +
                    "Add-Type -AssemblyName System.IO.Compression.FileSystem\r\n" +
                    "[System.IO.Compression.ZipFile]::ExtractToDirectory($ZipPath, $extractDir)\r\n" +
                    "$srcExe = Get-ChildItem -Path $extractDir -Filter 'QuotaGuard.exe' -Recurse | Select-Object -First 1\r\n" +
                    "$srcCs  = Get-ChildItem -Path $extractDir -Filter 'QuotaGuard.cs' -Recurse | Select-Object -First 1\r\n" +
                    "if ($srcExe) {\r\n" +
                    "  $srcDir = $srcExe.DirectoryName\r\n" +
                    "  Copy-Item (Join-Path $srcDir 'QuotaGuard.exe') (Join-Path $DestDir 'QuotaGuard.exe') -Force\r\n" +
                    "  if (Test-Path (Join-Path $srcDir 'QuotaGuardHook.exe')) { Copy-Item (Join-Path $srcDir 'QuotaGuardHook.exe') (Join-Path $DestDir 'QuotaGuardHook.exe') -Force }\r\n" +
                    "} elseif ($srcCs) {\r\n" +
                    "  $srcDir = $srcCs.DirectoryName\r\n" +
                    "  $csc = Join-Path $env:SystemRoot 'Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe'\r\n" +
                    "  if (-not (Test-Path $csc)) { $csc = Join-Path $env:SystemRoot 'Microsoft.NET\\Framework\\v4.0.30319\\csc.exe' }\r\n" +
                    "  if (Test-Path $csc) {\r\n" +
                    "    $fw = Split-Path $csc -Parent\r\n" +
                    "    $iconArgs = @()\r\n" +
                    "    $ico = Join-Path $srcDir 'maks.ico'\r\n" +
                    "    if (Test-Path $ico) { $iconArgs = @('/win32icon:' + $ico) }\r\n" +
                    "    & $csc /nologo @iconArgs ('/resource:' + (Join-Path $srcDir 'AlertCard.xaml') + ',AlertCard.xaml') ('/resource:' + (Join-Path $srcDir 'DashboardWindow.xaml') + ',DashboardWindow.xaml') /target:winexe /codepage:65001 ('/lib:' + (Join-Path $fw 'WPF')) /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll ('/out:' + (Join-Path $DestDir 'QuotaGuard.next.exe')) (Join-Path $srcDir 'QuotaGuard.cs')\r\n" +
                    "    if ($LASTEXITCODE -eq 0 -and (Test-Path (Join-Path $DestDir 'QuotaGuard.next.exe'))) {\r\n" +
                    "      Move-Item (Join-Path $DestDir 'QuotaGuard.next.exe') (Join-Path $DestDir 'QuotaGuard.exe') -Force\r\n" +
                    "    }\r\n" +
                    "    $hookCs = Join-Path $srcDir 'QuotaGuardHook.cs'\r\n" +
                    "    if (Test-Path $hookCs) {\r\n" +
                    "      & $csc /nologo /target:exe /codepage:65001 /r:System.Web.Extensions.dll ('/out:' + (Join-Path $DestDir 'QuotaGuardHook.next.exe')) $hookCs\r\n" +
                    "      if ($LASTEXITCODE -eq 0 -and (Test-Path (Join-Path $DestDir 'QuotaGuardHook.next.exe'))) {\r\n" +
                    "        Move-Item (Join-Path $DestDir 'QuotaGuardHook.next.exe') (Join-Path $DestDir 'QuotaGuardHook.exe') -Force\r\n" +
                    "      }\r\n" +
                    "    }\r\n" +
                    "  }\r\n" +
                    "}\r\n" +
                    "if ($srcDir) {\r\n" +
                    "  foreach ($f in @('plugin.json','hooks.json','quota-guard.ps1','Code.gs')) {\r\n" +
                    "    $sf = Join-Path $srcDir $f\r\n" +
                    "    if (Test-Path $sf) { Copy-Item $sf (Join-Path $DestDir $f) -Force }\r\n" +
                    "  }\r\n" +
                    "  $sFonts = Join-Path $srcDir 'fonts'\r\n" +
                    "  if (Test-Path $sFonts) {\r\n" +
                    "    $dFonts = Join-Path $DestDir 'fonts'\r\n" +
                    "    New-Item -ItemType Directory -Path $dFonts -Force | Out-Null\r\n" +
                    "    Copy-Item (Join-Path $sFonts '*') $dFonts -Force\r\n" +
                    "  }\r\n" +
                    "}\r\n" +
                    "foreach ($leftover in @('QuotaGuard.next.exe','QuotaGuardHook.next.exe')) {\r\n" +
                    "  $lp = Join-Path $DestDir $leftover\r\n" +
                    "  if (Test-Path $lp) { Remove-Item $lp -Force -ErrorAction SilentlyContinue }\r\n" +
                    "}\r\n" +
                    "$exe = Join-Path $DestDir 'QuotaGuard.exe'\r\n" +
                    "if (Test-Path $exe) {\r\n" +
                    "  if ($ShowUI -eq 1) { Start-Process -FilePath $exe -ArgumentList '--show' -WorkingDirectory $DestDir }\r\n" +
                    "  else { Start-Process -FilePath $exe -WorkingDirectory $DestDir -WindowStyle Hidden }\r\n" +
                    "}\r\n" +
                    "Remove-Item $extractDir -Recurse -Force -ErrorAction SilentlyContinue\r\n" +
                    "Remove-Item $ZipPath -Force -ErrorAction SilentlyContinue\r\n" +
                    "Get-ChildItem -Path $tempDir -Filter 'update-*.zip' -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue\r\n" +
                    "if ($PSCommandPath -and (Test-Path $PSCommandPath)) { Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue }\r\n" +
                    "if ((Test-Path $tempDir) -and -not (Get-ChildItem -Path $tempDir -Force -ErrorAction SilentlyContinue)) { Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue }\r\n";

                File.WriteAllText(scriptPath, ps, new UTF8Encoding(false));

                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + scriptPath + "\" -ZipPath \"" + zipPath + "\" -DestDir \"" + installDir + "\" -ParentPid " + pid + " -ShowUI " + (reopenDashboard ? "1" : "0"),
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                Process.Start(psi);

                if (onBeforeExit != null) onBeforeExit();
            }
            catch (Exception ex)
            {
                Log("Install failed: " + ex.Message);
                lock (Sync)
                {
                    state = UpdateState.Idle;
                    errorMessage = ex.Message;
                }
            }
        }
    }
}
