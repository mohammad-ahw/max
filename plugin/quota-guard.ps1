# o:\OpenCode\AntiGravity\quota-guard\plugin\quota-guard.ps1
# منطق بهینه‌شده هشدار (بدون مزاحمت در چت‌های سبک) + ارسال جزئیات توکن‌سوزی برای داشبورد ادمین.
# برای آنتی گرویتی همیشه {} برمی گردد. metadata و terminationBehavior ممنوع است.
$ErrorActionPreference = 'Stop'
$script:eventName = ''

function Write-Utf8([string]$Text) {
    $utf8 = New-Object System.Text.UTF8Encoding $false
    $bytes = $utf8.GetBytes($Text)
    $stdout = [Console]::OpenStandardOutput()
    $stdout.Write($bytes, 0, $bytes.Length)
    $stdout.Flush()
}

function Send-PipePayload([string]$JsonPayload, [string]$FallbackText, [bool]$ShowFallback) {
    if ([string]::IsNullOrWhiteSpace($JsonPayload)) { return }
    $exe = Join-Path $PSScriptRoot 'QuotaGuard.exe'
    if ((Test-Path -LiteralPath $exe) -and -not (Get-Process -Name QuotaGuard -ErrorAction SilentlyContinue)) {
        try { Start-Process -FilePath $exe -WorkingDirectory $PSScriptRoot -WindowStyle Hidden | Out-Null } catch {}
    }
    $sent = $false
    foreach ($attempt in 1..3) {
        $pipe = $null
        try {
            $pipe = New-Object System.IO.Pipes.NamedPipeClientStream '.', 'QuotaGuardAlert', ([System.IO.Pipes.PipeDirection]::Out)
            $pipe.Connect(350)
            $bytes = [System.Text.Encoding]::UTF8.GetBytes($JsonPayload)
            $pipe.Write($bytes, 0, $bytes.Length)
            $pipe.Flush()
            $sent = $true
            break
        } catch {
            Start-Sleep -Milliseconds 90
        } finally {
            if ($pipe) { $pipe.Dispose() }
        }
    }
    if ($sent -or -not $ShowFallback -or [string]::IsNullOrWhiteSpace($FallbackText)) { return }
    $payload = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($FallbackText))
    $dialog = "Add-Type -AssemblyName System.Windows.Forms; [Windows.Forms.MessageBox]::Show([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('$payload')), 'مکث', 'OK', 'Warning') | Out-Null"
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($dialog))
    Start-Process powershell.exe -ArgumentList "-NoProfile -STA -EncodedCommand $encoded" -WindowStyle Hidden | Out-Null
}

function Test-Heavy([string]$Model) {
    if ([string]::IsNullOrWhiteSpace($Model)) { return $false }
    $name = $Model.ToLowerInvariant()
    if ($name -match 'flash|lite|haiku|sonar|placeholder|auto') { return $false }
    # Gemini Helium defaults to High and uses >40% fewer output tokens than Hydrogen High; only Extra/xhigh is heavy.
    if ($name -match 'helium') { return ($name -match '(^|[^a-z])(?:xhigh|extra)([^a-z]|$)') }
    if ($name -match '(^|[^a-z])(?:high|xhigh|extra|opus)([^a-z]|$)') { return $true }
    if ($name -match 'claude|sonnet') { return $true }
    if ($name -match '(?:^|[^a-z])(?:argon|carbon)(?:$|[^a-z])' -and $name -notmatch '(?:^|[^a-z])(?:low|medium)(?:$|[^a-z])') { return $true }
    return $false
}

function Get-Family([string]$Model) {
    if ([string]::IsNullOrWhiteSpace($Model)) { return '' }
    $name = $Model.ToLowerInvariant()
    if ($name -match 'claude|sonnet|opus') { return 'claude' }
    if ($name -match 'gemini|helium|hydrogen|neon|argon|carbon|flash') { return 'gemini' }
    return 'other'
}

function Test-BrowseTool([string]$Name) {
    if ([string]::IsNullOrWhiteSpace($Name)) { return $false }
    return $Name.ToLowerInvariant() -match '^(browser_|read_url$|web_search$|google_search$|search_web$)'
}

function Test-VisionTool([string]$Name) {
    if ([string]::IsNullOrWhiteSpace($Name)) { return $false }
    return $Name.ToLowerInvariant() -match 'image|screenshot|vision'
}

function Get-StateDir {
    $stateDir = $env:PLUGIN_DATA
    if ([string]::IsNullOrWhiteSpace($stateDir)) {
        $agRoot = Join-Path $env:USERPROFILE '.gemini\antigravity'
        if (Test-Path -LiteralPath $agRoot) {
            $stateDir = Join-Path $agRoot 'plugin_data\quota-guard'
        } else {
            $stateDir = Join-Path $PSScriptRoot 'state'
        }
    }
    if (-not (Test-Path -LiteralPath $stateDir)) {
        New-Item -ItemType Directory -Path $stateDir -Force | Out-Null
    }
    return $stateDir
}

