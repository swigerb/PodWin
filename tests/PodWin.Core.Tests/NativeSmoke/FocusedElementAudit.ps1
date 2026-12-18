<#
This audit rejects focused-element detail leaks, including helper returns, pipeline input,
script-block flow, branch merges, output sinks, and assigned process checks.
#>
$ErrorActionPreference = 'Stop'
[IO.File]::WriteAllText($env:PODWIN_FOCUSED_AUDIT_STARTED, 'started')
if ($env:PODWIN_FOCUSED_AUDIT_HANG -eq 'true') { Start-Sleep -Seconds 60 }
$tokens = $null
$errors = $null
$asts = @([System.Management.Automation.Language.Parser]::ParseFile(
    $env:PODWIN_HARNESS, [ref]$tokens, [ref]$errors))
if ($errors.Count -ne 0) {
    throw "Harness parse failed: $($errors -join '; ')"
}
if ($null -ne $env:PODWIN_FOCUSED_INPUT) {
    $inputTokens = $null
    $inputErrors = $null
    $asts += [System.Management.Automation.Language.Parser]::ParseInput(
        $env:PODWIN_FOCUSED_INPUT, [ref]$inputTokens, [ref]$inputErrors)
    if ($inputErrors.Count -ne 0) {
        throw "Mutation parse failed: $($inputErrors -join '; ')"
    }
}

function Get-VariableName($Node) {
    while ($Node -is [System.Management.Automation.Language.MemberExpressionAst] -or
        $Node -is [System.Management.Automation.Language.IndexExpressionAst]) {
        $Node = if ($Node -is [System.Management.Automation.Language.MemberExpressionAst]) {
            $Node.Expression
        }
        else {
            $Node.Target
        }
    }
    if ($Node -is [System.Management.Automation.Language.VariableExpressionAst]) {
        return $Node.VariablePath.UserPath
    }
}

$script:descendantCommandCache = @{}
$script:descendantScriptBlockCache = @{}
$script:descendantVariableCache = @{}
$script:resolvedFunctionCallCache = @{}
$script:referencedVariableCache = @{}
$script:resolvedCommandCache = @{}
$script:branchContextCache = @{}
$script:unsafeTextCache = @{}
$script:focusAccessTextCache = @{}
$script:functionSummaryVersion = 0

function Get-CachedDescendantCommands($Node) {
    if (-not $script:descendantCommandCache.ContainsKey($Node)) {
        $script:descendantCommandCache[$Node] = @($Node.FindAll(
            { param($candidate)
                $candidate -is [System.Management.Automation.Language.CommandAst]
            }, $true))
    }
    return @($script:descendantCommandCache[$Node])
}

function Get-CachedDescendantScriptBlocks($Node) {
    if (-not $script:descendantScriptBlockCache.ContainsKey($Node)) {
        $script:descendantScriptBlockCache[$Node] = @($Node.FindAll(
            { param($candidate)
                $candidate -is
                    [System.Management.Automation.Language.ScriptBlockExpressionAst]
            }, $true))
    }
    return @($script:descendantScriptBlockCache[$Node])
}

function Get-CachedDescendantVariables($Node) {
    if (-not $script:descendantVariableCache.ContainsKey($Node)) {
        $script:descendantVariableCache[$Node] = @($Node.FindAll(
            { param($candidate)
                $candidate -is
                    [System.Management.Automation.Language.VariableExpressionAst]
            }, $true))
    }
    return @($script:descendantVariableCache[$Node])
}

function Test-IsFormatterReference($Node, $Boundary) {
    $current = $Node.Parent
    while ($current -and $current -ne $Boundary) {
        if ($current -is [System.Management.Automation.Language.CommandAst] -and
            $current.GetCommandName() -eq 'Format-FocusedElementFailureDetails') {
            return $true
        }
        $current = $current.Parent
    }
    return $false
}

function Test-IsResolvedFunctionCall($Command, $FunctionsByName, $FunctionReturnSummaries) {
    $name = $Command.GetCommandName()
    if ($name -eq 'Format-FocusedElementFailureDetails') {
        return $true
    }
    if (-not $name) {
        return $false
    }
    if ($script:resolvedCommandCache.ContainsKey($Command) -and
        $script:resolvedCommandCache[$Command] -eq $script:functionSummaryVersion) {
        return $true
    }
    $scopes = @($FunctionsByName[$name])
    if ($scopes.Count -eq 0) {
        return $false
    }
    foreach ($scope in $scopes) {
        if (-not $scope.Key -or
            -not $FunctionReturnSummaries.ContainsKey($scope.Key) -or
            $FunctionReturnSummaries[$scope.Key].Parameters.Count -ne 0) {
            return $false
        }
    }
    $script:resolvedCommandCache[$Command] = $script:functionSummaryVersion
    return $true
}

function Test-IsResolvedFunctionReference($Node, $Boundary, $FunctionsByName, $Summaries) {
    $current = $Node.Parent
    while ($current -and $current -ne $Boundary) {
        if ($current -is [System.Management.Automation.Language.CommandAst] -and
            (Test-IsResolvedFunctionCall $current $FunctionsByName $Summaries)) {
            return $true
        }
        $current = $current.Parent
    }
    return $false
}

function Get-ResolvedFunctionCalls($Node, $FunctionsByName, $Summaries) {
    $cached = $script:resolvedFunctionCallCache[$Node]
    if ($cached -and $cached.Version -eq $script:functionSummaryVersion) {
        return @($cached.Calls)
    }
    $calls = @()
    foreach ($command in @(Get-CachedDescendantCommands $Node)) {
        if (Test-IsResolvedFunctionCall $command $FunctionsByName $Summaries) {
            $calls += $command
        }
    }
    if ($Node -is [System.Management.Automation.Language.CommandAst] -and
        (Test-IsResolvedFunctionCall $Node $FunctionsByName $Summaries)) {
        $calls += $Node
    }
    $calls = @($calls | Sort-Object Extent.StartOffset, Extent.EndOffset -Unique)
    $script:resolvedFunctionCallCache[$Node] = [pscustomobject]@{
        Version = $script:functionSummaryVersion
        Calls = $calls
    }
    return @($calls)
}

function Get-UnsafeText($Node, $FunctionsByName, $Summaries) {
    $cached = $script:unsafeTextCache[$Node]
    if ($cached -and $cached.Version -eq $script:functionSummaryVersion) {
        return $cached.Text
    }
    $text = $Node.Extent.Text
    foreach ($call in @(Get-ResolvedFunctionCalls $Node $FunctionsByName $Summaries |
        Sort-Object { $_.Extent.StartOffset } -Descending)) {
        $start = $call.Extent.StartOffset - $Node.Extent.StartOffset
        $length = $call.Extent.EndOffset - $call.Extent.StartOffset
        $text = $text.Remove($start, $length)
    }
    $script:unsafeTextCache[$Node] = [pscustomobject]@{
        Version = $script:functionSummaryVersion
        Text = $text
    }
    return $text
}

