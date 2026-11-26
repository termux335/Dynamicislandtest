# island-hook.ps1 - Claude Code relay for Dynamic Island
param()

$InputJson = [Console]::In.ReadToEnd()
if ([string]::IsNullOrWhiteSpace($InputJson)) { exit 0 }

try { $data = $InputJson | ConvertFrom-Json } catch { exit 0 }

$eventName = $data.hook_event_name
$toolName = if ($data.tool_name) { [string]$data.tool_name } else { 'Claude Code' }
$toolInput = $data.tool_input
$sessionId = if ($data.session_id) { [string]$data.session_id } else { 'default' }
$sessionKey = ($sessionId -replace '[^a-zA-Z0-9_-]', '_')
$cwd = if ($data.cwd) { [string]$data.cwd } else { '' }

$agentsDir = if ($env:ISLAND_AGENT_DIR) {
    $env:ISLAND_AGENT_DIR
} else {
    $appData = [Environment]::GetFolderPath([Environment+SpecialFolder]::ApplicationData)
    Join-Path (Join-Path $appData 'DynamicIsland') 'agents'
}
if (-not (Test-Path $agentsDir)) { [System.IO.Directory]::CreateDirectory($agentsDir) | Out-Null }
$statusFile = Join-Path $agentsDir ($sessionKey + '.json')

function Read-Status {
    if (-not (Test-Path $statusFile)) { return $null }
    try { return (Get-Content $statusFile -Raw -ErrorAction SilentlyContinue | ConvertFrom-Json) } catch { return $null }
}

function Write-Status($state, $request, $steps) {
    $payload = @{
        tool = 'Claude Code'
        session_id = $sessionId
        cwd = $cwd
        state = $state
        request = $request
        steps = @($steps | Select-Object -Last 8)
        updated_at = (Get-Date).ToString('o')
    }
    $payload | ConvertTo-Json -Depth 8 | Set-Content $statusFile -Encoding UTF8
}

function Count-Lines($text) {
    if ([string]::IsNullOrEmpty($text)) { return 0 }
    return (($text -split "\r?\n").Count)
}

function Split-Lines([string]$text) {
    if ([string]::IsNullOrEmpty($text)) { return @() }
    $normalized = $text -replace "`r`n", "`n"
    if ($normalized.EndsWith("`n")) { $normalized = $normalized.Substring(0, $normalized.Length - 1) }
    if ($normalized.Length -eq 0) { return @() }
    return @($normalized -split "`n")
}

# Diff hunk sederhana: konteks tiga baris, maksimal 80 baris lama/baru.
function New-Diff([string]$oldText, [string]$newText) {
    $old = @(Split-Lines $oldText)
    $new = @(Split-Lines $newText)
    if ($old.Count -eq 0 -and $new.Count -eq 0) { return '' }

    $prefix = 0
    while ($prefix -lt $old.Count -and $prefix -lt $new.Count -and $old[$prefix] -ceq $new[$prefix]) { $prefix++ }

    $suffix = 0
    while ($suffix -lt ($old.Count - $prefix) -and $suffix -lt ($new.Count - $prefix) -and
           $old[$old.Count - 1 - $suffix] -ceq $new[$new.Count - 1 - $suffix]) { $suffix++ }

    $lines = New-Object System.Collections.Generic.List[string]
    $context = 3

    $start = [Math]::Max(0, $prefix - $context)
    if ($start -gt 0) { $lines.Add('  ...') }
    for ($i = $start; $i -lt $prefix; $i++) { $lines.Add('  ' + $old[$i]) }

    $oldMiddle = $old.Count - $prefix - $suffix
    $newMiddle = $new.Count - $prefix - $suffix
    $oldLimit = [Math]::Min($oldMiddle, 80)
    for ($i = 0; $i -lt $oldLimit; $i++) { $lines.Add('- ' + $old[$prefix + $i]) }
    if ($oldMiddle -gt $oldLimit) { $lines.Add("- ... $($oldMiddle - $oldLimit) baris lagi") }

    $newLimit = [Math]::Min($newMiddle, 160)
    for ($i = 0; $i -lt $newLimit; $i++) { $lines.Add('+ ' + $new[$prefix + $i]) }
    if ($newMiddle -gt $newLimit) { $lines.Add("+ ... $($newMiddle - $newLimit) baris lagi") }

    $tail = [Math]::Min($suffix, $context)
    for ($i = 0; $i -lt $tail; $i++) { $lines.Add('  ' + $old[$prefix + $oldMiddle + $i]) }
    if ($suffix -gt $tail) { $lines.Add('  ...') }

    $diff = $lines -join "`n"
    if ($diff.Length -gt 12000) { $diff = $diff.Substring(0, 12000) + "`n..." }
    return $diff
}