function Get-Config([string]$StateDir) {
    $cfg = @{
        machineId = [string]$env:COMPUTERNAME
        strictMode = (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'strict.flag'))
        mutedUntil = ''
        showPopups = $true
        warnTokens = 350000L
        stopTokens = 700000L
        warnSizeKB = 2048L
        stopSizeKB = 4096L
        warnSteps = 220
        browseLimit = 5
        heavySearchKB = 20L
        visionLimit = 4
        bigOutputKB = 350L
        pasteChars = 60000
        warnHeavyModel = $true
        warnModelSwitch = $true
        warnOrchestrator = $true
    }
    $cfgPath = Join-Path $StateDir 'config.json'
    if (Test-Path -LiteralPath $cfgPath) {
        try {
            $loaded = Get-Content -LiteralPath $cfgPath -Raw -Encoding UTF8 | ConvertFrom-Json
            foreach ($key in @($cfg.Keys)) {
                if ($loaded.PSObject.Properties.Name -contains $key -and $null -ne $loaded.$key) {
                    $cfg[$key] = $loaded.$key
                }
            }
        } catch {}
    }
    if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'strict.flag')) {
        $cfg.strictMode = $true
    }
    return $cfg
}

function Test-Muted($Config) {
    if (-not [bool]$Config.showPopups) { return $true }
    $untilStr = [string]$Config.mutedUntil
    if ([string]::IsNullOrWhiteSpace($untilStr)) { return $false }
    try {
        $until = [DateTimeOffset]::Parse($untilStr)
        return ([DateTimeOffset]::UtcNow -lt $until)
    } catch {
        return $false
    }
}

function Get-Hash([string]$Value) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Value))).Replace('-', '') }
    finally { $sha.Dispose() }
}

function Get-StatePath([string]$StateDir, [string]$ConversationId, [string]$Transcript) {
    if ($ConversationId -cmatch '^[a-zA-Z0-9-]{1,120}$' -and
        $ConversationId -notmatch '^(con|prn|aux|nul|com[0-9]|lpt[0-9])$') {
        $key = $ConversationId
    } elseif ($ConversationId) {
        $key = 'id_' + (Get-Hash $ConversationId)
    } elseif ($Transcript) {
        $key = 'path_' + (Get-Hash $Transcript)
    } else {
        return $null
    }
    return Join-Path $StateDir ($key + '.json')
}

function New-State {
    return @{
        conversationId = ''
        chatTitle = ''
        accountEmail = ''
        lastModel = ''
        isHeavy = $false
        lastTokens = 0L
        steps = 0
        warnedLong = $false
        warnedHeavy = $false
        warnedSwitch = $false
        warnedOrch = $false
        warned100 = $false
        warned250 = $false
        warnedBrowse = $false
        warnedVision = $false
        warnedPaste = $false
        warnedCmd = $false
        mutedChat = $false
        browseCount = 0
        visionCount = 0
        cmdCount = 0
        fileReadKB = 0L
        mcpCount = 0
        subagentCount = 0
        strictReason = ''
        pendingBig = $false
        lastSeenSize = 0L
        lastAlertAt = ''
        lastEvent = ''
        updatedAt = ''
    }
}

function Get-ActiveAccountEmail {
    try {
        $storagePath = Join-Path $env:APPDATA 'Antigravity\app_storage.json'
        if (-not (Test-Path -LiteralPath $storagePath)) { return '' }
        $raw = [IO.File]::ReadAllText($storagePath, [Text.UTF8Encoding]::new($false))
        $m = [regex]::Match($raw, '"agy\.onboarding\.lastLoginUsername"\s*:\s*"([^"]+)"')
        if ($m.Success) { return $m.Groups[1].Value.Trim() }
    } catch { }
    return ''
}

function Read-State([string]$Path) {
    $state = New-State
    if (-not (Test-Path -LiteralPath $Path)) { return $state }
    try {
        $loaded = Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
        foreach ($key in @($state.Keys)) {
            if ($loaded.PSObject.Properties.Name -contains $key -and $null -ne $loaded.$key) {
                $state[$key] = $loaded.$key
            }
        }
    } catch {
        return (New-State)
    }
    return $state
}

function Save-State([string]$Path, $State) {
    $temp = $Path + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
    try {
        [IO.File]::WriteAllText($temp, ($State | ConvertTo-Json -Compress), [Text.UTF8Encoding]::new($false))
        if ([IO.File]::Exists($Path)) { [IO.File]::Replace($temp, $Path, [System.Management.Automation.Language.NullString]::Value) }
        else { [IO.File]::Move($temp, $Path) }
    } finally { if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) } }
}

function Append-History([string]$StateDir, $Entry) {
    $histPath = Join-Path $StateDir 'history.jsonl'
    $hMutex = [Threading.Mutex]::new($false, 'Local\QuotaGuardHistory')
    $hLocked = $false
    try {
        try { $hLocked = $hMutex.WaitOne(1500) } catch [Threading.AbandonedMutexException] { $hLocked = $true }
        if (-not $hLocked) { return }
        $line = ($Entry | ConvertTo-Json -Compress) + [Environment]::NewLine
        [IO.File]::AppendAllText($histPath, $line, [Text.UTF8Encoding]::new($false))
        if ((Get-Item -LiteralPath $histPath).Length -gt 262144) {
            $all = [IO.File]::ReadAllLines($histPath, [Text.UTF8Encoding]::new($false))
            if ($all.Length -gt 250) {
                $keep = $all[($all.Length - 200)..($all.Length - 1)]
                [IO.File]::WriteAllLines($histPath, $keep, [Text.UTF8Encoding]::new($false))
            }
        }
    } catch {}
    finally {
        if ($hLocked) { $hMutex.ReleaseMutex() }
        if ($hMutex) { $hMutex.Dispose() }
    }
}