function Get-FocusAccessText($Node, $FunctionsByName, $Summaries) {
    $cachedText = $script:focusAccessTextCache[$Node]
    if ($cachedText -and $cachedText.Version -eq $script:functionSummaryVersion) {
        return $cachedText.Text
    }
    $text = $Node.Extent.Text
    $calls = @(Get-ResolvedFunctionCalls $Node $FunctionsByName $Summaries)
    $ranges = @()
    foreach ($call in $calls) {
        $ranges += [pscustomobject]@{
            Start = $call.Extent.StartOffset - $Node.Extent.StartOffset
            End = $call.Extent.EndOffset - $Node.Extent.StartOffset
        }
    }
    foreach ($literal in @($Node.FindAll({
        param($candidate)
        $candidate -is [System.Management.Automation.Language.StringConstantExpressionAst] -and
            $candidate.Value -match 'FocusedElement' -and
            (($candidate.Extent.Text -match "^['""]" -and
                ($candidate.Parent -is [System.Management.Automation.Language.HashtableAst] -or
                 ($candidate.Parent -is [System.Management.Automation.Language.IndexExpressionAst] -and
                  $candidate.Parent.Index -eq $candidate))) -or
                $candidate.Value -eq 'Format-FocusedElementFailureDetails')
    }, $true))) {
        $start = $literal.Extent.StartOffset - $Node.Extent.StartOffset
        $end = $literal.Extent.EndOffset - $Node.Extent.StartOffset
        if (-not @($calls | Where-Object {
            $_.Extent.StartOffset -le $literal.Extent.StartOffset -and
                $_.Extent.EndOffset -ge $literal.Extent.EndOffset
        }).Count) {
            $ranges += [pscustomobject]@{ Start = $start; End = $end }
        }
    }
    foreach ($expandable in @($Node.FindAll({
        param($candidate)
        $candidate -is
            [System.Management.Automation.Language.ExpandableStringExpressionAst]
    }, $true))) {
        foreach ($match in @([regex]::Matches(
            $expandable.Extent.Text, '\bFocusedElement\b'))) {
            $absoluteStart = $expandable.Extent.StartOffset + $match.Index
            $absoluteEnd = $absoluteStart + $match.Length
            if (-not @($expandable.NestedExpressions | Where-Object {
                $_.Extent.StartOffset -le $absoluteStart -and
                    $_.Extent.EndOffset -ge $absoluteEnd
            }).Count) {
                $ranges += [pscustomobject]@{
                    Start = $absoluteStart - $Node.Extent.StartOffset
                    End = $absoluteEnd - $Node.Extent.StartOffset
                }
            }
        }
    }
    foreach ($range in @($ranges | Sort-Object Start -Descending)) {
        $text = $text.Remove($range.Start, $range.End - $range.Start)
    }
    $script:focusAccessTextCache[$Node] = [pscustomobject]@{
        Version = $script:functionSummaryVersion
        Text = $text
    }
    return $text
}

