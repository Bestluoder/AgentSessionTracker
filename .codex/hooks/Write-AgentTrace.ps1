[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [string] $OutputRoot
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-Sha256Hex {
    param([Parameter(Mandatory = $true)][string] $Text)

    $algorithm = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes($Text)
        return ([BitConverter]::ToString($algorithm.ComputeHash($bytes))).Replace('-', '').ToLowerInvariant()
    }
    finally {
        $algorithm.Dispose()
    }
}

function Get-TupleHash {
    param([Parameter(Mandatory = $true)][string[]] $Parts)

    $builder = New-Object Text.StringBuilder
    foreach ($part in $Parts) {
        [void] $builder.Append($part.Length)
        [void] $builder.Append(':')
        [void] $builder.Append($part)
        [void] $builder.Append(';')
    }

    return Get-Sha256Hex -Text $builder.ToString()
}

function Get-RequiredString {
    param(
        [Parameter(Mandatory = $true)] $Object,
        [Parameter(Mandatory = $true)][string] $Name
    )

    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property -or $property.Value -isnot [string] -or [string]::IsNullOrWhiteSpace($property.Value)) {
        throw "The hook field '$Name' must be a non-blank string."
    }

    return [string] $property.Value
}

function Get-OptionalString {
    param(
        [Parameter(Mandatory = $true)] $Object,
        [Parameter(Mandatory = $true)][string] $Name
    )

    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property -or $null -eq $property.Value) {
        return $null
    }

    if ($property.Value -isnot [string]) {
        throw "The hook field '$Name' must be a string or null."
    }

    return [string] $property.Value
}

function Limit-Text {
    param(
        [AllowNull()][string] $Value,
        [Parameter(Mandatory = $true)][int] $MaximumLength,
        [switch] $SingleLine
    )

    if ([string]::IsNullOrWhiteSpace($Value)) {
        return $null
    }

    $limited = $Value.Trim()
    if ($SingleLine) {
        $limited = [Text.RegularExpressions.Regex]::Replace($limited, '\s+', ' ')
    }

    $textElementStarts = [Globalization.StringInfo]::ParseCombiningCharacters($limited)
    if ($textElementStarts.Length -gt $MaximumLength) {
        $limited = $limited.Substring(0, $textElementStarts[$MaximumLength])
    }

    return $limited
}

function Get-TaskTitleFromPrompt {
    param(
        [Parameter(Mandatory = $true)][AllowEmptyString()][string] $Prompt,
        [Parameter(Mandatory = $true)][string] $SessionId
    )

    $firstNonBlank = $null
    foreach ($line in ($Prompt -split "`r?`n")) {
        if (-not [string]::IsNullOrWhiteSpace($line)) {
            $firstNonBlank = $line.Trim()
            break
        }
    }

    if ($null -ne $firstNonBlank) {
        $match = [Text.RegularExpressions.Regex]::Match($firstNonBlank, '^Task:\s*(.+)$')
        if ($match.Success) {
            $title = Limit-Text -Value $match.Groups[1].Value -MaximumLength 160 -SingleLine
            if ($null -ne $title) {
                return $title
            }
        }
    }

    $shortIdLength = [Math]::Min(8, $SessionId.Length)
    return 'Codex conversation ' + $SessionId.Substring(0, $shortIdLength)
}

function Normalize-RepositoryPath {
    param([Parameter(Mandatory = $true)][string] $Path)

    $fullPath = [IO.Path]::GetFullPath($Path.Trim())
    $pathRoot = [IO.Path]::GetPathRoot($fullPath)
    if (-not [string]::Equals($fullPath, $pathRoot, [StringComparison]::OrdinalIgnoreCase)) {
        $fullPath = $fullPath.TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar)
    }

    return $fullPath
}

function Invoke-GitReadOnly {
    param([Parameter(Mandatory = $true)][string[]] $Arguments)

    try {
        $lines = & git @Arguments 2>$null
        if ($LASTEXITCODE -eq 0) {
            return (($lines -join "`n").Trim())
        }
    }
    catch {
    }

    return $null
}

