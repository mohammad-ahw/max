// o:\OpenCode\AntiGravity\quota-guard\plugin\QuotaGuardHook.cs
// هوک سریع نیتیو (.NET) برای Antigravity — جایگزین پرسرعت PowerShell
// همیشه {} روی stdout چاپ می‌کند و هیچ درخواستی را مسدود نمی‌کند.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace QuotaGuardHook
{
    static class Program
    {
        static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };

        const string HandoffPrompt = "نتیجه کار، تصمیم‌های گرفته‌شده، فایل‌های تغییریافته و قدم بعدی را در ۵ خط خلاصه کن تا با آن یک گفتگوی تازه باز کنم.";
        const string CompactPrompt = "/compact";

        static readonly Regex RxInputTokens = new Regex(@"(?<!\\)""input_tokens""\s*:\s*(\d+)", RegexOptions.Compiled);
        static readonly Regex RxCacheTokens = new Regex(@"(?<!\\)""cache_read(?:_input)?_tokens""\s*:\s*(\d+)", RegexOptions.Compiled);
        static readonly Regex RxCacheCreateTokens = new Regex(@"(?<!\\)""cache_creation_input_tokens""\s*:\s*(\d+)", RegexOptions.Compiled);
        static readonly Regex RxOutputTokens = new Regex(@"(?<!\\)""output_tokens""\s*:\s*(\d+)", RegexOptions.Compiled);
        static readonly Regex RxTimestamp = new Regex(@"(?<!\\)""(?:created_at|timestamp)""\s*:\s*""([^""]+)""", RegexOptions.Compiled);
        static readonly Regex RxMsgId = new Regex(@"(?<!\\)""id""\s*:\s*""(msg_[^""]+)""", RegexOptions.Compiled);
        static readonly Regex RxLineModel = new Regex(@"(?<!\\)""model""\s*:\s*""([^""]+)""", RegexOptions.Compiled);
        static readonly Regex RxTitle = new Regex(@"title:""((?:\\.|[^""\\])*)""", RegexOptions.Compiled);
        static readonly Regex RxLastLogin = new Regex(@"""agy\.onboarding\.lastLoginUsername""\s*:\s*""([^""]+)""", RegexOptions.Compiled);
        static readonly Regex RxOrchestrator = new Regex(@"(?i)(?:^|[^a-z0-9])orchestrator(?:$|[^a-z0-9])", RegexOptions.Compiled);
        static readonly Regex RxConvId = new Regex(@"^[a-zA-Z0-9-]{1,120}$", RegexOptions.Compiled);
        static readonly Regex RxReserved = new Regex(@"^(?i)(con|prn|aux|nul|com[0-9]|lpt[0-9])$", RegexOptions.Compiled);

        static int Main(string[] args)
        {
            Mutex mutex = null;
            bool locked = false;
            try
            {
                string raw = Console.In.ReadToEnd();
                if (string.IsNullOrWhiteSpace(raw))
                {
                    WriteOk();
                    return 0;
                }

                var hook = TryParseDict(raw);
                if (hook == null)
                {
                    WriteOk();
                    return 0;
                }

                string eventName = GetStr(hook, "hookEventName", "");
                if (string.IsNullOrEmpty(eventName)) eventName = GetStr(hook, "hook_event_name", "");
                if (eventName != "" && eventName != "PostToolUse" && eventName != "SessionStart" && eventName != "PreInvocation" && eventName != "Stop" && eventName != "UserPromptSubmit")
                {
                    WriteOk();
                    return 0;
                }

                string conversationId = GetStr(hook, "conversationId", "");
                if (string.IsNullOrEmpty(conversationId)) conversationId = GetStr(hook, "session_id", "");
                string transcriptPath = GetStr(hook, "transcriptPath", "");
                if (string.IsNullOrEmpty(transcriptPath)) transcriptPath = GetStr(hook, "transcript_path", "");
                string artifactPath = GetStr(hook, "artifactDirectoryPath", "");
                bool isClaudeHook = hook.ContainsKey("session_id") || hook.ContainsKey("hook_event_name") || IsClaudePath(transcriptPath);
                string client = isClaudeHook ? "claude-code" : "antigravity";
                string stateDir = GetStateDir();
                var cfg = LoadConfig(stateDir);
                string statePath = GetStatePath(stateDir, conversationId, transcriptPath);
                if (string.IsNullOrEmpty(statePath))
                {
                    WriteOk();
                    return 0;
                }

                mutex = new Mutex(false, "Local\\QuotaGuardState-" + Sha256Hex(statePath.ToLowerInvariant()));
                try { locked = mutex.WaitOne(3500); }
                catch (AbandonedMutexException) { locked = true; }
                if (!locked)
                {
                    WriteOk();
                    return 0;
                }

                var state = ReadState(statePath);
                state["client"] = client;
                if (!string.IsNullOrWhiteSpace(conversationId))
                {
                    state["conversationId"] = conversationId;
                    string resolvedTitle = isClaudeHook ? "" : GetChatTitle(conversationId);
                    if (!string.IsNullOrWhiteSpace(resolvedTitle))
                        state["chatTitle"] = resolvedTitle;
                    else if (isClaudeHook && string.IsNullOrWhiteSpace(GetStr(state, "chatTitle", "")))
                    {
                        string promptSeed = GetStr(hook, "prompt", "");
                        if (string.IsNullOrWhiteSpace(promptSeed)) promptSeed = GetStr(hook, "lastUserInput", "");
                        string claudeTitle = GetPromptHint(promptSeed);
                        if (!string.IsNullOrWhiteSpace(claudeTitle))
                            state["chatTitle"] = claudeTitle;
                    }
                }
                if (IsIdePath(transcriptPath) || IsIdePath(artifactPath))
                    state["isIde"] = true;

                string nowIso = DateTimeOffset.Now.ToString("o");
                state["updatedAt"] = nowIso;
                state["lastEvent"] = eventName;
                string activeEmail = GetActiveAccountEmail();
                if (!string.IsNullOrWhiteSpace(activeEmail))
                    state["accountEmail"] = activeEmail;

                // --- PostToolUse: silent telemetry only (zero user interruption) ---
                if (eventName == "PostToolUse")
                {
                    string toolName = GetToolName(hook);
                    string toolLower = toolName.ToLowerInvariant();
                    long after = GetFileLength(transcriptPath);
                    long before = GetLong(state, "lastSeenSize", 0);
                    long delta = (before > 0 && after > before) ? (after - before) : 0L;

                    long heavySearchBytes = GetLong(cfg, "heavySearchKB", 20) * 1024L;
                    if (IsBrowseTool(toolName))
                    {
                        if (delta >= heavySearchBytes || (before == 0 && (toolLower.StartsWith("browser_") || toolLower == "read_url")))
                            state["browseCount"] = GetInt(state, "browseCount", 0) + 1;
                    }
                    if (IsVisionTool(toolName))
                        state["visionCount"] = GetInt(state, "visionCount", 0) + 1;
                    if (toolLower == "run_command" || toolLower == "bash")
                        state["cmdCount"] = GetInt(state, "cmdCount", 0) + 1;
                    if ((toolLower == "view_file" || toolLower == "read_file" || toolLower == "read") && delta > 0)
                        state["fileReadKB"] = GetLong(state, "fileReadKB", 0) + (long)Math.Round(delta / 1024.0);
                    if (toolLower.StartsWith("mcp_"))
                        state["mcpCount"] = GetInt(state, "mcpCount", 0) + 1;
                    if (toolLower == "invoke_subagent" || toolLower == "run_workflow" || toolLower == "swarm" || toolLower == "task" || toolLower == "agent")
                        state["subagentCount"] = GetInt(state, "subagentCount", 0) + 1;
                    if (isClaudeHook)
                        state["steps"] = GetInt(state, "steps", 0) + 1;

                    long bigThreshold = GetLong(cfg, "bigOutputKB", 350) * 1024L;
                    if (delta >= bigThreshold)
                        state["pendingBig"] = true;
                    if (after > 0)
                        state["lastSeenSize"] = after;

                    SaveState(statePath, state);
                    SendPipePayload(BuildTelemetryJson(state, "", ""), false);
                    WriteOk();
                    return 0;
                }

                // --- Stop: incremental token accounting + silent burn reason ---
                if (eventName == "Stop")
                {
                    long sizeStop = GetFileLength(transcriptPath);
                    bool curHeavy = GetBool(state, "isHeavy", false);
                    Dictionary<string, long> dailyDeltaStop;
                    Dictionary<string, long> hourlyDeltaStop;
                    long deltaBurnStop = ScanTranscriptIncremental(transcriptPath, sizeStop, state, curHeavy, isClaudeHook, out dailyDeltaStop, out hourlyDeltaStop);
                    if (sizeStop > 0) state["lastSeenSize"] = sizeStop;
                    if (deltaBurnStop > 0) UpdateDailyUsage(stateDir, dailyDeltaStop, hourlyDeltaStop, GetBool(state, "isHeavy", curHeavy));

                    SaveState(statePath, state);

                    string silentReason = "";
                    if (GetInt(state, "subagentCount", 0) >= 2) silentReason = "اجرای چند ساب‌ایجنت / ورک‌فلو در یک نشست";
                    else if (GetInt(state, "mcpCount", 0) >= 4) silentReason = "فراخوانی مکرر ابزارهای MCP";
                    else if (GetInt(state, "cmdCount", 0) >= 20) silentReason = "اجرای زیاد دستورات ترمینال در گفتگو";
                    else if (GetBool(state, "pendingBig", false)) silentReason = "خروجی حجیم ابزار در گفتگو";
                    else if (isClaudeHook && GetLong(state, "cacheCreateTokens", 0) >= 150000L) silentReason = "کش‌سازی مکرر در کلود (وقفه بین پیام‌ها یا ساب‌ایجنت)";
                    else if (GetInt(state, "browseCount", 0) >= GetInt(cfg, "browseLimit", 5)) silentReason = "تجمع نتایج جست‌وجوهای متعدد وب";
                    else if (GetInt(state, "visionCount", 0) >= GetInt(cfg, "visionLimit", 4)) silentReason = "بررسی تصاویر متعدد در یک گفتگو";
                    else if (GetLong(state, "fileReadKB", 0) >= 200) silentReason = "فایل‌خوانی حجیم در گفتگو";

                    SendPipePayload(BuildTelemetryJson(state, silentReason, ""), false);
                    WriteOk();
                    return 0;
                }

                // --- SessionStart / PreInvocation / UserPromptSubmit ---
                string model = GetStr(hook, "modelName", "").Trim();
                int steps = GetInt(hook, "initialNumSteps", 0);
                long size = GetFileLength(transcriptPath);
                string userText = GetStr(hook, "lastUserInput", "");
                if (string.IsNullOrEmpty(userText)) userText = GetStr(hook, "prompt", "");
                string promptHint = GetPromptHint(userText);
                string promptHash = string.IsNullOrEmpty(userText) ? "" : Sha256Hex(userText);
                bool isNewUserPrompt = !string.IsNullOrEmpty(promptHash) && promptHash != GetStr(state, "lastPromptHash", "");

                bool isHeavy = TestHeavy(model, isClaudeHook);
                bool orchestrating = RxOrchestrator.IsMatch(model);
                if (orchestrating) isHeavy = false;

                Dictionary<string, long> dailyDelta;
                Dictionary<string, long> hourlyDelta;
                long deltaBurn = ScanTranscriptIncremental(transcriptPath, size, state, isHeavy, isClaudeHook, out dailyDelta, out hourlyDelta);
                if (isClaudeHook && string.IsNullOrEmpty(model))
                {
                    model = GetStr(state, "lastModel", "");
                    isHeavy = TestHeavy(model, true);
                }
                long tokens = GetLong(state, "lastTokens", 0);
                if (deltaBurn > 0) UpdateDailyUsage(stateDir, dailyDelta, hourlyDelta, isHeavy);

                bool strict = GetBool(cfg, "strictMode", false);
                double strictScale = strict ? 0.75 : 1.0;

                long warnTokens = (long)Math.Round(GetLong(cfg, "warnTokens", 350000) * strictScale);
                long stopTokens = (long)Math.Round(GetLong(cfg, "stopTokens", 700000) * strictScale);
                long warnBytes = (long)Math.Round(GetLong(cfg, "warnSizeKB", 2048) * 1024L * strictScale);
                long stopBytes = (long)Math.Round(GetLong(cfg, "stopSizeKB", 4096) * 1024L * strictScale);
                int warnSteps = (int)Math.Round(GetInt(cfg, "warnSteps", 220) * strictScale);

                // For the neon model, trigger the long-chat alarm earlier.
                if (!string.IsNullOrWhiteSpace(model) && model.IndexOf("neon", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    warnBytes = Math.Max(1024L, warnBytes / 2);
                    warnSteps = Math.Max(1, warnSteps / 2);
                }

                bool hasContext = (size >= 786432L) || (tokens >= 220000L) || (steps >= 140);
                bool heavyContext = (size >= 1048576L) || (tokens >= 280000L) || (steps >= 160);
                bool hasSwitchContext = (size >= 40960L) || (tokens >= 15000L) || (steps >= 4);

                bool isLong = (size >= warnBytes) || (steps >= warnSteps);
                bool isVeryLong = (size >= stopBytes);

                string previous = GetStr(state, "lastModel", "");
                bool enteredOrchestrator = orchestrating && !RxOrchestrator.IsMatch(previous) && hasContext;
                bool previousReal = !string.IsNullOrWhiteSpace(previous) && !IsPlaceholderModel(previous);
                bool currentReal = !string.IsNullOrWhiteSpace(model) && !IsPlaceholderModel(model);
                bool switched = previousReal && currentReal && !string.Equals(previous, model, StringComparison.OrdinalIgnoreCase) && !orchestrating && hasSwitchContext;
                bool familyChanged = switched && GetFamily(previous) != GetFamily(model) && !string.IsNullOrEmpty(GetFamily(model));
                int switchCount = GetInt(state, "switchCount", 0);
                if (switched)
                {
                    switchCount++;
                    state["switchCount"] = switchCount;
                }

                var lines = new List<string>();
                string headline = "";
                string suggestion = "";
                string actionLabel = "کپی دستور /compact";
                string actionPrompt = CompactPrompt;
                string burnReason = "";
                string tone = "amber";
                string tag = "مصرف بالا";

                // 1. Orchestrator activation (optional user-controlled toggle)
                if (enteredOrchestrator && GetBool(cfg, "warnOrchestrator", true) && !GetBool(state, "warnedOrch", false))
                {
                    lines.Add("حالت خودکار جابه‌جایی بین مدل‌ها روی این گفتگوی پرحجم فعال شده که باعث بازخوانی مکرر سابقه می‌شود.");
                    state["warnedOrch"] = true;
                    tone = "blue";
                    tag = "جابه‌جایی مدل‌ها";
                    headline = "فعال شدن هماهنگ‌کننده مدل‌ها";
                    burnReason = "فعال‌سازی جابه‌جایی خودکار مدل روی چت پرحجم";
                    suggestion = "برای کارهای مشخص و تک‌مرحله‌ای، یک مدل ثابت انتخاب کن تا مصرف قابل کنترل بماند.";
                    actionLabel = "";
                    actionPrompt = "";
                }

                // 2. Context token threshold (actionable: /compact or fresh chat)
                bool tokenLine = false;
                long lastCritTokens = GetLong(state, "lastCritTokens", 0);
                bool strictRepeatCrit = strict && tokens >= stopTokens && lastCritTokens > 0 && (tokens - lastCritTokens) >= 150000L;

                if (tokens >= stopTokens && (!GetBool(state, "warned250", false) || strictRepeatCrit))
                {
                    lines.Add(strictRepeatCrit
                        ? "این گفتگوی بحرانی همچنان در حال سنگین‌تر شدن است و هر پیام جدید سهمیه بسیار زیادی مصرف می‌کند."
                        : "مصرف این گفتگو به حد بحرانی رسیده و هر پیام جدید سهمیه بسیار زیادی می‌برد.");
                    state["warned250"] = true;
                    state["warned100"] = true;
                    state["lastCritTokens"] = tokens;
                    tokenLine = true;
                    tone = "clay";
                    tag = "بحرانی";
                    headline = "مصرف این گفتگو بحرانی شده";
                    burnReason = "رسیدن گفتگو به حد بحرانی مصرف";
                    suggestion = "بهتر است همین‌جا /compact بزنی یا خلاصه کار را کپی کنی و در گفتگوی تازه ادامه دهی.";
                    actionLabel = "کپی پرامپت خلاصه‌سازی";
                    actionPrompt = HandoffPrompt;
                }
                else if (tokens >= warnTokens && !GetBool(state, "warned100", false))
                {
                    lines.Add("حجم این گفتگو زیاد شده و در هر پاسخ، بخش بزرگی از سابقه قبلی دوباره پردازش می‌شود.");
                    state["warned100"] = true;
                    tokenLine = true;
                    tone = "amber";
                    tag = "مصرف بالا";
                    headline = "مصرف این گفتگو زیاد شده";
                    burnReason = "انباشت زیاد حجم گفتگو";
                    suggestion = "با دستور /compact سابقه گفتگو را فشرده کن یا برای موضوع جدید چت تازه باز کن.";
                    actionLabel = "کپی دستور /compact";
                    actionPrompt = CompactPrompt;
                }

                // 2b. Cumulative conversation burn threshold (matches Dashboard active-chat warning)
                long totalBurn = GetLong(state, "totalBurnTokens", 0);
                long burnWarnStep = strict ? 1200000L : 1500000L;
                long lastBurnWarned = GetLong(state, "lastBurnWarnedTokens", 0);
                if (totalBurn >= burnWarnStep && (lastBurnWarned == 0 || (totalBurn - lastBurnWarned) >= burnWarnStep) && !tokenLine)
                {
                    string burnText = FormatTokensCompact(totalBurn);
                    lines.Add("این مکالمه بیش از " + burnText + " مصرف کرده؛ بهتر است آن را به یک چت جدید منتقل کنی.");
                    state["lastBurnWarnedTokens"] = totalBurn;
                    tokenLine = true;
                    bool isCriticalBurn = totalBurn >= burnWarnStep * 2;
                    if (isCriticalBurn || tone == "clay")
                    {
                        tone = "clay";
                        tag = "مصرف بحرانی";
                        if (string.IsNullOrEmpty(headline)) headline = "مصرف این گفتگو بحرانی شده";
                    }
                    else
                    {
                        tone = "amber";
                        tag = "مصرف بالا";
                        if (string.IsNullOrEmpty(headline)) headline = "مصرف این گفتگو بالا رفته";
                    }
                    if (string.IsNullOrEmpty(burnReason)) burnReason = "مصرف بیش از " + burnText + " در گفتگو";
                    if (string.IsNullOrEmpty(suggestion)) suggestion = "بهتر است همین‌جا /compact بزنی یا خلاصه کار را کپی کنی و در گفتگوی تازه ادامه دهی.";
                    actionLabel = isCriticalBurn ? "کپی پرامپت خلاصه‌سازی" : "کپی دستور /compact";
                    actionPrompt = isCriticalBurn ? HandoffPrompt : CompactPrompt;
                }

                // 3. Long conversation (actionable: /compact or new chat)
                if (isLong && !GetBool(state, "warnedLong", false) && !tokenLine)
                {
                    lines.Add("این گفتگو طولانی شده و در هر پیام جدید، تمام سابقه قبلی دوباره بررسی می‌شود.");
                    tone = isVeryLong && isHeavy ? "clay" : "amber";
                    tag = isVeryLong && isHeavy ? "بحرانی" : "چت طولانی";
                    if (string.IsNullOrEmpty(headline)) headline = "این گفتگو طولانی شده";
                    if (string.IsNullOrEmpty(burnReason)) burnReason = "طولانی شدن گفتگو و سنگینی تاریخچه";
                    if (string.IsNullOrEmpty(suggestion)) suggestion = "با /compact گفتگو را سبک کن یا برای ادامه مسیر چت تازه باز کن.";
                    actionLabel = isVeryLong ? "کپی پرامپت خلاصه‌سازی" : "کپی دستور /compact";
                    actionPrompt = isVeryLong ? HandoffPrompt : CompactPrompt;
                }

                // 4. Heavy model on heavy context (actionable: user chooses model)
                if (isHeavy && heavyContext && GetBool(cfg, "warnHeavyModel", true) && !GetBool(state, "warnedHeavy", false))
                {
                    lines.Add("در حال حاضر مدل سنگین روی یک گفتگوی پرحجم فعال است که سهمیه را چند برابر سریع‌تر مصرف می‌کند.");
                    state["warnedHeavy"] = true;
                    if (tone != "clay") { tone = "amber"; tag = "مدل سنگین"; }
                    if (string.IsNullOrEmpty(headline)) headline = "مدل سنگین روی چت پرحجم";
                    if (string.IsNullOrEmpty(burnReason)) burnReason = "استفاده از مدل سنگین در گفتگوی پرحجم";
                    if (string.IsNullOrEmpty(suggestion)) suggestion = "برای ویرایش‌های ساده و کارهای روزمره، مدل سبک‌تری انتخاب کن.";
                }

                // 5. Model switch mid-conversation (cross-family switch OR repeated switches 2nd, 4th, 6th...)
                bool repeatSwitchAlert = switched && switchCount >= 2 && (switchCount % 2 == 0);
                bool crossFamilyAlert = switched && familyChanged && (hasContext || switchCount >= 1);
                if (switched && GetBool(cfg, "warnModelSwitch", true) && (repeatSwitchAlert || crossFamilyAlert))
                {
                    lines.Add(repeatSwitchAlert
                        ? "مدل چند بار وسط این گفتگو تغییر کرده؛ هر بار تعویض مدل باعث بازخوانی مجدد سابقه و از بین رفتن کش می‌شود."
                        : "مدل وسط گفتگو به خانواده دیگری تغییر کرده؛ مدل جدید ناچار است کل تاریخچه قبلی را از نو بخواند.");
                    state["warnedSwitch"] = true;
                    if (tone != "clay") { tone = repeatSwitchAlert && switchCount >= 4 ? "amber" : "blue"; tag = "تغییر مدل"; }
                    if (string.IsNullOrEmpty(headline)) headline = repeatSwitchAlert ? "تعویض مکرر مدل وسط گفتگو" : "تغییر مدل وسط گفتگو";
                    if (string.IsNullOrEmpty(burnReason)) burnReason = repeatSwitchAlert ? "تعویض مکرر مدل وسط گفتگو" : "تغییر مدل وسط گفتگو";
                    if (string.IsNullOrEmpty(suggestion)) suggestion = "بهتر است برای ادامه کار روی یک مدل ثابت بمانی یا با /compact سابقه را سبک کنی.";
                }

                // 6. Huge user paste (ONLY when user actually sent a new message)
                if (isNewUserPrompt && userText.Length >= GetInt(cfg, "pasteChars", 60000) && !GetBool(state, "warnedPaste", false))
                {
                    lines.Add("متن ارسالی در این پیام بسیار طولانی است و مصرف سهمیه را در همین پیام و پیام‌های بعدی بالا می‌برد.");
                    state["warnedPaste"] = true;
                    if (tone != "clay") { tone = "amber"; tag = "پیام طولانی"; }
                    if (string.IsNullOrEmpty(headline)) headline = "پیام ارسالی بسیار طولانی است";
                    if (string.IsNullOrEmpty(burnReason)) burnReason = "ارسال متن بسیار طولانی در پیام";
                    if (string.IsNullOrEmpty(suggestion)) suggestion = "برای پیام‌های بعدی، به جای پیست متن کامل، مسیر فایل یا فقط بخش مهم را بفرست.";
                    if (lines.Count == 1) { actionLabel = ""; actionPrompt = ""; }
                }

                // 7. Daily budget check (actionable: user's daily quota pacing)
                long dailyBudget = GetLong(cfg, "dailyBudgetTokens", 0);
                if (dailyBudget > 0)
                {
                    string budgetAlert = CheckDailyBudgetAlert(stateDir, dailyBudget);
                    if (budgetAlert == "100")
                    {
                        lines.Add("مصرف امروزت از سقف بودجه روزانه‌ای که تنظیم کردی عبور کرده است.");
                        tone = "clay";
                        tag = "سقف روزانه";
                        if (string.IsNullOrEmpty(headline)) headline = "سقف مصرف روزانه پر شده";
                        if (string.IsNullOrEmpty(burnReason)) burnReason = "عبور از سقف بودجه روزانه";
                        if (string.IsNullOrEmpty(suggestion)) suggestion = "برای ادامه امروز، از مدل‌های سبک‌تر و چت‌های کوتاه‌تر استفاده کن.";
                    }
                    else if (budgetAlert == "85")
                    {
                        lines.Add("به سقف بودجه روزانه‌ای که تنظیم کردی نزدیک شده‌ای.");
                        if (tone != "clay") { tone = "amber"; tag = "بودجه روزانه"; }
                        if (string.IsNullOrEmpty(headline)) headline = "نزدیک به سقف مصرف روزانه";
                        if (string.IsNullOrEmpty(burnReason)) burnReason = "نزدیک شدن به سقف بودجه روزانه";
                        if (string.IsNullOrEmpty(suggestion)) suggestion = "با فشرده‌سازی چت‌های طولانی (/compact) می‌تونی سهمیه امروزت را بهتر مدیریت کنی.";
                    }
                }

                // 7b. Daily 15M token alarm (fixed threshold, independent of user budget)
                {
                    string d15 = CheckDaily15MAlert(stateDir);
                    if (d15 == "100")
                    {
                        lines.Add("مصرف توکن امروز از ۱۵ میلیون گذشت.");
                        tone = "clay";
                        tag = "مصرف روزانه";
                        if (string.IsNullOrEmpty(headline)) headline = "مصرف روزانه از ۱۵ میلیون گذشت";
                        if (string.IsNullOrEmpty(burnReason)) burnReason = "عبور مصرف روزانه از ۱۵ میلیون توکن";
                        if (string.IsNullOrEmpty(suggestion)) suggestion = "برای ادامه امروز، از مدل‌های سبک‌تر و چت‌های کوتاه‌تر استفاده کن.";
                    }
                }

                // 7c. Daily 18M token alarm: heavy usage boundary
                {
                    string d18 = CheckDaily18MAlert(stateDir);
                    if (d18 == "100")
                    {
                        lines.Add("مصرف روزانه از ۱۸ میلیون توکن گذشت.");
                        tone = "clay";
                        tag = "مصرف سنگین";
                        if (string.IsNullOrEmpty(headline)) headline = "به مرز استفاده سنگین رسیدید";
                        if (string.IsNullOrEmpty(burnReason)) burnReason = "رسیدن مصرف روزانه به مرز استفاده سنگین";
                        if (string.IsNullOrEmpty(suggestion)) suggestion = "مصرف را کنترل کن و در صورت نیاز اکانت را عوض کن.";
                    }
                }

                // 7d. Daily 20M token alarm: switch account
                {
                    string d20 = CheckDaily20MAlert(stateDir);
                    if (d20 == "100")
                    {
                        lines.Add("مصرف توکن امروز از ۲۰ میلیون گذشت؛ اکانت را عوض کن.");
                        tone = "clay";
                        tag = "تعویض اکانت";
                        if (string.IsNullOrEmpty(headline)) headline = "مصرف روزانه از ۲۰ میلیون گذشت — اکانت را عوض کن";
                        if (string.IsNullOrEmpty(burnReason)) burnReason = "عبور مصرف روزانه از ۲۰ میلیون توکن";
                        if (string.IsNullOrEmpty(suggestion)) suggestion = "برای ادامه کار، اکانت را عوض کن و با اکانت جدید ادامه بده.";
                    }
                }

                // Update state
                if (currentReal)
                {
                    state["lastModel"] = model;
                    state["isHeavy"] = isHeavy;
                }
                if (size > 0) state["lastSeenSize"] = size;
                if (tokens > 0) state["lastTokens"] = tokens;
                if (steps > 0) state["steps"] = steps;
                if (isLong) state["warnedLong"] = true;
                if (!string.IsNullOrEmpty(promptHash)) state["lastPromptHash"] = promptHash;

                if (lines.Count > 1)
                {
                    if (tone == "clay" || tokens >= stopTokens)
                    {
                        tone = "clay";
                        tag = "بحرانی";
                        headline = "چند عامل مصرف بالا در این گفتگو";
                    }
                    else
                    {
                        tag = "مصرف بالا";
                        headline = "مصرف این گفتگو بالا رفته";
                    }
                }

                // Pressure percentage (visual bar only, no raw numbers shown on AlertCard)
                double tokRatio = stopTokens > 0 ? Math.Min(1.0, (double)tokens / stopTokens) : 0.0;
                double sizeRatio = stopBytes > 0 ? Math.Min(1.0, (double)size / stopBytes) : 0.0;
                double stepRatio = warnSteps > 0 ? Math.Min(1.0, (double)steps / (warnSteps * 1.4)) : 0.0;
                int pressurePct = (int)Math.Round(Math.Max(tokRatio, Math.Max(sizeRatio, stepRatio)) * 100.0);
                if (tone == "clay" && pressurePct < 80) pressurePct = 82;
                else if (tone == "amber" && pressurePct < 45) pressurePct = 48;
                else if (tone == "blue" && pressurePct < 28) pressurePct = 32;
                if (pressurePct > 100) pressurePct = 100;

                string pressureLevel = (tone == "clay" || pressurePct >= 85) ? "critical"
                    : (tone == "amber" || pressurePct >= 60) ? "high"
                    : (pressurePct >= 35) ? "medium" : "low";

                // Anti-spam cooldown: 60s between non-critical alerts in the same chat (bypassed for active model switches)
                bool cooldownBlocked = false;
                if (lines.Count > 0 && tone != "clay" && !switched)
                {
                    string lastAlertStr = GetStr(state, "lastAlertAt", "");
                    DateTimeOffset lastDt;
                    if (!string.IsNullOrWhiteSpace(lastAlertStr) && DateTimeOffset.TryParse(lastAlertStr, out lastDt))
                    {
                        if ((DateTimeOffset.Now - lastDt).TotalSeconds < 60)
                            cooldownBlocked = true;
                    }
                }

                if (lines.Count > 0 && !cooldownBlocked)
                    state["lastAlertAt"] = nowIso;

                SaveState(statePath, state);

                if (lines.Count > 0 && !cooldownBlocked)
                {
                    string severity = tone == "clay" ? "critical" : "warning";
                    var histEntry = new Dictionary<string, object>
                    {
                        { "timestamp", nowIso },
                        { "conversationId", GetStr(state, "conversationId", "") },
                        { "chatTitle", GetStr(state, "chatTitle", "") },
                        { "accountEmail", GetStr(state, "accountEmail", "") },
                        { "client", GetStr(state, "client", "antigravity") },
                        { "isIde", GetBool(state, "isIde", false) },
                        { "model", GetStr(state, "lastModel", "") },
                        { "isHeavy", GetBool(state, "isHeavy", false) },
                        { "tokens", GetLong(state, "lastTokens", 0) },
                        { "totalBurnTokens", GetLong(state, "totalBurnTokens", 0) },
                        { "sizeBytes", GetLong(state, "lastSeenSize", 0) },
                        { "steps", GetInt(state, "steps", 0) },
                        { "severity", severity },
                        { "tone", tone },
                        { "tag", tag },
                        { "headline", headline },
                        { "burnReason", burnReason },
                        { "promptHint", promptHint },
                        { "suggestion", suggestion },
                        { "lines", lines }
                    };
                    AppendHistory(stateDir, histEntry);

                    bool muted = IsMuted(cfg) || GetBool(state, "mutedChat", false);
                    var payload = new Dictionary<string, object>
                    {
                        { "type", muted ? "telemetry" : "alert" },
                        { "conversationId", GetStr(state, "conversationId", "") },
                        { "chatTitle", GetStr(state, "chatTitle", "") },
                        { "accountEmail", GetStr(state, "accountEmail", "") },
                        { "client", GetStr(state, "client", "antigravity") },
                        { "isIde", GetBool(state, "isIde", false) },
                        { "model", GetStr(state, "lastModel", "") },
                        { "isHeavy", GetBool(state, "isHeavy", false) },
                        { "tokens", GetLong(state, "lastTokens", 0) },
                        { "totalBurnTokens", GetLong(state, "totalBurnTokens", 0) },
                        { "sizeBytes", GetLong(state, "lastSeenSize", 0) },
                        { "steps", GetInt(state, "steps", 0) },
                        { "browseCount", GetInt(state, "browseCount", 0) },
                        { "visionCount", GetInt(state, "visionCount", 0) },
                        { "cmdCount", GetInt(state, "cmdCount", 0) },
                        { "fileReadKB", GetLong(state, "fileReadKB", 0) },
                        { "mcpCount", GetInt(state, "mcpCount", 0) },
                        { "subagentCount", GetInt(state, "subagentCount", 0) },
                        { "severity", severity },
                        { "tone", tone },
                        { "tag", tag },
                        { "headline", headline },
                        { "pressureLevel", pressureLevel },
                        { "pressurePercent", pressurePct },
                        { "strictMode", strict },
                        { "actionLabel", actionLabel },
                        { "actionPrompt", actionPrompt },
                        { "burnReason", burnReason },
                        { "promptHint", promptHint },
                        { "suggestion", suggestion },
                        { "lines", lines }
                    };
                    SendPipePayload(Json.Serialize(payload), !muted);
                }
                else
                {
                    SendPipePayload(BuildTelemetryJson(state, "", promptHint), false);
                }

                WriteOk();
                return 0;
            }
            catch
            {
                WriteOk();
                return 0;
            }
            finally
            {
                if (locked && mutex != null)
                {
                    try { mutex.ReleaseMutex(); } catch { }
                }
                if (mutex != null) mutex.Dispose();
            }
        }

        static void WriteOk()
        {
            try
            {
                byte[] bytes = Utf8NoBom.GetBytes("{}");
                using (var stdout = Console.OpenStandardOutput())
                {
                    stdout.Write(bytes, 0, bytes.Length);
                    stdout.Flush();
                }
            }
            catch { }
        }

        static string BuildTelemetryJson(Dictionary<string, object> state, string burnReason, string promptHint)
        {
            var d = new Dictionary<string, object>
            {
                { "type", "telemetry" },
                { "conversationId", GetStr(state, "conversationId", "") },
                { "chatTitle", GetStr(state, "chatTitle", "") },
                { "accountEmail", GetStr(state, "accountEmail", "") },
                { "client", GetStr(state, "client", "antigravity") },
                { "isIde", GetBool(state, "isIde", false) },
                { "model", GetStr(state, "lastModel", "") },
                { "isHeavy", GetBool(state, "isHeavy", false) },
                { "tokens", GetLong(state, "lastTokens", 0) },
                { "totalBurnTokens", GetLong(state, "totalBurnTokens", 0) },
                { "sizeBytes", GetLong(state, "lastSeenSize", 0) },
                { "steps", GetInt(state, "steps", 0) },
                { "browseCount", GetInt(state, "browseCount", 0) },
                { "visionCount", GetInt(state, "visionCount", 0) },
                { "cmdCount", GetInt(state, "cmdCount", 0) },
                { "fileReadKB", GetLong(state, "fileReadKB", 0) },
                { "mcpCount", GetInt(state, "mcpCount", 0) },
                { "subagentCount", GetInt(state, "subagentCount", 0) }
            };
            if (!string.IsNullOrEmpty(burnReason)) d["burnReason"] = burnReason;
            if (!string.IsNullOrEmpty(promptHint)) d["promptHint"] = promptHint;
            return Json.Serialize(d);
        }

        static void SendPipePayload(string jsonPayload, bool ensureAppRunning)
        {
            if (string.IsNullOrWhiteSpace(jsonPayload)) return;
            try
            {
                string exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "QuotaGuard.exe");
                if (ensureAppRunning && File.Exists(exe) && Process.GetProcessesByName("QuotaGuard").Length == 0)
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = exe,
                            WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory,
                            WindowStyle = ProcessWindowStyle.Hidden,
                            UseShellExecute = false
                        });
                    }
                    catch { }
                }

                byte[] bytes = Utf8NoBom.GetBytes(jsonPayload);
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        using (var pipe = new NamedPipeClientStream(".", "QuotaGuardAlert", PipeDirection.Out))
                        {
                            pipe.Connect(250);
                            pipe.Write(bytes, 0, bytes.Length);
                            pipe.Flush();
                            return;
                        }
                    }
                    catch
                    {
                        if (!ensureAppRunning) return;
                        Thread.Sleep(80);
                    }
                }
            }
            catch { }
        }

        static string FormatDayKey(DateTime dt)
        {
            return dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        static string FormatDayHourKey(DateTime dt)
        {
            return dt.ToString("yyyy-MM-dd|HH", CultureInfo.InvariantCulture);
        }

        static string ExtractTurnDayKey(string line, string fallbackDay)
        {
            var m = RxTimestamp.Match(line);
            if (m.Success)
            {
                DateTimeOffset dto;
                if (DateTimeOffset.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dto))
                    return FormatDayKey(dto.ToLocalTime().DateTime);
            }
            return fallbackDay;
        }

        static string ExtractTurnDayHourKey(string line, string fallbackDayHour)
        {
            var m = RxTimestamp.Match(line);
            if (m.Success)
            {
                DateTimeOffset dto;
                if (DateTimeOffset.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dto))
                    return FormatDayHourKey(dto.ToLocalTime().DateTime);
            }
            return fallbackDayHour;
        }

        static void AddDailyDelta(Dictionary<string, long> map, string dayKey, long amount)
        {
            if (string.IsNullOrEmpty(dayKey) || amount == 0) return;
            long prev;
            if (!map.TryGetValue(dayKey, out prev)) prev = 0L;
            long next = prev + amount;
            if (next <= 0) map.Remove(dayKey);
            else map[dayKey] = next;
        }

        // Incremental transcript scanner: computes latest context size, cumulative weighted burn, and per-day/per-hour burn maps
        static long ScanTranscriptIncremental(string path, long fileLength, Dictionary<string, object> state, bool isHeavy, bool isClaudeClient, out Dictionary<string, long> dailyDelta, out Dictionary<string, long> hourlyDelta)
        {
            dailyDelta = new Dictionary<string, long>(StringComparer.Ordinal);
            hourlyDelta = new Dictionary<string, long>(StringComparer.Ordinal);
            if (string.IsNullOrWhiteSpace(path) || fileLength <= 0 || !File.Exists(path)) return 0L;
            long offset = GetLong(state, "lastParsedOffset", 0);
            if (offset < 0 || offset > fileLength) offset = 0;
            if (offset == fileLength) return 0L;

            long deltaBurn = 0L;
            long deltaCacheCreate = 0L;
            long latestContext = GetLong(state, "lastTokens", 0);
            int newTurns = 0;
            string lastMsgId = "";
            string lastMsgDay = "";
            string lastMsgDayHour = "";
            long lastMsgBurn = 0L;
            long lastMsgCacheCreate = 0L;
            string detectedModel = "";
            string fallbackDay = FormatDayKey(DateTime.Now);
            string fallbackDayHour = FormatDayHourKey(DateTime.Now);

            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    // Cap single read to 8MB from the tail if first-time scan on massive file
                    long startPos = offset;
                    if (fileLength - startPos > 8 * 1024 * 1024)
                        startPos = fileLength - 8 * 1024 * 1024;
                    fs.Seek(startPos, SeekOrigin.Begin);
                    using (var sr = new StreamReader(fs, Encoding.UTF8, false, 65536))
                    {
                        string line;
                        while ((line = sr.ReadLine()) != null)
                        {
                            if (line.IndexOf("\"input_tokens\"", StringComparison.Ordinal) < 0) continue;
                            var mIn = RxInputTokens.Match(line);
                            if (!mIn.Success) continue;

                            long inTok = 0, cacheTok = 0, cacheCreateTok = 0, outTok = 0;
                            long.TryParse(mIn.Groups[1].Value, out inTok);

                            var mCache = RxCacheTokens.Match(line);
                            if (mCache.Success) long.TryParse(mCache.Groups[1].Value, out cacheTok);

                            var mCacheCreate = RxCacheCreateTokens.Match(line);
                            if (mCacheCreate.Success) long.TryParse(mCacheCreate.Groups[1].Value, out cacheCreateTok);

                            var mOut = RxOutputTokens.Match(line);
                            if (mOut.Success) long.TryParse(mOut.Groups[1].Value, out outTok);

                            var mModel = RxLineModel.Match(line);
                            if (mModel.Success)
                            {
                                string lm = mModel.Groups[1].Value.Trim();
                                if (!string.IsNullOrEmpty(lm) && lm != "<synthetic>") detectedModel = lm;
                            }

                            long ctx = inTok + cacheTok + cacheCreateTok;
                            if (ctx > 0) latestContext = ctx;

                            // Weighted quota burn: fresh input = 1x, cache_create = 1.25x, cache_read = 0.2x, output = 3x
                            long turnBurn = inTok + (long)Math.Round(cacheCreateTok * 1.25) + (long)Math.Round(cacheTok * 0.2) + (outTok * 3L);
                            string turnDay = ExtractTurnDayKey(line, fallbackDay);
                            string turnDayHour = ExtractTurnDayHourKey(line, fallbackDayHour);

                            string msgId = "";
                            if (isClaudeClient)
                            {
                                var mId = RxMsgId.Match(line);
                                if (mId.Success) msgId = mId.Groups[1].Value;
                            }

                            if (!string.IsNullOrEmpty(msgId) && msgId == lastMsgId)
                            {
                                deltaBurn = deltaBurn - lastMsgBurn + turnBurn;
                                deltaCacheCreate = deltaCacheCreate - lastMsgCacheCreate + cacheCreateTok;
                                AddDailyDelta(dailyDelta, lastMsgDay, -lastMsgBurn);
                                AddDailyDelta(dailyDelta, turnDay, turnBurn);
                                AddDailyDelta(hourlyDelta, lastMsgDayHour, -lastMsgBurn);
                                AddDailyDelta(hourlyDelta, turnDayHour, turnBurn);
                                lastMsgDay = turnDay;
                                lastMsgDayHour = turnDayHour;
                                lastMsgBurn = turnBurn;
                                lastMsgCacheCreate = cacheCreateTok;
                            }
                            else if (turnBurn > 0)
                            {
                                deltaBurn += turnBurn;
                                deltaCacheCreate += cacheCreateTok;
                                AddDailyDelta(dailyDelta, turnDay, turnBurn);
                                AddDailyDelta(hourlyDelta, turnDayHour, turnBurn);
                                newTurns++;
                                lastMsgId = msgId;
                                lastMsgDay = turnDay;
                                lastMsgDayHour = turnDayHour;
                                lastMsgBurn = turnBurn;
                                lastMsgCacheCreate = cacheCreateTok;
                            }
                        }
                    }
                }

                if (deltaBurn < 0) deltaBurn = 0;
                if (deltaCacheCreate < 0) deltaCacheCreate = 0;
                state["lastParsedOffset"] = fileLength;
                if (latestContext > 0) state["lastTokens"] = latestContext;
                if (isClaudeClient && !string.IsNullOrEmpty(detectedModel))
                {
                    state["lastModel"] = detectedModel;
                    isHeavy = TestHeavy(detectedModel, true);
                    state["isHeavy"] = isHeavy;
                }
                if (deltaCacheCreate > 0)
                    state["cacheCreateTokens"] = GetLong(state, "cacheCreateTokens", 0) + deltaCacheCreate;
                if (deltaBurn > 0)
                {
                    state["totalBurnTokens"] = GetLong(state, "totalBurnTokens", 0) + deltaBurn;
                    if (isHeavy)
                        state["heavyBurnTokens"] = GetLong(state, "heavyBurnTokens", 0) + deltaBurn;
                    state["parsedTurns"] = GetInt(state, "parsedTurns", 0) + newTurns;
                }
            }
            catch { }

            return deltaBurn;
        }

        static void UpdateDailyUsage(string stateDir, Dictionary<string, long> dailyDelta, Dictionary<string, long> hourlyDelta, bool isHeavy)
        {
            if (dailyDelta == null || dailyDelta.Count == 0) return;
            string path = Path.Combine(stateDir, "daily_usage.json");
            Mutex dm = null;
            bool dLocked = false;
            try
            {
                dm = new Mutex(false, "Local\\QuotaGuardDaily");
                try { dLocked = dm.WaitOne(1500); }
                catch (AbandonedMutexException) { dLocked = true; }
                if (!dLocked) return;

                var root = File.Exists(path) ? (TryParseDict(File.ReadAllText(path, Utf8NoBom)) ?? new Dictionary<string, object>()) : new Dictionary<string, object>();
                bool changed = false;
                foreach (var kv in dailyDelta)
                {
                    if (kv.Value <= 0 || string.IsNullOrWhiteSpace(kv.Key)) continue;
                    string dayKey = kv.Key;
                    Dictionary<string, object> entry = null;
                    object rawEntry;
                    if (root.TryGetValue(dayKey, out rawEntry))
                        entry = rawEntry as Dictionary<string, object>;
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
                        root[dayKey] = entry;
                    }
                    entry["burnTokens"] = GetLong(entry, "burnTokens", 0) + kv.Value;
                    if (isHeavy)
                        entry["heavyBurnTokens"] = GetLong(entry, "heavyBurnTokens", 0) + kv.Value;
                    changed = true;
                }
                if (hourlyDelta != null)
                {
                    foreach (var hkv in hourlyDelta)
                    {
                        if (hkv.Value <= 0 || string.IsNullOrWhiteSpace(hkv.Key)) continue;
                        int pipeIdx = hkv.Key.IndexOf('|');
                        if (pipeIdx <= 0 || pipeIdx + 1 >= hkv.Key.Length) continue;
                        string hDay = hkv.Key.Substring(0, pipeIdx);
                        string hHour = hkv.Key.Substring(pipeIdx + 1);
                        object rawEntry;
                        if (!root.TryGetValue(hDay, out rawEntry)) continue;
                        var entry = rawEntry as Dictionary<string, object>;
                        if (entry == null) continue;
                        Dictionary<string, object> hMap = null;
                        object rawH;
                        if (entry.TryGetValue("hourly", out rawH))
                            hMap = rawH as Dictionary<string, object>;
                        if (hMap == null)
                        {
                            hMap = new Dictionary<string, object>();
                            entry["hourly"] = hMap;
                        }
                        hMap[hHour] = GetLong(hMap, hHour, 0) + hkv.Value;
                        changed = true;
                    }
                }
                if (!changed) return;

                // Keep last 30 days only (Gregorian yyyy-MM-dd)
                if (root.Count > 35)
                {
                    var cutoff = FormatDayKey(DateTime.Now.AddDays(-30));
                    var toRemove = new List<string>();
                    foreach (var k in root.Keys)
                        if (string.CompareOrdinal(k, cutoff) < 0) toRemove.Add(k);
                    foreach (var k in toRemove) root.Remove(k);
                }

                string tmp = path + ".tmp";
                File.WriteAllText(tmp, Json.Serialize(root), Utf8NoBom);
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            catch { }
            finally
            {
                if (dLocked && dm != null) { try { dm.ReleaseMutex(); } catch { } }
                if (dm != null) dm.Dispose();
            }
        }

        static string CheckDailyBudgetAlert(string stateDir, long dailyBudget)
        {
            if (dailyBudget <= 0) return "";
            string path = Path.Combine(stateDir, "daily_usage.json");
            if (!File.Exists(path)) return "";
            Mutex dm = null;
            bool dLocked = false;
            try
            {
                dm = new Mutex(false, "Local\\QuotaGuardDaily");
                try { dLocked = dm.WaitOne(1500); }
                catch (AbandonedMutexException) { dLocked = true; }
                if (!dLocked) return "";

                var root = TryParseDict(File.ReadAllText(path, Utf8NoBom));
                if (root == null) return "";
                string today = FormatDayKey(DateTime.Now);
                object rawEntry;
                if (!root.TryGetValue(today, out rawEntry)) return "";
                var entry = rawEntry as Dictionary<string, object>;
                if (entry == null) return "";

                long burn = GetLong(entry, "burnTokens", 0);
                bool w100 = GetBool(entry, "warned100", false);
                bool w85 = GetBool(entry, "warned85", false);

                string trigger = "";
                if (burn >= dailyBudget && !w100)
                {
                    entry["warned100"] = true;
                    entry["warned85"] = true;
                    trigger = "100";
                }
                else if (burn >= (long)(dailyBudget * 0.85) && !w85)
                {
                    entry["warned85"] = true;
                    trigger = "85";
                }

                if (!string.IsNullOrEmpty(trigger))
                {
                    string tmp = path + ".tmp";
                    File.WriteAllText(tmp, Json.Serialize(root), Utf8NoBom);
                    if (File.Exists(path)) File.Replace(tmp, path, null);
                    else File.Move(tmp, path);
                }
                return trigger;
            }
            catch { return ""; }
            finally
            {
                if (dLocked && dm != null) { try { dm.ReleaseMutex(); } catch { } }
                if (dm != null) dm.Dispose();
            }
        }

        static string CheckDaily15MAlert(string stateDir)
        {
            const long threshold = 15000000L;
            string path = Path.Combine(stateDir, "daily_usage.json");
            if (!File.Exists(path)) return "";
            Mutex dm = null;
            bool dLocked = false;
            try
            {
                dm = new Mutex(false, "Local\\QuotaGuardDaily");
                try { dLocked = dm.WaitOne(1500); }
                catch (AbandonedMutexException) { dLocked = true; }
                if (!dLocked) return "";

                var root = TryParseDict(File.ReadAllText(path, Utf8NoBom));
                if (root == null) return "";
                string today = FormatDayKey(DateTime.Now);
                object rawEntry;
                if (!root.TryGetValue(today, out rawEntry)) return "";
                var entry = rawEntry as Dictionary<string, object>;
                if (entry == null) return "";

                long burn = GetLong(entry, "burnTokens", 0);
                bool warned = GetBool(entry, "warned15M", false);
                if (burn >= threshold && !warned)
                {
                    entry["warned15M"] = true;
                    string tmp = path + ".tmp";
                    File.WriteAllText(tmp, Json.Serialize(root), Utf8NoBom);
                    if (File.Exists(path)) File.Replace(tmp, path, null);
                    else File.Move(tmp, path);
                    return "100";
                }
                return "";
            }
            catch { return ""; }
            finally
            {
                if (dLocked && dm != null) { try { dm.ReleaseMutex(); } catch { } }
                if (dm != null) dm.Dispose();
            }
        }

        static string CheckDaily18MAlert(string stateDir)
        {
            const long threshold = 18000000L;
            string path = Path.Combine(stateDir, "daily_usage.json");
            if (!File.Exists(path)) return "";
            Mutex dm = null;
            bool dLocked = false;
            try
            {
                dm = new Mutex(false, "Local\\QuotaGuardDaily");
                try { dLocked = dm.WaitOne(1500); }
                catch (AbandonedMutexException) { dLocked = true; }
                if (!dLocked) return "";

                var root = TryParseDict(File.ReadAllText(path, Utf8NoBom));
                if (root == null) return "";
                string today = FormatDayKey(DateTime.Now);
                object rawEntry;
                if (!root.TryGetValue(today, out rawEntry)) return "";
                var entry = rawEntry as Dictionary<string, object>;
                if (entry == null) return "";

                long burn = GetLong(entry, "burnTokens", 0);
                bool warned = GetBool(entry, "warned18M", false);
                if (burn >= threshold && !warned)
                {
                    entry["warned18M"] = true;
                    string tmp = path + ".tmp";
                    File.WriteAllText(tmp, Json.Serialize(root), Utf8NoBom);
                    if (File.Exists(path)) File.Replace(tmp, path, null);
                    else File.Move(tmp, path);
                    return "100";
                }
                return "";
            }
            catch { return ""; }
            finally
            {
                if (dLocked && dm != null) { try { dm.ReleaseMutex(); } catch { } }
                if (dm != null) dm.Dispose();
            }
        }

        static string CheckDaily20MAlert(string stateDir)
        {
            const long threshold = 20000000L;
            string path = Path.Combine(stateDir, "daily_usage.json");
            if (!File.Exists(path)) return "";
            Mutex dm = null;
            bool dLocked = false;
            try
            {
                dm = new Mutex(false, "Local\\QuotaGuardDaily");
                try { dLocked = dm.WaitOne(1500); }
                catch (AbandonedMutexException) { dLocked = true; }
                if (!dLocked) return "";

                var root = TryParseDict(File.ReadAllText(path, Utf8NoBom));
                if (root == null) return "";
                string today = FormatDayKey(DateTime.Now);
                object rawEntry;
                if (!root.TryGetValue(today, out rawEntry)) return "";
                var entry = rawEntry as Dictionary<string, object>;
                if (entry == null) return "";

                long burn = GetLong(entry, "burnTokens", 0);
                bool warned = GetBool(entry, "warned20M", false);
                if (burn >= threshold && !warned)
                {
                    entry["warned20M"] = true;
                    string tmp = path + ".tmp";
                    File.WriteAllText(tmp, Json.Serialize(root), Utf8NoBom);
                    if (File.Exists(path)) File.Replace(tmp, path, null);
                    else File.Move(tmp, path);
                    return "100";
                }
                return "";
            }
            catch { return ""; }
            finally
            {
                if (dLocked && dm != null) { try { dm.ReleaseMutex(); } catch { } }
                if (dm != null) dm.Dispose();
            }
        }

        static bool TestHeavy(string model, bool isClaudeClient)
        {
            if (string.IsNullOrWhiteSpace(model)) return false;
            string n = model.ToLowerInvariant();
            if (Regex.IsMatch(n, @"flash|lite|haiku|mini|nano|sonar|placeholder|auto")) return false;
            // Gemini Helium defaults to High and uses >40% fewer output tokens than Hydrogen High; only Extra/xhigh is heavy.
            if (n.Contains("helium")) return Regex.IsMatch(n, @"(^|[^a-z])(?:xhigh|extra)([^a-z]|$)");
            if (Regex.IsMatch(n, @"(^|[^a-z])(?:high|xhigh|extra|opus|fable)([^a-z]|$)")) return true;
            if (Regex.IsMatch(n, @"claude|sonnet")) return !isClaudeClient;
            if (Regex.IsMatch(n, @"(^|[^a-z])(?:o1|o3|gpt-5)([^a-z]|$)")) return true;
            if (Regex.IsMatch(n, @"(^|[^a-z])(?:argon|carbon|pro)([^a-z]|$)") && !Regex.IsMatch(n, @"(^|[^a-z])(?:low|medium)([^a-z]|$)")) return true;
            return false;
        }

        static bool IsPlaceholderModel(string model)
        {
            string n = (model ?? "").ToLowerInvariant().Trim();
            return n.Length == 0 || n.Contains("placeholder") || n == "auto";
        }

        static string GetFamily(string model)
        {
            if (string.IsNullOrWhiteSpace(model)) return "";
            string n = model.ToLowerInvariant();
            if (n.Contains("claude") || n.Contains("sonnet") || n.Contains("opus") || n.Contains("fable") || n.Contains("haiku")) return "claude";
            if (n.Contains("gemini") || n.Contains("helium") || n.Contains("hydrogen") || n.Contains("neon") || n.Contains("argon") || n.Contains("carbon") || n.Contains("flash")) return "gemini";
            if (n.Contains("gpt") || n.Contains("o1") || n.Contains("o3")) return "openai";
            return "other";
        }

        static bool IsBrowseTool(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            string n = name.ToLowerInvariant();
            return n.StartsWith("browser_") || n == "read_url" || n == "web_search" || n == "google_search" || n == "search_web" || n == "webfetch" || n == "websearch" || n == "web_fetch";
        }

        static bool IsVisionTool(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            string n = name.ToLowerInvariant();
            return n.Contains("image") || n.Contains("screenshot") || n.Contains("vision");
        }

        static string GetToolName(Dictionary<string, object> hook)
        {
            object tc;
            if (hook.TryGetValue("toolCall", out tc) && tc is Dictionary<string, object>)
                return GetStr((Dictionary<string, object>)tc, "name", "");
            return GetStr(hook, "tool_name", "");
        }

        static string ToPersianDigits(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return s.Replace('0', '۰').Replace('1', '۱').Replace('2', '۲').Replace('3', '۳').Replace('4', '۴')
                    .Replace('5', '۵').Replace('6', '۶').Replace('7', '۷').Replace('8', '۸').Replace('9', '۹');
        }

        static string FormatTokensCompact(long tokens)
        {
            if (tokens >= 1000000L) return ToPersianDigits((tokens / 1000000.0).ToString("0.#", CultureInfo.InvariantCulture)) + " میلیون توکن";
            if (tokens >= 1000L) return ToPersianDigits(Math.Round(tokens / 1000.0).ToString("0", CultureInfo.InvariantCulture)) + " هزار توکن";
            return ToPersianDigits(tokens.ToString(CultureInfo.InvariantCulture)) + " توکن";
        }

        static string GetStateDir()
        {
            string env = Environment.GetEnvironmentVariable("PLUGIN_DATA");
            string dir;
            if (!string.IsNullOrWhiteSpace(env))
            {
                dir = env;
            }
            else
            {
                string agRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "antigravity");
                dir = Directory.Exists(agRoot)
                    ? Path.Combine(agRoot, "plugin_data", "quota-guard")
                    : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "state");
            }
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return dir;
        }

        static Dictionary<string, object> LoadConfig(string stateDir)
        {
            string strictFlag = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "strict.flag");
            var cfg = new Dictionary<string, object>
            {
                { "strictMode", File.Exists(strictFlag) },
                { "mutedUntil", "" },
                { "showPopups", true },
                { "warnTokens", 350000L },
                { "stopTokens", 700000L },
                { "warnSizeKB", 2048L },
                { "stopSizeKB", 4096L },
                { "warnSteps", 220 },
                { "browseLimit", 5 },
                { "heavySearchKB", 20L },
                { "visionLimit", 4 },
                { "bigOutputKB", 350L },
                { "pasteChars", 60000 },
                { "dailyBudgetTokens", 0L },
                { "warnHeavyModel", true },
                { "warnModelSwitch", true },
                { "warnOrchestrator", true }
            };
            string cfgPath = Path.Combine(stateDir, "config.json");
            if (File.Exists(cfgPath))
            {
                try
                {
                    var loaded = TryParseDict(File.ReadAllText(cfgPath, Utf8NoBom));
                    if (loaded != null)
                    {
                        var keys = new List<string>(cfg.Keys);
                        foreach (var k in keys)
                        {
                            object v;
                            if (loaded.TryGetValue(k, out v) && v != null)
                                cfg[k] = v;
                        }
                    }
                }
                catch { }
            }
            if (File.Exists(strictFlag)) cfg["strictMode"] = true;
            return cfg;
        }

        static bool IsMuted(Dictionary<string, object> cfg)
        {
            if (!GetBool(cfg, "showPopups", true)) return true;
            string untilStr = GetStr(cfg, "mutedUntil", "");
            if (string.IsNullOrWhiteSpace(untilStr)) return false;
            DateTimeOffset until;
            return DateTimeOffset.TryParse(untilStr, out until) && DateTimeOffset.UtcNow < until;
        }

        static string GetStatePath(string stateDir, string conversationId, string transcript)
        {
            string key;
            if (!string.IsNullOrEmpty(conversationId) && RxConvId.IsMatch(conversationId) && !RxReserved.IsMatch(conversationId))
                key = conversationId;
            else if (!string.IsNullOrEmpty(conversationId))
                key = "id_" + Sha256Hex(conversationId);
            else if (!string.IsNullOrEmpty(transcript))
                key = "path_" + Sha256Hex(transcript);
            else
                return null;
            return Path.Combine(stateDir, key + ".json");
        }

        static Dictionary<string, object> NewState()
        {
            return new Dictionary<string, object>
            {
                { "conversationId", "" },
                { "chatTitle", "" },
                { "accountEmail", "" },
                { "client", "antigravity" },
                { "isIde", false },
                { "cacheCreateTokens", 0L },
                { "lastModel", "" },
                { "isHeavy", false },
                { "lastTokens", 0L },
                { "totalBurnTokens", 0L },
                { "heavyBurnTokens", 0L },
                { "lastParsedOffset", 0L },
                { "parsedTurns", 0 },
                { "lastCritTokens", 0L },
                { "lastBurnWarnedTokens", 0L },
                { "lastPromptHash", "" },
                { "steps", 0 },
                { "warnedLong", false },
                { "warnedHeavy", false },
                { "warnedSwitch", false },
                { "switchCount", 0 },
                { "warnedOrch", false },
                { "warned100", false },
                { "warned250", false },
                { "warnedBrowse", false },
                { "warnedVision", false },
                { "warnedPaste", false },
                { "warnedCmd", false },
                { "mutedChat", false },
                { "browseCount", 0 },
                { "visionCount", 0 },
                { "cmdCount", 0 },
                { "fileReadKB", 0L },
                { "mcpCount", 0 },
                { "subagentCount", 0 },
                { "strictReason", "" },
                { "pendingBig", false },
                { "lastSeenSize", 0L },
                { "lastAlertAt", "" },
                { "lastEvent", "" },
                { "updatedAt", "" }
            };
        }

        static Dictionary<string, object> ReadState(string path)
        {
            var state = NewState();
            if (!File.Exists(path)) return state;
            try
            {
                var loaded = TryParseDict(File.ReadAllText(path, Utf8NoBom));
                if (loaded != null)
                {
                    var keys = new List<string>(state.Keys);
                    foreach (var k in keys)
                    {
                        object v;
                        if (loaded.TryGetValue(k, out v) && v != null)
                            state[k] = v;
                    }
                }
            }
            catch { return NewState(); }
            return state;
        }

        static void SaveState(string path, Dictionary<string, object> state)
        {
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tmp, Json.Serialize(state), Utf8NoBom);
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            finally
            {
                if (File.Exists(tmp)) { try { File.Delete(tmp); } catch { } }
            }
        }

        static void AppendHistory(string stateDir, Dictionary<string, object> entry)
        {
            string histPath = Path.Combine(stateDir, "history.jsonl");
            Mutex hm = null;
            bool hLocked = false;
            try
            {
                hm = new Mutex(false, "Local\\QuotaGuardHistory");
                try { hLocked = hm.WaitOne(1500); }
                catch (AbandonedMutexException) { hLocked = true; }
                if (!hLocked) return;

                File.AppendAllText(histPath, Json.Serialize(entry) + Environment.NewLine, Utf8NoBom);
                if (new FileInfo(histPath).Length > 262144)
                {
                    var all = File.ReadAllLines(histPath, Utf8NoBom);
                    if (all.Length > 250)
                    {
                        var keep = new string[200];
                        Array.Copy(all, all.Length - 200, keep, 0, 200);
                        File.WriteAllLines(histPath, keep, Utf8NoBom);
                    }
                }
            }
            catch { }
            finally
            {
                if (hLocked && hm != null) { try { hm.ReleaseMutex(); } catch { } }
                if (hm != null) hm.Dispose();
            }
        }

        static bool IsClaudePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string norm = path.Replace('/', '\\').ToLowerInvariant();
            return norm.Contains("\\.claude\\");
        }

        static bool IsIdePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string norm = path.Replace('/', '\\').ToLowerInvariant();
            return norm.Contains("\\antigravity-ide\\") || norm.EndsWith("\\antigravity-ide");
        }

        static string GetChatTitle(string conversationId)
        {
            if (string.IsNullOrWhiteSpace(conversationId)) return "";
            try
            {
                string ann = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "antigravity", "annotations", conversationId + ".pbtxt");
                if (!File.Exists(ann)) return "";
                string raw = File.ReadAllText(ann, Utf8NoBom);
                var m = RxTitle.Match(raw);
                if (m.Success)
                    return m.Groups[1].Value.Replace("\\\"", "\"").Replace("\\\\", "\\").Trim();
            }
            catch { }
            return "";
        }

        static string GetActiveAccountEmail()
        {
            try
            {
                string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Antigravity", "app_storage.json");
                if (!File.Exists(p)) return "";
                string raw = File.ReadAllText(p, Utf8NoBom);
                var m = RxLastLogin.Match(raw);
                if (m.Success) return m.Groups[1].Value.Trim();
            }
            catch { }
            return "";
        }

        static string GetPromptHint(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            string clean = Regex.Replace(text, @"\s+", " ").Trim();
            return clean.Length > 75 ? clean.Substring(0, 72) + "..." : clean;
        }

        static long GetFileLength(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return 0L;
            try { return new FileInfo(path).Length; } catch { return 0L; }
        }

        static string Sha256Hex(string val)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(val ?? ""));
                return BitConverter.ToString(hash).Replace("-", "");
            }
        }

        static Dictionary<string, object> TryParseDict(string raw)
        {
            try { return Json.Deserialize<Dictionary<string, object>>(raw); }
            catch { return null; }
        }

        static string GetStr(Dictionary<string, object> d, string key, string def)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return Convert.ToString(v);
            return def;
        }

        static bool GetBool(Dictionary<string, object> d, string key, bool def)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                try { return Convert.ToBoolean(v); } catch { }
            }
            return def;
        }

        static int GetInt(Dictionary<string, object> d, string key, int def)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                try { return Convert.ToInt32(v); } catch { }
            }
            return def;
        }

        static long GetLong(Dictionary<string, object> d, string key, long def)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                try { return Convert.ToInt64(v); } catch { }
            }
            return def;
        }
    }
}