function Get-ReferencedVariableNames($Node, $FunctionsByName, $Summaries) {
    $cached = $script:referencedVariableCache[$Node]
    if ($cached -and ($cached.Static -or $cached.Version -eq $script:functionSummaryVersion)) {
        return @($cached.Names)
    }
    $nameSet = @{}
    foreach ($variable in @(Get-CachedDescendantVariables $Node)) {
        if (-not (Test-IsFormatterReference $variable $Node) -and
            -not (Test-IsResolvedFunctionReference `
                $variable $Node $FunctionsByName $Summaries)) {
            $nameSet[$variable.VariablePath.UserPath] = $true
        }
    }
    $self = Get-VariableName $Node
    if ($self) {
        $nameSet[$self] = $true
    }
    $names = @($nameSet.Keys | Where-Object { $_ })
    $script:referencedVariableCache[$Node] = [pscustomobject]@{
        Version = $script:functionSummaryVersion
        Static = @(Get-CachedDescendantCommands $Node).Count -eq 0
        Names = $names
    }
    return @($names)
}

function Get-OwningFunction($Node) {
    $current = $Node
    while ($current) {
        if ($current -is [System.Management.Automation.Language.FunctionDefinitionAst]) {
            return $current
        }
        $current = $current.Parent
    }
}

function Test-HasOwnedElementFocusGuard($Node) {
    $focusedNames = @{}
    foreach ($assignment in @($Node.FindAll({
        param($candidate)
        $candidate -is [System.Management.Automation.Language.AssignmentStatementAst]
    }, $true))) {
        if ($assignment.Right.Extent.Text -match 'FocusedElement') {
            $name = Get-VariableName $assignment.Left
            if ($name) { $focusedNames[$name] = $true }
        }
    }
    foreach ($command in @(Get-CachedDescendantCommands $Node)) {
        if ($command.GetCommandName() -ine 'Test-PodWinOwnedElement') {
            continue
        }
        foreach ($argument in @(Get-CallArguments $command)) {
            $name = Get-VariableName $argument.Value
            if ($name -and $focusedNames.ContainsKey($name)) {
                return $true
            }
        }
    }
    return $false
}

$script:automationAccessCache = @{}

function Test-IsAutomationElementExpression($Expression) {
    if ($null -eq $Expression) {
        return $false
    }
    return $Expression.Extent.Text -match
        '(?:System\.Windows\.Automation\.)?AutomationElement'
}

# Runtime-built member names and reflection lookups can reach AutomationElement
# members without the literal text this audit matches, so they fail closed.
function Test-IsUnsafeAutomationMember($Candidate) {
    $constantName = $Candidate.Member -is
        [System.Management.Automation.Language.StringConstantExpressionAst]
    if ($constantName -and $Candidate.Member.Value -match
        '^(?:Get(?:Declared|Runtime)?(?:Propert(?:y|ies)|Fields?|Methods?|Members?|Events?)|InvokeMember)$') {
        return $true
    }
    if ($constantName -and $Candidate.Static -and
        $Candidate.Member.Extent.Text.Trim('''', '"') -cne $Candidate.Member.Value) {
        return $true
    }
    if ($constantName -and $Candidate.Member.Value -match '^(?:PSObject|ForEach|Where)$' -and
        (Test-IsAutomationElementExpression $Candidate.Expression)) {
        return $true
    }
    # A runtime-built method name on any instance, such as $type.$name('FocusedElement').
    if (-not $constantName -and
        $Candidate -is [System.Management.Automation.Language.InvokeMemberExpressionAst]) {
        return $true
    }
    return $Candidate.Static -and -not $constantName -and (
        (Test-IsAutomationElementExpression $Candidate.Expression) -or
        $Candidate.Expression -isnot
            [System.Management.Automation.Language.TypeExpressionAst])
}

$script:anyUnsafeAutomationAccess = $false
foreach ($root in $asts) {
    foreach ($candidate in @($root.FindAll({
        param($current)
        $current -is [System.Management.Automation.Language.MemberExpressionAst]
    }, $true))) {
        if (Test-IsUnsafeAutomationMember $candidate) {
            $script:anyUnsafeAutomationAccess = $true
        }
    }
}

function Test-HasUnsafeAutomationElementAccess($Node) {
    if (-not $script:anyUnsafeAutomationAccess) {
        return $false
    }
    if ($script:automationAccessCache.ContainsKey($Node)) {
        return $script:automationAccessCache[$Node]
    }
    $unsafe = $false
    foreach ($candidate in @($Node.FindAll({
        param($current)
        $current -is [System.Management.Automation.Language.MemberExpressionAst]
    }, $true))) {
        if (Test-IsUnsafeAutomationMember $candidate) {
            $unsafe = $true
            break
        }
    }
    $script:automationAccessCache[$Node] = $unsafe
    return $unsafe
}
function Get-ExpressionState(
    $Node, $States, $FunctionsByName, $Summaries, $ForEachStates,
    [switch] $AllowProcessComparison) {
    $rawText = $Node.Extent.Text
    if (Test-HasUnsafeAutomationElementAccess $Node) {
        return 'untrusted-focus'
    }
    if (($Node -is [System.Management.Automation.Language.ConstantExpressionAst] -or
        $Node -is [System.Management.Automation.Language.StringConstantExpressionAst]) -and
        $rawText -notmatch 'FocusedElement|GetCurrentPropertyValue') {
        return 'safe'
    }
    if ($rawText -notmatch '\$|FocusedElement|GetCurrentPropertyValue' -and
        -not ($Node -is [System.Management.Automation.Language.VariableExpressionAst] -and
            $Node.Splatted) -and
        $Node -isnot [System.Management.Automation.Language.CommandAst] -and
        @(Get-CachedDescendantCommands $Node).Count -eq 0) {
        return 'safe'
    }
    # The rewrite only strips text that matches this pattern, so skip it when the raw text has none.
    $text = if ($rawText -match 'FocusedElement|GetCurrentPropertyValue') {
        Get-FocusAccessText $Node $FunctionsByName $Summaries
    } else {
        $rawText
    }
    $sourceStates = @{}
    $referenced = $script:referencedVariableCache[$Node]
    $referencedNames = if ($referenced -and ($referenced.Static -or
        $referenced.Version -eq $script:functionSummaryVersion)) {
        $referenced.Names
    } else {
        Get-ReferencedVariableNames $Node $FunctionsByName $Summaries
    }
    foreach ($name in $referencedNames) {
        if ($name -eq '_' -and (Get-ForEachObjectState $Node $ForEachStates)) {
            $sourceStates[(Get-ForEachObjectState $Node $ForEachStates)] = $true
        }
        elseif ($States.ContainsKey($name)) {
            $sourceStates[$States[$name]] = $true
        }
    }
    foreach ($call in @(Get-CachedDescendantCommands $Node)) {
        $name = $call.GetCommandName()
        if (-not $name -or $name -eq 'Format-FocusedElementFailureDetails') {
            continue
        }
        foreach ($scope in @($FunctionsByName[$name])) {
            if ($scope.Key -and $Summaries.ContainsKey($scope.Key)) {
                $sourceStates[$Summaries[$scope.Key].State] = $true
            }
        }
    }
    $readsDetail = $text -match '\.Current\.(?!ProcessId\b)[A-Za-z_]\w*' -or
        $text -match 'GetCurrentPropertyValue'
    if ($text -match 'FocusedElement') {
        $processComparison = $text -match 'ProcessId\s+-(?:eq|ieq|ceq)\s+\$process\.Id' -or
            $text -match '\$process\.Id\s+-(?:eq|ieq|ceq)\s+.*ProcessId'
        $ownedElementGuard = Test-HasOwnedElementFocusGuard $Node
        if ($AllowProcessComparison -and ($processComparison -or $ownedElementGuard) -and (
            $Node -is [System.Management.Automation.Language.ScriptBlockExpressionAst] -or
            @(Get-CachedDescendantScriptBlocks $Node).Count -gt 0)) {
            return 'guarded-focus'
        }
        if ($readsDetail) {
            return 'untrusted-detail'
        }
        if ($AllowProcessComparison -and ($processComparison -or $ownedElementGuard)) {
            return 'guarded-focus'
        }
        return 'untrusted-focus'
    }
    if ($sourceStates.ContainsKey('untrusted-detail')) {
        return 'untrusted-detail'
    }
    if ($sourceStates.ContainsKey('untrusted-focus')) {
        if ($readsDetail -or $Node -is
            [System.Management.Automation.Language.ExpandableStringExpressionAst]) {
            return 'untrusted-detail'
        }
        return 'untrusted-focus'
    }
    if ($sourceStates.ContainsKey('guarded-focus')) {
        return 'guarded-focus'
    }
    return 'safe'
}

function Get-ExpressionDependencies($Node, $Dependencies, $FunctionsByName, $Summaries) {
    $names = @()
    foreach ($name in @(Get-ReferencedVariableNames $Node $FunctionsByName $Summaries)) {
        if ($Dependencies.ContainsKey($name)) {
            $names += @($Dependencies[$name])
        }
    }
    return @($names | Where-Object { $_ } | Sort-Object -Unique)
}

function Get-ScriptBlockKey($Node) {
    return "$($Node.Extent.StartOffset):$($Node.Extent.EndOffset)"
}

function Get-ForEachObjectState($Node, $ForEachStates) {
    $current = $Node
    while ($current) {
        if ($current -is [System.Management.Automation.Language.ScriptBlockAst] -and
            $ForEachStates.ContainsKey((Get-ScriptBlockKey $current))) {
            return $ForEachStates[(Get-ScriptBlockKey $current)]
        }
        $current = $current.Parent
    }
    return 'safe'
}

function Get-ForEachProcessBlocks($Command) {
    foreach ($argument in @(Get-CallArguments $Command)) {
        if ($argument.Value -isnot
                [System.Management.Automation.Language.ScriptBlockExpressionAst] -or
            ($argument.Name -and $argument.Name -ine 'Process')) {
            continue
        }
        $argument.Value.ScriptBlock
    }
}

function Get-BranchContexts($Node) {
    if ($script:branchContextCache.ContainsKey($Node)) {
        return @($script:branchContextCache[$Node])
    }
    $contexts = @()
    $current = $Node.Parent
    while ($current) {
        if ($current -is [System.Management.Automation.Language.IfStatementAst]) {
            for ($index = 0; $index -lt $current.Clauses.Count; $index++) {
                $block = $current.Clauses[$index].Item2
                if ($Node.Extent.StartOffset -ge $block.Extent.StartOffset -and
                    $Node.Extent.EndOffset -le $block.Extent.EndOffset) {
                    $contexts += [pscustomobject]@{
                        Owner = $current.Extent.StartOffset
                        Branch = $index
                    }
                }
            }
            if ($current.ElseClause -and
                $Node.Extent.StartOffset -ge $current.ElseClause.Extent.StartOffset -and
                $Node.Extent.EndOffset -le $current.ElseClause.Extent.EndOffset) {
                $contexts += [pscustomobject]@{
                    Owner = $current.Extent.StartOffset
                    Branch = $current.Clauses.Count
                }
            }
        }
        $current = $current.Parent
    }
    $script:branchContextCache[$Node] = $contexts
    return $contexts
}

# Branch entries are grouped by owner and name so a merge only visits its siblings.
function Merge-BranchState($States, $Node, $Name, $State) {
    if (-not $Name) {
        return $State
    }
    foreach ($context in @(Get-BranchContexts $Node)) {
        $prefix = "$($context.Owner)|$Name|"
        $group = $States[$prefix]
        if (-not $group) {
            $group = @{}
            $States[$prefix] = $group
        }
        $group["$($context.Branch)"] = $State
        foreach ($value in @($group.Values)) {
            if ((Get-TaintRank $value) -gt (Get-TaintRank $State)) {
                $State = $value
            }
        }
    }
    return $State
}

function Merge-BranchDependencies($States, $Node, $Name, $Dependencies) {
    if (-not $Name) {
        return @($Dependencies)
    }
    foreach ($context in @(Get-BranchContexts $Node)) {
        $prefix = "$($context.Owner)|$Name|"
        $group = $States[$prefix]
        if (-not $group) {
            $group = @{}
            $States[$prefix] = $group
        }
        $group["$($context.Branch)"] = @($Dependencies)
        foreach ($value in @($group.Values)) {
            $Dependencies += @($value)
        }
    }
    return @($Dependencies | Where-Object { $_ } | Sort-Object -Unique)
}
$script:outputCommandNames = [System.Collections.Generic.HashSet[string]]::new(
    [string[]] @(
        'Write-Host', 'Write-Output', 'Write-Error', 'Write-Warning',
        'Write-Verbose', 'Write-Information', 'Write-Debug', 'Write-Progress',
        'Out-Host', 'Out-Default',
        'Set-Content', 'Out-File', 'Add-Content', 'Tee-Object'),
    [System.StringComparer]::OrdinalIgnoreCase)

function Test-OutputStatement($Node, $Root) {
    if ($Node -is [System.Management.Automation.Language.ThrowStatementAst]) {
        return $true
    }
    if ($Node -is [System.Management.Automation.Language.AssignmentStatementAst]) {
        $left = Get-VariableName $Node.Left
        return $left -and $left.StartsWith('script:', [System.StringComparison]::OrdinalIgnoreCase)
    }
    if ($Node -is [System.Management.Automation.Language.InvokeMemberExpressionAst]) {
        return $Node.Member.Value -in @('WriteLine', 'Write', 'WriteError')
    }
    if ($Node -is [System.Management.Automation.Language.CommandAst]) {
        $outputName = $Node.GetCommandName()
        return [bool] ($outputName -and $script:outputCommandNames.Contains($outputName))
    }
    if ($Node -isnot [System.Management.Automation.Language.PipelineAst]) {
        return $false
    }
    foreach ($element in @($Node.PipelineElements)) {
        if ($element -is [System.Management.Automation.Language.CommandAst]) {
            $outputName = $element.GetCommandName()
            if ($outputName -and $script:outputCommandNames.Contains($outputName)) {
                return $true
            }
        }
    }
    return Test-ImplicitValueOutput $Node $Root
}

function Test-ImplicitValueOutput($Node, $Root) {
    if ($Node.PipelineElements.Count -ne 1 -or
        $Node.PipelineElements[0] -isnot
            [System.Management.Automation.Language.CommandExpressionAst]) {
        return $false
    }
    if ($Node.Parent -isnot [System.Management.Automation.Language.StatementBlockAst] -and
        $Node.Parent -isnot [System.Management.Automation.Language.NamedBlockAst]) {
        return $false
    }
    $element = $Node.PipelineElements[0]
    $current = $Node.Parent
    while ($current -and $current -ne $Root) {
        if ($current -is [System.Management.Automation.Language.AssignmentStatementAst] -or
            $current -is [System.Management.Automation.Language.ReturnStatementAst] -or
            $current -is [System.Management.Automation.Language.ExpandableStringExpressionAst] -or
            $current -is [System.Management.Automation.Language.ArrayExpressionAst] -or
            $current -is [System.Management.Automation.Language.SubExpressionAst]) {
            return $false
        }
        if ($current -is [System.Management.Automation.Language.ScriptBlockAst]) {
            return $false
        }
        $current = $current.Parent
    }
    return $current -eq $Root -and (
        $element.Expression -is [System.Management.Automation.Language.VariableExpressionAst] -or
        $element.Expression -is [System.Management.Automation.Language.MemberExpressionAst] -or
        $element.Expression -is [System.Management.Automation.Language.IndexExpressionAst] -or
        $element.Expression -is
            [System.Management.Automation.Language.ExpandableStringExpressionAst])
}

function Get-ParameterNames($Scope) {
    $parameters = @()
    if ($Scope.Function.Parameters) {
        $parameters += @($Scope.Function.Parameters)
    }
    if ($Scope.Function.Body.ParamBlock) {
        $parameters += @($Scope.Function.Body.ParamBlock.Parameters)
    }
    return @($parameters | ForEach-Object { $_.Name.VariablePath.UserPath } |
        Where-Object { $_ } | Select-Object -Unique)
}

function Get-PipelineParameterNames($Scope) {
    $parameters = @()
    if ($Scope.Function.Parameters) {
        $parameters += @($Scope.Function.Parameters)
    }
    if ($Scope.Function.Body.ParamBlock) {
        $parameters += @($Scope.Function.Body.ParamBlock.Parameters)
    }
    return @($parameters | Where-Object {
        @($_.Attributes | Where-Object {
            $_.TypeName.FullName -ieq 'Parameter' -and
            @($_.NamedArguments | Where-Object {
                $_.ArgumentName -in @(
                    'ValueFromPipeline', 'ValueFromPipelineByPropertyName') -and
                (-not $_.Argument -or $_.Argument.Extent.Text -ine '$false')
            }).Count -gt 0
        }).Count -gt 0
    } | ForEach-Object { $_.Name.VariablePath.UserPath } |
        Where-Object { $_ } | Select-Object -Unique)
}

function Get-PipelineSource($Command) {
    if ($Command.Parent -isnot [System.Management.Automation.Language.PipelineAst]) {
        return
    }
    $elements = @($Command.Parent.PipelineElements)
    for ($index = 1; $index -lt $elements.Count; $index++) {
        if ([object]::ReferenceEquals($elements[$index], $Command)) {
            return $elements[$index - 1]
        }
    }
}

function Test-IsDirectFunctionReturn($Return, $Root) {
    $current = $Return.Parent
    while ($current -and $current -ne $Root) {
        if ($current -is [System.Management.Automation.Language.ScriptBlockAst]) {
            return $false
        }
        $current = $current.Parent
    }
    return $current -eq $Root
}

function Get-CallArguments($Command) {
    $arguments = @()
    $elements = @($Command.CommandElements)
    for ($index = 1; $index -lt $elements.Count; $index++) {
        $element = $elements[$index]
        if ($element -is [System.Management.Automation.Language.CommandParameterAst]) {
            $value = $element.Argument
            if (-not $value -and $index + 1 -lt $elements.Count -and
                $elements[$index + 1] -isnot
                    [System.Management.Automation.Language.CommandParameterAst]) {
                $index++
                $value = $elements[$index]
            }
            $arguments += [pscustomobject]@{ Name = $element.ParameterName; Value = $value }
        }
        else {
            $arguments += [pscustomobject]@{ Name = $null; Value = $element }
        }
    }
    return $arguments
}

function Add-ScopeEvent($Events, $Offset, $Order, $Kind, $Node) {
    $null = $Events.Add([pscustomobject]@{
        Offset = $Offset
        Order = $Order
        Kind = $Kind
        Node = $Node
    })
}

$scopes = @()
$astIndex = 0
foreach ($currentAst in $asts) {
    foreach ($function in @($currentAst.FindAll(
        { param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] }, $true))) {
        $scope = [pscustomobject]@{
            Key = "$astIndex`:function:$($function.Name):$($function.Extent.StartOffset)"
            AstIndex = $astIndex
            Name = $function.Name
            Function = $function
            Root = $function.Body
        }
        $scopes += $scope
    }
    $scopes += [pscustomobject]@{
        Key = "$astIndex`:script"
        AstIndex = $astIndex
        Name = '<script>'
        Function = $null
        Root = $currentAst
    }
    $astIndex++
}

$functionsByName = @{}
foreach ($scope in $scopes) {
    $scope | Add-Member -NotePropertyName Parameters -NotePropertyValue @(Get-ParameterNames $scope)
    $scope | Add-Member -NotePropertyName PipelineParameters `
        -NotePropertyValue @(Get-PipelineParameterNames $scope)
    $scope | Add-Member -NotePropertyName Nodes `
        -NotePropertyValue ([System.Collections.ArrayList]::new())
    $scope | Add-Member -NotePropertyName FunctionDependencySet -NotePropertyValue @{}
    $scope | Add-Member -NotePropertyName ForEachDependencySet -NotePropertyValue @{}
    $scope | Add-Member -NotePropertyName CommandNameSet -NotePropertyValue @{}
    if ($scope.Function) {
        if (-not $functionsByName.ContainsKey($scope.Name)) {
            $functionsByName[$scope.Name] = [System.Collections.ArrayList]::new()
        }
        $null = $functionsByName[$scope.Name].Add($scope)
    }
}

$astIndex = 0
foreach ($currentAst in $asts) {
    $functionScopes = @{}
    $scriptScope = $null
    foreach ($scope in @($scopes | Where-Object { $_.AstIndex -eq $astIndex })) {
        if ($scope.Function) {
            $functionScopes[$scope.Function.Extent.StartOffset] = $scope
        }
        else {
            $scriptScope = $scope
        }
    }
    $ownerByNode = @{}
    foreach ($node in @($currentAst.FindAll({ param($candidate) $true }, $true))) {
        $owner = if ($node -is [System.Management.Automation.Language.FunctionDefinitionAst]) {
            $node
        }
        elseif ($node.Parent -and $ownerByNode.ContainsKey($node.Parent)) {
            $ownerByNode[$node.Parent]
        }
        else {
            Get-OwningFunction $node
        }
        $ownerByNode[$node] = $owner
        $scope = if ($owner) {
            $functionScopes[$owner.Extent.StartOffset]
        }
        else {
            $scriptScope
        }
        if ($scope -and (
            $node -is [System.Management.Automation.Language.ThrowStatementAst] -or
            $node -is [System.Management.Automation.Language.AssignmentStatementAst] -or
            $node -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -or
            $node -is [System.Management.Automation.Language.CommandAst] -or
            $node -is [System.Management.Automation.Language.PipelineAst] -or
            $node -is [System.Management.Automation.Language.ForEachStatementAst] -or
            ($scope.Function -and
                $node -is [System.Management.Automation.Language.ReturnStatementAst]))) {
            $null = $scope.Nodes.Add($node)
        }
        if ($scope -and $node -is [System.Management.Automation.Language.CommandAst]) {
            $name = $node.GetCommandName()
            if ($name) {
                $scope.CommandNameSet[$name] = $true
                foreach ($functionScope in @($functionsByName[$name] | Where-Object { $_ })) {
                    $scope.FunctionDependencySet[$functionScope.Key] = $true
                }
                if ($name -in @('ForEach-Object', '%')) {
                    foreach ($block in @(Get-ForEachProcessBlocks $node)) {
                        $key = Get-ScriptBlockKey $block
                        $scope.ForEachDependencySet[$key] = $true
                    }
                }
            }
        }
    }
    $astIndex++
}

foreach ($scope in $scopes) {
    $events = [System.Collections.ArrayList]::new()
    foreach ($node in $scope.Nodes) {
        if (($node -is [System.Management.Automation.Language.ThrowStatementAst] -or
            $node -is [System.Management.Automation.Language.AssignmentStatementAst] -or
            $node -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -or
            $node -is [System.Management.Automation.Language.CommandAst] -or
            $node -is [System.Management.Automation.Language.PipelineAst]) -and
            (Test-OutputStatement $node $scope.Root)) {
            Add-ScopeEvent $events $node.Extent.StartOffset 0 'output' $node
        }
        if ($node -is [System.Management.Automation.Language.ForEachStatementAst]) {
            Add-ScopeEvent $events $node.Extent.StartOffset 0 'loop' $node
        }
        $commandName = if ($node -is [System.Management.Automation.Language.CommandAst]) {
            $node.GetCommandName()
        }
        if ($commandName -and $functionsByName.ContainsKey($commandName)) {
            Add-ScopeEvent $events $node.Extent.StartOffset 1 'call' $node
        }
        if ($commandName -in @('ForEach-Object', '%')) {
            Add-ScopeEvent $events $node.Extent.StartOffset 1 'foreach-object' $node
        }
        if ($node -is [System.Management.Automation.Language.AssignmentStatementAst]) {
            Add-ScopeEvent $events $node.Extent.StartOffset 2 'assignment' $node
        }
        if ($scope.Function -and
            $node -is [System.Management.Automation.Language.ReturnStatementAst] -and
            (Test-IsDirectFunctionReturn $node $scope.Root)) {
            Add-ScopeEvent $events $node.Extent.StartOffset 3 'return' $node
        }
    }
    $scope | Add-Member -NotePropertyName Events -NotePropertyValue @(
        $events | Sort-Object { $_.Offset }, { $_.Order })
}

$callersByFunction = @{}
$forEachProcessBlockKeys = @{}
foreach ($scope in $scopes) {
    foreach ($key in @($scope.ForEachDependencySet.Keys)) {
        $forEachProcessBlockKeys[$key] = $true
    }
}
$scriptScopeByAstIndex = @{}
$functionScopeByAst = @{}
foreach ($scope in $scopes) {
    if ($scope.Function) {
        $functionScopeByAst[$scope.Function] = $scope
    }
    else {
        $scriptScopeByAstIndex[$scope.AstIndex] = $scope
    }
}
foreach ($scope in $scopes) {
    $containingScopeSet = @{}
    $scriptScope = $scriptScopeByAstIndex[$scope.AstIndex]
    if ($scriptScope) {
        $containingScopeSet[$scriptScope.Key] = $scriptScope
    }
    $ancestor = Get-OwningFunction $scope.Root.Parent
    while ($ancestor) {
        $ancestorScope = $functionScopeByAst[$ancestor]
        if ($ancestorScope) {
            $containingScopeSet[$ancestorScope.Key] = $ancestorScope
        }
        $ancestor = Get-OwningFunction $ancestor.Parent
    }
    $containingScopeSet[$scope.Key] = $scope
    $containingScopes = @($containingScopeSet.Values)
    foreach ($name in @($scope.CommandNameSet.Keys)) {
        if (-not $callersByFunction.ContainsKey($name)) {
            $callersByFunction[$name] = @{}
        }
        foreach ($containingScope in $containingScopes) {
            $callersByFunction[$name][$containingScope.Key] = $true
        }
    }
    foreach ($dependency in @($scope.FunctionDependencySet.Keys)) {
        foreach ($containingScope in $containingScopes) {
            $containingScope.FunctionDependencySet[$dependency] = $true
        }
    }
    foreach ($dependency in @($scope.ForEachDependencySet.Keys)) {
        foreach ($containingScope in $containingScopes) {
            $containingScope.ForEachDependencySet[$dependency] = $true
        }
    }
}
foreach ($scope in $scopes) {
    $ancestor = $scope.Root
    while ($ancestor) {
        if ($ancestor -is [System.Management.Automation.Language.ScriptBlockAst] -and
            $forEachProcessBlockKeys.ContainsKey((Get-ScriptBlockKey $ancestor))) {
            $scope.ForEachDependencySet[(Get-ScriptBlockKey $ancestor)] = $true
        }
        $ancestor = $ancestor.Parent
    }
    $scope | Add-Member -NotePropertyName FunctionDependencies `
        -NotePropertyValue @($scope.FunctionDependencySet.Keys | Sort-Object)
    $scope | Add-Member -NotePropertyName ForEachDependencies `
        -NotePropertyValue @($scope.ForEachDependencySet.Keys | Sort-Object)
    $scope | Add-Member -NotePropertyName AnalysisSignature -NotePropertyValue $null
}

$forEachObjectDependents = @{}
foreach ($scope in $scopes) {
    foreach ($event in @($scope.Events | Where-Object { $_.Kind -eq 'foreach-object' })) {
        foreach ($block in @(Get-ForEachProcessBlocks $event.Node)) {
            $key = Get-ScriptBlockKey $block
            if (-not $forEachObjectDependents.ContainsKey($key)) {
                $forEachObjectDependents[$key] = @{}
            }
            $forEachObjectDependents[$key][$scope.Key] = $true
            foreach ($nestedScope in $scopes) {
                if (-not $nestedScope.Function -or
                    $nestedScope.AstIndex -ne $scope.AstIndex -or
                    $nestedScope.Root.Extent.StartOffset -lt $block.Extent.StartOffset -or
                    $nestedScope.Root.Extent.EndOffset -gt $block.Extent.EndOffset) {
                    continue
                }
                $forEachObjectDependents[$key][$nestedScope.Key] = $true
            }
        }
    }
}

function Set-TaintState($States, $Name, $State) {
    if (-not $Name) {
        return
    }
    if ($State -eq 'safe') {
        $States.Remove($Name)
    }
    else {
        $States[$Name] = $State
    }
}

function Get-TaintRank($State) {
    switch ($State) {
        'guarded-focus' { return 1 }
        'untrusted-focus' { return 2 }
        'untrusted-detail' { return 3 }
        default { return 0 }
    }
}

function Get-ScopeAnalysisSignature($Scope, $ParameterStates, $Summaries, $ForEachStates) {
    $signature = [System.Text.StringBuilder]::new()
    foreach ($parameter in $Scope.Parameters) {
        $key = "$($Scope.Key)|$parameter"
        $state = if ($ParameterStates.ContainsKey($key)) {
            $ParameterStates[$key]
        } else {
            'safe'
        }
        $null = $signature.Append("parameter|$parameter|$state`n")
    }
    foreach ($dependency in $Scope.FunctionDependencies) {
        if ($Summaries.ContainsKey($dependency)) {
            $summary = $Summaries[$dependency]
            $null = $signature.Append(
                "function|$dependency|$($summary.State)|" +
                "$($summary.Parameters -join ',')`n")
        }
        else {
            $null = $signature.Append("function|$dependency|missing`n")
        }
    }
    foreach ($dependency in $Scope.ForEachDependencies) {
        $state = if ($ForEachStates.ContainsKey($dependency)) {
            $ForEachStates[$dependency]
        } else {
            'safe'
        }
        $null = $signature.Append("foreach|$dependency|$state`n")
    }
    return $signature.ToString()
}

$parameterStates = @{}
$functionReturnSummaries = @{}
$forEachObjectStates = @{}
$scopeFindings = @{}
$runScopes = @{}
foreach ($scope in $scopes) {
    $runScopes[$scope.Key] = $true
}
$analysisScopes = @(
    $scopes | Where-Object { -not $_.Function }
    $scopes | Where-Object { $_.Function }
)
$verifyingFixedPoint = $false
while ($true) {
    $nextRunScopes = @{}
    $processedScopes = @{}
    $analysisChanged = $false
    foreach ($scope in $analysisScopes) {
        if (-not $runScopes.ContainsKey($scope.Key)) {
            continue
        }
        $inputSignature = Get-ScopeAnalysisSignature $scope $parameterStates `
            $functionReturnSummaries $forEachObjectStates
        if ($verifyingFixedPoint -and $scope.AnalysisSignature -ceq $inputSignature) {
            continue
        }
        $processedScopes[$scope.Key] = $true
        $passFindings = @()
        $states = @{}
        $intrinsicStates = @{}
        $dependencyStates = @{}
        $branchStates = @{}
        $intrinsicBranchStates = @{}
        $dependencyBranchStates = @{}
        foreach ($parameter in $scope.Parameters) {
            $key = "$($scope.Key)|$parameter"
            if ($parameterStates.ContainsKey($key)) {
                $states[$parameter] = $parameterStates[$key]
            }
            $dependencyStates[$parameter] = @($parameter)
        }
        foreach ($event in $scope.Events) {
            if ($event.Kind -eq 'assignment') {
                $left = Get-VariableName $event.Node.Left
                $state = Get-ExpressionState $event.Node.Right $states $functionsByName `
                    $functionReturnSummaries $forEachObjectStates -AllowProcessComparison
                $state = Merge-BranchState $branchStates $event.Node $left $state
                $memberWrite = $event.Node.Left -is
                    [System.Management.Automation.Language.MemberExpressionAst] -or
                    $event.Node.Left -is
                    [System.Management.Automation.Language.IndexExpressionAst]
                $previous = if ($left -and $states.ContainsKey($left)) { $states[$left] } else { 'safe' }
                if (-not $memberWrite -or (Get-TaintRank $state) -gt (Get-TaintRank $previous)) {
                    Set-TaintState $states $left $state
                }
                $evaluateIntrinsicState = $state -ne 'safe'
                if (-not $evaluateIntrinsicState) {
                    foreach ($name in @(Get-ReferencedVariableNames $event.Node.Right `
                        $functionsByName $functionReturnSummaries)) {
                        $mainState = if ($states.ContainsKey($name)) {
                            $states[$name]
                        } else {
                            'safe'
                        }
                        $candidateIntrinsicState = if ($intrinsicStates.ContainsKey($name)) {
                            $intrinsicStates[$name]
                        } else {
                            'safe'
                        }
                        if ((Get-TaintRank $candidateIntrinsicState) -gt
                            (Get-TaintRank $mainState)) {
                            $evaluateIntrinsicState = $true
                            break
                        }
                    }
                }
                $intrinsicState = if ($evaluateIntrinsicState) {
                    Get-ExpressionState $event.Node.Right $intrinsicStates `
                        $functionsByName $functionReturnSummaries $forEachObjectStates `
                        -AllowProcessComparison
                } else {
                    'safe'
                }
                $intrinsicState = Merge-BranchState $intrinsicBranchStates `
                    $event.Node $left $intrinsicState
                $intrinsicPrevious = if ($left -and $intrinsicStates.ContainsKey($left)) {
                    $intrinsicStates[$left]
                } else {
                    'safe'
                }
                if (-not $memberWrite -or
                    (Get-TaintRank $intrinsicState) -gt (Get-TaintRank $intrinsicPrevious)) {
                    Set-TaintState $intrinsicStates $left $intrinsicState
                }
                $dependencies = @(Get-ExpressionDependencies $event.Node.Right `
                    $dependencyStates $functionsByName $functionReturnSummaries)
                if ($memberWrite -and $left -and $dependencyStates.ContainsKey($left)) {
                    $dependencies += @($dependencyStates[$left])
                }
                $dependencies = @($dependencies | Sort-Object -Unique)
                $dependencies = Merge-BranchDependencies $dependencyBranchStates `
                    $event.Node $left $dependencies
                if ($left -and $dependencies.Count -gt 0) {
                    $dependencyStates[$left] = $dependencies
                }
                elseif ($left) {
                    $dependencyStates.Remove($left)
                }
            }
            elseif ($event.Kind -eq 'loop') {
                Set-TaintState $states $event.Node.Variable.VariablePath.UserPath `
                    (Get-ExpressionState $event.Node.Condition $states $functionsByName `
                        $functionReturnSummaries $forEachObjectStates)
            }
            elseif ($event.Kind -eq 'call') {
                $arguments = @(Get-CallArguments $event.Node)
                if ($event.Node.GetCommandName() -ieq 'Test-PodWinOwnedElement') {
                    foreach ($argument in $arguments) {
                        $elementName = Get-VariableName $argument.Value
                        if ($elementName) {
                            Set-TaintState $states $elementName 'guarded-focus'
                            Set-TaintState $intrinsicStates $elementName 'guarded-focus'
                        }
                    }
                    continue
                }
                foreach ($callee in @($functionsByName[$event.Node.GetCommandName()])) {
                    $positionalIndex = 0
                    foreach ($argument in $arguments) {
                        if (-not $argument.Value) {
                            continue
                        }
                        $parameter = $argument.Name
                        if (-not $parameter) {
                            if ($positionalIndex -ge $callee.Parameters.Count) {
                                continue
                            }
                            $parameter = $callee.Parameters[$positionalIndex]
                            $positionalIndex++
                        }
                        else {
                            $parameter = @($callee.Parameters | Where-Object {
                                $_ -ieq $argument.Name
                            } | Select-Object -First 1)
                        }
                        if (-not $parameter) {
                            continue
                        }
                        $state = Get-ExpressionState $argument.Value $states $functionsByName `
                            $functionReturnSummaries $forEachObjectStates
                        $key = "$($callee.Key)|$parameter"
                        $previous = if ($parameterStates.ContainsKey($key)) {
                            $parameterStates[$key]
                        } else {
                            'safe'
                        }
                        if ((Get-TaintRank $state) -gt (Get-TaintRank $previous)) {
                            $parameterStates[$key] = $state
                            $analysisChanged = $true
                            if ($processedScopes.ContainsKey($callee.Key) -or
                                -not $runScopes.ContainsKey($callee.Key)) {
                                $nextRunScopes[$callee.Key] = $true
                            }
                        }
                    }
                    $pipelineSource = Get-PipelineSource $event.Node
                    if ($pipelineSource) {
                        $state = Get-ExpressionState $pipelineSource $states $functionsByName `
                            $functionReturnSummaries $forEachObjectStates
                        foreach ($parameter in @($callee.PipelineParameters)) {
                            $key = "$($callee.Key)|$parameter"
                            $previous = if ($parameterStates.ContainsKey($key)) {
                                $parameterStates[$key]
                            } else {
                                'safe'
                            }
                            if ((Get-TaintRank $state) -gt (Get-TaintRank $previous)) {
                                $parameterStates[$key] = $state
                                $analysisChanged = $true
                                if ($processedScopes.ContainsKey($callee.Key) -or
                                    -not $runScopes.ContainsKey($callee.Key)) {
                                    $nextRunScopes[$callee.Key] = $true
                                }
                            }
                        }
                    }
                }
            }
            elseif ($event.Kind -eq 'foreach-object') {
                $pipelineSource = Get-PipelineSource $event.Node
                if (-not $pipelineSource) {
                    continue
                }
                $state = Get-ExpressionState $pipelineSource $states $functionsByName `
                    $functionReturnSummaries $forEachObjectStates
                foreach ($block in @(Get-ForEachProcessBlocks $event.Node)) {
                    $key = Get-ScriptBlockKey $block
                    $previous = if ($forEachObjectStates.ContainsKey($key)) {
                        $forEachObjectStates[$key]
                    } else {
                        'safe'
                    }
                    if ((Get-TaintRank $state) -gt (Get-TaintRank $previous)) {
                        $forEachObjectStates[$key] = $state
                        $analysisChanged = $true
                        if ($forEachObjectDependents.ContainsKey($key)) {
                            foreach ($dependent in @($forEachObjectDependents[$key].Keys)) {
                                if ($processedScopes.ContainsKey($dependent) -or
                                    -not $runScopes.ContainsKey($dependent)) {
                                    $nextRunScopes[$dependent] = $true
                                }
                            }
                        }
                    }
                }
            }
            elseif ($event.Kind -eq 'return') {
                $state = if ($event.Node.Pipeline) {
                    Get-ExpressionState $event.Node.Pipeline $intrinsicStates $functionsByName `
                        $functionReturnSummaries $forEachObjectStates
                } else {
                    'safe'
                }
                $dependencies = if ($event.Node.Pipeline) {
                    @(Get-ExpressionDependencies $event.Node.Pipeline $dependencyStates `
                        $functionsByName $functionReturnSummaries)
                } else {
                    @()
                }
                $previous = if ($functionReturnSummaries.ContainsKey($scope.Key)) {
                    $functionReturnSummaries[$scope.Key]
                } else {
                    [pscustomobject]@{ State = 'safe'; Parameters = @() }
                }
                $nextState = if ((Get-TaintRank $state) -gt (Get-TaintRank $previous.State)) {
                    $state
                } else {
                    $previous.State
                }
                $nextParameters = @($previous.Parameters + $dependencies |
                    Where-Object { $_ } | Sort-Object -Unique)
                if (-not $functionReturnSummaries.ContainsKey($scope.Key) -or
                    $nextState -ne $previous.State -or
                    $nextParameters.Count -ne @($previous.Parameters).Count -or
                    (Compare-Object @($previous.Parameters) $nextParameters)) {
                    if (-not $functionReturnSummaries.ContainsKey($scope.Key) -or
                        $nextParameters.Count -ne @($previous.Parameters).Count -or
                        (Compare-Object @($previous.Parameters) $nextParameters)) {
                        $script:functionSummaryVersion++
                    }
                    $functionReturnSummaries[$scope.Key] = [pscustomobject]@{
                        State = $nextState
                        Parameters = $nextParameters
                    }
                    $analysisChanged = $true
                    if ($callersByFunction.ContainsKey($scope.Name)) {
                        foreach ($caller in @($callersByFunction[$scope.Name].Keys)) {
                            if ($processedScopes.ContainsKey($caller) -or
                                -not $runScopes.ContainsKey($caller)) {
                                $nextRunScopes[$caller] = $true
                            }
                        }
                    }
                }
            }
            elseif ($event.Kind -eq 'output' -and
                $scope.Name -cne 'Format-FocusedElementFailureDetails') {
                $node = if ($event.Node -is
                    [System.Management.Automation.Language.AssignmentStatementAst]) {
                    $event.Node.Right
                }
                else {
                    $event.Node
                }
                $state = Get-ExpressionState $node $states $functionsByName `
                    $functionReturnSummaries $forEachObjectStates
                if ($state -in @('untrusted-focus', 'untrusted-detail')) {
                    $passFindings +=
                        "$($scope.Name):$($event.Node.Extent.StartLineNumber): " +
                        $event.Node.Extent.Text.Trim()
                }
            }
        }
        $passFindings = @($passFindings | Sort-Object -Unique)
        if (-not $scopeFindings.ContainsKey($scope.Key)) {
            $analysisChanged = $true
        }
        else {
            $previousFindings = @($scopeFindings[$scope.Key])
            if ($previousFindings.Count -ne $passFindings.Count -or
                ($passFindings.Count -gt 0 -and
                    (Compare-Object $previousFindings $passFindings))) {
                $analysisChanged = $true
            }
        }
        $scopeFindings[$scope.Key] = $passFindings
        $scope.AnalysisSignature = Get-ScopeAnalysisSignature $scope $parameterStates `
            $functionReturnSummaries $forEachObjectStates
    }
    if ($nextRunScopes.Count -gt 0) {
        $runScopes = $nextRunScopes
        $verifyingFixedPoint = $false
        continue
    }
    if ($verifyingFixedPoint -and -not $analysisChanged) {
        break
    }
    $runScopes = @{}
    foreach ($scope in $scopes) {
        $runScopes[$scope.Key] = $true
    }
    $verifyingFixedPoint = $true
}
$findings = @($scopeFindings.GetEnumerator() | ForEach-Object { $_.Value })
ConvertTo-Json -InputObject @($findings | Sort-Object -Unique) -Compress