function Get-AgentRole {
    param([Parameter(Mandatory = $true)][string] $AgentType)

    switch ($AgentType) {
        'project_explorer' { return 'Explorer' }
        'test_planner' { return 'TestPlanner' }
        'reviewer' { return 'Reviewer' }
        default { return 'Other' }
    }
}

function Test-TraceContainsEventId {
    param(
        [Parameter(Mandatory = $true)][string] $TracePath,
        [Parameter(Mandatory = $true)] $PendingEvent
    )

    if (-not [IO.File]::Exists($TracePath)) {
        return $false
    }

    foreach ($line in [IO.File]::ReadLines($TracePath, [Text.Encoding]::UTF8)) {
        if ([string]::IsNullOrWhiteSpace($line)) {
            throw 'The existing trace contains a blank line.'
        }

        $existing = $line | ConvertFrom-Json -ErrorAction Stop
        if ([string]::Equals($existing.EventId, $PendingEvent.EventId, [StringComparison]::Ordinal)) {
            return $true
        }

        if ([string]::Equals($existing.ProjectIdentity, $PendingEvent.ProjectIdentity, [StringComparison]::OrdinalIgnoreCase) -and
            [string]::Equals($existing.RunId, $PendingEvent.RunId, [StringComparison]::Ordinal) -and
            ($existing.EventType -eq 'Completed' -or $existing.EventType -eq 'Failed')) {
            throw 'A pending event cannot be replayed after another terminal event for the same run.'
        }
    }

    return $false
}

function Write-Utf8Text {
    param(
        [Parameter(Mandatory = $true)][string] $Path,
        [Parameter(Mandatory = $true)][AllowEmptyString()][string] $Text,
        [Parameter(Mandatory = $true)][IO.FileMode] $Mode,
        [switch] $AddNewLine
    )

    $encoding = New-Object Text.UTF8Encoding($false)
    $stream = New-Object IO.FileStream(
        $Path,
        $Mode,
        [IO.FileAccess]::Write,
        [IO.FileShare]::Read)
    try {
        $writer = New-Object IO.StreamWriter($stream, $encoding)
        try {
            $writer.NewLine = "`n"
            if ($AddNewLine) {
                $writer.WriteLine($Text)
            }
            else {
                $writer.Write($Text)
            }
            $writer.Flush()
        }
        finally {
            $writer.Dispose()
        }
    }
    finally {
        if ($null -ne $stream) {
            $stream.Dispose()
        }
    }
}

function Write-Utf8TextAtomic {
    param(
        [Parameter(Mandatory = $true)][string] $Path,
        [Parameter(Mandatory = $true)][AllowEmptyString()][string] $Text
    )

    $temporaryPath = $Path + '.' + [Guid]::NewGuid().ToString('N').Substring(0, 8) + '.tmp'
    try {
        Write-Utf8Text -Path $temporaryPath -Text $Text -Mode ([IO.FileMode]::CreateNew)
        [IO.File]::Move($temporaryPath, $Path)
    }
    finally {
        if ([IO.File]::Exists($temporaryPath)) {
            [IO.File]::Delete($temporaryPath)
        }
    }
}

function Write-Utf8TextAtomicReplace {
    param(
        [Parameter(Mandatory = $true)][string] $Path,
        [Parameter(Mandatory = $true)][AllowEmptyString()][string] $Text
    )

    $temporaryPath = $Path + '.' + [Guid]::NewGuid().ToString('N').Substring(0, 8) + '.tmp'
    $backupPath = $temporaryPath + '.bak'
    try {
        Write-Utf8Text -Path $temporaryPath -Text $Text -Mode ([IO.FileMode]::CreateNew)
        if ([IO.File]::Exists($Path)) {
            [IO.File]::Replace($temporaryPath, $Path, $backupPath)
        }
        else {
            [IO.File]::Move($temporaryPath, $Path)
        }
    }
    finally {
        if ([IO.File]::Exists($temporaryPath)) {
            [IO.File]::Delete($temporaryPath)
        }

        if ([IO.File]::Exists($backupPath)) {
            [IO.File]::Delete($backupPath)
        }
    }
}