$existing = Read-Status
$steps = @()
if ($existing -and $existing.steps) { $steps = @($existing.steps) }

$summary = $toolName
$detail = ''
$filePath = $null
$added = 0
$removed = 0
$diffText = $null

if (($toolName -eq 'Bash' -or $toolName -eq 'PowerShell') -and $toolInput.command) {
    $summary = $toolName + ': ' + [string]$toolInput.command
    $detail = [string]$toolInput.command
} elseif (($toolName -eq 'Edit' -or $toolName -eq 'MultiEdit' -or $toolName -eq 'Write' -or $toolName -eq 'NotebookEdit') -and $toolInput.file_path) {
    $filePath = [string]$toolInput.file_path
    $leaf = Split-Path $filePath -Leaf
    if ($toolName -eq 'Edit') {
        $removed = Count-Lines ([string]$toolInput.old_string)
        $added = Count-Lines ([string]$toolInput.new_string)
        $diffText = New-Diff ([string]$toolInput.old_string) ([string]$toolInput.new_string)
        $summary = 'Edit: ' + $leaf
    } elseif ($toolName -eq 'Write') {
        $added = Count-Lines ([string]$toolInput.content)
        $diffText = New-Diff '' ([string]$toolInput.content)
        $summary = 'Write: ' + $leaf
    } elseif ($toolName -eq 'MultiEdit' -and $toolInput.edits) {
        $hunks = @()
        $index = 0
        foreach ($edit in @($toolInput.edits)) {
            $index++
            $removed += Count-Lines ([string]$edit.old_string)
            $added += Count-Lines ([string]$edit.new_string)
            $hunks += "--- edit $index ---`n" + (New-Diff ([string]$edit.old_string) ([string]$edit.new_string))
        }
        $diffText = $hunks -join "`n"
        $summary = 'Edit: ' + $leaf
    } else {
        $summary = 'Edit: ' + $leaf
    }
} elseif (($toolName -eq 'Read' -or $toolName -eq 'Glob' -or $toolName -eq 'Grep') -and $toolInput.file_path) {
    $filePath = [string]$toolInput.file_path
    $summary = $toolName + ': ' + (Split-Path $filePath -Leaf)
    $detail = $filePath
} elseif ($toolName -eq 'AskUserQuestion' -and $toolInput.questions) {
    $first = @($toolInput.questions)[0]
    $summary = [string]$first.question
    $detail = [string]$first.header
} else {
    if ($toolInput) { $detail = ($toolInput | ConvertTo-Json -Compress -Depth 5) }
}

