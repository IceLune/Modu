param([Parameter(Mandatory)][string]$Unity, [switch]$WithoutContainer)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$package = "$root/Packages/com.icelune.modu"
$folder = if ($WithoutContainer) { 'Library/DIWithoutContainerR3' } else { 'Library/DIChecksR3' }
$p = Join-Path $root ($folder + "-" + [guid]::NewGuid())
Write-Host "DI validation project: $p"
New-Item -ItemType Directory -Force -Path "$p/Assets","$p/Packages","$p/ProjectSettings" | Out-Null
Copy-Item "$root/ProjectSettings/ProjectVersion.txt" "$p/ProjectSettings"
Copy-Item -LiteralPath "$root/Packages/manifest.json" -Destination "$p/Packages/manifest.json"
$modules = @('Save','Scene','UI')
if (!$WithoutContainer) { $modules += 'Flow','Audio','Debug' }
New-Item -ItemType Directory -Force -Path "$p/Assets/Modu" | Out-Null
foreach ($module in $modules) {
    Copy-Item "$package/Modules/$module" "$p/Assets/Modu" -Recurse -Force
}
Copy-Item "$root/Packages/com.cysharp.unitask" "$p/Packages" -Recurse -Force
Copy-Item "$root/Packages/com.icelune.modu.protobuf","$root/Packages/com.icelune.modu.unsafe" "$p/Packages" -Recurse
Copy-Item "$root/Packages/com.cysharp.r3" "$p/Packages" -Recurse -Force
Copy-Item "$root/Packages/com.tuyoogame.yooasset" "$p/Packages" -Recurse -Force
$options = '-quit'
if (!$WithoutContainer) {
    Copy-Item "$root/Packages/com.unity.textmeshpro" "$p/Packages" -Recurse -Force
    Copy-Item "$root/Assets/TextMesh Pro" "$p/Assets" -Recurse -Force
    New-Item -ItemType Directory -Force -Path "$p/Assets/Game" | Out-Null
    Copy-Item "$root/Assets/Game/Bootstrap","$root/Assets/Game/Audio" "$p/Assets/Game" -Recurse -Force
    Copy-Item "$root/Packages/jp.hadashikick.vcontainer" "$p/Packages" -Recurse -Force
    Copy-Item "$PSScriptRoot/Save/Protocol" "$p/Assets" -Recurse -Force
    Copy-Item "$PSScriptRoot/DI/*" "$p/Assets" -Recurse -Force
    $options = '-executeMethod DIValidation.Run'
}
function Invoke-DIValidation([string]$Program, [string]$Options, [string]$Log) {
    $process = Start-Process -FilePath $Program -WindowStyle Hidden -PassThru -ArgumentList "-batchmode -nographics $Options -logFile `"$Log`""
    if (!$process.WaitForExit(360000)) {
        $process.Kill()
        throw "Timeout. See $Log"
    }
    if ($process.ExitCode -ne 0) { throw "Validation failed. See $Log" }
    if (!$WithoutContainer -and !(Select-String -Path $Log -Pattern '^DI_CHECK_PASS' -Quiet)) {
        throw "Missing runtime marker. See $Log"
    }
}
Invoke-DIValidation $Unity "-projectPath `"$p`" $options" "$p/check.log"
if (!(Test-Path "$p/Library/ScriptAssemblies/Modu.UI.R3.dll")) {
    throw 'Missing R3 extension assembly.'
}
foreach ($module in $modules) {
    $assembly = "$p/Library/ScriptAssemblies/Modu.$module"
    if (!(Test-Path "$assembly.dll") -or (Test-Path "$assembly.VContainer.dll")) {
        throw "Unexpected assemblies for $module"
    }
}
if (!$WithoutContainer) {
    Invoke-DIValidation "$p/Build/Check.exe" '' "$p/player.log"
}
Write-Host 'DI_VALIDATION_PASS'