function Get-ToolName($Hook) {
    if ($Hook.PSObject.Properties.Name -contains 'toolCall' -and $Hook.toolCall) {
        return [string]$Hook.toolCall.name
    }
    return ''
}

function Get-TranscriptLength([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { return 0L }
    if (-not (Test-Path -LiteralPath $Path)) { return 0L }
    return (Get-Item -LiteralPath $Path).Length
}

function Get-LastTokens([string]$Path, [long]$Length) {
    if ([string]::IsNullOrWhiteSpace($Path) -or $Length -le 0) { return 0L }
    $stream = $null
    try {
        $take = [Math]::Min($Length, 2097152L)
        $stream = New-Object System.IO.FileStream($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        $null = $stream.Seek($Length - $take, [IO.SeekOrigin]::Begin)
        $buffer = New-Object byte[] ([int]$take)
        $read = 0
        while ($read -lt $take) {
            $chunk = $stream.Read($buffer, $read, [int]$take - $read)
            if ($chunk -eq 0) { break }
            $read += $chunk
        }
        $text = [Text.Encoding]::UTF8.GetString($buffer, 0, $read)
        $inputField = [regex]::Match($text, '(?<!\\)"input_tokens"\s*:\s*(\d+)', [Text.RegularExpressions.RegexOptions]::RightToLeft)
        while ($inputField.Success) {
            $start = $text.LastIndexOf('{', $inputField.Index)
            $end = $text.IndexOf('}', $inputField.Index)
            if ($start -ge 0 -and $end -gt $start -and $end - $start -le 8192) {
                $fields = $text.Substring($start + 1, $end - $start - 1)
                if ($fields -notmatch '[{}]') {
                    $cache = [regex]::Match($fields, '(?<!\\)"cache_read_tokens"\s*:\s*(\d+)')
                    $total = [long]$inputField.Groups[1].Value
                    if ($cache.Success) { $total += [long]$cache.Groups[1].Value }
                    return $total
                }
            }
            $inputField = $inputField.NextMatch()
        }
        return 0L
    } catch {
        return 0L
    } finally {
        if ($stream) { $stream.Dispose() }
    }
}

function Get-PromptHint([string]$Text) {
    if ([string]::IsNullOrWhiteSpace($Text)) { return '' }
    $clean = ($Text -replace '\s+', ' ').Trim()
    if ($clean.Length -gt 75) { return $clean.Substring(0, 72) + '...' }
    return $clean
}

function Get-ChatTitle([string]$ConversationId) {
    if ([string]::IsNullOrWhiteSpace($ConversationId)) { return '' }
    try {
        $ann = Join-Path $env:USERPROFILE ('.gemini\antigravity\annotations\' + $ConversationId + '.pbtxt')
        if (-not (Test-Path -LiteralPath $ann)) { return '' }
        $raw = Get-Content -LiteralPath $ann -Raw -Encoding UTF8
        $m = [regex]::Match($raw, 'title:"((?:\\.|[^"\\])*)"')
        if ($m.Success) {
            return ($m.Groups[1].Value -replace '\\"', '"' -replace '\\\\', '\').Trim()
        }
    } catch {}
    return ''
}

$locked = $false
$mutex = $null
try {
    $raw = [Console]::In.ReadToEnd()
    if ([string]::IsNullOrWhiteSpace($raw)) {
        Write-Utf8 '{}'
        exit 0
    }

    $hook = $raw | ConvertFrom-Json
    $script:eventName = [string]$hook.hookEventName
    $conversationId = [string]$hook.conversationId
    if ($script:eventName -notin @('', 'PostToolUse','SessionStart','PreInvocation','Stop')) { Write-Utf8 '{}'; exit 0 }

    $stateDir = Get-StateDir
    $cfg = Get-Config $stateDir
    $statePath = Get-StatePath $stateDir $conversationId ([string]$hook.transcriptPath)
    if (-not $statePath) { Write-Utf8 '{}'; exit 0 }

    $mutex = [Threading.Mutex]::new($false, ('Local\QuotaGuardState-' + (Get-Hash $statePath.ToLowerInvariant())))
    try { $locked = $mutex.WaitOne(3500) }
    catch [Threading.AbandonedMutexException] { $locked = $true }
    if (-not $locked) { Write-Utf8 '{}'; exit 0 }

    $state = Read-State $statePath
    if (-not [string]::IsNullOrWhiteSpace($conversationId)) {
        $state.conversationId = $conversationId
        $resolvedTitle = Get-ChatTitle $conversationId
        if (-not [string]::IsNullOrWhiteSpace($resolvedTitle)) { $state.chatTitle = $resolvedTitle }
    }
    $nowIso = [DateTimeOffset]::Now.ToString('o')
    $state.updatedAt = $nowIso
    $state.lastEvent = $script:eventName
    $activeEmail = Get-ActiveAccountEmail
    if (-not [string]::IsNullOrWhiteSpace($activeEmail)) { $state.accountEmail = $activeEmail }

    if ($script:eventName -eq 'PostToolUse') {
        $toolName = Get-ToolName $hook
        $toolLower = $toolName.ToLowerInvariant()
        $after = Get-TranscriptLength ([string]$hook.transcriptPath)
        $before = [int64]$state.lastSeenSize
        $delta = if ($before -gt 0 -and $after -gt $before) { $after - $before } else { 0L }

        # فقط جست‌وجوهای پرمصرف که حجم قابل توجهی به چت اضافه می‌کنند شمارش می‌شوند
        $heavySearchBytes = [long]$cfg.heavySearchKB * 1024L
        if (Test-BrowseTool $toolName) {
            if ($delta -ge $heavySearchBytes -or ($before -eq 0 -and $toolLower -match '^(browser_|read_url$)')) {
                $state.browseCount = [int]$state.browseCount + 1
            }
        }
        if (Test-VisionTool $toolName) { $state.visionCount = [int]$state.visionCount + 1 }
        if ($toolLower -eq 'run_command') { $state.cmdCount = [int]$state.cmdCount + 1 }
        if ($toolLower -match '^(view_file|read_file)$' -and $delta -gt 0) {
            $state.fileReadKB = [int64]$state.fileReadKB + [long][Math]::Round($delta / 1024.0)
        }
        if ($toolLower -match '^mcp_') { $state.mcpCount = [int]$state.mcpCount + 1 }
        if ($toolLower -match '^(invoke_subagent|run_workflow|swarm)$') { $state.subagentCount = [int]$state.subagentCount + 1 }

        $bigThreshold = [long]$cfg.bigOutputKB * 1024L
        if ($delta -ge $bigThreshold) {
            $state.pendingBig = $true
        }
        if ($after -gt 0) { $state.lastSeenSize = $after }
        Save-State $statePath $state

        $telemetry = @{
            type = 'telemetry'
            conversationId = [string]$state.conversationId
            chatTitle = [string]$state.chatTitle
            accountEmail = [string]$state.accountEmail
            model = [string]$state.lastModel
            isHeavy = [bool]$state.isHeavy
            tokens = [long]$state.lastTokens
            sizeBytes = [long]$state.lastSeenSize
            steps = [int]$state.steps
            browseCount = [int]$state.browseCount
            visionCount = [int]$state.visionCount
            cmdCount = [int]$state.cmdCount
            fileReadKB = [int64]$state.fileReadKB
            mcpCount = [int]$state.mcpCount
            subagentCount = [int]$state.subagentCount
        } | ConvertTo-Json -Compress
        Send-PipePayload $telemetry '' $false
        Write-Utf8 '{}'
        exit 0
    }

    if ($script:eventName -eq 'Stop') {
        $transcriptStop = [string]$hook.transcriptPath
        $sizeStop = Get-TranscriptLength $transcriptStop
        $tokensStop = Get-LastTokens $transcriptStop $sizeStop
        if ($sizeStop -gt 0) { $state.lastSeenSize = $sizeStop }
        if ($tokensStop -gt 0) { $state.lastTokens = $tokensStop }
        Save-State $statePath $state

        $silentReason = ''
        if ([int]$state.subagentCount -ge 2) { $silentReason = 'اجرای چند ساب‌ایجنت / ورک‌فلو در یک نشست' }
        elseif ([int]$state.mcpCount -ge 4) { $silentReason = 'فراخوانی مکرر ابزارهای MCP' }
        elseif ([int64]$state.fileReadKB -ge 200) { $silentReason = 'فایل‌خوانی حجیم در گفتگو' }

        $telemetryStop = @{
            type = 'telemetry'
            conversationId = [string]$state.conversationId
            chatTitle = [string]$state.chatTitle
            accountEmail = [string]$state.accountEmail
            model = [string]$state.lastModel
            isHeavy = [bool]$state.isHeavy
            tokens = [long]$state.lastTokens
            sizeBytes = [long]$state.lastSeenSize
            steps = [int]$state.steps
            browseCount = [int]$state.browseCount
            visionCount = [int]$state.visionCount
            cmdCount = [int]$state.cmdCount
            fileReadKB = [int64]$state.fileReadKB
            mcpCount = [int]$state.mcpCount
            subagentCount = [int]$state.subagentCount
            burnReason = $silentReason
        } | ConvertTo-Json -Compress
        Send-PipePayload $telemetryStop '' $false
        Write-Utf8 '{}'
        exit 0
    }

    $model = ([string]$hook.modelName).Trim()
    $steps = 0
    if ($hook.PSObject.Properties.Name -contains 'initialNumSteps' -and $null -ne $hook.initialNumSteps) {
        $steps = [int]$hook.initialNumSteps
    }

    $transcript = [string]$hook.transcriptPath
    $size = Get-TranscriptLength $transcript
    $tokens = Get-LastTokens $transcript $size
    $userText = [string]$hook.lastUserInput
    $promptHint = Get-PromptHint $userText

    # برای تمام سیستم‌ها به جز MSI، تمام آستانه‌های هشدار و مصرف ۱/۴ (۲۵٪) کمتر می‌شوند.
    # در حالت هشدار سخت‌گیرانه نیز ۲۰٪ دیگر از همه آستانه‌ها کم می‌شود.
    $machineName = ([string]$cfg.machineId).Trim()
    if ([string]::IsNullOrWhiteSpace($machineName)) { $machineName = ([string]$env:COMPUTERNAME).Trim() }
    $machineScale = if ($machineName -ieq 'MSI') { 1.0 } else { 0.75 }
    $strictScale = if ([bool]$cfg.strictMode) { 0.80 } else { 1.0 }
    $effScale = $machineScale * $strictScale

    $warnBytes = [long][Math]::Round([long]$cfg.warnSizeKB * 1024L * $effScale)
    $stopBytes = [long][Math]::Round([long]$cfg.stopSizeKB * 1024L * $effScale)
    $warnSteps = [Math]::Max(1, [int][Math]::Round([int]$cfg.warnSteps * $effScale))
    $warnTokens = [long][Math]::Round([long]$cfg.warnTokens * $effScale)

    # For the neon model, trigger the long-chat alarm earlier.
    if ($model -match '(?i)neon') {
        $warnBytes = [Math]::Max(1024L, [long]($warnBytes / 2))
        $warnSteps = [Math]::Max(1, [int]($warnSteps / 2))
    }
    $stopTokens = [long][Math]::Round([long]$cfg.stopTokens * $effScale)

    # آستانه‌های منطقی برای جلوگیری از هشدار بی‌مورد در چت‌های عادی و کوتاه
    $hasContextBytes = [long][Math]::Round(786432L * $effScale)
    $hasContextTokens = [long][Math]::Round(220000L * $effScale)
    $hasContextSteps = [Math]::Max(1, [int][Math]::Round(140 * $effScale))
    $heavyContextBytes = [long][Math]::Round(1048576L * $effScale)
    $heavyContextTokens = [long][Math]::Round(280000L * $effScale)
    $heavyContextSteps = [Math]::Max(1, [int][Math]::Round(160 * $effScale))

    $hasContext = ($size -ge $hasContextBytes) -or ($tokens -ge $hasContextTokens) -or ($steps -ge $hasContextSteps)
    $heavyContext = ($size -ge $heavyContextBytes) -or ($tokens -ge $heavyContextTokens) -or ($steps -ge $heavyContextSteps)

    $isLong = ($size -ge $warnBytes) -or ($steps -ge $warnSteps)
    $isVeryLong = $size -ge $stopBytes
    $isHeavy = Test-Heavy $model

    $orchestratorPattern = '(?i)(?:^|[^a-z0-9])orchestrator(?:$|[^a-z0-9])'
    $orchestrating = $model -match $orchestratorPattern
    if ($orchestrating) { $isHeavy = $false }
    $previous = [string]$state.lastModel
    $enteredOrchestrator = $orchestrating -and ($previous -notmatch $orchestratorPattern) -and $hasContext
    $previousReal = -not [string]::IsNullOrWhiteSpace($previous) -and $previous.ToLowerInvariant() -notmatch 'placeholder|^auto$'
    $currentReal = -not [string]::IsNullOrWhiteSpace($model) -and $model.ToLowerInvariant() -notmatch 'placeholder|^auto$'
    $switched = $previousReal -and $currentReal -and ($previous.ToLowerInvariant() -ne $model.ToLowerInvariant()) -and $hasContext
    $familyChanged = $switched -and ((Get-Family $previous) -ne (Get-Family $model)) -and -not [string]::IsNullOrWhiteSpace((Get-Family $model))

    $strict = [bool]$cfg.strictMode
    $stopForSize = $isHeavy -and ($isVeryLong -or ($familyChanged -and $isLong))
    $stopForTokens = $tokens -ge $stopTokens
    $reason = ''
    if ($stopForTokens) { $reason = 'tokens' }
    elseif ($stopForSize) { $reason = 'size' }
    $stop = $script:eventName -eq 'PreInvocation' -and $strict -and $reason -and $reason -ne $state.strictReason

    $handoffPrompt = 'نتیجه کار، تصمیم‌های گرفته‌شده، فایل‌های تغییریافته و قدم بعدی را در ۵ خط خلاصه کن تا با آن یک گفتگوی تازه باز کنم.'
    $lines = New-Object System.Collections.Generic.List[string]
    $headline = ''
    $suggestion = ''
    $actionLabel = 'کپی پرامپت خلاصه‌سازی'
    $actionPrompt = $handoffPrompt
    $burnReason = ''
    $tone = 'amber'
    $tag = 'مصرف بالا'

    if ($enteredOrchestrator -and [bool]$cfg.warnOrchestrator -and -not [bool]$state.warnedOrch) {
        $lines.Add('حالت خودکار جابه‌جایی بین مدل‌ها روی این گفتگوی پرحجم فعال شده که باعث بازخوانی مکرر سابقه می‌شود.')
        $state.warnedOrch = $true
        $tone = 'blue'
        $tag = 'جابه‌جایی مدل‌ها'
        $headline = 'فعال شدن هماهنگ‌کننده مدل‌ها'
        $burnReason = 'فعال‌سازی جابه‌جایی خودکار مدل روی چت پرحجم'
        $suggestion = 'برای کارهای مشخص و تک‌مرحله‌ای، یک مدل ثابت انتخاب کن تا مصرف قابل کنترل بماند.'
    }

    $tokenLine = $false
    if ($tokens -ge $stopTokens -and -not [bool]$state.warned250) {
        $lines.Add('مصرف این گفتگو به حد بحرانی رسیده و هر پیام جدید سهمیه بسیار زیادی می‌برد.')
        $state.warned250 = $true
        $state.warned100 = $true
        $tokenLine = $true
        $tone = 'clay'
        $tag = 'بحرانی'
        $headline = 'مصرف این گفتگو بحرانی شده'
        $burnReason = 'رسیدن گفتگو به حد بحرانی مصرف'
        $suggestion = 'بهتر است خلاصه کار را بگیری و ادامه مسیر را در یک گفتگوی تازه پیش ببری.'
    } elseif ($tokens -ge $warnTokens -and -not [bool]$state.warned100) {
        $lines.Add('مصرف این گفتگو زیاد شده و در هر پاسخ، بخش بزرگی از سابقه قبلی دوباره پردازش می‌شود.')
        $state.warned100 = $true
        $tokenLine = $true
        $tone = 'amber'
        $tag = 'مصرف بالا'
        $headline = 'مصرف این گفتگو زیاد شده'
        $burnReason = 'انباشت زیاد حجم گفتگو'
        $suggestion = 'اگر کار بعدی به بحث قبل وابسته نیست، یک گفتگوی جدید باز کن تا سهمیه کمتری مصرف شود.'
    }

    if ($isLong -and -not [bool]$state.warnedLong -and -not $tokenLine) {
        $lines.Add('این گفتگو طولانی شده و در هر پیام جدید، تمام سابقه قبلی دوباره بررسی می‌شود.')
        $tone = 'amber'
        $tag = 'چت طولانی'
        if (-not $headline) { $headline = 'این گفتگو طولانی شده' }
        if (-not $burnReason) { $burnReason = 'طولانی شدن گفتگو و سنگینی تاریخچه' }
        if (-not $suggestion) { $suggestion = 'برای موضوع جدید چت تازه باز کن یا با یک خلاصه کوتاه ادامه کار را منتقل کن.' }
    }

    # مدل پرمصرف فقط وقتی هشدار می‌دهد که گفتگو از مرحله تازه عبور کرده باشد (نه در پیام اول!)
    if ($isHeavy -and $heavyContext -and [bool]$cfg.warnHeavyModel -and -not [bool]$state.warnedHeavy) {
        $lines.Add('در حال حاضر مدل سنگین روی یک گفتگوی پرحجم فعال است که سهمیه را چند برابر سریع‌تر مصرف می‌کند.')
        $state.warnedHeavy = $true
        if ($tone -ne 'clay') { $tone = 'amber'; $tag = 'مدل سنگین' }
        if (-not $headline) { $headline = 'مدل سنگین روی چت پرحجم' }
        if (-not $burnReason) { $burnReason = 'استفاده از مدل سنگین در گفتگوی پرحجم' }
        if (-not $suggestion) { $suggestion = 'برای ویرایش‌های ساده و کارهای روزمره، مدل سبک‌تری انتخاب کن.' }
    }

    if ($switched -and [bool]$cfg.warnModelSwitch -and -not $orchestrating -and (-not [bool]$state.warnedSwitch -or $familyChanged)) {
        $lines.Add('مدل وسط یک گفتگوی دارای سابقه تغییر کرده؛ مدل جدید ناچار است کل تاریخچه قبلی را از نو بخواند.')
        $state.warnedSwitch = $true
        if ($tone -ne 'clay') { $tone = 'blue'; $tag = 'تغییر مدل' }
        if (-not $headline) { $headline = 'تغییر مدل وسط گفتگو' }
        if (-not $burnReason) { $burnReason = 'تغییر مدل وسط گفتگوی پرحجم' }
        if (-not $suggestion) { $suggestion = 'اگر ادامه کار به بحث قبلی نیاز دارد، یک خلاصه کوتاه همراه پیامت بفرست یا چت تازه باز کن.' }
    }

    if ([int]$state.browseCount -ge [int]$cfg.browseLimit -and -not [bool]$state.warnedBrowse) {
        $lines.Add('چند جست‌وجوی سنگین وب در این گفتگو انجام شده و متن صفحات در تاریخچه انباشته شده‌اند.')
        $state.warnedBrowse = $true
        if ($tone -ne 'clay') { $tone = 'blue'; $tag = 'جست‌وجوی زیاد' }
        if (-not $headline) { $headline = 'جست‌وجوهای وب زیاد شده' }
        $burnReason = 'تجمع نتایج جست‌وجوهای متعدد وب'
        $suggestion = 'اگر اطلاعات کافی پیدا شده، از دستیار بخواه دیگر جست‌وجوی جدید نکند و با همین منابع پاسخ دهد.'
        $actionLabel = 'کپی دستور استفاده از همین منابع'
        $actionPrompt = 'دیگر جست‌وجوی جدید انجام نده و فقط بر اساس همین منابعی که تا الان پیدا کردی، پاسخ دقیق و خلاصه بده.'
    }

    if ([int]$state.visionCount -ge [int]$cfg.visionLimit -and -not [bool]$state.warnedVision) {
        $lines.Add('چند تصویر در این گفتگو بررسی شده که حجم و مصرف هر پیام بعدی را به‌شدت بالا می‌برد.')
        $state.warnedVision = $true
        if ($tone -ne 'clay') { $tone = 'blue'; $tag = 'بررسی تصویر' }
        if (-not $headline) { $headline = 'تصاویر متعدد در یک گفتگو' }
        if (-not $burnReason) { $burnReason = 'ارسال چند تصویر در یک گفتگو' }
        if (-not $suggestion) { $suggestion = 'در پیام‌های بعدی فقط بخش مهم تصویر را ارسال کن یا پس از اتمام بررسی، چت تازه باز کن.' }
    }

    if ([int]$state.cmdCount -ge 20 -and $steps -ge 10 -and -not [bool]$state.warnedCmd) {
        $lines.Add('چند بار پشت سر هم دستور و خطا در این گفتگو تکرار شده و تاریخچه را سریع سنگین کرده است.')
        $state.warnedCmd = $true
        if ($tone -ne 'clay') { $tone = 'amber'; $tag = 'تکرار خطا' }
        if (-not $headline) { $headline = 'تکرار زیاد اجرای دستورات' }
        if (-not $burnReason) { $burnReason = 'تکرار اجرای دستور و خطا در یک گفتگو' }
        if (-not $suggestion) { $suggestion = 'قبل از اجرای دوباره، از دستیار بخواه فقط علت اصلی خطا را کوتاه توضیح دهد.' }
        if ($actionPrompt -eq $handoffPrompt) {
            $actionLabel = 'کپی دستور توضیح علت خطا'
            $actionPrompt = 'قبل از اجرای دستور جدید یا تغییر کد، فقط علت اصلی این خطا و راه‌حل پیشنهادی‌ات را در ۳ خط ساده توضیح بده.'
        }
    }

    if ([bool]$state.pendingBig) {
        $lines.Add('نتیجه ابزار اخیر حجم بسیار زیادی به این گفتگو اضافه کرد که روی مصرف پیام‌های بعدی اثر می‌گذارد.')
        $state.pendingBig = $false
        if ($tone -ne 'clay') { $tone = 'amber'; $tag = 'خروجی حجیم' }
        if (-not $headline) { $headline = 'خروجی بسیار حجیم در گفتگو' }
        if (-not $burnReason) { $burnReason = 'خروجی بسیار حجیم یک ابزار' }
        if (-not $suggestion) { $suggestion = 'اگر دنبال خطا یا نکته خاصی هستی، از دستیار بخواه فقط خلاصه مهمش را نشان دهد.' }
        if ($actionPrompt -eq $handoffPrompt) {
            $actionLabel = 'کپی دستور خلاصه خطا'
            $actionPrompt = 'از خروجی اخیر فقط خطای اصلی یا بخش مهم آن را در چند خط کوتاه استخراج کن.'
        }
    }

    if ($userText.Length -ge [int]$cfg.pasteChars -and -not [bool]$state.warnedPaste) {
        $lines.Add('متن ارسالی در این پیام بسیار طولانی است و مصرف سهمیه را در همین پیام و پیام‌های بعدی بالا می‌برد.')
        $state.warnedPaste = $true
        if ($tone -ne 'clay') { $tone = 'amber'; $tag = 'پیام طولانی' }
        if (-not $headline) { $headline = 'پیام ارسالی بسیار طولانی است' }
        if (-not $burnReason) { $burnReason = 'ارسال متن بسیار طولانی در پیام' }
        if (-not $suggestion) { $suggestion = 'برای پیام‌های بعدی، سؤال اصلی را کوتاه بنویس و فقط بخش لازم متن را بفرست.' }
    }

    if ($currentReal) {
        $state.lastModel = $model
        $state.isHeavy = $isHeavy
    }
    if ($size -gt 0) { $state.lastSeenSize = $size }
    if ($tokens -gt 0) { $state.lastTokens = $tokens }
    if ($steps -gt 0) { $state.steps = $steps }
    if ($isLong) { $state.warnedLong = $true }
    if ($script:eventName -eq 'PreInvocation') {
        $state.strictReason = if ($strict) { $reason } else { '' }
    }

    if ($stop) {
        $tone = 'clay'
        $tag = 'بحرانی'
        $headline = 'وضعیت مصرف این گفتگو بحرانی است'
        if ($tokens -ge $stopTokens) {
            $message = 'ادامه این گفتگوی بسیار سنگین سهمیه بسیار زیادی مصرف می‌کند و توصیه می‌شود همین‌جا متوقف شود.'
            $burnReason = 'عبور از حد بحرانی مصرف در گفتگو'
        } else {
            $message = 'این گفتگو بسیار طولانی شده و استفاده از مدل سنگین روی آن هزینه بالایی دارد.'
            $burnReason = 'مدل سنگین روی گفتگوی بسیار طولانی'
        }
        $suggestion = 'خلاصه کار و قدم بعدی را کپی کن و ادامه کار را در یک گفتگوی تازه پیش ببر.'
        $actionLabel = 'کپی پرامپت خلاصه‌سازی'
        $actionPrompt = $handoffPrompt
        if ($tokenLine -and $lines.Count -gt [int]$enteredOrchestrator) { $lines.RemoveAt([int]$enteredOrchestrator) }
        $lines.Insert(0, $message)
    }

    if ($lines.Count -gt 1) {
        if ($stop -or $tokens -ge $stopTokens) {
            $tone = 'clay'
            $tag = 'بحرانی'
            $headline = 'چند عامل مصرف بالا در این گفتگو'
        } else {
            $tag = 'مصرف بالا'
            $headline = 'مصرف این گفتگو بالا رفته'
        }
    }

    # محاسبه سطح فشار بصری (بدون نمایش عدد خام توکن به کاربر)
    $tokRatio = if ($stopTokens -gt 0) { [Math]::Min(1.0, [double]$tokens / [double]$stopTokens) } else { 0.0 }
    $sizeRatio = if ($stopBytes -gt 0) { [Math]::Min(1.0, [double]$size / [double]$stopBytes) } else { 0.0 }
    $stepRatio = if ($warnSteps -gt 0) { [Math]::Min(1.0, [double]$steps / ([double]$warnSteps * 1.4)) } else { 0.0 }
    $pressurePct = [int][Math]::Round([Math]::Max($tokRatio, [Math]::Max($sizeRatio, $stepRatio)) * 100.0)
    if ($tone -eq 'clay' -and $pressurePct -lt 80) { $pressurePct = 82 }
    elseif ($tone -eq 'amber' -and $pressurePct -lt 45) { $pressurePct = 48 }
    elseif ($tone -eq 'blue' -and $pressurePct -lt 28) { $pressurePct = 32 }
    if ($pressurePct -gt 100) { $pressurePct = 100 }

    $pressureLevel = if ($tone -eq 'clay' -or $pressurePct -ge 85) { 'critical' }
        elseif ($tone -eq 'amber' -or $pressurePct -ge 60) { 'high' }
        elseif ($pressurePct -ge 35) { 'medium' }
        else { 'low' }

    # ضد اسپم: فاصله حداقل ۴۵ ثانیه بین دو پاپ‌آپ غیربحرانی در یک گفتگو
    $cooldownBlocked = $false
    if ($lines.Count -gt 0 -and $tone -ne 'clay' -and -not [string]::IsNullOrWhiteSpace([string]$state.lastAlertAt)) {
        try {
            $lastDt = [DateTimeOffset]::Parse([string]$state.lastAlertAt)
            if (([DateTimeOffset]::Now - $lastDt).TotalSeconds -lt 45) {
                $cooldownBlocked = $true
            }
        } catch {}
    }

    if ($lines.Count -gt 0 -and -not $cooldownBlocked) {
        $state.lastAlertAt = $nowIso
    }

    Save-State $statePath $state

    if ($lines.Count -gt 0 -and -not $cooldownBlocked) {
        $severity = if ($tone -eq 'clay') { 'critical' } else { 'warning' }
        $histEntry = @{
            timestamp = $nowIso
            conversationId = [string]$state.conversationId
            chatTitle = [string]$state.chatTitle
            accountEmail = [string]$state.accountEmail
            model = [string]$state.lastModel
            isHeavy = [bool]$state.isHeavy
            tokens = [long]$state.lastTokens
            sizeBytes = [long]$state.lastSeenSize
            steps = [int]$state.steps
            severity = $severity
            tone = $tone
            tag = $tag
            headline = $headline
            burnReason = $burnReason
            promptHint = $promptHint
            suggestion = $suggestion
            lines = @($lines)
        }
        Append-History $stateDir $histEntry

        $muted = (Test-Muted $cfg) -or [bool]$state.mutedChat
        $payload = @{
            type = if ($muted) { 'telemetry' } else { 'alert' }
            conversationId = [string]$state.conversationId
            chatTitle = [string]$state.chatTitle
            accountEmail = [string]$state.accountEmail
            model = [string]$state.lastModel
            isHeavy = [bool]$state.isHeavy
            tokens = [long]$state.lastTokens
            sizeBytes = [long]$state.lastSeenSize
            steps = [int]$state.steps
            browseCount = [int]$state.browseCount
            visionCount = [int]$state.visionCount
            cmdCount = [int]$state.cmdCount
            fileReadKB = [int64]$state.fileReadKB
            mcpCount = [int]$state.mcpCount
            subagentCount = [int]$state.subagentCount
            severity = $severity
            tone = $tone
            tag = $tag
            headline = $headline
            pressureLevel = $pressureLevel
            pressurePercent = $pressurePct
            actionLabel = $actionLabel
            actionPrompt = $actionPrompt
            burnReason = $burnReason
            promptHint = $promptHint
            suggestion = $suggestion
            lines = @($lines)
        } | ConvertTo-Json -Compress
        $fallback = ($lines -join [Environment]::NewLine) + $(if ($suggestion) { [Environment]::NewLine + 'پیشنهاد: ' + $suggestion } else { '' })
        Send-PipePayload $payload $fallback (-not $muted)
    } else {
        $telemetry = @{
            type = 'telemetry'
            conversationId = [string]$state.conversationId
            chatTitle = [string]$state.chatTitle
            accountEmail = [string]$state.accountEmail
            model = [string]$state.lastModel
            isHeavy = [bool]$state.isHeavy
            tokens = [long]$state.lastTokens
            sizeBytes = [long]$state.lastSeenSize
            steps = [int]$state.steps
            browseCount = [int]$state.browseCount
            visionCount = [int]$state.visionCount
            cmdCount = [int]$state.cmdCount
            fileReadKB = [int64]$state.fileReadKB
            mcpCount = [int]$state.mcpCount
            subagentCount = [int]$state.subagentCount
            promptHint = $promptHint
        } | ConvertTo-Json -Compress
        Send-PipePayload $telemetry '' $false
    }

    Write-Utf8 '{}'
} catch {
    Write-Utf8 '{}'
    exit 0
} finally {
    if ($locked -and $mutex) { $mutex.ReleaseMutex() }
    if ($mutex) { $mutex.Dispose() }
}