function Test-StateIsNewer {
    param(
        [Parameter(Mandatory = $true)][string] $Path,
        [Parameter(Mandatory = $true)][long] $TimestampTicks
    )

    if (-not [IO.File]::Exists($Path)) {
        return $false
    }

    $existing = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) | ConvertFrom-Json -ErrorAction Stop
    if ($null -eq $existing.TimestampTicks) {
        throw 'The recorded run identity has no timestamp.'
    }

    return [long] $existing.TimestampTicks -gt $TimestampTicks
}

function Get-UtcTicks {
    param([Parameter(Mandatory = $true)] $TimestampUtc)

    if ($TimestampUtc -is [DateTime]) {
        return $TimestampUtc.ToUniversalTime().Ticks
    }

    if ($TimestampUtc -is [DateTimeOffset]) {
        return $TimestampUtc.UtcDateTime.Ticks
    }

    return [DateTimeOffset]::Parse(
        [string] $TimestampUtc,
        [Globalization.CultureInfo]::InvariantCulture).UtcDateTime.Ticks
}

try {
    [Console]::InputEncoding = New-Object Text.UTF8Encoding($false)
    [Console]::OutputEncoding = New-Object Text.UTF8Encoding($false)
    $rawInput = [Console]::In.ReadToEnd()
    $trimmedInput = $rawInput.Trim()
    if ($trimmedInput.Length -lt 2 -or $trimmedInput[0] -ne '{' -or $trimmedInput[$trimmedInput.Length - 1] -ne '}') {
        throw 'Hook input must be one JSON object.'
    }

    $hookEvent = $trimmedInput | ConvertFrom-Json -ErrorAction Stop
    $sessionId = Get-RequiredString -Object $hookEvent -Name 'session_id'
    $turnId = Get-RequiredString -Object $hookEvent -Name 'turn_id'
    $eventName = Get-RequiredString -Object $hookEvent -Name 'hook_event_name'
    $cwd = Get-RequiredString -Object $hookEvent -Name 'cwd'
    $model = Get-RequiredString -Object $hookEvent -Name 'model'
    $supportedEvents = @('UserPromptSubmit', 'Stop', 'Interrupt', 'SubagentStart', 'SubagentStop')
    if ($supportedEvents -notcontains $eventName) {
        throw "Unsupported hook event '$eventName'."
    }

    $isSubagent = $eventName -eq 'SubagentStart' -or $eventName -eq 'SubagentStop'
    $agentId = if ($isSubagent) { Get-RequiredString -Object $hookEvent -Name 'agent_id' } else { 'main' }
    $agentType = if ($isSubagent) { Get-RequiredString -Object $hookEvent -Name 'agent_type' } else { 'main' }
    if ($eventName -eq 'UserPromptSubmit') {
        $prompt = Get-RequiredString -Object $hookEvent -Name 'prompt'
    }
    else {
        $prompt = $null
    }

    if ($eventName -eq 'Stop' -or $eventName -eq 'SubagentStop') {
        $lastAssistantMessage = Get-OptionalString -Object $hookEvent -Name 'last_assistant_message'
    }
    else {
        $lastAssistantMessage = $null
    }

    $repositoryFromScript = Normalize-RepositoryPath -Path (Join-Path $PSScriptRoot '..\..')
    $gitRoot = Invoke-GitReadOnly -Arguments @('-c', 'color.ui=false', '-C', $cwd, 'rev-parse', '--show-toplevel')
    if ([string]::IsNullOrWhiteSpace($gitRoot)) {
        $projectIdentity = $repositoryFromScript
        $branch = $null
        $commitHash = $null
    }
    else {
        $projectIdentity = Normalize-RepositoryPath -Path $gitRoot
        $branch = Limit-Text -Value (Invoke-GitReadOnly -Arguments @('-c', 'color.ui=false', '-C', $projectIdentity, 'branch', '--show-current')) -MaximumLength 500
        $commitHash = Limit-Text -Value (Invoke-GitReadOnly -Arguments @('-c', 'color.ui=false', '-C', $projectIdentity, 'rev-parse', 'HEAD')) -MaximumLength 500
    }

    $projectName = (New-Object IO.DirectoryInfo($projectIdentity)).Name
    if ([string]::IsNullOrWhiteSpace($projectName)) {
        $projectName = 'AgentSessionTracker'
    }

    if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
        $localApplicationData = $env:LOCALAPPDATA
        if ([string]::IsNullOrWhiteSpace($localApplicationData)) {
            $localApplicationData = [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
        }
        if ([string]::IsNullOrWhiteSpace($localApplicationData)) {
            throw 'Local application data is unavailable.'
        }

        $OutputRoot = Join-Path $localApplicationData 'OpenAI\AgentSessionTracker\traces'
    }

    [void] [IO.Directory]::CreateDirectory($OutputRoot)
    $fileHash = Get-Sha256Hex -Text $projectIdentity.ToUpperInvariant()
    $tracePath = Join-Path $OutputRoot ('agent-trace-' + $fileHash.Substring(0, 24) + '.jsonl')
    $mainRunId = $sessionId + '/' + $turnId + '/main'
    $runId = if ($isSubagent) { $sessionId + '/' + $turnId + '/' + $agentId } else { $mainRunId }
    $eventIdHash = Get-TupleHash -Parts @('1', $eventName, $sessionId, $turnId, $agentId)
    $eventId = 'codex-hook-v1-' + $eventIdHash
    $mutexName = 'Local\AgentSessionTracker.AgentTrace.' + (Get-Sha256Hex -Text $tracePath.ToUpperInvariant())
    $mutex = New-Object Threading.Mutex($false, $mutexName)
    $lockTaken = $false
    try {
        try {
            $lockTaken = $mutex.WaitOne(1500)
        }
        catch [Threading.AbandonedMutexException] {
            $lockTaken = $true
        }

        if (-not $lockTaken) {
            throw 'Timed out waiting for the Agent Trace writer lock.'
        }

        $stateRoot = Join-Path $OutputRoot ('.agent-trace-state-' + $fileHash.Substring(0, 24))
        [void] [IO.Directory]::CreateDirectory($stateRoot)
        $mainStatePath = Join-Path $stateRoot ('main-' + (Get-TupleHash -Parts @($sessionId)).Substring(0, 40) + '.json')
        $agentStatePath = Join-Path $stateRoot ('agent-' + (Get-TupleHash -Parts @($sessionId, $agentId)).Substring(0, 40) + '.json')
        $receiptKey = $eventIdHash.Substring(0, 40)
        $completedReceiptPath = Join-Path $stateRoot ($receiptKey + '.done')
        $pendingReceiptPath = Join-Path $stateRoot ($receiptKey + '.pending')
        $pendingEvent = $null
        if (-not [IO.File]::Exists($completedReceiptPath) -and [IO.File]::Exists($pendingReceiptPath)) {
            $pendingJson = [IO.File]::ReadAllText($pendingReceiptPath, [Text.Encoding]::UTF8)
            $pendingEvent = $pendingJson | ConvertFrom-Json -ErrorAction Stop
            if (-not [string]::Equals($pendingEvent.EventId, $eventId, [StringComparison]::Ordinal) -or
                -not [string]::Equals($pendingEvent.ProjectIdentity, $projectIdentity, [StringComparison]::OrdinalIgnoreCase) -or
                -not [string]::Equals($pendingEvent.TaskId, $sessionId, [StringComparison]::Ordinal)) {
                throw 'The pending Agent Trace receipt has conflicting identity.'
            }
        }

        if (-not [IO.File]::Exists($completedReceiptPath) -and $null -ne $pendingEvent) {
            $runId = [string] $pendingEvent.RunId
            $mainRunId = if ($isSubagent) { [string] $pendingEvent.ParentRunId } else { $runId }
            if ([string]::IsNullOrWhiteSpace($runId) -or [string]::IsNullOrWhiteSpace($mainRunId)) {
                throw 'The pending Agent Trace receipt has no run identity.'
            }
        }
        elseif (-not [IO.File]::Exists($completedReceiptPath) -and $eventName -ne 'UserPromptSubmit') {
            if ($eventName -eq 'SubagentStart' -or $eventName -eq 'Stop' -or $eventName -eq 'Interrupt') {
                if (-not [IO.File]::Exists($mainStatePath)) {
                    throw 'The hook has no recorded Main Started event.'
                }

                $mainState = [IO.File]::ReadAllText($mainStatePath, [Text.Encoding]::UTF8) | ConvertFrom-Json -ErrorAction Stop
                if (-not [string]::Equals($mainState.SessionId, $sessionId, [StringComparison]::Ordinal) -or
                    [string]::IsNullOrWhiteSpace($mainState.RunId) -or
                    $mainState.State -ne 'Started') {
                    throw 'The recorded Main run identity is invalid or already stopped.'
                }

                $mainRunId = [string] $mainState.RunId
                if (-not $isSubagent) {
                    $runId = $mainRunId
                }
            }

            if ($eventName -eq 'SubagentStop') {
                if (-not [IO.File]::Exists($agentStatePath)) {
                    throw 'A Subagent cannot stop without a recorded Started event.'
                }

                $agentState = [IO.File]::ReadAllText($agentStatePath, [Text.Encoding]::UTF8) | ConvertFrom-Json -ErrorAction Stop
                if (-not [string]::Equals($agentState.SessionId, $sessionId, [StringComparison]::Ordinal) -or
                    -not [string]::Equals($agentState.AgentId, $agentId, [StringComparison]::Ordinal) -or
                    -not [string]::Equals($agentState.AgentType, $agentType, [StringComparison]::Ordinal) -or
                    $agentState.State -ne 'Started' -or
                    [string]::IsNullOrWhiteSpace($agentState.RunId) -or
                    [string]::IsNullOrWhiteSpace($agentState.ParentRunId)) {
                    throw 'The recorded Subagent run identity is invalid or already stopped.'
                }

                $runId = [string] $agentState.RunId
                $mainRunId = [string] $agentState.ParentRunId
            }
        }
        $titleKey = (Get-Sha256Hex -Text $mainRunId).Substring(0, 40)
        $titlePath = Join-Path $stateRoot ('title-' + $titleKey + '.txt')

        if (-not [IO.File]::Exists($completedReceiptPath)) {
            if ($eventName -eq 'UserPromptSubmit') {
                if ([IO.File]::Exists($titlePath)) {
                    $taskTitle = [IO.File]::ReadAllText($titlePath, [Text.Encoding]::UTF8)
                }
                else {
                    $taskTitle = Get-TaskTitleFromPrompt -Prompt $prompt -SessionId $sessionId
                    Write-Utf8TextAtomic -Path $titlePath -Text $taskTitle
                }
            }
            elseif ([IO.File]::Exists($titlePath)) {
                $taskTitle = [IO.File]::ReadAllText($titlePath, [Text.Encoding]::UTF8)
            }
            else {
                $taskTitle = Get-TaskTitleFromPrompt -Prompt '' -SessionId $sessionId
            }

            $eventType = switch ($eventName) {
                'UserPromptSubmit' { 'Started' }
                'SubagentStart' { 'Started' }
                'Interrupt' { 'Failed' }
                default { 'Completed' }
            }
            $summary = if ($eventType -eq 'Completed') {
                Limit-Text -Value $lastAssistantMessage -MaximumLength 500 -SingleLine
            }
            else {
                $null
            }
            $eventError = if ($eventName -eq 'Interrupt') { 'Interrupted by user.' } else { $null }
            $traceEvent = [ordered] @{
                SchemaVersion = 1
                EventId = $eventId
                EventType = $eventType
                TimestampUtc = [DateTime]::UtcNow.ToString('o', [Globalization.CultureInfo]::InvariantCulture)
                ProjectIdentity = $projectIdentity
                ProjectName = $projectName
                TaskId = $sessionId
                TaskTitle = $taskTitle
                RunId = $runId
                ParentRunId = if ($isSubagent) { $mainRunId } else { $null }
                ConversationId = $sessionId
                AgentName = $agentType
                AgentRole = if ($isSubagent) { Get-AgentRole -AgentType $agentType } else { 'Main' }
                Model = $model
                Branch = $branch
                CommitHash = $commitHash
                Summary = $summary
                Error = $eventError
            }
            $json = $traceEvent | ConvertTo-Json -Compress -Depth 4
            if ($null -eq $pendingEvent) {
                $pendingJson = $json
                Write-Utf8TextAtomic -Path $pendingReceiptPath -Text $pendingJson
            }

            $identityEvent = if ($null -ne $pendingEvent) { $pendingEvent } else { $traceEvent }
            $identityTicks = Get-UtcTicks -TimestampUtc $identityEvent.TimestampUtc
            if ($eventName -eq 'Stop' -or $eventName -eq 'Interrupt' -or $eventName -eq 'SubagentStop') {
                $terminalStatePath = if ($isSubagent) { $agentStatePath } else { $mainStatePath }
                if (-not (Test-StateIsNewer -Path $terminalStatePath -TimestampTicks $identityTicks)) {
                    $terminalState = @{
                        SessionId = $sessionId
                        RunId = [string] $identityEvent.RunId
                        State = 'Stopped'
                        TimestampTicks = $identityTicks
                    }
                    if ($isSubagent) {
                        $terminalState.AgentId = $agentId
                        $terminalState.AgentType = $agentType
                        $terminalState.ParentRunId = [string] $identityEvent.ParentRunId
                    }

                    Write-Utf8TextAtomicReplace -Path $terminalStatePath -Text ($terminalState | ConvertTo-Json -Compress)
                }
            }

            if ($null -ne $pendingEvent) {
                if (-not (Test-TraceContainsEventId -TracePath $tracePath -PendingEvent $pendingEvent)) {
                    Write-Utf8Text -Path $tracePath -Text $pendingJson -Mode ([IO.FileMode]::Append) -AddNewLine
                }
            }
            else {
                Write-Utf8Text -Path $tracePath -Text $json -Mode ([IO.FileMode]::Append) -AddNewLine
            }

            if ($eventName -eq 'UserPromptSubmit') {
                if (-not (Test-StateIsNewer -Path $mainStatePath -TimestampTicks $identityTicks)) {
                    $mainStateJson = @{
                        SessionId = $sessionId
                        RunId = [string] $identityEvent.RunId
                        State = 'Started'
                        TimestampTicks = $identityTicks
                    } | ConvertTo-Json -Compress
                    Write-Utf8TextAtomicReplace -Path $mainStatePath -Text $mainStateJson
                }
            }
            elseif ($eventName -eq 'SubagentStart') {
                if (-not (Test-StateIsNewer -Path $agentStatePath -TimestampTicks $identityTicks)) {
                    $agentStateJson = @{
                        SessionId = $sessionId
                        AgentId = $agentId
                        AgentType = $agentType
                        RunId = [string] $identityEvent.RunId
                        ParentRunId = [string] $identityEvent.ParentRunId
                        State = 'Started'
                        TimestampTicks = $identityTicks
                    } | ConvertTo-Json -Compress
                    Write-Utf8TextAtomicReplace -Path $agentStatePath -Text $agentStateJson
                }
            }

            [IO.File]::Move($pendingReceiptPath, $completedReceiptPath)
        }
    }
    finally {
        if ($lockTaken) {
            $mutex.ReleaseMutex()
        }

        $mutex.Dispose()
    }

    [Console]::Out.WriteLine('{}')
    exit 0
}
catch {
    [Console]::Out.WriteLine('{"systemMessage":"Agent Trace emitter could not write this event; Codex will continue."}')
    exit 0
}