if ($eventName -eq 'PermissionRequest') {
    $reqId = 'req-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $canAlways = $false
    if ($data.permission_suggestions) { $canAlways = @($data.permission_suggestions).Count -gt 0 }

    $request = @{
        id = $reqId
        summary = $summary
        detail = $detail
        can_always = $canAlways
        questions = $null
    }

    Write-Status 'waiting' $request $steps

    $reqKey = ($reqId -replace '[^a-zA-Z0-9_-]', '_')
    $responseFile = Join-Path $agentsDir ('response-' + $reqKey + '.json')
    if (Test-Path $responseFile) { Remove-Item $responseFile -Force -ErrorAction SilentlyContinue }

    $deadline = (Get-Date).AddSeconds(25)
    $answered = $false
    $approved = $false
    $always = $false
    $fallback = $false

    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 100
        if (Test-Path $responseFile) {
            try {
                $respContent = Get-Content $responseFile -Raw -ErrorAction SilentlyContinue
                if ($respContent) {
                    $resp = $respContent | ConvertFrom-Json
                    if ($resp.request_id -eq $reqId) {
                        $answered = $true
                        $approved = [bool]$resp.approved
                        $always = [bool]$resp.always -and $canAlways
                        $fallback = [bool]$resp.fallback
                        break
                    }
                }
            } catch {}
        }
    }

    if (Test-Path $responseFile) { Remove-Item $responseFile -Force -ErrorAction SilentlyContinue }
    Write-Status 'working' $null $steps

    if ($fallback) { exit 0 }

    if ($answered) {
        if ($approved) {
            $decision = @{ behavior = 'allow' }
            if ($always -and $data.permission_suggestions) {
                $decision.updatedPermissions = @($data.permission_suggestions)
            }

            @{
                hookSpecificOutput = @{
                    hookEventName = 'PermissionRequest'
                    decision = $decision
                }
            } | ConvertTo-Json -Depth 20 -Compress
            exit 0
        } else {
            @{
                hookSpecificOutput = @{
                    hookEventName = 'PermissionRequest'
                    decision = @{
                        behavior = 'deny'
                        message = 'Ditolak dari Dynamic Island'
                    }
                }
            } | ConvertTo-Json -Depth 20 -Compress
            exit 0
        }
    }

    Write-Status 'idle' $null $steps
    exit 0
} elseif ($eventName -eq 'PreToolUse' -and $toolName -eq 'AskUserQuestion') {
    $questions = @($toolInput.questions)
    if ($questions.Count -eq 0) { exit 0 }

    $reqId = 'q-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $request = @{
        id = $reqId
        summary = $summary
        detail = $detail
        can_always = $false
        kind = 'question'
        questions = $questions
    }

    Write-Status 'waiting' $request $steps

    $reqKey = ($reqId -replace '[^a-zA-Z0-9_-]', '_')
    $responseFile = Join-Path $agentsDir ('response-' + $reqKey + '.json')
    if (Test-Path $responseFile) { Remove-Item $responseFile -Force -ErrorAction SilentlyContinue }

    $deadline = (Get-Date).AddSeconds(25)
    $answered = $false
    $approved = $false
    $fallback = $false
    $answers = @{}

    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 100
        if (Test-Path $responseFile) {
            try {
                $respContent = Get-Content $responseFile -Raw -ErrorAction SilentlyContinue
                if ($respContent) {
                    $resp = $respContent | ConvertFrom-Json
                    if ($resp.request_id -eq $reqId) {
                        $answered = $true
                        $approved = [bool]$resp.approved
                        $fallback = [bool]$resp.fallback
                        if ($resp.answers) {
                            $resp.answers.PSObject.Properties | ForEach-Object {
                                $answers[$_.Name] = if ($_.Value -is [System.Array]) {
                                    @($_.Value)
                                } else {
                                    [string]$_.Value
                                }
                            }
                        }
                        break
                    }
                }
            } catch {}
        }
    }

    if (Test-Path $responseFile) { Remove-Item $responseFile -Force -ErrorAction SilentlyContinue }
    Write-Status 'working' $null $steps

    if ($fallback) { exit 0 }

    if ($answered -and $approved) {
        @{
            hookSpecificOutput = @{
                hookEventName = 'PreToolUse'
                permissionDecision = 'allow'
                updatedInput = @{
                    questions = $questions
                    answers = $answers
                }
            }
        } | ConvertTo-Json -Depth 20 -Compress
        exit 0
    }

    if ($answered) {
        @{
            hookSpecificOutput = @{
                hookEventName = 'PreToolUse'
                permissionDecision = 'deny'
                permissionDecisionReason = 'Ditolak dari Dynamic Island'
            }
        } | ConvertTo-Json -Depth 20 -Compress
        exit 0
    }

    Write-Status 'idle' $null $steps
    exit 0
} elseif ($eventName -eq 'PreToolUse') {
    Write-Status 'working' $null $steps
    exit 0
} elseif ($eventName -eq 'PostToolUse') {
    $steps += [pscustomobject]@{
        tool = $toolName
        summary = $summary
        path = $filePath
        added = $added
        removed = $removed
        diff = $diffText
        at = (Get-Date).ToString('o')
    }
    Write-Status 'working' $null $steps
    exit 0
} elseif ($eventName -eq 'UserPromptSubmit') {
    $steps = @()
    Write-Status 'working' $null $steps
    exit 0
} elseif ($eventName -eq 'SessionEnd') {
    Write-Status 'done' $null $steps
    exit 0
} else {
    exit 0
}
