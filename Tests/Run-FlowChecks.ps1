param([Parameter(Mandatory)][string]$Unity)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$package = "$root/Packages/com.icelune.modu"
$project = Join-Path $root ("Library/FlowChecks-" + [guid]::NewGuid())
New-Item -ItemType Directory -Force -Path "$project/Assets/Modu","$project/Packages","$project/ProjectSettings" | Out-Null
Write-Host "Flow validation project: $project"
Copy-Item "$root/ProjectSettings/ProjectVersion.txt" "$project/ProjectSettings" -Force
foreach ($pair in @(
    @{ Source = "$package/Modules/Flow"; Target = "$project/Assets/Modu/Flow" },
    @{ Source = "$PSScriptRoot/Flow"; Target = "$project/Assets/Checks" },
    @{ Source = "$root/Packages/jp.hadashikick.vcontainer"; Target = "$project/Packages/jp.hadashikick.vcontainer" },
    @{ Source = "$root/Packages/com.cysharp.unitask"; Target = "$project/Packages/com.cysharp.unitask" }
)) {
    New-Item -ItemType Directory -Path $pair.Target -Force | Out-Null
    Get-ChildItem -LiteralPath $pair.Target -Recurse -File | Where-Object {
        $_.Extension -in '.cs','.asmdef'
    } | ForEach-Object {
        $relative = $_.FullName.Substring($pair.Target.Length + 1)
        if (!(Test-Path -LiteralPath (Join-Path $pair.Source $relative))) {
            throw "Stale validation source: $($_.FullName)"
        }
    }
    Copy-Item "$($pair.Source)/*" $pair.Target -Recurse -Force
}
Copy-Item "$root/Assets/Examples/Flow/Startup/GameStartFlow.cs" "$project/Assets/GameStartFlow.cs" -Force
Copy-Item -LiteralPath "$root/Packages/manifest.json" -Destination "$project/Packages/manifest.json"

function Invoke-FlowValidation([string]$Program, [string]$Options, [string]$Log) {
    $process = Start-Process -FilePath $Program -ArgumentList "-batchmode -nographics $Options -logFile `"$Log`"" -WindowStyle Hidden -PassThru
    if (!$process.WaitForExit(360000)) {
        $process.Kill()
        throw "Validation timed out. See $Log"
    }
    if ($process.ExitCode -ne 0 -or !(Select-String -Path $Log -Pattern 'FLOW_CHECK_PASS' -Quiet)) {
        throw "Validation failed. See $Log"
    }
    Select-String -Path $Log -Pattern 'FLOW_BENCH|FLOW_CHECK_PASS'
}

Invoke-FlowValidation $Unity "-projectPath `"$project`" -executeMethod FlowValidation.Run" "$project/play.log"
Invoke-FlowValidation "$project/Build/FlowCheck.exe" '' "$project/player.log"

# 核对实际 Player 的参数传递指令。告警文本格式化与参数派发无关。
$cecil = Join-Path (Split-Path $Unity -Parent) 'Data/il2cpp/build/deploy/Mono.Cecil.dll'
Add-Type -Path $cecil
$typedCalls = @{}
$pooled = $false
$natural = $false
$factories = @{}
foreach ($dll in 'Modu.Flow','Assembly-CSharp','Flow.ExternalChecks') {
    $path = Join-Path $project "Build/FlowCheck_Data/Managed/$dll.dll"
    $assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($path)
    try {
        foreach ($type in $assembly.MainModule.GetTypes()) {
            if ($type.FullName -notmatch 'GeneratedFlowFactories|FlowArgumentExtensions|FlowTransition|FlowRunner|FlowState$|FlowStateBase|DirectState|BattleState|CheckArgumentsAsync|LaunchState|CheckServiceAsync') { continue }
            if ($type.Name -like '<MonitorAsync>*') { continue }
            foreach ($method in $type.Methods) {
                if (!$method.HasBody) { continue }
                foreach ($op in $method.Body.Instructions) {
                    if ($op.Operand -is [Mono.Cecil.MethodReference]) {
                        $owner = $op.Operand.DeclaringType.Name
                        if ($owner -eq 'Activator' -and $op.Operand.Name -eq 'CreateInstance') {
                            throw "Unexpected reflection construction at $op"
                        }
                        if ($type.FullName -like '*GeneratedFlowFactories*' -and $op.OpCode.Code.ToString() -eq 'Newobj') {
                            $factories[$owner] = $dll
                        }
                        if ($type.FullName -like 'Modu.Flow.FlowRunner*') {
                            if ($owner -like '*DisplayClass*' -or
                                ($owner -like 'UniTaskCompletionSource*' -and $op.Operand.Name -eq '.ctor' -and $method.Name -ne 'StopForShutdown') -or
                                ($op.Operand.Name -eq 'GetInvocationList' -and $method.Name -ne 'get_Snapshot')) {
                                throw "Unexpected allocation site in $($method.FullName) at $op"
                            }
                            if ($owner -like 'AutoResetUniTaskCompletionSource*' -and $op.Operand.Name -eq 'Create') {
                                $pooled = $true
                            }
                        }
                        if ($type.Name -eq 'FlowArgumentExtensions' -and $owner -eq 'FlowState' -and $op.Operand.Name -eq 'To') {
                            $natural = $true
                        }
                    }
                    if ($op.OpCode.Code.ToString() -in 'Box','Unbox','Unbox_Any') {
                        throw "Unexpected boxing in $($method.FullName) at $op"
                    }
                    if ($op.Operand -is [Mono.Cecil.MethodReference] -and $op.Operand.DeclaringType.Name -eq 'FlowArgumentExtensions') {
                        $typedCalls[$op.Operand.Parameters[1].ParameterType.FullName] = $true
                    }
                }
            }
        }
    } finally {
        $assembly.Dispose()
    }
}
if (!$typedCalls['System.Int32'] -or !$typedCalls['FlowChecks/BattleArgs']) {
    throw 'Missing generated int or struct calls in the Player.'
}
if (!$pooled -or !$natural) { throw 'Missing pooled waiter or generated natural transition.' }
if ($factories['BattleState'] -ne 'Assembly-CSharp' -or $factories['ExternalState'] -ne 'Flow.ExternalChecks') {
    throw 'Missing direct state constructors in the declaring assemblies.'
}
Write-Host 'FLOW_FACTORY_IL_PASS'
Write-Host 'FLOW_REUSE_IL_PASS'
Write-Host 'FLOW_ARGUMENT_IL_PASS'
