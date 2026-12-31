param(
    [Parameter(Mandatory)][string]$Unity,
    [switch]$CoreOnly,
    [switch]$AllModules
)

$ErrorActionPreference = 'Stop'
if ($CoreOnly -and $AllModules) { throw 'Choose either CoreOnly or AllModules.' }
$root = Split-Path $PSScriptRoot -Parent
$package = "$root/Packages/com.icelune.modu"
$project = Join-Path ([System.IO.Path]::GetTempPath()) ("SaveCheck-" + [guid]::NewGuid())
Write-Host "Save validation project: $project"
New-Item -ItemType Directory -Path "$project/Assets/Modu","$project/Packages","$project/ProjectSettings" | Out-Null
Copy-Item "$root/ProjectSettings/ProjectVersion.txt" "$project/ProjectSettings"
Copy-Item "$root/Packages/com.cysharp.unitask" "$project/Packages" -Recurse
Copy-Item "$root/Packages/com.icelune.modu.protobuf","$root/Packages/com.icelune.modu.unsafe" "$project/Packages" -Recurse
Copy-Item -LiteralPath "$root/Packages/manifest.json" -Destination "$project/Packages/manifest.json"

function Invoke-SaveValidation([string]$Program, [string]$Options, [string]$Log) {
    $process = Start-Process -FilePath $Program -WindowStyle Hidden -PassThru -ArgumentList "-batchmode -nographics $Options -logFile `"$Log`""
    if (!$process.WaitForExit(360000)) {
        $process.Kill()
        throw "Validation timed out. See $Log"
    }
    if ($process.ExitCode -ne 0) { throw "Exit code $($process.ExitCode). See $Log" }
    if (!$CoreOnly) {
        $markers = @('^SAVE_MIGRATION_PASS','^SAVE_CODEC_PASS','^SAVE_CHECK_PASS')
        if ($Program -eq $Unity) { $markers += '^SAVE_EDITOR_PASS' }
        foreach ($marker in $markers) {
            if (!(Select-String -Path $Log -Pattern $marker -Quiet)) { throw "Missing $marker. See $Log" }
        }
        Select-String -Path $Log -Pattern '^SAVE_\w+_PASS'
    }
}

if ($CoreOnly) {
    Copy-Item "$package/Modules/Save/Runtime" "$project/Assets/Modu" -Recurse
    Invoke-SaveValidation $Unity "-projectPath `"$project`" -quit" "$project/core.log"
    if (!(Test-Path "$project/Library/ScriptAssemblies/Modu.Save.dll")) { throw 'Missing core assembly.' }
    Write-Host 'SAVE_CORE_PASS'
    return
}
if ($AllModules) {
    Copy-Item "$root/Packages/jp.hadashikick.vcontainer" "$project/Packages" -Recurse
    Copy-Item "$root/Packages/com.unity.textmeshpro" "$project/Packages" -Recurse
    Copy-Item "$package/Modules/*" "$project/Assets/Modu" -Recurse
    Copy-Item "$root/Packages/com.tuyoogame.yooasset" "$project/Packages" -Recurse
} else {
    Copy-Item "$package/Modules/Save" "$project/Assets/Modu" -Recurse
}
New-Item -ItemType Directory -Path "$project/Assets/SaveChecks" | Out-Null
Copy-Item "$PSScriptRoot/Save/Protocol" "$project/Assets" -Recurse
Copy-Item "$PSScriptRoot/Save/SaveChecks.cs","$PSScriptRoot/Save/Modu.Save.Checks.asmdef" "$project/Assets/SaveChecks"
Copy-Item "$PSScriptRoot/Save/Editor" "$project/Assets" -Recurse
Invoke-SaveValidation $Unity "-projectPath `"$project`" -executeMethod SaveValidation.Run" "$project/play.log"
Invoke-SaveValidation "$project/Build/SaveCheck.exe" '' "$project/player.log"
